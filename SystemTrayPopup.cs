using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FrostBar
{
    public class TrayAppEntry
    {
        public IntPtr Hwnd;
        public uint Uid;
        public uint CallbackMessage;
        public IntPtr HIcon;
        public uint Pid;
        public string Tooltip;
        public string ExePath;
        public string DisplayName;
        public ImageSource Icon;
    }

    /// <summary>
    /// Reads live background notification tray icons directly from Windows 10 Explorer's
    /// ToolbarWindow32 (both visible tray & hidden overflow tray) so apps like WeChat, QQ,
    /// Clash, Steam, etc. remain 100% accessible even when the native taskbar is hidden.
    /// </summary>
    public static class SystemTrayReader
    {
        public static List<TrayAppEntry> EnumerateTrayApps()
        {
            List<TrayAppEntry> result = new List<TrayAppEntry>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            uint selfPid = (uint)Process.GetCurrentProcess().Id;

            // 1. Overflow / Hidden tray icons (WeChat, QQ, Clash, Steam, etc. usually live here!)
            IntPtr overflowWnd = Native.FindWindow("NotifyIconOverflowWindow", null);
            if (overflowWnd != IntPtr.Zero)
            {
                IntPtr overflowTb = Native.FindWindowEx(overflowWnd, IntPtr.Zero, "ToolbarWindow32", null);
                if (overflowTb != IntPtr.Zero)
                    ReadToolbarIcons(overflowTb, selfPid, seen, result);
            }

            // 2. Promoted visible tray icons (Shell_TrayWnd -> TrayNotifyWnd -> SysPager -> ToolbarWindow32)
            IntPtr shellTray = Native.FindWindow("Shell_TrayWnd", null);
            if (shellTray != IntPtr.Zero)
            {
                IntPtr trayNotify = Native.FindWindowEx(shellTray, IntPtr.Zero, "TrayNotifyWnd", null);
                if (trayNotify != IntPtr.Zero)
                {
                    IntPtr sysPager = Native.FindWindowEx(trayNotify, IntPtr.Zero, "SysPager", null);
                    if (sysPager != IntPtr.Zero)
                    {
                        IntPtr mainTb = Native.FindWindowEx(sysPager, IntPtr.Zero, "ToolbarWindow32", null);
                        if (mainTb != IntPtr.Zero)
                            ReadToolbarIcons(mainTb, selfPid, seen, result);
                    }
                    else
                    {
                        IntPtr directTb = Native.FindWindowEx(trayNotify, IntPtr.Zero, "ToolbarWindow32", null);
                        if (directTb != IntPtr.Zero)
                            ReadToolbarIcons(directTb, selfPid, seen, result);
                    }
                }
            }

            return result;
        }

        private static void ReadToolbarIcons(IntPtr toolbarHwnd, uint selfPid, HashSet<string> seen, List<TrayAppEntry> output)
        {
            uint explorerPid;
            Native.GetWindowThreadProcessId(toolbarHwnd, out explorerPid);
            if (explorerPid == 0) return;

            int count = Native.SendMessage(toolbarHwnd, Native.TB_BUTTONCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32();
            if (count <= 0 || count > 200) return;

            IntPtr hProc = Native.OpenProcess(Native.PROCESS_VM_OPERATION | Native.PROCESS_VM_READ, false, explorerPid);
            if (hProc == IntPtr.Zero) return;

            bool is64 = (IntPtr.Size == 8);
            int tbSize = is64 ? 32 : 20;
            IntPtr remoteBuf = Native.VirtualAllocEx(hProc, IntPtr.Zero, 64, Native.MEM_COMMIT | Native.MEM_RESERVE, Native.PAGE_READWRITE);
            if (remoteBuf == IntPtr.Zero)
            {
                Native.CloseHandle(hProc);
                return;
            }

            try
            {
                byte[] tbBytes = new byte[tbSize];
                byte[] trayBytes = new byte[is64 ? 48 : 36];
                byte[] strBytes = new byte[512];

                for (int i = 0; i < count; i++)
                {
                    IntPtr ok = Native.SendMessage(toolbarHwnd, Native.TB_GETBUTTON, new IntPtr(i), remoteBuf);
                    if (ok == IntPtr.Zero) continue;

                    IntPtr bytesRead;
                    if (!Native.ReadProcessMemory(hProc, remoteBuf, tbBytes, tbSize, out bytesRead)) continue;

                    byte fsState = tbBytes[8];
                    if ((fsState & Native.TBSTATE_HIDDEN) != 0) continue;

                    IntPtr dwDataPtr = is64
                        ? new IntPtr(BitConverter.ToInt64(tbBytes, 16))
                        : new IntPtr(BitConverter.ToInt32(tbBytes, 12));
                    IntPtr iStringPtr = is64
                        ? new IntPtr(BitConverter.ToInt64(tbBytes, 24))
                        : new IntPtr(BitConverter.ToInt32(tbBytes, 16));

                    if (dwDataPtr == IntPtr.Zero) continue;
                    if (!Native.ReadProcessMemory(hProc, dwDataPtr, trayBytes, trayBytes.Length, out bytesRead)) continue;

                    IntPtr ownerHwnd;
                    uint uId;
                    uint cbMsg;
                    IntPtr hIcon;
                    if (is64)
                    {
                        ownerHwnd = new IntPtr(BitConverter.ToInt64(trayBytes, 0));
                        uId = BitConverter.ToUInt32(trayBytes, 8);
                        cbMsg = BitConverter.ToUInt32(trayBytes, 12);
                        hIcon = new IntPtr(BitConverter.ToInt64(trayBytes, 24));
                    }
                    else
                    {
                        ownerHwnd = new IntPtr(BitConverter.ToInt32(trayBytes, 0));
                        uId = BitConverter.ToUInt32(trayBytes, 4);
                        cbMsg = BitConverter.ToUInt32(trayBytes, 8);
                        hIcon = new IntPtr(BitConverter.ToInt32(trayBytes, 20));
                    }

                    if (ownerHwnd == IntPtr.Zero || !Native.IsWindow(ownerHwnd)) continue;

                    uint ownerPid;
                    Native.GetWindowThreadProcessId(ownerHwnd, out ownerPid);
                    if (ownerPid == 0 || ownerPid == selfPid) continue;

                    string dedupKey = ownerHwnd.ToInt64().ToString() + ":" + uId.ToString();
                    if (!seen.Add(dedupKey)) continue;

                    string tooltip = "";
                    if (iStringPtr != IntPtr.Zero && iStringPtr.ToInt64() > 65536)
                    {
                        if (Native.ReadProcessMemory(hProc, iStringPtr, strBytes, strBytes.Length, out bytesRead))
                        {
                            string raw = Encoding.Unicode.GetString(strBytes);
                            int nul = raw.IndexOf('\0');
                            if (nul >= 0) raw = raw.Substring(0, nul);
                            tooltip = raw.Trim();
                        }
                    }

                    string exePath = Native.GetProcessPath(ownerPid);
                    string fileName = !string.IsNullOrEmpty(exePath) ? Path.GetFileName(exePath) : "";

                    // Skip Windows built-in promoted shell stubs that FrostBar already provides natively
                    if (string.Equals(fileName, "explorer.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        if (string.IsNullOrEmpty(tooltip) ||
                            tooltip.IndexOf("扬声器", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            tooltip.IndexOf("Speakers", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            tooltip.IndexOf("网络", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            tooltip.IndexOf("Network", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            tooltip.IndexOf("Internet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                            tooltip.IndexOf("输入", StringComparison.OrdinalIgnoreCase) >= 0)
                            continue;
                    }

                    string display = tooltip;
                    if (string.IsNullOrEmpty(display))
                        display = !string.IsNullOrEmpty(exePath) ? Path.GetFileNameWithoutExtension(exePath) : "后台应用";
                    else
                    {
                        int nl = display.IndexOfAny(new char[] { '\r', '\n' });
                        if (nl > 0) display = display.Substring(0, nl).Trim();
                    }

                    ImageSource iconImg = TryExtractTrayIcon(hIcon, exePath, ownerHwnd);

                    output.Add(new TrayAppEntry
                    {
                        Hwnd = ownerHwnd,
                        Uid = uId,
                        CallbackMessage = cbMsg,
                        HIcon = hIcon,
                        Pid = ownerPid,
                        Tooltip = string.IsNullOrEmpty(tooltip) ? display : tooltip,
                        ExePath = exePath,
                        DisplayName = display,
                        Icon = iconImg
                    });
                }
            }
            catch { }
            finally
            {
                Native.VirtualFreeEx(hProc, remoteBuf, 0, Native.MEM_RELEASE);
                Native.CloseHandle(hProc);
            }
        }

        private static ImageSource TryExtractTrayIcon(IntPtr hIcon, string exePath, IntPtr hwnd)
        {
            if (hIcon != IntPtr.Zero)
            {
                IntPtr copy = IntPtr.Zero;
                try
                {
                    copy = Native.CopyIcon(hIcon);
                    if (copy != IntPtr.Zero)
                    {
                        BitmapSource src = Imaging.CreateBitmapSourceFromHIcon(
                            copy, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                        src.Freeze();
                        return src;
                    }
                }
                catch { }
                finally
                {
                    if (copy != IntPtr.Zero) Native.DestroyIcon(copy);
                }
            }

            return HighResIconCache.GetIcon("tray:" + (exePath ?? hwnd.ToString()), exePath, hwnd, false);
        }

        private static IntPtr MakeLParam(int low, int high)
        {
            return new IntPtr(((high & 0xFFFF) << 16) | (low & 0xFFFF));
        }

        public static void ClickTrayIcon(TrayAppEntry entry, bool rightClick, Dispatcher uiDispatcher)
        {
            if (entry == null || entry.Hwnd == IntPtr.Zero || !Native.IsWindow(entry.Hwnd)) return;

            try
            {
                Native.AllowSetForegroundWindow(Native.ASFW_ANY);
                Native.SetForegroundWindow(entry.Hwnd);

                Native.POINT pt;
                Native.GetCursorPos(out pt);
                IntPtr xyParam = MakeLParam(pt.X, pt.Y);
                IntPtr uidParam = new IntPtr(unchecked((int)entry.Uid));

                if (rightClick)
                {
                    Native.PostMessage(entry.Hwnd, entry.CallbackMessage, uidParam, new IntPtr((int)Native.WM_RBUTTONDOWN));
                    Native.PostMessage(entry.Hwnd, entry.CallbackMessage, uidParam, new IntPtr((int)Native.WM_RBUTTONUP));
                    // Also notify NOTIFYICON_VERSION_4 listeners so modern apps open their context menu cleanly
                    Native.PostMessage(entry.Hwnd, entry.CallbackMessage, xyParam, MakeLParam((int)Native.WM_CONTEXTMENU, (int)entry.Uid));
                }
                else
                {
                    IntPtr fgBefore = Native.GetForegroundWindow();

                    Native.PostMessage(entry.Hwnd, entry.CallbackMessage, uidParam, new IntPtr((int)Native.WM_LBUTTONDOWN));
                    Native.PostMessage(entry.Hwnd, entry.CallbackMessage, uidParam, new IntPtr((int)Native.WM_LBUTTONUP));
                    Native.PostMessage(entry.Hwnd, entry.CallbackMessage, xyParam, MakeLParam((int)Native.NIN_SELECT, (int)entry.Uid));

                    // Smart fallback: if the app only wakes on double-click (common in legacy tray utilities),
                    // check 130ms later and follow up with WM_LBUTTONDBLCLK ONLY if its window didn't already come forward!
                    if (uiDispatcher != null)
                    {
                        DispatcherTimer t = new DispatcherTimer(DispatcherPriority.Normal, uiDispatcher);
                        t.Interval = TimeSpan.FromMilliseconds(135);
                        t.Tick += delegate
                        {
                            t.Stop();
                            try
                            {
                                IntPtr fgNow = Native.GetForegroundWindow();
                                uint fgPid = 0;
                                if (fgNow != IntPtr.Zero) Native.GetWindowThreadProcessId(fgNow, out fgPid);
                                if (fgPid != entry.Pid && (fgNow == fgBefore || fgPid == 0))
                                {
                                    Native.AllowSetForegroundWindow(Native.ASFW_ANY);
                                    Native.SetForegroundWindow(entry.Hwnd);
                                    Native.PostMessage(entry.Hwnd, entry.CallbackMessage, uidParam, new IntPtr((int)Native.WM_LBUTTONDBLCLK));
                                }
                            }
                            catch { }
                        };
                        t.Start();
                    }
                }
            }
            catch { }
        }
    }

    public class SystemTrayPopup : Window
    {
        private AppConfig _cfg;
        private FrostedGlassHost _glass;
        private ScaleTransform _scale;
        private TranslateTransform _translate;
        private WrapPanel _gridPanel;
        private TextBlock _countText;
        private bool _isClosingAnim = false;
        private bool _pinnedForTrayMenu = false;
        private uint _activeMenuAppPid = 0;
        private bool _prevLmbDown = false;
        private DateTime _menuOpenedUtc = DateTime.MinValue;
        private DispatcherTimer _outsideClickTimer;

        public bool IsShowingOrOpen { get { return IsVisible && !_isClosingAnim; } }

        public SystemTrayPopup(AppConfig cfg)
        {
            _cfg = cfg;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            BuildUi();

            _outsideClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _outsideClickTimer.Tick += OnOutsideClickPoll;

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW);
            };

            Deactivated += delegate
            {
                if (IsVisible && !_isClosingAnim && !_pinnedForTrayMenu) CloseAnimated();
            };

            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) CloseAnimated();
            };
        }

        private void OnOutsideClickPoll(object sender, EventArgs e)
        {
            if (!IsVisible || _isClosingAnim || !_pinnedForTrayMenu)
            {
                _outsideClickTimer.Stop();
                return;
            }

            if ((Native.GetAsyncKeyState(Native.VK_ESCAPE) & 0x8000) != 0)
            {
                CloseAnimated();
                return;
            }

            bool lmb = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
            bool freshClick = (lmb && !_prevLmbDown);
            _prevLmbDown = lmb;

            if (freshClick && (DateTime.UtcNow - _menuOpenedUtc).TotalMilliseconds > 160)
            {
                Native.POINT pt;
                Native.GetCursorPos(out pt);
                PresentationSource ps = PresentationSource.FromVisual(this);
                double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
                double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
                double cx = pt.X / sx;
                double cy = pt.Y / sy;
                double pad = FrostedGlassHost.ShadowPad;

                bool insidePopup = cx >= Left + pad - 4 && cx <= Left + ActualWidth - pad + 4 &&
                                   cy >= Top + pad - 4 && cy <= Top + ActualHeight - pad + 4;
                if (insidePopup) return;

                // Check if user clicked inside the tray app's native right-click menu (#32768 or owned by the tray app's PID)
                bool clickedTrayMenu = false;
                IntPtr hitHwnd = Native.WindowFromPoint(pt);
                if (hitHwnd != IntPtr.Zero)
                {
                    StringBuilder cls = new StringBuilder(64);
                    Native.GetClassName(hitHwnd, cls, cls.Capacity);
                    uint hitPid;
                    Native.GetWindowThreadProcessId(hitHwnd, out hitPid);
                    string clsName = cls.ToString();
                    if (clsName == "#32768" || (_activeMenuAppPid != 0 && hitPid == _activeMenuAppPid))
                        clickedTrayMenu = true;
                }

                if (clickedTrayMenu)
                {
                    // User chose an action inside the tray app's menu -> keep Tray Popup open & refresh list live!
                    DispatcherTimer rt = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                    rt.Tick += delegate
                    {
                        rt.Stop();
                        if (IsVisible && !_isClosingAnim) PopulateItems();
                    };
                    rt.Start();
                }
                else
                {
                    // Clicked blank desktop or another window -> close cleanly!
                    CloseAnimated();
                }
            }
        }

        private void BuildUi()
        {
            _glass = new FrostedGlassHost { InnerPadding = new Thickness(14, 12, 14, 12) };

            _scale = new ScaleTransform(1.0, 1.0);
            _translate = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_scale);
            tg.Children.Add(_translate);
            _glass.RenderTransformOrigin = new Point(0.5, 1.0);
            _glass.RenderTransform = tg;

            StackPanel root = new StackPanel { Width = 292 };
            _glass.Child = root;
            Content = _glass;

            // Header
            Grid hdr = new Grid { Margin = new Thickness(2, 0, 2, 10) };
            StackPanel titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = "后台运行软件",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            });
            _countText = new TextBlock
            {
                Text = "",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(165, 200, 214, 232)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 1, 0, 0)
            };
            titleRow.Children.Add(_countText);
            hdr.Children.Add(titleRow);

            StackPanel rightActions = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            TextBlock refreshBtn = new TextBlock
            {
                Text = "↻ 刷新",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(230, 115, 200, 255)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0),
                Cursor = Cursors.Hand
            };
            refreshBtn.MouseLeftButtonUp += delegate { PopulateItems(); };
            rightActions.Children.Add(refreshBtn);

            TextBlock closeHdr = new TextBlock
            {
                Text = "✕",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromArgb(180, 220, 228, 240)),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                ToolTip = "关闭"
            };
            closeHdr.MouseLeftButtonUp += delegate { CloseAnimated(); };
            rightActions.Children.Add(closeHdr);

            hdr.Children.Add(rightActions);
            root.Children.Add(hdr);

            ScrollViewer sv = new ScrollViewer
            {
                MaxHeight = 280,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            ModernUi.ApplySlimScrollBar(sv);

            _gridPanel = new WrapPanel { Orientation = Orientation.Horizontal, Width = 284 };
            sv.Content = _gridPanel;
            root.Children.Add(sv);

            // Subtle hint footer
            Grid foot = new Grid { Margin = new Thickness(2, 9, 2, 0) };
            foot.Children.Add(new TextBlock
            {
                Text = "左键唤出窗口 · 右键打开原软件菜单",
                FontSize = 10.2,
                Foreground = new SolidColorBrush(Color.FromArgb(140, 200, 212, 228)),
                VerticalAlignment = VerticalAlignment.Center
            });
            TextBlock taskMgr = new TextBlock
            {
                Text = "任务管理器 ↗",
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(215, 115, 200, 255)),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.Hand
            };
            taskMgr.MouseLeftButtonUp += delegate { Native.OpenUri("taskmgr.exe"); CloseAnimated(); };
            foot.Children.Add(taskMgr);
            root.Children.Add(foot);
        }

        private void PopulateItems()
        {
            _gridPanel.Children.Clear();
            List<TrayAppEntry> apps = SystemTrayReader.EnumerateTrayApps();
            _countText.Text = string.Format("({0})", apps.Count);

            if (apps.Count == 0)
            {
                _gridPanel.Children.Add(new TextBlock
                {
                    Text = "当前没有隐藏在后台的托盘软件",
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromArgb(170, 210, 220, 232)),
                    Margin = new Thickness(8, 18, 8, 18)
                });
                return;
            }

            Brush idleBg = new SolidColorBrush(Color.FromArgb(22, 255, 255, 255));
            idleBg.Freeze();
            Brush hoverBg = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255));
            hoverBg.Freeze();
            Brush borderBr = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255));
            borderBr.Freeze();
            Brush hoverBorder = new SolidColorBrush(Color.FromArgb(135, 108, 204, 255));
            hoverBorder.Freeze();
            Brush txtBr = new SolidColorBrush(Color.FromArgb(242, 240, 244, 250));
            txtBr.Freeze();

            for (int i = 0; i < apps.Count; i++)
            {
                TrayAppEntry app = apps[i];
                Border tile = new Border
                {
                    Width = 65,
                    Height = 68,
                    Margin = new Thickness(3),
                    Padding = new Thickness(4, 7, 4, 5),
                    CornerRadius = new CornerRadius(11),
                    Background = idleBg,
                    BorderBrush = borderBr,
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    ToolTip = app.Tooltip
                };

                StackPanel sp = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                Image ico = new Image
                {
                    Width = 26,
                    Height = 26,
                    Source = app.Icon,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 5)
                };
                RenderOptions.SetBitmapScalingMode(ico, BitmapScalingMode.HighQuality);
                sp.Children.Add(ico);

                TextBlock lbl = new TextBlock
                {
                    Text = app.DisplayName,
                    FontSize = 10.2,
                    Foreground = txtBr,
                    TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 56,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                sp.Children.Add(lbl);
                tile.Child = sp;

                tile.MouseEnter += delegate { tile.Background = hoverBg; tile.BorderBrush = hoverBorder; };
                tile.MouseLeave += delegate { tile.Background = idleBg; tile.BorderBrush = borderBr; };
                tile.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    _pinnedForTrayMenu = false;
                    _outsideClickTimer.Stop();
                    Hide();
                    SystemTrayReader.ClickTrayIcon(app, false, Dispatcher);
                };
                tile.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    // Keep SystemTrayPopup OPEN while the tray app's native right-click menu pops up cleanly on top!
                    _pinnedForTrayMenu = true;
                    _activeMenuAppPid = app.Pid;
                    _menuOpenedUtc = DateTime.UtcNow;
                    _prevLmbDown = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
                    Topmost = false;
                    _outsideClickTimer.Start();
                    SystemTrayReader.ClickTrayIcon(app, true, Dispatcher);
                };

                _gridPanel.Children.Add(tile);
            }
        }

        public void OpenNear(PopupAnchor anchor)
        {
            _isClosingAnim = false;
            _pinnedForTrayMenu = false;
            _activeMenuAppPid = 0;
            _outsideClickTimer.Stop();
            Topmost = true;
            AppConfig panelCfg = new AppConfig
            {
                Theme = FrostTheme.Dark,
                OpacityPercent = 82,
                BlurStrength = Math.Max(22, _cfg.BlurStrength),
                CornerRadius = 18
            };
            _glass.ApplyAppearance(panelCfg, 18, 1.0);
            PopulateItems();

            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _translate.BeginAnimation(TranslateTransform.XProperty, null);
            _translate.BeginAnimation(TranslateTransform.YProperty, null);
            _glass.BeginAnimation(UIElement.OpacityProperty, null);

            if (!IsVisible)
            {
                _glass.Opacity = 0;
                Show();
            }
            UpdateLayout();

            double left, top, dx, dy;
            Point origin;
            PopupPositioner.ComputePosition(anchor, ActualWidth, ActualHeight, FrostedGlassHost.ShadowPad, 4.0, out left, out top, out origin, out dx, out dy);

            Left = Math.Round(left);
            Top = Math.Round(top);
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
            _glass.RenderTransformOrigin = origin;

            TimeSpan dur = TimeSpan.FromMilliseconds(260);
            ModernUi.ApplyAnimationCache(_glass);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, 1.0, dur) { EasingFunction = ease });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.42, 1.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0.0, dur) { EasingFunction = ease });
            DoubleAnimation fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
            fadeIn.Completed += delegate { if (!_isClosingAnim) _glass.CacheMode = null; };
            _glass.BeginAnimation(UIElement.OpacityProperty, fadeIn);

            Activate();
        }

        public void CloseAnimated()
        {
            _pinnedForTrayMenu = false;
            _activeMenuAppPid = 0;
            _outsideClickTimer.Stop();
            if (!IsVisible || _isClosingAnim) return;
            _isClosingAnim = true;
            ModernUi.ApplyAnimationCache(_glass);

            TimeSpan dur = TimeSpan.FromMilliseconds(150);
            CubicEase easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation op = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeIn };
            op.Completed += delegate
            {
                if (_isClosingAnim)
                {
                    _isClosingAnim = false;
                    _glass.CacheMode = null;
                    Hide();
                    _gridPanel.Children.Clear();
                }
            };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, dur) { EasingFunction = easeIn });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.55, dur) { EasingFunction = easeIn });
            _glass.BeginAnimation(UIElement.OpacityProperty, op);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FrostBar
{
    public class ControlCenterPopup : Window
    {
        private AppConfig _cfg;
        private Action _onBarStateChanged;

        private FrostedGlassHost _glass;
        private ScaleTransform _scale;
        private TranslateTransform _translate;

        private ModernSlider _volSlider;
        private TextBlock _volPct;
        private TextBlock _volIconTxt;
        private Border _muteBtn;

        private Border _wifiTile;
        private TextBlock _wifiTitle;
        private TextBlock _wifiSub;
        private Border _wifiListCard;
        private StackPanel _wifiListPanel;
        private bool _wifiExpanded = false;

        private Border _desktopTile;
        private TextBlock _desktopSub;
        private Border _nativeTbTile;
        private TextBlock _nativeTbSub;

        private bool _updatingUi = false;
        private bool _isClosingAnim = false;

        public bool IsShowingOrOpen
        {
            get { return IsVisible && !_isClosingAnim; }
        }

        public ControlCenterPopup(AppConfig cfg, Action onBarStateChanged)
        {
            _cfg = cfg;
            _onBarStateChanged = onBarStateChanged;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 362;
            SizeToContent = SizeToContent.Height;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            BuildUi();

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW);
            };

            Deactivated += delegate
            {
                if (IsVisible && !_isClosingAnim) CloseAnimated();
            };

            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) CloseAnimated();
            };
        }

        private void BuildUi()
        {
            _glass = new FrostedGlassHost { InnerPadding = new Thickness(15, 14, 15, 14) };

            _scale = new ScaleTransform(1.0, 1.0);
            _translate = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_scale);
            tg.Children.Add(_translate);
            _glass.RenderTransformOrigin = new Point(0.5, 1.0);
            _glass.RenderTransform = tg;

            StackPanel root = new StackPanel();
            _glass.Child = root;
            Content = _glass;

            // Header
            Grid hdr = new Grid { Margin = new Thickness(2, 0, 2, 12) };
            hdr.Children.Add(new TextBlock
            {
                Text = "快捷控制中心",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            });

            TextBlock sysSettings = new TextBlock
            {
                Text = "系统设置 ↗",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(230, 115, 200, 255)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };
            sysSettings.MouseLeftButtonUp += delegate { Native.OpenUri("ms-settings:"); CloseAnimated(); };
            hdr.Children.Add(sysSettings);
            root.Children.Add(hdr);

            // 1. 2x2 Quick Tiles
            UniformGrid tiles = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 10) };

            _wifiTile = BuildQuickTile("📶", "无线网络", "点击展开 Wi-Fi 列表", out _wifiTitle, out _wifiSub, delegate
            {
                _wifiExpanded = !_wifiExpanded;
                UpdateWifiListVisibility();
            });
            tiles.Children.Add(_wifiTile);

            TextBlock btT, btS;
            tiles.Children.Add(BuildQuickTile("ᛒ", "蓝牙与设备", "点击管理连接", out btT, out btS, delegate
            {
                CloseAnimated();
                Native.OpenUri("ms-settings:bluetooth");
            }));

            TextBlock dtT;
            _desktopTile = BuildQuickTile("✨", "纯净桌面", "点击隐藏图标", out dtT, out _desktopSub, delegate
            {
                Native.ToggleDesktopIcons();
                SyncLiveState();
                if (_onBarStateChanged != null) _onBarStateChanged();
            });
            tiles.Children.Add(_desktopTile);

            TextBlock ntT;
            _nativeTbTile = BuildQuickTile("▬", "原生任务栏", "当前显示中", out ntT, out _nativeTbSub, delegate
            {
                _cfg.HideNativeTaskbar = !_cfg.HideNativeTaskbar;
                _cfg.Save();
                Native.SetNativeTaskbarVisible(!_cfg.HideNativeTaskbar);
                SyncLiveState();
                if (_onBarStateChanged != null) _onBarStateChanged();
            });
            tiles.Children.Add(_nativeTbTile);
            root.Children.Add(tiles);

            // 1b. Expandable Built-in Live Wi-Fi Switcher Card
            _wifiListCard = new Border
            {
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 8, 10, 8),
                Margin = new Thickness(2, 0, 2, 10),
                Visibility = Visibility.Collapsed
            };
            StackPanel wifiCardStack = new StackPanel();
            Grid wifiHdr = new Grid { Margin = new Thickness(2, 0, 2, 6) };
            wifiHdr.Children.Add(new TextBlock
            {
                Text = "附近 Wi-Fi（点击已保存网络秒连）",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(190, 215, 226, 240))
            });
            TextBlock openWifiSys = new TextBlock
            {
                Text = "Wi-Fi 设置 ↗",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(240, 112, 204, 255)),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.Hand
            };
            openWifiSys.MouseLeftButtonUp += delegate { WifiHelper.OpenWifiSettings(); CloseAnimated(); };
            wifiHdr.Children.Add(openWifiSys);
            wifiCardStack.Children.Add(wifiHdr);

            ScrollViewer wifiScroll = new ScrollViewer
            {
                MaxHeight = 148,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            ModernUi.ApplySlimScrollBar(wifiScroll);
            _wifiListPanel = new StackPanel();
            wifiScroll.Content = _wifiListPanel;
            wifiCardStack.Children.Add(wifiScroll);
            _wifiListCard.Child = wifiCardStack;
            root.Children.Add(_wifiListCard);

            // 2. Real-time Master Volume Card
            Border volCard = new Border
            {
                CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(2, 0, 2, 12)
            };

            StackPanel volStack = new StackPanel();
            Grid volTop = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            volTop.Children.Add(new TextBlock
            {
                Text = "系统主音量",
                FontSize = 12,
                Foreground = new SolidColorBrush(Color.FromArgb(230, 240, 245, 252))
            });

            StackPanel volLinks = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            _volPct = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(250, 112, 204, 255)),
                Margin = new Thickness(0, 0, 10, 0)
            };
            volLinks.Children.Add(_volPct);

            TextBlock mixerLink = new TextBlock
            {
                Text = "合成器 ↗",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(185, 210, 222, 238)),
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };
            mixerLink.MouseLeftButtonUp += delegate
            {
                try { Process.Start("sndvol.exe"); } catch { Native.OpenUri("ms-settings:sound"); }
                CloseAnimated();
            };
            volLinks.Children.Add(mixerLink);
            volTop.Children.Add(volLinks);
            volStack.Children.Add(volTop);

            DockPanel volRow = new DockPanel();
            _muteBtn = new Border
            {
                Width = 32,
                Height = 32,
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 10, 0)
            };
            DockPanel.SetDock(_muteBtn, Dock.Left);

            _volIconTxt = new TextBlock
            {
                FontSize = 15,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.White
            };
            _muteBtn.Child = _volIconTxt;
            _muteBtn.MouseEnter += delegate { _muteBtn.Background = new SolidColorBrush(Color.FromArgb(56, 255, 255, 255)); };
            _muteBtn.MouseLeave += delegate { _muteBtn.Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)); };
            _muteBtn.MouseLeftButtonUp += delegate
            {
                CoreAudioHelper.ToggleMute();
                SyncLiveState();
                if (!CoreAudioHelper.IsMuted()) CoreAudioHelper.PlayVolumeFeedback();
                if (_onBarStateChanged != null) _onBarStateChanged();
            };
            volRow.Children.Add(_muteBtn);

            _volSlider = new ModernSlider(0, 100, 50) { VerticalAlignment = VerticalAlignment.Center };
            _volSlider.ValueChanged += delegate (double val)
            {
                if (_updatingUi) return;
                int v = (int)Math.Round(val);
                CoreAudioHelper.SetVolumePercent(v);
                _volPct.Text = v.ToString() + "%";
                _volIconTxt.Text = GetVolumeGlyph(v, false);
                if (_onBarStateChanged != null) _onBarStateChanged();
            };
            _volSlider.DragCompleted += delegate (double val)
            {
                if (_updatingUi) return;
                CoreAudioHelper.PlayVolumeFeedback();
            };
            volRow.Children.Add(_volSlider);
            volStack.Children.Add(volRow);

            volCard.Child = volStack;
            root.Children.Add(volCard);

            // 3. Bottom Utility Strip
            UniformGrid utils = new UniformGrid { Columns = 4 };
            AddUtilPill(utils, "声音设备", delegate { Native.OpenUri("ms-settings:sound"); CloseAnimated(); });
            AddUtilPill(utils, "通知中心", delegate { CloseAnimated(); Native.SendWinCombo(Native.VK_A); });
            AddUtilPill(utils, "任务管理器", delegate { try { Process.Start("taskmgr.exe"); } catch { } CloseAnimated(); });
            AddUtilPill(utils, "锁屏", delegate { CloseAnimated(); Native.LockWorkStation(); });
            root.Children.Add(utils);
        }

        private void UpdateWifiListVisibility()
        {
            if (_wifiExpanded)
            {
                PopulateWifiList();
                _wifiListCard.Visibility = Visibility.Visible;
            }
            else
            {
                _wifiListCard.Visibility = Visibility.Collapsed;
                _wifiListPanel.Children.Clear();
            }

            if (IsVisible)
            {
                UpdateLayout();
                _glass.UpdateClipGeometry();
                _glass.UpdateBackdropPosition(Left, Top);
            }
        }

        private void PopulateWifiList()
        {
            _wifiListPanel.Children.Clear();
            List<WifiNetworkItem> nets = WifiHelper.GetAvailableNetworks();
            if (nets.Count == 0)
            {
                _wifiListPanel.Children.Add(new TextBlock
                {
                    Text = "未发现无线网络（点击右上角打开 Wi-Fi 设置）",
                    FontSize = 11.2,
                    Foreground = new SolidColorBrush(Color.FromArgb(165, 210, 220, 235)),
                    Margin = new Thickness(4, 8, 4, 8)
                });
                return;
            }

            int maxShow = Math.Min(nets.Count, 12);
            for (int i = 0; i < maxShow; i++)
            {
                WifiNetworkItem net = nets[i];
                Border row = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(9, 6, 9, 6),
                    Margin = new Thickness(0, 1.5, 0, 1.5),
                    Cursor = Cursors.Hand,
                    Background = net.IsConnected
                        ? new SolidColorBrush(Color.FromArgb(72, 48, 152, 248))
                        : Brushes.Transparent
                };

                Grid g = new Grid();
                StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
                left.Children.Add(new TextBlock
                {
                    Text = net.Ssid,
                    FontSize = 11.8,
                    FontWeight = net.IsConnected ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = Brushes.White,
                    MaxWidth = 175,
                    TextTrimming = TextTrimming.CharacterEllipsis
                });
                if (net.IsSecured)
                {
                    left.Children.Add(new TextBlock
                    {
                        Text = " 🔒",
                        FontSize = 10,
                        Foreground = new SolidColorBrush(Color.FromArgb(150, 220, 228, 240)),
                        VerticalAlignment = VerticalAlignment.Center
                    });
                }
                g.Children.Add(left);

                string badge = net.IsConnected
                    ? string.Format("已连接 · {0}%", net.SignalPercent)
                    : (net.HasProfile
                        ? string.Format("可秒连 · {0}%", net.SignalPercent)
                        : string.Format("{0}%", net.SignalPercent));
                g.Children.Add(new TextBlock
                {
                    Text = badge,
                    FontSize = 10.5,
                    Foreground = net.IsConnected
                        ? new SolidColorBrush(Color.FromArgb(250, 128, 214, 255))
                        : new SolidColorBrush(Color.FromArgb(170, 210, 220, 235)),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Center
                });

                row.Child = g;
                row.MouseEnter += delegate
                {
                    if (!net.IsConnected) row.Background = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255));
                };
                row.MouseLeave += delegate
                {
                    if (!net.IsConnected) row.Background = Brushes.Transparent;
                };
                row.MouseLeftButtonUp += delegate
                {
                    if (net.IsConnected) return;
                    if (net.HasProfile && !string.IsNullOrEmpty(net.ProfileName))
                    {
                        WifiHelper.ConnectSavedProfile(net.ProfileName);
                        SyncLiveState();
                        if (_onBarStateChanged != null) _onBarStateChanged();
                        CloseAnimated();
                    }
                    else
                    {
                        WifiHelper.OpenWifiSettings();
                        CloseAnimated();
                    }
                };
                _wifiListPanel.Children.Add(row);
            }
        }

        private Border BuildQuickTile(string glyph, string title, string sub, out TextBlock titleTb, out TextBlock subTb, Action onClick)
        {
            Border b = new Border
            {
                CornerRadius = new CornerRadius(12),
                Margin = new Thickness(3),
                Padding = new Thickness(10, 9, 10, 9),
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                Cursor = Cursors.Hand
            };

            DockPanel dp = new DockPanel();
            TextBlock icon = new TextBlock
            {
                Text = glyph,
                FontSize = 16,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
            DockPanel.SetDock(icon, Dock.Left);
            dp.Children.Add(icon);

            StackPanel texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            titleTb = new TextBlock
            {
                Text = title,
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            texts.Children.Add(titleTb);

            subTb = new TextBlock
            {
                Text = sub,
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(185, 215, 224, 238)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            texts.Children.Add(subTb);

            dp.Children.Add(texts);
            b.Child = dp;
            b.MouseLeftButtonUp += delegate { onClick(); };
            return b;
        }

        private void AddUtilPill(Panel parent, string label, Action onClick)
        {
            Border b = new Border
            {
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(2.5),
                Padding = new Thickness(4, 7, 4, 7),
                Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromArgb(232, 236, 242, 250)),
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            b.MouseEnter += delegate { b.Background = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)); };
            b.MouseLeave += delegate { b.Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)); };
            b.MouseLeftButtonUp += delegate { onClick(); };
            parent.Children.Add(b);
        }

        private static string GetVolumeGlyph(int vol, bool muted)
        {
            if (muted || vol == 0) return "🔇";
            if (vol < 35) return "🔈";
            if (vol < 70) return "🔉";
            return "🔊";
        }

        private void SetTileHighlight(Border tile, bool active)
        {
            tile.Background = active
                ? (Brush)new LinearGradientBrush(Color.FromArgb(165, 38, 138, 236), Color.FromArgb(165, 68, 174, 250), 0)
                : new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            tile.BorderBrush = active
                ? new SolidColorBrush(Color.FromArgb(220, 125, 206, 255))
                : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
        }

        public void SyncLiveState()
        {
            _updatingUi = true;
            try
            {
                int vol = CoreAudioHelper.GetVolumePercent();
                bool muted = CoreAudioHelper.IsMuted();
                _volSlider.Value = vol;
                _volPct.Text = muted ? "静音" : (vol.ToString() + "%");
                _volIconTxt.Text = GetVolumeGlyph(vol, muted);

                NetworkStatusInfo net = WifiHelper.GetStatus();
                _wifiTitle.Text = net.IsWifi ? "Wi-Fi 网络" : "有线网络";
                _wifiSub.Text = net.IsConnected
                    ? (net.IsWifi ? string.Format("{0} ({1}%)", net.Name, net.SignalPercent) : net.Name)
                    : "未连接 · 点击选网";
                SetTileHighlight(_wifiTile, net.IsConnected);

                bool iconsHidden = !Native.AreDesktopIconsVisible();
                _desktopSub.Text = iconsHidden ? "已隐藏桌面图标" : "桌面图标显示中";
                SetTileHighlight(_desktopTile, iconsHidden);

                _nativeTbSub.Text = _cfg.HideNativeTaskbar ? "已隐藏系统任务栏" : "系统任务栏显示中";
                SetTileHighlight(_nativeTbTile, _cfg.HideNativeTaskbar);
            }
            finally { _updatingUi = false; }
        }

        public void OpenFromIcon(PopupAnchor anchor, bool expandWifi)
        {
            _isClosingAnim = false;
            _wifiExpanded = expandWifi;

            AppConfig panelCfg = new AppConfig
            {
                Theme = FrostTheme.Dark,
                OpacityPercent = 80,
                BlurStrength = _cfg.BlurStrength,
                CornerRadius = 20
            };
            _glass.ApplyAppearance(panelCfg, 20, 1.0);
            SyncLiveState();

            if (_wifiExpanded)
            {
                PopulateWifiList();
                _wifiListCard.Visibility = Visibility.Visible;
            }
            else
            {
                _wifiListCard.Visibility = Visibility.Collapsed;
                _wifiListPanel.Children.Clear();
            }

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
            _volSlider.UpdateVisual();

            double left, top, dx, dy;
            Point origin;
            PopupPositioner.ComputePosition(anchor, ActualWidth, ActualHeight, FrostedGlassHost.ShadowPad, 4.0, out left, out top, out origin, out dx, out dy);

            Left = Math.Round(left);
            Top = Math.Round(top);
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
            _glass.RenderTransformOrigin = origin;

            TimeSpan dur = TimeSpan.FromMilliseconds(_cfg.DynamicIsland ? 290 : 260);
            ModernUi.ApplyAnimationCache(_glass);
            IEasingFunction ease = _cfg.DynamicIsland
                ? (IEasingFunction)new BackEase { Amplitude = 0.24, EasingMode = EasingMode.EaseOut }
                : (IEasingFunction)new CubicEase { EasingMode = EasingMode.EaseOut };
            CubicEase fadeEase = new CubicEase { EasingMode = EasingMode.EaseOut };

            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(_cfg.DynamicIsland ? 0.62 : 0.55, 1.0, dur) { EasingFunction = ease });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(_cfg.DynamicIsland ? 0.48 : 0.42, 1.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0.0, dur) { EasingFunction = ease });
            DoubleAnimation fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(175)) { EasingFunction = fadeEase };
            fadeIn.Completed += delegate { if (!_isClosingAnim) _glass.CacheMode = null; };
            _glass.BeginAnimation(UIElement.OpacityProperty, fadeIn);

            Activate();
        }

        public void CloseAnimated()
        {
            if (!IsVisible || _isClosingAnim) return;
            _isClosingAnim = true;
            ModernUi.ApplyAnimationCache(_glass);

            TimeSpan dur = TimeSpan.FromMilliseconds(160);
            CubicEase easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };

            DoubleAnimation op = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = easeIn };
            op.Completed += delegate
            {
                if (_isClosingAnim)
                {
                    _isClosingAnim = false;
                    _glass.CacheMode = null;
                    Hide();
                    _wifiListPanel.Children.Clear();
                }
            };

            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, dur) { EasingFunction = easeIn });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.55, dur) { EasingFunction = easeIn });
            _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(20.0, dur) { EasingFunction = easeIn });
            _glass.BeginAnimation(UIElement.OpacityProperty, op);
        }
    }
}

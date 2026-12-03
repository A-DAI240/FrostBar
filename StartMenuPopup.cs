using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FrostBar
{
    /// <summary>
    /// Frosted-glass Start menu anchored to FrostBar's own Start button, so
    /// opening Start no longer drops the native Windows 10 menu in the
    /// bottom-left corner next to a centered floating bar. Shows pinned /
    /// running apps first, then every Start Menu shortcut with instant
    /// search, plus settings / files / power actions. The native menu stays
    /// one click away in the footer (and via the settings toggle).
    /// </summary>
    public class StartMenuPopup : Window
    {
        private class StartEntry
        {
            public string Name;
            public string Path;          // shortcut or exe path
            public DockItemView Dock;    // non-null for pinned / running apps
            public bool IsRunning { get { return Dock != null && Dock.IsRunning; } }
        }

        private AppConfig _cfg;
        private Action<DockItemView> _onDockItemClick;
        private Action _onOpenNativeStart;

        private FrostedGlassHost _glass;
        private ScaleTransform _scale;
        private TranslateTransform _translate;
        private TextBox _searchBox;
        private TextBlock _searchHint;
        private Border _searchWrap;
        private TextBlock _pinnedLabel;
        private TextBlock _allLabel;
        private WrapPanel _pinnedGrid;
        private StackPanel _allList;
        private ScrollViewer _allScroll;
        private bool _isClosingAnim = false;
        private bool _suppressDeactivate = false;

        private List<StartEntry> _pinned = new List<StartEntry>();
        private List<StartEntry> _all = new List<StartEntry>();
        private StartEntry _firstMatch;

        private Brush _fg = Brushes.White;
        private Brush _muted = Brushes.LightGray;
        private Brush _tileBg = Brushes.Transparent;
        private Brush _hoverBg = Brushes.Transparent;
        private Brush _tileBorder = Brushes.Transparent;

        public bool IsShowingOrOpen { get { return IsVisible && !_isClosingAnim; } }

        public StartMenuPopup(AppConfig cfg, Action<DockItemView> onDockItemClick, Action onOpenNativeStart)
        {
            _cfg = cfg;
            _onDockItemClick = onDockItemClick;
            _onOpenNativeStart = onOpenNativeStart;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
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
                if (IsVisible && !_isClosingAnim && !_suppressDeactivate) CloseAnimated();
            };

            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) CloseAnimated();
                else if (e.Key == Key.Enter && _firstMatch != null)
                {
                    e.Handled = true;
                    Launch(_firstMatch);
                }
            };
        }

        private void BuildUi()
        {
            _glass = new FrostedGlassHost { InnerPadding = new Thickness(16, 14, 16, 14) };
            _scale = new ScaleTransform(1.0, 1.0);
            _translate = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_scale);
            tg.Children.Add(_translate);
            _glass.RenderTransformOrigin = new Point(0.5, 1.0);
            _glass.RenderTransform = tg;
            Content = _glass;

            StackPanel root = new StackPanel { Width = 548 };
            _glass.Child = root;

            // Search row
            _searchWrap = new Border
            {
                Height = 34,
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 0, 12, 0),
                Margin = new Thickness(0, 0, 0, 12)
            };
            Grid sg = new Grid();
            _searchHint = new TextBlock
            {
                Text = "🔍 搜索应用…（回车打开第一个结果）",
                FontSize = 12,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _searchBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                CaretBrush = Brushes.White,
                FontSize = 13,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _searchBox.TextChanged += delegate
            {
                _searchHint.Visibility = string.IsNullOrEmpty(_searchBox.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
                Render();
            };
            sg.Children.Add(_searchHint);
            sg.Children.Add(_searchBox);
            _searchWrap.Child = sg;
            root.Children.Add(_searchWrap);

            _pinnedLabel = MakeSectionLabel("固定与运行中");
            root.Children.Add(_pinnedLabel);
            _pinnedGrid = new WrapPanel { Orientation = Orientation.Horizontal, Width = 548 };
            root.Children.Add(_pinnedGrid);

            _allLabel = MakeSectionLabel("全部应用");
            _allLabel.Margin = new Thickness(2, 12, 0, 6);
            root.Children.Add(_allLabel);

            _allList = new StackPanel { Width = 532 };
            _allScroll = new ScrollViewer
            {
                MaxHeight = 288,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _allList
            };
            ModernUi.ApplySlimScrollBar(_allScroll);
            root.Children.Add(_allScroll);

            // Footer: user + quick actions + power
            Grid foot = new Grid { Margin = new Thickness(2, 14, 0, 0) };
            StackPanel left = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border avatar = new Border
            {
                Width = 30,
                Height = 30,
                CornerRadius = new CornerRadius(15),
                Background = new LinearGradientBrush(Color.FromArgb(235, 74, 168, 255), Color.FromArgb(235, 38, 108, 232), 45),
                Child = new TextBlock
                {
                    Text = string.IsNullOrEmpty(Environment.UserName) ? "?" : Environment.UserName.Substring(0, 1).ToUpper(),
                    FontSize = 13,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            left.Children.Add(avatar);
            left.Children.Add(new TextBlock
            {
                Text = Environment.UserName,
                FontSize = 12.5,
                FontWeight = FontWeights.Medium,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(9, 0, 0, 0)
            });
            foot.Children.Add(left);

            StackPanel right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            right.Children.Add(MakeFooterButton("📁 文件", delegate
            {
                Hide();
                Native.OpenUri(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            }));
            right.Children.Add(MakeFooterButton("⚙ 设置", delegate
            {
                Hide();
                Native.OpenUri("ms-settings:");
            }));
            right.Children.Add(MakeFooterButton("原生菜单", delegate
            {
                Hide();
                if (_onOpenNativeStart != null) _onOpenNativeStart();
            }));
            right.Children.Add(MakeFooterButton("⏻ 电源", ShowPowerMenu));
            foot.Children.Add(right);
            root.Children.Add(foot);
        }

        private TextBlock MakeSectionLabel(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(2, 0, 0, 6)
            };
        }

        private Border MakeFooterButton(string text, Action onClick)
        {
            Border btn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(6, 0, 0, 0),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = text, FontSize = 11.5, Foreground = Brushes.White }
            };
            btn.MouseEnter += delegate { btn.Background = new SolidColorBrush(Color.FromArgb(62, 255, 255, 255)); };
            btn.MouseLeave += delegate { btn.Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)); };
            btn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                onClick();
            };
            return btn;
        }

        private void ShowPowerMenu()
        {
            _suppressDeactivate = true;
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            ModernUi.AddMenuItem(menu, "🌙 睡眠", delegate
            {
                Hide();
                try { System.Windows.Forms.Application.SetSuspendState(System.Windows.Forms.PowerState.Suspend, false, false); }
                catch { }
            });
            ModernUi.AddMenuItem(menu, "🔒 锁定", delegate
            {
                Hide();
                try { Process.Start("rundll32.exe", "user32.dll,LockWorkStation"); } catch { }
            });
            ModernUi.AddMenuItem(menu, "↩ 注销", delegate { ConfirmPower("注销", "shutdown.exe", "/l"); });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "↻ 重启", delegate { ConfirmPower("重启", "shutdown.exe", "/r /t 0"); });
            ModernUi.AddMenuItem(menu, "⏻ 关机", delegate { ConfirmPower("关机", "shutdown.exe", "/s /t 0"); });
            menu.Closed += delegate { _suppressDeactivate = false; };
            menu.PlacementTarget = this;
            menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            menu.IsOpen = true;
        }

        private void ConfirmPower(string label, string exe, string args)
        {
            _suppressDeactivate = true;
            MessageBoxResult answer = MessageBox.Show(
                "确定要" + label + "吗？未保存的工作可能会丢失。",
                label, MessageBoxButton.OKCancel, MessageBoxImage.Warning);
            _suppressDeactivate = false;
            if (answer != MessageBoxResult.OK) return;
            Hide();
            try { Process.Start(exe, args); } catch { }
        }

        private void LoadApps(List<DockItemView> items)
        {
            _pinned = new List<StartEntry>();
            _all = new List<StartEntry>();
            HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (items != null)
            {
                // Running first, then pinned-only, mirroring the bar order.
                for (int pass = 0; pass < 2; pass++)
                {
                    for (int i = 0; i < items.Count; i++)
                    {
                        DockItemView it = items[i];
                        if (pass == 0 && !it.IsRunning) continue;
                        if (pass == 1 && it.IsRunning) continue;
                        if (string.IsNullOrEmpty(it.DisplayName)) continue;
                        StartEntry entry = new StartEntry { Name = it.DisplayName, Path = it.ExePath, Dock = it };
                        _pinned.Add(entry);
                        seenNames.Add(it.DisplayName);
                        if (!string.IsNullOrEmpty(it.ExePath)) seenPaths.Add(it.ExePath);
                    }
                }
            }

            List<StartEntry> shortcuts = new List<StartEntry>();
            string[] roots = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
                Environment.GetFolderPath(Environment.SpecialFolder.StartMenu)
            };
            for (int r = 0; r < roots.Length; r++)
            {
                if (string.IsNullOrEmpty(roots[r])) continue;
                string programs = Path.Combine(roots[r], "Programs");
                if (!Directory.Exists(programs)) continue;
                string[] links;
                try { links = Directory.GetFiles(programs, "*.lnk", SearchOption.AllDirectories); }
                catch { continue; }
                for (int i = 0; i < links.Length; i++)
                {
                    string name = Path.GetFileNameWithoutExtension(links[i]);
                    if (string.IsNullOrEmpty(name)) continue;
                    string lower = name.ToLowerInvariant();
                    if (lower.Contains("uninstall") || name.Contains("卸载")) continue;
                    if (seenNames.Contains(name) || seenPaths.Contains(links[i])) continue;
                    seenNames.Add(name);
                    seenPaths.Add(links[i]);
                    shortcuts.Add(new StartEntry { Name = name, Path = links[i] });
                }
            }
            shortcuts.Sort(delegate (StartEntry a, StartEntry b)
            {
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
            _all.AddRange(_pinned);
            _all.AddRange(shortcuts);
        }

        public void OpenNear(List<DockItemView> items, PopupAnchor anchor)
        {
            _isClosingAnim = false;
            _suppressDeactivate = false;
            LoadApps(items);

            bool light = _cfg.IsLightTheme;
            _fg = new SolidColorBrush(light ? Color.FromArgb(245, 24, 28, 36) : Color.FromArgb(248, 244, 248, 253));
            _muted = new SolidColorBrush(light ? Color.FromArgb(190, 70, 80, 96) : Color.FromArgb(185, 196, 212, 232));
            _tileBg = new SolidColorBrush(light ? Color.FromArgb(26, 0, 0, 0) : Color.FromArgb(22, 255, 255, 255));
            _hoverBg = new SolidColorBrush(light ? Color.FromArgb(44, 0, 0, 0) : Color.FromArgb(48, 255, 255, 255));
            _tileBorder = new SolidColorBrush(light ? Color.FromArgb(30, 0, 0, 0) : Color.FromArgb(34, 255, 255, 255));
            _fg.Freeze(); _muted.Freeze(); _tileBg.Freeze(); _hoverBg.Freeze(); _tileBorder.Freeze();

            _searchWrap.Background = _tileBg;
            _searchWrap.BorderBrush = _tileBorder;
            _searchHint.Foreground = _muted;
            _searchBox.Foreground = _fg;
            _searchBox.CaretBrush = _fg;
            _pinnedLabel.Foreground = _muted;
            _allLabel.Foreground = _muted;

            AppConfig panelCfg = new AppConfig
            {
                Theme = _cfg.Theme,
                OpacityPercent = Math.Max(58, _cfg.OpacityPercent),
                BlurStrength = Math.Max(22, _cfg.BlurStrength),
                CornerRadius = Math.Max(16, _cfg.CornerRadius)
            };
            _glass.ApplyAppearance(panelCfg, panelCfg.CornerRadius, 1.0);

            _searchBox.Text = "";
            Render();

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
            PopupPositioner.ComputePosition(anchor, ActualWidth, ActualHeight,
                FrostedGlassHost.ShadowPad, 4.0, out left, out top, out origin, out dx, out dy);
            Left = Math.Round(left);
            Top = Math.Round(top);
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
            _glass.RenderTransformOrigin = origin;

            TimeSpan dur = TimeSpan.FromMilliseconds(210);
            BackEase spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.12 };
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.35, 1.0, dur) { EasingFunction = spring });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, 1.0, dur) { EasingFunction = spring });
            _translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0.0, dur) { EasingFunction = ease });
            _glass.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = ease });

            Activate();
            _searchBox.Focus();
        }

        private void Render()
        {
            _pinnedGrid.Children.Clear();
            _allList.Children.Clear();
            _firstMatch = null;
            string q = (_searchBox.Text ?? "").Trim();
            bool searching = q.Length > 0;

            _pinnedLabel.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            _pinnedGrid.Visibility = searching ? Visibility.Collapsed : Visibility.Visible;
            _allLabel.Text = searching ? "搜索结果" : "全部应用";

            if (!searching)
            {
                int limit = Math.Min(_pinned.Count, 18);
                for (int i = 0; i < limit; i++)
                    _pinnedGrid.Children.Add(BuildTile(_pinned[i]));
                if (_pinned.Count == 0)
                {
                    _pinnedGrid.Children.Add(new TextBlock
                    {
                        Text = "暂无固定或运行中的应用",
                        FontSize = 11.5,
                        Foreground = _muted,
                        Margin = new Thickness(4, 8, 4, 8)
                    });
                }
            }

            int shown = 0;
            for (int i = 0; i < _all.Count && shown < 140; i++)
            {
                StartEntry entry = _all[i];
                if (searching && entry.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (_firstMatch == null) _firstMatch = entry;
                _allList.Children.Add(BuildRow(entry));
                shown++;
            }
            if (shown == 0)
            {
                _allList.Children.Add(new TextBlock
                {
                    Text = "没有找到匹配的应用",
                    FontSize = 12,
                    Foreground = _muted,
                    Margin = new Thickness(6, 16, 6, 16)
                });
            }
        }

        private ImageSource EntryIcon(StartEntry entry)
        {
            if (entry.Dock != null && entry.Dock.IconImage != null && entry.Dock.IconImage.Source != null)
                return entry.Dock.IconImage.Source;
            return HighResIconCache.GetIcon("fs:" + entry.Path, entry.Path, IntPtr.Zero, true);
        }

        private UIElement BuildTile(StartEntry entry)
        {
            Border tile = new Border
            {
                Width = 84,
                Height = 80,
                Margin = new Thickness(3),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(5, 9, 5, 5),
                Background = _tileBg,
                BorderBrush = _tileBorder,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = entry.Name
            };
            StackPanel sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            Image img = new Image
            {
                Width = 34,
                Height = 34,
                Source = EntryIcon(entry),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            sp.Children.Add(img);
            sp.Children.Add(new TextBlock
            {
                Text = entry.Name,
                FontSize = 11,
                Foreground = _fg,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 74,
                Margin = new Thickness(0, 5, 0, 0)
            });
            if (entry.IsRunning)
            {
                sp.Children.Add(new Border
                {
                    Width = 14,
                    Height = 2.6,
                    CornerRadius = new CornerRadius(1.3),
                    Background = new SolidColorBrush(Color.FromArgb(235, 96, 196, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 3, 0, 0)
                });
            }
            tile.Child = sp;
            tile.MouseEnter += delegate { tile.Background = _hoverBg; };
            tile.MouseLeave += delegate { tile.Background = _tileBg; };
            tile.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Launch(entry);
            };
            return tile;
        }

        private UIElement BuildRow(StartEntry entry)
        {
            Border row = new Border
            {
                Height = 40,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 1, 6, 1),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = entry.Name
            };
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Image img = new Image { Width = 26, Height = 26, Source = EntryIcon(entry), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            sp.Children.Add(img);
            sp.Children.Add(new TextBlock
            {
                Text = entry.Name,
                FontSize = 12.5,
                Foreground = _fg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(11, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 420
            });
            if (entry.IsRunning)
            {
                sp.Children.Add(new TextBlock
                {
                    Text = "运行中",
                    FontSize = 10.5,
                    Foreground = new SolidColorBrush(Color.FromArgb(235, 96, 196, 255)),
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(9, 0, 0, 0)
                });
            }
            row.Child = sp;
            row.MouseEnter += delegate { row.Background = _hoverBg; };
            row.MouseLeave += delegate { row.Background = Brushes.Transparent; };
            row.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Launch(entry);
            };
            return row;
        }

        private void Launch(StartEntry entry)
        {
            Hide();
            if (entry.Dock != null && _onDockItemClick != null)
                _onDockItemClick(entry.Dock);
            else if (!string.IsNullOrEmpty(entry.Path))
                Native.OpenUri(entry.Path);
        }

        public void CloseAnimated()
        {
            if (!IsVisible || _isClosingAnim) return;
            _isClosingAnim = true;
            TimeSpan dur = TimeSpan.FromMilliseconds(150);
            CubicEase easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation op = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeIn };
            op.Completed += delegate
            {
                if (_isClosingAnim)
                {
                    _isClosingAnim = false;
                    Hide();
                }
            };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.35, dur) { EasingFunction = easeIn });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, dur) { EasingFunction = easeIn });
            _glass.BeginAnimation(UIElement.OpacityProperty, op);
        }
    }
}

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
using System.Windows.Threading;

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
            public string Folder;        // Start Menu subfolder name, if any
            public string FolderPath;
            public DateTime AddedTime;   // shortcut write time (recently added)
            public bool IsRunning { get { return Dock != null && Dock.IsRunning; } }
        }

        private AppConfig _cfg;
        private Action<DockItemView> _onDockItemClick;
        private Action _onOpenNativeStart;
        private Action<string> _onTogglePin;
        private Func<string, bool> _isPinned;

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
        private ScrollViewer _tileScroll;
        private bool _isClosingAnim = false;
        private bool _suppressDeactivate = false;

        private List<StartEntry> _pinned = new List<StartEntry>();
        private List<StartEntry> _all = new List<StartEntry>();
        private StartEntry _firstMatch;
        private readonly HashSet<string> _expandedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private static List<StartEntry> _shortcutCache;
        private static DateTime _shortcutCacheTime = DateTime.MinValue;
        private int _renderToken = 0;
        private List<Func<UIElement>> _pendingBuilders;
        private int _pendingIndex;
        private DispatcherTimer _searchTimer;
        private bool _suppressSearchRender = false;

        private Brush _fg = Brushes.White;
        private Brush _muted = Brushes.LightGray;
        private Brush _tileBg = Brushes.Transparent;
        private Brush _hoverBg = Brushes.Transparent;
        private Brush _tileBorder = Brushes.Transparent;

        public bool IsShowingOrOpen { get { return IsVisible && !_isClosingAnim; } }

        public StartMenuPopup(AppConfig cfg, Action<DockItemView> onDockItemClick, Action onOpenNativeStart,
            Action<string> onTogglePin, Func<string, bool> isPinned)
        {
            _cfg = cfg;
            _onDockItemClick = onDockItemClick;
            _onOpenNativeStart = onOpenNativeStart;
            _onTogglePin = onTogglePin;
            _isPinned = isPinned;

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

            StackPanel root = new StackPanel { Width = 780 };
            _glass.Child = root;

            // Search row (top, like typing in the native menu)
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
            _searchTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(90) };
            _searchTimer.Tick += delegate { _searchTimer.Stop(); Render(); };
            _searchBox.TextChanged += delegate
            {
                _searchHint.Visibility = string.IsNullOrEmpty(_searchBox.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
                if (_suppressSearchRender) return;
                _searchTimer.Stop();
                _searchTimer.Start();
            };
            sg.Children.Add(_searchHint);
            sg.Children.Add(_searchBox);
            _searchWrap.Child = sg;
            root.Children.Add(_searchWrap);

            // Native Windows 10 layout: icon rail | A-Z app list | tiles
            Grid body = new Grid();
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(54) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(318) });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left icon rail: user on top, folders/settings/power at bottom
            Grid rail = new Grid { Margin = new Thickness(0, 2, 10, 0) };
            Border avatar = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(17),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Background = new LinearGradientBrush(Color.FromArgb(235, 74, 168, 255), Color.FromArgb(235, 38, 108, 232), 45),
                ToolTip = Environment.UserName,
                Child = new TextBlock
                {
                    Text = string.IsNullOrEmpty(Environment.UserName) ? "?" : Environment.UserName.Substring(0, 1).ToUpper(),
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            rail.Children.Add(avatar);
            StackPanel railBtns = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            railBtns.Children.Add(MakeRailButton("📁", "文件资源管理器", delegate
            {
                Hide();
                Native.OpenUri(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile));
            }));
            railBtns.Children.Add(MakeRailButton("📄", "文档", delegate
            {
                Hide();
                Native.OpenUri(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments));
            }));
            railBtns.Children.Add(MakeRailButton("🖼", "图片", delegate
            {
                Hide();
                Native.OpenUri(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures));
            }));
            railBtns.Children.Add(MakeRailButton("⚙", "设置", delegate
            {
                Hide();
                Native.OpenUri("ms-settings:");
            }));
            railBtns.Children.Add(MakeRailButton("⏻", "电源", ShowPowerMenu));
            rail.Children.Add(railBtns);
            Grid.SetColumn(rail, 0);
            body.Children.Add(rail);

            // Middle: alphabetical all-apps list with letter group headers
            StackPanel listCol = new StackPanel { Margin = new Thickness(0, 0, 14, 0) };
            _allLabel = MakeSectionLabel("全部应用");
            listCol.Children.Add(_allLabel);
            _allList = new StackPanel { Width = 292 };
            _allScroll = new ScrollViewer
            {
                Height = 512,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _allList
            };
            ModernUi.ApplySlimScrollBar(_allScroll);
            _allScroll.ScrollChanged += delegate
            {
                if (_pendingBuilders == null || _pendingIndex >= _pendingBuilders.Count) return;
                if (_allScroll.VerticalOffset < _allScroll.ScrollableHeight - 240) return;
                int end = Math.Min(_pendingBuilders.Count, _pendingIndex + 56);
                for (int i = _pendingIndex; i < end; i++)
                    _allList.Children.Add(_pendingBuilders[i]());
                _pendingIndex = end;
            };
            listCol.Children.Add(_allScroll);
            Grid.SetColumn(listCol, 1);
            body.Children.Add(listCol);

            // Right: pinned / running tiles, like the native tile area
            StackPanel tileCol = new StackPanel();
            _pinnedLabel = MakeSectionLabel("固定与运行中");
            tileCol.Children.Add(_pinnedLabel);
            _pinnedGrid = new WrapPanel { Orientation = Orientation.Horizontal, Width = 384 };
            _tileScroll = new ScrollViewer
            {
                Height = 512,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Content = _pinnedGrid
            };
            ModernUi.ApplySlimScrollBar(_tileScroll);
            tileCol.Children.Add(_tileScroll);
            Grid.SetColumn(tileCol, 2);
            body.Children.Add(tileCol);

            root.Children.Add(body);

            // Footer: native menu fallback stays one click away
            TextBlock nativeLink = new TextBlock
            {
                Text = "打开原生开始菜单",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(200, 140, 205, 255)),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 10, 2, 0)
            };
            nativeLink.MouseLeftButtonUp += delegate
            {
                Hide();
                if (_onOpenNativeStart != null) _onOpenNativeStart();
            };
            root.Children.Add(nativeLink);
        }

        private Border MakeRailButton(string glyph, string tip, Action onClick)
        {
            Border btn = new Border
            {
                Width = 42,
                Height = 42,
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 3, 0, 3),
                HorizontalAlignment = HorizontalAlignment.Center,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                ToolTip = tip,
                Child = new TextBlock
                {
                    Text = glyph,
                    FontSize = 17,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.MouseEnter += delegate { btn.Background = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)); };
            btn.MouseLeave += delegate { btn.Background = Brushes.Transparent; };
            btn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                onClick();
            };
            return btn;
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
            if (_shortcutCache != null && (DateTime.Now - _shortcutCacheTime).TotalMinutes < 5)
            {
                for (int i = 0; i < _shortcutCache.Count; i++)
                {
                    StartEntry cached = _shortcutCache[i];
                    if (seenNames.Contains(cached.Name) || seenPaths.Contains(cached.Path)) continue;
                    seenNames.Add(cached.Name);
                    seenPaths.Add(cached.Path);
                    shortcuts.Add(cached);
                }
                FinishLoadApps(shortcuts);
                return;
            }
            List<StartEntry> scanned = new List<StartEntry>();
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
                    if (seenPaths.Contains(links[i])) continue;
                    seenPaths.Add(links[i]);
                    string parent = Path.GetDirectoryName(links[i]);
                    bool inSubfolder = !string.Equals(parent, programs, StringComparison.OrdinalIgnoreCase);
                    DateTime added = DateTime.MinValue;
                    try { added = File.GetLastWriteTime(links[i]); } catch { }
                    scanned.Add(new StartEntry
                    {
                        Name = name,
                        Path = links[i],
                        Folder = inSubfolder ? Path.GetFileName(parent) : null,
                        FolderPath = inSubfolder ? parent : null,
                        AddedTime = added
                    });
                }
            }
            _shortcutCache = scanned;
            _shortcutCacheTime = DateTime.Now;
            for (int i = 0; i < scanned.Count; i++)
            {
                if (seenNames.Contains(scanned[i].Name)) continue;
                seenNames.Add(scanned[i].Name);
                shortcuts.Add(scanned[i]);
            }
            FinishLoadApps(shortcuts);
        }

        private void FinishLoadApps(List<StartEntry> shortcuts)
        {
            _all.AddRange(_pinned);
            _all.AddRange(shortcuts);
            _all.Sort(delegate (StartEntry a, StartEntry b)
            {
                int byLetter = GroupLetter(a.Name).CompareTo(GroupLetter(b.Name));
                if (byLetter != 0) return byLetter;
                return string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase);
            });
        }

        // Warm the shortcut cache shortly after startup so the first
        // Start-menu open does not pay the enumeration cost.
        public void Preload(List<DockItemView> items)
        {
            try { LoadApps(items); } catch { }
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

            _suppressSearchRender = true;
            _searchBox.Text = "";
            _suppressSearchRender = false;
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

            // GPU texture cache during the bloom, like the desktop drawer,
            // so the whole panel scales as one texture instead of
            // re-laying-out hundreds of rows every frame.
            PresentationSource ps = PresentationSource.FromVisual(this);
            double dpiScale = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            _glass.CacheMode = new BitmapCache { RenderAtScale = 1.0, EnableClearType = true };

            TimeSpan dur = TimeSpan.FromMilliseconds(260);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, 1.0, dur) { EasingFunction = ease });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.42, 1.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0.0, dur) { EasingFunction = ease });
            DoubleAnimation fade = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
            fade.Completed += delegate { if (!_isClosingAnim) _glass.CacheMode = null; };
            _glass.BeginAnimation(UIElement.OpacityProperty, fade);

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

            _allLabel.Text = searching ? "搜索结果" : "全部应用";
            _pinnedLabel.Text = searching ? "匹配的固定/运行中" : "固定与运行中";

            int tileShown = 0;
            for (int i = 0; i < _pinned.Count && tileShown < 24; i++)
            {
                if (searching && _pinned[i].Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                _pinnedGrid.Children.Add(BuildTile(_pinned[i]));
                tileShown++;
            }
            if (tileShown == 0)
            {
                _pinnedGrid.Children.Add(new TextBlock
                {
                    Text = searching ? "无匹配项" : "暂无固定或运行中的应用",
                    FontSize = 11.5,
                    Foreground = _muted,
                    Margin = new Thickness(4, 8, 4, 8)
                });
            }

            int shown = 0;
            // Build list rows in chunks: the first screenful appears
            // immediately, the rest stream in on idle frames instead of
            // blocking the open animation.
            List<Func<UIElement>> builders = new List<Func<UIElement>>();
            if (!searching)
            {
                // Recently added, like the top of the native menu
                List<StartEntry> recent = new List<StartEntry>();
                for (int i = 0; i < _all.Count; i++)
                    if (_all[i].Dock == null && _all[i].AddedTime > DateTime.Now.AddDays(-45))
                        recent.Add(_all[i]);
                recent.Sort(delegate (StartEntry a, StartEntry b) { return b.AddedTime.CompareTo(a.AddedTime); });
                if (recent.Count > 0)
                {
                    builders.Add(delegate { return MakeGroupHeader("最近添加", true); });
                    int rLimit = Math.Min(3, recent.Count);
                    for (int i = 0; i < rLimit; i++)
                    {
                        StartEntry recentEntry = recent[i];
                        builders.Add(delegate { return BuildRow(recentEntry); });
                    }
                }
            }

            // Display items: loose entries plus one expandable row per
            // Start Menu subfolder, interleaved alphabetically.
            List<object> display = new List<object>();
            Dictionary<string, List<StartEntry>> folders = new Dictionary<string, List<StartEntry>>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < _all.Count; i++)
            {
                StartEntry entry = _all[i];
                if (searching && entry.Name.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) continue;
                if (_firstMatch == null) _firstMatch = entry;
                if (!searching && !string.IsNullOrEmpty(entry.Folder))
                {
                    List<StartEntry> group;
                    if (!folders.TryGetValue(entry.Folder, out group))
                    {
                        group = new List<StartEntry>();
                        folders[entry.Folder] = group;
                        display.Add(entry.Folder);
                    }
                    group.Add(entry);
                }
                else
                {
                    display.Add(entry);
                }
            }
            display.Sort(delegate (object a, object b)
            {
                string na = a is string ? (string)a : ((StartEntry)a).Name;
                string nb = b is string ? (string)b : ((StartEntry)b).Name;
                int byLetter = GroupLetter(na).CompareTo(GroupLetter(nb));
                if (byLetter != 0) return byLetter;
                return string.Compare(na, nb, StringComparison.CurrentCultureIgnoreCase);
            });

            char lastLetter = '\0';
            for (int i = 0; i < display.Count && shown < 260; i++)
            {
                string displayName = display[i] is string ? (string)display[i] : ((StartEntry)display[i]).Name;
                char letter = GroupLetter(displayName);
                if (letter != lastLetter)
                {
                    lastLetter = letter;
                    string letterText = letter.ToString();
                    bool firstHeader = (shown == 0 && searching);
                    builders.Add(delegate { return MakeGroupHeader(letterText, firstHeader); });
                }
                if (display[i] is string)
                {
                    string folder = (string)display[i];
                    List<StartEntry> group = folders[folder];
                    builders.Add(delegate { return BuildFolderRow(folder, group); });
                    shown++;
                    if (_expandedFolders.Contains(folder))
                    {
                        for (int j = 0; j < group.Count; j++)
                        {
                            StartEntry child = group[j];
                            builders.Add(delegate { return BuildRow(child, true); });
                            shown++;
                        }
                    }
                }
                else
                {
                    StartEntry rowEntry = (StartEntry)display[i];
                    builders.Add(delegate { return BuildRow(rowEntry); });
                    shown++;
                }
            }
            if (shown == 0)
            {
                builders.Add(delegate
                {
                    return new TextBlock
                    {
                        Text = "没有找到匹配的应用",
                        FontSize = 12,
                        Foreground = _muted,
                        Margin = new Thickness(6, 16, 6, 16)
                    };
                });
            }

            int token = ++_renderToken;
            _pendingBuilders = builders;
            _pendingIndex = 0;
            int firstChunk = Math.Min(56, builders.Count);
            for (int i = 0; i < firstChunk; i++)
                _allList.Children.Add(builders[i]());
            _pendingIndex = firstChunk;
            if (builders.Count > firstChunk)
                QueueRenderChunk(builders, firstChunk, token);
        }

        private void QueueRenderChunk(List<Func<UIElement>> builders, int start, int token)
        {
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                if (token != _renderToken || !IsVisible) return;
                int end = Math.Min(builders.Count, start + 56);
                for (int i = start; i < end; i++)
                    _allList.Children.Add(builders[i]());
                _pendingIndex = end;
                // Auto-render only the first ~3 screens; the rest load
                // on scroll so frequent open/close stays light.
                if (end < builders.Count && end < 168)
                    QueueRenderChunk(builders, end, token);
            }));
        }

        private TextBlock MakeGroupHeader(string text, bool first)
        {
            return new TextBlock
            {
                Text = text,
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(235, 110, 200, 255)),
                Margin = new Thickness(8, first ? 2 : 12, 0, 3)
            };
        }

        private UIElement BuildFolderRow(string folder, List<StartEntry> group)
        {
            bool expanded = _expandedFolders.Contains(folder);
            Border row = new Border
            {
                Height = 40,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 1, 6, 1),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = folder
            };
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            string folderPath = group.Count > 0 ? group[0].FolderPath : null;
            Image img = new Image
            {
                Width = 26,
                Height = 26,
                Source = HighResIconCache.GetIcon("fs:" + folderPath, folderPath, IntPtr.Zero, false),
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            sp.Children.Add(img);
            sp.Children.Add(new TextBlock
            {
                Text = folder,
                FontSize = 12.5,
                Foreground = _fg,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(11, 0, 0, 0),
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 190
            });
            sp.Children.Add(new TextBlock
            {
                Text = expanded ? "⌃" : "⌄",
                FontSize = 13,
                Foreground = _muted,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0)
            });
            row.Child = sp;
            row.MouseEnter += delegate { row.Background = _hoverBg; };
            row.MouseLeave += delegate { row.Background = Brushes.Transparent; };
            row.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                double offset = _allScroll.VerticalOffset;
                if (expanded) _expandedFolders.Remove(folder);
                else _expandedFolders.Add(folder);
                Render();
                _allScroll.ScrollToVerticalOffset(offset);
            };
            return row;
        }

        // Group letter like the native menu: A-Z for Latin names, pinyin
        // initial for Chinese names, '#' for everything else.
        private static char GroupLetter(string name)
        {
            if (string.IsNullOrEmpty(name)) return '#';
            char c = name[0];
            if ((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z'))
                return char.ToUpper(c);
            if (c < 0x4E00 || c > 0x9FFF) return '#';
            try
            {
                byte[] bytes = System.Text.Encoding.GetEncoding("GB2312").GetBytes(name.Substring(0, 1));
                if (bytes.Length < 2) return '#';
                int code = (bytes[0] - 0xA1) * 94 + (bytes[1] - 0xA1);
                int[] bounds = new int[]
                {
                    45217, 45253, 45761, 46318, 46826, 47010, 47297, 47614,
                    48119, 49062, 49324, 49896, 50371, 50614, 50622, 50906,
                    51387, 51446, 52218, 52698, 52980, 53689, 54481
                };
                char[] letters = new char[]
                {
                    'A', 'B', 'C', 'D', 'E', 'F', 'G', 'H', 'J', 'K', 'L',
                    'M', 'N', 'O', 'P', 'Q', 'R', 'S', 'T', 'W', 'X', 'Y', 'Z'
                };
                for (int i = bounds.Length - 1; i >= 0; i--)
                    if (code >= bounds[i]) return letters[i];
                return '#';
            }
            catch { return '#'; }
        }

        private ImageSource EntryIcon(StartEntry entry)
        {
            return EntryIcon(entry, true);
        }

        private ImageSource EntryIcon(StartEntry entry, bool jumbo)
        {
            if (entry.Dock != null && entry.Dock.IconImage != null && entry.Dock.IconImage.Source != null)
                return entry.Dock.IconImage.Source;
            // List rows are 26px: the extra-large icon is plenty and far
            // cheaper to extract than the jumbo one.
            return HighResIconCache.GetIcon("fs:" + entry.Path, entry.Path, IntPtr.Zero, jumbo);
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
            AttachContextMenu(tile, entry);
            return tile;
        }

        private UIElement BuildRow(StartEntry entry)
        {
            return BuildRow(entry, false);
        }

        private UIElement BuildRow(StartEntry entry, bool indented)
        {
            Border row = new Border
            {
                Height = 40,
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(indented ? 26 : 0, 1, 6, 1),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = entry.Name
            };
            StackPanel sp = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Image img = new Image { Width = 26, Height = 26, Source = EntryIcon(entry, false), VerticalAlignment = VerticalAlignment.Center };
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
                MaxWidth = 205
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
            AttachContextMenu(row, entry);
            return row;
        }

        private string ResolveExePath(StartEntry entry)
        {
            if (entry.Dock != null && !string.IsNullOrEmpty(entry.Dock.ExePath)) return entry.Dock.ExePath;
            if (string.IsNullOrEmpty(entry.Path)) return null;
            string resolved = ShortcutHelper.ResolveShortcut(entry.Path);
            return string.IsNullOrEmpty(resolved) ? entry.Path : resolved;
        }

        private void AttachContextMenu(FrameworkElement element, StartEntry entry)
        {
            element.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                string exe = ResolveExePath(entry);
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, "打开", delegate { Launch(entry); });
                bool pinned = exe != null && _isPinned != null && _isPinned(exe);
                ModernUi.AddMenuItem(menu, pinned ? "取消固定到任务栏" : "固定到任务栏", delegate
                {
                    if (_onTogglePin != null && exe != null) _onTogglePin(exe);
                    CloseAnimated();
                });
                ModernUi.AddMenuItem(menu, "打开文件位置", delegate
                {
                    try { Process.Start("explorer.exe", "/select,\"" + (exe ?? entry.Path) + "\""); } catch { }
                    CloseAnimated();
                });
                menu.Opened += delegate { _suppressDeactivate = true; };
                menu.Closed += delegate { _suppressDeactivate = false; };
                menu.PlacementTarget = element;
                menu.IsOpen = true;
            };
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
            _renderToken++;
            PresentationSource ps = PresentationSource.FromVisual(this);
            double dpiScale = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            _glass.CacheMode = new BitmapCache { RenderAtScale = 1.0, EnableClearType = true };
            TimeSpan dur = TimeSpan.FromMilliseconds(160);
            CubicEase easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation op = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeIn };
            op.Completed += delegate
            {
                if (_isClosingAnim)
                {
                    _isClosingAnim = false;
                    _glass.CacheMode = null;
                    _allList.Children.Clear();
                    _pinnedGrid.Children.Clear();
                    Hide();
                }
            };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.35, dur) { EasingFunction = easeIn });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.25, dur) { EasingFunction = easeIn });
            _glass.BeginAnimation(UIElement.OpacityProperty, op);
        }
    }
}

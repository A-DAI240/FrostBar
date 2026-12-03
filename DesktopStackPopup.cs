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
using System.Windows.Media.Effects;

namespace FrostBar
{
    public class DesktopStackPopup : Window
    {
        private AppConfig _cfg;
        private Action<string> _onPinToBar;
        private Action _onIconPulse;

        private Grid _windowRoot;
        private FrostedGlassHost _glass;
        private ScaleTransform _scale;
        private SkewTransform _skew;
        private TranslateTransform _translate;

        private WrapPanel _itemsGrid;
        private ScrollViewer _scroll;
        private TextBlock _countLabel;
        private TextBox _searchBox;
        private TextBlock _searchPlaceholder;
        private Border _organizeBtn;
        private Border _undoBtn;
        private bool _organizeRunning;
        private Border _backBtn;
        private TextBlock _subPathLabel;
        private Border _statusBanner;
        private TextBlock _statusBannerText;
        private readonly Dictionary<string, Border> _tabPills = new Dictionary<string, Border>();

        // Pure GPU vector liquid-suction physics state (ZERO pixel strips, ZERO RenderTargetBitmap, 144fps!)
        private bool _animating = false;
        private bool _animOpening = false;
        private bool _openDownward = false;
        private double _animDurationSec = 0.30;
        private double _iconOffsetFactor = 0.0; // -0.5..+0.5 horizontal lean toward icon mouth
        private double _anchorBarTopDip = 0;
        private double _anchorBarBottomDip = 0;
        private double _anchorCenterX = 0;
        private bool _anchorIsSide = false;
        private double _baseDrawerWidth = 760;
        private double _wheelAccum = 0;
        private System.Windows.Threading.DispatcherTimer _saveSizeTimer;
        private Stopwatch _animClock = new Stopwatch();

        private string _activeFolderKey = "Desktop";
        private string _currentBrowsePath = null; // null = root tab folder; non-null = drilled-in subfolder!
        private readonly Stack<string> _navHistory = new Stack<string>();
        private List<string> _allFolderPaths = new List<string>();
        private bool _suppressDeactivate = false;

        public bool IsShowingOrOpen
        {
            get { return IsVisible && !(_animating && !_animOpening); }
        }

        public DesktopStackPopup(AppConfig cfg, Action<string> onPinToBar, Action onIconPulse)
        {
            _cfg = cfg;
            _onPinToBar = onPinToBar;
            _onIconPulse = onIconPulse;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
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
                if (!_suppressDeactivate && IsVisible && !(_animating && !_animOpening))
                    CloseWithGenieSuction();
            };

            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape)
                {
                    if (_navHistory.Count > 0) NavigateBack();
                    else CloseWithGenieSuction();
                }
                else if (e.Key == Key.Back && !_searchBox.IsKeyboardFocused && _navHistory.Count > 0)
                {
                    NavigateBack();
                    e.Handled = true;
                }
            };

            // Ctrl+wheel (or Alt+wheel) resizes file icons and the drawer
            // frame with them, like Explorer; plain wheel scrolls the list.
            // The Ctrl radial wheel is suppressed while this drawer is open
            // (see FrostBarWindow.UpdateCtrlSuppression), so they never fight.
            PreviewMouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                if ((Keyboard.Modifiers & (ModifierKeys.Control | ModifierKeys.Alt)) == 0) return;
                e.Handled = true;
                _wheelAccum += e.Delta;
                int steps = (int)(_wheelAccum / 120.0);
                if (steps == 0) return;
                _wheelAccum -= steps * 120.0;
                int next = Math.Max(32, Math.Min(96, _cfg.StackIconSize + steps * 4));
                if (next == _cfg.StackIconSize) return;
                _cfg.StackIconSize = next;
                // Render first, then resize/re-anchor with the new height,
                // otherwise shrinking leaves a gap above the bar.
                RenderFilteredTiles();
                ApplyDrawerSize(true);
                ScheduleSaveIconSize();
            };

            MouseUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.XButton1 && _navHistory.Count > 0)
                {
                    NavigateBack();
                    e.Handled = true;
                }
            };
        }

        private void BuildUi()
        {
            _windowRoot = new Grid();
            Content = _windowRoot;

            _glass = new FrostedGlassHost { InnerPadding = new Thickness(16, 14, 16, 14) };

            _scale = new ScaleTransform(1.0, 1.0);
            _skew = new SkewTransform(0.0, 0.0);
            _translate = new TranslateTransform(0.0, 0.0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_scale);
            tg.Children.Add(_skew);
            tg.Children.Add(_translate);
            _glass.RenderTransformOrigin = new Point(0.5, 1.0);
            _glass.RenderTransform = tg;

            _windowRoot.Children.Add(_glass);

            StackPanel root = new StackPanel();
            _glass.Child = root;

            // Header bar
            Grid header = new Grid { Margin = new Thickness(2, 0, 2, 10) };

            StackPanel tabs = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Back button + current subfolder breadcrumb (visible when browsing inside a subfolder!)
            _backBtn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(60, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed,
                Child = new TextBlock { Text = "← 返回", FontSize = 11.5, FontWeight = FontWeights.Medium, Foreground = Brushes.White }
            };
            _backBtn.MouseEnter += delegate { _backBtn.Background = new SolidColorBrush(Color.FromArgb(68, 255, 255, 255)); };
            _backBtn.MouseLeave += delegate { _backBtn.Background = new SolidColorBrush(Color.FromArgb(40, 255, 255, 255)); };
            _backBtn.MouseLeftButtonUp += delegate { NavigateBack(); };
            tabs.Children.Add(_backBtn);

            _subPathLabel = new TextBlock
            {
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(245, 130, 212, 255)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(2, 0, 10, 0),
                MaxWidth = 170,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Visibility = Visibility.Collapsed
            };
            tabs.Children.Add(_subPathLabel);

            AddTabPill(tabs, "Desktop", "桌面");
            AddTabPill(tabs, "Downloads", "下载");
            AddTabPill(tabs, "Documents", "文档");

            // One-Click Smart Auto-Organize button
            _organizeBtn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 4, 9, 4),
                Margin = new Thickness(6, 0, 4, 0),
                Cursor = Cursors.Hand,
                Background = new LinearGradientBrush(Color.FromArgb(140, 42, 146, 244), Color.FromArgb(140, 74, 182, 255), 0),
                BorderBrush = new SolidColorBrush(Color.FromArgb(165, 130, 210, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "✨ 一键整理",
                    FontSize = 11.2,
                    FontWeight = FontWeights.Medium,
                    Foreground = Brushes.White
                }
            };
            _organizeBtn.MouseEnter += delegate { _organizeBtn.Opacity = 0.92; };
            _organizeBtn.MouseLeave += delegate { _organizeBtn.Opacity = 1.0; };
            _organizeBtn.MouseLeftButtonUp += delegate
            {
                if (_organizeRunning) return;

                string folder = GetActiveFolderPath();
                MessageBoxResult answer = MessageBox.Show(
                    "将把下面文件夹第一层的文件按类型移动到分类子文件夹：\n\n" + folder
                        + "\n\n隐藏/系统文件、链接文件、当前壁纸和 FrostBar 自身文件会被跳过。整理后可以撤销。",
                    "一键整理",
                    MessageBoxButton.OKCancel,
                    MessageBoxImage.Question);
                if (answer != MessageBoxResult.OK) return;

                _organizeRunning = true;
                try
                {
                    int moved, dirs;
                    string msg = DesktopOrganizer.OrganizeFolder(folder, out moved, out dirs);
                    ShowStatusBanner(msg);
                    UpdateUndoVisibility();
                    ScanActiveFolder();
                }
                finally
                {
                    _organizeRunning = false;
                }
            };
            tabs.Children.Add(_organizeBtn);

            // Safe Undo button (shown automatically when an undoable batch exists)
            _undoBtn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(8, 4, 8, 4),
                Margin = new Thickness(2, 0, 0, 0),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(36, 255, 196, 86)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(95, 255, 206, 106)),
                BorderThickness = new Thickness(1),
                Visibility = Visibility.Collapsed,
                Child = new TextBlock
                {
                    Text = "↩ 撤销",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromArgb(245, 255, 224, 150))
                }
            };
            _undoBtn.MouseEnter += delegate { _undoBtn.Background = new SolidColorBrush(Color.FromArgb(62, 255, 196, 86)); };
            _undoBtn.MouseLeave += delegate { _undoBtn.Background = new SolidColorBrush(Color.FromArgb(36, 255, 196, 86)); };
            _undoBtn.MouseLeftButtonUp += delegate
            {
                int restored;
                string msg = DesktopOrganizer.UndoLastOrganize(out restored);
                ShowStatusBanner(msg);
                UpdateUndoVisibility();
                ScanActiveFolder();
            };
            tabs.Children.Add(_undoBtn);

            header.Children.Add(tabs);

            StackPanel rightHdr = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };

            Border searchWrap = new Border
            {
                Width = 138,
                Height = 26,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(32, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 10, 0),
                Padding = new Thickness(8, 0, 8, 0)
            };
            Grid searchGrid = new Grid();
            _searchPlaceholder = new TextBlock
            {
                Text = "搜索文件...",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(130, 220, 228, 240)),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _searchBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                FontSize = 11.5,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _searchBox.TextChanged += delegate
            {
                _searchPlaceholder.Visibility = string.IsNullOrEmpty(_searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                RenderFilteredTiles();
            };
            searchGrid.Children.Add(_searchPlaceholder);
            searchGrid.Children.Add(_searchBox);
            searchWrap.Child = searchGrid;
            rightHdr.Children.Add(searchWrap);

            _countLabel = new TextBlock
            {
                ToolTip = "Ctrl/Alt + 鼠标滚轮：调整文件图标大小",
                FontSize = 11,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 10, 0)
            };
            rightHdr.Children.Add(_countLabel);

            Border openDirBtn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 4, 9, 4),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "打开位置 ↗",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromArgb(235, 120, 204, 255))
                }
            };
            openDirBtn.MouseEnter += delegate { openDirBtn.Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)); };
            openDirBtn.MouseLeave += delegate { openDirBtn.Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)); };
            openDirBtn.MouseLeftButtonUp += delegate
            {
                string folder = GetActiveFolderPath();
                if (Directory.Exists(folder)) Native.OpenUri(folder);
                CloseWithGenieSuction();
            };
            rightHdr.Children.Add(openDirBtn);
            header.Children.Add(rightHdr);
            root.Children.Add(header);

            // Inline organizer status banner
            _statusBanner = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = new SolidColorBrush(Color.FromArgb(46, 56, 174, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(95, 120, 205, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(2, 0, 2, 10),
                Visibility = Visibility.Collapsed
            };
            Grid bannerGrid = new Grid();
            _statusBannerText = new TextBlock
            {
                FontSize = 11.5,
                Foreground = Brushes.White,
                VerticalAlignment = VerticalAlignment.Center
            };
            bannerGrid.Children.Add(_statusBannerText);
            TextBlock dismissBanner = new TextBlock
            {
                Text = "✕",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand
            };
            dismissBanner.MouseLeftButtonUp += delegate { _statusBanner.Visibility = Visibility.Collapsed; };
            bannerGrid.Children.Add(dismissBanner);
            _statusBanner.Child = bannerGrid;
            root.Children.Add(_statusBanner);

            _scroll = new ScrollViewer
            {
                MaxHeight = 420,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                PanningMode = PanningMode.VerticalOnly
            };
            ModernUi.ApplySlimScrollBar(_scroll);

            _itemsGrid = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            _scroll.Content = _itemsGrid;
            root.Children.Add(_scroll);
        }

        private void AddTabPill(StackPanel parent, string key, string label)
        {
            Border pill = new Border
            {
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(12, 4.5, 12, 4.5),
                Margin = new Thickness(0, 0, 6, 0),
                Cursor = Cursors.Hand,
                BorderThickness = new Thickness(1),
                Child = new TextBlock { Text = label, FontSize = 12, FontWeight = FontWeights.Medium }
            };
            pill.MouseLeftButtonUp += delegate
            {
                _activeFolderKey = key;
                _currentBrowsePath = null;
                _navHistory.Clear();
                UpdateBreadcrumbUi();
                _searchBox.Text = "";
                ScanActiveFolder();
                UpdateTabStyles();
            };
            _tabPills[key] = pill;
            parent.Children.Add(pill);
        }

        private string GetActiveFolderPath()
        {
            if (!string.IsNullOrEmpty(_currentBrowsePath) && Directory.Exists(_currentBrowsePath))
                return _currentBrowsePath;
            if (_activeFolderKey == "Downloads")
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
            if (_activeFolderKey == "Documents")
                return Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            return Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        }

        private void NavigateIntoFolder(string folderPath)
        {
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath)) return;
            _navHistory.Push(_currentBrowsePath ?? "");
            _currentBrowsePath = folderPath;
            _searchBox.Text = "";
            _statusBanner.Visibility = Visibility.Collapsed;
            UpdateBreadcrumbUi();
            ScanActiveFolder();
            _scroll.ScrollToTop();
            ReanchorVerticalPosition();
        }

        private void NavigateBack()
        {
            if (_navHistory.Count == 0)
            {
                _currentBrowsePath = null;
            }
            else
            {
                string prev = _navHistory.Pop();
                _currentBrowsePath = string.IsNullOrEmpty(prev) ? null : prev;
            }
            _searchBox.Text = "";
            _statusBanner.Visibility = Visibility.Collapsed;
            UpdateBreadcrumbUi();
            ScanActiveFolder();
            _scroll.ScrollToTop();
            ReanchorVerticalPosition();
        }

        private void ReanchorVerticalPosition()
        {
            if (!IsVisible) return;
            UpdateLayout();
            double scrH = SystemParameters.PrimaryScreenHeight;
            double targetTop = _openDownward
                ? Math.Min(scrH - ActualHeight - 4.0, _anchorBarBottomDip - FrostedGlassHost.ShadowPad + 4.0)
                : Math.Max(4.0, _anchorBarTopDip - ActualHeight + FrostedGlassHost.ShadowPad - 4.0);
            Top = Math.Round(targetTop);
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
        }

        private void UpdateBreadcrumbUi()
        {
            bool inSub = !string.IsNullOrEmpty(_currentBrowsePath);
            _backBtn.Visibility = inSub ? Visibility.Visible : Visibility.Collapsed;
            _subPathLabel.Visibility = inSub ? Visibility.Visible : Visibility.Collapsed;
            if (inSub)
                _subPathLabel.Text = "📁 " + Path.GetFileName(_currentBrowsePath);

            // Hide root tab pills while drilled into a subfolder to keep header clean & spacious
            foreach (KeyValuePair<string, Border> kv in _tabPills)
                kv.Value.Visibility = inSub ? Visibility.Collapsed : Visibility.Visible;
        }

        private void UpdateTabStyles()
        {
            bool light = _cfg.IsLightTheme;
            foreach (KeyValuePair<string, Border> kv in _tabPills)
            {
                bool active = (kv.Key == _activeFolderKey);
                kv.Value.Background = active
                    ? (Brush)new LinearGradientBrush(Color.FromArgb(225, 48, 152, 248), Color.FromArgb(225, 82, 186, 255), 0)
                    : new SolidColorBrush(light ? Color.FromArgb(26, 0, 0, 0) : Color.FromArgb(24, 255, 255, 255));
                kv.Value.BorderBrush = active
                    ? new SolidColorBrush(Color.FromArgb(230, 130, 210, 255))
                    : Brushes.Transparent;

                TextBlock tb = kv.Value.Child as TextBlock;
                if (tb != null)
                {
                    tb.Foreground = active
                        ? Brushes.White
                        : (light ? new SolidColorBrush(Color.FromArgb(215, 28, 34, 44)) : new SolidColorBrush(Color.FromArgb(215, 232, 238, 248)));
                }
            }

            _countLabel.Foreground = light
                ? new SolidColorBrush(Color.FromArgb(160, 45, 55, 68))
                : new SolidColorBrush(Color.FromArgb(165, 200, 210, 224));
            _searchBox.Foreground = light ? new SolidColorBrush(Color.FromArgb(235, 24, 30, 40)) : Brushes.White;
            _searchBox.CaretBrush = _searchBox.Foreground;
            _searchPlaceholder.Foreground = light
                ? new SolidColorBrush(Color.FromArgb(130, 50, 60, 75))
                : new SolidColorBrush(Color.FromArgb(130, 220, 228, 240));
        }

        private void ScanActiveFolder()
        {
            _allFolderPaths.Clear();
            List<string> dirs = new List<string>();
            List<string> files = new List<string>();
            HashSet<string> seenNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            List<string> scanRoots = new List<string>();
            string primary = GetActiveFolderPath();
            if (Directory.Exists(primary)) scanRoots.Add(primary);
            if (_activeFolderKey == "Desktop" && string.IsNullOrEmpty(_currentBrowsePath))
            {
                string pub = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                if (Directory.Exists(pub) && !string.Equals(pub, primary, StringComparison.OrdinalIgnoreCase))
                    scanRoots.Add(pub);
            }

            for (int r = 0; r < scanRoots.Count; r++)
            {
                try
                {
                    foreach (string d in Directory.GetDirectories(scanRoots[r]))
                    {
                        if ((File.GetAttributes(d) & FileAttributes.Hidden) != 0) continue;
                        string name = Path.GetFileName(d);
                        if (seenNames.Add("D:" + name)) dirs.Add(d);
                    }
                    foreach (string f in Directory.GetFiles(scanRoots[r]))
                    {
                        string name = Path.GetFileName(f);
                        if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                        if ((File.GetAttributes(f) & FileAttributes.Hidden) != 0) continue;
                        if (seenNames.Add("F:" + name)) files.Add(f);
                    }
                }
                catch { }
            }

            dirs.Sort(StringComparer.CurrentCultureIgnoreCase);
            files.Sort(StringComparer.CurrentCultureIgnoreCase);
            _allFolderPaths.AddRange(dirs);
            _allFolderPaths.AddRange(files);

            RenderFilteredTiles();
        }

        private void RenderFilteredTiles()
        {
            _itemsGrid.Children.Clear();
            bool light = _cfg.IsLightTheme;
            string q = (_searchBox.Text ?? "").Trim();

            List<string> matched = new List<string>();
            for (int i = 0; i < _allFolderPaths.Count; i++)
            {
                string p = _allFolderPaths[i];
                if (q.Length == 0) matched.Add(p);
                else
                {
                    string name = Path.GetFileNameWithoutExtension(p) ?? "";
                    if (name.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) matched.Add(p);
                }
            }

            bool showVirtualDesktopSys = (_activeFolderKey == "Desktop" && string.IsNullOrEmpty(_currentBrowsePath));
            bool showThisPc = showVirtualDesktopSys && (q.Length == 0 || "此电脑我的电脑computer".IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
            bool showRecycle = showVirtualDesktopSys && (q.Length == 0 || "回收站recycle".IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0);
            int totalDisplay = matched.Count + (showThisPc ? 1 : 0) + (showRecycle ? 1 : 0);

            _countLabel.Text = string.Format("{0} 项 · {1}px", totalDisplay, _cfg.StackIconSize);

            if (totalDisplay == 0)
            {
                _itemsGrid.Children.Add(new TextBlock
                {
                    Text = q.Length > 0 ? "没有找到匹配项" : "当前文件夹为空",
                    Foreground = light ? Brushes.DimGray : Brushes.LightGray,
                    FontSize = 12.5,
                    Margin = new Thickness(14, 28, 14, 28)
                });
                return;
            }

            int iconSz = _cfg.StackIconSize;
            double availW = Math.Max(360, Width - FrostedGlassHost.ShadowPad * 2.0 - 44.0);
            int targetCols = Math.Max(3, (int)Math.Floor(availW / (iconSz + 58.0)));
            double tileW = Math.Floor(availW / targetCols) - 4.0;
            double labelFont = LabelFontSize(iconSz);
            double tileH = iconSz + 30.0 + labelFont * 2.3;

            Brush hoverBg = new SolidColorBrush(light ? Color.FromArgb(36, 0, 0, 0) : Color.FromArgb(32, 255, 255, 255));
            hoverBg.Freeze();
            Brush hoverBorder = new SolidColorBrush(light ? Color.FromArgb(34, 0, 0, 0) : Color.FromArgb(44, 255, 255, 255));
            hoverBorder.Freeze();
            Brush txtBrush = new SolidColorBrush(light ? Color.FromArgb(240, 24, 28, 36) : Color.FromArgb(245, 242, 246, 252));
            txtBrush.Freeze();

            if (showThisPc)
                _itemsGrid.Children.Add(BuildVirtualSystemTile(true, iconSz, tileW, tileH, hoverBg, hoverBorder, txtBrush));
            if (showRecycle)
                _itemsGrid.Children.Add(BuildVirtualSystemTile(false, iconSz, tileW, tileH, hoverBg, hoverBorder, txtBrush));

            int limit = Math.Min(matched.Count, 100);
            for (int i = 0; i < limit; i++)
                _itemsGrid.Children.Add(BuildTile(matched[i], iconSz, tileW, tileH, hoverBg, hoverBorder, txtBrush));
        }

        private UIElement BuildVirtualSystemTile(bool isThisPc, int iconSz, double tileW, double tileH, Brush hoverBg, Brush hoverBorder, Brush txtBrush)
        {
            long rbCount = isThisPc ? 0 : Native.GetRecycleBinItemCount();
            string title = isThisPc ? "此电脑" : (rbCount > 0 ? string.Format("回收站 ({0})", rbCount) : "回收站");

            Border tile = new Border
            {
                Width = tileW,
                Height = tileH,
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(6, 9, 6, 6),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = isThisPc ? "打开此电脑（右键快捷系统工具）" : (rbCount > 0 ? "打开回收站（右键一键清空）" : "回收站（空）")
            };

            StackPanel sp = new StackPanel { VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center };

            // Sleek colorful frosted emblem for This PC / Recycle Bin
            Border badge = new Border
            {
                Width = iconSz,
                Height = iconSz,
                CornerRadius = new CornerRadius(iconSz * 0.24),
                Background = isThisPc
                    ? new LinearGradientBrush(Color.FromArgb(230, 68, 178, 255), Color.FromArgb(230, 34, 112, 232), 45)
                    : (rbCount > 0
                        ? new LinearGradientBrush(Color.FromArgb(230, 255, 162, 72), Color.FromArgb(230, 232, 92, 76), 45)
                        : new LinearGradientBrush(Color.FromArgb(215, 102, 134, 172), Color.FromArgb(215, 62, 86, 118), 45)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = new TextBlock
                {
                    Text = isThisPc ? "💻" : "🗑",
                    FontSize = Math.Round(iconSz * 0.50),
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            sp.Children.Add(badge);

            sp.Children.Add(new TextBlock
            {
                Text = title,
                FontSize = LabelFontSize(iconSz) - 0.4,
                Foreground = txtBrush,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = tileW - 8,
                Margin = new Thickness(0, 6, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            });

            tile.Child = sp;
            tile.MouseEnter += delegate { tile.Background = hoverBg; tile.BorderBrush = hoverBorder; };
            tile.MouseLeave += delegate { tile.Background = Brushes.Transparent; tile.BorderBrush = Brushes.Transparent; };
            tile.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (isThisPc) Native.OpenThisPc();
                else Native.OpenRecycleBin();
                CloseWithGenieSuction();
            };
            tile.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _suppressDeactivate = true;
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                if (isThisPc)
                {
                    ModernUi.AddMenuItem(menu, "💻 打开此电脑", delegate { Native.OpenThisPc(); CloseWithGenieSuction(); });
                    ModernUi.AddMenuItem(menu, "💾 磁盘管理", delegate { Native.OpenUri("diskmgmt.msc"); CloseWithGenieSuction(); });
                    ModernUi.AddMenuItem(menu, "⚙ 系统信息", delegate { Native.OpenUri("ms-settings:about"); CloseWithGenieSuction(); });
                }
                else
                {
                    ModernUi.AddMenuItem(menu, "🗑 打开回收站", delegate { Native.OpenRecycleBin(); CloseWithGenieSuction(); });
                    ModernUi.AddMenuItem(menu, "✨ 清空回收站...", delegate
                    {
                        Native.EmptyRecycleBinWithConfirm(new WindowInteropHelper(this).Handle);
                        RenderFilteredTiles();
                    });
                }
                menu.Closed += delegate { _suppressDeactivate = false; };
                menu.PlacementTarget = tile;
                menu.IsOpen = true;
            };

            return tile;
        }

        private UIElement BuildTile(string fullPath, int iconSz, double tileW, double tileH, Brush hoverBg, Brush hoverBorder, Brush txtBrush)
        {
            bool isDir = Directory.Exists(fullPath);
            string display = isDir
                ? Path.GetFileName(fullPath)
                : (fullPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                    ? Path.GetFileNameWithoutExtension(fullPath)
                    : Path.GetFileName(fullPath));

            Border tile = new Border
            {
                Width = tileW,
                Height = tileH,
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(6, 9, 6, 6),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand
            };

            StackPanel sp = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            Image img = new Image
            {
                Width = iconSz,
                Height = iconSz,
                Source = HighResIconCache.GetIcon("fs:" + fullPath, fullPath, IntPtr.Zero, true),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

            ScaleTransform iconScale = new ScaleTransform(1.0, 1.0);
            TranslateTransform iconLift = new TranslateTransform(0.0, 0.0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(iconScale);
            tg.Children.Add(iconLift);
            img.RenderTransformOrigin = new Point(0.5, 0.5);
            img.RenderTransform = tg;
            sp.Children.Add(img);

            TextBlock lbl = new TextBlock
            {
                Text = display,
                FontSize = LabelFontSize(iconSz),
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = LabelFontSize(iconSz) * 2.9,
                Margin = new Thickness(2, 6, 2, 0),
                Foreground = txtBrush
            };
            sp.Children.Add(lbl);
            tile.Child = sp;

            tile.MouseEnter += delegate
            {
                tile.Background = hoverBg;
                tile.BorderBrush = hoverBorder;
                DoubleAnimation sAnim = new DoubleAnimation(1.12, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                DoubleAnimation yAnim = new DoubleAnimation(-2.5, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim);
                iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim);
                iconLift.BeginAnimation(TranslateTransform.YProperty, yAnim);
            };
            tile.MouseLeave += delegate
            {
                tile.Background = Brushes.Transparent;
                tile.BorderBrush = Brushes.Transparent;
                DoubleAnimation sAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                DoubleAnimation yAnim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim);
                iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim);
                iconLift.BeginAnimation(TranslateTransform.YProperty, yAnim);
            };

            tile.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (isDir)
                {
                    // Folders open seamlessly right inside this frosted drawer!
                    NavigateIntoFolder(fullPath);
                }
                else
                {
                    // Only launching apps/files closes the desktop drawer
                    Native.OpenUri(fullPath);
                    CloseWithGenieSuction();
                }
            };

            tile.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ShowTileContextMenu(tile, fullPath);
            };

            return tile;
        }

        private void ShowTileContextMenu(FrameworkElement target, string fullPath)
        {
            _suppressDeactivate = true;
            bool isDir = Directory.Exists(fullPath);
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            if (isDir)
            {
                ModernUi.AddMenuItem(menu, "在当前面板中打开", delegate { NavigateIntoFolder(fullPath); });
                ModernUi.AddMenuItem(menu, "在资源管理器中打开 ↗", delegate { Native.OpenUri(fullPath); CloseWithGenieSuction(); });
            }
            else
            {
                ModernUi.AddMenuItem(menu, "打开", delegate { Native.OpenUri(fullPath); CloseWithGenieSuction(); });
            }
            ModernUi.AddMenuItem(menu, "在资源管理器中定位", delegate
            {
                try { Process.Start("explorer.exe", "/select,\"" + fullPath + "\""); } catch { }
                CloseWithGenieSuction();
            });

            string resolved = ShortcutHelper.ResolveShortcut(fullPath);
            if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved) &&
                resolved.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                ModernUi.AddMenuItem(menu, "固定到 FrostBar 任务栏", delegate
                {
                    if (_onPinToBar != null) _onPinToBar(resolved);
                    CloseWithGenieSuction();
                });
            }

            menu.Closed += delegate { _suppressDeactivate = false; };
            menu.PlacementTarget = target;
            menu.IsOpen = true;
        }

        // ==================== RAZOR-SHARP GPU LIQUID-SUCTION & BLOOM (ZERO PIXELATION!) ====================

        private void ShowStatusBanner(string message)
        {
            _statusBannerText.Text = message;
            _statusBanner.Visibility = Visibility.Visible;
        }

        private void UpdateUndoVisibility()
        {
            if (_undoBtn != null)
                _undoBtn.Visibility = DesktopOrganizer.CanUndo() ? Visibility.Visible : Visibility.Collapsed;
        }

        private static double LabelFontSize(int iconSz)
        {
            return Math.Max(10.5, Math.Min(16.0, 10.8 + (iconSz - 40) * 0.09));
        }

        private double ComputeDrawerWidth()
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scale = Math.Pow(Math.Max(32, Math.Min(96, _cfg.StackIconSize)) / 54.0, 0.55);
            return Math.Round(Math.Max(520.0, Math.Min(scrW - 24.0, _baseDrawerWidth * scale)));
        }

        private void ApplyDrawerSize(bool reanchor)
        {
            // Zoom anchor: horizontal center and the bottom edge (just
            // above the bar) stay fixed, so the frame only grows upward
            // and symmetrically -- never drifting right/down over the bar.
            // Width is capped at the bar width.
            Width = Math.Min(ComputeDrawerWidth(), Math.Max(520.0, _baseDrawerWidth));
            double scrH = SystemParameters.PrimaryScreenHeight;
            _scroll.MaxHeight = Math.Max(300.0, Math.Min(Math.Min(680.0, scrH * 0.72),
                420.0 + (_cfg.StackIconSize - 54) * 3.2));
            _scroll.Height = double.NaN;
            if (!reanchor || !IsVisible) return;
            UpdateLayout();
            if (!_anchorIsSide)
            {
                double scrW = SystemParameters.PrimaryScreenWidth;
                double left = _anchorCenterX - ActualWidth / 2.0;
                if (left < 4) left = 4;
                if (left + ActualWidth > scrW - 4) left = Math.Max(4, scrW - ActualWidth - 4);
                Left = Math.Round(left);
            }
            ReanchorVerticalPosition();
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
        }

        private void ScheduleSaveIconSize()
        {
            if (_saveSizeTimer == null)
            {
                _saveSizeTimer = new System.Windows.Threading.DispatcherTimer
                {
                    Interval = TimeSpan.FromMilliseconds(450)
                };
                _saveSizeTimer.Tick += delegate { _saveSizeTimer.Stop(); _cfg.Save(); };
            }
            _saveSizeTimer.Stop();
            _saveSizeTimer.Start();
        }

        public void OpenFromIcon(PopupAnchor anchor)
        {
            StopFluidAnimation();
            _openDownward = (anchor.Edge == DockEdge.Top);
            _anchorBarTopDip = anchor.BarVisualTop;
            _anchorBarBottomDip = anchor.BarVisualBottom;

            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            bool isSide = (anchor.Edge == DockEdge.Left || anchor.Edge == DockEdge.Right);
            _anchorIsSide = isSide;
            _anchorCenterX = isSide ? anchor.AnchorCenterX
                : anchor.BarOuterLeft + anchor.BarOuterWidth / 2.0;
            _baseDrawerWidth = isSide
                ? Math.Min(760.0, scrW - 140.0)
                : Math.Min(Math.Min(1160.0, scrW - 24.0), Math.Max(580.0, anchor.BarOuterWidth));
            ApplyDrawerSize(false);

            // Keep desktop drawer readable even if user sets the bar to 0-10% ultra-clear glass
            AppConfig drawerCfg = new AppConfig
            {
                Theme = _cfg.Theme,
                OpacityPercent = Math.Max(42, _cfg.OpacityPercent),
                BlurStrength = Math.Max(18, _cfg.BlurStrength),
                CornerRadius = Math.Max(14, _cfg.CornerRadius)
            };
            _glass.ApplyAppearance(drawerCfg, drawerCfg.CornerRadius, 1.0);
            _currentBrowsePath = null;
            _navHistory.Clear();
            UpdateBreadcrumbUi();
            UpdateTabStyles();
            UpdateUndoVisibility();
            _statusBanner.Visibility = Visibility.Collapsed;
            _searchBox.Text = "";
            ScanActiveFolder();

            if (!IsVisible)
            {
                _glass.Opacity = 0.0;
                Show();
            }
            UpdateLayout();

            double targetLeft, targetTop;
            Point origin;
            if (isSide)
            {
                double dx, dy;
                PopupPositioner.ComputePosition(anchor, ActualWidth, ActualHeight, FrostedGlassHost.ShadowPad, 4.0, out targetLeft, out targetTop, out origin, out dx, out dy);
                _iconOffsetFactor = 0.0;
            }
            else
            {
                targetLeft = anchor.BarOuterLeft + (anchor.BarOuterWidth - ActualWidth) / 2.0;
                if (targetLeft < 4) targetLeft = 4;
                if (targetLeft + ActualWidth > scrW - 4) targetLeft = scrW - ActualWidth - 4;

                if (_openDownward)
                {
                    targetTop = anchor.BarVisualBottom - FrostedGlassHost.ShadowPad + 4.0;
                    if (targetTop + ActualHeight > scrH - 4) targetTop = Math.Max(4, scrH - ActualHeight - 4);
                }
                else
                {
                    targetTop = Math.Max(4, anchor.BarVisualTop - ActualHeight + FrostedGlassHost.ShadowPad - 4.0);
                }

                double innerW = Math.Max(1.0, ActualWidth - FrostedGlassHost.ShadowPad * 2.0);
                double relX = Math.Max(0.08, Math.Min(0.92, (anchor.AnchorCenterX - (targetLeft + FrostedGlassHost.ShadowPad)) / innerW));
                _iconOffsetFactor = relX - 0.5;
                origin = new Point(relX, _openDownward ? 0.0 : 1.0);
            }

            Left = Math.Round(targetLeft);
            Top = Math.Round(targetTop);
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
            _glass.RenderTransformOrigin = origin;

            if (_onIconPulse != null) _onIconPulse();
            StartFluidAnimation(true, 0.30);
            Activate();
        }

        public void CloseWithGenieSuction()
        {
            if (!IsVisible || (_animating && !_animOpening)) return;
            if (_onIconPulse != null) _onIconPulse();
            StartFluidAnimation(false, 0.23);
        }

        private void StartFluidAnimation(bool opening, double durationSec)
        {
            StopFluidAnimation();

            // Hardware-accelerated native-DPI GPU texture cache strictly during the 250ms motion
            PresentationSource ps = PresentationSource.FromVisual(this);
            double dpiScale = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            _glass.CacheMode = new BitmapCache { RenderAtScale = 1.0, EnableClearType = true };

            _animOpening = opening;
            _animDurationSec = durationSec;
            _animating = true;

            ApplyFluidFrame(opening ? 0.0 : 1.0);
            _animClock.Restart();
            CompositionTarget.Rendering += OnFluidFrame;
        }

        private void StopFluidAnimation()
        {
            if (_animating)
            {
                CompositionTarget.Rendering -= OnFluidFrame;
                _animating = false;
            }
            _glass.CacheMode = null;
        }

        private void OnFluidFrame(object sender, EventArgs e)
        {
            if (!_animating) return;

            double raw = Math.Min(1.0, _animClock.Elapsed.TotalSeconds / _animDurationSec);
            // t = 0 means fully tucked inside icon; t = 1 means fully open & settled
            double t = _animOpening ? raw : (1.0 - raw);
            ApplyFluidFrame(t);

            if (raw >= 1.0)
            {
                bool wasOpening = _animOpening;
                StopFluidAnimation();
                if (wasOpening)
                {
                    _scale.ScaleX = 1.0;
                    _scale.ScaleY = 1.0;
                    _skew.AngleX = 0.0;
                    _translate.Y = 0.0;
                    _glass.Opacity = 1.0;
                }
                else
                {
                    _glass.Opacity = 0.0;
                    Hide();
                    // Release tile visual tree & trim working set so hidden drawer uses ~0 MB RAM
                    _itemsGrid.Children.Clear();
                    try
                    {
                        GC.Collect(1, GCCollectionMode.Optimized, false);
                        Native.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
                    }
                    catch { }
                }
            }
        }

        /// <summary>
        /// Phase-offset liquid gourd bloom (opening) & elastic suction pull (closing).
        /// 100% razor-sharp anti-aliased GPU vector warp — ZERO staircase pixels, ZERO allocations!
        /// </summary>
        private void ApplyFluidFrame(double t)
        {
            double dir = _openDownward ? -1.0 : 1.0;

            if (_animOpening)
            {
                // Opening (t: 0 -> 1): rises vertically first out of icon mouth, then blooms smoothly horizontally
                double yProg = Math.Min(1.0, t / 0.78);
                double yEase = 1.0 - Math.Pow(1.0 - yProg, 3.4);
                // Delicate silk overshoot on rise then settle
                double yOvershoot = Math.Sin(t * Math.PI) * 0.025 * (1.0 - t * 0.5);

                double xProg = Math.Max(0.0, Math.Min(1.0, (t - 0.08) / 0.92));
                double xEase = 1.0 - Math.Pow(1.0 - xProg, 3.0);

                _scale.ScaleX = 0.06 + 0.94 * xEase;
                _scale.ScaleY = 0.14 + 0.86 * yEase + yOvershoot;
                _translate.Y = dir * 24.0 * Math.Pow(1.0 - t, 2.4);
                // Subtle organic lean emerging from off-center icon
                _skew.AngleX = -dir * _iconOffsetFactor * 14.0 * Math.Pow(1.0 - t, 1.8);
                _glass.Opacity = Math.Min(1.0, t / 0.35);
            }
            else
            {
                // Closing (p: 0 -> 1, where p = 1 - t): pinches waist inward first while subtly stretching,
                // then accelerates swiftly into the icon mouth!
                double p = 1.0 - t;
                double xPinch = Math.Pow(p, 1.35);
                double yPull = Math.Pow(Math.Max(0.0, (p - 0.10) / 0.90), 2.1);
                // Subtle elastic elongation right at the start of suction
                double stretch = Math.Sin(Math.Min(1.0, p / 0.55) * Math.PI) * 0.055;

                _scale.ScaleX = Math.Max(0.04, 1.0 - 0.96 * xPinch);
                _scale.ScaleY = Math.Max(0.05, (1.0 + stretch) * (1.0 - 0.95 * yPull));
                _translate.Y = dir * 26.0 * Math.Pow(p, 1.9);
                _skew.AngleX = -dir * _iconOffsetFactor * 18.0 * Math.Sin(p * Math.PI * 0.85);
                _glass.Opacity = (p > 0.65) ? Math.Max(0.0, 1.0 - (p - 0.65) / 0.35) : 1.0;
            }
        }
    }
}

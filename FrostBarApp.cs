using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;
using WinForms = System.Windows.Forms;

namespace FrostBar
{
    public class WindowEntry
    {
        public IntPtr Hwnd;
        public string Title;
        public string ExePath;
        public uint Pid;
        public bool IsActive;
    }

    public class DockItemView
    {
        public string Id;
        public string ExePath;
        public string DisplayName;
        public bool IsPinned;
        public List<WindowEntry> Windows;
        public int CycleIndex;

        public Grid Root;
        public Border HoverBg;
        public Image IconImage;
        public ScaleTransform IconScale;
        public TranslateTransform IconLift;
        public Border Indicator;
        public Border MultiBadge;
        public TextBlock MultiBadgeText;

        public double CurrentScale;
        public double CurrentLift;
        public double CurrentHoverAlpha;

        public DockItemView()
        {
            Windows = new List<WindowEntry>();
            CurrentScale = 1.0;
            CurrentLift = 0.0;
            CurrentHoverAlpha = 0.0;
        }

        public bool IsRunning { get { return Windows.Count > 0; } }
        public bool IsActive
        {
            get
            {
                for (int i = 0; i < Windows.Count; i++)
                    if (Windows[i].IsActive) return true;
                return false;
            }
        }
    }

    public class FloatingTip : Window
    {
        private Border _border;
        private TextBlock _text;

        public FloatingTip()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
            IsHitTestVisible = false;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            _border = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(10, 5, 10, 5),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(8),
                Effect = new DropShadowEffect
                {
                    BlurRadius = 12,
                    ShadowDepth = 2,
                    Opacity = 0.38,
                    Color = Colors.Black
                }
            };

            _text = new TextBlock
            {
                FontSize = 11.5,
                MaxWidth = 280,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _border.Child = _text;
            Content = _border;

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            };
        }

        public void ShowAt(string text, PopupAnchor anchor, bool isLight)
        {
            if (string.IsNullOrEmpty(text)) { Hide(); return; }
            _text.Text = text;
            _border.Background = isLight
                ? new SolidColorBrush(Color.FromArgb(244, 248, 250, 254))
                : new SolidColorBrush(Color.FromArgb(240, 24, 26, 32));
            _border.BorderBrush = isLight
                ? new SolidColorBrush(Color.FromArgb(45, 0, 0, 0))
                : new SolidColorBrush(Color.FromArgb(55, 255, 255, 255));
            _text.Foreground = isLight
                ? new SolidColorBrush(Color.FromArgb(240, 24, 28, 34))
                : new SolidColorBrush(Color.FromArgb(246, 244, 247, 252));

            if (!IsVisible) Show();
            UpdateLayout();

            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            if (anchor.Edge == DockEdge.Left)
            {
                Left = Math.Min(scrW - ActualWidth - 4, anchor.BarVisualRight - 2);
                Top = Math.Max(4, Math.Min(scrH - ActualHeight - 4, anchor.AnchorCenterY - ActualHeight / 2.0));
            }
            else if (anchor.Edge == DockEdge.Right)
            {
                Left = Math.Max(4, anchor.BarVisualLeft - ActualWidth + 2);
                Top = Math.Max(4, Math.Min(scrH - ActualHeight - 4, anchor.AnchorCenterY - ActualHeight / 2.0));
            }
            else
            {
                double x = anchor.AnchorCenterX - ActualWidth / 2.0;
                if (x < 4) x = 4;
                if (x + ActualWidth > scrW - 4) x = scrW - ActualWidth - 4;
                Left = x;
                Top = (anchor.Edge == DockEdge.Top)
                    ? Math.Min(scrH - ActualHeight - 4, anchor.BarVisualBottom - 2)
                    : Math.Max(4, anchor.BarVisualTop - ActualHeight + 2);
            }
        }
    }

    public class FrostBarWindow : Window
    {
        private AppConfig _cfg;
        private List<DockItemView> _items;
        private DesktopStackPopup _desktopStackPopup;
        private ControlCenterPopup _controlCenterPopup;
        private SettingsPopup _settingsPopup;
        private WindowPreviewPopup _previewPopup;
        private SystemTrayPopup _trayPopup;
        private AllAppsPopup _allAppsPopup;
        private StartMenuPopup _startMenuPopup;
        private FloatingOrbWindow _orbWindow;
        private RadialWheelPopup _radialWheel;
        private GlobalCtrlMonitor _ctrlMonitor;
        private FloatingTip _tip;
        private WinForms.NotifyIcon _trayIcon;

        // Visual tree
        private Grid _windowGrid;
        private BarCatPet _catPet;
        private FrostedGlassHost _glass;
        private Grid _contentRow;
        private StackPanel _leftZone;
        private StackPanel _rightZone;
        private Grid _dragGrip;
        private StackPanel _dragDots;

        private Grid _startBtn;
        private Border _startHoverBg;
        private ScaleTransform _startScale;
        private ScaleTransform _startLogoScale;
        private Border _divLeft;
        private Grid _appsHost;
        private ScrollViewer _appsScroll;
        private StackPanel _appsPanel;
        private Border _scrollPrevCue;
        private Border _scrollNextCue;
        private TextBlock _scrollPrevGlyph;
        private TextBlock _scrollNextGlyph;
        private double _targetScrollOffset = 0.0;

        private Border _divMid;
        private Grid _stackBtn;
        private Border _stackHoverBg;
        private ScaleTransform _stackScale;
        private ScaleTransform _stackIconScale;

        private Grid _cleanDeskBtn;
        private Border _cleanDeskHoverBg;
        private ScaleTransform _cleanDeskScale;
        private ScaleTransform _cleanDeskIconScale;
        private Border _cleanDeskDot;
        private Canvas _cleanDeskIcon;

        private Grid _thisPcBtn;
        private Border _thisPcHoverBg;
        private ScaleTransform _thisPcScale;
        private ScaleTransform _thisPcIconScale;
        private Canvas _thisPcIcon;

        private Grid _recycleBtn;
        private Border _recycleHoverBg;
        private ScaleTransform _recycleScale;
        private ScaleTransform _recycleIconScale;
        private Canvas _recycleIcon;
        private Border _recycleDot;
        private long _cachedRecycleCount = 0;

        private Border _divRight;
        private Grid _trayBtn;
        private Border _trayHoverBg;
        private Canvas _trayBtnIcon;
        private ScaleTransform _trayIconScale;

        private Grid _imeBtn;
        private Border _imeHoverBg;
        private Border _imePill;
        private ScaleTransform _imePillScale;
        private TextBlock _imeText;

        private Grid _wifiBtn;
        private Border _wifiHoverBg;
        private Canvas _wifiIcon;
        private ScaleTransform _wifiIconScale;

        private Grid _volBtn;
        private Border _volHoverBg;
        private Canvas _volIcon;
        private ScaleTransform _volIconScale;

        private Grid _clockBtn;
        private Border _clockHoverBg;
        private StackPanel _clockStack;
        private TextBlock _clockTime;
        private TextBlock _clockDate;

        private Grid _orbBtn;
        private Border _orbHoverBg;
        private Canvas _orbBtnIcon;
        private ScaleTransform _orbIconScale;

        private Grid _gearBtn;
        private Border _gearHoverBg;
        private Canvas _gearIcon;
        private ScaleTransform _gearIconScale;

        private Grid _desktopBtn;
        private Border _desktopPill;

        // Animation state (VSync GPU physics)
        private bool _renderingAttached = false;
        private Stopwatch _frameClock = Stopwatch.StartNew();
        private double _lastFrameSec = 0;

        private bool _pointerInBar = false;
        private double _pointerPosInApps = -9999;
        private int _hoveredAppIndex = -1;
        private string _lastTipKey = null;

        private double _hideProgress = 0.0;
        private double _targetHideProgress = 0.0;
        private bool _userHidden = false;
        private bool _fullscreenHidden = false;
        private DateTime _nextFullscreenCheckUtc = DateTime.MinValue;
        private DateTime _lastMouseSeen = DateTime.Now;
        private double _lastAppliedPosDip = double.NaN;
        private bool _appliedVerticalLayout = false;

        // Free drag-to-move & direct edge-resize state
        private bool _isDraggingBar = false;
        private int _resizeEdge = 0; // 0=None, 1=Left, 2=Right, 3=Top, 4=Bottom
        private Point _dragStartScreenDip;
        private double _dragStartLeft;
        private double _dragStartTop;
        private double _resizeStartWidth;
        private double _resizeStartHeight;
        private double _resizeStartIconSize;
        private double _resizeAnchorBottom;
        private double _resizeAnchorRight;

        private bool IsVertical
        {
            get { return _cfg.AnchorMode == BarAnchorMode.LeftCenter || _cfg.AnchorMode == BarAnchorMode.RightCenter; }
        }

        // Live system status cache (refreshed gently every 2s, only redraws icons when state changes!)
        private NetworkStatusInfo _cachedNet;
        private int _cachedVol = 50;
        private bool _cachedMuted = false;
        private int _slowTickCount = 0;
        private string _lastSysIconSignature = null;

        private static readonly Brush _indActiveDark = CreateFrozenBrush(Color.FromArgb(250, 96, 198, 255));
        private static readonly Brush _indActiveLight = CreateFrozenBrush(Color.FromArgb(245, 0, 118, 215));
        private static readonly Brush _indIdleDark = CreateFrozenBrush(Color.FromArgb(175, 220, 228, 238));
        private static readonly Brush _indIdleLight = CreateFrozenBrush(Color.FromArgb(145, 70, 82, 96));
        private static readonly Brush _indRimDark = CreateFrozenBrush(Color.FromArgb(45, 255, 255, 255));
        private static readonly Brush _indRimLight = CreateFrozenBrush(Color.FromArgb(35, 0, 0, 0));
        private static readonly Brush _hoverDark18 = CreateFrozenBrush(Color.FromArgb(46, 255, 255, 255));
        private static readonly Brush _hoverLight18 = CreateFrozenBrush(Color.FromArgb(46, 0, 0, 0));
        private string _lastAutoScrolledActiveId = null;

        private static Brush CreateFrozenBrush(Color c)
        {
            SolidColorBrush b = new SolidColorBrush(c);
            b.Freeze();
            return b;
        }

        // Hooks & timers
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _hookFg = IntPtr.Zero;
        private IntPtr _hookObj = IntPtr.Zero;
        private Native.WinEventDelegate _winEventProc;
        private DateTime _lastWinRefresh = DateTime.MinValue;
        private DispatcherTimer _slowTimer;
        private DispatcherTimer _imeTimer;
        private DispatcherTimer _autoHidePoll;
        private DispatcherTimer _volChimeTimer;
        private DispatcherTimer _previewDwellTimer;
        private int _pendingPreviewIndex = -1;
        private string _cachedImeLabel = "中";
        private string _cachedImeTip = "输入法：中文（左键秒切中/英 · 中键换输入法 · 右键菜单）";
        private bool _cachedImeIsChinese = true;
        private IntPtr _lastRealFgHwnd = IntPtr.Zero;

        public FrostBarWindow()
        {
            _cfg = AppConfig.Load();
            _items = new List<DockItemView>();

            Title = "FrostBar";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            // TRUE per-pixel transparency -> ZERO outer square box at ANY corner radius!
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            AllowDrop = true;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            SizeToContent = SizeToContent.WidthAndHeight;

            BuildUi();

            _tip = new FloatingTip();
            // All 8 heavy popups are LAZY-INITIALIZED on first open -> saves ~10 MB startup & idle RAM!

            SourceInitialized += OnSourceInitialized;
            Loaded += OnLoaded;
            Closing += OnClosing;
            SizeChanged += OnBarSizeChanged;

            MouseEnter += OnBarMouseEnter;
            MouseMove += OnBarMouseMove;
            MouseLeave += OnBarMouseLeave;
            MouseLeftButtonDown += OnBarDragStart;
            MouseLeftButtonUp += OnBarDragEnd;
            LostMouseCapture += delegate { _isDraggingBar = false; _resizeEdge = 0; Cursor = Cursors.Arrow; };
            MouseRightButtonUp += OnBarRightClick;
            PreviewMouseWheel += OnBarPreviewMouseWheel;
            DragEnter += OnBarDragEnter;
            Drop += OnBarDrop;

            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.UserPreferenceChanged += OnUserPrefChanged;
            SystemEvents.SessionEnding += OnSessionEnding;
        }

        private void BuildUi()
        {
            _windowGrid = new Grid { Background = null }; // null = 100% click-through empty roof space!
            Content = _windowGrid;

            _glass = new FrostedGlassHost();
            _glass.InnerPadding = new Thickness(10, 5, 10, 5);
            _windowGrid.Children.Add(_glass);

            _catPet = new BarCatPet(_cfg, OnSettingsChanged);
            _catPet.Stage.Margin = new Thickness(FrostedGlassHost.ShadowPad, 0, FrostedGlassHost.ShadowPad, 0);
            _windowGrid.Children.Add(_catPet.Stage);

            _contentRow = new Grid { VerticalAlignment = VerticalAlignment.Center };
            _contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _leftZone = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(_leftZone, 0);
            _contentRow.Children.Add(_leftZone);

            _rightZone = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Right };
            Grid.SetColumn(_rightZone, 2);
            _contentRow.Children.Add(_rightZone);

            _glass.Child = _contentRow;

            // 0. Subtle Drag Grip (⋮) for free dragging anywhere on screen
            _dragGrip = new Grid
            {
                Width = 14,
                VerticalAlignment = VerticalAlignment.Stretch,
                Cursor = Cursors.SizeAll,
                Background = Brushes.Transparent,
                Margin = new Thickness(-2, 0, 3, 0)
            };
            _dragDots = new StackPanel
            {
                Orientation = Orientation.Vertical,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            for (int d = 0; d < 3; d++)
            {
                _dragDots.Children.Add(new Ellipse
                {
                    Width = 3,
                    Height = 3,
                    Margin = new Thickness(0, 1.8, 0, 1.8),
                    Fill = new SolidColorBrush(Color.FromArgb(95, 255, 255, 255))
                });
            }
            _dragGrip.Children.Add(_dragDots);
            _dragGrip.MouseEnter += delegate
            {
                SetDragDotsOpacity(190);
                ShowControlTip("grip", "按住拖动位置（拖到左右侧边自动变竖屏 · 拖到底/顶变横屏）", _dragGrip);
            };
            _dragGrip.MouseLeave += delegate { SetDragDotsOpacity(85); };
            _leftZone.Children.Add(_dragGrip);

            // 1. Native Windows Start Button
            _startBtn = CreateActionSlot(out _startHoverBg, out _startScale);
            UIElement winLogo = BuildWindowsLogo();
            _startLogoScale = new ScaleTransform(1.0, 1.0);
            ((FrameworkElement)winLogo).RenderTransformOrigin = new Point(0.5, 0.5);
            ((FrameworkElement)winLogo).RenderTransform = _startLogoScale;
            _startBtn.Children.Add(winLogo);
            _startBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                ToggleStartMenu();
            };
            _startBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                Native.SendWinCombo(Native.VK_X);
            };
            _startBtn.MouseEnter += delegate { ShowControlTip("start", "开始菜单（右键高级菜单）", _startBtn); };
            _leftZone.Children.Add(_startBtn);

            _divLeft = MakeDivider();
            _leftZone.Children.Add(_divLeft);

            // 2. Pinned & Running Apps inside a smooth wheel-scrollable viewport (never clips half-icons!)
            _appsHost = new Grid
            {
                ClipToBounds = true,
                Background = Brushes.Transparent,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            _appsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _appsScroll = new ScrollViewer
            {
                Content = _appsPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden,
                CanContentScroll = false,
                Background = Brushes.Transparent,
                Focusable = false
            };
            _appsScroll.ScrollChanged += delegate { UpdateAppsScrollCues(); };
            _appsHost.Children.Add(_appsScroll);

            // Subtle clickable scroll cues (ONLY visible when there are hidden overflow icons above/below or left/right!)
            _scrollPrevGlyph = new TextBlock { Text = "▲", FontSize = 8.5, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _scrollPrevCue = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(165, 22, 30, 44)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 120, 205, 255)),
                BorderThickness = new Thickness(0.8),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed,
                ToolTip = "向上/左滚动查看更多应用（也可直接滚轮）",
                Child = _scrollPrevGlyph
            };
            _scrollPrevCue.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ScrollAppsByStep(-2.0);
            };
            _appsHost.Children.Add(_scrollPrevCue);

            _scrollNextGlyph = new TextBlock { Text = "▼", FontSize = 8.5, Foreground = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _scrollNextCue = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(165, 22, 30, 44)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 120, 205, 255)),
                BorderThickness = new Thickness(0.8),
                Cursor = Cursors.Hand,
                Visibility = Visibility.Collapsed,
                ToolTip = "向下/右滚动查看更多应用（也可直接滚轮）",
                Child = _scrollNextGlyph
            };
            _scrollNextCue.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ScrollAppsByStep(2.0);
            };
            _appsHost.Children.Add(_scrollNextCue);

            _appsHost.PreviewMouseWheel += OnAppsPreviewMouseWheel;

            Grid.SetColumn(_appsHost, 1);
            _contentRow.Children.Add(_appsHost);

            // 3. Desktop Tools: Desktop Folder Stack + 1-Click Clean Desktop Icons
            _divMid = MakeDivider();
            _rightZone.Children.Add(_divMid);

            _stackBtn = CreateActionSlot(out _stackHoverBg, out _stackScale);
            UIElement stackIco = BuildDesktopStackIcon();
            _stackIconScale = new ScaleTransform(1.0, 1.0);
            ((FrameworkElement)stackIco).RenderTransformOrigin = new Point(0.5, 0.5);
            ((FrameworkElement)stackIco).RenderTransform = _stackIconScale;
            _stackBtn.Children.Add(stackIco);
            _stackBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                if (_desktopStackPopup != null && _desktopStackPopup.IsShowingOrOpen)
                {
                    _desktopStackPopup.CloseWithGenieSuction();
                }
                else
                {
                    CloseAllPopups();
                    EnsureDesktopStack().OpenFromIcon(BuildPopupAnchor(_stackBtn));
                }
            };
            _stackBtn.MouseEnter += delegate { ShowControlTip("stack", "桌面文件夹集合（点击弹出 / 内置一键整理）", _stackBtn); };
            _rightZone.Children.Add(_stackBtn);

            _cleanDeskBtn = CreateActionSlot(out _cleanDeskHoverBg, out _cleanDeskScale);
            _cleanDeskIconScale = new ScaleTransform(1.0, 1.0);
            _cleanDeskIcon = new Canvas
            {
                Width = 20,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _cleanDeskIconScale
            };
            _cleanDeskBtn.Children.Add(_cleanDeskIcon);
            _cleanDeskDot = new Border
            {
                Width = 6,
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 2),
                Background = new SolidColorBrush(Color.FromArgb(245, 92, 198, 255)),
                Visibility = Visibility.Collapsed
            };
            _cleanDeskBtn.Children.Add(_cleanDeskDot);
            _cleanDeskBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Native.ToggleDesktopIcons();
                UpdateCleanDesktopVisual();
                bool hidden = !Native.AreDesktopIconsVisible();
                ShowControlTip("cleandesk:" + hidden.ToString(), hidden ? "已隐藏桌面图标（点击恢复）" : "已显示桌面图标（点击隐藏）", _cleanDeskBtn);
            };
            _cleanDeskBtn.MouseEnter += delegate
            {
                bool hidden = !Native.AreDesktopIconsVisible();
                ShowControlTip("cleandesk", hidden ? "点击恢复显示桌面图标" : "一键隐藏桌面图标（纯净桌面）", _cleanDeskBtn);
            };
            _rightZone.Children.Add(_cleanDeskBtn);

            // This PC (我的电脑) quick icon
            _thisPcBtn = CreateActionSlot(out _thisPcHoverBg, out _thisPcScale);
            _thisPcIconScale = new ScaleTransform(1.0, 1.0);
            _thisPcIcon = new Canvas
            {
                Width = 20,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _thisPcIconScale
            };
            _thisPcBtn.Children.Add(_thisPcIcon);
            _thisPcBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                Native.OpenThisPc();
            };
            _thisPcBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, "💻 打开此电脑", delegate { Native.OpenThisPc(); });
                ModernUi.AddMenuItem(menu, "💾 磁盘管理", delegate { Native.OpenUri("diskmgmt.msc"); });
                ModernUi.AddMenuItem(menu, "🔧 设备管理器", delegate { Native.OpenUri("devmgmt.msc"); });
                ModernUi.AddMenuItem(menu, "⚙ 系统信息", delegate { Native.OpenUri("ms-settings:about"); });
                menu.PlacementTarget = _thisPcBtn;
                menu.Placement = IsVertical
                    ? (_cfg.AnchorMode == BarAnchorMode.LeftCenter ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left)
                    : (IsBarInTopHalf() ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.Top);
                Native.SetForegroundWindow(_hwnd);
                menu.IsOpen = true;
            };
            _thisPcBtn.MouseEnter += delegate { ShowControlTip("thispc", "此电脑 / 我的电脑（右键磁盘与系统工具）", _thisPcBtn); };
            _rightZone.Children.Add(_thisPcBtn);

            // Recycle Bin (回收站) quick icon with live full/empty indicator + right-click Empty
            _recycleBtn = CreateActionSlot(out _recycleHoverBg, out _recycleScale);
            _recycleIconScale = new ScaleTransform(1.0, 1.0);
            _recycleIcon = new Canvas
            {
                Width = 20,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _recycleIconScale
            };
            _recycleBtn.Children.Add(_recycleIcon);
            _recycleDot = new Border
            {
                Width = 5.5,
                Height = 5.5,
                CornerRadius = new CornerRadius(2.75),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 4, 0),
                Background = new SolidColorBrush(Color.FromArgb(245, 255, 168, 76)),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            _recycleBtn.Children.Add(_recycleDot);
            _recycleBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                Native.OpenRecycleBin();
            };
            _recycleBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, "🗑 打开回收站", delegate { Native.OpenRecycleBin(); });
                ModernUi.AddMenuItem(menu, "✨ 清空回收站...", delegate
                {
                    Native.EmptyRecycleBinWithConfirm(_hwnd);
                    RunAfterMs(300, delegate { RefreshSystemStatus(); });
                });
                menu.PlacementTarget = _recycleBtn;
                menu.Placement = IsVertical
                    ? (_cfg.AnchorMode == BarAnchorMode.LeftCenter ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left)
                    : (IsBarInTopHalf() ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.Top);
                Native.SetForegroundWindow(_hwnd);
                menu.IsOpen = true;
            };
            _recycleBtn.MouseEnter += delegate
            {
                string tip = (_cachedRecycleCount > 0)
                    ? string.Format("回收站（内有 {0} 项 · 右键清空回收站）", _cachedRecycleCount)
                    : "回收站（当前为空）";
                ShowControlTip("recycle:" + _cachedRecycleCount.ToString(), tip, _recycleBtn);
            };
            _rightZone.Children.Add(_recycleBtn);

            // 4. Right System Controls: Background Tray, IME, Wi-Fi, Volume, Clock, Orb, Gear, Show Desktop
            _divRight = MakeDivider();
            _rightZone.Children.Add(_divRight);

            // Background System Tray Button (⌃ — WeChat, QQ, Clash, Steam, etc.!)
            ScaleTransform dummyTrayScale;
            _trayBtn = CreateActionSlot(out _trayHoverBg, out dummyTrayScale);
            _trayIconScale = new ScaleTransform(1.0, 1.0);
            _trayBtnIcon = new Canvas
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _trayIconScale
            };
            _trayBtn.Children.Add(_trayBtnIcon);
            _trayBtn.MouseEnter += delegate
            {
                _trayHoverBg.Background = GetHoverBrush(0.18);
                ShowControlTip("tray", "后台运行软件（微信、代理、托盘图标）", _trayBtn);
            };
            _trayBtn.MouseLeave += delegate { _trayHoverBg.Background = Brushes.Transparent; };
            _trayBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                if (_trayPopup != null && _trayPopup.IsShowingOrOpen)
                {
                    _trayPopup.CloseAnimated();
                }
                else
                {
                    CloseAllPopups();
                    EnsureTray().OpenNear(BuildPopupAnchor(_trayBtn));
                }
            };
            _rightZone.Children.Add(_trayBtn);

            // IME Indicator & Switcher (中 / 英)
            ScaleTransform dummyImeScale;
            _imeBtn = CreateActionSlot(out _imeHoverBg, out dummyImeScale);
            _imePillScale = new ScaleTransform(1.0, 1.0);
            _imePill = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _imePillScale
            };
            _imeText = new TextBlock
            {
                Text = "中",
                FontSize = 12,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -0.5, 0, 0)
            };
            _imePill.Child = _imeText;
            _imeBtn.Children.Add(_imePill);

            _imeBtn.MouseEnter += delegate
            {
                _imeHoverBg.Background = GetHoverBrush(0.18);
                ShowControlTip("ime", _cachedImeTip, _imeBtn);
            };
            _imeBtn.MouseLeave += delegate { _imeHoverBg.Background = Brushes.Transparent; };
            _imeBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                // Wait 20ms so mouse button release finishes cleanly before SendInput(VK_LSHIFT)
                RunAfterMs(20, delegate
                {
                    ImeHelper.ToggleChineseEnglish(_hwnd, _lastRealFgHwnd);
                    RunAfterMs(50, delegate { RefreshImeStatus(true); });
                });
            };
            _imeBtn.MouseUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Middle)
                {
                    e.Handled = true;
                    _tip.Hide();
                    RunAfterMs(20, delegate
                    {
                        ImeHelper.SwitchInputMethod(_hwnd, _lastRealFgHwnd);
                        RunAfterMs(80, delegate { RefreshImeStatus(true); });
                    });
                }
            };
            _imeBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                CaptureLastRealFg();
                ShowImeContextMenu();
            };
            _rightZone.Children.Add(_imeBtn);

            // Wi-Fi button
            ScaleTransform dummyWifiScale;
            _wifiBtn = CreateActionSlot(out _wifiHoverBg, out dummyWifiScale);
            _wifiIconScale = new ScaleTransform(1.0, 1.0);
            _wifiIcon = new Canvas
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _wifiIconScale
            };
            _wifiBtn.Children.Add(_wifiIcon);
            _wifiBtn.MouseEnter += delegate
            {
                _wifiHoverBg.Background = GetHoverBrush(0.18);
                string tip = _cachedNet.IsConnected
                    ? (_cachedNet.IsWifi ? string.Format("Wi-Fi: {0} ({1}%) · 点击打开快捷控制与选网", _cachedNet.Name, _cachedNet.SignalPercent) : _cachedNet.Name)
                    : "未连接网络 · 点击打开快捷控制与选网";
                ShowControlTip("wifi", tip, _wifiBtn);
            };
            _wifiBtn.MouseLeave += delegate { _wifiHoverBg.Background = Brushes.Transparent; };
            _wifiBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                ToggleControlCenter(_wifiBtn, true);
            };
            _wifiBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                WifiHelper.OpenWifiSettings();
            };
            _rightZone.Children.Add(_wifiBtn);

            // Volume button (supports direct mouse-wheel volume scroll + click for Control Center!)
            ScaleTransform dummyVolScale;
            _volBtn = CreateActionSlot(out _volHoverBg, out dummyVolScale);
            _volIconScale = new ScaleTransform(1.0, 1.0);
            _volIcon = new Canvas
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _volIconScale
            };
            _volBtn.Children.Add(_volIcon);
            _volBtn.MouseEnter += delegate
            {
                _volHoverBg.Background = GetHoverBrush(0.18);
                string tip = _cachedMuted
                    ? "音量: 已静音（滚轮调音量 · 点击打开控制中心）"
                    : string.Format("音量: {0}%（滚轮调音量 · 点击打开控制中心）", _cachedVol);
                ShowControlTip("vol", tip, _volBtn);
            };
            _volBtn.MouseLeave += delegate { _volHoverBg.Background = Brushes.Transparent; };
            _volBtn.MouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                e.Handled = true;
                int delta = e.Delta > 0 ? 4 : -4;
                int next = Math.Max(0, Math.Min(100, CoreAudioHelper.GetVolumePercent() + delta));
                CoreAudioHelper.SetVolumePercent(next);
                _cachedVol = next;
                _cachedMuted = (next == 0);
                _lastSysIconSignature = null;
                RedrawSystemIcons();
                ShowControlTip("vol:" + next.ToString(), string.Format("音量: {0}%", next), _volBtn);
                ScheduleVolumeChime();
            };
            _volBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                ToggleControlCenter(_volBtn, false);
            };
            _volBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                CoreAudioHelper.ToggleMute();
                RefreshSystemStatus();
                if (!_cachedMuted) CoreAudioHelper.PlayVolumeFeedback();
                ShowControlTip("volmute:" + _cachedMuted.ToString(), _cachedMuted ? "已静音" : string.Format("音量: {0}%", _cachedVol), _volBtn);
            };
            _rightZone.Children.Add(_volBtn);

            // Clock
            _clockBtn = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Margin = new Thickness(2, 0, 2, 0),
                Background = Brushes.Transparent
            };
            _clockHoverBg = new Border { CornerRadius = new CornerRadius(10), Background = Brushes.Transparent };
            _clockBtn.Children.Add(_clockHoverBg);

            _clockStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 2, 7, 2) };
            _clockTime = new TextBlock { FontSize = 12.5, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Text = DateTime.Now.ToString("HH:mm") };
            _clockDate = new TextBlock { FontSize = 9.8, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0), Text = DateTime.Now.ToString("M/d") };
            _clockStack.Children.Add(_clockTime);
            _clockStack.Children.Add(_clockDate);
            _clockBtn.Children.Add(_clockStack);

            _clockBtn.MouseEnter += delegate
            {
                _clockHoverBg.Background = GetHoverBrush(0.18);
                ShowControlTip("clock", DateTime.Now.ToString("yyyy年M月d日 dddd"), _clockBtn);
            };
            _clockBtn.MouseLeave += delegate { _clockHoverBg.Background = Brushes.Transparent; };
            _clockBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Native.SendWinCombo(Native.VK_A);
            };
            _rightZone.Children.Add(_clockBtn);

            // One-Click Floating Orb Mode Button (◎)
            ScaleTransform dummyOrbScale;
            _orbBtn = CreateActionSlot(out _orbHoverBg, out dummyOrbScale);
            _orbIconScale = new ScaleTransform(1.0, 1.0);
            _orbBtnIcon = new Canvas
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _orbIconScale
            };
            _orbBtn.Children.Add(_orbBtnIcon);
            _orbBtn.MouseEnter += delegate
            {
                _orbHoverBg.Background = GetHoverBrush(0.18);
                ShowControlTip("orb", "一键收纳为迷你悬浮球（按住 Ctrl 随时呼出轮盘）", _orbBtn);
            };
            _orbBtn.MouseLeave += delegate { _orbHoverBg.Background = Brushes.Transparent; };
            _orbBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                EnterOrbMode();
            };
            _rightZone.Children.Add(_orbBtn);

            // Settings Gear
            ScaleTransform dummyGearScale;
            _gearBtn = CreateActionSlot(out _gearHoverBg, out dummyGearScale);
            _gearIconScale = new ScaleTransform(1.0, 1.0);
            _gearIcon = new Canvas
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _gearIconScale
            };
            _gearBtn.Children.Add(_gearIcon);
            _gearBtn.MouseEnter += delegate
            {
                _gearHoverBg.Background = GetHoverBrush(0.18);
                ShowControlTip("gear", "外观、横竖屏、悬浮球与轮盘设置", _gearBtn);
            };
            _gearBtn.MouseLeave += delegate { _gearHoverBg.Background = Brushes.Transparent; };
            _gearBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                if (_settingsPopup != null && _settingsPopup.IsShowingOrOpen)
                {
                    _settingsPopup.CloseAnimated();
                }
                else
                {
                    CloseAllPopups();
                    EnsureSettings().OpenNearIcon(BuildPopupAnchor(_gearBtn));
                }
            };
            _rightZone.Children.Add(_gearBtn);

            // Show Desktop Micro-Pill
            _desktopBtn = new Grid
            {
                Width = 12,
                VerticalAlignment = VerticalAlignment.Stretch,
                Cursor = Cursors.Hand,
                Margin = new Thickness(3, 0, 0, 0),
                Background = Brushes.Transparent
            };
            _desktopPill = new Border
            {
                Width = 3.5,
                Height = 22,
                CornerRadius = new CornerRadius(1.75),
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _desktopBtn.Children.Add(_desktopPill);
            _desktopBtn.MouseEnter += delegate
            {
                _desktopPill.Background = new SolidColorBrush(Color.FromArgb(240, 96, 195, 255));
                ShowControlTip("desk", "显示桌面（最小化全部窗口）", _desktopBtn);
            };
            _desktopBtn.MouseLeave += delegate { UpdateDesktopPillIdleBrush(); };
            _desktopBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Native.ShowDesktop();
            };
            _rightZone.Children.Add(_desktopBtn);
        }

        private Grid CreateActionSlot(out Border hoverBg, out ScaleTransform scale)
        {
            Grid g = new Grid { Cursor = Cursors.Hand, VerticalAlignment = VerticalAlignment.Center, Background = Brushes.Transparent, Margin = new Thickness(1, 0, 1, 0) };
            hoverBg = new Border { CornerRadius = new CornerRadius(10), Background = Brushes.Transparent };
            g.Children.Add(hoverBg);
            scale = new ScaleTransform(1.0, 1.0);
            g.RenderTransformOrigin = new Point(0.5, 0.5);
            g.RenderTransform = scale;
            return g;
        }

        private UIElement BuildWindowsLogo()
        {
            Grid logo = new Grid { Width = 18, Height = 18, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            LinearGradientBrush br = new LinearGradientBrush(Color.FromArgb(255, 96, 208, 255), Color.FromArgb(255, 34, 144, 245), 45);
            double tile = 8.0, gap = 2.0;
            double[,] coords = new double[,] { { 0, 0 }, { tile + gap, 0 }, { 0, tile + gap }, { tile + gap, tile + gap } };
            for (int i = 0; i < 4; i++)
            {
                logo.Children.Add(new Border
                {
                    Width = tile,
                    Height = tile,
                    CornerRadius = new CornerRadius(1.8),
                    Background = br,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Top,
                    Margin = new Thickness(coords[i, 0], coords[i, 1], 0, 0)
                });
            }
            return logo;
        }

        // Sleek layered frosted folder-stack icon for Desktop Stack
        private UIElement BuildDesktopStackIcon()
        {
            Canvas c = new Canvas { Width = 24, Height = 24, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };

            // Back stacked card
            Border backCard = new Border
            {
                Width = 16,
                Height = 12,
                CornerRadius = new CornerRadius(3),
                Background = new SolidColorBrush(Color.FromArgb(140, 140, 210, 255))
            };
            Canvas.SetLeft(backCard, 4);
            Canvas.SetTop(backCard, 2);
            c.Children.Add(backCard);

            // Middle folder tab
            Border tab = new Border
            {
                Width = 9,
                Height = 5,
                CornerRadius = new CornerRadius(2, 2, 0, 0),
                Background = new SolidColorBrush(Color.FromArgb(245, 72, 178, 255))
            };
            Canvas.SetLeft(tab, 2);
            Canvas.SetTop(tab, 5);
            c.Children.Add(tab);

            // Front sleek gradient folder body
            Border body = new Border
            {
                Width = 20,
                Height = 14,
                CornerRadius = new CornerRadius(3.5),
                Background = new LinearGradientBrush(Color.FromArgb(255, 98, 204, 255), Color.FromArgb(255, 36, 134, 238), 75),
                BorderBrush = new SolidColorBrush(Color.FromArgb(110, 255, 255, 255)),
                BorderThickness = new Thickness(0.8)
            };
            Canvas.SetLeft(body, 2);
            Canvas.SetTop(body, 7.5);
            c.Children.Add(body);

            return c;
        }

        private void RedrawSystemIcons()
        {
            Brush fg = _cfg.IsLightTheme
                ? new SolidColorBrush(Color.FromArgb(230, 26, 32, 42))
                : new SolidColorBrush(Color.FromArgb(238, 240, 245, 252));
            Brush mutedFg = _cfg.IsLightTheme
                ? new SolidColorBrush(Color.FromArgb(120, 40, 48, 60))
                : new SolidColorBrush(Color.FromArgb(125, 220, 228, 240));

            // 1. Clean Desktop Icon (minimal 2x2 desktop icon grid; dashed/dimmed when hidden)
            _cleanDeskIcon.Children.Clear();
            bool deskHidden = !Native.AreDesktopIconsVisible();
            Brush gridBrush = deskHidden ? new SolidColorBrush(Color.FromArgb(245, 92, 198, 255)) : fg;
            double[,] pts = new double[,] { { 3, 3 }, { 11, 3 }, { 3, 11 }, { 11, 11 } };
            for (int i = 0; i < 4; i++)
            {
                Border sq = new Border
                {
                    Width = 5.5,
                    Height = 5.5,
                    CornerRadius = new CornerRadius(1.5),
                    Background = deskHidden ? Brushes.Transparent : gridBrush,
                    BorderBrush = gridBrush,
                    BorderThickness = new Thickness(1.3)
                };
                Canvas.SetLeft(sq, pts[i, 0]);
                Canvas.SetTop(sq, pts[i, 1]);
                _cleanDeskIcon.Children.Add(sq);
            }
            if (deskHidden)
            {
                Line slash = new Line { X1 = 2.5, Y1 = 17.5, X2 = 17.5, Y2 = 2.5, Stroke = gridBrush, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                _cleanDeskIcon.Children.Add(slash);
            }
            _cleanDeskDot.Visibility = deskHidden ? Visibility.Visible : Visibility.Collapsed;

            // 2. Wi-Fi Vector Icon
            _wifiIcon.Children.Clear();
            Brush wOuter = (_cachedNet.IsConnected && _cachedNet.SignalPercent >= 65) ? fg : mutedFg;
            Brush wMid = (_cachedNet.IsConnected && _cachedNet.SignalPercent >= 30) ? fg : mutedFg;
            Brush wDot = _cachedNet.IsConnected ? fg : new SolidColorBrush(Color.FromArgb(220, 255, 115, 115));

            _wifiIcon.Children.Add(MakeArcPath("M 2,7 A 10,10 0 0 1 16,7", wOuter, 1.6));
            _wifiIcon.Children.Add(MakeArcPath("M 4.6,10 A 6.5,6.5 0 0 1 13.4,10", wMid, 1.6));
            Ellipse dot = new Ellipse { Width = 3.2, Height = 3.2, Fill = wDot };
            Canvas.SetLeft(dot, 7.4);
            Canvas.SetTop(dot, 12.2);
            _wifiIcon.Children.Add(dot);

            // 3. Volume Vector Icon
            _volIcon.Children.Clear();
            System.Windows.Shapes.Path spk = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 2,7 L 5.5,7 L 9.5,3.5 L 9.5,14.5 L 5.5,11 L 2,11 Z"),
                Fill = fg
            };
            _volIcon.Children.Add(spk);

            if (_cachedMuted || _cachedVol == 0)
            {
                Brush xBr = new SolidColorBrush(Color.FromArgb(235, 255, 110, 110));
                _volIcon.Children.Add(new Line { X1 = 12, Y1 = 6.5, X2 = 16.5, Y2 = 11.5, Stroke = xBr, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                _volIcon.Children.Add(new Line { X1 = 16.5, Y1 = 6.5, X2 = 12, Y2 = 11.5, Stroke = xBr, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }
            else
            {
                if (_cachedVol >= 1)
                    _volIcon.Children.Add(MakeArcPath("M 11.8,6.5 A 3.8,3.8 0 0 1 11.8,11.5", fg, 1.5));
                if (_cachedVol >= 50)
                    _volIcon.Children.Add(MakeArcPath("M 14.0,4.3 A 6.8,6.8 0 0 1 14.0,13.7", fg, 1.5));
            }

            // 4. Settings Gear Vector Icon
            _gearIcon.Children.Clear();
            Ellipse ring = new Ellipse { Width = 9.5, Height = 9.5, Stroke = fg, StrokeThickness = 1.6 };
            Canvas.SetLeft(ring, 4.25);
            Canvas.SetTop(ring, 4.25);
            _gearIcon.Children.Add(ring);
            Ellipse center = new Ellipse { Width = 3.2, Height = 3.2, Fill = fg };
            Canvas.SetLeft(center, 7.4);
            Canvas.SetTop(center, 7.4);
            _gearIcon.Children.Add(center);
            for (int a = 0; a < 8; a++)
            {
                double rad = a * Math.PI / 4.0;
                double x1 = 9 + Math.Cos(rad) * 5.2;
                double y1 = 9 + Math.Sin(rad) * 5.2;
                double x2 = 9 + Math.Cos(rad) * 7.2;
                double y2 = 9 + Math.Sin(rad) * 7.2;
                _gearIcon.Children.Add(new Line { X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = fg, StrokeThickness = 1.7, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }

            // 5. Background System Tray Chevron Vector Icon (⌃)
            if (_trayBtnIcon != null)
            {
                _trayBtnIcon.Children.Clear();
                string chevronData = (_cfg.AnchorMode == BarAnchorMode.LeftCenter)
                    ? "M 6.5,4.5 L 11.5,9 L 6.5,13.5"
                    : (_cfg.AnchorMode == BarAnchorMode.RightCenter
                        ? "M 11.5,4.5 L 6.5,9 L 11.5,13.5"
                        : (_cfg.AnchorMode == BarAnchorMode.TopCenter
                            ? "M 4.5,6.5 L 9,11.5 L 13.5,6.5"
                            : "M 4.5,11.5 L 9,6.5 L 13.5,11.5"));
                _trayBtnIcon.Children.Add(MakeArcPath(chevronData, fg, 1.8));
                Ellipse trayDot = new Ellipse { Width = 3.0, Height = 3.0, Fill = new SolidColorBrush(Color.FromArgb(235, 92, 198, 255)) };
                Canvas.SetLeft(trayDot, 7.5);
                Canvas.SetTop(trayDot, 13.2);
                if (!IsVertical && _cfg.AnchorMode != BarAnchorMode.TopCenter)
                    _trayBtnIcon.Children.Add(trayDot);
            }

            // 6. Floating Orb Mode Vector Icon (◎)
            if (_orbBtnIcon != null)
            {
                _orbBtnIcon.Children.Clear();
                Ellipse outerOrb = new Ellipse { Width = 13.0, Height = 13.0, Stroke = fg, StrokeThickness = 1.5 };
                Canvas.SetLeft(outerOrb, 2.5);
                Canvas.SetTop(outerOrb, 2.5);
                _orbBtnIcon.Children.Add(outerOrb);
                Ellipse innerOrb = new Ellipse { Width = 5.2, Height = 5.2, Fill = new SolidColorBrush(Color.FromArgb(245, 92, 198, 255)) };
                Canvas.SetLeft(innerOrb, 6.4);
                Canvas.SetTop(innerOrb, 6.4);
                _orbBtnIcon.Children.Add(innerOrb);
            }

            // 7. This PC (我的电脑) Crisp Vector Monitor Icon
            if (_thisPcIcon != null)
            {
                _thisPcIcon.Children.Clear();
                Border mon = new Border
                {
                    Width = 15.0,
                    Height = 10.5,
                    CornerRadius = new CornerRadius(2.2),
                    Background = new LinearGradientBrush(Color.FromArgb(145, 76, 186, 255), Color.FromArgb(135, 38, 122, 236), 45),
                    BorderBrush = fg,
                    BorderThickness = new Thickness(1.35)
                };
                Canvas.SetLeft(mon, 2.5);
                Canvas.SetTop(mon, 2.5);
                _thisPcIcon.Children.Add(mon);
                _thisPcIcon.Children.Add(new Line { X1 = 10.0, Y1 = 13.2, X2 = 10.0, Y2 = 16.0, Stroke = fg, StrokeThickness = 1.5 });
                _thisPcIcon.Children.Add(new Line { X1 = 6.2, Y1 = 16.4, X2 = 13.8, Y2 = 16.4, Stroke = fg, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }

            // 8. Recycle Bin (回收站) Crisp Vector Trash-Can Icon
            if (_recycleIcon != null)
            {
                _recycleIcon.Children.Clear();
                bool hasTrash = (_cachedRecycleCount > 0);
                Brush binAccent = hasTrash ? new SolidColorBrush(Color.FromArgb(245, 255, 174, 82)) : fg;
                // Lid & handle
                _recycleIcon.Children.Add(new Line { X1 = 7.4, Y1 = 3.2, X2 = 12.6, Y2 = 3.2, Stroke = binAccent, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                _recycleIcon.Children.Add(new Line { X1 = 4.2, Y1 = 5.4, X2 = 15.8, Y2 = 5.4, Stroke = binAccent, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                // Tapered bin body
                System.Windows.Shapes.Path body = new System.Windows.Shapes.Path
                {
                    Data = Geometry.Parse("M 5.4,6.2 L 6.4,16.4 Q 6.5,17.2 7.4,17.2 L 12.6,17.2 Q 13.5,17.2 13.6,16.4 L 14.6,6.2"),
                    Stroke = binAccent,
                    StrokeThickness = 1.45,
                    Fill = hasTrash ? new SolidColorBrush(Color.FromArgb(52, 255, 168, 76)) : Brushes.Transparent
                };
                _recycleIcon.Children.Add(body);
                _recycleIcon.Children.Add(new Line { X1 = 8.4, Y1 = 8.5, X2 = 8.7, Y2 = 14.4, Stroke = binAccent, StrokeThickness = 1.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                _recycleIcon.Children.Add(new Line { X1 = 11.6, Y1 = 8.5, X2 = 11.3, Y2 = 14.4, Stroke = binAccent, StrokeThickness = 1.2, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                if (_recycleDot != null) _recycleDot.Visibility = hasTrash ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private System.Windows.Shapes.Path MakeArcPath(string data, Brush stroke, double thickness)
        {
            return new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse(data),
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
        }

        private void UpdateCleanDesktopVisual()
        {
            _lastSysIconSignature = null;
            RedrawSystemIcons();
        }

        private Border MakeDivider()
        {
            return new Border
            {
                Width = 1,
                Height = 20,
                Margin = new Thickness(6, 0, 6, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private DesktopStackPopup EnsureDesktopStack()
        {
            if (_desktopStackPopup == null)
                _desktopStackPopup = new DesktopStackPopup(_cfg, PinExeFromPopup, PulseDesktopStackIcon);
            return _desktopStackPopup;
        }

        private ControlCenterPopup EnsureControlCenter()
        {
            if (_controlCenterPopup == null)
                _controlCenterPopup = new ControlCenterPopup(_cfg, OnSystemControlChanged);
            return _controlCenterPopup;
        }

        private SettingsPopup EnsureSettings()
        {
            if (_settingsPopup == null)
                _settingsPopup = new SettingsPopup(_cfg, OnSettingsChanged, delegate { Close(); });
            return _settingsPopup;
        }

        private WindowPreviewPopup EnsurePreview()
        {
            if (_previewPopup == null)
                _previewPopup = new WindowPreviewPopup(_cfg, delegate { RefreshWindows(false); });
            return _previewPopup;
        }

        private SystemTrayPopup EnsureTray()
        {
            if (_trayPopup == null)
                _trayPopup = new SystemTrayPopup(_cfg);
            return _trayPopup;
        }

        private AllAppsPopup EnsureAllApps()
        {
            if (_allAppsPopup == null)
            {
                _allAppsPopup = new AllAppsPopup(
                    _cfg,
                    delegate (DockItemView it) { HandleItemLeftClick(it); },
                    delegate (DockItemView it)
                    {
                        if (it.IsRunning) Native.PostMessage(it.Windows[0].Hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                        else LaunchApp(it.ExePath);
                    },
                    delegate (DockItemView it) { return BuildItemContextMenu(it); },
                    delegate { RefreshWindows(false); return _items; },
                    delegate { CloseAllPopups(); EnsureTray().OpenNear(BuildPopupAnchor(_trayBtn)); },
                    delegate { CloseAllPopups(); EnsureDesktopStack().OpenFromIcon(BuildPopupAnchor(_stackBtn)); },
                    ExitOrbMode);
            }
            return _allAppsPopup;
        }

        private void ToggleStartMenu()
        {
            if (_fullscreenHidden) return;
            if (_cfg.UseCustomStartMenu)
            {
                if (_startMenuPopup != null && _startMenuPopup.IsShowingOrOpen)
                {
                    _startMenuPopup.CloseAnimated();
                }
                else
                {
                    CloseAllPopups();
                    RefreshWindows(false);
                    try
                    {
                        EnsureStartMenu().OpenNear(_items, BuildPopupAnchor(_startBtn));
                    }
                    catch (Exception ex)
                    {
                        FrostLog.Write("磨砂开始菜单打开失败，已回退原生菜单", ex);
                        _startMenuPopup = null;
                        Native.OpenNativeStartMenu();
                    }
                }
            }
            else
            {
                CloseAllPopups();
                Native.OpenNativeStartMenu();
            }
        }

        private StartMenuPopup EnsureStartMenu()
        {
            if (_startMenuPopup == null)
            {
                _startMenuPopup = new StartMenuPopup(
                    _cfg,
                    delegate (DockItemView it)
                    {
                        // From Start, clicking a running app should bring it
                        // forward, never minimize it like a taskbar toggle.
                        if (it.IsRunning && it.Windows.Count == 1)
                        {
                            WindowEntry w = it.Windows[0];
                            if (Native.IsIconic(w.Hwnd)) Native.ShowWindow(w.Hwnd, Native.SW_RESTORE);
                            Native.SetForegroundWindow(w.Hwnd);
                            RefreshWindows(false);
                        }
                        else
                        {
                            HandleItemLeftClick(it);
                        }
                    },
                    delegate { Native.OpenNativeStartMenu(); },
                    TogglePinPath,
                    delegate (string p) { return AppConfig.ContainsPath(_cfg.PinnedPaths, p); });
            }
            return _startMenuPopup;
        }

        private RadialWheelPopup EnsureRadialWheel()
        {
            if (_radialWheel == null)
                _radialWheel = new RadialWheelPopup(_cfg);
            return _radialWheel;
        }

        private FloatingOrbWindow EnsureOrb()
        {
            if (_orbWindow == null)
            {
                _orbWindow = new FloatingOrbWindow(
                    _cfg,
                    ExitOrbMode,
                    delegate (PopupAnchor a, bool wifi) { CloseAllPopups(); EnsureControlCenter().OpenFromIcon(a, wifi); },
                    delegate (PopupAnchor a) { CloseAllPopups(); RefreshWindows(false); EnsureAllApps().OpenNear(_items, a); },
                    delegate (PopupAnchor a) { CloseAllPopups(); EnsureTray().OpenNear(a); },
                    delegate (PopupAnchor a) { CloseAllPopups(); EnsureDesktopStack().OpenFromIcon(a); },
                    delegate (PopupAnchor a) { CloseAllPopups(); EnsureSettings().OpenNearIcon(a); },
                    delegate { OpenRadialWheel(true); },
                    delegate
                    {
                        RunAfterMs(20, delegate
                        {
                            ImeHelper.ToggleChineseEnglish(_hwnd, _lastRealFgHwnd);
                            RunAfterMs(50, delegate { RefreshImeStatus(true); });
                        });
                    },
                    AdjustVolumeByDelta,
                    delegate { Close(); });
            }
            return _orbWindow;
        }

        private bool IsAnyPopupOpen(bool includePreview)
        {
            if (_desktopStackPopup != null && _desktopStackPopup.IsShowingOrOpen) return true;
            if (_controlCenterPopup != null && _controlCenterPopup.IsShowingOrOpen) return true;
            if (_settingsPopup != null && _settingsPopup.IsShowingOrOpen) return true;
            if (_trayPopup != null && _trayPopup.IsShowingOrOpen) return true;
            if (_allAppsPopup != null && _allAppsPopup.IsShowingOrOpen) return true;
            if (_startMenuPopup != null && _startMenuPopup.IsShowingOrOpen) return true;
            if (includePreview && _previewPopup != null && _previewPopup.IsShowingOrOpen) return true;
            return false;
        }

        private void TrimMemory(bool fullGen2)
        {
            try
            {
                HighResIconCache.TrimIfLarge();
                if (fullGen2)
                {
                    try { System.Runtime.GCSettings.LargeObjectHeapCompactionMode = System.Runtime.GCLargeObjectHeapCompactionMode.CompactOnce; } catch { }
                    GC.Collect(2, GCCollectionMode.Forced, true);
                    GC.WaitForPendingFinalizers();
                    GC.Collect(2, GCCollectionMode.Forced, true);
                }
                else GC.Collect(1, GCCollectionMode.Optimized, false);
                Native.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1);
            }
            catch { }
        }

        // Release popup UI trees once hidden so idle memory stays low.
        // The Start menu shortcut cache is static, so its window can go too.
        private void ReleaseHiddenPopups()
        {
            bool released = false;
            try
            {
                if (_settingsPopup != null && !_settingsPopup.IsVisible) { _settingsPopup.Close(); _settingsPopup = null; released = true; }
                if (_controlCenterPopup != null && !_controlCenterPopup.IsVisible) { _controlCenterPopup.Close(); _controlCenterPopup = null; released = true; }
                if (_trayPopup != null && !_trayPopup.IsVisible) { _trayPopup.Close(); _trayPopup = null; released = true; }
                if (_allAppsPopup != null && !_allAppsPopup.IsVisible) { _allAppsPopup.Close(); _allAppsPopup = null; released = true; }
                if (_desktopStackPopup != null && !_desktopStackPopup.IsVisible) { _desktopStackPopup.Close(); _desktopStackPopup = null; released = true; }
                if (_startMenuPopup != null && !_startMenuPopup.IsVisible) { _startMenuPopup.Close(); _startMenuPopup = null; released = true; }
                if (_previewPopup != null && !_previewPopup.IsVisible) { _previewPopup.Close(); _previewPopup = null; released = true; }
                if (_radialWheel != null && !_radialWheel.IsOpen && !_radialWheel.IsVisible) { _radialWheel.Close(); _radialWheel = null; released = true; }
            }
            catch { }
            if (released) TrimMemory(true);
        }

        private void ToggleControlCenter(FrameworkElement anchor, bool expandWifi)
        {
            if (_controlCenterPopup != null && _controlCenterPopup.IsShowingOrOpen)
            {
                _controlCenterPopup.CloseAnimated();
            }
            else
            {
                CloseAllPopups();
                EnsureControlCenter().OpenFromIcon(BuildPopupAnchor(anchor), expandWifi);
            }
        }

        private void CloseAllPopups()
        {
            if (_desktopStackPopup != null && _desktopStackPopup.IsShowingOrOpen) _desktopStackPopup.CloseWithGenieSuction();
            if (_controlCenterPopup != null && _controlCenterPopup.IsShowingOrOpen) _controlCenterPopup.CloseAnimated();
            if (_settingsPopup != null && _settingsPopup.IsShowingOrOpen) _settingsPopup.CloseAnimated();
            if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.CloseAnimated();
            if (_trayPopup != null && _trayPopup.IsShowingOrOpen) _trayPopup.CloseAnimated();
            if (_allAppsPopup != null && _allAppsPopup.IsShowingOrOpen) _allAppsPopup.CloseAnimated();
            if (_startMenuPopup != null && _startMenuPopup.IsShowingOrOpen) _startMenuPopup.CloseAnimated();
        }

        // ==================== FULLSCREEN / GAME MODE ====================
        // A borderless-fullscreen game sits under every Topmost window, so
        // the only correct behavior is to get completely out of the way:
        // hide bar/orb/cat/popups, pause the Ctrl wheel and the refresh
        // timers, and come back when the foreground app leaves fullscreen.

        private void UpdateFullscreenMode(bool force)
        {
            if (!_cfg.HideInFullscreen)
            {
                if (_fullscreenHidden) ExitFullscreenMode();
                return;
            }

            DateTime now = DateTime.UtcNow;
            if (!force && now < _nextFullscreenCheckUtc) return;
            _nextFullscreenCheckUtc = now.AddMilliseconds(_fullscreenHidden ? 500 : 200);

            bool fullscreen = Native.IsForegroundFullscreen();
            if (fullscreen && !_fullscreenHidden) EnterFullscreenMode();
            else if (!fullscreen && _fullscreenHidden) ExitFullscreenMode();
        }

        // The Ctrl radial wheel must never fight FrostBar's own popups:
        // while the desktop drawer is open, Ctrl+wheel zooms file icons,
        // so holding Ctrl there must not also bloom the wheel. Same for
        // search boxes in other popups. Fullscreen suppresses it too.
        private void UpdateCtrlSuppression()
        {
            if (_ctrlMonitor == null) return;
            _ctrlMonitor.Suppressed = _fullscreenHidden || IsAnyPopupOpen(false);
            _ctrlMonitor.WinKeySuppressed = _fullscreenHidden;
        }

        private void EnterFullscreenMode()
        {
            _fullscreenHidden = true;
            UpdateCtrlSuppression();
            CloseAllPopups();
            if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.CancelAndClose();
            if (_previewDwellTimer != null) _previewDwellTimer.Stop();
            _tip.Hide();
            if (_catPet != null) _catPet.SetEnabled(false);
            if (_orbWindow != null) _orbWindow.Hide();
            Hide();
            DetachRendering();
        }

        private void ExitFullscreenMode()
        {
            _fullscreenHidden = false;
            UpdateCtrlSuppression();
            if (_userHidden) return;

            if (_cfg.OrbMode)
            {
                FloatingOrbWindow orb = EnsureOrb();
                orb.UpdateStatus(_cachedNet, _cachedVol, _cachedMuted, _cachedImeLabel, _cachedImeIsChinese, CountRunningApps(), _cachedRecycleCount > 0);
                orb.ShowOrb();
            }
            else
            {
                Show();
                ApplyVisualStyle();
                PositionBar();
            }
            RefreshSystemStatus();
            RefreshWindows(true);
            RefreshImeStatus(true);
        }

        private DockEdge GetCurrentDockEdge()
        {
            if (_cfg.AnchorMode == BarAnchorMode.LeftCenter) return DockEdge.Left;
            if (_cfg.AnchorMode == BarAnchorMode.RightCenter) return DockEdge.Right;
            if (_cfg.AnchorMode == BarAnchorMode.TopCenter) return DockEdge.Top;
            if (_cfg.AnchorMode == BarAnchorMode.BottomCenter) return DockEdge.Bottom;
            return IsBarInTopHalf() ? DockEdge.Top : DockEdge.Bottom;
        }

        private PopupAnchor BuildPopupAnchor(FrameworkElement target)
        {
            if (_cfg.OrbMode && _orbWindow != null && _orbWindow.IsVisible)
                return _orbWindow.BuildAnchorForElement(null);

            double cx = Left + ActualWidth / 2.0;
            double cy = Top + ActualHeight / 2.0;
            if (target != null)
            {
                try
                {
                    Point p = target.TranslatePoint(new Point(target.ActualWidth / 2.0, target.ActualHeight / 2.0), this);
                    cx = Left + p.X;
                    cy = Top + p.Y;
                }
                catch { }
            }

            return new PopupAnchor
            {
                Edge = GetCurrentDockEdge(),
                AnchorCenterX = cx,
                AnchorCenterY = cy,
                BarVisualLeft = Left + _glass.Margin.Left,
                BarVisualRight = Left + ActualWidth - _glass.Margin.Right,
                BarVisualTop = GetVisualTopDip(),
                BarVisualBottom = GetVisualBottomDip(),
                BarOuterLeft = Left,
                BarOuterWidth = ActualWidth
            };
        }

        private int CountRunningApps()
        {
            int c = 0;
            for (int i = 0; i < _items.Count; i++) if (_items[i].IsRunning) c++;
            return c;
        }

        private void EnterOrbMode()
        {
            CloseAllPopups();
            _tip.Hide();
            _cfg.OrbMode = true;
            _cfg.Save();
            if (_catPet != null) _catPet.SetEnabled(false);
            Hide();
            if (_fullscreenHidden)
            {
                if (_orbWindow != null) _orbWindow.Hide();
                return;
            }
            FloatingOrbWindow orb = EnsureOrb();
            orb.UpdateStatus(_cachedNet, _cachedVol, _cachedMuted, _cachedImeLabel, _cachedImeIsChinese, CountRunningApps(), _cachedRecycleCount > 0);
            orb.ShowOrb();
            RunAfterMs(600, delegate { TrimMemory(true); });
        }

        private void ExitOrbMode()
        {
            CloseAllPopups();
            _cfg.OrbMode = false;
            _cfg.Save();
            if (_orbWindow != null) _orbWindow.Hide();
            if (_fullscreenHidden) return;
            Show();
            ApplyVisualStyle();
            RebuildAppItemSizes();
            PositionBar();
        }

        private void ConfigureAppsScrollCueLayout(bool vert)
        {
            if (_scrollPrevCue == null || _scrollNextCue == null) return;
            if (vert)
            {
                _scrollPrevGlyph.Text = "▲";
                _scrollNextGlyph.Text = "▼";
                _scrollPrevCue.Width = 26;
                _scrollPrevCue.Height = 14;
                _scrollPrevCue.HorizontalAlignment = HorizontalAlignment.Center;
                _scrollPrevCue.VerticalAlignment = VerticalAlignment.Top;
                _scrollPrevCue.Margin = new Thickness(0, 1, 0, 0);

                _scrollNextCue.Width = 26;
                _scrollNextCue.Height = 14;
                _scrollNextCue.HorizontalAlignment = HorizontalAlignment.Center;
                _scrollNextCue.VerticalAlignment = VerticalAlignment.Bottom;
                _scrollNextCue.Margin = new Thickness(0, 0, 0, 1);
            }
            else
            {
                _scrollPrevGlyph.Text = "◀";
                _scrollNextGlyph.Text = "▶";
                _scrollPrevCue.Width = 14;
                _scrollPrevCue.Height = 26;
                _scrollPrevCue.HorizontalAlignment = HorizontalAlignment.Left;
                _scrollPrevCue.VerticalAlignment = VerticalAlignment.Center;
                _scrollPrevCue.Margin = new Thickness(1, 0, 0, 0);

                _scrollNextCue.Width = 14;
                _scrollNextCue.Height = 26;
                _scrollNextCue.HorizontalAlignment = HorizontalAlignment.Right;
                _scrollNextCue.VerticalAlignment = VerticalAlignment.Center;
                _scrollNextCue.Margin = new Thickness(0, 0, 1, 0);
            }
        }

        private void UpdateAppsScrollCues()
        {
            if (_appsScroll == null || _scrollPrevCue == null || _scrollNextCue == null) return;
            if (IsVertical)
            {
                bool canScroll = _appsScroll.ScrollableHeight > 2.0;
                _appsPanel.VerticalAlignment = canScroll ? VerticalAlignment.Top : VerticalAlignment.Center;
                _scrollPrevCue.Visibility = (canScroll && _appsScroll.VerticalOffset > 2.0) ? Visibility.Visible : Visibility.Collapsed;
                _scrollNextCue.Visibility = (canScroll && _appsScroll.VerticalOffset < _appsScroll.ScrollableHeight - 2.0) ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                bool canScroll = _appsScroll.ScrollableWidth > 2.0;
                _appsPanel.HorizontalAlignment = canScroll ? HorizontalAlignment.Left : HorizontalAlignment.Center;
                _scrollPrevCue.Visibility = (canScroll && _appsScroll.HorizontalOffset > 2.0) ? Visibility.Visible : Visibility.Collapsed;
                _scrollNextCue.Visibility = (canScroll && _appsScroll.HorizontalOffset < _appsScroll.ScrollableWidth - 2.0) ? Visibility.Visible : Visibility.Collapsed;
            }
        }

        private DispatcherTimer _saveIconSizeTimer;

        private void OnBarPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            // Ctrl+wheel over the bar resizes the bar and its icons.
            if ((Keyboard.Modifiers & ModifierKeys.Control) != 0)
            {
                e.Handled = true;
                if (_ctrlMonitor != null) _ctrlMonitor.CancelPendingTrigger();
                if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.CancelAndClose();
                int step = e.Delta > 0 ? 2 : -2;
                int next = Math.Max(24, Math.Min(52, _cfg.IconSize + step));
                if (next == _cfg.IconSize) return;
                _cfg.IconSize = next;
                ApplyVisualStyle();
                RebuildAppItemSizes();
                PositionBar();
                ShowControlTip("barsize", "任务栏图标 " + next + " px（Ctrl+滚轮调节）", _startBtn);
                if (_saveIconSizeTimer == null)
                {
                    _saveIconSizeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
                    _saveIconSizeTimer.Tick += delegate { _saveIconSizeTimer.Stop(); _cfg.Save(); };
                }
                _saveIconSizeTimer.Stop();
                _saveIconSizeTimer.Start();
                return;
            }
            if (_volBtn != null && _volBtn.IsMouseOver) return;
            OnAppsPreviewMouseWheel(sender, e);
        }

        private void OnAppsPreviewMouseWheel(object sender, MouseWheelEventArgs e)
        {
            if (_appsScroll == null) return;
            double maxOff = IsVertical ? _appsScroll.ScrollableHeight : _appsScroll.ScrollableWidth;
            if (maxOff <= 1.0) return;

            e.Handled = true;
            double dir = (e.Delta > 0) ? -1.0 : 1.0;
            ScrollAppsByStep(dir * 1.5);
        }

        private void ScrollAppsByStep(double slotCountDelta)
        {
            if (_appsScroll == null) return;
            double maxOff = IsVertical ? _appsScroll.ScrollableHeight : _appsScroll.ScrollableWidth;
            if (maxOff <= 1.0) return;

            double slotPitch = _cfg.IconSize + 18.0;
            double cur = IsVertical ? _appsScroll.VerticalOffset : _appsScroll.HorizontalOffset;
            if (Math.Abs(_targetScrollOffset - cur) > slotPitch * 4.0) _targetScrollOffset = cur;
            _targetScrollOffset = Math.Max(0.0, Math.Min(maxOff, _targetScrollOffset + slotCountDelta * slotPitch));

            _tip.Hide();
            if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.CloseAnimated();
            EnsureRendering();
        }

        private void AdjustVolumeByDelta(int delta)
        {
            int next = Math.Max(0, Math.Min(100, CoreAudioHelper.GetVolumePercent() + delta));
            CoreAudioHelper.SetVolumePercent(next);
            _cachedVol = next;
            _cachedMuted = (next == 0);
            _lastSysIconSignature = null;
            RedrawSystemIcons();
            if (_orbWindow != null && _orbWindow.IsVisible)
                _orbWindow.UpdateStatus(_cachedNet, _cachedVol, _cachedMuted, _cachedImeLabel, _cachedImeIsChinese, CountRunningApps(), _cachedRecycleCount > 0);
            ScheduleVolumeChime();
        }

        private void OpenRadialWheel(bool clickToSelectMode)
        {
            if (_fullscreenHidden) return;
            if (!clickToSelectMode && IsAnyPopupOpen(false)) return;
            RadialWheelPopup wheel = EnsureRadialWheel();
            CloseAllPopups();
            _tip.Hide();
            RefreshWindows(false);

            // Build ALL app slots (running apps first, then pinned apps -> paginated across wheel pages so ZERO apps are ever missed!)
            List<RadialWheelSlot> appSlots = new List<RadialWheelSlot>();
            List<DockItemView> ordered = new List<DockItemView>();
            for (int i = 0; i < _items.Count; i++) if (_items[i].IsRunning) ordered.Add(_items[i]);
            for (int i = 0; i < _items.Count; i++) if (!_items[i].IsRunning) ordered.Add(_items[i]);

            for (int i = 0; i < ordered.Count; i++)
            {
                DockItemView app = ordered[i];
                appSlots.Add(new RadialWheelSlot
                {
                    Label = app.DisplayName,
                    SubLabel = app.IsRunning
                        ? (app.Windows.Count > 1 ? string.Format("{0} 个窗口 · 选择", app.Windows.Count) : "切换到窗口")
                        : "启动应用",
                    Icon = app.IconImage != null ? app.IconImage.Source : null,
                    IsRunning = app.IsRunning,
                    WindowCount = app.Windows.Count,
                    OnExecute = delegate { HandleItemLeftClick(app); }
                });
            }

            // Fixed core utility slots on Page 1
            List<RadialWheelSlot> toolSlots = new List<RadialWheelSlot>();
            toolSlots.Add(new RadialWheelSlot
            {
                Label = "桌面文件",
                SubLabel = "打开桌面集合",
                Glyph = "📂",
                OnExecute = delegate { EnsureDesktopStack().OpenFromIcon(BuildPopupAnchor(_stackBtn)); }
            });
            toolSlots.Add(new RadialWheelSlot
            {
                Label = "后台软件",
                SubLabel = "微信/托盘应用",
                Glyph = "📥",
                OnExecute = delegate { EnsureTray().OpenNear(BuildPopupAnchor(_trayBtn)); }
            });
            bool inOrb = _cfg.OrbMode;
            toolSlots.Add(new RadialWheelSlot
            {
                Label = inOrb ? "展开状态栏" : "变悬浮球",
                SubLabel = inOrb ? "还原完整栏" : "极简状态模式",
                Glyph = inOrb ? "⤢" : "◎",
                OnExecute = delegate { if (inOrb) ExitOrbMode(); else EnterOrbMode(); }
            });

            wheel.OpenAtCursor(appSlots, toolSlots, clickToSelectMode);
        }

        private void PulseDesktopStackIcon()
        {
            if (_stackScale == null) return;
            System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames kf = new System.Windows.Media.Animation.DoubleAnimationUsingKeyFrames();
            kf.FillBehavior = System.Windows.Media.Animation.FillBehavior.Stop;
            kf.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(1.26, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(95))));
            kf.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(0.92, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(195))));
            kf.KeyFrames.Add(new System.Windows.Media.Animation.EasingDoubleKeyFrame(1.0, System.Windows.Media.Animation.KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(290))));
            _stackScale.BeginAnimation(ScaleTransform.ScaleXProperty, kf);
            _stackScale.BeginAnimation(ScaleTransform.ScaleYProperty, kf);
        }

        private double GetElementCenterXScreen(FrameworkElement el)
        {
            try
            {
                Point p = el.TranslatePoint(new Point(el.ActualWidth / 2.0, 0), this);
                return Left + p.X;
            }
            catch { return Left + ActualWidth / 2.0; }
        }

        private double GetVisualTopDip()
        {
            return Top + _glass.Margin.Top;
        }

        private double GetVisualBottomDip()
        {
            return Top + ActualHeight - _glass.Margin.Bottom;
        }

        private bool IsBarInTopHalf()
        {
            double midY = (GetVisualTopDip() + GetVisualBottomDip()) / 2.0;
            return midY < (SystemParameters.PrimaryScreenHeight / 2.0);
        }

        private void SetDragDotsOpacity(byte alpha)
        {
            if (_dragDots == null) return;
            Color c = _cfg.IsLightTheme ? Color.FromArgb(alpha, 30, 38, 50) : Color.FromArgb(alpha, 255, 255, 255);
            Brush b = new SolidColorBrush(c);
            foreach (UIElement el in _dragDots.Children)
            {
                Ellipse ep = el as Ellipse;
                if (ep != null) ep.Fill = b;
            }
        }

        private void OnSourceInitialized(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            HwndSource src = HwndSource.FromHwnd(_hwnd);
            if (src != null) src.AddHook(WndProcHook);

            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE,
                ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST);
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(Native.MA_NOACTIVATE);
            }
            return IntPtr.Zero;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            InitTrayIcon();
            InstallHooks();
            RefreshSystemStatus();
            ApplyVisualStyle();
            RefreshWindows(true);
            PositionBar();

            // Self-heal: if a previous instance crashed while the native
            // taskbar was hidden and the setting is now off, show it again.
            Native.SetNativeTaskbarVisible(!_cfg.HideNativeTaskbar);

            _ctrlMonitor = new GlobalCtrlMonitor(
                _cfg,
                Dispatcher,
                delegate { OpenRadialWheel(false); },
                delegate { if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.ExecuteAndClose(); },
                delegate { if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.CancelAndClose(); },
                delegate { if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.StepPage(1); },
                delegate { ToggleStartMenu(); });

            if (!_ctrlMonitor.IsInstalled && _cfg.RadialTrigger != RadialTriggerMode.Off && _trayIcon != null)
            {
                try
                {
                    _trayIcon.ShowBalloonTip(4000, "FrostBar",
                        "Ctrl 径向轮盘快捷键注册失败，其他功能不受影响。详情见 FrostBar.log。",
                        WinForms.ToolTipIcon.Warning);
                }
                catch { }
            }

            if (_cfg.OrbMode)
            {
                EnterOrbMode();
            }
            // Warm the Start-menu app cache so its first open is instant.
            RunAfterMs(2500, delegate { try { EnsureStartMenu().Preload(_items); } catch { } });
            // Note: other popups are intentionally NOT pre-built; keeping
            // their UI trees alive costs more memory than the one-time
            // construction saves. They are released after closing instead.
            UpdateFullscreenMode(true);

            _slowTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _slowTimer.Tick += delegate
            {
                if (_userHidden || _fullscreenHidden) return;
                RefreshWindows(false);
                _clockTime.Text = DateTime.Now.ToString("HH:mm");
                _clockDate.Text = DateTime.Now.ToString("M/d");
                _slowTickCount++;
                if (_slowTickCount % 300 == 0 && _ctrlMonitor != null)
                    _ctrlMonitor.RefreshHookIfIdle();
                if (_slowTickCount % 2 == 0)
                    RefreshSystemStatus();
                if (_orbWindow != null && _orbWindow.IsVisible)
                    _orbWindow.UpdateStatus(_cachedNet, _cachedVol, _cachedMuted, _cachedImeLabel, _cachedImeIsChinese, CountRunningApps(), _cachedRecycleCount > 0);
                if (!IsAnyPopupOpen(true))
                    ReleaseHiddenPopups();
                if (_slowTickCount % 15 == 0 && !_pointerInBar && !IsAnyPopupOpen(true))
                {
                    TrimMemory(_slowTickCount % 60 == 0);
                }
            };
            _slowTimer.Start();

            // Flush startup transient buffers (wallpaper decode / layout) right after first paint!
            RunAfterMs(2200, delegate { TrimMemory(true); });

            _autoHidePoll = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(85) };
            _autoHidePoll.Tick += OnAutoHidePollTick;
            _autoHidePoll.Start();

            _imeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
            _imeTimer.Tick += delegate
            {
                if (_userHidden || _fullscreenHidden || (!_cfg.ShowImeIndicator && !_cfg.OrbMode)) return;
                CaptureLastRealFg();
                RefreshImeStatus(false);
            };
            _imeTimer.Start();
            RefreshImeStatus(true);

            _volChimeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            _volChimeTimer.Tick += delegate
            {
                _volChimeTimer.Stop();
                CoreAudioHelper.PlayVolumeFeedback();
            };

            _previewDwellTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(160) };
            _previewDwellTimer.Tick += delegate
            {
                _previewDwellTimer.Stop();
                if (_fullscreenHidden || !_pointerInBar) return;
                if (IsAnyPopupOpen(false)) return;
                if (_pendingPreviewIndex >= 0 && _pendingPreviewIndex < _items.Count)
                {
                    DockItemView it = _items[_pendingPreviewIndex];
                    if (it.IsRunning)
                    {
                        _tip.Hide();
                        EnsurePreview().ShowForItem(it, BuildPopupAnchor(it.Root), false);
                    }
                }
            };

            try { Native.SetProcessWorkingSetSize(Process.GetCurrentProcess().Handle, -1, -1); } catch { }
        }

        private void ScheduleVolumeChime()
        {
            if (_volChimeTimer == null) return;
            _volChimeTimer.Stop();
            _volChimeTimer.Start();
        }

        private void RefreshImeStatus(bool forceVisual)
        {
            string label, tip;
            bool isCn;
            if (ImeHelper.GetForegroundImeInfo(_hwnd, out label, out tip, out isCn))
            {
                bool changed = forceVisual || label != _cachedImeLabel || isCn != _cachedImeIsChinese;
                _cachedImeLabel = label;
                _cachedImeTip = tip;
                _cachedImeIsChinese = isCn;
                if (changed) UpdateImeVisual();
            }
            else if (forceVisual)
            {
                UpdateImeVisual();
            }
        }

        private void UpdateImeVisual()
        {
            if (_imeText == null || _imePill == null) return;
            bool light = _cfg.IsLightTheme;
            _imeText.Text = _cachedImeLabel;

            if (_cachedImeIsChinese)
            {
                _imePill.Background = light
                    ? CreateFrozenBrush(Color.FromArgb(24, 0, 118, 215))
                    : CreateFrozenBrush(Color.FromArgb(40, 82, 186, 255));
                _imePill.BorderBrush = light
                    ? CreateFrozenBrush(Color.FromArgb(85, 0, 118, 215))
                    : CreateFrozenBrush(Color.FromArgb(110, 108, 202, 255));
                _imeText.Foreground = light
                    ? CreateFrozenBrush(Color.FromArgb(245, 0, 96, 190))
                    : CreateFrozenBrush(Color.FromArgb(250, 238, 246, 255));
            }
            else
            {
                _imePill.Background = light
                    ? CreateFrozenBrush(Color.FromArgb(18, 0, 0, 0))
                    : CreateFrozenBrush(Color.FromArgb(22, 255, 255, 255));
                _imePill.BorderBrush = light
                    ? CreateFrozenBrush(Color.FromArgb(55, 0, 0, 0))
                    : CreateFrozenBrush(Color.FromArgb(62, 255, 255, 255));
                _imeText.Foreground = light
                    ? CreateFrozenBrush(Color.FromArgb(225, 32, 40, 52))
                    : CreateFrozenBrush(Color.FromArgb(225, 218, 226, 238));
            }
        }

        private void RunAfterMs(int ms, Action action)
        {
            DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ms) };
            t.Tick += delegate { t.Stop(); action(); };
            t.Start();
        }

        private void CaptureLastRealFg()
        {
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && fg != _hwnd)
            {
                uint pid;
                Native.GetWindowThreadProcessId(fg, out pid);
                if (pid != (uint)Process.GetCurrentProcess().Id)
                    _lastRealFgHwnd = fg;
            }
        }

        private void ShowImeContextMenu()
        {
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            ModernUi.AddMenuItem(menu, _cachedImeIsChinese ? "切换为英文输入 (英)" : "切换为中文输入 (中)", delegate
            {
                RunAfterMs(25, delegate
                {
                    ImeHelper.ToggleChineseEnglish(_hwnd, _lastRealFgHwnd);
                    RunAfterMs(50, delegate { RefreshImeStatus(true); });
                });
            });
            ModernUi.AddMenuItem(menu, "秒切输入法 (搜狗 ↔ 微软)", delegate
            {
                RunAfterMs(25, delegate
                {
                    ImeHelper.SwitchInputMethod(_hwnd, _lastRealFgHwnd);
                    RunAfterMs(80, delegate { RefreshImeStatus(true); });
                });
            });
            ModernUi.AddMenuItem(menu, "呼出系统输入法列表 (Win + 空格)", delegate
            {
                RunAfterMs(25, delegate
                {
                    ImeHelper.OpenSystemImeSwitcher(_hwnd, _lastRealFgHwnd);
                    RunAfterMs(120, delegate { RefreshImeStatus(true); });
                });
            });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "语言与输入法设置 ↗", delegate { Native.OpenUri("ms-settings:regionlanguage"); });

            menu.PlacementTarget = _imeBtn;
            menu.Placement = IsBarInTopHalf()
                ? System.Windows.Controls.Primitives.PlacementMode.Bottom
                : System.Windows.Controls.Primitives.PlacementMode.Top;
            Native.SetForegroundWindow(_hwnd);
            menu.IsOpen = true;
        }

        private void RefreshSystemStatus()
        {
            _cachedVol = CoreAudioHelper.GetVolumePercent();
            _cachedMuted = CoreAudioHelper.IsMuted();
            _cachedNet = WifiHelper.GetStatus();
            _cachedRecycleCount = Native.GetRecycleBinItemCount();
            bool deskHidden = !Native.AreDesktopIconsVisible();

            int volBucket = (_cachedMuted || _cachedVol == 0) ? 0 : (_cachedVol < 50 ? 1 : 2);
            int sigBucket = !_cachedNet.IsConnected ? 0 : (_cachedNet.SignalPercent >= 65 ? 2 : (_cachedNet.SignalPercent >= 30 ? 1 : 0));
            bool hasTrash = (_cachedRecycleCount > 0);
            string sig = string.Format("{0}|{1}|{2}|{3}|{4}", volBucket, sigBucket, deskHidden, hasTrash, _cfg.IsLightTheme);
            if (sig != _lastSysIconSignature)
            {
                _lastSysIconSignature = sig;
                RedrawSystemIcons();
            }
        }

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            DetachRendering();
            try
            {
                // Always restore on exit, regardless of the saved setting,
                // so a config/state mismatch cannot strand the taskbar.
                Native.SetNativeTaskbarVisible(true);
            }
            catch { }

            try
            {
                if (_hookFg != IntPtr.Zero) { Native.UnhookWinEvent(_hookFg); _hookFg = IntPtr.Zero; }
                if (_hookObj != IntPtr.Zero) { Native.UnhookWinEvent(_hookObj); _hookObj = IntPtr.Zero; }
            }
            catch { }

            try
            {
                SystemEvents.DisplaySettingsChanged -= OnDisplayChanged;
                SystemEvents.UserPreferenceChanged -= OnUserPrefChanged;
                SystemEvents.SessionEnding -= OnSessionEnding;
            }
            catch { }

            try
            {
                if (_ctrlMonitor != null) { _ctrlMonitor.Dispose(); _ctrlMonitor = null; }
                if (_trayIcon != null) { _trayIcon.Visible = false; _trayIcon.Dispose(); _trayIcon = null; }
                if (_desktopStackPopup != null) { _desktopStackPopup.Close(); _desktopStackPopup = null; }
                if (_controlCenterPopup != null) { _controlCenterPopup.Close(); _controlCenterPopup = null; }
                if (_settingsPopup != null) { _settingsPopup.Close(); _settingsPopup = null; }
                if (_previewPopup != null) { _previewPopup.Close(); _previewPopup = null; }
                if (_trayPopup != null) { _trayPopup.Close(); _trayPopup = null; }
                if (_allAppsPopup != null) { _allAppsPopup.Close(); _allAppsPopup = null; }
                if (_startMenuPopup != null) { _startMenuPopup.Close(); _startMenuPopup = null; }
                if (_radialWheel != null) { _radialWheel.Close(); _radialWheel = null; }
                if (_orbWindow != null) { _orbWindow.Close(); _orbWindow = null; }
                if (_tip != null) { _tip.Close(); _tip = null; }
            }
            catch { }
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            Native.SetNativeTaskbarVisible(true);
        }

        private void OnDisplayChanged(object sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                WallpaperBackdrop.Reload();
                PositionBar();
                if (_orbWindow != null && _orbWindow.IsVisible) _orbWindow.PositionOrb();
            }));
        }

        private void OnUserPrefChanged(object sender, UserPreferenceChangedEventArgs e)
        {
            if (e.Category == UserPreferenceCategory.Desktop)
                Dispatcher.BeginInvoke(new Action(delegate { WallpaperBackdrop.Reload(); }));
        }

        private void InitTrayIcon()
        {
            _trayIcon = new WinForms.NotifyIcon();
            _trayIcon.Text = "FrostBar 磨砂任务栏（点击打开设置）";
            _trayIcon.Icon = CreateTrayIcon();
            _trayIcon.Visible = true;
            _trayIcon.MouseUp += delegate (object s, WinForms.MouseEventArgs e)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_fullscreenHidden) return;
                    if (_userHidden)
                    {
                        _userHidden = false;
                        if (_cfg.OrbMode) ExitOrbMode();
                        else Show();
                        _targetHideProgress = 0.0;
                        EnsureRendering();
                    }
                    EnsureSettings().OpenNearIcon(BuildPopupAnchor(null));
                }));
            };
        }

        private System.Drawing.Icon CreateTrayIcon()
        {
            try
            {
                System.Drawing.Icon exeIcon = System.Drawing.Icon.ExtractAssociatedIcon(Process.GetCurrentProcess().MainModule.FileName);
                if (exeIcon != null) return exeIcon;
            }
            catch { }

            using (System.Drawing.Bitmap bmp = new System.Drawing.Bitmap(32, 32, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (System.Drawing.Drawing2D.LinearGradientBrush br = new System.Drawing.Drawing2D.LinearGradientBrush(
                    new System.Drawing.Rectangle(2, 8, 28, 16),
                    System.Drawing.Color.FromArgb(245, 92, 200, 255),
                    System.Drawing.Color.FromArgb(245, 45, 130, 240), 45f))
                {
                    g.FillEllipse(br, 2, 8, 16, 16);
                    g.FillEllipse(br, 14, 8, 16, 16);
                    g.FillRectangle(br, 10, 8, 12, 16);
                }
                using (System.Drawing.SolidBrush w = new System.Drawing.SolidBrush(System.Drawing.Color.White))
                {
                    g.FillEllipse(w, 8, 14, 4, 4);
                    g.FillEllipse(w, 14, 14, 4, 4);
                    g.FillEllipse(w, 20, 14, 4, 4);
                }
                return System.Drawing.Icon.FromHandle(bmp.GetHicon());
            }
        }

        private void InstallHooks()
        {
            _winEventProc = new Native.WinEventDelegate(WinEventCallback);
            _hookFg = Native.SetWinEventHook(Native.EVENT_SYSTEM_FOREGROUND, Native.EVENT_SYSTEM_FOREGROUND, IntPtr.Zero, _winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
            _hookObj = Native.SetWinEventHook(Native.EVENT_OBJECT_CREATE, Native.EVENT_OBJECT_HIDE, IntPtr.Zero, _winEventProc, 0, 0, Native.WINEVENT_OUTOFCONTEXT);
        }

        private void WinEventCallback(IntPtr hHook, uint eventType, IntPtr hwnd, int idObj, int idChild, uint thread, uint time)
        {
            if (idObj != 0 || hwnd == IntPtr.Zero || hwnd == _hwnd) return;
            if (eventType == Native.EVENT_SYSTEM_FOREGROUND)
                Dispatcher.BeginInvoke(new Action(delegate { UpdateFullscreenMode(true); }));
            if ((DateTime.Now - _lastWinRefresh).TotalMilliseconds < 120) return;
            _lastWinRefresh = DateTime.Now;
            Dispatcher.BeginInvoke(new Action(delegate { RefreshWindows(false); }));
        }

        private void TogglePinPath(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return;
            if (AppConfig.ContainsPath(_cfg.PinnedPaths, exePath))
                _cfg.PinnedPaths.RemoveAll(delegate (string p) { return string.Equals(p, exePath, StringComparison.OrdinalIgnoreCase); });
            else if (File.Exists(exePath))
                _cfg.PinnedPaths.Add(exePath);
            _cfg.Save();
            RefreshWindows(true);
        }

        private void PinExeFromPopup(string exePath)
        {
            if (!string.IsNullOrEmpty(exePath) && File.Exists(exePath) && !AppConfig.ContainsPath(_cfg.PinnedPaths, exePath))
            {
                _cfg.PinnedPaths.Add(exePath);
                _cfg.Save();
                RefreshWindows(true);
            }
        }

        private void OnSystemControlChanged()
        {
            RefreshSystemStatus();
            if (_orbWindow != null && _orbWindow.IsVisible)
                _orbWindow.UpdateStatus(_cachedNet, _cachedVol, _cachedMuted, _cachedImeLabel, _cachedImeIsChinese, CountRunningApps(), _cachedRecycleCount > 0);
            PositionBar();
        }

        private void OnSettingsChanged()
        {
            if (!_cfg.HideInFullscreen && _fullscreenHidden) ExitFullscreenMode();
            ApplyVisualStyle();
            UpdateFullscreenMode(true);
            RebuildAppItemSizes();
            PositionBar();
            if (_cfg.AutoHide == AutoHideMode.Off)
            {
                _targetHideProgress = 0.0;
                EnsureRendering();
            }
        }

        private void ApplyVisualStyle()
        {
            bool light = _cfg.IsLightTheme;
            bool vert = IsVertical;
            // Proportionally scale ALL bar system icons, dividers, and clock with bar height/width!
            double uiScale = Math.Max(0.72, Math.Min(1.62, _cfg.IconSize / 32.0));
            int slot = _cfg.IconSize + 14;
            int miniSlot = Math.Max(28, (int)Math.Round(38.0 * uiScale));

            // Dynamic top margin gives the cute cat a click-through roof directly touching the top glass rim!
            if (_catPet != null)
            {
                _catPet.SetCompactPerchMode(vert);
                _catPet.ApplySettings();
                _catPet.SetEnabled(_cfg.ShowCatPet && !_cfg.OrbMode && !_fullscreenHidden);
            }
            double topPad = (_cfg.ShowCatPet && _catPet != null) ? _catPet.RoofHeight : FrostedGlassHost.ShadowPad;
            _glass.Margin = new Thickness(FrostedGlassHost.ShadowPad, topPad, FrostedGlassHost.ShadowPad, FrostedGlassHost.ShadowPad);

            // Switch 3-zone grid between Horizontal and Vertical layout seamlessly!
            if (vert != _appliedVerticalLayout)
            {
                _appliedVerticalLayout = vert;
                _contentRow.ColumnDefinitions.Clear();
                _contentRow.RowDefinitions.Clear();
                if (vert)
                {
                    _contentRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    _contentRow.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                    _contentRow.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    Grid.SetColumn(_leftZone, 0); Grid.SetRow(_leftZone, 0);
                    Grid.SetColumn(_appsHost, 0); Grid.SetRow(_appsHost, 1);
                    Grid.SetColumn(_rightZone, 0); Grid.SetRow(_rightZone, 2);
                    _leftZone.Orientation = Orientation.Vertical;
                    _leftZone.HorizontalAlignment = HorizontalAlignment.Center;
                    _leftZone.VerticalAlignment = VerticalAlignment.Top;
                    _appsPanel.Orientation = Orientation.Vertical;
                    _appsPanel.HorizontalAlignment = HorizontalAlignment.Center;
                    _appsPanel.VerticalAlignment = VerticalAlignment.Center;
                    _appsScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
                    _appsScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    _appsScroll.ScrollToHorizontalOffset(0);
                    _targetScrollOffset = _appsScroll.VerticalOffset;
                    _rightZone.Orientation = Orientation.Vertical;
                    _rightZone.HorizontalAlignment = HorizontalAlignment.Center;
                    _rightZone.VerticalAlignment = VerticalAlignment.Bottom;
                    _glass.InnerPadding = new Thickness(5, 10, 5, 10);
                }
                else
                {
                    _contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    _contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    _contentRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    Grid.SetRow(_leftZone, 0); Grid.SetColumn(_leftZone, 0);
                    Grid.SetRow(_appsHost, 0); Grid.SetColumn(_appsHost, 1);
                    Grid.SetRow(_rightZone, 0); Grid.SetColumn(_rightZone, 2);
                    _leftZone.Orientation = Orientation.Horizontal;
                    _leftZone.HorizontalAlignment = HorizontalAlignment.Left;
                    _leftZone.VerticalAlignment = VerticalAlignment.Center;
                    _appsPanel.Orientation = Orientation.Horizontal;
                    _appsPanel.HorizontalAlignment = HorizontalAlignment.Center;
                    _appsPanel.VerticalAlignment = VerticalAlignment.Center;
                    _appsScroll.VerticalScrollBarVisibility = ScrollBarVisibility.Disabled;
                    _appsScroll.HorizontalScrollBarVisibility = ScrollBarVisibility.Hidden;
                    _appsScroll.ScrollToVerticalOffset(0);
                    _targetScrollOffset = _appsScroll.HorizontalOffset;
                    _rightZone.Orientation = Orientation.Horizontal;
                    _rightZone.HorizontalAlignment = HorizontalAlignment.Right;
                    _rightZone.VerticalAlignment = VerticalAlignment.Center;
                    _glass.InnerPadding = new Thickness(10, 5, 10, 5);
                }
            }

            _dragGrip.Visibility = _cfg.LockPosition ? Visibility.Collapsed : Visibility.Visible;
            if (vert)
            {
                _dragGrip.Width = double.NaN;
                _dragGrip.Height = 14;
                _dragGrip.HorizontalAlignment = HorizontalAlignment.Stretch;
                _dragGrip.VerticalAlignment = VerticalAlignment.Center;
                _dragGrip.Margin = new Thickness(0, -2, 0, 3);
                _dragDots.Orientation = Orientation.Horizontal;
            }
            else
            {
                _dragGrip.Width = 14;
                _dragGrip.Height = double.NaN;
                _dragGrip.HorizontalAlignment = HorizontalAlignment.Center;
                _dragGrip.VerticalAlignment = VerticalAlignment.Stretch;
                _dragGrip.Margin = new Thickness(-2, 0, 3, 0);
                _dragDots.Orientation = Orientation.Vertical;
            }
            SetDragDotsOpacity(85);

            _startBtn.Width = slot;
            _startBtn.Height = slot;
            _stackBtn.Width = slot;
            _stackBtn.Height = slot;
            _cleanDeskBtn.Width = vert ? slot : (miniSlot + 2);
            _cleanDeskBtn.Height = vert ? miniSlot : slot;
            _thisPcBtn.Width = vert ? slot : (miniSlot + 2);
            _thisPcBtn.Height = vert ? miniSlot : slot;
            _recycleBtn.Width = vert ? slot : (miniSlot + 2);
            _recycleBtn.Height = vert ? miniSlot : slot;
            _trayBtn.Width = vert ? slot : miniSlot;
            _trayBtn.Height = vert ? miniSlot : slot;
            _imeBtn.Width = vert ? slot : miniSlot;
            _imeBtn.Height = vert ? miniSlot : slot;
            _wifiBtn.Width = vert ? slot : miniSlot;
            _wifiBtn.Height = vert ? miniSlot : slot;
            _volBtn.Width = vert ? slot : miniSlot;
            _volBtn.Height = vert ? miniSlot : slot;
            _orbBtn.Width = vert ? slot : miniSlot;
            _orbBtn.Height = vert ? miniSlot : slot;
            _gearBtn.Width = vert ? slot : miniSlot;
            _gearBtn.Height = vert ? miniSlot : slot;
            _clockBtn.Width = vert ? slot : double.NaN;
            _clockBtn.Height = vert ? double.NaN : slot;
            _clockStack.Margin = vert ? new Thickness(2, 4, 2, 4) : new Thickness(7, 2, 7, 2);

            // Scale every vector icon & badge harmoniously inside its slot
            double sysScale = Math.Max(0.75, Math.Min(1.50, _cfg.IconSize / 32.0));
            if (_startLogoScale != null) { _startLogoScale.ScaleX = sysScale; _startLogoScale.ScaleY = sysScale; }
            if (_stackIconScale != null) { _stackIconScale.ScaleX = sysScale; _stackIconScale.ScaleY = sysScale; }
            if (_cleanDeskIconScale != null) { _cleanDeskIconScale.ScaleX = sysScale; _cleanDeskIconScale.ScaleY = sysScale; }
            if (_thisPcIconScale != null) { _thisPcIconScale.ScaleX = sysScale; _thisPcIconScale.ScaleY = sysScale; }
            if (_recycleIconScale != null) { _recycleIconScale.ScaleX = sysScale; _recycleIconScale.ScaleY = sysScale; }
            if (_trayIconScale != null) { _trayIconScale.ScaleX = sysScale; _trayIconScale.ScaleY = sysScale; }
            if (_imePillScale != null) { _imePillScale.ScaleX = sysScale; _imePillScale.ScaleY = sysScale; }
            if (_wifiIconScale != null) { _wifiIconScale.ScaleX = sysScale; _wifiIconScale.ScaleY = sysScale; }
            if (_volIconScale != null) { _volIconScale.ScaleX = sysScale; _volIconScale.ScaleY = sysScale; }
            if (_orbIconScale != null) { _orbIconScale.ScaleX = sysScale; _orbIconScale.ScaleY = sysScale; }
            if (_gearIconScale != null) { _gearIconScale.ScaleX = sysScale; _gearIconScale.ScaleY = sysScale; }

            double divLen = Math.Round(20.0 * sysScale);
            Border[] divs = new Border[] { _divLeft, _divMid, _divRight };
            for (int d = 0; d < divs.Length; d++)
            {
                if (vert)
                {
                    divs[d].Width = divLen;
                    divs[d].Height = 1;
                    divs[d].Margin = new Thickness(0, 5, 0, 5);
                    divs[d].HorizontalAlignment = HorizontalAlignment.Center;
                }
                else
                {
                    divs[d].Width = 1;
                    divs[d].Height = divLen;
                    divs[d].Margin = new Thickness(6, 0, 6, 0);
                    divs[d].VerticalAlignment = VerticalAlignment.Center;
                }
            }

            if (vert)
            {
                _desktopBtn.Width = slot;
                _desktopBtn.Height = 12;
                _desktopBtn.Margin = new Thickness(0, 3, 0, 0);
                _desktopPill.Width = Math.Round(22.0 * sysScale);
                _desktopPill.Height = 3.5;
            }
            else
            {
                _desktopBtn.Width = 12;
                _desktopBtn.Height = double.NaN;
                _desktopBtn.Margin = new Thickness(3, 0, 0, 0);
                _desktopPill.Width = 3.5;
                _desktopPill.Height = Math.Round(22.0 * sysScale);
            }

            double clockScale = vert ? Math.Max(0.76, Math.Min(1.18, _cfg.IconSize / 34.0)) : Math.Max(0.80, Math.Min(1.45, _cfg.IconSize / 32.0));
            _clockTime.FontSize = Math.Round(12.5 * clockScale, 1);
            _clockDate.FontSize = Math.Round(9.8 * clockScale, 1);

            _stackBtn.Visibility = _cfg.ShowDesktopStack ? Visibility.Visible : Visibility.Collapsed;
            _cleanDeskBtn.Visibility = _cfg.ShowDesktopToggle ? Visibility.Visible : Visibility.Collapsed;
            _thisPcBtn.Visibility = _cfg.ShowSystemFolders ? Visibility.Visible : Visibility.Collapsed;
            _recycleBtn.Visibility = _cfg.ShowSystemFolders ? Visibility.Visible : Visibility.Collapsed;
            _divMid.Visibility = (_cfg.ShowDesktopStack || _cfg.ShowDesktopToggle || _cfg.ShowSystemFolders) ? Visibility.Visible : Visibility.Collapsed;

            _trayBtn.Visibility = _cfg.ShowTrayButton ? Visibility.Visible : Visibility.Collapsed;
            _imeBtn.Visibility = _cfg.ShowImeIndicator ? Visibility.Visible : Visibility.Collapsed;
            _wifiBtn.Visibility = _cfg.ShowSystemControls ? Visibility.Visible : Visibility.Collapsed;
            _volBtn.Visibility = _cfg.ShowSystemControls ? Visibility.Visible : Visibility.Collapsed;
            _clockBtn.Visibility = _cfg.ShowClock ? Visibility.Visible : Visibility.Collapsed;
            _orbBtn.Visibility = _cfg.ShowOrbButton ? Visibility.Visible : Visibility.Collapsed;
            _gearBtn.Visibility = _cfg.ShowSettingsButton ? Visibility.Visible : Visibility.Collapsed;
            _divRight.Visibility = (_cfg.ShowTrayButton || _cfg.ShowImeIndicator || _cfg.ShowSystemControls || _cfg.ShowClock || _cfg.ShowOrbButton || _cfg.ShowSettingsButton) ? Visibility.Visible : Visibility.Collapsed;

            _glass.ApplyAppearance(_cfg, -1, 1.0);
            if (vert)
            {
                _glass.MinWidth = 0;
                _glass.MaxWidth = double.PositiveInfinity;
                double maxUsableH = Math.Max(380.0, SystemParameters.PrimaryScreenHeight - topPad - FrostedGlassHost.ShadowPad - 12.0);
                _glass.MinHeight = (_cfg.BarWidthPercent <= 0) ? 0 : Math.Round(maxUsableH * (_cfg.BarWidthPercent / 100.0));
                _glass.MaxHeight = maxUsableH;
            }
            else
            {
                _glass.MinHeight = 0;
                _glass.MaxHeight = double.PositiveInfinity;
                double maxUsable = Math.Max(420.0, SystemParameters.PrimaryScreenWidth - FrostedGlassHost.ShadowPad * 2.0 - 12.0);
                _glass.MaxWidth = maxUsable;
                _glass.MinWidth = (_cfg.BarWidthPercent <= 0) ? 0 : Math.Round(maxUsable * (_cfg.BarWidthPercent / 100.0));
            }
            ConfigureAppsScrollCueLayout(vert);
            UpdateLayout();
            UpdateAppsScrollCues();

            Brush divBrush = light
                ? new SolidColorBrush(Color.FromArgb(40, 0, 0, 0))
                : new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
            _divLeft.Background = divBrush;
            _divMid.Background = divBrush;
            _divRight.Background = divBrush;

            _clockTime.Foreground = light
                ? new SolidColorBrush(Color.FromArgb(242, 22, 26, 32))
                : new SolidColorBrush(Color.FromArgb(246, 245, 248, 254));
            _clockDate.Foreground = light
                ? new SolidColorBrush(Color.FromArgb(175, 55, 64, 76))
                : new SolidColorBrush(Color.FromArgb(170, 195, 206, 220));

            UpdateDesktopPillIdleBrush();
            _lastSysIconSignature = null;
            RedrawSystemIcons();
            UpdateImeVisual();

            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].Root.Margin = vert ? new Thickness(0, 2, 0, 2) : new Thickness(2, 0, 2, 0);
                _items[i].HoverBg.Background = light ? Brushes.Black : Brushes.White;
                UpdateItemIndicator(_items[i]);
            }

            if (_orbWindow != null)
            {
                _orbWindow.ApplyAppearance();
                if (_orbWindow.IsVisible) _orbWindow.PositionOrb();
            }
        }

        private void UpdateDesktopPillIdleBrush()
        {
            _desktopPill.Background = _cfg.IsLightTheme
                ? new SolidColorBrush(Color.FromArgb(65, 30, 38, 48))
                : new SolidColorBrush(Color.FromArgb(68, 255, 255, 255));
        }

        private Brush GetHoverBrush(double opacity)
        {
            if (Math.Abs(opacity - 0.18) < 0.01)
                return _cfg.IsLightTheme ? _hoverLight18 : _hoverDark18;
            byte a = (byte)Math.Max(0, Math.Min(255, (int)(opacity * 255)));
            Color c = _cfg.IsLightTheme ? Color.FromArgb(a, 0, 0, 0) : Color.FromArgb(a, 255, 255, 255);
            return new SolidColorBrush(c);
        }

        private void OnBarSizeChanged(object sender, SizeChangedEventArgs e)
        {
            PositionBar();
        }

        private double GetVisibleWindowLeftDip()
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double pad = FrostedGlassHost.ShadowPad;
            double innerW = Math.Max(36, ActualWidth - pad * 2.0);
            if (_cfg.AnchorMode == BarAnchorMode.LeftCenter)
                return _cfg.BottomMargin - pad;
            if (_cfg.AnchorMode == BarAnchorMode.RightCenter)
                return scrW - innerW - _cfg.BottomMargin - pad;
            if (_cfg.AnchorMode == BarAnchorMode.Custom && _cfg.CustomLeft >= -pad)
            {
                double maxL = scrW - ActualWidth + pad;
                return Math.Max(-pad, Math.Min(maxL, _cfg.CustomLeft));
            }
            return (scrW - ActualWidth) / 2.0;
        }

        private double GetHiddenWindowLeftDip()
        {
            if (_cfg.AnchorMode == BarAnchorMode.LeftCenter)
                return -(ActualWidth - FrostedGlassHost.ShadowPad - 2.0);
            if (_cfg.AnchorMode == BarAnchorMode.RightCenter)
                return SystemParameters.PrimaryScreenWidth - FrostedGlassHost.ShadowPad - 2.0;
            return GetVisibleWindowLeftDip();
        }

        private double GetVisibleWindowTopDip()
        {
            double topPad = _glass.Margin.Top;
            double botPad = _glass.Margin.Bottom;
            double innerH = Math.Max(36, ActualHeight - topPad - botPad);
            if (IsVertical)
            {
                double baseH = _cfg.HideNativeTaskbar
                    ? SystemParameters.PrimaryScreenHeight
                    : SystemParameters.WorkArea.Height;
                double visTop = (baseH - innerH) / 2.0;
                return Math.Max(-topPad + 4.0, visTop - topPad);
            }
            if (_cfg.AnchorMode == BarAnchorMode.TopCenter)
            {
                return _cfg.BottomMargin - topPad;
            }
            if (_cfg.AnchorMode == BarAnchorMode.Custom && _cfg.CustomTop >= -topPad)
            {
                double maxTop = SystemParameters.PrimaryScreenHeight - innerH - topPad;
                return Math.Max(-topPad, Math.Min(maxTop, _cfg.CustomTop));
            }
            double baseBottom = _cfg.HideNativeTaskbar
                ? SystemParameters.PrimaryScreenHeight
                : SystemParameters.WorkArea.Bottom;
            return baseBottom - innerH - _cfg.BottomMargin - topPad;
        }

        private double GetHiddenWindowTopDip()
        {
            if (IsVertical) return GetVisibleWindowTopDip();
            if (IsBarInTopHalf())
                return -(ActualHeight - _glass.Margin.Bottom - 2.0);
            return SystemParameters.PrimaryScreenHeight - _glass.Margin.Top - 2.0;
        }

        private void PositionBar()
        {
            if (ActualWidth <= 0 || ActualHeight <= 0 || _isDraggingBar || _resizeEdge != 0) return;

            double visLeft = GetVisibleWindowLeftDip();
            double hidLeft = GetHiddenWindowLeftDip();
            double visTop = GetVisibleWindowTopDip();
            double hidTop = GetHiddenWindowTopDip();

            if (IsVertical)
            {
                Left = Math.Round(visLeft + (hidLeft - visLeft) * _hideProgress);
                Top = Math.Round(visTop);
                _lastAppliedPosDip = Left;
            }
            else
            {
                Left = Math.Round(visLeft);
                Top = Math.Round(visTop + (hidTop - visTop) * _hideProgress);
                _lastAppliedPosDip = Top;
            }

            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
            if (_catPet != null)
            {
                _catPet.Stage.Opacity = Math.Max(0.0, 1.0 - _hideProgress * 1.5);
                _catPet.Stage.IsHitTestVisible = (_hideProgress < 0.25);
                if (_glass.ActualWidth > 0) _catPet.UpdateStageWidth(_glass.ActualWidth);
            }
        }

        // ==================== WINDOW ENUMERATION ====================

        private void RefreshWindows(bool forceRebuild)
        {
            if (_fullscreenHidden) return;
            IntPtr fg = Native.GetForegroundWindow();
            List<WindowEntry> running = EnumerateTaskbarWindows(fg);

            List<string> newOrder = new List<string>();
            Dictionary<string, List<WindowEntry>> winMap = new Dictionary<string, List<WindowEntry>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> exeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> nameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> pinnedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < _cfg.PinnedPaths.Count; i++)
            {
                string path = _cfg.PinnedPaths[i];
                if (string.IsNullOrEmpty(path)) continue;
                string key = path.ToLowerInvariant();
                if (!winMap.ContainsKey(key))
                {
                    newOrder.Add(key);
                    winMap[key] = new List<WindowEntry>();
                    exeMap[key] = path;
                    nameMap[key] = System.IO.Path.GetFileNameWithoutExtension(path);
                    pinnedSet.Add(key);
                }
            }

            for (int i = 0; i < running.Count; i++)
            {
                WindowEntry w = running[i];
                string key = !string.IsNullOrEmpty(w.ExePath)
                    ? w.ExePath.ToLowerInvariant()
                    : ("hwnd:" + w.Hwnd.ToInt64().ToString());

                if (!string.IsNullOrEmpty(w.ExePath) &&
                    w.ExePath.EndsWith("ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                {
                    key = "uwp:" + w.Title;
                }

                if (!winMap.ContainsKey(key))
                {
                    newOrder.Add(key);
                    winMap[key] = new List<WindowEntry>();
                    exeMap[key] = w.ExePath;
                    nameMap[key] = !string.IsNullOrEmpty(w.Title)
                        ? w.Title
                        : (!string.IsNullOrEmpty(w.ExePath) ? System.IO.Path.GetFileNameWithoutExtension(w.ExePath) : "Window");
                }
                winMap[key].Add(w);
            }

            bool structureChanged = forceRebuild || (newOrder.Count != _items.Count);
            if (!structureChanged)
            {
                for (int i = 0; i < newOrder.Count; i++)
                {
                    if (!string.Equals(_items[i].Id, newOrder[i], StringComparison.OrdinalIgnoreCase) ||
                        _items[i].IsPinned != pinnedSet.Contains(newOrder[i]))
                    {
                        structureChanged = true;
                        break;
                    }
                }
            }

            if (structureChanged)
            {
                Dictionary<string, int> oldCycle = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < _items.Count; i++) oldCycle[_items[i].Id] = _items[i].CycleIndex;

                _items.Clear();
                _appsPanel.Children.Clear();

                for (int i = 0; i < newOrder.Count; i++)
                {
                    string key = newOrder[i];
                    List<WindowEntry> wins = winMap[key];
                    IntPtr firstHwnd = wins.Count > 0 ? wins[0].Hwnd : IntPtr.Zero;

                    DockItemView item = CreateDockItemView(key, exeMap[key], nameMap[key], pinnedSet.Contains(key), wins, firstHwnd);
                    int cyc;
                    if (oldCycle.TryGetValue(key, out cyc)) item.CycleIndex = cyc;

                    _items.Add(item);
                    _appsPanel.Children.Add(item.Root);
                }

                UpdateLayout();
                UpdateAppsScrollCues();
                PositionBar();
            }
            else
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    DockItemView item = _items[i];
                    item.Windows = winMap[item.Id];
                    UpdateItemIndicator(item);
                }
            }

            AutoScrollActiveItemIntoView();
        }

        private void AutoScrollActiveItemIntoView()
        {
            if (_appsScroll == null || _pointerInBar || _cfg.OrbMode) return;
            double maxOff = IsVertical ? _appsScroll.ScrollableHeight : _appsScroll.ScrollableWidth;
            if (maxOff <= 2.0) return;

            int activeIdx = -1;
            string activeId = null;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsActive) { activeIdx = i; activeId = _items[i].Id; break; }
            }
            if (activeIdx < 0 || string.Equals(activeId, _lastAutoScrolledActiveId, StringComparison.OrdinalIgnoreCase)) return;
            _lastAutoScrolledActiveId = activeId;

            double slotPitch = _cfg.IconSize + 18.0;
            double itemStart = activeIdx * slotPitch;
            double itemEnd = itemStart + slotPitch;
            double curOff = IsVertical ? _appsScroll.VerticalOffset : _appsScroll.HorizontalOffset;
            double viewLen = IsVertical ? _appsScroll.ViewportHeight : _appsScroll.ViewportWidth;
            if (viewLen <= 10.0) return;

            if (itemStart < curOff)
            {
                _targetScrollOffset = Math.Max(0.0, itemStart - 6.0);
                EnsureRendering();
            }
            else if (itemEnd > curOff + viewLen)
            {
                _targetScrollOffset = Math.Min(maxOff, itemEnd - viewLen + 6.0);
                EnsureRendering();
            }
        }

        private DockItemView CreateDockItemView(string id, string exePath, string displayName, bool isPinned, List<WindowEntry> wins, IntPtr firstHwnd)
        {
            DockItemView item = new DockItemView
            {
                Id = id,
                ExePath = exePath,
                DisplayName = displayName,
                IsPinned = isPinned,
                Windows = wins
            };

            int slot = _cfg.IconSize + 14;
            Grid root = new Grid
            {
                Width = slot,
                Height = slot,
                Margin = IsVertical ? new Thickness(0, 2, 0, 2) : new Thickness(2, 0, 2, 0),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };

            Border hoverBg = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = _cfg.IsLightTheme ? Brushes.Black : Brushes.White,
                Opacity = 0.0
            };
            root.Children.Add(hoverBg);

            Image img = new Image
            {
                Width = _cfg.IconSize,
                Height = _cfg.IconSize,
                Source = HighResIconCache.GetIcon(id, exePath, firstHwnd, true),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 0, 3),
                Effect = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1.5, Opacity = 0.34, Color = Colors.Black }
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

            ScaleTransform sc = new ScaleTransform(1.0, 1.0);
            TranslateTransform tr = new TranslateTransform(0.0, 0.0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(sc);
            tg.Children.Add(tr);
            img.RenderTransformOrigin = new Point(0.5, 0.7);
            img.RenderTransform = tg;
            root.Children.Add(img);

            Border ind = new Border
            {
                Height = 3.2,
                CornerRadius = new CornerRadius(1.6),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 1.5)
            };
            root.Children.Add(ind);

            TextBlock badgeTxt = new TextBlock
            {
                FontSize = 9,
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border multiBadge = new Border
            {
                MinWidth = 14,
                Height = 14,
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(3, 0, 3, 0),
                Background = CreateFrozenBrush(Color.FromArgb(225, 48, 152, 248)),
                BorderBrush = CreateFrozenBrush(Color.FromArgb(165, 255, 255, 255)),
                BorderThickness = new Thickness(0.8),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 2, 2, 0),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed,
                Child = badgeTxt
            };
            root.Children.Add(multiBadge);

            item.Root = root;
            item.HoverBg = hoverBg;
            item.IconImage = img;
            item.IconScale = sc;
            item.IconLift = tr;
            item.Indicator = ind;
            item.MultiBadge = multiBadge;
            item.MultiBadgeText = badgeTxt;

            UpdateItemIndicator(item);

            root.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                HandleItemLeftClick(item);
            };
            root.MouseUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Middle)
                {
                    e.Handled = true;
                    _tip.Hide();
                    if (item.IsRunning) Native.PostMessage(item.Windows[0].Hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    else LaunchApp(item.ExePath);
                }
            };
            root.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                ShowItemMenu(item);
            };

            return item;
        }

        private void RebuildAppItemSizes()
        {
            int slot = _cfg.IconSize + 14;
            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].Root.Width = slot;
                _items[i].Root.Height = slot;
                _items[i].IconImage.Width = _cfg.IconSize;
                _items[i].IconImage.Height = _cfg.IconSize;
            }
            UpdateLayout();
        }

        private void UpdateItemIndicator(DockItemView item)
        {
            if (item.Indicator == null) return;
            bool light = _cfg.IsLightTheme;
            bool vert = IsVertical;
            if (vert)
            {
                item.Indicator.HorizontalAlignment = (_cfg.AnchorMode == BarAnchorMode.RightCenter) ? HorizontalAlignment.Right : HorizontalAlignment.Left;
                item.Indicator.VerticalAlignment = VerticalAlignment.Center;
                item.Indicator.Margin = (_cfg.AnchorMode == BarAnchorMode.RightCenter) ? new Thickness(0, 0, 1.5, 0) : new Thickness(1.5, 0, 0, 0);
            }
            else
            {
                item.Indicator.HorizontalAlignment = HorizontalAlignment.Center;
                item.Indicator.VerticalAlignment = VerticalAlignment.Bottom;
                item.Indicator.Margin = new Thickness(0, 0, 0, 1.5);
            }

            if (!item.IsRunning)
            {
                item.Indicator.Visibility = Visibility.Collapsed;
                item.HoverBg.BorderThickness = new Thickness(0);
            }
            else if (item.IsActive)
            {
                item.Indicator.Visibility = Visibility.Visible;
                item.Indicator.Width = vert ? 3.2 : 15;
                item.Indicator.Height = vert ? 15 : 3.2;
                item.Indicator.Background = light ? _indActiveLight : _indActiveDark;
                item.HoverBg.BorderThickness = new Thickness(1);
                item.HoverBg.BorderBrush = light ? _indRimLight : _indRimDark;
            }
            else
            {
                item.Indicator.Visibility = Visibility.Visible;
                item.Indicator.Width = vert ? 3.2 : 5.5;
                item.Indicator.Height = vert ? 5.5 : 3.2;
                item.Indicator.Background = light ? _indIdleLight : _indIdleDark;
                item.HoverBg.BorderThickness = new Thickness(0);
            }
            if (item.MultiBadge != null && item.MultiBadgeText != null)
            {
                if (item.Windows.Count > 1)
                {
                    item.MultiBadgeText.Text = item.Windows.Count > 9 ? "9+" : item.Windows.Count.ToString();
                    item.MultiBadge.Visibility = Visibility.Visible;
                }
                else
                {
                    item.MultiBadge.Visibility = Visibility.Collapsed;
                }
            }
        }

        private List<WindowEntry> EnumerateTaskbarWindows(IntPtr activeHwnd)
        {
            List<WindowEntry> list = new List<WindowEntry>();
            uint selfPid = (uint)Process.GetCurrentProcess().Id;

            Native.EnumWindows(delegate (IntPtr hwnd, IntPtr lParam)
            {
                if (hwnd == _hwnd) return true;
                if (!Native.IsWindowVisible(hwnd)) return true;

                int exStyle = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
                bool isAppWindow = (exStyle & Native.WS_EX_APPWINDOW) != 0;
                bool isToolWindow = (exStyle & Native.WS_EX_TOOLWINDOW) != 0;
                bool isNoActivate = (exStyle & Native.WS_EX_NOACTIVATE) != 0;

                if (isToolWindow && !isAppWindow) return true;
                if (isNoActivate && !isAppWindow) return true;
                if (Native.GetWindow(hwnd, Native.GW_OWNER) != IntPtr.Zero && !isAppWindow) return true;

                int cloaked = 0;
                if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                int titleLen = Native.GetWindowTextLength(hwnd);
                if (titleLen <= 0) return true;

                StringBuilder cls = new StringBuilder(128);
                Native.GetClassName(hwnd, cls, cls.Capacity);
                string clsName = cls.ToString();
                if (clsName == "Progman" || clsName == "WorkerW" || clsName == "Shell_TrayWnd" ||
                    clsName == "Windows.UI.Core.CoreWindow" || clsName == "EdgeUiInputTopWndClass")
                    return true;

                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                if (pid == selfPid) return true;

                StringBuilder sbTitle = new StringBuilder(titleLen + 2);
                Native.GetWindowText(hwnd, sbTitle, sbTitle.Capacity);
                string title = sbTitle.ToString().Trim();
                if (title.Length == 0) return true;

                string exePath = Native.GetProcessPath(pid);
                if (!string.IsNullOrEmpty(exePath))
                {
                    string file = System.IO.Path.GetFileName(exePath);
                    if (string.Equals(file, "StartMenuExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, "SearchApp.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, "SearchUI.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, "ShellExperienceHost.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, "LockApp.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, "TextInputHost.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, "seelen-ui.exe", StringComparison.OrdinalIgnoreCase))
                        return true;

                    if (string.Equals(file, "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                    {
                        string realUwp = FindChildProcessExe(hwnd, pid);
                        if (!string.IsNullOrEmpty(realUwp)) exePath = realUwp;
                    }
                }

                list.Add(new WindowEntry
                {
                    Hwnd = hwnd,
                    Title = title,
                    ExePath = exePath,
                    Pid = pid,
                    IsActive = (hwnd == activeHwnd)
                });
                return true;
            }, IntPtr.Zero);

            return list;
        }

        private string FindChildProcessExe(IntPtr parentHwnd, uint hostPid)
        {
            string found = null;
            Native.EnumChildWindows(parentHwnd, delegate (IntPtr child, IntPtr lParam)
            {
                uint cpid;
                Native.GetWindowThreadProcessId(child, out cpid);
                if (cpid != 0 && cpid != hostPid)
                {
                    string path = Native.GetProcessPath(cpid);
                    if (!string.IsNullOrEmpty(path)) { found = path; return false; }
                }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        // ==================== GPU 60-144FPS SPRING PHYSICS & AUTO-HIDE ====================

        private void EnsureRendering()
        {
            if (_fullscreenHidden) return;
            if (!_renderingAttached)
            {
                _lastFrameSec = _frameClock.Elapsed.TotalSeconds;
                CompositionTarget.Rendering += OnCompositionRendering;
                _renderingAttached = true;
            }
        }

        private void DetachRendering()
        {
            if (_renderingAttached)
            {
                CompositionTarget.Rendering -= OnCompositionRendering;
                _renderingAttached = false;
            }
        }

        private void OnCompositionRendering(object sender, EventArgs e)
        {
            double now = _frameClock.Elapsed.TotalSeconds;
            double dt = Math.Min(0.05, Math.Max(0.001, now - _lastFrameSec));
            _lastFrameSec = now;

            bool anyActive = false;
            double lerpHover = 1.0 - Math.Exp(-22.0 * dt);
            double lerpSlide = 1.0 - Math.Exp(-18.0 * dt);

            // 1. App Icons Hover Wave (ZERO heap allocations per frame! Supports Horizontal & Vertical!)
            bool vert = IsVertical;
            double slotPitch = _cfg.IconSize + 18.0;
            for (int i = 0; i < _items.Count; i++)
            {
                DockItemView item = _items[i];
                double targetScale = 1.0;
                double targetLift = 0.0;
                double targetHoverAlpha = item.IsActive ? 0.14 : 0.0;

                if (_pointerInBar && _pointerPosInApps >= -20 && _cfg.HoverEffect != HoverEffectMode.Off)
                {
                    double centerPos = (i + 0.5) * slotPitch;
                    double dist = Math.Abs(_pointerPosInApps - centerPos);

                    if (_cfg.HoverEffect == HoverEffectMode.DockWave)
                    {
                        double radius = slotPitch * 1.85;
                        if (dist < radius)
                        {
                            double t = Math.Cos((dist / radius) * (Math.PI * 0.5));
                            double influence = t * t;
                            targetScale = 1.0 + 0.24 * influence;
                            targetLift = -3.8 * influence;
                            if (i == _hoveredAppIndex) targetHoverAlpha = Math.Max(targetHoverAlpha, 0.20);
                        }
                    }
                    else if (_cfg.HoverEffect == HoverEffectMode.Subtle && i == _hoveredAppIndex)
                    {
                        targetScale = 1.09;
                        targetLift = -2.2;
                        targetHoverAlpha = 0.18;
                    }
                }
                else if (_pointerInBar && i == _hoveredAppIndex)
                {
                    targetHoverAlpha = 0.16;
                }

                item.CurrentScale = StepExp(item.CurrentScale, targetScale, lerpHover, 0.002, ref anyActive);
                item.CurrentLift = StepExp(item.CurrentLift, targetLift, lerpHover, 0.02, ref anyActive);
                item.CurrentHoverAlpha = StepExp(item.CurrentHoverAlpha, targetHoverAlpha, lerpHover, 0.003, ref anyActive);

                item.IconScale.ScaleX = item.CurrentScale;
                item.IconScale.ScaleY = item.CurrentScale;
                if (vert)
                {
                    item.IconLift.X = (_cfg.AnchorMode == BarAnchorMode.LeftCenter) ? -item.CurrentLift : item.CurrentLift;
                    item.IconLift.Y = 0.0;
                }
                else
                {
                    item.IconLift.X = 0.0;
                    item.IconLift.Y = item.CurrentLift;
                }
                item.HoverBg.Opacity = item.CurrentHoverAlpha;
            }

            // 2. Start / Desktop Stack / Clean Desktop / This PC / Recycle Bin gentle hover scales
            AnimateSlotScale(_startBtn, _startScale, _startHoverBg, lerpHover, ref anyActive);
            AnimateSlotScale(_stackBtn, _stackScale, _stackHoverBg, lerpHover, ref anyActive);
            AnimateSlotScale(_cleanDeskBtn, _cleanDeskScale, _cleanDeskHoverBg, lerpHover, ref anyActive);
            AnimateSlotScale(_thisPcBtn, _thisPcScale, _thisPcHoverBg, lerpHover, ref anyActive);
            AnimateSlotScale(_recycleBtn, _recycleScale, _recycleHoverBg, lerpHover, ref anyActive);

            // 2b. Smooth 144fps scroll glide for overflowing app list (vertical or horizontal!)
            if (_appsScroll != null)
            {
                double maxOff = vert ? _appsScroll.ScrollableHeight : _appsScroll.ScrollableWidth;
                if (maxOff > 1.0)
                {
                    if (_targetScrollOffset > maxOff) _targetScrollOffset = maxOff;
                    if (_targetScrollOffset < 0.0) _targetScrollOffset = 0.0;
                    double curOff = vert ? _appsScroll.VerticalOffset : _appsScroll.HorizontalOffset;
                    double nextOff = StepExp(curOff, _targetScrollOffset, lerpHover, 0.35, ref anyActive);
                    if (Math.Abs(nextOff - curOff) > 0.1)
                    {
                        if (vert) _appsScroll.ScrollToVerticalOffset(nextOff);
                        else _appsScroll.ScrollToHorizontalOffset(nextOff);
                    }
                }
            }

            // 3. Butter-smooth 144fps Auto-Hide glide (vertical OR horizontal!)
            double prevHide = _hideProgress;
            _hideProgress = StepExp(_hideProgress, _targetHideProgress, lerpSlide, 0.002, ref anyActive);
            if (Math.Abs(_hideProgress - prevHide) > 0.0005)
            {
                if (_catPet != null)
                {
                    _catPet.Stage.Opacity = Math.Max(0.0, 1.0 - _hideProgress * 1.5);
                    _catPet.Stage.IsHitTestVisible = (_hideProgress < 0.25);
                }
                if (vert)
                {
                    double visL = GetVisibleWindowLeftDip();
                    double hidL = GetHiddenWindowLeftDip();
                    double newL = Math.Round(visL + (hidL - visL) * _hideProgress);
                    if (Math.Abs(newL - _lastAppliedPosDip) >= 0.5)
                    {
                        Left = newL;
                        _lastAppliedPosDip = newL;
                        _glass.UpdateBackdropPosition(Left, Top);
                    }
                }
                else
                {
                    double visTop = GetVisibleWindowTopDip();
                    double hidTop = GetHiddenWindowTopDip();
                    double newTop = Math.Round(visTop + (hidTop - visTop) * _hideProgress);
                    if (Math.Abs(newTop - _lastAppliedPosDip) >= 0.5)
                    {
                        Top = newTop;
                        _lastAppliedPosDip = newTop;
                        _glass.UpdateBackdropPosition(Left, Top);
                    }
                }
            }

            if (!anyActive) DetachRendering();
        }

        private void AnimateSlotScale(Grid btn, ScaleTransform st, Border hoverBg, double lerp, ref bool anyActive)
        {
            bool over = btn.IsMouseOver;
            double target = over ? 1.12 : 1.0;
            double next = StepExp(st.ScaleX, target, lerp, 0.002, ref anyActive);
            st.ScaleX = next;
            st.ScaleY = next;
            hoverBg.Background = _cfg.IsLightTheme ? Brushes.Black : Brushes.White;
            hoverBg.Opacity = over ? 0.18 : 0.0;
        }

        private double StepExp(double current, double target, double factor, double eps, ref bool moving)
        {
            double diff = target - current;
            if (Math.Abs(diff) <= eps) return target;
            moving = true;
            return current + diff * factor;
        }

        private void OnAutoHidePollTick(object sender, EventArgs e)
        {
            if (_cfg.HideNativeTaskbar)
                Native.EnforceNativeTaskbarHidden();

            UpdateFullscreenMode(false);
            UpdateCtrlSuppression();
            if (_ctrlMonitor != null) _ctrlMonitor.ResyncKeyState();
            if (_fullscreenHidden) return;

            if (_userHidden || _cfg.OrbMode) return;
            if (IsAnyPopupOpen(true))
            {
                if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
                return;
            }

            if (_cfg.AutoHide == AutoHideMode.Off)
            {
                if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
                return;
            }

            Native.POINT ptPx;
            Native.GetCursorPos(out ptPx);
            PresentationSource ps = PresentationSource.FromVisual(this);
            double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
            double cx = ptPx.X / sx;
            double cy = ptPx.Y / sy;

            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double innerLeft = GetVisibleWindowLeftDip() + FrostedGlassHost.ShadowPad;
            double innerRight = GetVisibleWindowLeftDip() + ActualWidth - FrostedGlassHost.ShadowPad;
            double visTop = GetVisibleWindowTopDip() + _glass.Margin.Top;
            double visBottom = GetVisibleWindowTopDip() + ActualHeight - _glass.Margin.Bottom;

            bool atEdgeTrigger;
            if (_cfg.AnchorMode == BarAnchorMode.LeftCenter)
                atEdgeTrigger = (cx <= 4 && cy >= visTop - 40 && cy <= visBottom + 40);
            else if (_cfg.AnchorMode == BarAnchorMode.RightCenter)
                atEdgeTrigger = (cx >= scrW - 4 && cy >= visTop - 40 && cy <= visBottom + 40);
            else if (IsBarInTopHalf())
                atEdgeTrigger = (cy <= 4 && cx >= innerLeft - 40 && cx <= innerRight + 40);
            else
                atEdgeTrigger = (cy >= scrH - 4 && cx >= innerLeft - 40 && cx <= innerRight + 40);

            bool currentlyHidden = (_hideProgress > 0.35 || _targetHideProgress > 0.5);
            // CRITICAL: Once hidden, ONLY touching the actual 4px screen edge pops the bar back out!
            // While visible, keeping the cursor over the bar keeps it open smoothly.
            bool inVisibleBar = !currentlyHidden &&
                (_pointerInBar || (cx >= innerLeft - 10 && cx <= innerRight + 10 && cy >= visTop - 6 && cy <= visBottom + 6));

            if (atEdgeTrigger || inVisibleBar)
            {
                _lastMouseSeen = DateTime.Now;
                if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
                return;
            }

            bool shouldHide = false;
            if (_cfg.AutoHide == AutoHideMode.Always)
            {
                shouldHide = currentlyHidden || (DateTime.Now - _lastMouseSeen).TotalMilliseconds > 400;
            }
            else if (_cfg.AutoHide == AutoHideMode.Smart)
            {
                bool anyOverlap = IsAnyWindowOverlappingBar();
                shouldHide = anyOverlap && (currentlyHidden || (DateTime.Now - _lastMouseSeen).TotalMilliseconds > 400);
            }

            double nextTarget = shouldHide ? 1.0 : 0.0;
            if (nextTarget != _targetHideProgress)
            {
                if (shouldHide) _tip.Hide();
                _targetHideProgress = nextTarget;
                EnsureRendering();
            }
        }

        private bool IsAnyWindowOverlappingBar()
        {
            // Ignore transient Alt+Tab / focus-loss moments so switching windows NEVER flashes the bar out!
            IntPtr fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero)
            {
                StringBuilder fgCls = new StringBuilder(64);
                Native.GetClassName(fg, fgCls, fgCls.Capacity);
                string fc = fgCls.ToString();
                if (fc == "MultitaskingViewFrame" || fc == "TaskSwitcherWnd" || fc == "XamlExplorerHostIslandWindow")
                    return (_targetHideProgress > 0.5);
            }

            PresentationSource ps = PresentationSource.FromVisual(this);
            double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
            double visLeftDip = GetVisibleWindowLeftDip();
            double visTopDip = GetVisibleWindowTopDip();
            double barTopPx = (visTopDip + _glass.Margin.Top) * sy;
            double barBottomPx = (visTopDip + ActualHeight - _glass.Margin.Bottom) * sy;
            double barLeftPx = (visLeftDip + FrostedGlassHost.ShadowPad) * sx;
            double barRightPx = (visLeftDip + ActualWidth - FrostedGlassHost.ShadowPad) * sx;

            uint selfPid = (uint)Process.GetCurrentProcess().Id;
            bool overlapped = false;

            Native.EnumWindows(delegate (IntPtr hwnd, IntPtr lParam)
            {
                if (hwnd == _hwnd || !Native.IsWindowVisible(hwnd) || Native.IsIconic(hwnd)) return true;

                int exStyle = Native.GetWindowLong(hwnd, Native.GWL_EXSTYLE);
                bool isAppWindow = (exStyle & Native.WS_EX_APPWINDOW) != 0;
                if ((exStyle & Native.WS_EX_TOOLWINDOW) != 0 && !isAppWindow) return true;
                if ((exStyle & Native.WS_EX_NOACTIVATE) != 0 && !isAppWindow) return true;

                int cloaked = 0;
                if (Native.DwmGetWindowAttribute(hwnd, Native.DWMWA_CLOAKED, out cloaked, sizeof(int)) == 0 && cloaked != 0)
                    return true;

                uint pid;
                Native.GetWindowThreadProcessId(hwnd, out pid);
                if (pid == selfPid) return true;

                StringBuilder cls = new StringBuilder(64);
                Native.GetClassName(hwnd, cls, cls.Capacity);
                string c = cls.ToString();
                if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd" ||
                    c == "Windows.UI.Core.CoreWindow" || c == "EdgeUiInputTopWndClass")
                    return true;

                if (Native.IsZoomed(hwnd))
                {
                    overlapped = true;
                    return false;
                }

                Native.RECT r;
                if (Native.GetWindowRect(hwnd, out r))
                {
                    if ((r.Right - r.Left) > 80 && (r.Bottom - r.Top) > 60 &&
                        r.Bottom > barTopPx && r.Top < barBottomPx && r.Right > barLeftPx && r.Left < barRightPx)
                    {
                        overlapped = true;
                        return false;
                    }
                }
                return true;
            }, IntPtr.Zero);

            return overlapped;
        }

        // ==================== INPUT & CONTEXT MENUS ====================

        private int DetectResizeEdge(Point ptInGlass)
        {
            double gw = _glass.ActualWidth;
            double gh = _glass.ActualHeight;
            if (gw <= 0 || gh <= 0) return 0;
            if (ptInGlass.X < -2 || ptInGlass.X > gw + 2 || ptInGlass.Y < -2 || ptInGlass.Y > gh + 2) return 0;

            const double edge = 7.0;
            if (ptInGlass.X <= edge) return 1;      // Left width resize
            if (ptInGlass.X >= gw - edge) return 2; // Right width resize
            if (ptInGlass.Y <= edge) return 3;      // Top height (linked icon size) resize
            if (ptInGlass.Y >= gh - edge) return 4; // Bottom height (linked icon size) resize
            return 0;
        }

        private void OnBarDragStart(object sender, MouseButtonEventArgs e)
        {
            // 1. Check direct edge resizing FIRST (works effortlessly from left/right/top/bottom edges!)
            Point pGlass = e.GetPosition(_glass);
            int edge = DetectResizeEdge(pGlass);
            if (edge != 0)
            {
                _resizeEdge = edge;
                _tip.Hide();
                CloseAllPopups();
                _resizeStartWidth = _glass.ActualWidth;
                _resizeStartHeight = _glass.ActualHeight;
                _resizeStartIconSize = _cfg.IconSize;
                _dragStartLeft = Left;
                _dragStartTop = Top;
                _resizeAnchorBottom = Top + ActualHeight - _glass.Margin.Bottom;
                _resizeAnchorRight = Left + ActualWidth - _glass.Margin.Right;

                Native.POINT pt;
                Native.GetCursorPos(out pt);
                PresentationSource ps = PresentationSource.FromVisual(this);
                double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
                double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
                _dragStartScreenDip = new Point(pt.X / sx, pt.Y / sy);
                CaptureMouse();
                e.Handled = true;
                return;
            }

            if (_cfg.LockPosition) return;
            // 2. Otherwise allow dragging from the drag grip OR any empty padding space on the bar
            bool onGrip = _dragGrip.IsMouseOver;
            bool onInteractiveChild = _startBtn.IsMouseOver || _appsPanel.IsMouseOver || _stackBtn.IsMouseOver ||
                _cleanDeskBtn.IsMouseOver || _thisPcBtn.IsMouseOver || _recycleBtn.IsMouseOver || _trayBtn.IsMouseOver || _imeBtn.IsMouseOver || _wifiBtn.IsMouseOver || _volBtn.IsMouseOver ||
                _clockBtn.IsMouseOver || _orbBtn.IsMouseOver || _gearBtn.IsMouseOver || _desktopBtn.IsMouseOver ||
                (_catPet != null && _catPet.Stage.IsMouseOver);

            if (!onGrip && onInteractiveChild) return;

            _isDraggingBar = true;
            _tip.Hide();
            CloseAllPopups();
            _dragStartLeft = Left;
            _dragStartTop = Top;
            Native.POINT pt2;
            Native.GetCursorPos(out pt2);
            PresentationSource ps2 = PresentationSource.FromVisual(this);
            double sx2 = (ps2 != null && ps2.CompositionTarget != null) ? ps2.CompositionTarget.TransformToDevice.M11 : 1.0;
            double sy2 = (ps2 != null && ps2.CompositionTarget != null) ? ps2.CompositionTarget.TransformToDevice.M22 : 1.0;
            _dragStartScreenDip = new Point(pt2.X / sx2, pt2.Y / sy2);
            CaptureMouse();
            e.Handled = true;
        }

        private void OnBarDragEnd(object sender, MouseButtonEventArgs e)
        {
            if (_resizeEdge != 0)
            {
                _resizeEdge = 0;
                ReleaseMouseCapture();
                Cursor = Cursors.Arrow;
                if (_cfg.AnchorMode == BarAnchorMode.Custom)
                {
                    _cfg.CustomLeft = Left;
                    _cfg.CustomTop = Top;
                }
                _cfg.Save();
                PositionBar();
                e.Handled = true;
                return;
            }

            if (!_isDraggingBar) return;
            _isDraggingBar = false;
            _tip.Hide();
            ReleaseMouseCapture();

            Native.POINT ptEnd;
            Native.GetCursorPos(out ptEnd);
            PresentationSource psEnd = PresentationSource.FromVisual(this);
            double sxEnd = (psEnd != null && psEnd.CompositionTarget != null) ? psEnd.CompositionTarget.TransformToDevice.M11 : 1.0;
            double syEnd = (psEnd != null && psEnd.CompositionTarget != null) ? psEnd.CompositionTarget.TransformToDevice.M22 : 1.0;
            double curX = ptEnd.X / sxEnd;
            double curY = ptEnd.Y / syEnd;

            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double topPad = _glass.Margin.Top;
            double botPad = _glass.Margin.Bottom;
            double innerH = Math.Max(36, ActualHeight - topPad - botPad);
            double centerLeft = (scrW - ActualWidth) / 2.0;

            bool nearLeftEdge = (curX <= 82.0) || (Left + FrostedGlassHost.ShadowPad <= 26.0);
            bool nearRightEdge = (curX >= scrW - 82.0) || (Left + ActualWidth - FrostedGlassHost.ShadowPad >= scrW - 26.0);
            bool nearTopEdge = (curY <= 72.0) || (Top + topPad <= 28.0);
            double baseBottom = _cfg.HideNativeTaskbar ? scrH : SystemParameters.WorkArea.Bottom;
            bool nearBottomEdge = (curY >= scrH - 72.0) || ((baseBottom - (Top + topPad + innerH)) <= 28.0);

            bool wasVert = IsVertical;
            if (nearLeftEdge && !nearTopEdge && !nearBottomEdge)
            {
                _cfg.AnchorMode = BarAnchorMode.LeftCenter;
            }
            else if (nearRightEdge && !nearTopEdge && !nearBottomEdge)
            {
                _cfg.AnchorMode = BarAnchorMode.RightCenter;
            }
            else if (nearTopEdge)
            {
                _cfg.AnchorMode = BarAnchorMode.TopCenter;
            }
            else if (nearBottomEdge)
            {
                _cfg.AnchorMode = BarAnchorMode.BottomCenter;
            }
            else
            {
                bool nearCenterX = Math.Abs(Left - centerLeft) <= 26.0;
                _cfg.AnchorMode = BarAnchorMode.Custom;
                _cfg.CustomLeft = nearCenterX ? centerLeft : Left;
                _cfg.CustomTop = Top;
            }

            _cfg.Save();
            if (wasVert != IsVertical)
            {
                ApplyVisualStyle();
                RebuildAppItemSizes();
            }
            PositionBar();
            e.Handled = true;
        }

        private void OnBarMouseEnter(object sender, MouseEventArgs e)
        {
            if (_hideProgress > 0.35 || _targetHideProgress > 0.5) return;
            _pointerInBar = true;
            _lastMouseSeen = DateTime.Now;
            EnsureRendering();
        }

        private void OnBarMouseMove(object sender, MouseEventArgs e)
        {
            if (_resizeEdge != 0)
            {
                Native.POINT pt;
                Native.GetCursorPos(out pt);
                PresentationSource ps = PresentationSource.FromVisual(this);
                double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
                double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
                double dx = (pt.X / sx) - _dragStartScreenDip.X;
                double dy = (pt.Y / sy) - _dragStartScreenDip.Y;

                double scrW = SystemParameters.PrimaryScreenWidth;
                double scrH = SystemParameters.PrimaryScreenHeight;
                bool vert = IsVertical;

                if ((!vert && (_resizeEdge == 1 || _resizeEdge == 2)) || (vert && (_resizeEdge == 3 || _resizeEdge == 4)))
                {
                    // Length resize along primary axis (Horizontal: Left/Right; Vertical: Top/Bottom)
                    double maxUsable = vert
                        ? Math.Max(380.0, scrH - _glass.Margin.Top - FrostedGlassHost.ShadowPad - 12.0)
                        : Math.Max(420.0, scrW - FrostedGlassHost.ShadowPad * 2.0 - 12.0);
                    double deltaLen = vert
                        ? ((_resizeEdge == 4) ? dy : -dy) * 2.0
                        : ((_resizeEdge == 2) ? dx : -dx) * ((_cfg.AnchorMode != BarAnchorMode.Custom) ? 2.0 : 1.0);
                    double startLen = vert ? _resizeStartHeight : _resizeStartWidth;
                    double desiredLen = Math.Max(260.0, Math.Min(maxUsable, startLen + deltaLen));
                    int pct = (int)Math.Round((desiredLen / maxUsable) * 100.0);
                    _cfg.BarWidthPercent = (pct < 28) ? 0 : Math.Min(98, pct);

                    if (vert) _glass.MinHeight = (_cfg.BarWidthPercent == 0) ? 0 : Math.Round(desiredLen);
                    else _glass.MinWidth = (_cfg.BarWidthPercent == 0) ? 0 : Math.Round(desiredLen);
                    UpdateLayout();

                    if (vert)
                    {
                        Top = Math.Round(GetVisibleWindowTopDip());
                    }
                    else if (_cfg.AnchorMode != BarAnchorMode.Custom)
                    {
                        Left = Math.Round((scrW - ActualWidth) / 2.0);
                    }
                    else if (_resizeEdge == 1)
                    {
                        double rightAnchor = _dragStartLeft + (_resizeStartWidth + FrostedGlassHost.ShadowPad * 2.0);
                        Left = Math.Round(Math.Max(-FrostedGlassHost.ShadowPad, rightAnchor - ActualWidth));
                    }

                    _glass.UpdateClipGeometry();
                    _glass.UpdateBackdropPosition(Left, Top);
                    if (_catPet != null) _catPet.UpdateStageWidth(_glass.ActualWidth);
                }
                else
                {
                    // Thickness resize -> smoothly scales bar size AND ALL icons harmoniously inside!
                    double deltaThick = vert
                        ? ((_resizeEdge == 1) ? -dx : dx)
                        : ((_resizeEdge == 3) ? -dy : dy);
                    int nextIcon = Math.Max(20, Math.Min(56, (int)Math.Round(_resizeStartIconSize + deltaThick)));
                    if (nextIcon != _cfg.IconSize)
                    {
                        _cfg.IconSize = nextIcon;
                        ApplyVisualStyle();
                        RebuildAppItemSizes();
                        UpdateLayout();

                        if (vert)
                        {
                            if (_resizeEdge == 1)
                                Left = Math.Round(_resizeAnchorRight - (ActualWidth - _glass.Margin.Right));
                            Top = Math.Round(GetVisibleWindowTopDip());
                        }
                        else
                        {
                            if (_resizeEdge == 3)
                                Top = Math.Round(_resizeAnchorBottom - (ActualHeight - _glass.Margin.Bottom));
                            if (_cfg.AnchorMode != BarAnchorMode.Custom)
                                Left = Math.Round((scrW - ActualWidth) / 2.0);
                        }
                        _glass.UpdateClipGeometry();
                        _glass.UpdateBackdropPosition(Left, Top);
                        if (_catPet != null) _catPet.UpdateStageWidth(_glass.ActualWidth);
                    }
                }
                return;
            }

            if (_isDraggingBar)
            {
                Native.POINT pt;
                Native.GetCursorPos(out pt);
                PresentationSource ps = PresentationSource.FromVisual(this);
                double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
                double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
                double curX = pt.X / sx;
                double curY = pt.Y / sy;

                double scrW = SystemParameters.PrimaryScreenWidth;
                double scrH = SystemParameters.PrimaryScreenHeight;
                double nextL = _dragStartLeft + (curX - _dragStartScreenDip.X);
                double nextT = _dragStartTop + (curY - _dragStartScreenDip.Y);

                // Magnetic horizontal center assist while dragging
                double centerL = (scrW - ActualWidth) / 2.0;
                if (Math.Abs(nextL - centerL) <= 18.0) nextL = centerL;

                double minL = -FrostedGlassHost.ShadowPad;
                double maxL = scrW - ActualWidth + FrostedGlassHost.ShadowPad;
                double minT = -FrostedGlassHost.ShadowPad;
                double maxT = scrH - ActualHeight + FrostedGlassHost.ShadowPad;

                Left = Math.Round(Math.Max(minL, Math.Min(maxL, nextL)));
                Top = Math.Round(Math.Max(minT, Math.Min(maxT, nextT)));
                _glass.UpdateBackdropPosition(Left, Top);

                // Live magnetic snap preview hint when dragging near screen edges!
                bool nearL = (curX <= 82.0) || (Left + FrostedGlassHost.ShadowPad <= 26.0);
                bool nearR = (curX >= scrW - 82.0) || (Left + ActualWidth - FrostedGlassHost.ShadowPad >= scrW - 26.0);
                bool nearT = (curY <= 72.0) || (Top + _glass.Margin.Top <= 28.0);
                double baseBot = _cfg.HideNativeTaskbar ? scrH : SystemParameters.WorkArea.Bottom;
                bool nearB = (curY >= scrH - 72.0) || ((baseBot - (Top + ActualHeight - _glass.Margin.Bottom)) <= 28.0);

                string snapHint = null;
                if (nearL && !nearT && !nearB) snapHint = "🧲 松手自动吸附：左侧竖屏";
                else if (nearR && !nearT && !nearB) snapHint = "🧲 松手自动吸附：右侧竖屏";
                else if (nearT) snapHint = "🧲 松手自动吸附：顶部横屏";
                else if (nearB) snapHint = "🧲 松手自动吸附：底部横屏";

                if (snapHint != null) ShowControlTip("drag:" + snapHint, snapHint, null);
                else _tip.Hide();
                return;
            }

            _pointerInBar = true;
            _lastMouseSeen = DateTime.Now;

            // Update cursor for direct edge resizing when hovering the frosted pill edges
            Point pGlass = e.GetPosition(_glass);
            int hoverEdge = DetectResizeEdge(pGlass);
            if (hoverEdge == 1 || hoverEdge == 2) Cursor = Cursors.SizeWE;
            else if (hoverEdge == 3 || hoverEdge == 4) Cursor = Cursors.SizeNS;
            else Cursor = Cursors.Arrow;

            // Update optical cursor-following glass spotlight
            if (_glass.ActualWidth > 0 && _glass.ActualHeight > 0 && pGlass.Y >= 0)
                _glass.SetSpotlight(pGlass.X / _glass.ActualWidth, pGlass.Y / _glass.ActualHeight, true);
            else
                _glass.SetSpotlight(0.5, 0.5, false);

            Point pView = e.GetPosition(_appsScroll);
            Point pApps = e.GetPosition(_appsPanel);
            bool insideViewport = pView.X >= 0 && pView.X <= _appsScroll.ActualWidth && pView.Y >= 0 && pView.Y <= _appsScroll.ActualHeight;
            if (insideViewport && pApps.X >= 0 && pApps.X <= _appsPanel.ActualWidth && pApps.Y >= 0 && pApps.Y <= _appsPanel.ActualHeight)
            {
                double primaryCoord = IsVertical ? pApps.Y : pApps.X;
                _pointerPosInApps = primaryCoord;
                double slotPitch = _cfg.IconSize + 18.0;
                int idx = (int)(primaryCoord / slotPitch);
                if (idx < 0 || idx >= _items.Count) idx = -1;
                if (idx != _hoveredAppIndex)
                {
                    _hoveredAppIndex = idx;
                    _pendingPreviewIndex = idx;
                    if (idx >= 0)
                    {
                        DockItemView item = _items[idx];
                        bool otherPopupOpen = IsAnyPopupOpen(false);
                        if (item.IsRunning && !otherPopupOpen)
                        {
                            if (_previewPopup != null && _previewPopup.IsPinnedByClick)
                            {
                                // Keep click-pinned multi-window picker steady while user moves mouse to close/choose windows!
                                _previewDwellTimer.Stop();
                            }
                            else
                            {
                                if (_previewPopup != null) _previewPopup.CancelDelayedClose();
                                if (_previewPopup != null && _previewPopup.IsShowingOrOpen)
                                {
                                    // Switch preview instantly when gliding between running apps!
                                    _previewDwellTimer.Stop();
                                    _tip.Hide();
                                    _previewPopup.ShowForItem(item, BuildPopupAnchor(item.Root), false);
                                }
                                else
                                {
                                    _previewDwellTimer.Stop();
                                    _previewDwellTimer.Start();
                                }
                            }
                        }
                        else
                        {
                            _previewDwellTimer.Stop();
                            if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.ScheduleDelayedClose();
                            ShowControlTip("app:" + item.Id, item.DisplayName, item.Root);
                        }
                    }
                    else
                    {
                        _previewDwellTimer.Stop();
                        if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.ScheduleDelayedClose();
                    }
                }
            }
            else
            {
                _pointerPosInApps = -9999;
                if (_hoveredAppIndex != -1)
                {
                    _hoveredAppIndex = -1;
                    _pendingPreviewIndex = -1;
                    _previewDwellTimer.Stop();
                    if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.ScheduleDelayedClose();
                }
            }

            EnsureRendering();
        }

        private void OnBarMouseLeave(object sender, MouseEventArgs e)
        {
            _pointerInBar = false;
            _pointerPosInApps = -9999;
            _hoveredAppIndex = -1;
            _pendingPreviewIndex = -1;
            _lastTipKey = null;
            _previewDwellTimer.Stop();
            if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.ScheduleDelayedClose();
            if (_resizeEdge == 0) Cursor = Cursors.Arrow;
            _glass.SetSpotlight(0.5, 0.5, false);
            _tip.Hide();
            EnsureRendering();
        }

        private void ShowControlTip(string key, string text, FrameworkElement target)
        {
            if (_lastTipKey == key && _tip.IsVisible) return;
            _lastTipKey = key;
            _tip.ShowAt(text, BuildPopupAnchor(target), _cfg.IsLightTheme);
        }

        private void OnBarRightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            _tip.Hide();
            CloseAllPopups();
            EnsureSettings().OpenNearIcon(BuildPopupAnchor(null));
        }

        private void HandleItemLeftClick(DockItemView item)
        {
            _previewDwellTimer.Stop();
            if (!item.IsRunning)
            {
                if (_previewPopup != null) _previewPopup.CloseAnimated();
                LaunchApp(item.ExePath);
            }
            else if (item.Windows.Count == 1)
            {
                if (_previewPopup != null) _previewPopup.CloseAnimated();
                WindowEntry w = item.Windows[0];
                if (w.IsActive && !Native.IsIconic(w.Hwnd))
                    Native.ShowWindow(w.Hwnd, Native.SW_MINIMIZE);
                else
                {
                    if (Native.IsIconic(w.Hwnd)) Native.ShowWindow(w.Hwnd, Native.SW_RESTORE);
                    Native.SetForegroundWindow(w.Hwnd);
                }
            }
            else
            {
                // Multi-window app: clicking immediately toggles the live preview picker so user chooses the exact window!
                if (_previewPopup != null && _previewPopup.IsShowingOrOpen && string.Equals(_previewPopup.CurrentItemId, item.Id, StringComparison.OrdinalIgnoreCase))
                {
                    _previewPopup.CloseAnimated();
                }
                else
                {
                    CloseAllPopups();
                    _tip.Hide();
                    EnsurePreview().ShowForItem(item, BuildPopupAnchor(item.Root), true);
                }
            }
            RefreshWindows(false);
        }

        private void LaunchApp(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return;
            Native.OpenUri(exePath);
        }

        private ContextMenu BuildItemContextMenu(DockItemView item)
        {
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();

            if (!string.IsNullOrEmpty(item.ExePath) && File.Exists(item.ExePath))
            {
                ModernUi.AddMenuItem(menu, "打开新窗口", delegate { LaunchApp(item.ExePath); });
                ModernUi.AddMenuItem(menu, item.IsPinned ? "取消固定" : "固定到磨砂任务栏", delegate
                {
                    if (item.IsPinned)
                        _cfg.PinnedPaths.RemoveAll(delegate (string p) { return string.Equals(p, item.ExePath, StringComparison.OrdinalIgnoreCase); });
                    else if (!AppConfig.ContainsPath(_cfg.PinnedPaths, item.ExePath))
                        _cfg.PinnedPaths.Add(item.ExePath);
                    _cfg.Save();
                    RefreshWindows(true);
                });
            }

            if (item.IsRunning)
            {
                if (item.Windows.Count > 1)
                {
                    menu.Items.Add(ModernUi.MakeMenuSeparator());
                    for (int i = 0; i < item.Windows.Count; i++)
                    {
                        WindowEntry w = item.Windows[i];
                        string t = w.Title.Length > 26 ? w.Title.Substring(0, 25) + "…" : w.Title;
                        ModernUi.AddMenuItem(menu, t, delegate
                        {
                            if (Native.IsIconic(w.Hwnd)) Native.ShowWindow(w.Hwnd, Native.SW_RESTORE);
                            Native.SetForegroundWindow(w.Hwnd);
                        });
                    }
                }
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                ModernUi.AddMenuItem(menu, item.Windows.Count > 1 ? "关闭全部窗口" : "关闭窗口", delegate
                {
                    for (int i = 0; i < item.Windows.Count; i++)
                        Native.PostMessage(item.Windows[i].Hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                });
            }

            menu.Items.Add(ModernUi.MakeMenuSeparator());
            if (_cfg.OrbMode)
                ModernUi.AddMenuItem(menu, "⤢ 还原完整状态栏", delegate { ExitOrbMode(); });
            else
                ModernUi.AddMenuItem(menu, "◎ 切换为迷你悬浮球", delegate { EnterOrbMode(); });
            ModernUi.AddMenuItem(menu, "外观与透明度设置...", delegate { EnsureSettings().OpenNearIcon(BuildPopupAnchor(item.Root)); });
            return menu;
        }

        private void ShowItemMenu(DockItemView item)
        {
            ContextMenu menu = BuildItemContextMenu(item);
            menu.PlacementTarget = item.Root;
            menu.Placement = IsVertical
                ? (_cfg.AnchorMode == BarAnchorMode.LeftCenter ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left)
                : (IsBarInTopHalf() ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.Top);
            Native.SetForegroundWindow(_hwnd);
            menu.IsOpen = true;
        }

        private void OnBarDragEnter(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
            e.Handled = true;
        }

        private void OnBarDrop(object sender, DragEventArgs e)
        {
            string[] files = e.Data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return;
            bool added = false;
            foreach (string f in files)
            {
                string resolved = ShortcutHelper.ResolveShortcut(f);
                if (!string.IsNullOrEmpty(resolved) && File.Exists(resolved))
                {
                    if (!AppConfig.ContainsPath(_cfg.PinnedPaths, resolved))
                    {
                        _cfg.PinnedPaths.Add(resolved);
                        added = true;
                    }
                }
            }
            if (added)
            {
                _cfg.Save();
                RefreshWindows(true);
            }
        }
    }

    public static class Program
    {
        [STAThread]
        public static void Main()
        {
            bool createdNew;
            using (Mutex mutex = new Mutex(true, "FrostBar_SingleInstance_Win10_V1_0", out createdNew))
            {
                if (!createdNew) return;

                AppDomain.CurrentDomain.UnhandledException += delegate (object sender, UnhandledExceptionEventArgs e)
                {
                    FrostLog.Write("未处理异常，正在恢复原生任务栏", e.ExceptionObject as Exception);
                    try { Native.SetNativeTaskbarVisible(true); } catch { }
                };

                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.DispatcherUnhandledException += delegate (object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
                {
                    // Log and restore the taskbar, but do not swallow the
                    // exception: continuing in an unknown UI state is worse
                    // than exiting cleanly through the finally below.
                    FrostLog.Write("UI 线程未处理异常，正在恢复原生任务栏", e.Exception);
                    try { Native.SetNativeTaskbarVisible(true); } catch { }
                };

                try
                {
                    FrostBarWindow win = new FrostBarWindow();
                    app.MainWindow = win;
                    app.Run(win);
                }
                finally
                {
                    try { Native.SetNativeTaskbarVisible(true); } catch { }
                }
            }
        }
    }
}

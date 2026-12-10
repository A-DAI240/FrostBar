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
using System.Windows.Media.Animation;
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
        public TranslateTransform Shift;
        public Border HoverBg;
        public Image IconImage;
        public ScaleTransform IconScale;
        public TranslateTransform IconLift;
        public RotateTransform IconTilt;
        public Image ReflectionImage;
        public TranslateTransform ReflectionOffset;
        public Border Indicator;
        public Border MultiBadge;
        public TextBlock MultiBadgeText;

        public double CurrentScale;
        public double CurrentLift;
        public double CurrentTilt;
        public double CurrentSpread;
        public double ScaleVel;
        public double LiftVel;
        public double CurrentHoverAlpha;
        public bool IsRestSettled = true;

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
        private static readonly Brush LightBg = Freeze(new SolidColorBrush(Color.FromArgb(244, 248, 250, 254)));
        private static readonly Brush DarkBg = Freeze(new SolidColorBrush(Color.FromArgb(242, 24, 26, 32)));
        private static readonly Brush LightBorder = Freeze(new SolidColorBrush(Color.FromArgb(45, 0, 0, 0)));
        private static readonly Brush DarkBorder = Freeze(new SolidColorBrush(Color.FromArgb(58, 255, 255, 255)));
        private static readonly Brush LightFg = Freeze(new SolidColorBrush(Color.FromArgb(240, 24, 28, 34)));
        private static readonly Brush DarkFg = Freeze(new SolidColorBrush(Color.FromArgb(246, 244, 247, 252)));

        private static Brush Freeze(SolidColorBrush b) { b.Freeze(); return b; }

        private Border _border;
        private TextBlock _text;
        private ScaleTransform _growScale;
        public bool IslandEnabled = true;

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

            _growScale = new ScaleTransform(1.0, 1.0);
            DropShadowEffect shadow = new DropShadowEffect
            {
                BlurRadius = 12,
                ShadowDepth = 2,
                Opacity = 0.36,
                Color = Colors.Black
            };
            shadow.Freeze();

            _border = new Border
            {
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 5, 10, 5),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(8),
                RenderTransformOrigin = new Point(0.5, 1.0),
                RenderTransform = _growScale,
                Effect = shadow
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
                Native.SetWindowLong(h, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
            };
        }

        public void ShowAt(string text, PopupAnchor anchor, bool isLight)
        {
            if (string.IsNullOrEmpty(text)) { Hide(); return; }
            bool wasVisible = IsVisible;
            _text.Text = text;
            _border.Background = isLight ? LightBg : DarkBg;
            _border.BorderBrush = isLight ? LightBorder : DarkBorder;
            _text.Foreground = isLight ? LightFg : DarkFg;

            if (!wasVisible) Show();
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

            if (!wasVisible)
            {
                if (IslandEnabled)
                {
                    if (anchor.Edge == DockEdge.Left) _border.RenderTransformOrigin = new Point(0.0, 0.5);
                    else if (anchor.Edge == DockEdge.Right) _border.RenderTransformOrigin = new Point(1.0, 0.5);
                    else if (anchor.Edge == DockEdge.Top) _border.RenderTransformOrigin = new Point(0.5, 0.0);
                    else _border.RenderTransformOrigin = new Point(0.5, 1.0);

                    BackEase ease = new BackEase { Amplitude = 0.28, EasingMode = EasingMode.EaseOut };
                    TimeSpan dur = TimeSpan.FromMilliseconds(185);
                    _growScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.74, 1.0, dur) { EasingFunction = ease });
                    _growScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.74, 1.0, dur) { EasingFunction = ease });
                    BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(135)));
                }
                else
                {
                    _growScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                    _growScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                    _growScale.ScaleX = 1.0;
                    _growScale.ScaleY = 1.0;
                    BeginAnimation(UIElement.OpacityProperty, null);
                    Opacity = 1.0;
                }
            }
        }
    }

    /// <summary>
    /// Reusable topmost click-through overlay window for unclipped DockWave
    /// multi-icon magnification and true drag-to-reorder icon following.
    /// Uses a single shared frozen DropShadowEffect and dirty-checked bounds
    /// updates to keep DWM/GPU overhead minimal even at 144Hz.
    /// </summary>
    public class HoverIconOverlay : Window
    {
        public static readonly DropShadowEffect SharedShadow = CreateSharedShadow();
        private static DropShadowEffect CreateSharedShadow()
        {
            DropShadowEffect fx = new DropShadowEffect
            {
                BlurRadius = 8,
                ShadowDepth = 2.0,
                Opacity = 0.34,
                Color = Colors.Black
            };
            fx.Freeze();
            return fx;
        }

        private readonly Canvas _canvas;
        private readonly List<Image> _imgs = new List<Image>();
        private readonly List<ScaleTransform> _scales = new List<ScaleTransform>();
        private readonly List<TranslateTransform> _lifts = new List<TranslateTransform>();
        private readonly List<RotateTransform> _tilts = new List<RotateTransform>();
        private readonly List<double> _slotBaseX = new List<double>();
        private readonly List<double> _slotBaseY = new List<double>();
        private readonly List<double> _slotSize = new List<double>();
        private readonly List<Point> _slotOrigin = new List<Point>();

        private double _lastL = double.NaN;
        private double _lastT = double.NaN;
        private double _lastW = double.NaN;
        private double _lastH = double.NaN;

        public HoverIconOverlay()
        {
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            IsHitTestVisible = false;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            _canvas = new Canvas { Background = Brushes.Transparent, IsHitTestVisible = false };
            Content = _canvas;

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
            };
        }

        public void UpdateBounds(double left, double top, double width, double height)
        {
            if (width <= 0 || height <= 0) return;
            if (double.IsNaN(_lastL) || Math.Abs(left - _lastL) > 0.5) { Left = left; _lastL = left; }
            if (double.IsNaN(_lastT) || Math.Abs(top - _lastT) > 0.5) { Top = top; _lastT = top; }
            if (double.IsNaN(_lastW) || Math.Abs(width - _lastW) > 0.5) { Width = width; _lastW = width; }
            if (double.IsNaN(_lastH) || Math.Abs(height - _lastH) > 0.5) { Height = height; _lastH = height; }
        }

        public Image GetSlot(int index, out ScaleTransform scale, out TranslateTransform lift)
        {
            RotateTransform unusedTilt;
            return GetSlot(index, out scale, out lift, out unusedTilt);
        }

        public Image GetSlot(int index, out ScaleTransform scale, out TranslateTransform lift, out RotateTransform tilt)
        {
            while (_imgs.Count <= index)
            {
                ScaleTransform sc = new ScaleTransform(1.0, 1.0);
                RotateTransform rt = new RotateTransform(0.0);
                TranslateTransform tr = new TranslateTransform(0.0, 0.0);
                TransformGroup tg = new TransformGroup();
                tg.Children.Add(sc);
                tg.Children.Add(rt);
                tg.Children.Add(tr);
                Image img = new Image
                {
                    Visibility = Visibility.Collapsed,
                    RenderTransformOrigin = new Point(0.5, 0.7),
                    RenderTransform = tg,
                    IsHitTestVisible = false
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                _canvas.Children.Add(img);
                _imgs.Add(img);
                _scales.Add(sc);
                _lifts.Add(tr);
                _tilts.Add(rt);
                _slotBaseX.Add(double.NaN);
                _slotBaseY.Add(double.NaN);
                _slotSize.Add(double.NaN);
                _slotOrigin.Add(new Point(double.NaN, double.NaN));
            }
            scale = _scales[index];
            lift = _lifts[index];
            tilt = _tilts[index];
            return _imgs[index];
        }

        public void UpdateSlotFast(int index, ImageSource src, double size, Point origin, double baseX, double baseY, double scaleVal, double tiltVal, double liftX, double liftY)
        {
            ScaleTransform sc;
            TranslateTransform lift;
            RotateTransform tilt;
            Image img = GetSlot(index, out sc, out lift, out tilt);

            if (!object.ReferenceEquals(img.Source, src)) img.Source = src;
            if (_slotSize[index] != size)
            {
                img.Width = size;
                img.Height = size;
                _slotSize[index] = size;
            }
            if (_slotOrigin[index] != origin)
            {
                img.RenderTransformOrigin = origin;
                _slotOrigin[index] = origin;
            }
            // Only touch Canvas.Left/Top when base slot position changes -> ZERO Arrange layout pass per hover frame!
            if (double.IsNaN(_slotBaseX[index]) || Math.Abs(_slotBaseX[index] - baseX) > 0.25)
            {
                Canvas.SetLeft(img, baseX);
                _slotBaseX[index] = baseX;
            }
            if (double.IsNaN(_slotBaseY[index]) || Math.Abs(_slotBaseY[index] - baseY) > 0.25)
            {
                Canvas.SetTop(img, baseY);
                _slotBaseY[index] = baseY;
            }

            sc.ScaleX = scaleVal;
            sc.ScaleY = scaleVal;
            tilt.Angle = tiltVal;
            lift.X = liftX;
            lift.Y = liftY;
            if (img.Visibility != Visibility.Visible) img.Visibility = Visibility.Visible;
        }

        public void HideSlot(int index)
        {
            if (index >= 0 && index < _imgs.Count && _imgs[index].Visibility != Visibility.Collapsed)
                _imgs[index].Visibility = Visibility.Collapsed;
        }

        public void HideUnusedSlotsFrom(int startIndex)
        {
            for (int i = Math.Max(0, startIndex); i < _imgs.Count; i++)
                if (_imgs[i].Visibility != Visibility.Collapsed) _imgs[i].Visibility = Visibility.Collapsed;
        }

        public void TrimSlots(int maxKeep)
        {
            while (_imgs.Count > maxKeep)
            {
                int last = _imgs.Count - 1;
                _canvas.Children.Remove(_imgs[last]);
                _imgs.RemoveAt(last);
                _scales.RemoveAt(last);
                _lifts.RemoveAt(last);
                _tilts.RemoveAt(last);
                _slotBaseX.RemoveAt(last);
                _slotBaseY.RemoveAt(last);
                _slotSize.RemoveAt(last);
                _slotOrigin.RemoveAt(last);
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
        private GlassAltTabWindow _glassAltTab;
        private GlobalCtrlMonitor _ctrlMonitor;
        private MusicVisualizerWindow _musicViz;
        private WeatherWidgetWindow _weatherWidget;
        private PomodoroWidgetWindow _pomodoroWidget;
        private DesktopZoneManager _zoneManager;
        private FloatingTip _tip;
        private WinForms.NotifyIcon _trayIcon;

        // Visual tree
        private Grid _windowGrid;
        private BarCatPet _catPet;
        private FrostedGlassHost _glass;
        private ScaleTransform _glassScale;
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
        private Border _pinnedRunDivider;
        private const double PinnedRunDivThick = 2.0;
        private const double PinnedRunDivMargin = 7.0;
        private const double PinnedRunDivSpan = PinnedRunDivThick + PinnedRunDivMargin * 2.0;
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

        private Grid _zonesToggleBtn;
        private Border _zonesToggleHoverBg;
        private ScaleTransform _zonesToggleScale;
        private ScaleTransform _zonesToggleIconScale;
        private Border _zonesToggleDot;
        private Canvas _zonesToggleIcon;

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

        private Grid _weatherDockBtn;
        private Border _weatherDockHoverBg;
        private StackPanel _weatherDockStack;
        private TextBlock _weatherDockTemp;
        private TextBlock _weatherDockCond;

        private Grid _pomoDockBtn;
        private Border _pomoDockHoverBg;
        private StackPanel _pomoDockStack;
        private TextBlock _pomoDockTime;
        private TextBlock _pomoDockPhase;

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
        private double _prevPointerPosInApps = -9999;
        private double _pointerVelApps = 0.0;
        private int _hoveredAppIndex = -1;
        private string _lastTipKey = null;

        // Smooth inertial liquid-glass spotlight glide across icons
        private double _spotTargetX = 0.5;
        private double _spotTargetY = 0.5;
        private double _spotTargetAlpha = 0.0;
        private double _spotCurX = 0.5;
        private double _spotCurY = 0.5;
        private double _spotCurAlpha = 0.0;

        private double _hideProgress = 0.0;
        private double _targetHideProgress = 0.0;
        private double _hideVel = 0.0;
        private bool _userHidden = false;
        private bool _fullscreenHidden = false;
        private DateTime _nextFullscreenCheckUtc = DateTime.MinValue;
        private DateTime _lastMouseSeen = DateTime.Now;
        private bool _awaitingBarArrival = false;
        private DateTime _edgeRevealGraceUntilUtc = DateTime.MinValue;
        private double _lastAppliedPosDip = double.NaN;
        private bool _appliedVerticalLayout = false;

        // Pure-GPU Dynamic Island spring physics (zero Window.Width/Height thrashing, zero SizeChanged loops!)
        private bool _islandSpringActive = false;
        private double _islandScaleX = 1.0;
        private double _islandScaleY = 1.0;
        private double _islandVelX = 0.0;
        private double _islandVelY = 0.0;

        // Topmost click-through overlays (DockWave magnification & true drag-to-reorder)
        private HoverIconOverlay _hoverOverlay;
        private bool _hoverOverlayVisible = false;
        private HoverIconOverlay _dragOverlay;
        private bool _dragOverlayVisible = false;
        private Image _dragOverlayImg;
        private ScaleTransform _dragOverlayScale;
        private DockItemView _draggingItem;
        private bool _dragEnding = false;
        private bool _itemMenuOpen = false;
        private int _openBarContextMenus = 0;
        private DispatcherTimer _dragEscTimer;
        private Action _dragCancelAction;
        private Action<MouseEventArgs> _activeDockDragMove;
        private Action<MouseButtonEventArgs> _activeDockDragUp;
        private Action _activeDockDragLost;

        // Coalesced WinEvent dispatch guards (prevents PostMessage queue flooding!)
        private int _pendingFgCheck = 0;
        private int _pendingWinRefresh = 0;

        private static readonly DropShadowEffect SharedDockIconShadow = CreateSharedDockIconShadow();
        private static DropShadowEffect CreateSharedDockIconShadow()
        {
            DropShadowEffect fx = new DropShadowEffect { BlurRadius = 6, ShadowDepth = 1.5, Opacity = 0.34, Color = Colors.Black };
            fx.Freeze();
            return fx;
        }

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
        private static readonly Brush _pomoFocusRunBr = CreateFrozenBrush(Color.FromRgb(255, 112, 98));
        private static readonly Brush _pomoShortRunBr = CreateFrozenBrush(Color.FromRgb(26, 200, 145));
        private static readonly Brush _pomoLongRunBr = CreateFrozenBrush(Color.FromRgb(92, 178, 255));
        private static readonly Brush _barMainTextLight = CreateFrozenBrush(Color.FromArgb(242, 22, 26, 32));
        private static readonly Brush _barMainTextDark = CreateFrozenBrush(Color.FromArgb(246, 245, 248, 254));
        private int _lastClockMinute = -1;
        private DateTime _nextNetRecyclePollUtc = DateTime.MinValue;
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
            AllowDrop = !Native.IsElevatedOverDesktop();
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
            LostMouseCapture += delegate
            {
                bool wasMoving = _isDraggingBar || _resizeEdge != 0;
                _isDraggingBar = false;
                _resizeEdge = 0;
                Cursor = Cursors.Arrow;
                if (wasMoving) _glass.EndFastMove(Left, Top);
            };
            MouseRightButtonUp += OnBarRightClick;
            PreviewMouseWheel += OnBarPreviewMouseWheel;
            PreviewDragEnter += OnBarDragEnter;
            PreviewDragOver += OnBarDragOver;
            PreviewDrop += OnBarDrop;

            SystemEvents.DisplaySettingsChanged += OnDisplayChanged;
            SystemEvents.UserPreferenceChanged += OnUserPrefChanged;
            SystemEvents.SessionEnding += OnSessionEnding;
        }

        private void BuildUi()
        {
            _windowGrid = new Grid { Background = null }; // null = 100% click-through empty roof space!
            Content = _windowGrid;

            _glass = new FrostedGlassHost();
            _glass.UseLiquidLensMode = true;
            _glass.EnableFastShadowCache();
            _glass.InnerPadding = new Thickness(12, 4, 12, 4);
            _glassScale = new ScaleTransform(1.0, 1.0);
            _glass.RenderTransformOrigin = new Point(0.5, 0.5);
            _glass.RenderTransform = _glassScale;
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
            _appsHost.MouseMove += delegate (object s, MouseEventArgs e) { if (_activeDockDragMove != null) _activeDockDragMove(e); };
            _appsHost.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e) { if (_activeDockDragUp != null) _activeDockDragUp(e); };
            _appsHost.LostMouseCapture += delegate { if (_activeDockDragLost != null) _activeDockDragLost(); };
            _appsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _pinnedRunDivider = new Border
            {
                Width = PinnedRunDivThick,
                Height = 24,
                CornerRadius = new CornerRadius(1.0),
                Margin = new Thickness(PinnedRunDivMargin, 0, PinnedRunDivMargin, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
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
                ShowControlTip("cleandesk", hidden ? "点击恢复显示桌面图标（右键可框选新建桌面分区）" : "一键隐藏桌面图标（右键可框选新建桌面分区）", _cleanDeskBtn);
            };
            _cleanDeskBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, "📐 框选新建桌面液态玻璃分区", delegate { EnsureZoneManager().StartInteractiveDrawMode(); });
                ModernUi.AddMenuItem(menu, _cfg.EnableDesktopZones ? "隐藏全部桌面分区" : "显示全部桌面分区", delegate
                {
                    _cfg.EnableDesktopZones = !_cfg.EnableDesktopZones;
                    _cfg.Save();
                    OnSettingsChanged();
                });
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                bool hidden = !Native.AreDesktopIconsVisible();
                ModernUi.AddMenuItem(menu, hidden ? "恢复显示原生桌面图标" : "隐藏原生桌面图标（纯净桌面）", delegate
                {
                    Native.ToggleDesktopIcons();
                    UpdateCleanDesktopVisual();
                });
                OpenBarContextMenu(menu, _cleanDeskBtn);
            };
            _rightZone.Children.Add(_cleanDeskBtn);

            // One-click hide/show Desktop Liquid Glass Zones button (paired next to _cleanDeskBtn,
            // visually distinct frosted glass window icon + violet-cyan indicator)
            _zonesToggleBtn = CreateActionSlot(out _zonesToggleHoverBg, out _zonesToggleScale);
            _zonesToggleIconScale = new ScaleTransform(1.0, 1.0);
            _zonesToggleIcon = new Canvas
            {
                Width = 20,
                Height = 20,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _zonesToggleIconScale
            };
            _zonesToggleBtn.Children.Add(_zonesToggleIcon);
            _zonesToggleDot = new Border
            {
                Width = 6,
                Height = 3,
                CornerRadius = new CornerRadius(1.5),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 2),
                Background = new SolidColorBrush(Color.FromArgb(245, 178, 138, 255)),
                Visibility = Visibility.Collapsed
            };
            _zonesToggleBtn.Children.Add(_zonesToggleDot);
            _zonesToggleBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                bool zHidden = EnsureZoneManager().ToggleVisualHidden();
                UpdateCleanDesktopVisual();
                ShowControlTip("zones:" + zHidden.ToString(),
                    zHidden ? "已隐藏桌面液态玻璃分区（文件仍安全收纳，点击恢复）" : "已显示桌面液态玻璃分区（点击隐藏）",
                    _zonesToggleBtn);
            };
            _zonesToggleBtn.MouseEnter += delegate
            {
                bool zHidden = (_zoneManager != null && _zoneManager.IsVisualHidden);
                ShowControlTip("zones",
                    zHidden ? "点击恢复显示桌面液态玻璃分区（右键更多操作）" : "一键隐藏桌面液态玻璃收纳分区（右键更多操作）",
                    _zonesToggleBtn);
            };
            _zonesToggleBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                bool zHidden = (_zoneManager != null && _zoneManager.IsVisualHidden);
                bool dHidden = !Native.AreDesktopIconsVisible();
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, zHidden ? "👁 恢复显示桌面液态玻璃分区" : "🙈 隐藏桌面液态玻璃分区（保留收纳）", delegate
                {
                    EnsureZoneManager().SetVisualHidden(!zHidden);
                    UpdateCleanDesktopVisual();
                });
                ModernUi.AddMenuItem(menu, (zHidden && dHidden) ? "✨ 一键全部恢复（桌面图标 + 玻璃分区）" : "✨ 一键纯净壁纸（同时隐藏图标 + 玻璃分区）", delegate
                {
                    bool targetHide = !(zHidden && dHidden);
                    EnsureZoneManager().SetVisualHidden(targetHide);
                    if (Native.AreDesktopIconsVisible() == targetHide)
                        Native.ToggleDesktopIcons();
                    UpdateCleanDesktopVisual();
                });
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                ModernUi.AddMenuItem(menu, "📐 框选新建桌面液态玻璃分区", delegate
                {
                    EnsureZoneManager().StartInteractiveDrawMode();
                    UpdateCleanDesktopVisual();
                });
                OpenBarContextMenu(menu, _zonesToggleBtn);
            };
            _rightZone.Children.Add(_zonesToggleBtn);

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
                OpenBarContextMenu(menu, _thisPcBtn);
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
                Width = 5.0,
                Height = 5.0,
                CornerRadius = new CornerRadius(2.5),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4, 2, 0),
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
                OpenBarContextMenu(menu, _recycleBtn);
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
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(5.5),
                BorderThickness = new Thickness(1),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _imePillScale
            };
            _imeText = new TextBlock
            {
                Text = "中",
                FontSize = 11.2,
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

            // Dock-Integrated Weather Pill (click to switch city, press & drag out onto Desktop to detach!)
            _weatherDockBtn = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Margin = new Thickness(1, 0, 1, 0),
                Background = Brushes.Transparent
            };
            _weatherDockHoverBg = new Border { CornerRadius = new CornerRadius(9), Background = Brushes.Transparent };
            _weatherDockBtn.Children.Add(_weatherDockHoverBg);
            _weatherDockStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 1, 4, 1) };
            _weatherDockTemp = new TextBlock { FontSize = 11.4, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Text = "☀ --°" };
            _weatherDockCond = new TextBlock { FontSize = 8.9, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0), Text = "天气" };
            _weatherDockStack.Children.Add(_weatherDockTemp);
            _weatherDockStack.Children.Add(_weatherDockCond);
            _weatherDockBtn.Children.Add(_weatherDockStack);
            AttachWeatherDockEvents();
            _rightZone.Children.Add(_weatherDockBtn);

            // Dock-Integrated Pomodoro Pill (click to start/pause, press & drag out onto Desktop to detach!)
            _pomoDockBtn = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Margin = new Thickness(1, 0, 1, 0),
                Background = Brushes.Transparent
            };
            _pomoDockHoverBg = new Border { CornerRadius = new CornerRadius(9), Background = Brushes.Transparent };
            _pomoDockBtn.Children.Add(_pomoDockHoverBg);
            _pomoDockStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 1, 4, 1) };
            _pomoDockTime = new TextBlock { FontSize = 11.4, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Text = "25:00" };
            _pomoDockPhase = new TextBlock { FontSize = 8.9, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0), Text = "🍅 专注" };
            _pomoDockStack.Children.Add(_pomoDockTime);
            _pomoDockStack.Children.Add(_pomoDockPhase);
            _pomoDockBtn.Children.Add(_pomoDockStack);
            AttachPomodoroDockEvents();
            _rightZone.Children.Add(_pomoDockBtn);

            // Clock
            _clockBtn = new Grid
            {
                VerticalAlignment = VerticalAlignment.Center,
                Cursor = Cursors.Hand,
                Margin = new Thickness(1, 0, 1, 0),
                Background = Brushes.Transparent
            };
            _clockHoverBg = new Border { CornerRadius = new CornerRadius(9), Background = Brushes.Transparent };
            _clockBtn.Children.Add(_clockHoverBg);

            _clockStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 1, 4, 1) };
            _clockTime = new TextBlock { FontSize = 11.8, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, Text = DateTime.Now.ToString("HH:mm") };
            _clockDate = new TextBlock { FontSize = 9.3, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, -1, 0, 0), Text = DateTime.Now.ToString("M/d") };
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
                RunAfterMs(80, delegate { EnsureDesktopOverlaysVisible(); });
                RunAfterMs(240, delegate { EnsureDesktopOverlaysVisible(); });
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

            // 1b. Liquid Glass Zones Toggle Icon (distinct frosted window-pane card with header + shelves;
            // amethyst-lavender outline + slash when visually hidden so it never confuses with 2x2 desktop icons!)
            if (_zonesToggleIcon != null)
            {
                _zonesToggleIcon.Children.Clear();
                bool zonesHidden = (_zoneManager != null && _zoneManager.IsVisualHidden);
                Brush zStroke = zonesHidden
                    ? new SolidColorBrush(Color.FromArgb(245, 186, 146, 255))
                    : fg;
                Brush zFill = zonesHidden
                    ? (Brush)Brushes.Transparent
                    : new LinearGradientBrush(Color.FromArgb(115, 126, 206, 255), Color.FromArgb(95, 168, 134, 255), 45);
                Border pane = new Border
                {
                    Width = 15.5,
                    Height = 13.0,
                    CornerRadius = new CornerRadius(3.2),
                    Background = zFill,
                    BorderBrush = zStroke,
                    BorderThickness = new Thickness(1.35)
                };
                Canvas.SetLeft(pane, 2.25);
                Canvas.SetTop(pane, 3.5);
                _zonesToggleIcon.Children.Add(pane);

                // Mini titlebar divider + two tiny organizer shelf bars inside the glass pane
                _zonesToggleIcon.Children.Add(new Line { X1 = 3.6, Y1 = 7.2, X2 = 16.4, Y2 = 7.2, Stroke = zStroke, StrokeThickness = 1.0 });
                if (!zonesHidden)
                {
                    Border itemA = new Border { Width = 3.6, Height = 3.6, CornerRadius = new CornerRadius(1.0), Background = zStroke };
                    Canvas.SetLeft(itemA, 5.0);
                    Canvas.SetTop(itemA, 9.6);
                    _zonesToggleIcon.Children.Add(itemA);
                    Border itemB = new Border { Width = 3.6, Height = 3.6, CornerRadius = new CornerRadius(1.0), Background = zStroke };
                    Canvas.SetLeft(itemB, 11.2);
                    Canvas.SetTop(itemB, 9.6);
                    _zonesToggleIcon.Children.Add(itemB);
                }
                else
                {
                    Line zSlash = new Line { X1 = 2.5, Y1 = 17.5, X2 = 17.5, Y2 = 2.5, Stroke = zStroke, StrokeThickness = 1.6, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round };
                    _zonesToggleIcon.Children.Add(zSlash);
                }
                if (_zonesToggleDot != null)
                    _zonesToggleDot.Visibility = zonesHidden ? Visibility.Visible : Visibility.Collapsed;
            }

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

        private Rect GetDockVisualRect()
        {
            if (ActualWidth <= 0 || ActualHeight <= 0) return Rect.Empty;
            double visLeft = GetVisibleWindowLeftDip();
            double visTop = GetVisibleWindowTopDip();
            double l = visLeft + _glass.Margin.Left;
            double t = visTop + _glass.Margin.Top;
            double w = Math.Max(40.0, ActualWidth - _glass.Margin.Left - _glass.Margin.Right);
            double h = Math.Max(30.0, ActualHeight - _glass.Margin.Top - _glass.Margin.Bottom);
            return new Rect(l, t, w, h);
        }

        private MusicVisualizerWindow EnsureMusicVisualizer()
        {
            if (_musicViz == null)
                _musicViz = new MusicVisualizerWindow(_cfg, GetDockVisualRect);
            return _musicViz;
        }

        private void OnWidgetDragHoverDock(string label, bool hovering)
        {
            if (hovering)
            {
                _lastMouseSeen = DateTime.Now;
                if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
                if (_glass != null) _glass.TriggerIslandPulse(0.45);
                ShowControlTip("dock_snap:" + label, "📌 松手将" + label + "收回到 Dock 栏", _clockBtn);
            }
            else
            {
                if (_lastTipKey != null && _lastTipKey.StartsWith("dock_snap:", StringComparison.Ordinal))
                {
                    _lastTipKey = null;
                    _tip.Hide();
                }
            }
        }

        private WeatherWidgetWindow EnsureWeatherWidget()
        {
            if (_weatherWidget == null)
            {
                _weatherWidget = new WeatherWidgetWindow(_cfg, delegate
                {
                    ApplyVisualStyle();
                    PositionBar();
                    if (_settingsPopup != null && _settingsPopup.IsShowingOrOpen) _settingsPopup.SyncFromConfig(true);
                });
                _weatherWidget.SetDockDropTarget(GetDockVisualRect, delegate (bool hovering) { OnWidgetDragHoverDock("天气组件", hovering); });
                _weatherWidget.SetDesktopSnapCallbacks(
                    delegate (Window w, Rect desired, Rect prev) { return EnsureZoneManager().ResolveDesktopItemMoveAndShowGuides(w, desired, prev); },
                    delegate (Window w, Rect desired, Rect prev, double minW, double minH) { return EnsureZoneManager().ResolveDesktopItemResizeAndShowGuides(w, desired, prev, minW, minH); },
                    delegate { if (_zoneManager != null) _zoneManager.HideSnapGuides(); });
                _weatherWidget.WeatherUpdated += delegate (string temp, string cond, string city, int wmo, bool isDay)
                {
                    UpdateWeatherDockPill(temp, cond, wmo, isDay);
                };
            }
            return _weatherWidget;
        }

        private PomodoroWidgetWindow EnsurePomodoroWidget()
        {
            if (_pomodoroWidget == null)
            {
                _pomodoroWidget = new PomodoroWidgetWindow(_cfg, delegate
                {
                    ApplyVisualStyle();
                    PositionBar();
                    if (_settingsPopup != null && _settingsPopup.IsShowingOrOpen) _settingsPopup.SyncFromConfig(true);
                });
                _pomodoroWidget.SetDockDropTarget(GetDockVisualRect, delegate (bool hovering) { OnWidgetDragHoverDock("番茄时钟", hovering); });
                _pomodoroWidget.SetDesktopSnapCallbacks(
                    delegate (Window w, Rect desired, Rect prev) { return EnsureZoneManager().ResolveDesktopItemMoveAndShowGuides(w, desired, prev); },
                    delegate (Window w, Rect desired, Rect prev, double minW, double minH) { return EnsureZoneManager().ResolveDesktopItemResizeAndShowGuides(w, desired, prev, minW, minH); },
                    delegate { if (_zoneManager != null) _zoneManager.HideSnapGuides(); });
                _pomodoroWidget.StateUpdated += delegate (PomodoroPhase phase, bool running, int remSec, int totalSec, int completed)
                {
                    UpdatePomodoroDockPill(phase, running, remSec);
                };
            }
            return _pomodoroWidget;
        }

        private DesktopZoneManager EnsureZoneManager()
        {
            if (_zoneManager == null)
            {
                _zoneManager = new DesktopZoneManager(_cfg, Dispatcher, PinExeFromPopup);
                _zoneManager.ExternalDesktopRectsProvider = CollectDetachedWidgetRects;
            }
            return _zoneManager;
        }

        private List<Rect> CollectDetachedWidgetRects(Window exclude)
        {
            List<Rect> rects = new List<Rect>(2);
            if (_weatherWidget != null && _weatherWidget != exclude && _weatherWidget.IsVisible && !_cfg.WeatherDocked)
                rects.Add(_weatherWidget.GetVisualRectDip());
            if (_pomodoroWidget != null && _pomodoroWidget != exclude && _pomodoroWidget.IsVisible && !_cfg.PomodoroDocked)
                rects.Add(_pomodoroWidget.GetVisualRectDip());
            return rects;
        }

        private void EnsureDesktopOverlaysVisible()
        {
            if (_zoneManager != null && _cfg.EnableDesktopZones)
                _zoneManager.EnsureVisibleOnDesktop();
            if (_weatherWidget != null && _weatherWidget.IsVisible)
                _weatherWidget.EnsureVisibleOnDesktop();
            if (_pomodoroWidget != null && _pomodoroWidget.IsVisible)
                _pomodoroWidget.EnsureVisibleOnDesktop();
        }

        private void SyncDesktopWidgets()
        {
            if (_cfg.ShowWeatherWidget || _weatherWidget != null)
            {
                WeatherWidgetWindow wx = EnsureWeatherWidget();
                wx.SyncVisibility(_fullscreenHidden);
                UpdateWeatherDockPill(wx.CurrentTempText, wx.CurrentCondText, wx.CurrentWmoCode, wx.CurrentIsDay);
            }
            if (_cfg.ShowPomodoroWidget || _pomodoroWidget != null)
            {
                PomodoroWidgetWindow pm = EnsurePomodoroWidget();
                pm.SyncVisibility(_fullscreenHidden);
                UpdatePomodoroDockPill(pm.CurrentPhase, pm.IsRunning, pm.RemainingSeconds);
            }
            if (_zoneManager != null)
                _zoneManager.SyncSettings();
        }

        private Point GetCurrentCursorDip()
        {
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            PresentationSource ps = PresentationSource.FromVisual(this);
            double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
            return new Point(pt.X / sx, pt.Y / sy);
        }

        private static string GetWeatherGlyph(int wmo, bool isDay)
        {
            if (wmo == 0) return isDay ? "☀" : "🌙";
            if (wmo == 1 || wmo == 2) return isDay ? "⛅" : "☁";
            if (wmo == 3) return "☁";
            if (wmo == 45 || wmo == 48) return "🌫";
            if ((wmo >= 51 && wmo <= 67) || (wmo >= 80 && wmo <= 82)) return "🌧";
            if ((wmo >= 71 && wmo <= 77) || (wmo >= 85 && wmo <= 86)) return "❄";
            if (wmo >= 95) return "⛈";
            return "☁";
        }

        private void UpdateWeatherDockPill(string temp, string cond, int wmo, bool isDay)
        {
            if (_weatherDockTemp == null || _weatherDockCond == null) return;
            _weatherDockTemp.Text = GetWeatherGlyph(wmo, isDay) + " " + (string.IsNullOrEmpty(temp) ? "--°" : temp);
            string shortCond = string.IsNullOrEmpty(cond) ? "天气" : (cond.Length > 4 ? cond.Substring(0, 4) : cond);
            _weatherDockCond.Text = shortCond;
        }

        private void UpdatePomodoroDockPill(PomodoroPhase phase, bool running, int remSec)
        {
            if (_pomoDockTime == null || _pomoDockPhase == null) return;
            _pomoDockTime.Text = PomodoroWidgetWindow.FormatTime(remSec);
            string icon = (phase == PomodoroPhase.ShortBreak) ? "☕" : (phase == PomodoroPhase.LongBreak ? "🌙" : "🍅");
            string lbl = running
                ? (icon + " 计时")
                : (phase == PomodoroPhase.ShortBreak ? "☕ 短休" : (phase == PomodoroPhase.LongBreak ? "🌙 长休" : "🍅 专注"));
            _pomoDockPhase.Text = lbl;

            bool light = _cfg.IsLightTheme;
            if (running)
            {
                _pomoDockTime.Foreground = (phase == PomodoroPhase.ShortBreak)
                    ? _pomoShortRunBr
                    : (phase == PomodoroPhase.LongBreak ? _pomoLongRunBr : _pomoFocusRunBr);
            }
            else
            {
                _pomoDockTime.Foreground = light ? _barMainTextLight : _barMainTextDark;
            }
        }

        private void AttachWeatherDockEvents()
        {
            bool pressed = false;
            bool detaching = false;
            Point pressDip = new Point();

            _weatherDockBtn.MouseEnter += delegate
            {
                _weatherDockHoverBg.Background = GetHoverBrush(0.18);
                WeatherWidgetWindow wx = EnsureWeatherWidget();
                string tip = string.Format("{0} · {1} {2}（左键切城市 · 按住拖出到桌面悬浮）", wx.CurrentCityText, wx.CurrentCondText, wx.CurrentTempText);
                ShowControlTip("weatherdock:" + wx.CurrentTempText + wx.CurrentCityText, tip, _weatherDockBtn);
            };
            _weatherDockBtn.MouseLeave += delegate { _weatherDockHoverBg.Background = Brushes.Transparent; };

            _weatherDockBtn.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                pressed = true;
                detaching = false;
                pressDip = GetCurrentCursorDip();
                _weatherDockBtn.CaptureMouse();
            };
            _weatherDockBtn.MouseMove += delegate (object s, MouseEventArgs e)
            {
                if (!pressed) return;
                Point cur = GetCurrentCursorDip();
                if (!detaching && (cur - pressDip).Length >= 18.0)
                {
                    detaching = true;
                    _tip.Hide();
                }
                if (detaching)
                    EnsureWeatherWidget().DetachAndMoveTo(cur);
            };
            _weatherDockBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                bool wasPressed = pressed;
                bool wasDetaching = detaching;
                pressed = false;
                detaching = false;
                _weatherDockBtn.ReleaseMouseCapture();
                if (!wasPressed) return;
                _tip.Hide();
                if (wasDetaching)
                {
                    EnsureWeatherWidget().FinishDetachedDrag();
                    ApplyVisualStyle();
                    PositionBar();
                }
                else
                {
                    PopupAnchor a = BuildPopupAnchor(_weatherDockBtn);
                    EnsureWeatherWidget().OpenCityPickerAt(new Point(a.AnchorCenterX, a.BarVisualTop));
                }
            };
            _weatherDockBtn.LostMouseCapture += delegate
            {
                if (detaching) EnsureWeatherWidget().FinishDetachedDrag();
                pressed = false;
                detaching = false;
            };
            _weatherDockBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, "🔄 刷新实时天气", delegate { EnsureWeatherWidget().RefreshWeatherAsync(); });
                ModernUi.AddMenuItem(menu, "📍 切换城市...", delegate
                {
                    PopupAnchor a = BuildPopupAnchor(_weatherDockBtn);
                    EnsureWeatherWidget().OpenCityPickerAt(new Point(a.AnchorCenterX, a.BarVisualTop));
                });
                ModernUi.AddMenuItem(menu, "↗ 拖出到桌面悬浮卡片", delegate
                {
                    _cfg.WeatherDocked = false;
                    _cfg.Save();
                    ApplyVisualStyle();
                    SyncDesktopWidgets();
                    PositionBar();
                });
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                ModernUi.AddMenuItem(menu, "隐藏天气组件", delegate
                {
                    _cfg.ShowWeatherWidget = false;
                    _cfg.Save();
                    OnSettingsChanged();
                });
                OpenBarContextMenu(menu, _weatherDockBtn);
            };
        }

        private void AttachPomodoroDockEvents()
        {
            bool pressed = false;
            bool detaching = false;
            Point pressDip = new Point();

            _pomoDockBtn.MouseEnter += delegate
            {
                _pomoDockHoverBg.Background = GetHoverBrush(0.18);
                PomodoroWidgetWindow pm = EnsurePomodoroWidget();
                string tip = string.Format("番茄时钟 {0}（左键开始/暂停 · 按住拖出到桌面悬浮 · 右键切模式）", PomodoroWidgetWindow.FormatTime(pm.RemainingSeconds));
                ShowControlTip("pomodock:" + pm.RemainingSeconds.ToString(), tip, _pomoDockBtn);
            };
            _pomoDockBtn.MouseLeave += delegate { _pomoDockHoverBg.Background = Brushes.Transparent; };

            _pomoDockBtn.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                pressed = true;
                detaching = false;
                pressDip = GetCurrentCursorDip();
                _pomoDockBtn.CaptureMouse();
            };
            _pomoDockBtn.MouseMove += delegate (object s, MouseEventArgs e)
            {
                if (!pressed) return;
                Point cur = GetCurrentCursorDip();
                if (!detaching && (cur - pressDip).Length >= 18.0)
                {
                    detaching = true;
                    _tip.Hide();
                }
                if (detaching)
                    EnsurePomodoroWidget().DetachAndMoveTo(cur);
            };
            _pomoDockBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                bool wasPressed = pressed;
                bool wasDetaching = detaching;
                pressed = false;
                detaching = false;
                _pomoDockBtn.ReleaseMouseCapture();
                if (!wasPressed) return;
                _tip.Hide();
                if (wasDetaching)
                {
                    EnsurePomodoroWidget().FinishDetachedDrag();
                    ApplyVisualStyle();
                    PositionBar();
                }
                else
                {
                    EnsurePomodoroWidget().ToggleStartPause();
                }
            };
            _pomoDockBtn.LostMouseCapture += delegate
            {
                if (detaching) EnsurePomodoroWidget().FinishDetachedDrag();
                pressed = false;
                detaching = false;
            };
            _pomoDockBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _tip.Hide();
                PomodoroWidgetWindow pm = EnsurePomodoroWidget();
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, pm.IsRunning ? "⏸ 暂停倒计时" : "▶ 开始倒计时", delegate { pm.ToggleStartPause(); });
                ModernUi.AddMenuItem(menu, "↺ 重置倒计时", delegate { pm.ResetCurrentPhase(); });
                ModernUi.AddMenuItem(menu, "⏭ 切换 专注 / 短休 / 长休", delegate { pm.CycleNextPhase(false); });
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                ModernUi.AddMenuItem(menu, "经典节奏（25 / 5 分钟）", delegate { pm.ApplyPreset(25, 5, 15); });
                ModernUi.AddMenuItem(menu, "深度专注（45 / 10 分钟）", delegate { pm.ApplyPreset(45, 10, 20); });
                ModernUi.AddMenuItem(menu, "轻快番茄（15 / 3 分钟）", delegate { pm.ApplyPreset(15, 3, 10); });
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                ModernUi.AddMenuItem(menu, "↗ 拖出到桌面悬浮卡片", delegate
                {
                    _cfg.PomodoroDocked = false;
                    _cfg.Save();
                    ApplyVisualStyle();
                    SyncDesktopWidgets();
                    PositionBar();
                });
                ModernUi.AddMenuItem(menu, "隐藏番茄时钟", delegate
                {
                    _cfg.ShowPomodoroWidget = false;
                    _cfg.Save();
                    OnSettingsChanged();
                });
                OpenBarContextMenu(menu, _pomoDockBtn);
            };
        }

        private SettingsPopup EnsureSettings()
        {
            if (_settingsPopup == null)
                _settingsPopup = new SettingsPopup(_cfg, OnSettingsChanged, delegate { Close(); },
                    delegate { EnsureMusicVisualizer().ShowDemoPreview(); },
                    delegate { EnsureZoneManager().StartInteractiveDrawMode(); });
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
                        bool barHidden = !_cfg.OrbMode && (_targetHideProgress > 0.5 || _hideProgress > 0.35 || _userHidden);
                        PopupAnchor startAnchor = barHidden ? BuildScreenEdgeStartAnchor() : BuildPopupAnchor(_startBtn);
                        EnsureStartMenu().OpenNear(_items, startAnchor);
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
                    delegate (string p) { return AppConfig.ContainsPath(_cfg.PinnedPaths, p); },
                    delegate (List<string> orderedPaths)
                    {
                        if (orderedPaths == null || orderedPaths.Count == 0) return;
                        List<string> next = new List<string>();
                        for (int i = 0; i < orderedPaths.Count; i++)
                        {
                            string p = orderedPaths[i];
                            if (AppConfig.ContainsPath(_cfg.PinnedPaths, p) && !AppConfig.ContainsPath(next, p))
                                next.Add(p);
                        }
                        for (int i = 0; i < _cfg.PinnedPaths.Count; i++)
                        {
                            if (!AppConfig.ContainsPath(next, _cfg.PinnedPaths[i]))
                                next.Add(_cfg.PinnedPaths[i]);
                        }
                        _cfg.PinnedPaths = next;
                        _cfg.Save();
                        RefreshWindows(true);
                    });
            }
            return _startMenuPopup;
        }

        private RadialWheelPopup EnsureRadialWheel()
        {
            if (_radialWheel == null)
            {
                _radialWheel = new RadialWheelPopup(_cfg);
                _radialWheel.WheelClosed += delegate { if (_ctrlMonitor != null) _ctrlMonitor.NotifyWheelClosed(); };
            }
            return _radialWheel;
        }

        private GlassAltTabWindow EnsureGlassAltTab()
        {
            if (_glassAltTab == null)
            {
                _glassAltTab = new GlassAltTabWindow(_cfg, delegate
                {
                    if (_ctrlMonitor != null) _ctrlMonitor.NotifyAltTabClosed();
                });
            }
            return _glassAltTab;
        }

        private void OnAltTabStep(int delta)
        {
            if (_fullscreenHidden || !_cfg.UseGlassAltTab) return;
            GlassAltTabWindow sw = EnsureGlassAltTab();
            if (sw.IsOpen)
            {
                if (delta >= 1001 && delta <= 1009)
                {
                    sw.SelectAndCommitIndex(delta - 1001);
                    return;
                }
                if (delta == 2000)
                {
                    sw.CloseCurrentWindow();
                    return;
                }
                sw.StepSelection(delta);
                return;
            }
            if (delta >= 1000) return;

            CloseAllPopups();
            if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.CancelAndClose();
            _tip.Hide();

            IntPtr fg = Native.GetForegroundWindow();
            List<WindowEntry> wins = EnumerateTaskbarWindows(fg);
            if (wins.Count == 0)
            {
                if (_ctrlMonitor != null) _ctrlMonitor.NotifyAltTabClosed();
                return;
            }

            List<AltTabWindowItem> items = new List<AltTabWindowItem>(wins.Count);
            for (int i = 0; i < wins.Count; i++)
            {
                WindowEntry w = wins[i];
                string appName = !string.IsNullOrEmpty(w.ExePath)
                    ? System.IO.Path.GetFileNameWithoutExtension(w.ExePath)
                    : w.Title;
                string iconKey = !string.IsNullOrEmpty(w.ExePath)
                    ? w.ExePath.ToLowerInvariant()
                    : ("hwnd:" + w.Hwnd.ToInt64().ToString());
                items.Add(new AltTabWindowItem
                {
                    Hwnd = w.Hwnd,
                    Title = w.Title,
                    AppName = appName,
                    ExePath = w.ExePath,
                    Icon = HighResIconCache.GetIcon(iconKey, w.ExePath, w.Hwnd, true),
                    IsMinimized = Native.IsIconic(w.Hwnd)
                });
            }

            sw.OpenWithWindows(items, delta);
        }

        private void OnAltTabCommit()
        {
            if (_glassAltTab != null && _glassAltTab.IsOpen)
                _glassAltTab.CommitAndClose();
        }

        private void OnAltTabCancel()
        {
            if (_glassAltTab != null && _glassAltTab.IsOpen)
                _glassAltTab.CancelAndClose();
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

        private void OpenBarContextMenu(ContextMenu menu, UIElement target)
        {
            _openBarContextMenus++;
            _lastMouseSeen = DateTime.Now;
            if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
            menu.Closed += delegate
            {
                if (_openBarContextMenus > 0) _openBarContextMenus--;
                _lastMouseSeen = DateTime.Now;
            };
            if (target != null)
            {
                menu.PlacementTarget = target;
                menu.Placement = IsVertical
                    ? (_cfg.AnchorMode == BarAnchorMode.LeftCenter ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left)
                    : (IsBarInTopHalf() ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.Top);
            }
            else
            {
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
            }
            Native.SetForegroundWindow(_hwnd);
            menu.IsOpen = true;
        }

        private bool IsAnyPopupOpen(bool includePreview)
        {
            if (_itemMenuOpen || _openBarContextMenus > 0) return true;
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
                ShortcutHelper.TrimCache();
                DesktopStackPopup.TrimSessionCache();
                if (fullGen2)
                {
                    WallpaperBackdrop.ReleaseIdleBuffers();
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
                if (_glassAltTab != null && !_glassAltTab.IsOpen && !_glassAltTab.IsVisible) { _glassAltTab.Close(); _glassAltTab = null; released = true; }
                if (_hoverOverlay != null && !_hoverOverlayVisible) { _hoverOverlay.Close(); _hoverOverlay = null; released = true; }
                if (_dragOverlay != null && !_dragOverlayVisible && _draggingItem == null) { _dragOverlay.Close(); _dragOverlay = null; _dragOverlayImg = null; _dragOverlayScale = null; released = true; }
                if (_zoneManager != null) _zoneManager.ReleaseIdleSnapOverlay();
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

            bool fullscreen = Native.IsForegroundFullscreen(_hwnd);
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
            _awaitingBarArrival = false;
            _edgeRevealGraceUntilUtc = DateTime.MinValue;
            UpdateCtrlSuppression();
            CloseAllPopups();
            if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.CancelAndClose();
            if (_glassAltTab != null && _glassAltTab.IsOpen) _glassAltTab.CancelAndClose();
            if (_previewDwellTimer != null) _previewDwellTimer.Stop();
            HideHoverOverlay();
            HideDragOverlay();
            StopDragEscWatcher();
            if (_musicViz != null) _musicViz.ForceHideImmediate();
            if (_weatherWidget != null) _weatherWidget.ForceHideImmediate();
            if (_pomodoroWidget != null) _pomodoroWidget.ForceHideImmediate();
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
            SyncDesktopWidgets();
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

        private PopupAnchor BuildScreenEdgeStartAnchor()
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            DockEdge edge = GetCurrentDockEdge();
            double visLeft = GetVisibleWindowLeftDip();
            double visTop = GetVisibleWindowTopDip();
            double startX = Math.Max(40.0, Math.Min(scrW - 40.0, visLeft + FrostedGlassHost.ShadowPad + 28.0));
            double startY = Math.Max(40.0, Math.Min(scrH - 40.0, visTop + _glass.Margin.Top + 28.0));

            if (edge == DockEdge.Left)
            {
                return new PopupAnchor
                {
                    Edge = DockEdge.Left,
                    AnchorCenterX = 12.0,
                    AnchorCenterY = startY,
                    BarVisualLeft = 0.0,
                    BarVisualRight = 10.0,
                    BarVisualTop = 0.0,
                    BarVisualBottom = scrH,
                    BarOuterLeft = 0.0,
                    BarOuterWidth = 10.0
                };
            }
            if (edge == DockEdge.Right)
            {
                return new PopupAnchor
                {
                    Edge = DockEdge.Right,
                    AnchorCenterX = scrW - 12.0,
                    AnchorCenterY = startY,
                    BarVisualLeft = scrW - 10.0,
                    BarVisualRight = scrW,
                    BarVisualTop = 0.0,
                    BarVisualBottom = scrH,
                    BarOuterLeft = scrW - 10.0,
                    BarOuterWidth = 10.0
                };
            }
            if (edge == DockEdge.Top)
            {
                return new PopupAnchor
                {
                    Edge = DockEdge.Top,
                    AnchorCenterX = startX,
                    AnchorCenterY = 12.0,
                    BarVisualLeft = visLeft + FrostedGlassHost.ShadowPad,
                    BarVisualRight = visLeft + ActualWidth - FrostedGlassHost.ShadowPad,
                    BarVisualTop = 0.0,
                    BarVisualBottom = 10.0,
                    BarOuterLeft = visLeft,
                    BarOuterWidth = ActualWidth
                };
            }
            return new PopupAnchor
            {
                Edge = DockEdge.Bottom,
                AnchorCenterX = startX,
                AnchorCenterY = scrH - 12.0,
                BarVisualLeft = visLeft + FrostedGlassHost.ShadowPad,
                BarVisualRight = visLeft + ActualWidth - FrostedGlassHost.ShadowPad,
                BarVisualTop = scrH - 10.0,
                BarVisualBottom = scrH,
                BarOuterLeft = visLeft,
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
            Native.EnableWindowFileDrop(_hwnd, this);
        }

        private IntPtr WndProcHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_MOUSEACTIVATE)
            {
                handled = true;
                return new IntPtr(Native.MA_NOACTIVATE);
            }
            if (msg == Native.WM_DROPFILES)
            {
                string[] dropped = Native.ExtractDropFiles(wParam);
                if (dropped != null && dropped.Length > 0)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { PinDroppedPaths(dropped); }));
                }
                handled = true;
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            InitTrayIcon();
            InstallHooks();
            DesktopZoneFileOps.OnEntryMoved = OnDesktopZoneEntryMoved;
            Native.InProcessDropRouter = HandleInProcessDropAtCursor;
            RelocateMissingPinnedPaths();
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
                delegate { OpenRadialWheel(_cfg.RadialTrigger == RadialTriggerMode.DoubleTapCtrl); },
                delegate { if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.ExecuteAndClose(); },
                delegate { if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.CancelAndClose(); },
                delegate { if (_radialWheel != null && _radialWheel.IsOpen) _radialWheel.StepPage(1); },
                delegate { ToggleStartMenu(); },
                OnAltTabStep,
                OnAltTabCommit,
                OnAltTabCancel);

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
            // Compact startup temporary allocations & release idle wallpaper decode buffer once settled
            RunAfterMs(6000, delegate { ReleaseHiddenPopups(); TrimMemory(true); });
            // Note: other popups are intentionally NOT pre-built; keeping
            // their UI trees alive costs more memory than the one-time
            // construction saves. They are released after closing instead.
            UpdateFullscreenMode(true);
            EnsureZoneManager().Initialize();
            SyncDesktopWidgets();

            _slowTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _slowTimer.Tick += delegate
            {
                if (_userHidden || _fullscreenHidden) return;
                DateTime now = DateTime.Now;
                if (now.Minute != _lastClockMinute)
                {
                    _lastClockMinute = now.Minute;
                    _clockTime.Text = now.ToString("HH:mm");
                    _clockDate.Text = now.ToString("M/d");
                }
                _slowTickCount++;
                // WinEvent hooks already track window changes in real time (<5ms); backup poll every 3s keeps idle CPU/RAM near zero
                if (_slowTickCount % 3 == 0)
                    RefreshWindows(false);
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

            OpenBarContextMenu(menu, _imeBtn);
        }

        private void RefreshSystemStatus()
        {
            CoreAudioHelper.GetVolumeAndMute(out _cachedVol, out _cachedMuted);
            DateTime utcNow = DateTime.UtcNow;
            if (utcNow >= _nextNetRecyclePollUtc)
            {
                _nextNetRecyclePollUtc = utcNow.AddSeconds(6.0);
                _cachedNet = WifiHelper.GetStatus();
                _cachedRecycleCount = Native.GetRecycleBinItemCount();
            }
            bool deskHidden = !Native.AreDesktopIconsVisible();
            bool zonesHidden = (_zoneManager != null && _zoneManager.IsVisualHidden);

            int volBucket = (_cachedMuted || _cachedVol == 0) ? 0 : (_cachedVol < 50 ? 1 : 2);
            int sigBucket = !_cachedNet.IsConnected ? 0 : (_cachedNet.SignalPercent >= 65 ? 2 : (_cachedNet.SignalPercent >= 30 ? 1 : 0));
            bool hasTrash = (_cachedRecycleCount > 0);
            string sig = string.Format("{0}|{1}|{2}|{3}|{4}|{5}", volBucket, sigBucket, deskHidden, zonesHidden, hasTrash, _cfg.IsLightTheme);
            if (sig != _lastSysIconSignature)
            {
                _lastSysIconSignature = sig;
                RedrawSystemIcons();
            }
            if (_cfg.ShowMusicVisualizer || _musicViz != null)
                EnsureMusicVisualizer().PollMusicState(_fullscreenHidden);
        }

        private bool _isShuttingDown = false;
        private bool _pinnedPathsDirtyOnShutdown = false;

        private void OnClosing(object sender, System.ComponentModel.CancelEventArgs e)
        {
            _isShuttingDown = true;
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
                if (_slowTimer != null) _slowTimer.Stop();
                if (_imeTimer != null) _imeTimer.Stop();
                if (_autoHidePoll != null) _autoHidePoll.Stop();
                if (_volChimeTimer != null) _volChimeTimer.Stop();
                if (_previewDwellTimer != null) _previewDwellTimer.Stop();
                if (_tipDwellTimer != null) _tipDwellTimer.Stop();
                if (_saveIconSizeTimer != null) _saveIconSizeTimer.Stop();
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
                if (_glassAltTab != null) { _glassAltTab.Close(); _glassAltTab = null; }
                if (_orbWindow != null) { _orbWindow.Close(); _orbWindow = null; }
                if (_hoverOverlay != null) { _hoverOverlay.Close(); _hoverOverlay = null; _hoverOverlayVisible = false; }
                if (_dragOverlay != null) { _dragOverlay.Close(); _dragOverlay = null; _dragOverlayVisible = false; _dragOverlayImg = null; _dragOverlayScale = null; }
                if (_musicViz != null) { _musicViz.Close(); _musicViz = null; }
                if (_weatherWidget != null) { _weatherWidget.Close(); _weatherWidget = null; }
                if (_pomodoroWidget != null) { _pomodoroWidget.Close(); _pomodoroWidget = null; }
                // Dispose DesktopZoneManager BEFORE clearing OnEntryMoved so zoned files return
                // cleanly to Desktop and PinnedPaths sync back to Desktop paths in one save!
                if (_zoneManager != null) { _zoneManager.Dispose(); _zoneManager = null; }
                DesktopZoneFileOps.OnEntryMoved = null;
                Native.InProcessDropRouter = null;
                if (_pinnedPathsDirtyOnShutdown) { _pinnedPathsDirtyOnShutdown = false; _cfg.Save(); }
                CoreAudioHelper.ResetAudioMeter();
                StopDragEscWatcher();
                if (_tip != null) { _tip.Close(); _tip = null; }
            }
            catch { }
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            _isShuttingDown = true;
            Native.SetNativeTaskbarVisible(true);
            try
            {
                if (_zoneManager != null) _zoneManager.SuspendAllZonesToDesktop();
                if (_pinnedPathsDirtyOnShutdown) { _pinnedPathsDirtyOnShutdown = false; _cfg.Save(); }
            }
            catch { }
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
                IntPtr hIcon = bmp.GetHicon();
                try
                {
                    using (System.Drawing.Icon tmp = System.Drawing.Icon.FromHandle(hIcon))
                        return (System.Drawing.Icon)tmp.Clone();
                }
                finally { Native.DestroyIcon(hIcon); }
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
            {
                if (Interlocked.Exchange(ref _pendingFgCheck, 1) == 0)
                {
                    Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate
                    {
                        Interlocked.Exchange(ref _pendingFgCheck, 0);
                        UpdateFullscreenMode(true);
                        if ((_zoneManager != null && _cfg.EnableDesktopZones)
                            || (_weatherWidget != null && _weatherWidget.IsVisible)
                            || (_pomodoroWidget != null && _pomodoroWidget.IsVisible))
                        {
                            IntPtr fgNow = Native.GetForegroundWindow();
                            if (fgNow != IntPtr.Zero)
                            {
                                StringBuilder clsSb = new StringBuilder(64);
                                Native.GetClassName(fgNow, clsSb, clsSb.Capacity);
                                string fgCls = clsSb.ToString();
                                if (string.Equals(fgCls, "Progman", StringComparison.OrdinalIgnoreCase) ||
                                    string.Equals(fgCls, "WorkerW", StringComparison.OrdinalIgnoreCase))
                                {
                                    EnsureDesktopOverlaysVisible();
                                }
                            }
                        }
                    }));
                }
            }
            if ((DateTime.Now - _lastWinRefresh).TotalMilliseconds < 120) return;
            _lastWinRefresh = DateTime.Now;
            if (Interlocked.Exchange(ref _pendingWinRefresh, 1) == 0)
            {
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    Interlocked.Exchange(ref _pendingWinRefresh, 0);
                    RefreshWindows(false);
                }));
            }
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

        private void SyncPinnedOrderFromItems()
        {
            List<string> next = new List<string>();
            for (int i = 0; i < _items.Count; i++)
            {
                DockItemView it = _items[i];
                if (it.IsPinned && !string.IsNullOrEmpty(it.ExePath) && !AppConfig.ContainsPath(next, it.ExePath))
                    next.Add(it.ExePath);
            }
            for (int i = 0; i < _cfg.PinnedPaths.Count; i++)
            {
                if (!AppConfig.ContainsPath(next, _cfg.PinnedPaths[i]))
                    next.Add(_cfg.PinnedPaths[i]);
            }
            _cfg.PinnedPaths = next;
            _cfg.Save();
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

        private string _lastStructuralSettingsSig = null;
        private bool? _lastFastThemeLight = null;
        private int _lastFastCornerRadius = -1;
        private bool _barLensRefreshPending = false;
        private int _lastRebuiltIconSize = -1;
        private bool _lastRebuiltVert = false;

        private string BuildStructuralSettingsSig()
        {
            return string.Concat(
                _cfg.IconSize, "|", _cfg.BarWidthPercent, "|", _cfg.BottomMargin, "|",
                (int)_cfg.AnchorMode, "|",
                _cfg.ShowCatPet ? '1' : '0', _cfg.ShowDesktopStack ? '1' : '0', _cfg.ShowDesktopToggle ? '1' : '0',
                _cfg.ShowSystemFolders ? '1' : '0', _cfg.ShowTrayButton ? '1' : '0', _cfg.ShowImeIndicator ? '1' : '0',
                _cfg.ShowSystemControls ? '1' : '0', _cfg.ShowWeatherWidget ? '1' : '0', _cfg.WeatherDocked ? '1' : '0',
                _cfg.ShowPomodoroWidget ? '1' : '0', _cfg.PomodoroDocked ? '1' : '0', _cfg.ShowClock ? '1' : '0',
                _cfg.ShowOrbButton ? '1' : '0', _cfg.ShowSettingsButton ? '1' : '0', _cfg.OrbMode ? '1' : '0',
                "|", _cfg.OrbScalePercent, "|", (int)_cfg.OrbShape, "|",
                _cfg.EnableDesktopZones ? '1' : '0', _cfg.ShowMusicVisualizer ? '1' : '0',
                _cfg.HideInFullscreen ? '1' : '0', _cfg.DynamicIsland ? '1' : '0', "|", (int)_cfg.AutoHide);
        }

        private void ApplyLiveColorOnlyFastPath()
        {
            bool light = _cfg.IsLightTheme;
            bool lightChanged = (_lastFastThemeLight == null || _lastFastThemeLight.Value != light);
            bool radiusChanged = (_lastFastCornerRadius != _cfg.CornerRadius);
            _lastFastThemeLight = light;
            _lastFastCornerRadius = _cfg.CornerRadius;

            _glass.ApplyAppearance(_cfg, -1, 1.0);
            if (radiusChanged) _glass.UpdateClipGeometry();
            if (lightChanged)
            {
                Brush divBrush = light
                    ? new SolidColorBrush(Color.FromArgb(40, 0, 0, 0))
                    : new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
                divBrush.Freeze();
                _divLeft.Background = divBrush;
                _divMid.Background = divBrush;
                _divRight.Background = divBrush;
                if (_pinnedRunDivider != null)
                {
                    Brush pDiv = light
                        ? new SolidColorBrush(Color.FromArgb(62, 0, 0, 0))
                        : new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
                    pDiv.Freeze();
                    _pinnedRunDivider.Background = pDiv;
                }

                Brush mainTxt = light ? _barMainTextLight : _barMainTextDark;
                Brush subTxt = light
                    ? new SolidColorBrush(Color.FromArgb(175, 55, 64, 76))
                    : new SolidColorBrush(Color.FromArgb(170, 195, 206, 220));
                subTxt.Freeze();
                _clockTime.Foreground = mainTxt;
                _clockDate.Foreground = subTxt;
                _weatherDockTemp.Foreground = mainTxt;
                _weatherDockCond.Foreground = subTxt;
                _pomoDockPhase.Foreground = subTxt;
                if (_pomodoroWidget != null)
                    UpdatePomodoroDockPill(_pomodoroWidget.CurrentPhase, _pomodoroWidget.IsRunning, _pomodoroWidget.RemainingSeconds);
                else
                    _pomoDockTime.Foreground = mainTxt;

                UpdateDesktopPillIdleBrush();
                _lastSysIconSignature = null;
                RedrawSystemIcons();
                UpdateImeVisual();

                for (int i = 0; i < _items.Count; i++)
                {
                    _items[i].HoverBg.Background = light ? Brushes.Black : Brushes.White;
                    UpdateItemIndicator(_items[i]);
                }
            }

            if ((lightChanged || radiusChanged) && !_barLensRefreshPending)
            {
                _barLensRefreshPending = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                {
                    _barLensRefreshPending = false;
                    if (IsVisible) _glass.UpdateBackdropPosition(Left, Top);
                }));
            }

            if (_orbWindow != null && _orbWindow.IsVisible) _orbWindow.ApplyAppearance();
            if (_musicViz != null && _musicViz.IsVisible) _musicViz.ApplyVisualStyle();
            if (_weatherWidget != null && _weatherWidget.IsVisible) _weatherWidget.ApplyVisualStyle();
            if (_pomodoroWidget != null && _pomodoroWidget.IsVisible) _pomodoroWidget.ApplyVisualStyle();
            if (_zoneManager != null) _zoneManager.SyncAppearanceFast();
        }

        private void OnSettingsChanged()
        {
            string structSig = BuildStructuralSettingsSig();
            if (structSig == _lastStructuralSettingsSig)
            {
                // Pure Theme / Opacity / Blur / CornerRadius live tweak -> sub-1ms GPU-only update across Dock + Desktop Zones + Widgets!
                ApplyLiveColorOnlyFastPath();
                return;
            }
            _lastStructuralSettingsSig = structSig;
            _lastFastThemeLight = _cfg.IsLightTheme;
            _lastFastCornerRadius = _cfg.CornerRadius;

            if (!_cfg.HideInFullscreen && _fullscreenHidden) ExitFullscreenMode();
            if (!_cfg.DynamicIsland)
            {
                SnapIslandSpring();
                HideHoverOverlay();
            }
            if (_tip != null) _tip.IslandEnabled = _cfg.DynamicIsland;
            ApplyVisualStyle();
            if (_musicViz != null)
            {
                _musicViz.ApplyVisualStyle();
                _musicViz.PollMusicState(_fullscreenHidden);
            }
            UpdateFullscreenMode(true);
            EnsureZoneManager().Initialize();
            SyncDesktopWidgets();
            if (_cfg.IconSize != _lastRebuiltIconSize || IsVertical != _lastRebuiltVert)
            {
                _lastRebuiltIconSize = _cfg.IconSize;
                _lastRebuiltVert = IsVertical;
                RebuildAppItemSizes();
            }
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
            // Compact right-side utility widgets: crisp 30-34px tool buttons and 26-30px system mini buttons
            // so the Dock saves horizontal space for the two-part [Pinned | Running] app areas!
            int toolSlot = Math.Max(29, (int)Math.Round(31.0 * Math.Min(1.24, uiScale)));
            int miniSlot = Math.Max(24, (int)Math.Round(27.0 * Math.Min(1.22, uiScale)));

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
                    _glass.InnerPadding = new Thickness(9, 5, 8, 5);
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
            Thickness compactBtnMargin = vert ? new Thickness(0, 0.5, 0, 0.5) : new Thickness(0, 0, 0, 0);
            _stackBtn.Width = vert ? slot : toolSlot;
            _stackBtn.Height = vert ? toolSlot : slot;
            _stackBtn.Margin = compactBtnMargin;
            _cleanDeskBtn.Width = vert ? slot : toolSlot;
            _cleanDeskBtn.Height = vert ? toolSlot : slot;
            _cleanDeskBtn.Margin = compactBtnMargin;
            _zonesToggleBtn.Width = vert ? slot : toolSlot;
            _zonesToggleBtn.Height = vert ? toolSlot : slot;
            _zonesToggleBtn.Margin = compactBtnMargin;
            _thisPcBtn.Width = vert ? slot : toolSlot;
            _thisPcBtn.Height = vert ? toolSlot : slot;
            _thisPcBtn.Margin = compactBtnMargin;
            _recycleBtn.Width = vert ? slot : toolSlot;
            _recycleBtn.Height = vert ? toolSlot : slot;
            _recycleBtn.Margin = compactBtnMargin;
            _trayBtn.Width = vert ? slot : miniSlot;
            _trayBtn.Height = vert ? miniSlot : slot;
            _trayBtn.Margin = compactBtnMargin;
            _imeBtn.Width = vert ? slot : miniSlot;
            _imeBtn.Height = vert ? miniSlot : slot;
            _imeBtn.Margin = compactBtnMargin;
            _wifiBtn.Width = vert ? slot : miniSlot;
            _wifiBtn.Height = vert ? miniSlot : slot;
            _wifiBtn.Margin = compactBtnMargin;
            _volBtn.Width = vert ? slot : miniSlot;
            _volBtn.Height = vert ? miniSlot : slot;
            _volBtn.Margin = compactBtnMargin;
            _orbBtn.Width = vert ? slot : miniSlot;
            _orbBtn.Height = vert ? miniSlot : slot;
            _orbBtn.Margin = compactBtnMargin;
            _gearBtn.Width = vert ? slot : miniSlot;
            _gearBtn.Height = vert ? miniSlot : slot;
            _gearBtn.Margin = compactBtnMargin;
            _clockBtn.Width = vert ? slot : double.NaN;
            _clockBtn.Height = vert ? double.NaN : slot;
            _clockBtn.Margin = vert ? new Thickness(0, 1, 0, 1) : new Thickness(1, 0, 1, 0);
            _clockStack.Margin = vert ? new Thickness(1, 3, 1, 3) : new Thickness(4, 1, 4, 1);

            _weatherDockBtn.Width = vert ? slot : double.NaN;
            _weatherDockBtn.Height = vert ? double.NaN : slot;
            _weatherDockBtn.Margin = vert ? new Thickness(0, 1, 0, 1) : new Thickness(1, 0, 1, 0);
            _weatherDockStack.Margin = vert ? new Thickness(1, 2, 1, 2) : new Thickness(4, 1, 4, 1);

            _pomoDockBtn.Width = vert ? slot : double.NaN;
            _pomoDockBtn.Height = vert ? double.NaN : slot;
            _pomoDockBtn.Margin = vert ? new Thickness(0, 1, 0, 1) : new Thickness(1, 0, 1, 0);
            _pomoDockStack.Margin = vert ? new Thickness(1, 2, 1, 2) : new Thickness(4, 1, 4, 1);

            // Scale every vector icon & badge harmoniously inside its slot (refined compact scale on right utility zone)
            double sysScale = Math.Max(0.75, Math.Min(1.50, _cfg.IconSize / 32.0));
            double rightIconScale = Math.Max(0.76, Math.Min(1.16, (_cfg.IconSize / 32.0) * 0.90));
            if (_startLogoScale != null) { _startLogoScale.ScaleX = sysScale; _startLogoScale.ScaleY = sysScale; }
            if (_stackIconScale != null) { _stackIconScale.ScaleX = rightIconScale * 0.96; _stackIconScale.ScaleY = rightIconScale * 0.96; }
            if (_cleanDeskIconScale != null) { _cleanDeskIconScale.ScaleX = rightIconScale; _cleanDeskIconScale.ScaleY = rightIconScale; }
            if (_zonesToggleIconScale != null) { _zonesToggleIconScale.ScaleX = rightIconScale; _zonesToggleIconScale.ScaleY = rightIconScale; }
            if (_thisPcIconScale != null) { _thisPcIconScale.ScaleX = rightIconScale; _thisPcIconScale.ScaleY = rightIconScale; }
            if (_recycleIconScale != null) { _recycleIconScale.ScaleX = rightIconScale; _recycleIconScale.ScaleY = rightIconScale; }
            if (_trayIconScale != null) { _trayIconScale.ScaleX = rightIconScale; _trayIconScale.ScaleY = rightIconScale; }
            if (_imePillScale != null) { _imePillScale.ScaleX = rightIconScale; _imePillScale.ScaleY = rightIconScale; }
            if (_wifiIconScale != null) { _wifiIconScale.ScaleX = rightIconScale; _wifiIconScale.ScaleY = rightIconScale; }
            if (_volIconScale != null) { _volIconScale.ScaleX = rightIconScale; _volIconScale.ScaleY = rightIconScale; }
            if (_orbIconScale != null) { _orbIconScale.ScaleX = rightIconScale; _orbIconScale.ScaleY = rightIconScale; }
            if (_gearIconScale != null) { _gearIconScale.ScaleX = rightIconScale; _gearIconScale.ScaleY = rightIconScale; }

            double divLen = Math.Round(19.0 * rightIconScale);
            Border[] divs = new Border[] { _divLeft, _divMid, _divRight };
            for (int d = 0; d < divs.Length; d++)
            {
                double gap = (d == 0) ? 5.0 : 3.5;
                if (vert)
                {
                    divs[d].Width = divLen;
                    divs[d].Height = 1;
                    divs[d].Margin = new Thickness(0, gap, 0, gap);
                    divs[d].HorizontalAlignment = HorizontalAlignment.Center;
                }
                else
                {
                    divs[d].Width = 1;
                    divs[d].Height = divLen;
                    divs[d].Margin = new Thickness(gap, 0, gap, 0);
                    divs[d].VerticalAlignment = VerticalAlignment.Center;
                }
            }

            if (_pinnedRunDivider != null)
            {
                double prLen = Math.Round(24.0 * Math.Min(1.32, sysScale));
                if (vert)
                {
                    _pinnedRunDivider.Width = prLen;
                    _pinnedRunDivider.Height = PinnedRunDivThick;
                    _pinnedRunDivider.Margin = new Thickness(0, PinnedRunDivMargin, 0, PinnedRunDivMargin);
                    _pinnedRunDivider.HorizontalAlignment = HorizontalAlignment.Center;
                    _pinnedRunDivider.VerticalAlignment = VerticalAlignment.Center;
                }
                else
                {
                    _pinnedRunDivider.Width = PinnedRunDivThick;
                    _pinnedRunDivider.Height = prLen;
                    _pinnedRunDivider.Margin = new Thickness(PinnedRunDivMargin, 0, PinnedRunDivMargin, 0);
                    _pinnedRunDivider.HorizontalAlignment = HorizontalAlignment.Center;
                    _pinnedRunDivider.VerticalAlignment = VerticalAlignment.Center;
                }
            }

            if (vert)
            {
                _desktopBtn.Width = slot;
                _desktopBtn.Height = 10;
                _desktopBtn.Margin = new Thickness(0, 2, 0, 0);
                _desktopPill.Width = Math.Round(19.0 * rightIconScale);
                _desktopPill.Height = 3.0;
            }
            else
            {
                _desktopBtn.Width = 9;
                _desktopBtn.Height = double.NaN;
                _desktopBtn.Margin = new Thickness(1, 0, 0, 0);
                _desktopPill.Width = 3.0;
                _desktopPill.Height = Math.Round(19.0 * rightIconScale);
            }

            double clockScale = vert ? Math.Max(0.76, Math.Min(1.12, _cfg.IconSize / 34.0)) : Math.Max(0.80, Math.Min(1.20, _cfg.IconSize / 32.0));
            _clockTime.FontSize = Math.Round(11.8 * clockScale, 1);
            _clockDate.FontSize = Math.Round(9.3 * clockScale, 1);
            _weatherDockTemp.FontSize = Math.Round(11.2 * clockScale, 1);
            _weatherDockCond.FontSize = Math.Round(8.8 * clockScale, 1);
            _pomoDockTime.FontSize = Math.Round(11.2 * clockScale, 1);
            _pomoDockPhase.FontSize = Math.Round(8.8 * clockScale, 1);

            _stackBtn.Visibility = _cfg.ShowDesktopStack ? Visibility.Visible : Visibility.Collapsed;
            _cleanDeskBtn.Visibility = _cfg.ShowDesktopToggle ? Visibility.Visible : Visibility.Collapsed;
            _zonesToggleBtn.Visibility = _cfg.EnableDesktopZones ? Visibility.Visible : Visibility.Collapsed;
            _thisPcBtn.Visibility = _cfg.ShowSystemFolders ? Visibility.Visible : Visibility.Collapsed;
            _recycleBtn.Visibility = _cfg.ShowSystemFolders ? Visibility.Visible : Visibility.Collapsed;
            _divMid.Visibility = (_cfg.ShowDesktopStack || _cfg.ShowDesktopToggle || _cfg.EnableDesktopZones || _cfg.ShowSystemFolders) ? Visibility.Visible : Visibility.Collapsed;

            _trayBtn.Visibility = _cfg.ShowTrayButton ? Visibility.Visible : Visibility.Collapsed;
            _imeBtn.Visibility = _cfg.ShowImeIndicator ? Visibility.Visible : Visibility.Collapsed;
            _wifiBtn.Visibility = _cfg.ShowSystemControls ? Visibility.Visible : Visibility.Collapsed;
            _volBtn.Visibility = _cfg.ShowSystemControls ? Visibility.Visible : Visibility.Collapsed;
            _weatherDockBtn.Visibility = (_cfg.ShowWeatherWidget && _cfg.WeatherDocked) ? Visibility.Visible : Visibility.Collapsed;
            _pomoDockBtn.Visibility = (_cfg.ShowPomodoroWidget && _cfg.PomodoroDocked) ? Visibility.Visible : Visibility.Collapsed;
            _clockBtn.Visibility = _cfg.ShowClock ? Visibility.Visible : Visibility.Collapsed;
            _orbBtn.Visibility = _cfg.ShowOrbButton ? Visibility.Visible : Visibility.Collapsed;
            _gearBtn.Visibility = _cfg.ShowSettingsButton ? Visibility.Visible : Visibility.Collapsed;
            _divRight.Visibility = (_cfg.ShowTrayButton || _cfg.ShowImeIndicator || _cfg.ShowSystemControls || (_cfg.ShowWeatherWidget && _cfg.WeatherDocked) || (_cfg.ShowPomodoroWidget && _cfg.PomodoroDocked) || _cfg.ShowClock || _cfg.ShowOrbButton || _cfg.ShowSettingsButton) ? Visibility.Visible : Visibility.Collapsed;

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
            if (_pinnedRunDivider != null)
            {
                _pinnedRunDivider.Background = light
                    ? new SolidColorBrush(Color.FromArgb(62, 0, 0, 0))
                    : new SolidColorBrush(Color.FromArgb(70, 255, 255, 255));
            }

            Brush mainTxt = light
                ? new SolidColorBrush(Color.FromArgb(242, 22, 26, 32))
                : new SolidColorBrush(Color.FromArgb(246, 245, 248, 254));
            Brush subTxt = light
                ? new SolidColorBrush(Color.FromArgb(175, 55, 64, 76))
                : new SolidColorBrush(Color.FromArgb(170, 195, 206, 220));
            _clockTime.Foreground = mainTxt;
            _clockDate.Foreground = subTxt;
            _weatherDockTemp.Foreground = mainTxt;
            _weatherDockCond.Foreground = subTxt;
            _pomoDockPhase.Foreground = subTxt;
            if (_pomodoroWidget != null)
                UpdatePomodoroDockPill(_pomodoroWidget.CurrentPhase, _pomodoroWidget.IsRunning, _pomodoroWidget.RemainingSeconds);
            else
                _pomoDockTime.Foreground = mainTxt;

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
            _lastStructuralSettingsSig = BuildStructuralSettingsSig();
            _lastFastThemeLight = _cfg.IsLightTheme;
            _lastFastCornerRadius = _cfg.CornerRadius;
        }

        private void UpdateDesktopPillIdleBrush()
        {
            _desktopPill.Background = _cfg.IsLightTheme
                ? new SolidColorBrush(Color.FromArgb(65, 30, 38, 48))
                : new SolidColorBrush(Color.FromArgb(68, 255, 255, 255));
        }

        private Brush GetHoverBrush(double opacity)
        {
            // Keep all Dock icons frameless over the Liquid Glass surface (no dark rectangular box!)
            return Brushes.Transparent;
        }

        private void OnBarSizeChanged(object sender, SizeChangedEventArgs e)
        {
            PositionBar();

            bool significant = Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1.5
                            || Math.Abs(e.NewSize.Height - e.PreviousSize.Height) > 1.5;
            if (significant && _cfg.DynamicIsland && IsVisible && !_isDraggingBar && _resizeEdge == 0
                && !_fullscreenHidden && !_cfg.OrbMode && e.PreviousSize.Width > 20 && e.PreviousSize.Height > 20
                && e.NewSize.Width > 20 && e.NewSize.Height > 20)
            {
                StartIslandMorph(e.PreviousSize, e.NewSize);
            }
        }

        private void StartIslandMorph(Size previous, Size target)
        {
            if (_glassScale == null) return;
            // Pure-GPU Dynamic Island elastic morph with subtle volume-preserving squash-and-stretch.
            // Window itself stays at SizeToContent without toggling SizeToContent or calling UpdateLayout(),
            // completely eliminating DWM surface thrashing and SizeChanged reentrancy!
            double ratioX = Math.Max(0.84, Math.Min(1.20, previous.Width / target.Width));
            double ratioY = Math.Max(0.86, Math.Min(1.18, previous.Height / target.Height));
            if (Math.Abs(ratioX - 1.0) > Math.Abs(ratioY - 1.0))
                ratioY = Math.Max(0.92, Math.Min(1.08, ratioY * (1.0 + (1.0 - ratioX) * 0.16)));
            else
                ratioX = Math.Max(0.92, Math.Min(1.08, ratioX * (1.0 + (1.0 - ratioY) * 0.16)));

            _islandScaleX = ratioX;
            _islandScaleY = ratioY;
            _islandVelX = 0.0;
            _islandVelY = 0.0;
            _islandSpringActive = true;
            _glassScale.ScaleX = _islandScaleX;
            _glassScale.ScaleY = _islandScaleY;
            if (_glass != null) _glass.TriggerIslandPulse(0.55);
            EnsureRendering();
        }

        private void TriggerIslandTactilePulse()
        {
            if (!_cfg.DynamicIsland || _glassScale == null || _isDraggingBar || _resizeEdge != 0) return;
            _islandVelX += IsVertical ? 0.16 : 0.24;
            _islandVelY += IsVertical ? 0.24 : 0.16;
            _islandSpringActive = true;
            if (_glass != null) _glass.TriggerIslandPulse(0.38);
            EnsureRendering();
        }

        private void SnapIslandSpring()
        {
            _islandSpringActive = false;
            _islandScaleX = 1.0;
            _islandScaleY = 1.0;
            _islandVelX = 0.0;
            _islandVelY = 0.0;
            if (_glassScale != null)
            {
                _glassScale.ScaleX = 1.0;
                _glassScale.ScaleY = 1.0;
            }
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
            if (_musicViz != null) _musicViz.SyncToDockIfAnchored();
        }

        // ==================== WINDOW ENUMERATION ====================

        private void RefreshWindows(bool forceRebuild)
        {
            if (_fullscreenHidden || _draggingItem != null || _dragEnding) return;
            IntPtr fg = Native.GetForegroundWindow();
            List<WindowEntry> running = EnumerateTaskbarWindows(fg);

            List<string> newOrder = new List<string>();
            Dictionary<string, List<WindowEntry>> winMap = new Dictionary<string, List<WindowEntry>>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> exeMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, string> nameMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> pinnedSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> pinnedLnkKeys = new List<string>();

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
                    if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase))
                        pinnedLnkKeys.Add(key);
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

                if (!winMap.ContainsKey(key) && pinnedLnkKeys.Count > 0)
                {
                    string matchedLnk = FindMatchingPinnedLnkKey(w, pinnedLnkKeys, exeMap, nameMap);
                    if (matchedLnk != null) key = matchedLnk;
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

                for (int i = 0; i < newOrder.Count; i++)
                {
                    string key = newOrder[i];
                    List<WindowEntry> wins = winMap[key];
                    IntPtr firstHwnd = wins.Count > 0 ? wins[0].Hwnd : IntPtr.Zero;

                    DockItemView item = CreateDockItemView(key, exeMap[key], nameMap[key], pinnedSet.Contains(key), wins, firstHwnd);
                    int cyc;
                    if (oldCycle.TryGetValue(key, out cyc)) item.CycleIndex = cyc;

                    _items.Add(item);
                }

                SyncAppsPanelChildren();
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

        // ==================== TWO-PART DOCK (固定软件位置 | 运行软件) HELPERS ====================

        private static string FindMatchingPinnedLnkKey(
            WindowEntry w,
            List<string> pinnedLnkKeys,
            Dictionary<string, string> exeMap,
            Dictionary<string, string> nameMap)
        {
            if (w == null || string.IsNullOrEmpty(w.ExePath)) return null;
            string winExe = w.ExePath.Replace('/', '\\');
            string winTitle = w.Title ?? "";

            for (int i = 0; i < pinnedLnkKeys.Count; i++)
            {
                string lnkKey = pinnedLnkKeys[i];
                string lnkPath;
                if (!exeMap.TryGetValue(lnkKey, out lnkPath)) continue;
                ShortcutInfo info = ShortcutHelper.InspectShortcut(lnkPath);
                if (info == null) continue;

                // 1. Custom icon .exe directly matches the running window's .exe (e.g. wrapper .lnk -> launcher.py -> app.exe)
                if (!string.IsNullOrEmpty(info.IconLocationPath) &&
                    info.IconLocationPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(info.IconLocationPath, winExe, StringComparison.OrdinalIgnoreCase))
                {
                    return lnkKey;
                }

                // 2. Shortcut TargetPath matches the running window's .exe
                if (!string.IsNullOrEmpty(info.TargetPath))
                {
                    string normTarget = info.TargetPath.Replace('/', '\\');
                    if (string.Equals(normTarget, winExe, StringComparison.OrdinalIgnoreCase))
                    {
                        if (!ShortcutHelper.IsGenericHostExe(normTarget))
                            return lnkKey;

                        // For generic runtime hosts (pythonw.exe / cmd.exe / node.exe), also verify title matches shortcut name
                        string lnkName;
                        if (nameMap.TryGetValue(lnkKey, out lnkName) && !string.IsNullOrEmpty(lnkName) &&
                            winTitle.IndexOf(lnkName, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            return lnkKey;
                        }
                    }
                }
            }
            return null;
        }

        private int GetPinnedItemCount()
        {
            int count = 0;
            for (int i = 0; i < _items.Count; i++)
            {
                if (_items[i].IsPinned) count++;
                else break;
            }
            return count;
        }

        private void SyncAppsPanelChildren()
        {
            _appsPanel.Children.Clear();
            int pinnedCount = GetPinnedItemCount();
            bool showDiv = pinnedCount > 0 && pinnedCount < _items.Count;
            for (int i = 0; i < _items.Count; i++)
            {
                if (showDiv && i == pinnedCount && _pinnedRunDivider != null)
                    _appsPanel.Children.Add(_pinnedRunDivider);
                _appsPanel.Children.Add(_items[i].Root);
            }
            if (_pinnedRunDivider != null)
                _pinnedRunDivider.Visibility = showDiv ? Visibility.Visible : Visibility.Collapsed;
        }

        private double GetItemPrimaryOffset(int index, double slotPitch)
        {
            int pinnedCount = GetPinnedItemCount();
            double extra = (pinnedCount > 0 && pinnedCount < _items.Count && index >= pinnedCount) ? PinnedRunDivSpan : 0.0;
            return index * slotPitch + extra;
        }

        private int HitTestItemIndexByPrimaryCoord(double primaryCoord, double slotPitch)
        {
            if (_items.Count == 0 || primaryCoord < 0) return -1;
            int pinnedCount = GetPinnedItemCount();
            bool hasDiv = pinnedCount > 0 && pinnedCount < _items.Count;
            if (!hasDiv)
            {
                int idx = (int)(primaryCoord / slotPitch);
                return (idx >= 0 && idx < _items.Count) ? idx : -1;
            }
            double divStart = pinnedCount * slotPitch;
            if (primaryCoord < divStart)
            {
                int idx = (int)(primaryCoord / slotPitch);
                return (idx >= 0 && idx < pinnedCount) ? idx : -1;
            }
            double divEnd = divStart + PinnedRunDivSpan;
            if (primaryCoord < divEnd) return -1;
            int runIdx = pinnedCount + (int)((primaryCoord - divEnd) / slotPitch);
            return (runIdx >= pinnedCount && runIdx < _items.Count) ? runIdx : -1;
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
            double itemStart = GetItemPrimaryOffset(activeIdx, slotPitch);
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

            int slotW = _cfg.IconSize + 14;
            int slotH = IsVertical ? slotW : (int)Math.Round(_cfg.IconSize * 1.76 + 8.0);
            TranslateTransform shift = new TranslateTransform(0.0, 0.0);
            Grid root = new Grid
            {
                Width = slotW,
                Height = slotH,
                Margin = IsVertical ? new Thickness(0, 2, 0, 2) : new Thickness(2, 0, 2, 0),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                RenderTransform = shift
            };

            Border hoverBg = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = _cfg.IsLightTheme ? Brushes.Black : Brushes.White,
                Opacity = 0.0,
                IsHitTestVisible = false
            };
            root.Children.Add(hoverBg);

            ImageSource iconSrc = HighResIconCache.GetIcon(id, exePath, firstHwnd, true);

            // Full glossy glass-floor reflection directly below each icon (matches reference image!
            // Pre-baked 48x34 gradient bitmap -> ZERO per-frame OpacityMask shader cost!)
            double reflH = Math.Max(14.0, Math.Round(_cfg.IconSize * 0.68));
            Image reflImg = new Image
            {
                Width = _cfg.IconSize,
                Height = reflH,
                Source = HighResIconCache.GetReflection("r:" + id, iconSrc),
                Stretch = Stretch.Fill,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 4 + _cfg.IconSize + 2, 0, 0),
                Opacity = 0.90,
                IsHitTestVisible = false,
                Visibility = IsVertical ? Visibility.Collapsed : Visibility.Visible
            };
            RenderOptions.SetBitmapScalingMode(reflImg, BitmapScalingMode.HighQuality);
            root.Children.Add(reflImg);

            Image img = new Image
            {
                Width = _cfg.IconSize,
                Height = _cfg.IconSize,
                Source = iconSrc,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = IsVertical ? VerticalAlignment.Center : VerticalAlignment.Top,
                Margin = IsVertical ? new Thickness(0) : new Thickness(0, 4, 0, 0),
                Effect = SharedDockIconShadow
            };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);

            ScaleTransform sc = new ScaleTransform(1.0, 1.0);
            RotateTransform rt = new RotateTransform(0.0);
            TranslateTransform tr = new TranslateTransform(0.0, 0.0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(sc);
            tg.Children.Add(rt);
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
            item.Shift = shift;
            item.HoverBg = hoverBg;
            item.IconImage = img;
            item.IconScale = sc;
            item.IconLift = tr;
            item.IconTilt = rt;
            item.ReflectionImage = reflImg;
            item.Indicator = ind;
            item.MultiBadge = multiBadge;
            item.MultiBadgeText = badgeTxt;

            UpdateItemIndicator(item);

            // True drag-to-reorder: captures mouse on stable parent _appsHost so removing/inserting
            // 'root' inside _appsPanel.Children NEVER drops mouse capture mid-drag!
            bool pressed = false;
            bool dragging = false;
            Point pressWinPt = new Point();
            Point pressOffsetInSlot = new Point();
            List<DockItemView> origOrder = null;
            DispatcherTimer holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };

            Func<DockItemView, Point> getSlotCenterWin = delegate (DockItemView target)
            {
                try
                {
                    Point p = target.Root.TranslatePoint(new Point(target.Root.ActualWidth * 0.5, target.Root.ActualHeight * 0.5), this);
                    return new Point(p.X - (target.Shift != null ? target.Shift.X : 0.0), p.Y - (target.Shift != null ? target.Shift.Y : 0.0));
                }
                catch { return new Point(ActualWidth * 0.5, ActualHeight * 0.5); }
            };

            Action beginDrag = delegate
            {
                if (dragging || !pressed || _draggingItem != null || _dragEnding || _isDraggingBar || _resizeEdge != 0) return;
                dragging = true;
                _draggingItem = item;
                holdTimer.Stop();
                _tip.Hide();
                _previewDwellTimer.Stop();
                if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.CloseAnimated();
                HideHoverOverlay();
                for (int k = 0; k < _items.Count; k++)
                {
                    _items[k].CurrentSpread = 0.0;
                    if (_items[k].Shift != null) { _items[k].Shift.X = 0.0; _items[k].Shift.Y = 0.0; }
                }
                origOrder = new List<DockItemView>(_items);

                Point slotCenter = getSlotCenterWin(item);
                pressOffsetInSlot = new Point(pressWinPt.X - slotCenter.X, pressWinPt.Y - slotCenter.Y);
                img.Visibility = Visibility.Hidden;
                if (reflImg != null) reflImg.Visibility = Visibility.Hidden;
                hoverBg.Opacity = 0.14;
                Panel.SetZIndex(root, 100);
                ShowDragOverlay(item, slotCenter);
                EnsureRendering();

                StartDragEscWatcher(delegate
                {
                    if (!dragging) return;
                    dragging = false;
                    pressed = false;
                    _dragEnding = true;
                    _activeDockDragMove = null; _activeDockDragUp = null; _activeDockDragLost = null;
                    _appsHost.ReleaseMouseCapture();
                    if (origOrder != null)
                    {
                        double pitch = _cfg.IconSize + 18.0;
                        Dictionary<DockItemView, int> beforeIdx = new Dictionary<DockItemView, int>();
                        for (int i = 0; i < _items.Count; i++) beforeIdx[_items[i]] = i;
                        _items.Clear();
                        _items.AddRange(origOrder);
                        SyncAppsPanelChildren();
                        _appsPanel.UpdateLayout();
                        for (int i = 0; i < _items.Count; i++)
                        {
                            DockItemView other = _items[i];
                            if (other != item && beforeIdx.ContainsKey(other) && beforeIdx[other] != i)
                                FlipNeighbor(other, (beforeIdx[other] - i) * pitch);
                        }
                    }
                    Point backCenter = getSlotCenterWin(item);
                    AnimateDragOverlayTo(backCenter, delegate { FinishDragVisual(item, root); });
                });
            };

            holdTimer.Tick += delegate
            {
                holdTimer.Stop();
                if (pressed && !dragging) beginDrag();
            };

            Action<MouseEventArgs> onMove = delegate (MouseEventArgs e)
            {
                if (!pressed) return;
                Point curWin = e.GetPosition(this);
                if (!dragging)
                {
                    if ((curWin - pressWinPt).Length >= 6.0) beginDrag();
                    else return;
                }
                if (!dragging) return;

                Point iconCenter = new Point(curWin.X - pressOffsetInSlot.X, curWin.Y - pressOffsetInSlot.Y);
                SetDragOverlayCenter(iconCenter);

                bool vertNow = IsVertical;
                double pitch = _cfg.IconSize + 18.0;
                int curIdx = _items.IndexOf(item);
                if (curIdx < 0) return;

                int targetIdx = curIdx;
                double dragAxis = vertNow ? iconCenter.Y : iconCenter.X;
                for (int i = 0; i < _items.Count; i++)
                {
                    if (i == curIdx) continue;
                    // Keep drag-to-reorder cleanly inside its own zone (Pinned vs Running)
                    if (_items[i].IsPinned != item.IsPinned) continue;
                    Point oc = getSlotCenterWin(_items[i]);
                    double otherAxis = vertNow ? oc.Y : oc.X;
                    if (i < curIdx && dragAxis < otherAxis + pitch * 0.15)
                    {
                        targetIdx = i;
                        break;
                    }
                    if (i > curIdx && dragAxis > otherAxis - pitch * 0.15)
                    {
                        targetIdx = i;
                    }
                }

                if (targetIdx != curIdx)
                {
                    int dir = targetIdx > curIdx ? 1 : -1;
                    _items.RemoveAt(curIdx);
                    _items.Insert(targetIdx, item);
                    int pinnedCount = GetPinnedItemCount();
                    bool hasDiv = pinnedCount > 0 && pinnedCount < _items.Count;
                    int childTargetIdx = targetIdx + ((hasDiv && targetIdx >= pinnedCount) ? 1 : 0);
                    _appsPanel.Children.Remove(root);
                    _appsPanel.Children.Insert(childTargetIdx, root);
                    _appsPanel.UpdateLayout();

                    int start = Math.Min(curIdx, targetIdx);
                    int end = Math.Max(curIdx, targetIdx);
                    for (int i = start; i <= end; i++)
                    {
                        if (_items[i] != item)
                            FlipNeighbor(_items[i], dir * pitch);
                    }
                }
            };

            Action<MouseButtonEventArgs> onUp = delegate (MouseButtonEventArgs e)
            {
                holdTimer.Stop();
                _activeDockDragMove = null; _activeDockDragUp = null; _activeDockDragLost = null;
                if (!pressed) return;
                pressed = false;
                _appsHost.ReleaseMouseCapture();
                e.Handled = true;
                _tip.Hide();

                if (!dragging)
                {
                    TriggerIslandTactilePulse();
                    HandleItemLeftClick(item);
                    return;
                }

                dragging = false;
                _dragEnding = true;
                StopDragEscWatcher();
                Point dropCenter = getSlotCenterWin(item);
                AnimateDragOverlayTo(dropCenter, delegate
                {
                    FinishDragVisual(item, root);
                    SyncPinnedOrderFromItems();
                });
            };

            Action onLost = delegate
            {
                holdTimer.Stop();
                _activeDockDragMove = null; _activeDockDragUp = null; _activeDockDragLost = null;
                if (dragging)
                {
                    dragging = false;
                    pressed = false;
                    StopDragEscWatcher();
                    FinishDragVisual(item, root);
                }
                else
                {
                    pressed = false;
                }
            };

            root.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                if (_draggingItem != null || _dragEnding || _isDraggingBar || _resizeEdge != 0) return;
                pressed = true;
                dragging = false;
                pressWinPt = e.GetPosition(this);
                _activeDockDragMove = onMove;
                _activeDockDragUp = onUp;
                _activeDockDragLost = onLost;
                _appsHost.CaptureMouse();
                holdTimer.Start();
                e.Handled = true;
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
            root.MouseRightButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                HideHoverOverlay();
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
            int slotW = _cfg.IconSize + 14;
            bool vert = IsVertical;
            int slotH = vert ? slotW : (int)Math.Round(_cfg.IconSize * 1.76 + 8.0);
            double reflH = Math.Max(14.0, Math.Round(_cfg.IconSize * 0.68));
            for (int i = 0; i < _items.Count; i++)
            {
                _items[i].Root.Width = slotW;
                _items[i].Root.Height = slotH;
                _items[i].IconImage.Width = _cfg.IconSize;
                _items[i].IconImage.Height = _cfg.IconSize;
                _items[i].IconImage.VerticalAlignment = vert ? VerticalAlignment.Center : VerticalAlignment.Top;
                _items[i].IconImage.Margin = vert ? new Thickness(0) : new Thickness(0, 4, 0, 0);
                if (_items[i].ReflectionImage != null)
                {
                    _items[i].ReflectionImage.Width = _cfg.IconSize;
                    _items[i].ReflectionImage.Height = reflH;
                    _items[i].ReflectionImage.Margin = new Thickness(0, 4 + _cfg.IconSize + 2, 0, 0);
                    _items[i].ReflectionImage.Visibility = vert ? Visibility.Collapsed : Visibility.Visible;
                }
            }
            UpdateLayout();
        }

        private void UpdateItemIndicator(DockItemView item)
        {
            if (item.Indicator == null) return;
            bool light = _cfg.IsLightTheme;
            bool vert = IsVertical;
            if (item.ReflectionImage != null && item != _draggingItem)
                item.ReflectionImage.Visibility = vert ? Visibility.Collapsed : Visibility.Visible;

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

            // Never draw a boxy rectangle around Dock icons — keep the Liquid Glass surface pure!
            item.HoverBg.BorderThickness = new Thickness(0);

            if (!item.IsRunning)
            {
                item.Indicator.Visibility = Visibility.Collapsed;
            }
            else if (item.IsActive)
            {
                item.Indicator.Visibility = Visibility.Visible;
                item.Indicator.Width = vert ? 3.2 : 15;
                item.Indicator.Height = vert ? 15 : 3.2;
                item.Indicator.Background = light ? _indActiveLight : _indActiveDark;
            }
            else
            {
                item.Indicator.Visibility = Visibility.Visible;
                item.Indicator.Width = vert ? 3.2 : 5.5;
                item.Indicator.Height = vert ? 5.5 : 3.2;
                item.Indicator.Background = light ? _indIdleLight : _indIdleDark;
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
                        string.Equals(file, "Widgets.exe", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(file, "ShellHost.exe", StringComparison.OrdinalIgnoreCase) ||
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
            // Safety invariant: if overlay is not visible, no bar icon may ever remain hidden/transparent!
            if (!_hoverOverlayVisible && _items != null)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i] != _draggingItem && _items[i].IconImage != null && _items[i].IconImage.Opacity < 0.99)
                        _items[i].IconImage.Opacity = 1.0;
                }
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
            double lerpGlide = 1.0 - Math.Exp(-15.0 * dt);

            // Smoothly decay cursor glide velocity for directional traveling wave propagation
            _pointerVelApps *= Math.Exp(-11.0 * dt);
            if (Math.Abs(_pointerVelApps) < 0.15) _pointerVelApps = 0.0;
            else anyActive = true;

            // Smooth inertial Liquid Glass caustic spotlight gliding across the Dock
            _spotCurX = StepExp(_spotCurX, _spotTargetX, lerpGlide, 0.001, ref anyActive);
            _spotCurY = StepExp(_spotCurY, _spotTargetY, lerpGlide, 0.001, ref anyActive);
            _spotCurAlpha = StepExp(_spotCurAlpha, _spotTargetAlpha, lerpGlide, 0.004, ref anyActive);
            if (_glass != null) _glass.SetSpotlight(_spotCurX, _spotCurY, _spotCurAlpha > 0.01, _spotCurAlpha);

            // 1. Directional Traveling Wave (从左往右 / 从右往左滚涌波浪线 + 邻图标微让位 + 零方框零掉帧!)
            bool vert = IsVertical;
            bool topDock = !vert && IsBarInTopHalf();
            double slotPitch = _cfg.IconSize + 18.0;
            // Lead wave slightly ahead of sweep direction so approaching icons rise first like a real rolling wave!
            double leadBias = Math.Max(-slotPitch * 0.48, Math.Min(slotPitch * 0.48, _pointerVelApps * 0.032));
            double waveCenter = _pointerPosInApps + leadBias;
            bool waveActive = _pointerInBar && !_itemMenuOpen && _draggingItem == null && !_dragEnding
                && _pointerPosInApps >= -20 && _cfg.HoverEffect != HoverEffectMode.Off;

            for (int i = 0; i < _items.Count; i++)
            {
                DockItemView item = _items[i];
                double targetScale = 1.0;
                double targetLift = 0.0;
                double targetTilt = 0.0;
                double targetSpread = 0.0;

                if (waveActive)
                {
                    double centerPos = GetItemPrimaryOffset(i, slotPitch) + slotPitch * 0.5;
                    double signedDelta = centerPos - waveCenter; // >0 means right of wave crest, <0 means left
                    double dist = Math.Abs(signedDelta);

                    if (_cfg.HoverEffect == HoverEffectMode.DockWave && _cfg.DynamicIsland)
                    {
                        double radius = slotPitch * 2.55;
                        if (dist < radius)
                        {
                            double u = dist / radius; // 0 at crest, 1 at edge
                            double c = Math.Cos(u * (Math.PI * 0.5));
                            double influence = c * c;
                            targetScale = 1.0 + 0.44 * influence;
                            targetLift = (topDock ? 11.0 : -11.0) * influence;

                            // Natural wave-slope tilt: leading slope & trailing slope lean smoothly with the rolling wave!
                            double slope = Math.Sin(u * Math.PI) * Math.Sign(signedDelta);
                            double velBias = Math.Max(-3.5, Math.Min(3.5, _pointerVelApps * 0.008)) * influence;
                            targetTilt = Math.Max(-6.0, Math.Min(6.0, -slope * 3.8 + velBias));

                            // Subtle liquid wave parting: neighboring icons gently part outward as the crest rolls through!
                            targetSpread = Math.Sin(u * Math.PI) * Math.Sign(signedDelta) * 5.2;
                        }
                    }
                    else if (_cfg.HoverEffect == HoverEffectMode.DockWave)
                    {
                        double radius = slotPitch * 2.1;
                        if (dist < radius)
                        {
                            double u = dist / radius;
                            double c = Math.Cos(u * (Math.PI * 0.5));
                            double influence = c * c;
                            targetScale = 1.0 + 0.24 * influence;
                            targetLift = (topDock ? 4.2 : -4.2) * influence;
                            targetTilt = Math.Max(-4.0, Math.Min(4.0, _pointerVelApps * 0.007)) * influence;
                            targetSpread = Math.Sin(u * Math.PI) * Math.Sign(signedDelta) * 3.0;
                        }
                    }
                    else if (_cfg.HoverEffect == HoverEffectMode.Subtle && i == _hoveredAppIndex)
                    {
                        targetScale = 1.10;
                        targetLift = topDock ? 2.6 : -2.6;
                    }
                }

                // 2nd-order underdamped wave spring -> creates authentic rolling left->right & right->left wave wake!
                if (_cfg.HoverEffect == HoverEffectMode.DockWave)
                {
                    double aScale = 235.0 * (targetScale - item.CurrentScale) - 15.2 * item.ScaleVel;
                    item.ScaleVel += aScale * dt;
                    item.CurrentScale += item.ScaleVel * dt;
                    if (Math.Abs(targetScale - item.CurrentScale) < 0.0015 && Math.Abs(item.ScaleVel) < 0.015)
                    {
                        item.CurrentScale = targetScale;
                        item.ScaleVel = 0.0;
                    }
                    else anyActive = true;
                    if (item.CurrentScale < 0.94) item.CurrentScale = 0.94;

                    double aLift = 235.0 * (targetLift - item.CurrentLift) - 14.8 * item.LiftVel;
                    item.LiftVel += aLift * dt;
                    item.CurrentLift += item.LiftVel * dt;
                    if (Math.Abs(targetLift - item.CurrentLift) < 0.03 && Math.Abs(item.LiftVel) < 0.25)
                    {
                        item.CurrentLift = targetLift;
                        item.LiftVel = 0.0;
                    }
                    else anyActive = true;
                }
                else
                {
                    item.ScaleVel = 0.0;
                    item.LiftVel = 0.0;
                    item.CurrentScale = StepExp(item.CurrentScale, targetScale, lerpHover, 0.002, ref anyActive);
                    item.CurrentLift = StepExp(item.CurrentLift, targetLift, lerpHover, 0.02, ref anyActive);
                }

                item.CurrentTilt = StepExp(item.CurrentTilt, targetTilt, lerpGlide, 0.04, ref anyActive);
                item.CurrentSpread = StepExp(item.CurrentSpread, targetSpread, lerpGlide, 0.04, ref anyActive);

                bool isAtRest = (item.CurrentScale == 1.0 && item.CurrentLift == 0.0 && item.CurrentTilt == 0.0
                    && item.CurrentSpread == 0.0 && item != _draggingItem);
                if (isAtRest && item.IsRestSettled) continue;
                item.IsRestSettled = isAtRest;

                item.IconScale.ScaleX = item.CurrentScale;
                item.IconScale.ScaleY = item.CurrentScale;
                if (item.IconTilt != null) item.IconTilt.Angle = item.CurrentTilt;
                if (vert)
                {
                    double liftMag = Math.Abs(item.CurrentLift);
                    item.IconLift.X = (_cfg.AnchorMode == BarAnchorMode.LeftCenter) ? liftMag : -liftMag;
                    item.IconLift.Y = 0.0;
                    if (_draggingItem == null && !_dragEnding && item.Shift != null)
                        item.Shift.Y = item.CurrentSpread;
                }
                else
                {
                    item.IconLift.X = 0.0;
                    item.IconLift.Y = item.CurrentLift;
                    if (_draggingItem == null && !_dragEnding && item.Shift != null)
                        item.Shift.X = item.CurrentSpread;
                }
                // Pure floating Liquid Glass icons: NO dark/light rectangular box behind icons!
                double hoverBgOp = (item == _draggingItem) ? 0.14 : 0.0;
                if (item.HoverBg.Opacity != hoverBgOp) item.HoverBg.Opacity = hoverBgOp;
            }

            UpdateHoverOverlay(vert);

            // 2. Start / Desktop Stack / Clean Desktop / This PC / Recycle Bin gentle hover scales
            AnimateSlotScale(_startBtn, _startScale, _startHoverBg, lerpHover, ref anyActive);
            AnimateSlotScale(_stackBtn, _stackScale, _stackHoverBg, lerpHover, ref anyActive);
            AnimateSlotScale(_cleanDeskBtn, _cleanDeskScale, _cleanDeskHoverBg, lerpHover, ref anyActive);
            AnimateSlotScale(_zonesToggleBtn, _zonesToggleScale, _zonesToggleHoverBg, lerpHover, ref anyActive);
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

            // 3. Butter-smooth 144fps Auto-Hide glide (spring overshoot in Dynamic Island mode!)
            double prevHide = _hideProgress;
            if (_cfg.DynamicIsland)
            {
                double acc = 155.0 * (_targetHideProgress - _hideProgress) - 16.5 * _hideVel;
                _hideVel += acc * dt;
                _hideProgress += _hideVel * dt;
                if (Math.Abs(_targetHideProgress - _hideProgress) < 0.0015 && Math.Abs(_hideVel) < 0.02)
                {
                    _hideProgress = _targetHideProgress;
                    _hideVel = 0.0;
                }
                else
                {
                    anyActive = true;
                }
                if (_hideProgress < -0.04) _hideProgress = -0.04;
                if (_hideProgress > 1.04) _hideProgress = 1.04;
            }
            else
            {
                _hideVel = 0.0;
                _hideProgress = StepExp(_hideProgress, _targetHideProgress, lerpSlide, 0.002, ref anyActive);
            }

            bool hideMoving = Math.Abs(_hideProgress - prevHide) > 0.0005;
            if (hideMoving)
            {
                _glass.BeginFastMove();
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
            else if (_hideProgress == _targetHideProgress && !_isDraggingBar && _resizeEdge == 0)
            {
                _glass.EndFastMove(Left, Top);
            }

            // 4. Pure-GPU Dynamic Island elastic bar morph (zero Window resize / zero UpdateLayout churn!)
            if (_islandSpringActive && _glassScale != null)
            {
                double ax = 230.0 * (1.0 - _islandScaleX) - 18.5 * _islandVelX;
                double ay = 230.0 * (1.0 - _islandScaleY) - 18.5 * _islandVelY;
                _islandVelX += ax * dt;
                _islandVelY += ay * dt;
                _islandScaleX += _islandVelX * dt;
                _islandScaleY += _islandVelY * dt;

                bool settled = Math.Abs(1.0 - _islandScaleX) < 0.0008 && Math.Abs(_islandVelX) < 0.015
                            && Math.Abs(1.0 - _islandScaleY) < 0.0008 && Math.Abs(_islandVelY) < 0.015;
                if (settled)
                {
                    _islandScaleX = 1.0;
                    _islandScaleY = 1.0;
                    _islandVelX = 0.0;
                    _islandVelY = 0.0;
                    _islandSpringActive = false;
                }
                else
                {
                    anyActive = true;
                }
                _glassScale.ScaleX = _islandScaleX;
                _glassScale.ScaleY = _islandScaleY;
            }

            if (!anyActive) DetachRendering();
        }

        private HoverIconOverlay EnsureHoverOverlay()
        {
            if (_hoverOverlay == null)
                _hoverOverlay = new HoverIconOverlay();
            return _hoverOverlay;
        }

        private void HideHoverOverlay()
        {
            if (_items != null)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].IconImage != null && _items[i].IconImage.Opacity < 0.99)
                        _items[i].IconImage.Opacity = 1.0;
                }
            }
            if (_hoverOverlay != null && _hoverOverlayVisible)
            {
                _hoverOverlay.HideUnusedSlotsFrom(0);
                _hoverOverlay.Hide();
                _hoverOverlayVisible = false;
            }
        }

        private void UpdateHoverOverlay(bool vert)
        {
            bool allowOverlay = _cfg.DynamicIsland && _cfg.HoverEffect == HoverEffectMode.DockWave
                && !_itemMenuOpen && _draggingItem == null && !_dragEnding && !_isDraggingBar && _resizeEdge == 0
                && _hideProgress < 0.05 && !_cfg.OrbMode && !_fullscreenHidden
                && !IsAnyPopupOpen(false);

            bool anyExpanded = false;
            if (allowOverlay)
            {
                for (int i = 0; i < _items.Count; i++)
                {
                    if (_items[i].CurrentScale > 1.015 || Math.Abs(_items[i].CurrentLift) > 0.35)
                    {
                        anyExpanded = true;
                        break;
                    }
                }
            }

            if (!anyExpanded)
            {
                HideHoverOverlay();
                return;
            }

            HoverIconOverlay ov = EnsureHoverOverlay();
            bool leftDock = vert && _cfg.AnchorMode == BarAnchorMode.LeftCenter;
            bool rightDock = vert && _cfg.AnchorMode == BarAnchorMode.RightCenter;
            bool topDock = !vert && IsBarInTopHalf();

            // Expand overlay generously ONLY on the outward direction away from the screen edge
            double padL = rightDock ? 36.0 : (vert ? 8.0 : 12.0);
            double padR = leftDock ? 36.0 : (vert ? 8.0 : 12.0);
            double padT = (!vert && !topDock) ? 36.0 : 8.0;
            double padB = (!vert && topDock) ? 36.0 : 8.0;

            ov.UpdateBounds(Left - padL, Top - padT, ActualWidth + padL + padR, ActualHeight + padT + padB);
            if (!_hoverOverlayVisible)
            {
                ov.Show();
                _hoverOverlayVisible = true;
            }

            int slot = _cfg.IconSize + 14;
            double slotPitch = _cfg.IconSize + 18.0;
            Point origin = vert
                ? (leftDock ? new Point(0.3, 0.5) : new Point(0.7, 0.5))
                : (topDock ? new Point(0.5, 0.3) : new Point(0.5, 0.7));

            // Compute _appsPanel -> Window origin & scroll viewport ONCE per frame (0 per-icon TranslatePoint tree walks!)
            Point panelOrigin;
            double scrollOff = vert ? _appsScroll.VerticalOffset : _appsScroll.HorizontalOffset;
            double viewSpan = vert ? _appsScroll.ActualHeight : _appsScroll.ActualWidth;
            try { panelOrigin = _appsPanel.TranslatePoint(new Point(0, 0), this); }
            catch { HideHoverOverlay(); return; }

            double imgPadCenter = (slot - _cfg.IconSize) / 2.0;

            for (int i = 0; i < _items.Count; i++)
            {
                DockItemView item = _items[i];
                bool showInOverlay = (item.CurrentScale > 1.015 || Math.Abs(item.CurrentLift) > 0.35);
                if (!showInOverlay)
                {
                    ov.HideSlot(i);
                    if (item.IconImage != null && item.IconImage.Opacity < 0.99)
                        item.IconImage.Opacity = 1.0;
                    continue;
                }

                double primaryOff = GetItemPrimaryOffset(i, slotPitch);
                double centerInView = (primaryOff + slotPitch * 0.5) - scrollOff;
                if (centerInView < 0 || centerInView > viewSpan)
                {
                    ov.HideSlot(i);
                    if (item.IconImage != null && item.IconImage.Opacity < 0.99) item.IconImage.Opacity = 1.0;
                    continue;
                }

                // Keep Canvas.Left/Top pinned at static slot base and apply CurrentSpread purely via GPU TranslateTransform!
                double baseX = vert
                    ? (panelOrigin.X + imgPadCenter + padL)
                    : (panelOrigin.X + primaryOff + 2.0 + imgPadCenter + padL);
                double baseY = vert
                    ? (panelOrigin.Y + primaryOff + 2.0 + imgPadCenter + padT)
                    : (panelOrigin.Y + 4.0 + padT);

                double liftX = vert ? (leftDock ? Math.Abs(item.CurrentLift) : -Math.Abs(item.CurrentLift)) : item.CurrentSpread;
                double liftY = vert ? item.CurrentSpread : item.CurrentLift;

                ov.UpdateSlotFast(i, item.IconImage.Source, _cfg.IconSize, origin,
                    baseX, baseY, item.CurrentScale, item.CurrentTilt, liftX, liftY);

                // Hide the underlying bar icon while mirrored to eliminate double-ghosting!
                if (item.IconImage != null && item.IconImage.Opacity > 0.01)
                    item.IconImage.Opacity = 0.0;
            }
            ov.HideUnusedSlotsFrom(_items.Count);
            if (_items.Count + 4 < 64) ov.TrimSlots(Math.Max(_items.Count + 4, 12));
        }

        private void ShowDragOverlay(DockItemView item, Point centerWin)
        {
            if (_dragOverlay == null) _dragOverlay = new HoverIconOverlay();
            _dragOverlay.UpdateBounds(Left - 46.0, Top - 46.0, ActualWidth + 92.0, ActualHeight + 92.0);
            ScaleTransform sc;
            TranslateTransform lift;
            Image img = _dragOverlay.GetSlot(0, out sc, out lift);
            img.BeginAnimation(Canvas.LeftProperty, null);
            img.BeginAnimation(Canvas.TopProperty, null);
            sc.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            sc.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            img.RenderTransformOrigin = new Point(0.5, 0.5);
            img.Effect = HoverIconOverlay.SharedShadow;
            img.Source = item.IconImage.Source;
            img.Width = _cfg.IconSize;
            img.Height = _cfg.IconSize;
            sc.ScaleX = 1.12;
            sc.ScaleY = 1.12;
            lift.X = 0.0;
            lift.Y = 0.0;
            _dragOverlayImg = img;
            _dragOverlayScale = sc;
            SetDragOverlayCenter(centerWin);
            img.Visibility = Visibility.Visible;
            if (!_dragOverlayVisible)
            {
                _dragOverlay.Show();
                _dragOverlayVisible = true;
            }
        }

        private void SetDragOverlayCenter(Point centerWin)
        {
            if (_dragOverlayImg == null) return;
            Canvas.SetLeft(_dragOverlayImg, centerWin.X + 46.0 - _cfg.IconSize * 0.5);
            Canvas.SetTop(_dragOverlayImg, centerWin.Y + 46.0 - _cfg.IconSize * 0.5);
        }

        private void AnimateDragOverlayTo(Point centerWin, Action onDone)
        {
            if (_dragOverlayImg == null || _dragOverlayScale == null)
            {
                if (onDone != null) onDone();
                return;
            }
            double targetL = centerWin.X + 46.0 - _cfg.IconSize * 0.5;
            double targetT = centerWin.Y + 46.0 - _cfg.IconSize * 0.5;
            TimeSpan dur = TimeSpan.FromMilliseconds(165);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            DoubleAnimation ax = new DoubleAnimation(targetL, dur) { EasingFunction = ease };
            ax.Completed += delegate { if (onDone != null) onDone(); };
            _dragOverlayImg.BeginAnimation(Canvas.LeftProperty, ax);
            _dragOverlayImg.BeginAnimation(Canvas.TopProperty, new DoubleAnimation(targetT, dur) { EasingFunction = ease });
            _dragOverlayScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
            _dragOverlayScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dur) { EasingFunction = ease });
        }

        private void HideDragOverlay()
        {
            if (_dragOverlay != null && _dragOverlayVisible)
            {
                if (_dragOverlayImg != null)
                {
                    _dragOverlayImg.BeginAnimation(Canvas.LeftProperty, null);
                    _dragOverlayImg.BeginAnimation(Canvas.TopProperty, null);
                    _dragOverlayImg.Visibility = Visibility.Collapsed;
                }
                _dragOverlay.Hide();
                _dragOverlayVisible = false;
            }
        }

        private void FinishDragVisual(DockItemView item, Grid root)
        {
            HideDragOverlay();
            if (item != null && item.IconImage != null)
            {
                item.IconImage.Visibility = Visibility.Visible;
                item.IconImage.Opacity = 1.0;
            }
            if (item != null && item.ReflectionImage != null)
                item.ReflectionImage.Visibility = IsVertical ? Visibility.Collapsed : Visibility.Visible;
            if (item != null && item.HoverBg != null)
                item.HoverBg.Opacity = 0.0;
            if (root != null) Panel.SetZIndex(root, 0);
            if (_draggingItem == item) _draggingItem = null;
            _dragEnding = false;
            EnsureRendering();
        }

        private void FlipNeighbor(DockItemView neighbor, double deltaAxis)
        {
            if (neighbor == null || neighbor.Shift == null) return;
            bool vert = IsVertical;
            DependencyProperty prop = vert ? TranslateTransform.YProperty : TranslateTransform.XProperty;
            double cur = vert ? neighbor.Shift.Y : neighbor.Shift.X;
            neighbor.Shift.BeginAnimation(prop, null);
            if (vert) neighbor.Shift.Y = cur + deltaAxis;
            else neighbor.Shift.X = cur + deltaAxis;
            DoubleAnimation glide = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(185))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            neighbor.Shift.BeginAnimation(prop, glide);
        }

        private void StartDragEscWatcher(Action onEsc)
        {
            StopDragEscWatcher();
            _dragCancelAction = onEsc;
            _dragEscTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(60) };
            _dragEscTimer.Tick += delegate
            {
                if ((Native.GetAsyncKeyState(Native.VK_ESCAPE) & 0x8000) != 0)
                {
                    Action cancel = _dragCancelAction;
                    StopDragEscWatcher();
                    if (cancel != null) cancel();
                }
            };
            _dragEscTimer.Start();
        }

        private void StopDragEscWatcher()
        {
            if (_dragEscTimer != null)
            {
                _dragEscTimer.Stop();
                _dragEscTimer = null;
            }
            _dragCancelAction = null;
        }

        private void AnimateSlotScale(Grid btn, ScaleTransform st, Border hoverBg, double lerp, ref bool anyActive)
        {
            bool over = btn.IsMouseOver;
            double target = over ? 1.15 : 1.0;
            double next = StepExp(st.ScaleX, target, lerp, 0.002, ref anyActive);
            st.ScaleX = next;
            st.ScaleY = next;
            // Keep Liquid Glass action icons crisp & frameless (no rectangular hover box!)
            hoverBg.Opacity = 0.0;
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
                // When Settings, Desktop Stack, or ANY Dock right-click ContextMenu is open,
                // ALWAYS keep the Dock visible so moving the mouse onto menu items never hides the bar!
                bool forceKeepVisible = _itemMenuOpen || _openBarContextMenus > 0
                    || (_settingsPopup != null && _settingsPopup.IsShowingOrOpen)
                    || (_desktopStackPopup != null && _desktopStackPopup.IsShowingOrOpen);
                if (forceKeepVisible)
                {
                    _lastMouseSeen = DateTime.Now;
                    if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
                }
                else if (_targetHideProgress < 0.5 && _hideProgress < 0.5)
                {
                    // If the Dock was already hidden (e.g. pressing Win key while hidden), keep it hidden
                    // so it never slides up and slices across the Start Menu!
                    _lastMouseSeen = DateTime.Now;
                }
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
            bool inBridgeCorridor;
            if (_cfg.AnchorMode == BarAnchorMode.LeftCenter)
            {
                atEdgeTrigger = (cx <= 6 && cy >= visTop - 80 && cy <= visBottom + 80);
                inBridgeCorridor = (cx <= innerRight + 16 && cy >= visTop - 90 && cy <= visBottom + 90);
            }
            else if (_cfg.AnchorMode == BarAnchorMode.RightCenter)
            {
                atEdgeTrigger = (cx >= scrW - 6 && cy >= visTop - 80 && cy <= visBottom + 80);
                inBridgeCorridor = (cx >= innerLeft - 16 && cy >= visTop - 90 && cy <= visBottom + 90);
            }
            else if (IsBarInTopHalf())
            {
                atEdgeTrigger = (cy <= 6 && cx >= innerLeft - 80 && cx <= innerRight + 80);
                inBridgeCorridor = (cy <= visBottom + 16 && cx >= innerLeft - 90 && cx <= innerRight + 90);
            }
            else
            {
                atEdgeTrigger = (cy >= scrH - 6 && cx >= innerLeft - 80 && cx <= innerRight + 80);
                inBridgeCorridor = (cy >= visTop - 16 && cx >= innerLeft - 90 && cx <= innerRight + 90);
            }

            bool targetingHide = (_targetHideProgress > 0.5);
            bool inBarRect = _pointerInBar ||
                (cx >= innerLeft - 12 && cx <= innerRight + 12 && cy >= visTop - 8 && cy <= visBottom + 8);
            // CRITICAL: Once hidden, ONLY touching the screen edge pops the bar back out!
            // While visible, keeping the cursor over the bar keeps it open smoothly.
            bool inVisibleBar = !targetingHide && (_pointerInBar || (_hideProgress < 0.35 && inBarRect));

            if (atEdgeTrigger)
            {
                if (!inVisibleBar && (targetingHide || _hideProgress > 0.15 || _awaitingBarArrival))
                {
                    // Dock may float well above/away from the screen edge: hold it open while the
                    // user moves the cursor across the gap from the screen edge to the floating bar.
                    _awaitingBarArrival = true;
                    _edgeRevealGraceUntilUtc = DateTime.UtcNow.AddMilliseconds(2500);
                }
                else if (inVisibleBar)
                {
                    _awaitingBarArrival = false;
                    _edgeRevealGraceUntilUtc = DateTime.MinValue;
                }
                _lastMouseSeen = DateTime.Now;
                if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
                return;
            }

            if (inVisibleBar)
            {
                // Cursor reached the floating bar itself: hand off from arrival bridge to normal hover.
                _awaitingBarArrival = false;
                _edgeRevealGraceUntilUtc = DateTime.MinValue;
                _lastMouseSeen = DateTime.Now;
                if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
                return;
            }

            if (_awaitingBarArrival && !targetingHide)
            {
                if (inBridgeCorridor && DateTime.UtcNow < _edgeRevealGraceUntilUtc)
                {
                    _lastMouseSeen = DateTime.Now;
                    return;
                }
                _awaitingBarArrival = false;
                _edgeRevealGraceUntilUtc = DateTime.MinValue;
            }

            bool shouldHide = false;
            if (_cfg.AutoHide == AutoHideMode.Always)
            {
                shouldHide = targetingHide || (DateTime.Now - _lastMouseSeen).TotalMilliseconds > 400;
            }
            else if (_cfg.AutoHide == AutoHideMode.Smart)
            {
                bool anyOverlap = IsAnyWindowOverlappingBar();
                shouldHide = anyOverlap && (targetingHide || (DateTime.Now - _lastMouseSeen).TotalMilliseconds > 400);
            }

            double nextTarget = shouldHide ? 1.0 : 0.0;
            if (nextTarget != _targetHideProgress)
            {
                if (shouldHide)
                {
                    _awaitingBarArrival = false;
                    _edgeRevealGraceUntilUtc = DateTime.MinValue;
                    _tip.Hide();
                }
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
            IntPtr barMonitor = (_hwnd != IntPtr.Zero) ? Native.MonitorFromWindow(_hwnd, Native.MONITOR_DEFAULTTONEAREST) : IntPtr.Zero;
            Native.MONITORINFO barMi = new Native.MONITORINFO();
            barMi.cbSize = System.Runtime.InteropServices.Marshal.SizeOf(typeof(Native.MONITORINFO));
            bool hasBarMi = (barMonitor != IntPtr.Zero && Native.GetMonitorInfo(barMonitor, ref barMi));
            double monW = hasBarMi ? Math.Max(1.0, barMi.rcMonitor.Right - barMi.rcMonitor.Left) : (SystemParameters.PrimaryScreenWidth * sx);
            double monH = hasBarMi ? Math.Max(1.0, barMi.rcMonitor.Bottom - barMi.rcMonitor.Top) : (SystemParameters.PrimaryScreenHeight * sy);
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

                // Only check windows on the same monitor as FrostBar
                if (barMonitor != IntPtr.Zero)
                {
                    IntPtr winMon = Native.MonitorFromWindow(hwnd, Native.MONITOR_DEFAULTTONEAREST);
                    if (winMon != IntPtr.Zero && winMon != barMonitor) return true;
                }

                // ANY maximized window immediately hides the Dock!
                if (Native.IsZoomed(hwnd))
                {
                    overlapped = true;
                    return false;
                }

                Native.RECT r;
                if (Native.GetWindowRect(hwnd, out r))
                {
                    int rw = r.Right - r.Left;
                    int rh = r.Bottom - r.Top;
                    // Also catch borderless maximized/enlarged apps (Chrome/Electron/Video/Games) or any overlap with bar!
                    bool looksMaximized = (rw >= monW * 0.92 && rh >= monH * 0.88);
                    bool hitsBar = (rw > 80 && rh > 60 &&
                        r.Bottom > barTopPx && r.Top < barBottomPx && r.Right > barLeftPx && r.Left < barRightPx);
                    if (looksMaximized || hitsBar)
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
                SnapIslandSpring();
                HideHoverOverlay();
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
                _glass.BeginFastMove();
                CaptureMouse();
                e.Handled = true;
                return;
            }

            if (_cfg.LockPosition) return;
            // 2. Otherwise allow dragging from the drag grip OR any empty padding space on the bar
            bool onGrip = _dragGrip.IsMouseOver;
            bool onInteractiveChild = _startBtn.IsMouseOver || _appsPanel.IsMouseOver || _stackBtn.IsMouseOver ||
                _cleanDeskBtn.IsMouseOver || _zonesToggleBtn.IsMouseOver || _thisPcBtn.IsMouseOver || _recycleBtn.IsMouseOver || _trayBtn.IsMouseOver || _imeBtn.IsMouseOver || _wifiBtn.IsMouseOver || _volBtn.IsMouseOver ||
                _weatherDockBtn.IsMouseOver || _pomoDockBtn.IsMouseOver ||
                _clockBtn.IsMouseOver || _orbBtn.IsMouseOver || _gearBtn.IsMouseOver || _desktopBtn.IsMouseOver ||
                (_catPet != null && _catPet.Stage.IsMouseOver);

            if (!onGrip && onInteractiveChild) return;

            _isDraggingBar = true;
            SnapIslandSpring();
            HideHoverOverlay();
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
            _glass.BeginFastMove();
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
                _glass.EndFastMove(Left, Top);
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
            _glass.EndFastMove(Left, Top);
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

            // Update smooth inertial Liquid Glass cursor caustic spotlight target
            if (_glass.ActualWidth > 0 && _glass.ActualHeight > 0 && pGlass.Y >= 0)
            {
                _spotTargetX = pGlass.X / _glass.ActualWidth;
                _spotTargetY = pGlass.Y / _glass.ActualHeight;
                _spotTargetAlpha = 1.0;
            }
            else
            {
                _spotTargetAlpha = 0.0;
            }

            if (_draggingItem != null) return;

            Point pView = e.GetPosition(_appsScroll);
            Point pApps = e.GetPosition(_appsPanel);
            bool insideViewport = pView.X >= 0 && pView.X <= _appsScroll.ActualWidth && pView.Y >= 0 && pView.Y <= _appsScroll.ActualHeight;
            if (insideViewport && pApps.X >= 0 && pApps.X <= _appsPanel.ActualWidth && pApps.Y >= 0 && pApps.Y <= _appsPanel.ActualHeight)
            {
                double primaryCoord = IsVertical ? pApps.Y : pApps.X;
                if (_prevPointerPosInApps > -9000)
                {
                    double delta = primaryCoord - _prevPointerPosInApps;
                    _pointerVelApps = Math.Max(-900.0, Math.Min(900.0, _pointerVelApps * 0.45 + delta * 18.0));
                }
                _prevPointerPosInApps = primaryCoord;
                _pointerPosInApps = primaryCoord;
                double slotPitch = _cfg.IconSize + 18.0;
                int idx = HitTestItemIndexByPrimaryCoord(primaryCoord, slotPitch);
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
                                // Debounce preview switching (75ms when already open, 175ms on first open) so
                                // gliding rapidly across running apps NEVER stalls the wave animation!
                                _previewDwellTimer.Stop();
                                _previewDwellTimer.Interval = (_previewPopup != null && _previewPopup.IsShowingOrOpen)
                                    ? TimeSpan.FromMilliseconds(75)
                                    : TimeSpan.FromMilliseconds(175);
                                _previewDwellTimer.Start();
                            }
                        }
                        else
                        {
                            _previewDwellTimer.Stop();
                            if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.ScheduleDelayedClose();
                            ShowHoverTipDebounced("app:" + item.Id, item.DisplayName, item.Root);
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
            _prevPointerPosInApps = -9999;
            _hoveredAppIndex = -1;
            _pendingPreviewIndex = -1;
            _lastTipKey = null;
            if (_tipDwellTimer != null) _tipDwellTimer.Stop();
            _previewDwellTimer.Stop();
            if (_previewPopup != null && _previewPopup.IsShowingOrOpen) _previewPopup.ScheduleDelayedClose();
            if (_resizeEdge == 0) Cursor = Cursors.Arrow;
            _spotTargetAlpha = 0.0;
            _tip.Hide();
            EnsureRendering();
        }

        private DispatcherTimer _tipDwellTimer;
        private string _pendingTipKey;
        private string _pendingTipText;
        private FrameworkElement _pendingTipTarget;

        private void ShowHoverTipDebounced(string key, string text, FrameworkElement target)
        {
            if (_lastTipKey == key && _tip.IsVisible) return;
            _pendingTipKey = key;
            _pendingTipText = text;
            _pendingTipTarget = target;
            if (_tipDwellTimer == null)
            {
                _tipDwellTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(65) };
                _tipDwellTimer.Tick += delegate
                {
                    _tipDwellTimer.Stop();
                    if (!_pointerInBar || _fullscreenHidden || _draggingItem != null) return;
                    if (!string.IsNullOrEmpty(_pendingTipText))
                        ShowControlTip(_pendingTipKey, _pendingTipText, _pendingTipTarget);
                };
            }
            _tipDwellTimer.Stop();
            _tipDwellTimer.Start();
        }

        private void ShowControlTip(string key, string text, FrameworkElement target)
        {
            if (_tipDwellTimer != null) _tipDwellTimer.Stop();
            if (_lastTipKey == key && _tip.IsVisible) return;
            _lastTipKey = key;
            _tip.IslandEnabled = _cfg.DynamicIsland;
            _tip.ShowAt(text, BuildPopupAnchor(target), _cfg.IsLightTheme);
        }

        private void OnBarRightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            _tip.Hide();
            _lastMouseSeen = DateTime.Now;
            if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
            CloseAllPopups();

            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            ModernUi.AddMenuItem(menu, "📊 任务管理器", delegate { Native.OpenUri("taskmgr.exe"); });
            ModernUi.AddMenuItem(menu, "🖥 显示桌面", delegate
            {
                Native.SendWinCombo(Native.VK_D);
                RunAfterMs(80, delegate { EnsureDesktopOverlaysVisible(); });
                RunAfterMs(240, delegate { EnsureDesktopOverlaysVisible(); });
            });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "📐 框选新建桌面液态玻璃分区", delegate { EnsureZoneManager().StartInteractiveDrawMode(); });
            if (_cfg.OrbMode)
                ModernUi.AddMenuItem(menu, "⤢ 还原完整状态栏", delegate { ExitOrbMode(); });
            else
                ModernUi.AddMenuItem(menu, "◎ 切换为迷你悬浮球", delegate { EnterOrbMode(); });
            ModernUi.AddMenuItem(menu, "⚙ 外观与透明度设置...", delegate { EnsureSettings().OpenNearIcon(BuildPopupAnchor(null)); });
            OpenBarContextMenu(menu, null);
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

        private void OnDesktopZoneEntryMoved(string oldPath, string newPath)
        {
            if (string.IsNullOrEmpty(oldPath) || string.IsNullOrEmpty(newPath)) return;
            bool changed = false;
            for (int i = 0; i < _cfg.PinnedPaths.Count; i++)
            {
                if (string.Equals(_cfg.PinnedPaths[i], oldPath, StringComparison.OrdinalIgnoreCase))
                {
                    if (AppConfig.ContainsPath(_cfg.PinnedPaths, newPath))
                    {
                        _cfg.PinnedPaths.RemoveAt(i);
                        i--;
                    }
                    else
                    {
                        _cfg.PinnedPaths[i] = newPath;
                    }
                    changed = true;
                }
            }
            if (changed)
            {
                if (_isShuttingDown)
                {
                    _pinnedPathsDirtyOnShutdown = true;
                }
                else
                {
                    _cfg.Save();
                    Dispatcher.BeginInvoke(DispatcherPriority.Normal, new Action(delegate { RefreshWindows(true); }));
                }
            }
        }

        private string TryRelocatePinnedFile(string missingPath)
        {
            if (string.IsNullOrEmpty(missingPath)) return null;
            try
            {
                string fileName = System.IO.Path.GetFileName(missingPath.TrimEnd('\\', '/'));
                if (string.IsNullOrEmpty(fileName)) return null;

                string[] roots = new string[]
                {
                    Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                    Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory)
                };
                for (int r = 0; r < roots.Length; r++)
                {
                    if (string.IsNullOrEmpty(roots[r]) || !Directory.Exists(roots[r])) continue;
                    string cand = System.IO.Path.Combine(roots[r], fileName);
                    if (File.Exists(cand) || Directory.Exists(cand)) return cand;
                }

                string zonesRoot = DesktopZoneFileOps.ZonesRootDir;
                if (!string.IsNullOrEmpty(zonesRoot) && Directory.Exists(zonesRoot))
                {
                    string[] subDirs = Directory.GetDirectories(zonesRoot);
                    for (int i = 0; i < subDirs.Length; i++)
                    {
                        string cand = System.IO.Path.Combine(subDirs[i], fileName);
                        if (File.Exists(cand) || Directory.Exists(cand)) return cand;
                    }
                }
            }
            catch { }
            return null;
        }

        private bool RelocateMissingPinnedPaths()
        {
            bool changed = false;
            for (int i = 0; i < _cfg.PinnedPaths.Count; i++)
            {
                string p = _cfg.PinnedPaths[i];
                if (string.IsNullOrEmpty(p)) continue;
                if (File.Exists(p) || Directory.Exists(p)) continue;
                string found = TryRelocatePinnedFile(p);
                if (!string.IsNullOrEmpty(found))
                {
                    if (AppConfig.ContainsPath(_cfg.PinnedPaths, found))
                    {
                        _cfg.PinnedPaths.RemoveAt(i);
                        i--;
                    }
                    else
                    {
                        _cfg.PinnedPaths[i] = found;
                    }
                    changed = true;
                }
            }
            if (changed) _cfg.Save();
            return changed;
        }

        private int CountBrokenPinnedPaths()
        {
            int broken = 0;
            for (int i = 0; i < _cfg.PinnedPaths.Count; i++)
            {
                string p = _cfg.PinnedPaths[i];
                if (string.IsNullOrEmpty(p) || (!File.Exists(p) && !Directory.Exists(p)))
                    broken++;
            }
            return broken;
        }

        private void LaunchApp(string exePath)
        {
            if (string.IsNullOrEmpty(exePath)) return;
            if (!File.Exists(exePath) && !Directory.Exists(exePath))
            {
                string relocated = TryRelocatePinnedFile(exePath);
                if (!string.IsNullOrEmpty(relocated))
                {
                    RelocateMissingPinnedPaths();
                    RefreshWindows(true);
                    Native.OpenUri(relocated);
                    return;
                }
                ShowControlTip("broken_pin", "该软件已移动或删除，可右键取消固定", _startBtn);
                return;
            }
            Native.OpenUri(exePath);
        }

        private ContextMenu BuildItemContextMenu(DockItemView item)
        {
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            bool targetExists = !string.IsNullOrEmpty(item.ExePath) && (File.Exists(item.ExePath) || Directory.Exists(item.ExePath));

            if (targetExists)
                ModernUi.AddMenuItem(menu, "打开新窗口", delegate { LaunchApp(item.ExePath); });

            if (item.IsPinned)
            {
                string unpinLabel = targetExists ? "取消固定" : "取消固定（目标已移动/失效）";
                ModernUi.AddMenuItem(menu, unpinLabel, delegate
                {
                    _cfg.PinnedPaths.RemoveAll(delegate (string p)
                    {
                        return string.Equals(p, item.ExePath, StringComparison.OrdinalIgnoreCase)
                            || string.Equals(p, item.Id, StringComparison.OrdinalIgnoreCase);
                    });
                    _cfg.Save();
                    RefreshWindows(true);
                });

                if (!targetExists && CountBrokenPinnedPaths() > 1)
                {
                    ModernUi.AddMenuItem(menu, "🧹 一键清理全部失效固定项", delegate
                    {
                        _cfg.PinnedPaths.RemoveAll(delegate (string p)
                        {
                            return string.IsNullOrEmpty(p) || (!File.Exists(p) && !Directory.Exists(p));
                        });
                        _cfg.Save();
                        RefreshWindows(true);
                    });
                }
            }
            else if (targetExists)
            {
                ModernUi.AddMenuItem(menu, "固定到磨砂任务栏", delegate
                {
                    if (!AppConfig.ContainsPath(_cfg.PinnedPaths, item.ExePath))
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
            ModernUi.AddMenuItem(menu, "📊 任务管理器", delegate { Native.OpenUri("taskmgr.exe"); });
            if (_cfg.OrbMode)
                ModernUi.AddMenuItem(menu, "⤢ 还原完整状态栏", delegate { ExitOrbMode(); });
            else
                ModernUi.AddMenuItem(menu, "◎ 切换为迷你悬浮球", delegate { EnterOrbMode(); });
            ModernUi.AddMenuItem(menu, "外观与透明度设置...", delegate { EnsureSettings().OpenNearIcon(BuildPopupAnchor(item.Root)); });
            return menu;
        }

        private void ShowItemMenu(DockItemView item)
        {
            _itemMenuOpen = true;
            _lastMouseSeen = DateTime.Now;
            if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
            HideHoverOverlay();
            _pointerPosInApps = -9999;
            _prevPointerPosInApps = -9999;
            _hoveredAppIndex = -1;
            EnsureRendering();

            ContextMenu menu = BuildItemContextMenu(item);
            menu.Closed += delegate
            {
                _itemMenuOpen = false;
                _lastMouseSeen = DateTime.Now;
                HideHoverOverlay();
                EnsureRendering();
            };
            menu.PlacementTarget = item.Root;
            menu.Placement = IsVertical
                ? (_cfg.AnchorMode == BarAnchorMode.LeftCenter ? System.Windows.Controls.Primitives.PlacementMode.Right : System.Windows.Controls.Primitives.PlacementMode.Left)
                : (IsBarInTopHalf() ? System.Windows.Controls.Primitives.PlacementMode.Bottom : System.Windows.Controls.Primitives.PlacementMode.Top);
            Native.SetForegroundWindow(_hwnd);
            menu.IsOpen = true;
        }

        private bool HandleInProcessDropAtCursor(Point screenDip, string[] paths, string srcZoneId)
        {
            if (paths == null || paths.Length == 0) return false;
            if (_zoneManager != null && _zoneManager.TryHandleInProcessDrop(screenDip, paths, srcZoneId))
                return true;
            Rect dockRect = GetDockVisualRect();
            if (!dockRect.IsEmpty)
            {
                dockRect.Inflate(10.0, 10.0);
                if (dockRect.Contains(screenDip))
                {
                    PinDroppedPaths(paths);
                    return true;
                }
            }
            return false;
        }

        private static bool HasBarDroppableData(IDataObject data)
        {
            if (data == null) return false;
            return data.GetDataPresent(DataFormats.FileDrop)
                || data.GetDataPresent("FileNameW")
                || data.GetDataPresent("Shell IDList Array");
        }

        private void OnBarDragEnter(object sender, DragEventArgs e)
        {
            if (HasBarDroppableData(e.Data))
            {
                _lastMouseSeen = DateTime.Now;
                if (_targetHideProgress != 0.0) { _targetHideProgress = 0.0; EnsureRendering(); }
                DragDropEffects eff = Native.PickSupportedDropEffect(e.AllowedEffects);
                e.Effects = (eff == DragDropEffects.Move && (e.AllowedEffects & DragDropEffects.Copy) != 0)
                    ? DragDropEffects.Copy
                    : eff;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnBarDragOver(object sender, DragEventArgs e)
        {
            if (HasBarDroppableData(e.Data))
            {
                _lastMouseSeen = DateTime.Now;
                DragDropEffects eff = Native.PickSupportedDropEffect(e.AllowedEffects);
                e.Effects = (eff == DragDropEffects.Move && (e.AllowedEffects & DragDropEffects.Copy) != 0)
                    ? DragDropEffects.Copy
                    : eff;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnBarDrop(object sender, DragEventArgs e)
        {
            string[] files = Native.ExtractDroppedFilePaths(e.Data);
            if (files != null && files.Length > 0)
            {
                PinDroppedPaths(files);
                e.Effects = Native.PickSupportedDropEffect(e.AllowedEffects);
            }
            e.Handled = true;
        }

        private void PinDroppedPaths(string[] files)
        {
            if (files == null || files.Length == 0) return;
            bool added = false;
            foreach (string f in files)
            {
                if (string.IsNullOrEmpty(f)) continue;
                string resolved = ShortcutHelper.ResolvePinPath(f);
                if (!string.IsNullOrEmpty(resolved) && (File.Exists(resolved) || Directory.Exists(resolved)))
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

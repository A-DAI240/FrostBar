using System;
using System.Media;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FrostBar
{
    public enum PomodoroPhase
    {
        Focus,
        ShortBreak,
        LongBreak
    }

    /// <summary>
    /// Sleek floating Liquid Glass Pomodoro Focus Timer Widget for FrostBar.
    /// Features a smooth circular progress ring, wall-clock accurate countdown,
    /// Focus / Short Break / Long Break cycling, quick duration presets, gentle completion
    /// chime + pulse animation, Liquid Glass & borderless modes, and free desktop dragging.
    /// </summary>
    public class PomodoroWidgetWindow : Window
    {
        private readonly AppConfig _cfg;
        private readonly Action _onConfigChanged;
        private readonly FrostedGlassHost _glass;
        private readonly Border _contentFrame;
        private readonly Grid _outerHost;
        private readonly ScaleTransform _popScale;

        private readonly Ellipse _ringTrack;
        private readonly System.Windows.Shapes.Path _ringArc;
        private readonly ArcSegment _ringArcSeg;
        private readonly PathGeometry _ringArcGeo;
        private readonly TextBlock _ringGlyph;

        private static Brush FreezeBr(Brush b) { b.Freeze(); return b; }
        private static readonly Brush FocusGradBr = FreezeBr(new LinearGradientBrush(Color.FromRgb(255, 102, 102), Color.FromRgb(255, 154, 78), 45));
        private static readonly Brush FocusFgBr = FreezeBr(new SolidColorBrush(Color.FromRgb(255, 102, 102)));
        private static readonly Brush FocusChipBr = FreezeBr(new SolidColorBrush(Color.FromArgb(34, 255, 102, 102)));
        private static readonly Brush FocusPauseBr = FreezeBr(new SolidColorBrush(Color.FromArgb(175, 255, 154, 78)));

        private static readonly Brush ShortGradBr = FreezeBr(new LinearGradientBrush(Color.FromRgb(42, 224, 152), Color.FromRgb(22, 178, 165), 45));
        private static readonly Brush ShortFgBr = FreezeBr(new SolidColorBrush(Color.FromRgb(42, 224, 152)));
        private static readonly Brush ShortChipBr = FreezeBr(new SolidColorBrush(Color.FromArgb(34, 42, 224, 152)));
        private static readonly Brush ShortPauseBr = FreezeBr(new SolidColorBrush(Color.FromArgb(175, 22, 178, 165)));

        private static readonly Brush LongGradBr = FreezeBr(new LinearGradientBrush(Color.FromRgb(92, 182, 255), Color.FromRgb(148, 118, 255), 45));
        private static readonly Brush LongFgBr = FreezeBr(new SolidColorBrush(Color.FromRgb(92, 182, 255)));
        private static readonly Brush LongChipBr = FreezeBr(new SolidColorBrush(Color.FromArgb(34, 92, 182, 255)));
        private static readonly Brush LongPauseBr = FreezeBr(new SolidColorBrush(Color.FromArgb(175, 148, 118, 255)));
        private readonly Border _ringHitBtn;

        private readonly Border _modeChip;
        private readonly TextBlock _modeText;
        private readonly TextBlock _countText;
        private readonly TextBlock _timeText;
        private readonly Border _playBtn;
        private readonly TextBlock _playBtnText;
        private readonly Border _resetBtn;
        private readonly Border _skipBtn;
        private readonly TextBlock _resetGlyph;
        private readonly TextBlock _skipGlyph;

        private readonly DispatcherTimer _tickTimer;
        private PomodoroPhase _phase = PomodoroPhase.Focus;
        private bool _running = false;
        private int _remainingSec;
        private int _totalSec;
        private DateTime _targetEndUtc = DateTime.MinValue;
        private int _completedCount = 0;

        private bool _dragging = false;
        private Point _dragStartScreenDip;
        private double _dragStartLeft;
        private double _dragStartTop;
        private double _dragDpiX = 1.0;
        private double _dragDpiY = 1.0;
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _boundDesktopHost = IntPtr.Zero;
        private bool? _lastAppliedLightCard = null;
        private bool? _lastAppliedBorderless = null;
        private const double DefaultVisualW = 272.0;
        private const double DefaultVisualH = 88.0;
        private const double MinVisualW = 212.0;
        private const double MinVisualH = 72.0;
        private const double MaxVisualW = 540.0;
        private const double MaxVisualH = 300.0;

        private readonly Border _resizeGrip;
        private bool _resizing = false;
        private Point _resizeStartScreenDip;
        private double _resizeStartVisW;
        private double _resizeStartVisH;
        private double _resizeDpiX = 1.0;
        private double _resizeDpiY = 1.0;

        private Func<Rect> _getDockRect;
        private Action<bool> _onDockHoverChanged;
        private bool _hoveringDockToSnap = false;
        private Func<Window, Rect, Rect, Rect> _resolveSnapMove;
        private Func<Window, Rect, Rect, double, double, Rect> _resolveSnapResize;
        private Action _hideSnapGuides;

        public void SetDockDropTarget(Func<Rect> getDockRect, Action<bool> onDockHoverChanged)
        {
            _getDockRect = getDockRect;
            _onDockHoverChanged = onDockHoverChanged;
        }

        public void SetDesktopSnapCallbacks(
            Func<Window, Rect, Rect, Rect> resolveMove,
            Func<Window, Rect, Rect, double, double, Rect> resolveResize,
            Action hideGuides)
        {
            _resolveSnapMove = resolveMove;
            _resolveSnapResize = resolveResize;
            _hideSnapGuides = hideGuides;
        }

        public double ShadowPadCurrent { get { return _cfg.PomodoroBorderless ? 0.0 : FrostedGlassHost.ShadowPad; } }

        public Rect GetVisualRectDip()
        {
            double pad = ShadowPadCurrent;
            double w = Math.Max(MinVisualW, (ActualWidth > 10 ? ActualWidth : Width) - pad * 2.0);
            double h = Math.Max(MinVisualH, (ActualHeight > 10 ? ActualHeight : Height) - pad * 2.0);
            return new Rect(Left + pad, Top + pad, w, h);
        }

        private void ApplyConfiguredSize()
        {
            double pad = ShadowPadCurrent;
            double visW = (_cfg.PomodoroWidth >= MinVisualW && _cfg.PomodoroWidth <= MaxVisualW) ? _cfg.PomodoroWidth : DefaultVisualW;
            double visH = (_cfg.PomodoroHeight >= MinVisualH && _cfg.PomodoroHeight <= MaxVisualH) ? _cfg.PomodoroHeight : DefaultVisualH;
            Width = Math.Round(visW + pad * 2.0);
            Height = Math.Round(visH + pad * 2.0);
        }

        private bool IsOverDockSnapZone(double curX, double curY)
        {
            if (_getDockRect == null) return false;
            Rect dock = _getDockRect();
            if (dock.IsEmpty || dock.Width <= 0 || dock.Height <= 0) return false;
            dock.Inflate(22.0, 22.0);
            if (dock.Contains(curX, curY)) return true;
            double cx = Left + ActualWidth * 0.5;
            double cy = Top + ActualHeight * 0.5;
            return dock.Contains(cx, cy);
        }

        private void SetDockSnapPreview(bool active)
        {
            if (_hoveringDockToSnap == active) return;
            _hoveringDockToSnap = active;
            double targetSc = active ? 0.84 : 1.0;
            TimeSpan dur = TimeSpan.FromMilliseconds(120);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            _popScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(targetSc, dur) { EasingFunction = ease });
            _popScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(targetSc, dur) { EasingFunction = ease });
            BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(active ? 0.80 : 1.0, dur) { EasingFunction = ease });
            if (_onDockHoverChanged != null) _onDockHoverChanged(active);
        }

        public event Action<PomodoroPhase, bool, int, int, int> StateUpdated;

        public PomodoroPhase CurrentPhase { get { return _phase; } }
        public bool IsRunning { get { return _running; } }
        public int RemainingSeconds { get { return _remainingSec; } }
        public int CompletedCount { get { return _completedCount; } }

        public PomodoroWidgetWindow(AppConfig cfg, Action onConfigChanged)
        {
            _cfg = cfg;
            _onConfigChanged = onConfigChanged;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = false;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.Manual;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            _totalSec = Math.Max(60, _cfg.PomodoroFocusMin * 60);
            _remainingSec = _totalSec;

            _popScale = new ScaleTransform(1.0, 1.0);
            _outerHost = new Grid
            {
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _popScale,
                Cursor = Cursors.SizeAll
            };

            _glass = new FrostedGlassHost();
            _glass.UseLiquidLensMode = true;
            _glass.InnerPadding = new Thickness(0);
            _glass.IsHitTestVisible = false;

            Grid body = new Grid { MinWidth = 204 };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left: 50x50 Circular Progress Ring with clickable Play/Pause center
            Grid ringBox = new Grid
            {
                Width = 50,
                Height = 50,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 11, 0)
            };

            _ringTrack = new Ellipse
            {
                Width = 44,
                Height = 44,
                StrokeThickness = 4.2,
                Stroke = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            ringBox.Children.Add(_ringTrack);

            _ringArcSeg = new ArcSegment(new Point(25.0, 3.0), new Size(22.0, 22.0), 0.0, true, SweepDirection.Clockwise, true);
            PathFigure ringFig = new PathFigure { StartPoint = new Point(25.0, 3.0), IsClosed = false };
            ringFig.Segments.Add(_ringArcSeg);
            _ringArcGeo = new PathGeometry();
            _ringArcGeo.Figures.Add(ringFig);

            _ringArc = new System.Windows.Shapes.Path
            {
                StrokeThickness = 4.4,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                IsHitTestVisible = false,
                Data = _ringArcGeo
            };
            ringBox.Children.Add(_ringArc);

            _ringGlyph = new TextBlock
            {
                Text = "▶",
                FontSize = 13,
                FontWeight = FontWeights.Bold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(1.5, 0, 0, 0)
            };
            _ringHitBtn = new Border
            {
                Width = 34,
                Height = 34,
                CornerRadius = new CornerRadius(17),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = "点击开始 / 暂停番茄钟",
                Child = _ringGlyph
            };
            _ringHitBtn.MouseEnter += delegate { _ringHitBtn.Background = new SolidColorBrush(Color.FromArgb(34, 255, 255, 255)); };
            _ringHitBtn.MouseLeave += delegate { _ringHitBtn.Background = Brushes.Transparent; };
            _ringHitBtn.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            _ringHitBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ToggleStartPause();
            };
            ringBox.Children.Add(_ringHitBtn);

            Grid.SetColumn(ringBox, 0);
            body.Children.Add(ringBox);

            // Right: Mode chip + Count, Countdown + Action buttons
            StackPanel rightStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            Grid topRow = new Grid();
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _modeText = new TextBlock
            {
                Text = "🍅 专注",
                FontSize = 10.6,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _modeChip = new Border
            {
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(5, 1.5, 6, 1.5),
                Cursor = Cursors.Hand,
                ToolTip = "点击切换 专注 / 短休 / 长休",
                Child = _modeText
            };
            _modeChip.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            _modeChip.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                CycleNextPhase(false);
            };
            Grid.SetColumn(_modeChip, 0);
            topRow.Children.Add(_modeChip);

            _countText = new TextBlock
            {
                Text = "×0",
                FontSize = 10.5,
                FontWeight = FontWeights.Medium,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                ToolTip = "今日已完成番茄数"
            };
            Grid.SetColumn(_countText, 1);
            topRow.Children.Add(_countText);
            rightStack.Children.Add(topRow);

            // Countdown + Controls Row
            Grid midRow = new Grid { Margin = new Thickness(0, 3, 0, 0) };
            midRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            midRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _timeText = new TextBlock
            {
                Text = FormatTime(_remainingSec),
                FontSize = 22.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -1, 10, 0)
            };
            Grid.SetColumn(_timeText, 0);
            midRow.Children.Add(_timeText);

            StackPanel ctrlRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            _playBtnText = new TextBlock
            {
                Text = "开始",
                FontSize = 10.6,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _playBtn = new Border
            {
                Height = 22,
                Padding = new Thickness(8, 0, 8, 0),
                CornerRadius = new CornerRadius(11),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 4, 0),
                Child = _playBtnText
            };
            _playBtn.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            _playBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ToggleStartPause();
            };
            ctrlRow.Children.Add(_playBtn);

            _resetBtn = MakeIconButton("↺", "重置当前倒计时", out _resetGlyph, delegate { ResetCurrentPhase(); });
            _skipBtn = MakeIconButton("⏭", "切换到下一阶段", out _skipGlyph, delegate { CycleNextPhase(false); });
            ctrlRow.Children.Add(_resetBtn);
            ctrlRow.Children.Add(_skipBtn);

            Grid.SetColumn(ctrlRow, 1);
            midRow.Children.Add(ctrlRow);
            rightStack.Children.Add(midRow);

            Grid.SetColumn(rightStack, 1);
            body.Children.Add(rightStack);

            Viewbox scaleBox = new Viewbox
            {
                Stretch = Stretch.Uniform,
                StretchDirection = StretchDirection.Both,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Child = body
            };

            Grid frameGrid = new Grid();
            frameGrid.Children.Add(scaleBox);

            // Subtle bottom-right resize grip (supports smart dashed alignment + magnetic snap!)
            Canvas gripIcon = new Canvas { Width = 12, Height = 12, IsHitTestVisible = false };
            SolidColorBrush gripStroke = new SolidColorBrush(Color.FromArgb(135, 190, 220, 255));
            gripStroke.Freeze();
            gripIcon.Children.Add(new Line { X1 = 3, Y1 = 11, X2 = 11, Y2 = 3, Stroke = gripStroke, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            gripIcon.Children.Add(new Line { X1 = 7, Y1 = 11, X2 = 11, Y2 = 7, Stroke = gripStroke, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });

            _resizeGrip = new Border
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, -6, -4),
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeNWSE,
                Opacity = 0.28,
                ToolTip = "拖动调整番茄时钟大小",
                Child = gripIcon
            };
            _resizeGrip.MouseEnter += delegate { _resizeGrip.Opacity = 0.92; };
            _resizeGrip.MouseLeave += delegate { if (!_resizing) _resizeGrip.Opacity = 0.28; };
            _resizeGrip.MouseLeftButtonDown += OnResizeStart;
            _resizeGrip.MouseMove += OnResizeMove;
            _resizeGrip.MouseLeftButtonUp += OnResizeEnd;
            _resizeGrip.LostMouseCapture += delegate
            {
                if (_resizing)
                {
                    _resizing = false;
                    _resizeGrip.Opacity = 0.28;
                    if (_hideSnapGuides != null) _hideSnapGuides();
                    if (_glass.Visibility == Visibility.Visible) _glass.EndFastMove(Left, Top);
                }
            };
            frameGrid.Children.Add(_resizeGrip);

            _contentFrame = new Border
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Child = frameGrid
            };

            _outerHost.Children.Add(_glass);
            _outerHost.Children.Add(_contentFrame);
            Content = _outerHost;
            ApplyConfiguredSize();

            MouseLeftButtonDown += OnDragStart;
            MouseMove += OnDragMove;
            MouseLeftButtonUp += OnDragEnd;
            LostMouseCapture += delegate
            {
                if (_dragging)
                {
                    _dragging = false;
                    SetDockSnapPreview(false);
                    if (_hideSnapGuides != null) _hideSnapGuides();
                    Topmost = false;
                    EnsureDesktopOwnerBinding();
                    SendToDesktopBottom();
                    if (_glass.Visibility == Visibility.Visible) _glass.EndFastMove(Left, Top);
                }
            };
            MouseRightButtonUp += OnRightClick;

            SourceInitialized += delegate
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
                Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
                HwndSource src = HwndSource.FromHwnd(_hwnd);
                if (src != null) src.AddHook(WndProc);
                EnsureDesktopOwnerBinding();
            };

            Loaded += delegate
            {
                EnsureDesktopOwnerBinding();
                if (!Topmost) SendToDesktopBottom();
            };

            _tickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            _tickTimer.Tick += OnTimerTick;

            UpdateVisualState();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (msg == Native.WM_SYSCOMMAND && ((wParam.ToInt64() & 0xFFF0) == Native.SC_MINIMIZE))
            {
                handled = true;
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        public void EnsureDesktopOwnerBinding()
        {
            if (_hwnd == IntPtr.Zero) return;
            try
            {
                IntPtr desktopHost = Native.FindDesktopHostWindow();
                if (desktopHost != IntPtr.Zero && desktopHost != _boundDesktopHost)
                {
                    Native.SetWindowLongPtrSafe(_hwnd, Native.GWLP_HWNDPARENT, desktopHost);
                    _boundDesktopHost = desktopHost;
                }
            }
            catch { }
        }

        public void EnsureVisibleOnDesktop()
        {
            if (!IsVisible) return;
            if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
            if (Topmost) Topmost = false;
            EnsureDesktopOwnerBinding();
            if (_hwnd != IntPtr.Zero)
            {
                Native.SetWindowPos(_hwnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            if (_glass.Visibility == Visibility.Visible)
                _glass.UpdateBackdropPosition(Left, Top);
        }

        public void SendToDesktopBottom()
        {
            if (Topmost) Topmost = false;
            EnsureDesktopOwnerBinding();
            if (_hwnd == IntPtr.Zero || !IsVisible) return;
            try
            {
                if (_boundDesktopHost != IntPtr.Zero)
                {
                    Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                }
            }
            catch { }
        }

        protected override void OnClosed(EventArgs e)
        {
            _tickTimer.Stop();
            if (_hwnd != IntPtr.Zero)
            {
                HwndSource src = HwndSource.FromHwnd(_hwnd);
                if (src != null) src.RemoveHook(WndProc);
            }
            _hwnd = IntPtr.Zero;
            _boundDesktopHost = IntPtr.Zero;
            base.OnClosed(e);
        }

        private Border MakeIconButton(string glyph, string tip, out TextBlock glyphTxt, Action onClick)
        {
            glyphTxt = new TextBlock
            {
                Text = glyph,
                FontSize = 11.5,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border b = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = tip,
                Margin = new Thickness(1, 0, 0, 0),
                Child = glyphTxt
            };
            b.MouseEnter += delegate { b.Background = new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)); };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            b.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if (onClick != null) onClick();
            };
            return b;
        }

        public void ApplyVisualStyle()
        {
            bool lightCard = _cfg.IsLightTheme && !_cfg.PomodoroBorderless;
            bool borderlessChanged = (_lastAppliedBorderless == null || _lastAppliedBorderless.Value != _cfg.PomodoroBorderless);
            bool lightChanged = (_lastAppliedLightCard == null || _lastAppliedLightCard.Value != lightCard);

            if (_cfg.PomodoroBorderless)
            {
                if (borderlessChanged)
                {
                    _glass.Visibility = Visibility.Collapsed;
                    _contentFrame.Margin = new Thickness(0);
                    _contentFrame.Padding = new Thickness(8, 5, 10, 5);
                    DropShadowEffect ds = new DropShadowEffect { BlurRadius = 7, ShadowDepth = 1.2, Opacity = 0.72, Color = Colors.Black };
                    ds.Freeze();
                    _contentFrame.Effect = ds;
                }
            }
            else
            {
                if (borderlessChanged)
                {
                    _glass.Visibility = Visibility.Visible;
                    _contentFrame.Margin = new Thickness(FrostedGlassHost.ShadowPad);
                    _contentFrame.Padding = new Thickness(13, 10, 14, 10);
                    _contentFrame.Effect = null;
                }

                AppConfig pCfg = new AppConfig
                {
                    Theme = _cfg.Theme,
                    OpacityPercent = Math.Min(68, Math.Max(30, _cfg.OpacityPercent)),
                    BlurStrength = _cfg.BlurStrength,
                    CornerRadius = 20
                };
                _glass.ApplyAppearance(pCfg, 20, 1.0);
            }

            if (lightChanged)
            {
                _ringTrack.Stroke = lightCard
                    ? new SolidColorBrush(Color.FromArgb(42, 0, 0, 0))
                    : new SolidColorBrush(Color.FromArgb(46, 255, 255, 255));
                _timeText.Foreground = lightCard
                    ? new SolidColorBrush(Color.FromArgb(245, 22, 28, 38))
                    : new SolidColorBrush(Color.FromArgb(250, 248, 251, 255));
                _countText.Foreground = lightCard
                    ? new SolidColorBrush(Color.FromArgb(175, 58, 70, 84))
                    : new SolidColorBrush(Color.FromArgb(185, 205, 218, 236));
                Brush iconFg = lightCard
                    ? new SolidColorBrush(Color.FromArgb(215, 36, 44, 58))
                    : new SolidColorBrush(Color.FromArgb(232, 242, 248, 255));
                _ringGlyph.Foreground = iconFg;
                _resetGlyph.Foreground = iconFg;
                _skipGlyph.Foreground = iconFg;
                UpdateVisualState();
            }

            _lastAppliedBorderless = _cfg.PomodoroBorderless;
            _lastAppliedLightCard = lightCard;

            if (borderlessChanged)
                ApplyConfiguredSize();

            if (IsVisible)
            {
                if (borderlessChanged)
                {
                    UpdateLayout();
                    if (!HasCustomPosition()) PositionWidget();
                }
                if (_glass.Visibility == Visibility.Visible)
                {
                    if (borderlessChanged) _glass.UpdateClipGeometry();
                    _glass.UpdateBackdropPosition(Left, Top);
                }
            }
        }

        public void SyncVisibility(bool fullscreenHidden)
        {
            if (fullscreenHidden || !_cfg.ShowPomodoroWidget || _cfg.PomodoroDocked)
            {
                if (IsVisible) Hide();
                return;
            }

            ApplyVisualStyle();
            if (!IsVisible)
            {
                Topmost = false;
                Opacity = 0.0;
                Show();
                EnsureDesktopOwnerBinding();
                UpdateLayout();
                PositionWidget();
                SendToDesktopBottom();
                if (_glass.Visibility == Visibility.Visible)
                {
                    _glass.UpdateClipGeometry();
                    _glass.UpdateBackdropPosition(Left, Top);
                }
                BackEase ease = new BackEase { Amplitude = 0.22, EasingMode = EasingMode.EaseOut };
                TimeSpan dur = TimeSpan.FromMilliseconds(240);
                _popScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.84, 1.0, dur) { EasingFunction = ease });
                _popScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.84, 1.0, dur) { EasingFunction = ease });
                BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)));
            }
        }

        public void DetachAndMoveTo(Point screenDip)
        {
            _cfg.ShowPomodoroWidget = true;
            _cfg.PomodoroDocked = false;
            if (!IsVisible)
            {
                ApplyVisualStyle();
                Opacity = 1.0;
                _popScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _popScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                _popScale.ScaleX = 1.0;
                _popScale.ScaleY = 1.0;
                Topmost = true; // Temporarily above open windows while dragging out of Dock
                Show();
                UpdateLayout();
                if (_glass.Visibility == Visibility.Visible)
                {
                    _glass.UpdateClipGeometry();
                    _glass.BeginFastMove();
                }
            }
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double w = (ActualWidth > 10 ? ActualWidth : Width);
            double h = (ActualHeight > 10 ? ActualHeight : Height);
            double pad = ShadowPadCurrent;
            double desiredVisW = Math.Max(MinVisualW, w - pad * 2.0);
            double desiredVisH = Math.Max(MinVisualH, h - pad * 2.0);
            double desiredVisL = screenDip.X - desiredVisW * 0.5;
            double desiredVisT = screenDip.Y - desiredVisH * 0.5;
            if (_resolveSnapMove != null)
            {
                Rect resolved = _resolveSnapMove(this, new Rect(desiredVisL, desiredVisT, desiredVisW, desiredVisH), GetVisualRectDip());
                Left = Math.Round(resolved.Left - pad);
                Top = Math.Round(resolved.Top - pad);
            }
            else
            {
                Left = Math.Round(Math.Max(-12, Math.Min(scrW - w + 12, screenDip.X - w * 0.5)));
                Top = Math.Round(Math.Max(-12, Math.Min(scrH - h + 12, screenDip.Y - h * 0.5)));
            }
            if (_glass.Visibility == Visibility.Visible)
                _glass.UpdateBackdropPosition(Left, Top);
        }

        public void FinishDetachedDrag()
        {
            if (_hideSnapGuides != null) _hideSnapGuides();
            Topmost = false;
            EnsureDesktopOwnerBinding();
            SendToDesktopBottom();
            if (_glass.Visibility == Visibility.Visible) _glass.EndFastMove(Left, Top);
            _cfg.PomodoroDocked = false;
            _cfg.PomodoroLeft = Left;
            _cfg.PomodoroTop = Top;
            _cfg.Save();
            if (_onConfigChanged != null) _onConfigChanged();
        }

        public void DockBackToBar()
        {
            _cfg.PomodoroDocked = true;
            _cfg.Save();
            if (IsVisible) Hide();
            if (_onConfigChanged != null) _onConfigChanged();
        }

        public void ForceHideImmediate()
        {
            if (IsVisible) Hide();
        }

        private bool HasCustomPosition()
        {
            return _cfg.PomodoroLeft >= -FrostedGlassHost.ShadowPad && _cfg.PomodoroTop >= -FrostedGlassHost.ShadowPad;
        }

        private void PositionWidget()
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            if (HasCustomPosition())
            {
                Left = Math.Round(Math.Max(-12, Math.Min(scrW - ActualWidth + 12, _cfg.PomodoroLeft)));
                Top = Math.Round(Math.Max(-12, Math.Min(scrH - ActualHeight + 12, _cfg.PomodoroTop)));
            }
            else
            {
                double pad = _cfg.PomodoroBorderless ? 22.0 : 12.0;
                double topOffset = _cfg.ShowWeatherWidget ? (_cfg.PomodoroBorderless ? 114.0 : 112.0) : pad;
                Left = Math.Round(scrW - ActualWidth - pad);
                Top = Math.Round(Math.Min(scrH - ActualHeight - 20.0, topOffset));
            }
        }

        private int GetPhaseSeconds(PomodoroPhase phase)
        {
            if (phase == PomodoroPhase.ShortBreak) return Math.Max(60, _cfg.PomodoroShortBreakMin * 60);
            if (phase == PomodoroPhase.LongBreak) return Math.Max(60, _cfg.PomodoroLongBreakMin * 60);
            return Math.Max(60, _cfg.PomodoroFocusMin * 60);
        }

        public void ToggleStartPause()
        {
            if (_running)
            {
                _running = false;
                _tickTimer.Stop();
            }
            else
            {
                if (_remainingSec <= 0)
                {
                    _totalSec = GetPhaseSeconds(_phase);
                    _remainingSec = _totalSec;
                }
                _targetEndUtc = DateTime.UtcNow.AddSeconds(_remainingSec);
                _running = true;
                _tickTimer.Start();
            }
            UpdateVisualState();
        }

        public void ResetCurrentPhase()
        {
            _running = false;
            _tickTimer.Stop();
            _totalSec = GetPhaseSeconds(_phase);
            _remainingSec = _totalSec;
            UpdateVisualState();
        }

        public void SwitchPhase(PomodoroPhase next)
        {
            _running = false;
            _tickTimer.Stop();
            _phase = next;
            _totalSec = GetPhaseSeconds(_phase);
            _remainingSec = _totalSec;
            UpdateVisualState();
        }

        public void CycleNextPhase(bool completedNaturally)
        {
            _running = false;
            _tickTimer.Stop();
            if (_phase == PomodoroPhase.Focus)
            {
                if (completedNaturally) _completedCount++;
                _phase = (_completedCount > 0 && (_completedCount % 4) == 0 && completedNaturally)
                    ? PomodoroPhase.LongBreak
                    : PomodoroPhase.ShortBreak;
            }
            else if (_phase == PomodoroPhase.ShortBreak && !completedNaturally)
            {
                _phase = PomodoroPhase.LongBreak;
            }
            else
            {
                _phase = PomodoroPhase.Focus;
            }
            _totalSec = GetPhaseSeconds(_phase);
            _remainingSec = _totalSec;
            UpdateVisualState();
        }

        private void OnTimerTick(object sender, EventArgs e)
        {
            if (!_running) return;
            double secsLeft = (_targetEndUtc - DateTime.UtcNow).TotalSeconds;
            int nextRem = Math.Max(0, (int)Math.Ceiling(secsLeft));
            if (nextRem != _remainingSec)
            {
                _remainingSec = nextRem;
                UpdateVisualState();
            }
            if (secsLeft <= 0.05)
            {
                OnSessionCompleted();
            }
        }

        private void OnSessionCompleted()
        {
            try { SystemSounds.Asterisk.Play(); } catch { }
            CycleNextPhase(true);
            PulseCompletionCelebration();
        }

        private void PulseCompletionCelebration()
        {
            if (!IsVisible) return;
            BackEase ease = new BackEase { Amplitude = 0.45, EasingMode = EasingMode.EaseOut };
            TimeSpan dur = TimeSpan.FromMilliseconds(360);
            _popScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.09, 1.0, dur) { EasingFunction = ease });
            _popScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.09, 1.0, dur) { EasingFunction = ease });
        }

        private void UpdateVisualState()
        {
            Brush accentBr, fgBr, chipBr, pauseBr;
            string phaseLabel;
            if (_phase == PomodoroPhase.ShortBreak)
            {
                accentBr = ShortGradBr; fgBr = ShortFgBr; chipBr = ShortChipBr; pauseBr = ShortPauseBr;
                phaseLabel = string.Format("☕ 短休 {0}m", _cfg.PomodoroShortBreakMin);
            }
            else if (_phase == PomodoroPhase.LongBreak)
            {
                accentBr = LongGradBr; fgBr = LongFgBr; chipBr = LongChipBr; pauseBr = LongPauseBr;
                phaseLabel = string.Format("🌙 长休 {0}m", _cfg.PomodoroLongBreakMin);
            }
            else
            {
                accentBr = FocusGradBr; fgBr = FocusFgBr; chipBr = FocusChipBr; pauseBr = FocusPauseBr;
                phaseLabel = string.Format("🍅 专注 {0}m", _cfg.PomodoroFocusMin);
            }

            _ringArc.Stroke = accentBr;
            _modeText.Text = phaseLabel;
            _modeText.Foreground = fgBr;
            _modeChip.Background = chipBr;

            _countText.Text = "🍅 ×" + _completedCount.ToString();
            _timeText.Text = FormatTime(_remainingSec);

            _ringGlyph.Text = _running ? "⏸" : "▶";
            _ringGlyph.Margin = _running ? new Thickness(0) : new Thickness(1.5, 0, 0, 0);
            _playBtnText.Text = _running ? "暂停" : "开始";
            _playBtn.Background = _running ? pauseBr : accentBr;

            double progress = (_totalSec > 0) ? ((double)_remainingSec / _totalSec) : 1.0;
            UpdateProgressArc(Math.Max(0.0, Math.Min(1.0, progress)));
            if (StateUpdated != null) StateUpdated(_phase, _running, _remainingSec, _totalSec, _completedCount);
        }

        private void UpdateProgressArc(double frac)
        {
            if (frac <= 0.002)
            {
                _ringArc.Visibility = Visibility.Collapsed;
                return;
            }
            _ringArc.Visibility = Visibility.Visible;
            if (frac >= 0.998) frac = 0.998;

            double cx = 25.0;
            double cy = 25.0;
            double r = 22.0;
            double startRad = -Math.PI / 2.0;
            double sweepRad = frac * Math.PI * 2.0;
            double endRad = startRad + sweepRad;

            _ringArcSeg.Point = new Point(cx + r * Math.Cos(endRad), cy + r * Math.Sin(endRad));
            _ringArcSeg.IsLargeArc = (sweepRad > Math.PI);
        }

        public static string FormatTime(int sec)
        {
            if (sec < 0) sec = 0;
            int m = sec / 60;
            int s = sec % 60;
            return string.Format("{0:00}:{1:00}", m, s);
        }

        public void ApplyPreset(int focusMin, int shortMin, int longMin)
        {
            _cfg.PomodoroFocusMin = focusMin;
            _cfg.PomodoroShortBreakMin = shortMin;
            _cfg.PomodoroLongBreakMin = longMin;
            _cfg.Save();
            ResetCurrentPhase();
        }

        private void OnResizeStart(object sender, MouseButtonEventArgs e)
        {
            _resizing = true;
            _resizeGrip.Opacity = 1.0;
            Rect vr = GetVisualRectDip();
            _resizeStartVisW = vr.Width;
            _resizeStartVisH = vr.Height;
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            PresentationSource ps = PresentationSource.FromVisual(this);
            _resizeDpiX = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            _resizeDpiY = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
            _resizeStartScreenDip = new Point(pt.X / _resizeDpiX, pt.Y / _resizeDpiY);
            if (_glass.Visibility == Visibility.Visible) _glass.BeginFastMove();
            _resizeGrip.CaptureMouse();
            e.Handled = true;
        }

        private void OnResizeMove(object sender, MouseEventArgs e)
        {
            if (!_resizing) return;
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            double dx = (pt.X / _resizeDpiX) - _resizeStartScreenDip.X;
            double dy = (pt.Y / _resizeDpiY) - _resizeStartScreenDip.Y;

            double pad = ShadowPadCurrent;
            Rect prevVis = GetVisualRectDip();
            double candW = Math.Max(MinVisualW, Math.Min(MaxVisualW, _resizeStartVisW + dx));
            double candH = Math.Max(MinVisualH, Math.Min(MaxVisualH, _resizeStartVisH + dy));
            Rect desired = new Rect(prevVis.Left, prevVis.Top, candW, candH);
            if (_resolveSnapResize != null)
                desired = _resolveSnapResize(this, desired, prevVis, MinVisualW, MinVisualH);

            double newW = Math.Round(Math.Max(MinVisualW, Math.Min(MaxVisualW, desired.Width)) + pad * 2.0);
            double newH = Math.Round(Math.Max(MinVisualH, Math.Min(MaxVisualH, desired.Height)) + pad * 2.0);
            if (Math.Abs(newW - Width) >= 1.0 || Math.Abs(newH - Height) >= 1.0)
            {
                Width = newW;
                Height = newH;
                if (_glass.Visibility == Visibility.Visible)
                {
                    _glass.UpdateClipGeometry();
                    _glass.UpdateBackdropPosition(Left, Top);
                }
            }
        }

        private void OnResizeEnd(object sender, MouseButtonEventArgs e)
        {
            if (!_resizing) return;
            _resizing = false;
            _resizeGrip.Opacity = 0.28;
            _resizeGrip.ReleaseMouseCapture();
            if (_hideSnapGuides != null) _hideSnapGuides();
            if (_glass.Visibility == Visibility.Visible)
            {
                _glass.UpdateClipGeometry();
                _glass.EndFastMove(Left, Top);
            }
            Rect vr = GetVisualRectDip();
            _cfg.PomodoroWidth = Math.Round(vr.Width);
            _cfg.PomodoroHeight = Math.Round(vr.Height);
            _cfg.Save();
            e.Handled = true;
        }

        private void OnDragStart(object sender, MouseButtonEventArgs e)
        {
            if (_resizing) return;
            _dragging = true;
            _hoveringDockToSnap = false;
            _dragStartLeft = Left;
            _dragStartTop = Top;
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            PresentationSource ps = PresentationSource.FromVisual(this);
            _dragDpiX = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            _dragDpiY = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
            _dragStartScreenDip = new Point(pt.X / _dragDpiX, pt.Y / _dragDpiY);
            Topmost = true; // Float above windows while dragging so user can drop smoothly onto Dock
            if (_glass.Visibility == Visibility.Visible) _glass.BeginFastMove();
            CaptureMouse();
            e.Handled = true;
        }

        private void OnDragMove(object sender, MouseEventArgs e)
        {
            if (!_dragging) return;
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            double curX = pt.X / _dragDpiX;
            double curY = pt.Y / _dragDpiY;

            bool overDock = IsOverDockSnapZone(curX, curY);
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double nextL = Math.Round(Math.Max(-12, Math.Min(scrW - ActualWidth + 12, _dragStartLeft + (curX - _dragStartScreenDip.X))));
            double nextT = Math.Round(Math.Max(-12, Math.Min(scrH - ActualHeight + 12, _dragStartTop + (curY - _dragStartScreenDip.Y))));

            if (!overDock && _resolveSnapMove != null)
            {
                double pad = ShadowPadCurrent;
                Rect prevVis = GetVisualRectDip();
                Rect desiredVis = new Rect(nextL + pad, nextT + pad, prevVis.Width, prevVis.Height);
                Rect resolved = _resolveSnapMove(this, desiredVis, prevVis);
                nextL = Math.Round(resolved.Left - pad);
                nextT = Math.Round(resolved.Top - pad);
            }
            else if (overDock && _hideSnapGuides != null)
            {
                _hideSnapGuides();
            }

            if (nextL != Left || nextT != Top)
            {
                Left = nextL;
                Top = nextT;
                if (_glass.Visibility == Visibility.Visible) _glass.UpdateBackdropPosition(Left, Top);
            }
            SetDockSnapPreview(overDock);
        }

        private void OnDragEnd(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            if (_hideSnapGuides != null) _hideSnapGuides();
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            bool dropOnDock = _hoveringDockToSnap || IsOverDockSnapZone(pt.X / _dragDpiX, pt.Y / _dragDpiY);
            SetDockSnapPreview(false);
            _popScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _popScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _popScale.ScaleX = 1.0;
            _popScale.ScaleY = 1.0;
            BeginAnimation(UIElement.OpacityProperty, null);
            Opacity = 1.0;
            ReleaseMouseCapture();
            Topmost = false;
            if (_glass.Visibility == Visibility.Visible) _glass.EndFastMove(Left, Top);

            if (dropOnDock)
            {
                DockBackToBar();
            }
            else
            {
                EnsureDesktopOwnerBinding();
                SendToDesktopBottom();
                _cfg.PomodoroLeft = Left;
                _cfg.PomodoroTop = Top;
                _cfg.Save();
            }
            e.Handled = true;
        }

        private void OnRightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            ModernUi.AddMenuItem(menu, _running ? "⏸ 暂停倒计时" : "▶ 开始倒计时", delegate { ToggleStartPause(); });
            ModernUi.AddMenuItem(menu, "↺ 重置当前阶段", delegate { ResetCurrentPhase(); });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "🍅 切换到专注模式", delegate { SwitchPhase(PomodoroPhase.Focus); });
            ModernUi.AddMenuItem(menu, "☕ 切换到短休模式", delegate { SwitchPhase(PomodoroPhase.ShortBreak); });
            ModernUi.AddMenuItem(menu, "🌙 切换到长休模式", delegate { SwitchPhase(PomodoroPhase.LongBreak); });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "经典节奏（25 / 5 / 15 分钟）", delegate { ApplyPreset(25, 5, 15); });
            ModernUi.AddMenuItem(menu, "深度专注（45 / 10 / 20 分钟）", delegate { ApplyPreset(45, 10, 20); });
            ModernUi.AddMenuItem(menu, "轻快番茄（15 / 3 / 10 分钟）", delegate { ApplyPreset(15, 3, 10); });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, _cfg.PomodoroBorderless ? "切换：液态玻璃卡片样式" : "切换：无边框纯悬浮样式", delegate
            {
                _cfg.PomodoroBorderless = !_cfg.PomodoroBorderless;
                _cfg.Save();
                ApplyVisualStyle();
            });
            ModernUi.AddMenuItem(menu, "重置今日完成数", delegate { _completedCount = 0; UpdateVisualState(); });
            ModernUi.AddMenuItem(menu, "重置到默认位置与大小", delegate
            {
                _cfg.PomodoroLeft = -1;
                _cfg.PomodoroTop = -1;
                _cfg.PomodoroWidth = 0;
                _cfg.PomodoroHeight = 0;
                _cfg.Save();
                ApplyConfiguredSize();
                UpdateLayout();
                PositionWidget();
                if (_glass.Visibility == Visibility.Visible)
                {
                    _glass.UpdateClipGeometry();
                    _glass.UpdateBackdropPosition(Left, Top);
                }
            });
            ModernUi.AddMenuItem(menu, "📌 收回到 Dock 任务栏", delegate { DockBackToBar(); });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "关闭番茄时钟组件", delegate
            {
                _cfg.ShowPomodoroWidget = false;
                _cfg.Save();
                ForceHideImmediate();
                if (_onConfigChanged != null) _onConfigChanged();
            });
            menu.PlacementTarget = this;
            menu.IsOpen = true;
        }
    }
}

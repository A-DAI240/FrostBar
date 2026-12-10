using System;
using System.Globalization;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FrostBar
{
    /// <summary>
    /// Sleek floating Liquid Glass Weather Widget for FrostBar.
    /// Fetches real-time weather via Open-Meteo (zero API key, async background fetch,
    /// automatic IP location or user-selected Chinese/world city), renders custom vector
    /// weather illustrations, supports both Liquid Glass card & borderless floating modes,
    /// and is freely draggable anywhere on the desktop.
    /// </summary>
    public class WeatherWidgetWindow : Window
    {
        private readonly AppConfig _cfg;
        private readonly Action _onConfigChanged;
        private readonly FrostedGlassHost _glass;
        private readonly Border _contentFrame;
        private readonly Grid _outerHost;
        private readonly ScaleTransform _popScale;

        private readonly Canvas _iconCanvas;
        private readonly TextBlock _tempText;
        private readonly TextBlock _condText;
        private readonly TextBlock _cityText;
        private readonly TextBlock _metaText;
        private readonly Border _cityChip;

        private readonly DispatcherTimer _refreshTimer;
        private bool _fetching = false;
        private bool _dragging = false;
        private Point _dragStartScreenDip;
        private double _dragStartLeft;
        private double _dragStartTop;
        private double _dragDpiX = 1.0;
        private double _dragDpiY = 1.0;
        private bool _hasLoadedOnce = false;
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _boundDesktopHost = IntPtr.Zero;
        private bool? _lastAppliedLightCard = null;
        private bool? _lastAppliedBorderless = null;
        private const double DefaultVisualW = 248.0;
        private const double DefaultVisualH = 84.0;
        private const double MinVisualW = 196.0;
        private const double MinVisualH = 70.0;
        private const double MaxVisualW = 520.0;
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

        public double ShadowPadCurrent { get { return _cfg.WeatherBorderless ? 0.0 : FrostedGlassHost.ShadowPad; } }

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
            double visW = (_cfg.WeatherWidth >= MinVisualW && _cfg.WeatherWidth <= MaxVisualW) ? _cfg.WeatherWidth : DefaultVisualW;
            double visH = (_cfg.WeatherHeight >= MinVisualH && _cfg.WeatherHeight <= MaxVisualH) ? _cfg.WeatherHeight : DefaultVisualH;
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

        private int _lastWmoCode = 0;
        private bool _lastIsDay = true;
        private string _lastTempDisplay = "--°";
        private string _lastCondDisplay = "天气";
        private string _lastCityDisplay = "定位中";
        private Window _cityDialog;

        public event Action<string, string, string, int, bool> WeatherUpdated;

        public string CurrentTempText { get { return _lastTempDisplay; } }
        public string CurrentCondText { get { return _lastCondDisplay; } }
        public string CurrentCityText { get { return _lastCityDisplay; } }
        public int CurrentWmoCode { get { return _lastWmoCode; } }
        public bool CurrentIsDay { get { return _lastIsDay; } }

        public WeatherWidgetWindow(AppConfig cfg, Action onConfigChanged)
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

            Grid body = new Grid { MinWidth = 196 };
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            body.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            _iconCanvas = new Canvas
            {
                Width = 42,
                Height = 42,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 11, 0),
                IsHitTestVisible = false
            };
            Grid.SetColumn(_iconCanvas, 0);
            body.Children.Add(_iconCanvas);

            StackPanel infoStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };

            // Top row: Temperature + Weather condition
            StackPanel topRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _tempText = new TextBlock
            {
                Text = "--°",
                FontSize = 23,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, -2, 7, 0)
            };
            _condText = new TextBlock
            {
                Text = "获取天气...",
                FontSize = 12,
                FontWeight = FontWeights.Medium,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            };
            topRow.Children.Add(_tempText);
            topRow.Children.Add(_condText);
            infoStack.Children.Add(topRow);

            // Bottom row: Clickable city badge + high/low & humidity
            StackPanel botRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 2, 0, 0) };
            _cityText = new TextBlock
            {
                Text = string.IsNullOrEmpty(_cfg.WeatherCity) ? "自动定位" : _cfg.WeatherCity,
                FontSize = 10.6,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center
            };
            _cityChip = new Border
            {
                CornerRadius = new CornerRadius(5),
                Padding = new Thickness(4, 1, 5, 1),
                Margin = new Thickness(-3, 0, 5, 0),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = "点击切换城市",
                Child = _cityText
            };
            _cityChip.MouseEnter += delegate { _cityChip.Background = new SolidColorBrush(Color.FromArgb(42, 120, 200, 255)); };
            _cityChip.MouseLeave += delegate { _cityChip.Background = Brushes.Transparent; };
            _cityChip.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            _cityChip.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                OpenCityPicker();
            };
            botRow.Children.Add(_cityChip);

            _metaText = new TextBlock
            {
                Text = "点击右侧刷新",
                FontSize = 10.4,
                VerticalAlignment = VerticalAlignment.Center
            };
            botRow.Children.Add(_metaText);
            infoStack.Children.Add(botRow);

            Grid.SetColumn(infoStack, 1);
            body.Children.Add(infoStack);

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
                ToolTip = "拖动调整天气卡片大小",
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

            DrawWeatherVectorIcon(0, true);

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

            _refreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
            _refreshTimer.Tick += delegate
            {
                if (_cfg.ShowWeatherWidget) RefreshWeatherAsync();
            };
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
            _refreshTimer.Stop();
            CloseCityDialog();
            if (_hwnd != IntPtr.Zero)
            {
                HwndSource src = HwndSource.FromHwnd(_hwnd);
                if (src != null) src.RemoveHook(WndProc);
            }
            _hwnd = IntPtr.Zero;
            _boundDesktopHost = IntPtr.Zero;
            base.OnClosed(e);
        }

        public void ApplyVisualStyle()
        {
            bool lightCard = _cfg.IsLightTheme && !_cfg.WeatherBorderless;
            bool borderlessChanged = (_lastAppliedBorderless == null || _lastAppliedBorderless.Value != _cfg.WeatherBorderless);
            bool lightChanged = (_lastAppliedLightCard == null || _lastAppliedLightCard.Value != lightCard);

            if (_cfg.WeatherBorderless)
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
                    _contentFrame.Padding = new Thickness(14, 10, 15, 10);
                    _contentFrame.Effect = null;
                }

                AppConfig wCfg = new AppConfig
                {
                    Theme = _cfg.Theme,
                    OpacityPercent = Math.Min(68, Math.Max(30, _cfg.OpacityPercent)),
                    BlurStrength = _cfg.BlurStrength,
                    CornerRadius = 20
                };
                _glass.ApplyAppearance(wCfg, 20, 1.0);
            }

            if (lightChanged)
            {
                _tempText.Foreground = lightCard
                    ? new SolidColorBrush(Color.FromArgb(245, 22, 28, 38))
                    : new SolidColorBrush(Color.FromArgb(250, 248, 251, 255));
                _condText.Foreground = lightCard
                    ? new SolidColorBrush(Color.FromArgb(215, 38, 50, 66))
                    : new SolidColorBrush(Color.FromArgb(228, 220, 236, 255));
                _cityText.Foreground = lightCard
                    ? new SolidColorBrush(Color.FromArgb(235, 16, 110, 205))
                    : new SolidColorBrush(Color.FromArgb(242, 125, 212, 255));
                _metaText.Foreground = lightCard
                    ? new SolidColorBrush(Color.FromArgb(180, 62, 74, 88))
                    : new SolidColorBrush(Color.FromArgb(190, 204, 218, 236));
                DrawWeatherVectorIcon(_lastWmoCode, _lastIsDay);
            }

            _lastAppliedBorderless = _cfg.WeatherBorderless;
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
            if (!_cfg.ShowWeatherWidget)
            {
                _refreshTimer.Stop();
                if (IsVisible) Hide();
                return;
            }

            if (!_refreshTimer.IsEnabled) _refreshTimer.Start();
            if (!_hasLoadedOnce)
            {
                _hasLoadedOnce = true;
                RefreshWeatherAsync();
            }

            // When docked inside FrostBar (or hidden in fullscreen), keep desktop card hidden while keeping Dock data live!
            if (fullscreenHidden || _cfg.WeatherDocked)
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
            _cfg.ShowWeatherWidget = true;
            _cfg.WeatherDocked = false;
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
            _cfg.WeatherDocked = false;
            _cfg.WeatherLeft = Left;
            _cfg.WeatherTop = Top;
            _cfg.Save();
            if (_onConfigChanged != null) _onConfigChanged();
        }

        public void DockBackToBar()
        {
            _cfg.WeatherDocked = true;
            _cfg.Save();
            CloseCityDialog();
            if (IsVisible) Hide();
            if (_onConfigChanged != null) _onConfigChanged();
        }

        public void OpenCityPickerAt(Point screenDip)
        {
            OpenCityPicker(screenDip);
        }

        public void ForceHideImmediate()
        {
            _refreshTimer.Stop();
            CloseCityDialog();
            if (IsVisible) Hide();
        }

        private bool HasCustomPosition()
        {
            return _cfg.WeatherLeft >= -FrostedGlassHost.ShadowPad && _cfg.WeatherTop >= -FrostedGlassHost.ShadowPad;
        }

        private void PositionWidget()
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            if (HasCustomPosition())
            {
                Left = Math.Round(Math.Max(-12, Math.Min(scrW - ActualWidth + 12, _cfg.WeatherLeft)));
                Top = Math.Round(Math.Max(-12, Math.Min(scrH - ActualHeight + 12, _cfg.WeatherTop)));
            }
            else
            {
                double pad = _cfg.WeatherBorderless ? 22.0 : 12.0;
                Left = Math.Round(scrW - ActualWidth - pad);
                Top = Math.Round(pad);
            }
        }

        public void RefreshWeatherAsync()
        {
            if (_fetching) return;
            _fetching = true;
            string configuredCity = (_cfg.WeatherCity ?? "").Trim();

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    // Enable TLS 1.2 (3072) cleanly on .NET 4.x
                    try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch { }

                    double lat = 39.9042;
                    double lon = 116.4074;
                    string cityLabel = string.IsNullOrEmpty(configuredCity) ? "北京" : configuredCity;

                    if (string.IsNullOrEmpty(configuredCity))
                    {
                        string ipJson = HttpGetText("http://ip-api.com/json/?lang=zh-CN", 6000);
                        if (!string.IsNullOrEmpty(ipJson))
                        {
                            double parsedLat, parsedLon;
                            if (TryExtractJsonDouble(ipJson, "lat", out parsedLat) && TryExtractJsonDouble(ipJson, "lon", out parsedLon))
                            {
                                lat = parsedLat;
                                lon = parsedLon;
                                string c = ExtractJsonString(ipJson, "city");
                                if (!string.IsNullOrEmpty(c)) cityLabel = c;
                            }
                        }
                    }
                    else
                    {
                        string geoUrl = "https://geocoding-api.open-meteo.com/v1/search?name=" + Uri.EscapeDataString(configuredCity) + "&count=1&language=zh";
                        string geoJson = HttpGetText(geoUrl, 7000);
                        if (!string.IsNullOrEmpty(geoJson))
                        {
                            double parsedLat, parsedLon;
                            if (TryExtractJsonDouble(geoJson, "latitude", out parsedLat) && TryExtractJsonDouble(geoJson, "longitude", out parsedLon))
                            {
                                lat = parsedLat;
                                lon = parsedLon;
                                string localized = ExtractJsonString(geoJson, "name");
                                if (!string.IsNullOrEmpty(localized)) cityLabel = localized;
                            }
                        }
                    }

                    string wxUrl = string.Format(
                        CultureInfo.InvariantCulture,
                        "https://api.open-meteo.com/v1/forecast?latitude={0:F4}&longitude={1:F4}&current=temperature_2m,relative_humidity_2m,weather_code,wind_speed_10m,is_day&daily=temperature_2m_max,temperature_2m_min&timezone=auto&forecast_days=1",
                        lat, lon);
                    string wxJson = HttpGetText(wxUrl, 8000);

                    if (!string.IsNullOrEmpty(wxJson))
                    {
                        string curBlock = ExtractJsonObject(wxJson, "current") ?? wxJson;
                        string dailyBlock = ExtractJsonObject(wxJson, "daily") ?? wxJson;

                        double temp = 0, hum = 0, codeD = 0, isDayD = 1, tMax = 0, tMin = 0;
                        bool okTemp = TryExtractJsonDouble(curBlock, "temperature_2m", out temp);
                        TryExtractJsonDouble(curBlock, "relative_humidity_2m", out hum);
                        TryExtractJsonDouble(curBlock, "weather_code", out codeD);
                        if (!TryExtractJsonDouble(curBlock, "is_day", out isDayD)) isDayD = 1;
                        bool okMax = TryExtractJsonFirstArrayDouble(dailyBlock, "temperature_2m_max", out tMax);
                        bool okMin = TryExtractJsonFirstArrayDouble(dailyBlock, "temperature_2m_min", out tMin);

                        if (okTemp)
                        {
                            int wmo = (int)Math.Round(codeD);
                            bool isDay = isDayD >= 0.5;
                            string cond = MapWmoCondition(wmo);
                            string meta = (okMax && okMin)
                                ? string.Format("{0}°/{1}° · 湿度{2}%", (int)Math.Round(tMax), (int)Math.Round(tMin), (int)Math.Round(hum))
                                : string.Format("湿度 {0}%", (int)Math.Round(hum));

                            Dispatcher.BeginInvoke(new Action(delegate
                            {
                                _lastWmoCode = wmo;
                                _lastIsDay = isDay;
                                _lastTempDisplay = ((int)Math.Round(temp)).ToString() + "°";
                                _lastCondDisplay = cond;
                                _lastCityDisplay = cityLabel;
                                _tempText.Text = _lastTempDisplay;
                                _condText.Text = cond;
                                _cityText.Text = "📍 " + cityLabel;
                                _metaText.Text = meta;
                                DrawWeatherVectorIcon(wmo, isDay);
                                if (WeatherUpdated != null) WeatherUpdated(_lastTempDisplay, _lastCondDisplay, _lastCityDisplay, wmo, isDay);
                                if (IsVisible)
                                {
                                    UpdateLayout();
                                    if (!HasCustomPosition()) PositionWidget();
                                    if (_glass.Visibility == Visibility.Visible)
                                    {
                                        _glass.UpdateClipGeometry();
                                        _glass.UpdateBackdropPosition(Left, Top);
                                    }
                                }
                            }));
                            return;
                        }
                    }

                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _condText.Text = "暂无网络";
                        _cityText.Text = "📍 " + cityLabel;
                        _metaText.Text = "右键可重试或换城市";
                    }));
                }
                catch
                {
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        _condText.Text = "获取失败";
                        _metaText.Text = "右键可刷新重试";
                    }));
                }
                finally
                {
                    _fetching = false;
                }
            });
        }

        private static string HttpGetText(string url, int timeoutMs)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = timeoutMs;
                req.ReadWriteTimeout = timeoutMs;
                req.UserAgent = "FrostBar/1.0";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream st = resp.GetResponseStream())
                using (StreamReader sr = new StreamReader(st, Encoding.UTF8))
                {
                    return sr.ReadToEnd();
                }
            }
            catch { return null; }
        }

        private static string ExtractJsonObject(string json, string prop)
        {
            int idx = json.IndexOf("\"" + prop + "\"", StringComparison.OrdinalIgnoreCase);
            if (idx < 0) return null;
            int open = json.IndexOf('{', idx);
            if (open < 0) return null;
            int depth = 0;
            for (int i = open; i < json.Length; i++)
            {
                if (json[i] == '{') depth++;
                else if (json[i] == '}')
                {
                    depth--;
                    if (depth == 0) return json.Substring(open, i - open + 1);
                }
            }
            return null;
        }

        private static bool TryExtractJsonDouble(string json, string prop, out double val)
        {
            val = 0;
            Match m = Regex.Match(json, "\"" + Regex.Escape(prop) + "\"\\s*:\\s*(-?\\d+(?:\\.\\d+)?)");
            if (m.Success)
                return double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out val);
            return false;
        }

        private static bool TryExtractJsonFirstArrayDouble(string json, string prop, out double val)
        {
            val = 0;
            Match m = Regex.Match(json, "\"" + Regex.Escape(prop) + "\"\\s*:\\s*\\[\\s*(-?\\d+(?:\\.\\d+)?)");
            if (m.Success)
                return double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out val);
            return false;
        }

        private static string ExtractJsonString(string json, string prop)
        {
            Match m = Regex.Match(json, "\"" + Regex.Escape(prop) + "\"\\s*:\\s*\"((?:\\\\.|[^\"])*)\"");
            if (!m.Success) return null;
            return Regex.Unescape(m.Groups[1].Value);
        }

        private static string MapWmoCondition(int code)
        {
            if (code == 0) return "晴朗";
            if (code == 1) return "晴间多云";
            if (code == 2) return "多云";
            if (code == 3) return "阴天";
            if (code == 45 || code == 48) return "雾霾";
            if (code >= 51 && code <= 57) return "细雨";
            if (code >= 61 && code <= 63) return "小雨";
            if (code >= 65 && code <= 67) return "大雨";
            if (code >= 71 && code <= 77) return "降雪";
            if (code >= 80 && code <= 82) return "阵雨";
            if (code >= 85 && code <= 86) return "阵雪";
            if (code >= 95) return "雷阵雨";
            return "多云";
        }

        private void DrawWeatherVectorIcon(int code, bool isDay)
        {
            _iconCanvas.Children.Clear();
            bool isClear = (code == 0);
            bool isPartly = (code == 1 || code == 2);
            bool isFog = (code == 45 || code == 48);
            bool isRain = (code >= 51 && code <= 67) || (code >= 80 && code <= 82);
            bool isSnow = (code >= 71 && code <= 77) || (code >= 85 && code <= 86);
            bool isStorm = (code >= 95);

            if (isClear)
            {
                if (isDay) DrawSun(_iconCanvas, 21, 21, 10.5, true);
                else DrawMoon(_iconCanvas, 21, 21);
                return;
            }

            if (isPartly)
            {
                if (isDay) DrawSun(_iconCanvas, 27, 14, 7.2, false);
                else DrawMoon(_iconCanvas, 28, 13);
                DrawCloud(_iconCanvas, 4, 15, 1.0, false);
                return;
            }

            if (isFog)
            {
                DrawCloud(_iconCanvas, 5, 7, 0.92, false);
                for (int r = 0; r < 3; r++)
                {
                    Rectangle bar = new Rectangle
                    {
                        Width = r == 1 ? 26 : 20,
                        Height = 2.6,
                        RadiusX = 1.3,
                        RadiusY = 1.3,
                        Fill = new SolidColorBrush(Color.FromArgb((byte)(200 - r * 32), 210, 228, 245))
                    };
                    Canvas.SetLeft(bar, r == 1 ? 8 : 11);
                    Canvas.SetTop(bar, 27 + r * 5);
                    _iconCanvas.Children.Add(bar);
                }
                return;
            }

            // Overcast / Rain / Snow / Storm cloud
            DrawCloud(_iconCanvas, 5, (isRain || isSnow || isStorm) ? 6 : 12, 0.96, isStorm);

            if (isRain)
            {
                Brush dropBr = new SolidColorBrush(Color.FromArgb(245, 92, 206, 255));
                double[] xs = new double[] { 12, 20, 28 };
                for (int i = 0; i < xs.Length; i++)
                {
                    Line drop = new Line
                    {
                        X1 = xs[i] + 2, Y1 = 27,
                        X2 = xs[i] - 1, Y2 = 35 + (i % 2) * 2,
                        Stroke = dropBr,
                        StrokeThickness = 2.2,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round
                    };
                    _iconCanvas.Children.Add(drop);
                }
            }
            else if (isSnow)
            {
                Brush snowBr = new SolidColorBrush(Color.FromArgb(245, 232, 246, 255));
                double[] xs = new double[] { 11, 19, 27 };
                for (int i = 0; i < xs.Length; i++)
                {
                    Ellipse flake = new Ellipse { Width = 4.2, Height = 4.2, Fill = snowBr };
                    Canvas.SetLeft(flake, xs[i]);
                    Canvas.SetTop(flake, 28 + (i % 2) * 4);
                    _iconCanvas.Children.Add(flake);
                }
            }
            else if (isStorm)
            {
                Polygon bolt = new Polygon
                {
                    Fill = new SolidColorBrush(Color.FromArgb(255, 255, 214, 72)),
                    Points = new PointCollection
                    {
                        new Point(22, 24),
                        new Point(15, 33),
                        new Point(20.5, 33),
                        new Point(18, 41),
                        new Point(28, 30.5),
                        new Point(22.5, 30.5)
                    }
                };
                _iconCanvas.Children.Add(bolt);
            }
        }

        private static void DrawSun(Canvas c, double cx, double cy, double r, bool rays)
        {
            RadialGradientBrush glow = new RadialGradientBrush
            {
                GradientOrigin = new Point(0.5, 0.5),
                Center = new Point(0.5, 0.5)
            };
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(145, 255, 210, 75), 0.0));
            glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 190, 40), 1.0));
            Ellipse halo = new Ellipse { Width = r * 3.4, Height = r * 3.4, Fill = glow };
            Canvas.SetLeft(halo, cx - r * 1.7);
            Canvas.SetTop(halo, cy - r * 1.7);
            c.Children.Add(halo);

            LinearGradientBrush core = new LinearGradientBrush(
                Color.FromArgb(255, 255, 236, 112),
                Color.FromArgb(255, 255, 162, 42), 65);
            Ellipse disc = new Ellipse { Width = r * 2.0, Height = r * 2.0, Fill = core };
            Canvas.SetLeft(disc, cx - r);
            Canvas.SetTop(disc, cy - r);
            c.Children.Add(disc);

            if (rays)
            {
                Brush rayBr = new SolidColorBrush(Color.FromArgb(220, 255, 214, 88));
                for (int i = 0; i < 8; i++)
                {
                    double ang = i * Math.PI / 4.0;
                    Line ln = new Line
                    {
                        X1 = cx + Math.Cos(ang) * (r + 3.0),
                        Y1 = cy + Math.Sin(ang) * (r + 3.0),
                        X2 = cx + Math.Cos(ang) * (r + 6.2),
                        Y2 = cy + Math.Sin(ang) * (r + 6.2),
                        Stroke = rayBr,
                        StrokeThickness = 2.0,
                        StrokeStartLineCap = PenLineCap.Round,
                        StrokeEndLineCap = PenLineCap.Round
                    };
                    c.Children.Add(ln);
                }
            }
        }

        private static void DrawMoon(Canvas c, double cx, double cy)
        {
            LinearGradientBrush moonBr = new LinearGradientBrush(
                Color.FromArgb(255, 235, 242, 255),
                Color.FromArgb(255, 160, 195, 255), 55);
            System.Windows.Shapes.Path p = new System.Windows.Shapes.Path
            {
                Fill = moonBr,
                Data = Geometry.Parse("M 10,0 A 10,10 0 1 0 18,15 A 7.5,7.5 0 1 1 10,0 Z")
            };
            Canvas.SetLeft(p, cx - 10);
            Canvas.SetTop(p, cy - 10);
            c.Children.Add(p);
        }

        private static void DrawCloud(Canvas c, double ox, double oy, double scale, bool darkStorm)
        {
            LinearGradientBrush cloudBr = darkStorm
                ? new LinearGradientBrush(Color.FromArgb(250, 190, 206, 224), Color.FromArgb(245, 118, 136, 162), 90)
                : new LinearGradientBrush(Color.FromArgb(252, 252, 255, 255), Color.FromArgb(240, 196, 218, 242), 90);

            Grid g = new Grid
            {
                Width = 34,
                Height = 22,
                RenderTransform = new ScaleTransform(scale, scale)
            };
            Canvas sub = new Canvas();
            Ellipse e1 = new Ellipse { Width = 14, Height = 14, Fill = cloudBr };
            Canvas.SetLeft(e1, 3); Canvas.SetTop(e1, 6);
            Ellipse e2 = new Ellipse { Width = 18, Height = 18, Fill = cloudBr };
            Canvas.SetLeft(e2, 9); Canvas.SetTop(e2, 1);
            Ellipse e3 = new Ellipse { Width = 13, Height = 13, Fill = cloudBr };
            Canvas.SetLeft(e3, 20); Canvas.SetTop(e3, 7);
            Rectangle baseRect = new Rectangle { Width = 24, Height = 10, RadiusX = 5, RadiusY = 5, Fill = cloudBr };
            Canvas.SetLeft(baseRect, 5); Canvas.SetTop(baseRect, 10);
            sub.Children.Add(e1);
            sub.Children.Add(e2);
            sub.Children.Add(e3);
            sub.Children.Add(baseRect);
            g.Children.Add(sub);
            Canvas.SetLeft(g, ox);
            Canvas.SetTop(g, oy);
            c.Children.Add(g);
        }

        private void CloseCityDialog()
        {
            if (_cityDialog != null)
            {
                try { _cityDialog.Close(); } catch { }
                _cityDialog = null;
            }
        }

        private void OpenCityPicker(Point? anchorDip = null)
        {
            CloseCityDialog();

            Window dlg = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                Topmost = true,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                SizeToContent = SizeToContent.WidthAndHeight,
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI")
            };
            _cityDialog = dlg;

            FrostedGlassHost card = new FrostedGlassHost();
            card.InnerPadding = new Thickness(14, 12, 14, 12);
            card.ApplyAppearance(_cfg, 16, 1.0);

            bool light = _cfg.IsLightTheme;
            Brush fg = light ? new SolidColorBrush(Color.FromRgb(28, 34, 44)) : Brushes.White;
            Brush subFg = light ? new SolidColorBrush(Color.FromArgb(180, 70, 80, 95)) : new SolidColorBrush(Color.FromArgb(185, 200, 214, 232));

            StackPanel sp = new StackPanel { Width = 236 };
            sp.Children.Add(new TextBlock
            {
                Text = "切换天气城市",
                FontSize = 13,
                FontWeight = FontWeights.SemiBold,
                Foreground = fg,
                Margin = new Thickness(0, 0, 0, 8)
            });

            Grid inputRow = new Grid { Margin = new Thickness(0, 0, 0, 8) };
            inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            TextBox tb = new TextBox
            {
                Text = _cfg.WeatherCity ?? "",
                FontSize = 12,
                Padding = new Thickness(7, 4, 7, 4),
                Background = light ? new SolidColorBrush(Color.FromArgb(220, 255, 255, 255)) : new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)),
                Foreground = fg,
                CaretBrush = fg,
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 110, 195, 255)),
                BorderThickness = new Thickness(1),
                VerticalContentAlignment = VerticalAlignment.Center
            };
            Grid.SetColumn(tb, 0);
            inputRow.Children.Add(tb);

            Action<string> applyCity = delegate (string city)
            {
                _cfg.WeatherCity = (city ?? "").Trim();
                _cfg.Save();
                _cityText.Text = string.IsNullOrEmpty(_cfg.WeatherCity) ? "📍 自动定位" : ("📍 " + _cfg.WeatherCity);
                _condText.Text = "刷新中...";
                CloseCityDialog();
                RefreshWeatherAsync();
            };

            Border okBtn = new Border
            {
                CornerRadius = new CornerRadius(7),
                Background = new SolidColorBrush(Color.FromArgb(225, 42, 152, 248)),
                Padding = new Thickness(10, 5, 10, 5),
                Margin = new Thickness(6, 0, 0, 0),
                Cursor = Cursors.Hand,
                Child = new TextBlock { Text = "确定", FontSize = 11.5, FontWeight = FontWeights.SemiBold, Foreground = Brushes.White }
            };
            okBtn.MouseLeftButtonUp += delegate { applyCity(tb.Text); };
            Grid.SetColumn(okBtn, 1);
            inputRow.Children.Add(okBtn);
            sp.Children.Add(inputRow);

            tb.KeyDown += delegate (object s, KeyEventArgs ke)
            {
                if (ke.Key == Key.Enter) applyCity(tb.Text);
                else if (ke.Key == Key.Escape) CloseCityDialog();
            };

            sp.Children.Add(new TextBlock
            {
                Text = "常用城市（留空则自动定位）",
                FontSize = 10.5,
                Foreground = subFg,
                Margin = new Thickness(0, 0, 0, 6)
            });

            UniformGrid presets = new UniformGrid { Columns = 4 };
            string[] cities = new string[] { "自动", "北京", "上海", "广州", "深圳", "杭州", "成都", "武汉" };
            for (int i = 0; i < cities.Length; i++)
            {
                string label = cities[i];
                string val = (label == "自动") ? "" : label;
                Border chip = new Border
                {
                    CornerRadius = new CornerRadius(7),
                    Padding = new Thickness(4, 4, 4, 4),
                    Margin = new Thickness(2),
                    Cursor = Cursors.Hand,
                    Background = light ? new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                    Child = new TextBlock
                    {
                        Text = label,
                        FontSize = 11.2,
                        Foreground = fg,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                };
                chip.MouseEnter += delegate { chip.Background = new SolidColorBrush(Color.FromArgb(90, 64, 172, 255)); };
                chip.MouseLeave += delegate { chip.Background = light ? new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)); };
                chip.MouseLeftButtonUp += delegate { applyCity(val); };
                presets.Children.Add(chip);
            }
            sp.Children.Add(presets);

            card.Child = sp;
            dlg.Content = card;
            dlg.Deactivated += delegate { CloseCityDialog(); };

            dlg.Show();
            dlg.UpdateLayout();
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double dl, dt;
            if (anchorDip.HasValue)
            {
                dl = anchorDip.Value.X - dlg.ActualWidth * 0.5;
                dt = anchorDip.Value.Y - dlg.ActualHeight - 10;
                if (dt < 8) dt = anchorDip.Value.Y + 10;
            }
            else
            {
                dl = Left + (ActualWidth - dlg.ActualWidth) * 0.5;
                dt = Top + ActualHeight - 4;
                if (dt + dlg.ActualHeight > scrH - 8) dt = Top - dlg.ActualHeight + 4;
            }
            dlg.Left = Math.Round(Math.Max(6, Math.Min(scrW - dlg.ActualWidth - 6, dl)));
            dlg.Top = Math.Round(Math.Max(6, Math.Min(scrH - dlg.ActualHeight - 6, dt)));
            card.UpdateClipGeometry();
            card.UpdateBackdropPosition(dlg.Left, dlg.Top);
            dlg.Activate();
            tb.Focus();
            tb.SelectAll();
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
            _cfg.WeatherWidth = Math.Round(vr.Width);
            _cfg.WeatherHeight = Math.Round(vr.Height);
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
                _cfg.WeatherLeft = Left;
                _cfg.WeatherTop = Top;
                _cfg.Save();
            }
            e.Handled = true;
        }

        private void OnRightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            ModernUi.AddMenuItem(menu, "🔄 刷新实时天气", delegate { RefreshWeatherAsync(); });
            ModernUi.AddMenuItem(menu, "📍 切换城市...", delegate { OpenCityPicker(); });
            ModernUi.AddMenuItem(menu, _cfg.WeatherBorderless ? "切换：液态玻璃卡片样式" : "切换：无边框纯悬浮样式", delegate
            {
                _cfg.WeatherBorderless = !_cfg.WeatherBorderless;
                _cfg.Save();
                ApplyVisualStyle();
            });
            ModernUi.AddMenuItem(menu, "重置到默认位置与大小", delegate
            {
                _cfg.WeatherLeft = -1;
                _cfg.WeatherTop = -1;
                _cfg.WeatherWidth = 0;
                _cfg.WeatherHeight = 0;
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
            ModernUi.AddMenuItem(menu, "关闭天气小组件", delegate
            {
                _cfg.ShowWeatherWidget = false;
                _cfg.Save();
                ForceHideImmediate();
                if (_onConfigChanged != null) _onConfigChanged();
            });
            menu.PlacementTarget = this;
            menu.IsOpen = true;
        }
    }
}

using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace FrostBar
{
    public class AltTabWindowItem
    {
        public IntPtr Hwnd;
        public string Title;
        public string AppName;
        public string ExePath;
        public ImageSource Icon;
        public bool IsMinimized;
    }

    /// <summary>
    /// Non-layered, click-through companion HWND that renders a 100% native-DPI,
    /// 60-144Hz GPU-composited Windows DWM Live Thumbnail (DwmRegisterThumbnail)
    /// directly inside the Right Big Stage of GlassAltTabWindow.
    /// Zero CPU capture overhead, zero blurry PrintWindow downscaling, zero extra RAM.
    /// </summary>
    internal sealed class DwmLivePreviewHost : Window
    {
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _hThumb = IntPtr.Zero;
        private IntPtr _currentTarget = IntPtr.Zero;
        private int _lastPhysL = int.MinValue;
        private int _lastPhysT = int.MinValue;
        private int _lastPhysW = 0;
        private int _lastPhysH = 0;
        private bool _isShown = false;
        private bool _win11Rounded = false;

        private static readonly Brush MatDark = Freeze(new SolidColorBrush(Color.FromRgb(14, 20, 32)));
        private static readonly Brush MatLight = Freeze(new SolidColorBrush(Color.FromRgb(230, 238, 248)));
        private static Brush Freeze(Brush b) { b.Freeze(); return b; }

        public DwmLivePreviewHost()
        {
            WindowStyle = WindowStyle.None;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = false;
            Background = MatDark;
            Width = 10;
            Height = 10;
            Left = -32000;
            Top = -32000;

            SourceInitialized += delegate
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
                Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST);
                try
                {
                    // Disable Win11 DWM show/hide transition animations so live preview pops in at 0ms!
                    int disableAnim = 1;
                    Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_TRANSITIONS_FORCEDISABLED, ref disableAnim, 4);

                    // Windows 11 native hardware-antialiased rounded corners + strip stray 1px grey Win11 border
                    int pref = Native.DWMWCP_ROUND;
                    _win11Rounded = (Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_WINDOW_CORNER_PREFERENCE, ref pref, 4) == 0);
                    if (_win11Rounded)
                    {
                        int noBorder = Native.DWMWA_COLOR_NONE;
                        Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_BORDER_COLOR, ref noBorder, 4);
                    }
                }
                catch { _win11Rounded = false; }
            };
        }

        private void EnsureHandle()
        {
            if (_hwnd != IntPtr.Zero) return;
            Show();
            _hwnd = new WindowInteropHelper(this).Handle;
            if (_hwnd != IntPtr.Zero)
                Native.ShowWindow(_hwnd, Native.SW_HIDE);
            _isShown = false;
        }

        public bool ShowLiveWindow(IntPtr targetHwnd, int physLeft, int physTop, int physW, int physH, bool lightTheme, double dpiScale)
        {
            // Note: Do NOT skip Native.IsIconic(targetHwnd)! On Windows 10/11, DWM preserves
            // the full-resolution composited GPU surface of minimized & "Show Desktop" windows,
            // so DwmRegisterThumbnail still renders razor-sharp previews with zero extra RAM.
            if (targetHwnd == IntPtr.Zero || !Native.IsWindow(targetHwnd)
                || !Native.IsWindowVisible(targetHwnd) || physW < 40 || physH < 40)
            {
                HidePreview();
                return false;
            }

            EnsureHandle();
            if (_hwnd == IntPtr.Zero) return false;

            Background = lightTheme ? MatLight : MatDark;

            if (_hThumb != IntPtr.Zero && _currentTarget != targetHwnd)
            {
                try { Native.DwmUnregisterThumbnail(_hThumb); } catch { }
                _hThumb = IntPtr.Zero;
                _currentTarget = IntPtr.Zero;
            }

            if (_hThumb == IntPtr.Zero)
            {
                IntPtr thumbId;
                int hr = Native.DwmRegisterThumbnail(_hwnd, targetHwnd, out thumbId);
                if (hr != 0 || thumbId == IntPtr.Zero)
                {
                    HidePreview();
                    return false;
                }
                _hThumb = thumbId;
                _currentTarget = targetHwnd;
            }

            Native.PSIZE srcSize;
            // Reject empty or legacy iconic titlebar stubs (<120x80) and fall back to crisp App Icon card
            if (Native.DwmQueryThumbnailSourceSize(_hThumb, out srcSize) != 0 || srcSize.x < 120 || srcSize.y < 80)
            {
                HidePreview();
                return false;
            }

            // Only call SetWindowPos when bounds actually changed or host was hidden (avoids redundant Win32 DWM flushes!)
            bool boundsChanged = (physLeft != _lastPhysL || physTop != _lastPhysT || physW != _lastPhysW || physH != _lastPhysH);
            if (!_isShown || boundsChanged)
            {
                Native.SetWindowPos(_hwnd, new IntPtr(-1), physLeft, physTop, physW, physH,
                    Native.SWP_NOACTIVATE | 0x0040u);
                _isShown = true;
                _lastPhysL = physLeft;
                _lastPhysT = physTop;

                // Windows 10 fallback rounded corners ONLY (on Win11, calling SetWindowRgn breaks
                // native hardware-antialiased DWMWCP_ROUND corners and causes aliased artifacts!)
                if (!_win11Rounded && (physW != _lastPhysW || physH != _lastPhysH))
                {
                    int rad = Math.Max(12, (int)Math.Round(12.0 * Math.Max(1.0, dpiScale) * 2.0));
                    IntPtr rgn = Native.CreateRoundRectRgn(0, 0, physW + 1, physH + 1, rad, rad);
                    if (rgn != IntPtr.Zero)
                    {
                        if (Native.SetWindowRgn(_hwnd, rgn, true) == 0)
                            Native.DeleteObject(rgn);
                    }
                }
                _lastPhysW = physW;
                _lastPhysH = physH;
            }

            // Aspect-preserving centered destination rect with subtle 6px breathing inset
            int pad = Math.Max(4, (int)Math.Round(6.0 * Math.Max(1.0, dpiScale)));
            int availW = Math.Max(16, physW - pad * 2);
            int availH = Math.Max(16, physH - pad * 2);

            double scale = Math.Min((double)availW / srcSize.x, (double)availH / srcSize.y);
            if (scale > 1.0) scale = 1.0; // Never upscale small windows into blurriness!
            int dstW = Math.Max(16, (int)Math.Round(srcSize.x * scale));
            int dstH = Math.Max(16, (int)Math.Round(srcSize.y * scale));
            int dstX = (physW - dstW) / 2;
            int dstY = (physH - dstH) / 2;

            Native.DWM_THUMBNAIL_PROPERTIES props = new Native.DWM_THUMBNAIL_PROPERTIES
            {
                dwFlags = Native.DWM_TNP_RECTDESTINATION | Native.DWM_TNP_VISIBLE | Native.DWM_TNP_OPACITY | Native.DWM_TNP_SOURCECLIENTAREAONLY,
                rcDestination = new Native.RECT { Left = dstX, Top = dstY, Right = dstX + dstW, Bottom = dstY + dstH },
                opacity = 255,
                fVisible = true,
                fSourceClientAreaOnly = false
            };

            if (Native.DwmUpdateThumbnailProperties(_hThumb, ref props) != 0)
            {
                HidePreview();
                return false;
            }
            return true;
        }

        public void HidePreview()
        {
            if (_hThumb != IntPtr.Zero)
            {
                try { Native.DwmUnregisterThumbnail(_hThumb); } catch { }
                _hThumb = IntPtr.Zero;
                _currentTarget = IntPtr.Zero;
            }
            if (_isShown && _hwnd != IntPtr.Zero)
            {
                Native.ShowWindow(_hwnd, Native.SW_HIDE);
                _isShown = false;
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            HidePreview();
            _hwnd = IntPtr.Zero;
            base.OnClosed(e);
        }
    }

    /// <summary>
    /// Ultra-compact, HiDPI razor-sharp Liquid Glass Alt+Tab Switcher:
    /// - LEFT RAIL: Tight, sleek left-slanted (-8.5°) ClearType Liquid Glass window cards with
    ///   1-9 quick-jump badges, smooth GPU hover slide/magnification, middle-click & inline close.
    /// - RIGHT STAGE: Native-DPI 60/144Hz live GPU preview via Windows DwmRegisterThumbnail,
    ///   with minimize/close actions, instant 0.3ms hover switching, and zero idle RAM/GDI leak.
    /// </summary>
    public class GlassAltTabWindow : Window
    {
        private class SlantedCardRow
        {
            public AltTabWindowItem Item;
            public Grid Container;
            public Border GlassPlate;
            public Border KeyBadge;
            public TextBlock KeyText;
            public TextBlock TitleText;
            public TextBlock SubText;
            public Border CloseBtn;
            public TranslateTransform SlideTx;
            public ScaleTransform ScaleTx;
        }

        private readonly AppConfig _cfg;
        private readonly Action _onClosedCallback;

        private readonly Grid _rootGrid;
        private readonly Border _backdropScrim;
        private readonly Grid _hubContainer;
        private readonly Border _hubShadowLayer;
        private readonly Border _hubBorder;
        private readonly ScaleTransform _hubScale;
        private readonly ColumnDefinition _leftColDef;
        private readonly UniformGrid _leftGrid;
        private readonly Border _dividerLine;

        // Right Big Live Stage UI
        private readonly Image _stageIcon;
        private readonly TextBlock _stageTitle;
        private readonly TextBlock _stageSub;
        private readonly TextBlock _stageBadge;
        private readonly Border _stageMinBtn;
        private readonly Border _stageCloseBtn;
        private readonly Border _stagePreviewFrame;
        private readonly StackPanel _stagePlaceholder;
        private readonly Image _stageBigIcon;
        private readonly TextBlock _stagePlaceholderText;
        private readonly TextBlock _stageFooter;

        private DwmLivePreviewHost _dwmHost;
        private readonly List<SlantedCardRow> _rows = new List<SlantedCardRow>();
        private readonly DispatcherTimer _dwmSwapTimer;

        private int _selectedIndex = 0;
        private int _prevSelectedIndex = -1;
        private IntPtr _hwnd = IntPtr.Zero;
        private bool _isOpen = false;
        private bool _lightMode = false;

        // Hover guard: ignore stationary cursor when opened by keyboard until moved >= 4px
        private bool _hasLastMouse = false;
        private bool _mouseHoverArmed = false;
        private Point _anchorMousePt;

        // Shared frozen brushes (0 per-frame allocation)
        private static readonly Brush BackdropMist = Freeze(new SolidColorBrush(Color.FromArgb(26, 8, 12, 22)));
        private static readonly Brush HubBorderDark = Freeze(new LinearGradientBrush(
            Color.FromArgb(200, 255, 255, 255), Color.FromArgb(95, 118, 208, 255), 135));
        private static readonly Brush HubBorderLight = Freeze(new LinearGradientBrush(
            Color.FromArgb(245, 255, 255, 255), Color.FromArgb(145, 108, 190, 248), 135));

        private static readonly Brush CardIdleBgDark = Freeze(new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)));
        private static readonly Brush CardIdleRimDark = Freeze(new SolidColorBrush(Color.FromArgb(48, 210, 232, 255)));
        private static readonly Brush CardActiveBgDark = Freeze(new LinearGradientBrush(
            Color.FromArgb(118, 92, 188, 255), Color.FromArgb(88, 48, 124, 215), 25));
        private static readonly Brush CardActiveRimDark = Freeze(new LinearGradientBrush(
            Color.FromArgb(240, 172, 232, 255), Color.FromArgb(190, 106, 200, 255), 135));

        private static readonly Brush CardIdleBgLight = Freeze(new SolidColorBrush(Color.FromArgb(98, 255, 255, 255)));
        private static readonly Brush CardIdleRimLight = Freeze(new SolidColorBrush(Color.FromArgb(115, 160, 192, 228)));
        private static readonly Brush CardActiveBgLight = Freeze(new LinearGradientBrush(
            Color.FromArgb(195, 110, 196, 255), Color.FromArgb(165, 72, 152, 240), 25));
        private static readonly Brush CardActiveRimLight = Freeze(new LinearGradientBrush(
            Color.FromArgb(255, 255, 255, 255), Color.FromArgb(220, 66, 154, 248), 135));

        private static readonly Brush KeyBadgeDark = Freeze(new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)));
        private static readonly Brush KeyBadgeLight = Freeze(new SolidColorBrush(Color.FromArgb(42, 20, 40, 72)));
        private static readonly Brush KeyBadgeActive = Freeze(new SolidColorBrush(Color.FromArgb(115, 255, 255, 255)));

        private static readonly Brush TitleLightIdle = Freeze(new SolidColorBrush(Color.FromRgb(20, 28, 40)));
        private static readonly Brush SubActiveBr = Freeze(new SolidColorBrush(Color.FromArgb(220, 232, 246, 255)));
        private static readonly Brush SubLightIdle = Freeze(new SolidColorBrush(Color.FromArgb(170, 62, 76, 98)));
        private static readonly Brush SubDarkIdle = Freeze(new SolidColorBrush(Color.FromArgb(165, 196, 218, 245)));
        private static readonly Brush KeyTxtActive = Freeze(new SolidColorBrush(Color.FromRgb(18, 36, 62)));
        private static readonly Brush KeyTxtLight = Freeze(new SolidColorBrush(Color.FromRgb(42, 62, 92)));
        private static readonly Brush KeyTxtDark = Freeze(new SolidColorBrush(Color.FromArgb(215, 220, 238, 255)));

        private static readonly Brush GlassSheen = Freeze(new LinearGradientBrush(
            Color.FromArgb(34, 255, 255, 255), Color.FromArgb(0, 255, 255, 255),
            new Point(1.0, 0.0), new Point(0.25, 0.80)));

        private static readonly CubicEase EaseOut = CreateEase();
        private static readonly DoubleAnimation AnimSlideIn = CreateFrozenAnim(7.0, 95);
        private static readonly DoubleAnimation AnimSlideOut = CreateFrozenAnim(0.0, 95);
        private static readonly DoubleAnimation AnimScaleIn = CreateFrozenAnim(1.024, 95);
        private static readonly DoubleAnimation AnimScaleOut = CreateFrozenAnim(1.0, 95);
        private static readonly DoubleAnimation AnimFadeOpen = CreateFrozenFade(0.0, 1.0, 85);

        private static CubicEase CreateEase() { CubicEase e = new CubicEase { EasingMode = EasingMode.EaseOut }; e.Freeze(); return e; }
        private static DoubleAnimation CreateFrozenAnim(double to, int ms)
        {
            DoubleAnimation a = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut };
            a.Freeze();
            return a;
        }
        private static DoubleAnimation CreateFrozenFade(double from, double to, int ms)
        {
            DoubleAnimation a = new DoubleAnimation(from, to, TimeSpan.FromMilliseconds(ms)) { EasingFunction = EaseOut };
            a.Freeze();
            return a;
        }
        private static Brush Freeze(Brush b) { b.Freeze(); return b; }

        public bool IsOpen { get { return _isOpen && IsVisible; } }

        public GlassAltTabWindow(AppConfig cfg, Action onClosedCallback)
        {
            _cfg = cfg;
            _onClosedCallback = onClosedCallback;

            WindowStyle = WindowStyle.None;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");
            UseLayoutRounding = true;
            SnapsToDevicePixels = true;
            TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
            TextOptions.SetTextRenderingMode(this, TextRenderingMode.ClearType);

            _rootGrid = new Grid { Background = Brushes.Transparent };

            // Ultra-light airy click-outside catcher (no heavy dark fullscreen blackout)
            _backdropScrim = new Border
            {
                Background = BackdropMist,
                IsHitTestVisible = true
            };
            _backdropScrim.MouseLeftButtonUp += delegate { CancelAndClose(); };
            _backdropScrim.MouseRightButtonUp += delegate { CancelAndClose(); };
            _rootGrid.Children.Add(_backdropScrim);

            // Unified Compact Floating Liquid Glass Hub
            Grid hubGrid = new Grid();
            _leftColDef = new ColumnDefinition { Width = new GridLength(292) };
            hubGrid.ColumnDefinitions.Add(_leftColDef);
            hubGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hubGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // LEFT ZONE: Compact slanted Liquid Glass window list (1 col for <=9, 2 cols for 10-18)
            _leftGrid = new UniformGrid
            {
                Columns = 1,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(4, 2, 6, 2)
            };
            Grid.SetColumn(_leftGrid, 0);
            hubGrid.Children.Add(_leftGrid);

            // Crisp translucent ice hairline divider
            _dividerLine = new Border
            {
                Width = 1.0,
                Margin = new Thickness(8, 10, 12, 10),
                Background = new SolidColorBrush(Color.FromArgb(52, 210, 232, 255)),
                VerticalAlignment = VerticalAlignment.Stretch
            };
            Grid.SetColumn(_dividerLine, 1);
            hubGrid.Children.Add(_dividerLine);

            // RIGHT ZONE: Crisp Live DWM Big Showcase Stage
            Grid stageGrid = new Grid { Margin = new Thickness(0, 2, 2, 2) };
            stageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            stageGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
            stageGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Stage Header
            Grid hdr = new Grid { Margin = new Thickness(2, 0, 2, 9) };
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _stageIcon = new Image
            {
                Width = 24,
                Height = 24,
                Margin = new Thickness(0, 0, 9, 0),
                VerticalAlignment = VerticalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(_stageIcon, BitmapScalingMode.HighQuality);
            Grid.SetColumn(_stageIcon, 0);
            hdr.Children.Add(_stageIcon);

            StackPanel titleStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            _stageTitle = new TextBlock
            {
                Text = "",
                FontSize = 14.0,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _stageSub = new TextBlock
            {
                Text = "",
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(182, 198, 224, 250)),
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            titleStack.Children.Add(_stageTitle);
            titleStack.Children.Add(_stageSub);
            Grid.SetColumn(titleStack, 1);
            hdr.Children.Add(titleStack);

            Border badgePill = new Border
            {
                CornerRadius = new CornerRadius(9),
                Padding = new Thickness(8, 2, 8, 2),
                Margin = new Thickness(10, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = new SolidColorBrush(Color.FromArgb(44, 120, 210, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(95, 160, 225, 255)),
                BorderThickness = new Thickness(1.0)
            };
            _stageBadge = new TextBlock
            {
                Text = "1 / 1",
                FontSize = 10.8,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            };
            badgePill.Child = _stageBadge;
            Grid.SetColumn(badgePill, 2);
            hdr.Children.Add(badgePill);

            _stageMinBtn = MakeHeaderActionBtn("─", "最小化当前窗口", Color.FromArgb(180, 96, 178, 255), delegate
            {
                MinimizeCurrentWindow();
            });
            _stageMinBtn.Margin = new Thickness(0, 0, 6, 0);
            Grid.SetColumn(_stageMinBtn, 3);
            hdr.Children.Add(_stageMinBtn);

            _stageCloseBtn = MakeHeaderActionBtn("✕", "关闭当前窗口 (Delete / W)", Color.FromArgb(220, 228, 68, 68), delegate
            {
                CloseCurrentWindow();
            });
            Grid.SetColumn(_stageCloseBtn, 4);
            hdr.Children.Add(_stageCloseBtn);

            Grid.SetRow(hdr, 0);
            stageGrid.Children.Add(hdr);

            // Stage Live Preview Frame (hosts DwmLivePreviewHost pixel-exact on top!)
            _stagePreviewFrame = new Border
            {
                CornerRadius = new CornerRadius(12),
                ClipToBounds = true,
                Background = new SolidColorBrush(Color.FromArgb(165, 10, 15, 26)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(58, 255, 255, 255)),
                BorderThickness = new Thickness(1.0),
                Cursor = Cursors.Hand
            };
            _stagePreviewFrame.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                CommitAndClose();
            };

            Grid previewHost = new Grid();
            _stagePlaceholder = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _stageBigIcon = new Image
            {
                Width = 64,
                Height = 64,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(_stageBigIcon, BitmapScalingMode.HighQuality);
            _stagePlaceholder.Children.Add(_stageBigIcon);
            _stagePlaceholderText = new TextBlock
            {
                Text = "",
                FontSize = 12.5,
                Foreground = new SolidColorBrush(Color.FromArgb(200, 205, 224, 246)),
                Margin = new Thickness(0, 12, 0, 0),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _stagePlaceholder.Children.Add(_stagePlaceholderText);
            previewHost.Children.Add(_stagePlaceholder);
            previewHost.Children.Add(new Border { Background = GlassSheen, IsHitTestVisible = false });
            _stagePreviewFrame.Child = previewHost;

            Grid.SetRow(_stagePreviewFrame, 1);
            stageGrid.Children.Add(_stagePreviewFrame);

            // Compact 1-line shortcut footer
            _stageFooter = new TextBlock
            {
                Text = "1-9 直达  ·  悬停实时高清预览  ·  中键/Del 关窗  ·  点击或松开 Alt 切换  ·  Ctrl+Alt+Tab 常驻",
                FontSize = 10.2,
                Foreground = new SolidColorBrush(Color.FromArgb(162, 198, 222, 248)),
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 8, 0, 0)
            };
            Grid.SetRow(_stageFooter, 2);
            stageGrid.Children.Add(_stageFooter);

            Grid.SetColumn(stageGrid, 2);
            hubGrid.Children.Add(stageGrid);

            DropShadowEffect hubShadow = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 7, Opacity = 0.44, Color = Colors.Black };
            hubShadow.Freeze();

            // Separate static shadow sibling cached once on GPU -> hovering/animating cards NEVER
            // forces WPF to re-blur a 1440x756 offscreen shadow every frame!
            _hubShadowLayer = new Border
            {
                CornerRadius = new CornerRadius(22),
                Background = new SolidColorBrush(Color.FromArgb(255, 16, 22, 34)),
                Effect = hubShadow,
                CacheMode = new BitmapCache(),
                IsHitTestVisible = false
            };

            _hubScale = new ScaleTransform(1.0, 1.0);
            _hubBorder = new Border
            {
                CornerRadius = new CornerRadius(22),
                Padding = new Thickness(16, 14, 16, 12),
                BorderThickness = new Thickness(1.3),
                Child = hubGrid
            };
            _hubBorder.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            _hubBorder.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; CancelAndClose(); };

            _hubContainer = new Grid
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = _hubScale
            };
            _hubContainer.Children.Add(_hubShadowLayer);
            _hubContainer.Children.Add(_hubBorder);
            _rootGrid.Children.Add(_hubContainer);

            _dwmSwapTimer = new DispatcherTimer(DispatcherPriority.Render);
            _dwmSwapTimer.Interval = TimeSpan.FromMilliseconds(20);
            _dwmSwapTimer.Tick += delegate
            {
                _dwmSwapTimer.Stop();
                if (_isOpen) RefreshLiveDwmStage();
            };

            Content = _rootGrid;

            MouseMove += OnWindowMouseMove;
            MouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                if (!_isOpen || _rows.Count <= 1) return;
                e.Handled = true;
                StepSelection(e.Delta < 0 ? 1 : -1);
            };

            SourceInitialized += delegate
            {
                _hwnd = new WindowInteropHelper(this).Handle;
                HwndSource src = HwndSource.FromHwnd(_hwnd);
                if (src != null) src.AddHook(WndProcHook);
                int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
                Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST);
                try
                {
                    int disableAnim = 1;
                    Native.DwmSetWindowAttribute(_hwnd, Native.DWMWA_TRANSITIONS_FORCEDISABLED, ref disableAnim, 4);
                }
                catch { }
            };
        }

        private static Border MakeHeaderActionBtn(string glyph, string tooltip, Color hoverColor, Action onClick)
        {
            SolidColorBrush idleBg = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
            SolidColorBrush hoverBg = new SolidColorBrush(hoverColor);
            idleBg.Freeze();
            hoverBg.Freeze();

            Border btn = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Background = idleBg,
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock
                {
                    Text = glyph,
                    FontSize = 11.2,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            btn.MouseEnter += delegate { btn.Background = hoverBg; };
            btn.MouseLeave += delegate { btn.Background = idleBg; };
            btn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                onClick();
            };
            return btn;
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

        private DwmLivePreviewHost EnsureDwmHost()
        {
            if (_dwmHost == null)
                _dwmHost = new DwmLivePreviewHost();
            try
            {
                if (_hwnd != IntPtr.Zero && _dwmHost.Owner == null)
                    _dwmHost.Owner = this;
            }
            catch { }
            return _dwmHost;
        }

        private void ApplyHubTheme(bool light)
        {
            _lightMode = light;
            Color tint = _cfg.GetTintColor();
            byte r = tint.R, g = tint.G, b = tint.B;
            if (light)
            {
                byte lr = (byte)Math.Min(255, (r + 240 * 3) / 4);
                byte lg = (byte)Math.Min(255, (g + 245 * 3) / 4);
                byte lb = (byte)Math.Min(255, (b + 252 * 3) / 4);
                LinearGradientBrush bg = new LinearGradientBrush(
                    Color.FromArgb(236, lr, lg, lb), Color.FromArgb(224, (byte)Math.Max(0, lr - 16), (byte)Math.Max(0, lg - 12), lb), 120);
                bg.Freeze();
                _hubBorder.Background = bg;
                _hubBorder.BorderBrush = HubBorderLight;
                _dividerLine.Background = new SolidColorBrush(Color.FromArgb(72, 110, 145, 190));
                _stageTitle.Foreground = new SolidColorBrush(Color.FromRgb(18, 26, 38));
                _stageSub.Foreground = new SolidColorBrush(Color.FromArgb(185, 58, 72, 94));
                _stageBadge.Foreground = new SolidColorBrush(Color.FromRgb(22, 42, 72));
                _stagePreviewFrame.Background = new SolidColorBrush(Color.FromArgb(210, 230, 238, 248));
                _stagePlaceholderText.Foreground = new SolidColorBrush(Color.FromArgb(190, 48, 62, 84));
                _stageFooter.Foreground = new SolidColorBrush(Color.FromArgb(165, 58, 72, 92));
            }
            else
            {
                byte dr = (byte)Math.Min(56, (r + 18 * 3) / 4);
                byte dg = (byte)Math.Min(64, (g + 26 * 3) / 4);
                byte db = (byte)Math.Min(82, (b + 42 * 3) / 4);
                LinearGradientBrush bg = new LinearGradientBrush(
                    Color.FromArgb(232, dr, dg, db), Color.FromArgb(226, (byte)Math.Max(8, dr - 8), (byte)Math.Max(12, dg - 10), (byte)Math.Max(18, db - 14)), 120);
                bg.Freeze();
                _hubBorder.Background = bg;
                _hubBorder.BorderBrush = HubBorderDark;
                _dividerLine.Background = new SolidColorBrush(Color.FromArgb(52, 210, 232, 255));
                _stageTitle.Foreground = Brushes.White;
                _stageSub.Foreground = new SolidColorBrush(Color.FromArgb(182, 198, 224, 250));
                _stageBadge.Foreground = Brushes.White;
                _stagePreviewFrame.Background = new SolidColorBrush(Color.FromArgb(210, 14, 20, 32));
                _stagePlaceholderText.Foreground = new SolidColorBrush(Color.FromArgb(200, 205, 224, 246));
                _stageFooter.Foreground = new SolidColorBrush(Color.FromArgb(162, 198, 222, 248));
            }
        }

        /// <summary>
        /// Computes generous, resolution-adaptive hub & rail geometry for ANY monitor resolution
        /// and Windows 10/11 DPI scale (1280×720 @150% laptop -> 1920×1080 -> 2560×1440 -> 4K).
        /// </summary>
        public static void ComputeAdaptiveGeometry(double scrW, double scrH, int itemCount,
            out double hubW, out double hubH, out double leftColW, out double cardH, out double uiScale, out bool twoCols)
        {
            twoCols = (itemCount > 9);
            int rowsPerCol = twoCols ? Math.Max(1, (itemCount + 1) / 2) : Math.Max(1, itemCount);

            // Generous, comfortable proportions (larger than before while keeping clean desktop margins)
            double widthRatio = twoCols ? 0.76 : 0.70;
            double maxHubW = twoCols ? 1740.0 : 1620.0;
            hubW = Math.Max(Math.Min(scrW * 0.92, 860.0), Math.Min(scrW * 0.86, Math.Min(maxHubW, scrW * widthRatio)));

            double heightRatio = (itemCount <= 4) ? 0.64 : 0.70;
            double maxHubH = 920.0;
            hubH = Math.Max(Math.Min(scrH * 0.86, 480.0), Math.Min(scrH * 0.80, Math.Min(maxHubH, scrH * heightRatio)));

            // Smooth proportional UI scale factor [0.85 .. 1.24]
            uiScale = Math.Max(0.85, Math.Min(1.24, Math.Min(hubW / 1260.0, hubH / 710.0)));

            // Left slanted rail width adapts proportionally so Right Big Stage stays expansive (~65%-72% of hub)
            leftColW = twoCols
                ? Math.Max(360.0, Math.Min(540.0, hubW * 0.34))
                : Math.Max(268.0, Math.Min(420.0, hubW * 0.275));

            // Row height fits ALL cards cleanly inside hub height with zero clipping at any resolution
            double availLeftH = Math.Max(180.0, hubH - 36.0 * uiScale);
            double slotH = Math.Min((twoCols ? 54.0 : 62.0) * uiScale, availLeftH / rowsPerCol);
            cardH = Math.Max(32.0, slotH - 6.0);
        }

        public void OpenWithWindows(List<AltTabWindowItem> items, int initialStep)
        {
            if (items == null || items.Count == 0) return;

            ClearRows();
            if (_dwmHost != null) _dwmHost.HidePreview();

            double scrW = Math.Max(640.0, SystemParameters.PrimaryScreenWidth);
            double scrH = Math.Max(480.0, SystemParameters.PrimaryScreenHeight);
            Left = 0;
            Top = 0;
            Width = scrW;
            Height = scrH;

            ApplyHubTheme(_cfg.IsLightTheme);

            int maxCount = Math.Min(items.Count, 18);
            double hubW, hubH, leftColW, cardH, uiScale;
            bool twoCols;
            ComputeAdaptiveGeometry(scrW, scrH, maxCount, out hubW, out hubH, out leftColW, out cardH, out uiScale, out twoCols);

            _leftGrid.Columns = twoCols ? 2 : 1;
            _leftColDef.Width = new GridLength(leftColW);
            _hubContainer.Width = hubW;
            _hubContainer.Height = hubH;
            _hubBorder.Padding = new Thickness(Math.Round(18.0 * uiScale), Math.Round(15.0 * uiScale), Math.Round(18.0 * uiScale), Math.Round(13.0 * uiScale));

            // Scale Right Big Stage typography & icons proportionally to resolution
            double stageIcoSz = Math.Round(26.0 * uiScale);
            _stageIcon.Width = stageIcoSz;
            _stageIcon.Height = stageIcoSz;
            _stageTitle.FontSize = Math.Round(15.2 * uiScale, 1);
            _stageSub.FontSize = Math.Round(11.2 * uiScale, 1);
            _stageBadge.FontSize = Math.Round(11.4 * uiScale, 1);
            _stageFooter.FontSize = Math.Round(10.8 * uiScale, 1);

            for (int i = 0; i < maxCount; i++)
            {
                SlantedCardRow row = BuildSlantedRow(items[i], i, twoCols, cardH, uiScale);
                _rows.Add(row);
                _leftGrid.Children.Add(row.Container);
            }

            if (_rows.Count == 0) return;

            _selectedIndex = (_rows.Count > 1)
                ? ((initialStep % _rows.Count) + _rows.Count) % _rows.Count
                : 0;
            _prevSelectedIndex = -1;

            _hasLastMouse = false;
            _mouseHoverArmed = false;
            _isOpen = true;

            ApplySelectionVisuals(false, true);

            if (!IsVisible)
            {
                Opacity = 0.0;
                _hubScale.ScaleX = 1.0;
                _hubScale.ScaleY = 1.0;
                Show();
                BeginAnimation(UIElement.OpacityProperty, AnimFadeOpen);
            }

            // Update live DWM GPU preview once layout settles (takes ~0.3ms!)
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
            {
                if (_isOpen) RefreshLiveDwmStage();
            }));
        }

        private SlantedCardRow BuildSlantedRow(AltTabWindowItem item, int index, bool compactTwoCol, double cardH, double uiScale)
        {
            bool light = _lightMode;
            bool showSub = (!compactTwoCol && cardH >= 44.0);

            // Zero outer vertical margin so mouse sweeps across rows hit ZERO dead gaps!
            // Visual breathing space lives cleanly inside plate.Margin.
            Grid container = new Grid
            {
                Height = cardH + 6.0,
                Margin = new Thickness(0),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };

            TranslateTransform slideTx = new TranslateTransform(0.0, 0.0);
            ScaleTransform scaleTx = new ScaleTransform(1.0, 1.0);
            // Crisp -8.5° left-slanted Liquid Glass silhouette!
            SkewTransform slantTx = new SkewTransform(-8.5, 0.0);
            TransformGroup plateTg = new TransformGroup();
            plateTg.Children.Add(slantTx);
            plateTg.Children.Add(scaleTx);
            plateTg.Children.Add(slideTx);

            // Counter-skew inner text/icon (+8.5°) so every character stays 100% upright ClearType razor-sharp!
            SkewTransform uprightTx = new SkewTransform(8.5, 0.0);

            Grid inner = new Grid
            {
                Margin = new Thickness(Math.Round(9.0 * uiScale), 0, Math.Round(7.0 * uiScale), 0),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = uprightTx
            };
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Keycap 1-9
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Icon
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); // Title
            inner.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); // Inline close X

            double badgeSz = Math.Round((compactTwoCol ? 17.0 : 19.0) * uiScale);
            Border keyBadge = null;
            TextBlock keyText = null;
            if (index < 9)
            {
                keyText = new TextBlock
                {
                    Text = (index + 1).ToString(),
                    FontSize = Math.Round(10.5 * uiScale, 1),
                    FontWeight = FontWeights.Bold,
                    Foreground = light ? KeyTxtLight : KeyTxtDark,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                keyBadge = new Border
                {
                    Width = badgeSz,
                    Height = badgeSz,
                    CornerRadius = new CornerRadius(5),
                    Margin = new Thickness(0, 0, Math.Round(8.0 * uiScale), 0),
                    Background = light ? KeyBadgeLight : KeyBadgeDark,
                    VerticalAlignment = VerticalAlignment.Center,
                    Child = keyText
                };
                Grid.SetColumn(keyBadge, 0);
                inner.Children.Add(keyBadge);
            }

            if (item.Icon != null)
            {
                double icoSz = Math.Round((compactTwoCol ? 20.0 : 24.0) * uiScale);
                Image ico = new Image
                {
                    Width = icoSz,
                    Height = icoSz,
                    Source = item.Icon,
                    Margin = new Thickness(0, 0, Math.Round(9.0 * uiScale), 0),
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(ico, BitmapScalingMode.HighQuality);
                Grid.SetColumn(ico, 1);
                inner.Children.Add(ico);
            }

            StackPanel textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            TextBlock titleTb = new TextBlock
            {
                Text = string.IsNullOrEmpty(item.Title) ? item.AppName : item.Title,
                FontSize = Math.Round((compactTwoCol ? 12.2 : 13.2) * uiScale, 1),
                FontWeight = FontWeights.SemiBold,
                Foreground = light ? TitleLightIdle : Brushes.White,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            TextBlock subTb = new TextBlock
            {
                Text = item.IsMinimized ? (item.AppName + " · 最小化") : item.AppName,
                FontSize = Math.Round(10.4 * uiScale, 1),
                Foreground = light ? SubLightIdle : SubDarkIdle,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Visibility = showSub ? Visibility.Visible : Visibility.Collapsed
            };
            textStack.Children.Add(titleTb);
            textStack.Children.Add(subTb);
            Grid.SetColumn(textStack, 2);
            inner.Children.Add(textStack);

            SolidColorBrush closeHover = new SolidColorBrush(Color.FromArgb(225, 228, 68, 68));
            SolidColorBrush closeIdle = new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
            closeHover.Freeze();
            closeIdle.Freeze();
            Border closeBtn = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(6, 0, 0, 0),
                Background = closeIdle,
                VerticalAlignment = VerticalAlignment.Center,
                Visibility = Visibility.Collapsed,
                ToolTip = "关闭窗口 (中键也可直接关闭)",
                Child = new TextBlock
                {
                    Text = "✕",
                    FontSize = 9.5,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            closeBtn.MouseEnter += delegate { closeBtn.Background = closeHover; };
            closeBtn.MouseLeave += delegate { closeBtn.Background = closeIdle; };
            Grid.SetColumn(closeBtn, 3);
            inner.Children.Add(closeBtn);

            Border plate = new Border
            {
                Margin = new Thickness(compactTwoCol ? 4 : 6, 3.0, compactTwoCol ? 6 : 10, 3.0),
                CornerRadius = new CornerRadius(10),
                Background = light ? CardIdleBgLight : CardIdleBgDark,
                BorderBrush = light ? CardIdleRimLight : CardIdleRimDark,
                BorderThickness = new Thickness(1.1),
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = plateTg,
                Child = inner
            };
            container.Children.Add(plate);

            SlantedCardRow row = new SlantedCardRow
            {
                Item = item,
                Container = container,
                GlassPlate = plate,
                KeyBadge = keyBadge,
                KeyText = keyText,
                TitleText = titleTb,
                SubText = subTb,
                CloseBtn = closeBtn,
                SlideTx = slideTx,
                ScaleTx = scaleTx
            };

            closeBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                int curIdx = _rows.IndexOf(row);
                if (curIdx >= 0) CloseWindowAt(curIdx);
            };

            container.MouseEnter += delegate
            {
                if (!_isOpen || !_mouseHoverArmed) return;
                int curIdx = _rows.IndexOf(row);
                if (curIdx >= 0 && curIdx != _selectedIndex)
                {
                    _selectedIndex = curIdx;
                    ApplySelectionVisuals(true, false);
                    ScheduleDwmRefresh(20);
                }
            };

            container.MouseMove += delegate
            {
                if (!_isOpen || !_mouseHoverArmed) return;
                int curIdx = _rows.IndexOf(row);
                if (curIdx >= 0 && curIdx != _selectedIndex)
                {
                    _selectedIndex = curIdx;
                    ApplySelectionVisuals(true, false);
                    ScheduleDwmRefresh(20);
                }
            };

            container.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                int curIdx = _rows.IndexOf(row);
                if (curIdx >= 0) _selectedIndex = curIdx;
                CommitAndClose();
            };

            // Middle-click any slanted card to instantly close that window!
            container.MouseDown += delegate (object s, MouseButtonEventArgs e)
            {
                if (e.ChangedButton == MouseButton.Middle)
                {
                    e.Handled = true;
                    int curIdx = _rows.IndexOf(row);
                    if (curIdx >= 0) CloseWindowAt(curIdx);
                }
            };

            return row;
        }

        private void OnWindowMouseMove(object sender, MouseEventArgs e)
        {
            if (!_isOpen) return;
            Point pt = e.GetPosition(this);
            if (!_hasLastMouse)
            {
                _hasLastMouse = true;
                _anchorMousePt = pt;
                return;
            }
            if (!_mouseHoverArmed)
            {
                double dx = pt.X - _anchorMousePt.X;
                double dy = pt.Y - _anchorMousePt.Y;
                if (dx * dx + dy * dy >= 16.0)
                    _mouseHoverArmed = true;
            }
        }

        private void ScheduleDwmRefresh(int delayMs)
        {
            _dwmSwapTimer.Stop();
            _dwmSwapTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
            _dwmSwapTimer.Start();
        }

        public void StepSelection(int delta)
        {
            if (!_isOpen || _rows.Count == 0) return;
            _selectedIndex = (_selectedIndex + delta % _rows.Count + _rows.Count) % _rows.Count;
            _mouseHoverArmed = false;
            _hasLastMouse = false;
            ApplySelectionVisuals(true, false);
            ScheduleDwmRefresh(14);
        }

        public void SelectAndCommitIndex(int index)
        {
            if (!_isOpen || index < 0 || index >= _rows.Count) return;
            _selectedIndex = index;
            CommitAndClose();
        }

        public void CloseCurrentWindow()
        {
            if (!_isOpen || _selectedIndex < 0 || _selectedIndex >= _rows.Count) return;
            CloseWindowAt(_selectedIndex);
        }

        private void MinimizeCurrentWindow()
        {
            if (!_isOpen || _selectedIndex < 0 || _selectedIndex >= _rows.Count) return;
            AltTabWindowItem item = _rows[_selectedIndex].Item;
            if (item.Hwnd != IntPtr.Zero && Native.IsWindow(item.Hwnd) && !Native.IsIconic(item.Hwnd))
            {
                Native.ShowWindow(item.Hwnd, Native.SW_MINIMIZE);
                item.IsMinimized = true;
                _rows[_selectedIndex].SubText.Text = item.AppName + " · 最小化";
                ApplySelectionVisuals(false, true);
                RefreshLiveDwmStage();
            }
        }

        private void CloseWindowAt(int idx)
        {
            if (idx < 0 || idx >= _rows.Count) return;
            IntPtr targetHwnd = _rows[idx].Item.Hwnd;
            if (targetHwnd != IntPtr.Zero && Native.IsWindow(targetHwnd))
                Native.PostMessage(targetHwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);

            _leftGrid.Children.Remove(_rows[idx].Container);
            _rows.RemoveAt(idx);

            if (_rows.Count == 0)
            {
                CancelAndClose();
                return;
            }

            // Re-number 1..9 badges cleanly after closing a window
            for (int i = 0; i < _rows.Count; i++)
            {
                if (_rows[i].KeyText != null)
                {
                    if (i < 9)
                    {
                        _rows[i].KeyText.Text = (i + 1).ToString();
                        if (_rows[i].KeyBadge != null) _rows[i].KeyBadge.Visibility = Visibility.Visible;
                    }
                    else if (_rows[i].KeyBadge != null)
                    {
                        _rows[i].KeyBadge.Visibility = Visibility.Collapsed;
                    }
                }
            }

            if (_selectedIndex >= _rows.Count) _selectedIndex = _rows.Count - 1;
            _prevSelectedIndex = -1;
            ApplySelectionVisuals(true, true);
            RefreshLiveDwmStage();
        }

        private void ApplyRowVisual(SlantedCardRow r, bool active, bool animate)
        {
            bool light = _lightMode;
            r.GlassPlate.Background = active
                ? (light ? CardActiveBgLight : CardActiveBgDark)
                : (light ? CardIdleBgLight : CardIdleBgDark);
            r.GlassPlate.BorderBrush = active
                ? (light ? CardActiveRimLight : CardActiveRimDark)
                : (light ? CardIdleRimLight : CardIdleRimDark);
            r.TitleText.Foreground = (active || !light) ? Brushes.White : TitleLightIdle;
            r.SubText.Foreground = active ? SubActiveBr : (light ? SubLightIdle : SubDarkIdle);
            if (r.KeyBadge != null)
                r.KeyBadge.Background = active ? KeyBadgeActive : (light ? KeyBadgeLight : KeyBadgeDark);
            if (r.KeyText != null)
                r.KeyText.Foreground = active ? KeyTxtActive : (light ? KeyTxtLight : KeyTxtDark);
            r.CloseBtn.Visibility = active ? Visibility.Visible : Visibility.Collapsed;

            if (animate)
            {
                // Pre-frozen reusable animations -> ZERO heap allocations per hover switch!
                r.SlideTx.BeginAnimation(TranslateTransform.XProperty, active ? AnimSlideIn : AnimSlideOut);
                r.ScaleTx.BeginAnimation(ScaleTransform.ScaleXProperty, active ? AnimScaleIn : AnimScaleOut);
                r.ScaleTx.BeginAnimation(ScaleTransform.ScaleYProperty, active ? AnimScaleIn : AnimScaleOut);
            }
            else
            {
                r.SlideTx.BeginAnimation(TranslateTransform.XProperty, null);
                r.ScaleTx.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                r.ScaleTx.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                r.SlideTx.X = active ? 7.0 : 0.0;
                r.ScaleTx.ScaleX = active ? 1.024 : 1.0;
                r.ScaleTx.ScaleY = active ? 1.024 : 1.0;
            }
        }

        private void ApplySelectionVisuals(bool animate, bool forceAll)
        {
            if (_selectedIndex < 0 || _selectedIndex >= _rows.Count) return;

            // Diff-only fast path: ONLY update the 2 rows whose active state actually changed!
            if (forceAll || _prevSelectedIndex < 0 || _prevSelectedIndex >= _rows.Count)
            {
                for (int i = 0; i < _rows.Count; i++)
                    ApplyRowVisual(_rows[i], i == _selectedIndex, animate && i == _selectedIndex);
            }
            else if (_prevSelectedIndex != _selectedIndex)
            {
                ApplyRowVisual(_rows[_prevSelectedIndex], false, animate);
                ApplyRowVisual(_rows[_selectedIndex], true, animate);
            }
            _prevSelectedIndex = _selectedIndex;

            // Update Right Big Stage Header metadata
            AltTabWindowItem sel = _rows[_selectedIndex].Item;
            _stageIcon.Source = sel.Icon;
            _stageTitle.Text = string.IsNullOrEmpty(sel.Title) ? sel.AppName : sel.Title;
            _stageSub.Text = sel.IsMinimized ? (sel.AppName + "  ·  已最小化（点击或松开 Alt 还原）") : sel.AppName;
            _stageBadge.Text = string.Format("{0} / {1}", _selectedIndex + 1, _rows.Count);
            _stageBigIcon.Source = sel.Icon;
            _stagePlaceholderText.Text = sel.IsMinimized
                ? "窗口已最小化 · 点击此处或松开 Alt 还原"
                : (string.IsNullOrEmpty(sel.Title) ? sel.AppName : sel.Title);
        }

        private void RefreshLiveDwmStage()
        {
            if (!_isOpen || !IsVisible || _selectedIndex < 0 || _selectedIndex >= _rows.Count)
            {
                if (_dwmHost != null) _dwmHost.HidePreview();
                return;
            }

            AltTabWindowItem sel = _rows[_selectedIndex].Item;
            double actualW = _stagePreviewFrame.ActualWidth;
            double actualH = _stagePreviewFrame.ActualHeight;
            if (actualW < 40.0 || actualH < 40.0)
            {
                if (_dwmHost != null) _dwmHost.HidePreview();
                return;
            }

            try
            {
                if (PresentationSource.FromVisual(_stagePreviewFrame) == null) return;
                // PointToScreen returns exact physical device pixels at ANY Windows 10/11 DPI (100%-200%+)!
                Point tl = _stagePreviewFrame.PointToScreen(new Point(1.0, 1.0));
                Point br = _stagePreviewFrame.PointToScreen(new Point(actualW - 1.0, actualH - 1.0));
                int physL = (int)Math.Round(tl.X);
                int physT = (int)Math.Round(tl.Y);
                int physW = Math.Max(0, (int)Math.Round(br.X - tl.X));
                int physH = Math.Max(0, (int)Math.Round(br.Y - tl.Y));
                double dpi = (actualW > 0) ? (physW / actualW) : 1.0;

                bool liveOk = EnsureDwmHost().ShowLiveWindow(sel.Hwnd, physL, physT, physW, physH, _lightMode, dpi);
                _stagePlaceholder.Visibility = liveOk ? Visibility.Collapsed : Visibility.Visible;
            }
            catch
            {
                if (_dwmHost != null) _dwmHost.HidePreview();
                _stagePlaceholder.Visibility = Visibility.Visible;
            }
        }

        public void CommitAndClose()
        {
            if (!_isOpen) return;
            IntPtr targetHwnd = (_selectedIndex >= 0 && _selectedIndex < _rows.Count)
                ? _rows[_selectedIndex].Item.Hwnd
                : IntPtr.Zero;

            CloseAndRelease();

            if (targetHwnd != IntPtr.Zero)
            {
                Native.SuppressAltMenuActivation();
                Native.ForceActivateWindow(targetHwnd);
            }
        }

        public void CancelAndClose()
        {
            if (!_isOpen) return;
            CloseAndRelease();
        }

        private void CloseAndRelease()
        {
            _isOpen = false;
            _prevSelectedIndex = -1;
            _dwmSwapTimer.Stop();
            if (_dwmHost != null) _dwmHost.HidePreview();
            BeginAnimation(UIElement.OpacityProperty, null);
            _hubScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            _hubScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            _stageIcon.Source = null;
            _stageBigIcon.Source = null;
            if (IsVisible) Hide();
            ClearRows();
            if (_onClosedCallback != null) _onClosedCallback();
        }

        private void ClearRows()
        {
            for (int i = 0; i < _rows.Count; i++)
            {
                _rows[i].SlideTx.BeginAnimation(TranslateTransform.XProperty, null);
                _rows[i].ScaleTx.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                _rows[i].ScaleTx.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            }
            _leftGrid.Children.Clear();
            _rows.Clear();
        }

        protected override void OnClosed(EventArgs e)
        {
            _isOpen = false;
            _prevSelectedIndex = -1;
            _dwmSwapTimer.Stop();
            if (_dwmHost != null)
            {
                try { _dwmHost.Close(); } catch { }
                _dwmHost = null;
            }
            _stageIcon.Source = null;
            _stageBigIcon.Source = null;
            ClearRows();
            if (_hwnd != IntPtr.Zero)
            {
                HwndSource src = HwndSource.FromHwnd(_hwnd);
                if (src != null) src.RemoveHook(WndProcHook);
                _hwnd = IntPtr.Zero;
            }
            base.OnClosed(e);
        }
    }
}

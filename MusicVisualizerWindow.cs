using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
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
    public class MusicPlayerInfo
    {
        public string ProcessKey;
        public string AppName;
        public string SongTitle;
        public string ExePath;
        public IntPtr Hwnd;
    }

    /// <summary>
    /// Auto-appearing desktop Music Rhythm Visualizer driven by real-time Windows CoreAudio
    /// WASAPI stereo peak metering (IAudioMeterInformation). Automatically appears when a
    /// music player (NetEase Cloud Music, QQ Music, KuGou, KuWo, Spotify, Apple Music,
    /// Soda Music, LX Music, Foobar2000, etc.) is running, renders 26 fluid multi-band
    /// neon soundwave bars + floating peak dots, supports both 3D Liquid Glass card and
    /// pure floating borderless wave modes, and is freely draggable anywhere on desktop.
    /// </summary>
    public class MusicVisualizerWindow : Window
    {
        private const int BarCount = 26;
        private const double MaxBarHeight = 52.0;

        private readonly AppConfig _cfg;
        private readonly Func<Rect> _getDockVisualRect;
        private readonly FrostedGlassHost _glass;
        private readonly Border _contentFrame;
        private readonly Grid _outerHost;
        private readonly Canvas _waveCanvas;
        private readonly Grid _footerGrid;
        private readonly StackPanel _footerRow;
        private readonly Image _appIcon;
        private readonly TextBlock _trackText;
        private readonly StackPanel _mediaControls;

        private readonly Rectangle[] _bars = new Rectangle[BarCount];
        private readonly ScaleTransform[] _barScales = new ScaleTransform[BarCount];
        private readonly Rectangle[] _caps = new Rectangle[BarCount];
        private readonly TranslateTransform[] _capOffsets = new TranslateTransform[BarCount];

        private readonly double[] _barLevel = new double[BarCount];
        private readonly double[] _capLevel = new double[BarCount];
        private readonly double[] _capVel = new double[BarCount];
        private readonly double[] _bandPhase = new double[BarCount];
        private readonly double[] _bandFreq = new double[BarCount];
        private readonly double[] _bandWeight = new double[BarCount];

        private readonly ScaleTransform _popScale;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double _lastFrameSec = 0.0;
        private double _prevMasterPeak = 0.0;
        private double _beatEnergy = 0.0;
        private bool _rendering = false;
        private bool _isClosingAnim = false;
        private bool _userDismissedForSession = false;
        private DateTime _demoUntilUtc = DateTime.MinValue;

        private bool _dragging = false;
        private Point _dragStartScreenDip;
        private double _dragStartLeft;
        private double _dragStartTop;
        private double _dragDpiX = 1.0;
        private double _dragDpiY = 1.0;
        private DateTime _nextMusicScanUtc = DateTime.MinValue;

        private MusicPlayerInfo _activePlayer;
        private string _lastIconKey;

        private static readonly string[][] MusicPlayers = new string[][]
        {
            new string[] { "cloudmusic", "网易云音乐" },
            new string[] { "qqmusic", "QQ音乐" },
            new string[] { "kugou", "酷狗音乐" },
            new string[] { "kwmusic", "酷我音乐" },
            new string[] { "sodamusic", "汽水音乐" },
            new string[] { "qishuimusic", "汽水音乐" },
            new string[] { "spotify", "Spotify" },
            new string[] { "applemusic", "Apple Music" },
            new string[] { "itunes", "iTunes" },
            new string[] { "lx-music-desktop", "洛雪音乐" },
            new string[] { "yesplaymusic", "YesPlayMusic" },
            new string[] { "listen1", "Listen 1" },
            new string[] { "foobar2000", "Foobar2000" },
            new string[] { "aimp", "AIMP" },
            new string[] { "musicbee", "MusicBee" },
            new string[] { "microsoft.media.player", "媒体播放器" }
        };

        public MusicVisualizerWindow(AppConfig cfg, Func<Rect> getDockVisualRect = null)
        {
            _cfg = cfg;
            _getDockVisualRect = getDockVisualRect;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            // Initialize distinct organic harmonic band profiles across the 26 bars
            for (int i = 0; i < BarCount; i++)
            {
                double norm = (BarCount > 1) ? ((double)i / (BarCount - 1)) : 0.5; // 0..1
                double centerDist = Math.Abs(norm - 0.5) * 2.0; // 0 at center, 1 at wings
                // Bell-arch musical contour: fuller bass/mids in center, lively sparkle on wings
                _bandWeight[i] = 0.52 + 0.54 * Math.Cos(centerDist * Math.PI * 0.44);
                _bandPhase[i] = i * 0.72 + (i % 3) * 1.15;
                _bandFreq[i] = 3.2 + (i % 7) * 1.35 + centerDist * 4.4;
                _barLevel[i] = 0.08;
                _capLevel[i] = 0.08;
            }

            _popScale = new ScaleTransform(1.0, 1.0);
            _outerHost = new Grid
            {
                RenderTransformOrigin = new Point(0.5, 1.0),
                RenderTransform = _popScale,
                Cursor = Cursors.SizeAll
            };

            _glass = new FrostedGlassHost();
            _glass.UseLiquidLensMode = true;
            _glass.InnerPadding = new Thickness(0);
            _glass.IsHitTestVisible = false;

            StackPanel mainStack = new StackPanel();

            // 26-bar neon crystal spectrum canvas
            double barW = 5.4;
            double gap = 4.6;
            double canvasW = BarCount * barW + (BarCount - 1) * gap;
            DropShadowEffect glowShadow = new DropShadowEffect
            {
                BlurRadius = 10,
                ShadowDepth = 1.5,
                Opacity = 0.55,
                Color = Color.FromRgb(12, 24, 48)
            };
            glowShadow.Freeze();
            _waveCanvas = new Canvas
            {
                Width = canvasW,
                Height = MaxBarHeight + 8,
                HorizontalAlignment = HorizontalAlignment.Center,
                IsHitTestVisible = false,
                Effect = glowShadow
            };

            for (int i = 0; i < BarCount; i++)
            {
                double x = i * (barW + gap);
                double frac = (double)i / (BarCount - 1);
                // Luminous aurora gradient across the spectrum: Ice Cyan -> Electric Sky -> Soft Violet -> Pink Aurora
                Color cBot = LerpColor(Color.FromRgb(42, 185, 255), Color.FromRgb(124, 108, 255), frac);
                Color cTop = LerpColor(Color.FromRgb(130, 248, 255), Color.FromRgb(255, 138, 226), frac);

                LinearGradientBrush barBr = new LinearGradientBrush { StartPoint = new Point(0.5, 1.0), EndPoint = new Point(0.5, 0.0) };
                barBr.GradientStops.Add(new GradientStop(Color.FromArgb(205, cBot.R, cBot.G, cBot.B), 0.0));
                barBr.GradientStops.Add(new GradientStop(Color.FromArgb(245, cTop.R, cTop.G, cTop.B), 1.0));
                barBr.Freeze();

                ScaleTransform bs = new ScaleTransform(1.0, 0.08);
                Rectangle bar = new Rectangle
                {
                    Width = barW,
                    Height = MaxBarHeight,
                    RadiusX = barW * 0.5,
                    RadiusY = barW * 0.5,
                    Fill = barBr,
                    RenderTransformOrigin = new Point(0.5, 1.0),
                    RenderTransform = bs
                };
                Canvas.SetLeft(bar, x);
                Canvas.SetTop(bar, 6.0);
                _waveCanvas.Children.Add(bar);
                _bars[i] = bar;
                _barScales[i] = bs;

                SolidColorBrush capBr = new SolidColorBrush(Color.FromArgb(238, 240, 250, 255));
                capBr.Freeze();
                TranslateTransform ct = new TranslateTransform(0.0, 0.0);
                Rectangle cap = new Rectangle
                {
                    Width = barW,
                    Height = 2.6,
                    RadiusX = 1.3,
                    RadiusY = 1.3,
                    Fill = capBr,
                    RenderTransform = ct
                };
                Canvas.SetLeft(cap, x);
                Canvas.SetTop(cap, MaxBarHeight + 2.0);
                _waveCanvas.Children.Add(cap);
                _caps[i] = cap;
                _capOffsets[i] = ct;
            }
            mainStack.Children.Add(_waveCanvas);

            // Compact Now-Playing footer (icon + song title + hover media controls)
            DropShadowEffect textShadow = new DropShadowEffect
            {
                BlurRadius = 6,
                ShadowDepth = 1.0,
                Opacity = 0.72,
                Color = Colors.Black
            };
            textShadow.Freeze();
            _footerGrid = new Grid { Margin = new Thickness(0, 4, 0, 0), Height = 20, Effect = textShadow };
            _footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _footerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _footerRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            _appIcon = new Image { Width = 15, Height = 15, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center };
            RenderOptions.SetBitmapScalingMode(_appIcon, BitmapScalingMode.HighQuality);
            _footerRow.Children.Add(_appIcon);

            _trackText = new TextBlock
            {
                Text = "正在律动...",
                FontSize = 11.2,
                FontWeight = FontWeights.Medium,
                Foreground = new SolidColorBrush(Color.FromArgb(245, 246, 250, 255)),
                MaxWidth = 175,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center
            };
            _footerRow.Children.Add(_trackText);
            Grid.SetColumn(_footerRow, 0);
            _footerGrid.Children.Add(_footerRow);

            _mediaControls = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Opacity = 0.65
            };
            _mediaControls.Children.Add(MakeMediaBtn("⏮", "上一曲", Native.VK_MEDIA_PREV_TRACK));
            _mediaControls.Children.Add(MakeMediaBtn("⏯", "播放 / 暂停", Native.VK_MEDIA_PLAY_PAUSE));
            _mediaControls.Children.Add(MakeMediaBtn("⏭", "下一曲", Native.VK_MEDIA_NEXT_TRACK));
            Grid.SetColumn(_mediaControls, 1);
            _footerGrid.Children.Add(_mediaControls);

            mainStack.Children.Add(_footerGrid);
            _contentFrame = new Border
            {
                Padding = new Thickness(8, 4, 8, 2),
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Child = mainStack
            };
            _outerHost.Children.Add(_glass);
            _outerHost.Children.Add(_contentFrame);
            Content = _outerHost;

            // Free drag anywhere on desktop + hover brighten media buttons
            MouseEnter += delegate { _mediaControls.Opacity = 1.0; };
            MouseLeave += delegate { _mediaControls.Opacity = 0.72; };
            MouseLeftButtonDown += OnDragStart;
            MouseMove += OnDragMove;
            MouseLeftButtonUp += OnDragEnd;
            LostMouseCapture += delegate { _dragging = false; };
            MouseRightButtonUp += OnRightClick;

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            };
        }

        private Border MakeMediaBtn(string glyph, string tip, byte vk)
        {
            Border b = new Border
            {
                Width = 22,
                Height = 20,
                CornerRadius = new CornerRadius(6),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = tip,
                Margin = new Thickness(1, 0, 1, 0),
                Child = new TextBlock
                {
                    Text = glyph,
                    FontSize = 11,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            b.MouseEnter += delegate { b.Background = new SolidColorBrush(Color.FromArgb(48, 255, 255, 255)); };
            b.MouseLeave += delegate { b.Background = Brushes.Transparent; };
            b.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e) { e.Handled = true; };
            b.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Native.SendKeyTap(vk);
            };
            return b;
        }

        public void ApplyVisualStyle()
        {
            if (_cfg.MusicVizBorderless)
            {
                // True 100% frameless floating soundwave: hide glass host completely so ZERO border/box/rim renders!
                _glass.Visibility = Visibility.Collapsed;
                _contentFrame.Margin = new Thickness(0);
                _contentFrame.Padding = new Thickness(6, 4, 6, 2);
                _footerRow.Opacity = 0.92;
            }
            else
            {
                _glass.Visibility = Visibility.Visible;
                _contentFrame.Margin = new Thickness(FrostedGlassHost.ShadowPad);
                _contentFrame.Padding = new Thickness(14, 10, 14, 9);
                AppConfig vizCfg = new AppConfig
                {
                    Theme = _cfg.Theme,
                    OpacityPercent = Math.Min(56, Math.Max(34, _cfg.OpacityPercent)),
                    BlurStrength = _cfg.BlurStrength,
                    CornerRadius = 20
                };
                _glass.ApplyAppearance(vizCfg, 20, 1.0);
                _footerRow.Opacity = 1.0;
            }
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
        }

        private bool HasCustomPosition()
        {
            return _cfg.MusicVizLeft >= -FrostedGlassHost.ShadowPad && _cfg.MusicVizTop >= -FrostedGlassHost.ShadowPad;
        }

        public void SyncToDockIfAnchored()
        {
            if (!IsVisible || _dragging || HasCustomPosition()) return;
            PositionWidget();
            if (_glass.Visibility == Visibility.Visible)
                _glass.UpdateBackdropPosition(Left, Top);
        }

        public void ShowDemoPreview()
        {
            _userDismissedForSession = false;
            _demoUntilUtc = DateTime.UtcNow.AddSeconds(12);
            if (_activePlayer == null)
            {
                _trackText.Text = "音乐律动预览 · 打开网易云/QQ音乐自动弹出";
                _appIcon.Source = null;
            }
            ShowAnimated();
        }

        public void PollMusicState(bool fullscreenHidden)
        {
            if (fullscreenHidden || !_cfg.ShowMusicVisualizer)
            {
                if (IsVisible) HideAnimated();
                return;
            }

            bool inDemo = DateTime.UtcNow < _demoUntilUtc;
            DateTime utcNow = DateTime.UtcNow;
            if (!inDemo && utcNow < _nextMusicScanUtc) return;
            _nextMusicScanUtc = utcNow.AddSeconds(_activePlayer != null ? 2.0 : 4.5);

            MusicPlayerInfo found = DetectRunningMusicPlayer();

            if (found != null)
            {
                bool wasDifferent = (_activePlayer == null || !string.Equals(_activePlayer.ProcessKey, found.ProcessKey, StringComparison.OrdinalIgnoreCase));
                if (wasDifferent) _userDismissedForSession = false;
                _activePlayer = found;

                if (_userDismissedForSession && !inDemo)
                {
                    if (IsVisible) HideAnimated();
                    return;
                }

                _trackText.Text = string.IsNullOrEmpty(found.SongTitle) ? found.AppName : found.SongTitle;
                string iconKey = "music:" + found.ProcessKey;
                if (!string.Equals(_lastIconKey, iconKey, StringComparison.OrdinalIgnoreCase))
                {
                    _lastIconKey = iconKey;
                    _appIcon.Source = HighResIconCache.GetIcon(iconKey, found.ExePath, found.Hwnd, false);
                }

                if (!IsVisible) ShowAnimated();
            }
            else
            {
                _activePlayer = null;
                _userDismissedForSession = false;
                if (inDemo)
                {
                    if (!IsVisible) ShowAnimated();
                }
                else if (IsVisible)
                {
                    HideAnimated();
                }
            }
        }

        public void ForceHideImmediate()
        {
            DetachRender();
            if (IsVisible) Hide();
        }

        private void ShowAnimated()
        {
            _isClosingAnim = false;
            ApplyVisualStyle();
            if (!IsVisible)
            {
                Opacity = 0.0;
                Show();
            }
            UpdateLayout();
            PositionWidget();
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);

            BackEase ease = new BackEase { Amplitude = 0.28, EasingMode = EasingMode.EaseOut };
            TimeSpan dur = TimeSpan.FromMilliseconds(280);
            _popScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.76, 1.0, dur) { EasingFunction = ease });
            _popScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.72, 1.0, dur) { EasingFunction = ease });
            BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200)));

            AttachRender();
        }

        private void HideAnimated()
        {
            if (!IsVisible || _isClosingAnim) return;
            _isClosingAnim = true;
            DetachRender();
            TimeSpan dur = TimeSpan.FromMilliseconds(180);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation op = new DoubleAnimation(0.0, dur) { EasingFunction = ease };
            op.Completed += delegate
            {
                if (_isClosingAnim)
                {
                    _isClosingAnim = false;
                    Hide();
                }
            };
            _popScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.82, dur) { EasingFunction = ease });
            _popScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.82, dur) { EasingFunction = ease });
            BeginAnimation(UIElement.OpacityProperty, op);
        }

        private void PositionWidget()
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            if (HasCustomPosition())
            {
                Left = Math.Round(Math.Max(-10, Math.Min(scrW - ActualWidth + 10, _cfg.MusicVizLeft)));
                Top = Math.Round(Math.Max(-10, Math.Min(scrH - ActualHeight + 10, _cfg.MusicVizTop)));
                return;
            }

            Rect dock = (_getDockVisualRect != null) ? _getDockVisualRect() : Rect.Empty;
            if (!dock.IsEmpty && dock.Width > 20 && dock.Height > 20)
            {
                double x, y;
                bool isVerticalDock = dock.Height > dock.Width * 1.4;
                if (isVerticalDock)
                {
                    bool onLeft = (dock.Left + dock.Width * 0.5) < scrW * 0.5;
                    x = onLeft ? (dock.Right + 8.0) : (dock.Left - ActualWidth - 8.0);
                    y = dock.Top + (dock.Height - ActualHeight) * 0.5;
                }
                else if (dock.Top < scrH * 0.45)
                {
                    // Dock anchored near top -> sit cleanly just below the Dock
                    x = dock.Left + (dock.Width - ActualWidth) * 0.5;
                    y = dock.Bottom + 4.0;
                }
                else
                {
                    // Dock anchored near bottom -> float cleanly directly above the Dock rim!
                    x = dock.Left + (dock.Width - ActualWidth) * 0.5;
                    y = dock.Top - ActualHeight - 2.0;
                }
                Left = Math.Round(Math.Max(6.0, Math.Min(scrW - ActualWidth - 6.0, x)));
                Top = Math.Round(Math.Max(6.0, Math.Min(scrH - ActualHeight - 6.0, y)));
            }
            else
            {
                Left = Math.Round((scrW - ActualWidth) / 2.0);
                Top = Math.Round(scrH - ActualHeight - 92.0);
            }
        }

        private void AttachRender()
        {
            if (!_rendering)
            {
                _lastFrameSec = _clock.Elapsed.TotalSeconds;
                CompositionTarget.Rendering += OnRenderFrame;
                _rendering = true;
            }
        }

        private void DetachRender()
        {
            if (_rendering)
            {
                CompositionTarget.Rendering -= OnRenderFrame;
                _rendering = false;
            }
        }

        private void OnRenderFrame(object sender, EventArgs e)
        {
            if (!IsVisible) { DetachRender(); return; }
            double now = _clock.Elapsed.TotalSeconds;
            double dt = Math.Min(0.05, Math.Max(0.004, now - _lastFrameSec));
            _lastFrameSec = now;

            float master, leftCh, rightCh;
            bool gotAudio = CoreAudioHelper.GetStereoPeaks(out master, out leftCh, out rightCh);
            bool inDemo = DateTime.UtcNow < _demoUntilUtc;

            // If demo preview is active and system audio is silent, synthesize a realistic rhythmic music beat!
            if (inDemo && (!gotAudio || master < 0.015f))
            {
                double beatCycle = Math.Sin(now * 6.8) * 0.5 + 0.5;
                double kick = Math.Pow(Math.Max(0.0, Math.Sin(now * 6.8)), 6.0);
                double groove = 0.24 + 0.36 * beatCycle + 0.38 * kick;
                master = (float)Math.Min(0.95, groove);
                leftCh = (float)Math.Min(0.95, groove * (0.85 + 0.25 * Math.Sin(now * 2.3)));
                rightCh = (float)Math.Min(0.95, groove * (0.85 + 0.25 * Math.Cos(now * 2.7)));
            }

            // Detect sharp beat transients (drum kicks / snare attacks)
            double delta = Math.Max(0.0, master - _prevMasterPeak);
            _prevMasterPeak = master;
            _beatEnergy = Math.Max(_beatEnergy * Math.Exp(-9.5 * dt), Math.Min(1.0, delta * 3.6));

            bool playing = master > 0.008f;
            double riseLerp = 1.0 - Math.Exp(-26.0 * dt);
            double fallLerp = 1.0 - Math.Exp(-10.5 * dt);

            for (int i = 0; i < BarCount; i++)
            {
                double norm = (double)i / (BarCount - 1);
                double chAmp = leftCh * (1.0 - norm) + rightCh * norm;
                double amp = Math.Pow(Math.Max(0.0, Math.Min(1.0, chAmp * 1.45)), 0.72);

                double target;
                if (playing)
                {
                    // Multi-harmonic wave modulation so adjacent bars dance at vividly distinct rhythmic heights!
                    double w1 = 0.52 + 0.48 * Math.Sin(now * _bandFreq[i] + _bandPhase[i]);
                    double w2 = 0.55 + 0.45 * Math.Cos(now * (_bandFreq[i] * 1.63) - _bandPhase[i] * 0.7);
                    double bassCenter = Math.Exp(-Math.Pow((norm - 0.5) * 3.1, 2.0));
                    double beatKick = _beatEnergy * (0.45 + 0.55 * bassCenter) * (0.65 + 0.35 * w2);
                    target = 0.10 + (amp * _bandWeight[i] * (0.38 + 0.62 * w1 * w2)) + beatKick * 0.46;
                    if (target > 1.0) target = 1.0;
                }
                else
                {
                    // Calm breathing idle wave when paused
                    target = 0.07 + 0.04 * (0.5 + 0.5 * Math.Sin(now * 2.2 + i * 0.35));
                }

                double cur = _barLevel[i];
                cur += (target - cur) * (target > cur ? riseLerp : fallLerp);
                _barLevel[i] = cur;
                _barScales[i].ScaleY = Math.Max(0.06, Math.Min(1.0, cur));

                // Gravity peak-hold cap dot
                if (cur >= _capLevel[i])
                {
                    _capLevel[i] = cur;
                    _capVel[i] = 0.0;
                }
                else
                {
                    _capVel[i] += 1.65 * dt;
                    _capLevel[i] = Math.Max(cur, _capLevel[i] - _capVel[i] * dt);
                }
                _capOffsets[i].Y = -(_capLevel[i] * MaxBarHeight);
            }
        }

        private static MusicPlayerInfo DetectRunningMusicPlayer()
        {
            MusicPlayerInfo best = null;
            try
            {
                Process[] procs = Process.GetProcesses();
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    try
                    {
                        string pname = p.ProcessName;
                        for (int m = 0; m < MusicPlayers.Length; m++)
                        {
                            if (!string.Equals(pname, MusicPlayers[m][0], StringComparison.OrdinalIgnoreCase))
                                continue;

                            IntPtr hwnd = p.MainWindowHandle;
                            string title = "";
                            if (hwnd != IntPtr.Zero)
                            {
                                StringBuilder sb = new StringBuilder(256);
                                Native.GetWindowText(hwnd, sb, sb.Capacity);
                                title = CleanTrackTitle(sb.ToString().Trim(), MusicPlayers[m][1]);
                            }
                            string exe = Native.GetProcessPath((uint)p.Id);
                            MusicPlayerInfo info = new MusicPlayerInfo
                            {
                                ProcessKey = MusicPlayers[m][0],
                                AppName = MusicPlayers[m][1],
                                SongTitle = title,
                                ExePath = exe,
                                Hwnd = hwnd
                            };
                            // Prefer the instance that actually has a song title / main window handle
                            if (best == null || (!string.IsNullOrEmpty(info.SongTitle) && string.IsNullOrEmpty(best.SongTitle))
                                || (info.Hwnd != IntPtr.Zero && best.Hwnd == IntPtr.Zero))
                            {
                                best = info;
                            }
                        }
                    }
                    catch { }
                    finally { try { p.Dispose(); } catch { } }
                }
            }
            catch { }
            return best;
        }

        private static string CleanTrackTitle(string raw, string appName)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = raw;
            string[] suffixes = new string[] { " - 网易云音乐", " - QQ音乐", " - 酷狗音乐", " - 酷我音乐", " - 汽水音乐", " - Spotify", " - Apple Music", " - MusicBee", " - foobar2000" };
            for (int i = 0; i < suffixes.Length; i++)
            {
                if (s.EndsWith(suffixes[i], StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(0, s.Length - suffixes[i].Length).Trim();
                    break;
                }
            }
            if (string.Equals(s, appName, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "Spotify Free", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(s, "Spotify Premium", StringComparison.OrdinalIgnoreCase))
                return "";
            return s;
        }

        private void OnDragStart(object sender, MouseButtonEventArgs e)
        {
            _dragging = true;
            _dragStartLeft = Left;
            _dragStartTop = Top;
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            PresentationSource ps = PresentationSource.FromVisual(this);
            _dragDpiX = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            _dragDpiY = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
            _dragStartScreenDip = new Point(pt.X / _dragDpiX, pt.Y / _dragDpiY);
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

            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double nextL = _dragStartLeft + (curX - _dragStartScreenDip.X);
            double nextT = _dragStartTop + (curY - _dragStartScreenDip.Y);
            double centerL = (scrW - ActualWidth) / 2.0;
            if (Math.Abs(nextL - centerL) <= 16.0) nextL = centerL;

            Left = Math.Round(Math.Max(-10, Math.Min(scrW - ActualWidth + 10, nextL)));
            Top = Math.Round(Math.Max(-10, Math.Min(scrH - ActualHeight + 10, nextT)));
            if (_glass.Visibility == Visibility.Visible) _glass.UpdateBackdropPosition(Left, Top);
        }

        private void OnDragEnd(object sender, MouseButtonEventArgs e)
        {
            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            if (_glass.Visibility == Visibility.Visible) _glass.EndFastMove(Left, Top);
            _cfg.MusicVizLeft = Left;
            _cfg.MusicVizTop = Top;
            _cfg.Save();
            e.Handled = true;
        }

        private void OnRightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            if (_activePlayer != null && _activePlayer.Hwnd != IntPtr.Zero)
            {
                ModernUi.AddMenuItem(menu, "打开 " + _activePlayer.AppName, delegate
                {
                    if (Native.IsIconic(_activePlayer.Hwnd)) Native.ShowWindow(_activePlayer.Hwnd, Native.SW_RESTORE);
                    Native.SetForegroundWindow(_activePlayer.Hwnd);
                });
            }
            ModernUi.AddMenuItem(menu, _cfg.MusicVizBorderless ? "切换：带液态玻璃卡片底座" : "切换：无边框纯悬浮音浪", delegate
            {
                _cfg.MusicVizBorderless = !_cfg.MusicVizBorderless;
                _cfg.Save();
                ApplyVisualStyle();
            });
            ModernUi.AddMenuItem(menu, "复位到任务栏正上方", delegate
            {
                _cfg.MusicVizLeft = -1;
                _cfg.MusicVizTop = -1;
                _cfg.Save();
                PositionWidget();
                if (_glass.Visibility == Visibility.Visible) _glass.UpdateBackdropPosition(Left, Top);
            });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "本次先隐藏音乐律动", delegate
            {
                _demoUntilUtc = DateTime.MinValue;
                _userDismissedForSession = true;
                HideAnimated();
            });
            menu.PlacementTarget = this;
            menu.IsOpen = true;
        }

        private static Color LerpColor(Color a, Color b, double t)
        {
            t = Math.Max(0.0, Math.Min(1.0, t));
            return Color.FromRgb(
                (byte)(a.R + (b.R - a.R) * t),
                (byte)(a.G + (b.G - a.G) * t),
                (byte)(a.B + (b.B - a.B) * t));
        }

        protected override void OnClosed(EventArgs e)
        {
            DetachRender();
            base.OnClosed(e);
        }
    }
}

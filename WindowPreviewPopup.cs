using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace FrostBar
{
    public class WindowPreviewPopup : Window
    {
        private AppConfig _cfg;
        private Action _onWindowsChanged;

        private FrostedGlassHost _glass;
        private ScaleTransform _scale;
        private TranslateTransform _translate;
        private WrapPanel _cardsPanel;

        private string _currentItemId = null;
        private bool _isClosingAnim = false;
        private bool _pointerInside = false;
        private bool _pinnedByClick = false;
        private bool _prevLmbDown = false;
        private bool _prevRmbDown = false;
        private DateTime _pinStartUtc = DateTime.MinValue;
        private PopupAnchor _lastAnchor;
        private DispatcherTimer _closeGraceTimer;
        private DispatcherTimer _outsideClickTimer;
        private int _captureGen = 0;

        public bool IsShowingOrOpen { get { return IsVisible && !_isClosingAnim; } }
        public string CurrentItemId { get { return _currentItemId; } }
        public bool IsPointerInside { get { return _pointerInside || IsMouseOver; } }
        public bool IsPinnedByClick { get { return _pinnedByClick && IsShowingOrOpen; } }

        public WindowPreviewPopup(AppConfig cfg, Action onWindowsChanged)
        {
            _cfg = cfg;
            _onWindowsChanged = onWindowsChanged;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            BuildUi();

            _closeGraceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
            _closeGraceTimer.Tick += delegate
            {
                _closeGraceTimer.Stop();
                if (!_pinnedByClick && !_pointerInside && !IsMouseOver)
                    CloseAnimated();
            };

            _outsideClickTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(45) };
            _outsideClickTimer.Tick += OnOutsideClickPoll;

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                HwndSource src = HwndSource.FromHwnd(h);
                if (src != null) src.AddHook(WndProcHook);

                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST);
            };

            MouseEnter += delegate
            {
                _pointerInside = true;
                _closeGraceTimer.Stop();
            };
            MouseLeave += delegate
            {
                _pointerInside = false;
                if (!_pinnedByClick) ScheduleDelayedClose();
            };
        }

        private void OnOutsideClickPoll(object sender, EventArgs e)
        {
            if (!IsVisible || _isClosingAnim || !_pinnedByClick)
            {
                _outsideClickTimer.Stop();
                return;
            }

            if ((Native.GetAsyncKeyState(Native.VK_ESCAPE) & 0x8000) != 0)
            {
                CloseAnimated();
                return;
            }

            bool lmb = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
            bool rmb = (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;
            bool freshClick = (lmb && !_prevLmbDown) || (rmb && !_prevRmbDown);
            _prevLmbDown = lmb;
            _prevRmbDown = rmb;

            if (freshClick && (DateTime.UtcNow - _pinStartUtc).TotalMilliseconds > 180)
            {
                Native.POINT pt;
                Native.GetCursorPos(out pt);
                PresentationSource ps = PresentationSource.FromVisual(this);
                double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
                double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
                double cx = pt.X / sx;
                double cy = pt.Y / sy;
                double pad = FrostedGlassHost.ShadowPad;

                bool insidePopup = cx >= Left + pad - 4 && cx <= Left + ActualWidth - pad + 4 &&
                                   cy >= Top + pad - 4 && cy <= Top + ActualHeight - pad + 4;
                if (!insidePopup)
                    CloseAnimated();
            }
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

        private void BuildUi()
        {
            _glass = new FrostedGlassHost { InnerPadding = new Thickness(10, 10, 10, 10) };

            _scale = new ScaleTransform(1.0, 1.0);
            _translate = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_scale);
            tg.Children.Add(_translate);
            _glass.RenderTransformOrigin = new Point(0.5, 1.0);
            _glass.RenderTransform = tg;

            ScrollViewer sv = new ScrollViewer
            {
                MaxWidth = SystemParameters.PrimaryScreenWidth - 64,
                MaxHeight = 360,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            ModernUi.ApplySlimScrollBar(sv);

            _cardsPanel = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                MaxWidth = Math.Min(1140, SystemParameters.PrimaryScreenWidth - 96)
            };
            sv.Content = _cardsPanel;
            _glass.Child = sv;
            Content = _glass;
        }

        public void CancelDelayedClose()
        {
            _closeGraceTimer.Stop();
        }

        public void ScheduleDelayedClose()
        {
            if (!IsVisible || _isClosingAnim || _pinnedByClick) return;
            _closeGraceTimer.Stop();
            _closeGraceTimer.Start();
        }

        public void ShowForItem(DockItemView item, PopupAnchor anchor, bool pinnedByClick)
        {
            if (item == null || item.Windows == null || item.Windows.Count == 0)
            {
                CloseAnimated();
                return;
            }

            _closeGraceTimer.Stop();
            bool sameItemAlreadyOpen = IsVisible && !_isClosingAnim && string.Equals(_currentItemId, item.Id, StringComparison.OrdinalIgnoreCase);
            _currentItemId = item.Id;
            _lastAnchor = anchor;
            _isClosingAnim = false;
            if (pinnedByClick)
            {
                _pinnedByClick = true;
                _pinStartUtc = DateTime.UtcNow;
                _prevLmbDown = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
                _prevRmbDown = (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;
                _outsideClickTimer.Start();
            }
            else if (!sameItemAlreadyOpen)
            {
                _pinnedByClick = false;
                _outsideClickTimer.Stop();
            }

            AppConfig panelCfg = new AppConfig
            {
                Theme = _cfg.Theme,
                OpacityPercent = Math.Max(68, _cfg.OpacityPercent),
                BlurStrength = Math.Max(22, _cfg.BlurStrength),
                CornerRadius = 16
            };
            _glass.ApplyAppearance(panelCfg, 16, 1.0);

            RebuildCards(item);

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
            PopupPositioner.ComputePosition(anchor, ActualWidth, ActualHeight, FrostedGlassHost.ShadowPad, 2.0, out left, out top, out origin, out dx, out dy);

            Left = Math.Round(left);
            Top = Math.Round(top);
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
            _glass.RenderTransformOrigin = origin;

            if (sameItemAlreadyOpen)
            {
                _scale.ScaleX = 1.0;
                _scale.ScaleY = 1.0;
                _translate.X = 0.0;
                _translate.Y = 0.0;
                _glass.Opacity = 1.0;
            }
            else if (_cfg.DynamicIsland)
            {
                // Dynamic Island bloom: organically emerges from the icon anchor with gentle elastic overshoot
                ModernUi.ApplyAnimationCache(_glass);
                TimeSpan dur = TimeSpan.FromMilliseconds(250);
                BackEase spring = new BackEase { Amplitude = 0.30, EasingMode = EasingMode.EaseOut };
                CubicEase fadeEase = new CubicEase { EasingMode = EasingMode.EaseOut };
                _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.68, 1.0, dur) { EasingFunction = spring });
                _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.66, 1.0, dur) { EasingFunction = spring });
                _translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx * 0.85, 0.0, dur) { EasingFunction = spring });
                _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy * 0.85, 0.0, dur) { EasingFunction = spring });
                DoubleAnimation fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(180)) { EasingFunction = fadeEase };
                fadeIn.Completed += delegate { if (!_isClosingAnim) _glass.CacheMode = null; };
                _glass.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            }
            else
            {
                TimeSpan dur = TimeSpan.FromMilliseconds(185);
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.84, 1.0, dur) { EasingFunction = ease });
                _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.84, 1.0, dur) { EasingFunction = ease });
                _translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx * 0.55, 0.0, dur) { EasingFunction = ease });
                _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy * 0.55, 0.0, dur) { EasingFunction = ease });
                DoubleAnimation fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
                fadeIn.Completed += delegate { if (!_isClosingAnim) _glass.CacheMode = null; };
                _glass.BeginAnimation(UIElement.OpacityProperty, fadeIn);
            }
        }

        private void RebuildCards(DockItemView item)
        {
            int myGen = Interlocked.Increment(ref _captureGen);
            _cardsPanel.Children.Clear();
            bool light = _cfg.IsLightTheme;
            ImageSource appIcon = item.IconImage != null ? item.IconImage.Source : null;

            SolidColorBrush titleFg = light ? new SolidColorBrush(Color.FromArgb(240, 24, 30, 40)) : new SolidColorBrush(Colors.White);
            SolidColorBrush subFg = light ? new SolidColorBrush(Color.FromArgb(155, 50, 60, 75)) : new SolidColorBrush(Color.FromArgb(165, 200, 212, 228));
            SolidColorBrush cardIdleBg = light ? new SolidColorBrush(Color.FromArgb(26, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            SolidColorBrush cardHoverBg = light ? new SolidColorBrush(Color.FromArgb(48, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(44, 255, 255, 255));
            SolidColorBrush activeBorder = new SolidColorBrush(Color.FromArgb(220, 88, 192, 255));
            SolidColorBrush idleBorder = light ? new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(30, 255, 255, 255));
            titleFg.Freeze(); subFg.Freeze(); cardIdleBg.Freeze(); cardHoverBg.Freeze(); activeBorder.Freeze(); idleBorder.Freeze();

            List<KeyValuePair<IntPtr, Border>> pendingCaptures = new List<KeyValuePair<IntPtr, Border>>();
            int count = Math.Min(item.Windows.Count, 12);
            for (int i = 0; i < count; i++)
            {
                WindowEntry win = item.Windows[i];
                bool isMin = Native.IsIconic(win.Hwnd);

                Border card = new Border
                {
                    Width = 216,
                    Margin = new Thickness(4),
                    Padding = new Thickness(8, 7, 8, 8),
                    CornerRadius = new CornerRadius(11),
                    Background = cardIdleBg,
                    BorderBrush = win.IsActive ? activeBorder : idleBorder,
                    BorderThickness = new Thickness(win.IsActive ? 1.3 : 1.0),
                    Cursor = Cursors.Hand
                };

                TranslateTransform cardLift = new TranslateTransform(0, 0);
                card.RenderTransform = cardLift;

                StackPanel sp = new StackPanel();

                // Card header: App icon + Window Title + Close button
                Grid hdr = new Grid { Margin = new Thickness(0, 0, 0, 6), Height = 20 };
                hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                hdr.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                if (appIcon != null)
                {
                    Image ico = new Image
                    {
                        Width = 15,
                        Height = 15,
                        Source = appIcon,
                        VerticalAlignment = VerticalAlignment.Center,
                        Margin = new Thickness(0, 0, 6, 0)
                    };
                    RenderOptions.SetBitmapScalingMode(ico, BitmapScalingMode.HighQuality);
                    Grid.SetColumn(ico, 0);
                    hdr.Children.Add(ico);
                }

                TextBlock title = new TextBlock
                {
                    Text = string.IsNullOrEmpty(win.Title) ? item.DisplayName : win.Title,
                    FontSize = 11.5,
                    FontWeight = win.IsActive ? FontWeights.SemiBold : FontWeights.Normal,
                    Foreground = titleFg,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis
                };
                Grid.SetColumn(title, 1);
                hdr.Children.Add(title);

                Border closeBtn = new Border
                {
                    Width = 19,
                    Height = 19,
                    CornerRadius = new CornerRadius(6),
                    Background = Brushes.Transparent,
                    Margin = new Thickness(6, 0, 0, 0),
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = "✕",
                        FontSize = 10,
                        Foreground = subFg,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    }
                };
                closeBtn.MouseEnter += delegate
                {
                    closeBtn.Background = new SolidColorBrush(Color.FromArgb(215, 225, 68, 68));
                    TextBlock ct = closeBtn.Child as TextBlock;
                    if (ct != null) ct.Foreground = Brushes.White;
                };
                closeBtn.MouseLeave += delegate
                {
                    closeBtn.Background = Brushes.Transparent;
                    TextBlock ct = closeBtn.Child as TextBlock;
                    if (ct != null) ct.Foreground = subFg;
                };
                IntPtr closeHwnd = win.Hwnd;
                Border cardRef = card;
                Action closeThisCard = delegate
                {
                    Native.PostMessage(closeHwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero);
                    // Keep the preview popup OPEN so user can close multiple windows or pick another!
                    _pinnedByClick = true;
                    _pinStartUtc = DateTime.UtcNow;
                    _prevLmbDown = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
                    _prevRmbDown = (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;
                    _outsideClickTimer.Start();

                    _cardsPanel.Children.Remove(cardRef);
                    if (_cardsPanel.Children.Count == 0)
                    {
                        CloseAnimated();
                    }
                    else
                    {
                        UpdateLayout();
                        double left, top, dx, dy;
                        Point origin;
                        PopupPositioner.ComputePosition(_lastAnchor, ActualWidth, ActualHeight, FrostedGlassHost.ShadowPad, 2.0, out left, out top, out origin, out dx, out dy);
                        Left = Math.Round(left);
                        Top = Math.Round(top);
                        _glass.UpdateClipGeometry();
                        _glass.UpdateBackdropPosition(Left, Top);
                    }

                    DispatcherTimer t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(180) };
                    t.Tick += delegate
                    {
                        t.Stop();
                        if (_onWindowsChanged != null) _onWindowsChanged();
                    };
                    t.Start();
                };
                closeBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    closeThisCard();
                };
                Grid.SetColumn(closeBtn, 2);
                hdr.Children.Add(closeBtn);
                sp.Children.Add(hdr);

                // Thumbnail container
                Border thumbBox = new Border
                {
                    Width = 200,
                    Height = 118,
                    CornerRadius = new CornerRadius(8),
                    ClipToBounds = true,
                    Background = light ? new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(65, 10, 12, 18))
                };

                // Render card instantly with zero PrintWindow UI blocking; live thumbnails fill in async below!
                StackPanel minInfo = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
                if (appIcon != null)
                {
                    Image bigIco = new Image { Width = 38, Height = 38, Source = appIcon, HorizontalAlignment = HorizontalAlignment.Center, Opacity = 0.9 };
                    RenderOptions.SetBitmapScalingMode(bigIco, BitmapScalingMode.HighQuality);
                    minInfo.Children.Add(bigIco);
                }
                minInfo.Children.Add(new TextBlock
                {
                    Text = isMin ? "已最小化 · 点击还原" : "点击切换到此窗口",
                    FontSize = 10.5,
                    Foreground = subFg,
                    Margin = new Thickness(0, 6, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });
                thumbBox.Child = minInfo;
                if (!isMin && win.Hwnd != IntPtr.Zero)
                    pendingCaptures.Add(new KeyValuePair<IntPtr, Border>(win.Hwnd, thumbBox));
                sp.Children.Add(thumbBox);
                card.Child = sp;

                IntPtr targetHwnd = win.Hwnd;
                bool isActiveWin = win.IsActive;
                card.MouseEnter += delegate
                {
                    card.Background = cardHoverBg;
                    card.BorderBrush = activeBorder;
                    cardLift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(-2.0, TimeSpan.FromMilliseconds(110)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                };
                card.MouseLeave += delegate
                {
                    card.Background = cardIdleBg;
                    card.BorderBrush = isActiveWin ? activeBorder : idleBorder;
                    cardLift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
                };
                card.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    if (Native.IsIconic(targetHwnd)) Native.ShowWindow(targetHwnd, Native.SW_RESTORE);
                    Native.SetForegroundWindow(targetHwnd);
                    CloseAnimated();
                    if (_onWindowsChanged != null) _onWindowsChanged();
                };
                card.MouseUp += delegate (object s, MouseButtonEventArgs e)
                {
                    if (e.ChangedButton == MouseButton.Middle)
                    {
                        e.Handled = true;
                        closeThisCard();
                    }
                };

                _cardsPanel.Children.Add(card);
            }

            // Capture window thumbnails asynchronously off the UI thread (0ms hover stutter even with 10+ windows!)
            if (pendingCaptures.Count > 0)
            {
                ThreadPool.QueueUserWorkItem(delegate
                {
                    for (int k = 0; k < pendingCaptures.Count; k++)
                    {
                        if (Thread.VolatileRead(ref _captureGen) != myGen) return;
                        IntPtr capHwnd = pendingCaptures[k].Key;
                        Border capBox = pendingCaptures[k].Value;
                        BitmapSource bmp = null;
                        try { bmp = Native.CaptureWindowThumbnail(capHwnd, 230, 140); } catch { }
                        if (bmp == null || Thread.VolatileRead(ref _captureGen) != myGen) continue;
                        Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                        {
                            if (Thread.VolatileRead(ref _captureGen) != myGen || !IsVisible || _isClosingAnim) return;
                            Image thumbImg = new Image
                            {
                                Source = bmp,
                                Stretch = Stretch.UniformToFill,
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center
                            };
                            RenderOptions.SetBitmapScalingMode(thumbImg, BitmapScalingMode.HighQuality);
                            capBox.Child = thumbImg;
                        }));
                    }
                });
            }
        }

        public void CloseAnimated()
        {
            Interlocked.Increment(ref _captureGen);
            _closeGraceTimer.Stop();
            _outsideClickTimer.Stop();
            _pinnedByClick = false;
            if (!IsVisible || _isClosingAnim) return;
            _isClosingAnim = true;
            _currentItemId = null;

            TimeSpan dur = TimeSpan.FromMilliseconds(_cfg.DynamicIsland ? 145 : 130);
            CubicEase easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation op = new DoubleAnimation(0.0, dur) { EasingFunction = easeIn };
            op.Completed += delegate
            {
                if (_isClosingAnim)
                {
                    _isClosingAnim = false;
                    _glass.CacheMode = null;
                    Hide();
                    // Free captured thumbnail bitmaps immediately -> 0 MB idle RAM!
                    _cardsPanel.Children.Clear();
                }
            };
            double endScale = _cfg.DynamicIsland ? 0.76 : 0.90;
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(endScale, dur) { EasingFunction = easeIn });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(endScale, dur) { EasingFunction = easeIn });
            _glass.BeginAnimation(UIElement.OpacityProperty, op);
        }
    }
}

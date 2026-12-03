using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace FrostBar
{
    /// <summary>
    /// Frosted-glass All-Apps switcher drawer for Floating Orb mode (and quick overview),
    /// displaying ALL running & pinned apps in a clean scrollable grid with instant search,
    /// multi-window count badges, and 1-click switch/preview — even with 20+ open apps!
    /// </summary>
    public class AllAppsPopup : Window
    {
        private AppConfig _cfg;
        private Action<DockItemView> _onItemLeftClick;
        private Action<DockItemView> _onItemMiddleClick;
        private Func<DockItemView, ContextMenu> _buildItemMenu;
        private Func<List<DockItemView>> _getFreshItems;
        private Action _onOpenTray;
        private Action _onOpenDesktop;
        private Action _onRestoreFullBar;

        private FrostedGlassHost _glass;
        private ScaleTransform _scale;
        private TranslateTransform _translate;
        private WrapPanel _gridPanel;
        private TextBlock _countLabel;
        private TextBox _searchBox;
        private TextBlock _searchHint;
        private List<DockItemView> _allItems = new List<DockItemView>();
        private bool _isClosingAnim = false;
        private bool _suppressDeactivate = false;

        public bool IsShowingOrOpen { get { return IsVisible && !_isClosingAnim; } }

        public AllAppsPopup(
            AppConfig cfg,
            Action<DockItemView> onItemLeftClick,
            Action<DockItemView> onItemMiddleClick,
            Func<DockItemView, ContextMenu> buildItemMenu,
            Func<List<DockItemView>> getFreshItems,
            Action onOpenTray,
            Action onOpenDesktop,
            Action onRestoreFullBar)
        {
            _cfg = cfg;
            _onItemLeftClick = onItemLeftClick;
            _onItemMiddleClick = onItemMiddleClick;
            _buildItemMenu = buildItemMenu;
            _getFreshItems = getFreshItems;
            _onOpenTray = onOpenTray;
            _onOpenDesktop = onOpenDesktop;
            _onRestoreFullBar = onRestoreFullBar;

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
            };
        }

        private void BuildUi()
        {
            _glass = new FrostedGlassHost { InnerPadding = new Thickness(14, 12, 14, 12) };

            _scale = new ScaleTransform(1.0, 1.0);
            _translate = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_scale);
            tg.Children.Add(_translate);
            _glass.RenderTransformOrigin = new Point(0.5, 1.0);
            _glass.RenderTransform = tg;

            StackPanel root = new StackPanel { Width = 344 };
            _glass.Child = root;
            Content = _glass;

            // Header: title + count + inline search
            Grid hdr = new Grid { Margin = new Thickness(2, 0, 2, 10) };
            StackPanel titleRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            titleRow.Children.Add(new TextBlock
            {
                Text = "全部应用",
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White
            });
            _countLabel = new TextBlock
            {
                Text = "",
                FontSize = 11,
                Foreground = new SolidColorBrush(Color.FromArgb(170, 195, 212, 232)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(6, 1, 0, 0)
            };
            titleRow.Children.Add(_countLabel);
            hdr.Children.Add(titleRow);

            StackPanel rightHdr = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            Border searchWrap = new Border
            {
                Width = 122,
                Height = 25,
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(36, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8, 0, 8, 0)
            };
            Grid sg = new Grid();
            _searchHint = new TextBlock
            {
                Text = "🔍 筛选软件...",
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(135, 210, 220, 236)),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _searchBox = new TextBox
            {
                Background = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Foreground = Brushes.White,
                CaretBrush = Brushes.White,
                FontSize = 11,
                VerticalContentAlignment = VerticalAlignment.Center
            };
            _searchBox.TextChanged += delegate
            {
                _searchHint.Visibility = string.IsNullOrEmpty(_searchBox.Text) ? Visibility.Visible : Visibility.Collapsed;
                RenderTiles();
            };
            sg.Children.Add(_searchHint);
            sg.Children.Add(_searchBox);
            searchWrap.Child = sg;
            rightHdr.Children.Add(searchWrap);

            TextBlock closeHdr = new TextBlock
            {
                Text = "✕",
                FontSize = 11.5,
                Foreground = new SolidColorBrush(Color.FromArgb(180, 220, 228, 240)),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 0, 0),
                Cursor = Cursors.Hand,
                ToolTip = "关闭"
            };
            closeHdr.MouseLeftButtonUp += delegate { CloseAnimated(); };
            rightHdr.Children.Add(closeHdr);

            hdr.Children.Add(rightHdr);
            root.Children.Add(hdr);

            // Scrollable 4-column grid of ALL running & pinned apps
            ScrollViewer sv = new ScrollViewer
            {
                MaxHeight = 336,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            ModernUi.ApplySlimScrollBar(sv);

            _gridPanel = new WrapPanel { Orientation = Orientation.Horizontal, Width = 336 };
            sv.Content = _gridPanel;
            root.Children.Add(sv);

            // Footer with 1-click quick jumps (Tray, Desktop Stack, Restore Full Bar)
            Grid foot = new Grid { Margin = new Thickness(2, 10, 2, 0) };
            StackPanel leftLinks = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            TextBlock trayLink = new TextBlock
            {
                Text = "📥 后台软件",
                FontSize = 10.6,
                Foreground = new SolidColorBrush(Color.FromArgb(225, 130, 208, 255)),
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 12, 0)
            };
            trayLink.MouseLeftButtonUp += delegate { Hide(); if (_onOpenTray != null) _onOpenTray(); };
            leftLinks.Children.Add(trayLink);

            TextBlock deskLink = new TextBlock
            {
                Text = "📂 桌面文件",
                FontSize = 10.6,
                Foreground = new SolidColorBrush(Color.FromArgb(225, 130, 208, 255)),
                Cursor = Cursors.Hand
            };
            deskLink.MouseLeftButtonUp += delegate { Hide(); if (_onOpenDesktop != null) _onOpenDesktop(); };
            leftLinks.Children.Add(deskLink);

            foot.Children.Add(leftLinks);
            TextBlock restoreBtn = new TextBlock
            {
                Text = "⤢ 展开状态栏",
                FontSize = 10.6,
                Foreground = new SolidColorBrush(Color.FromArgb(230, 110, 202, 255)),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.Hand
            };
            restoreBtn.MouseLeftButtonUp += delegate
            {
                Hide();
                if (_onRestoreFullBar != null) _onRestoreFullBar();
            };
            foot.Children.Add(restoreBtn);
            root.Children.Add(foot);
        }

        public void RefreshLiveList()
        {
            if (!IsVisible || _isClosingAnim || _getFreshItems == null) return;
            List<DockItemView> items = _getFreshItems();
            _allItems = new List<DockItemView>();
            if (items != null)
            {
                for (int i = 0; i < items.Count; i++) if (items[i].IsRunning) _allItems.Add(items[i]);
                for (int i = 0; i < items.Count; i++) if (!items[i].IsRunning) _allItems.Add(items[i]);
            }
            RenderTiles();
        }

        private void ScheduleLiveRefresh()
        {
            System.Windows.Threading.DispatcherTimer t = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(220) };
            t.Tick += delegate
            {
                t.Stop();
                RefreshLiveList();
            };
            t.Start();
        }

        public void OpenNear(List<DockItemView> items, PopupAnchor anchor)
        {
            _isClosingAnim = false;
            _suppressDeactivate = false;
            _allItems = new List<DockItemView>();
            if (items != null)
            {
                // Running apps first, then pinned apps
                for (int i = 0; i < items.Count; i++) if (items[i].IsRunning) _allItems.Add(items[i]);
                for (int i = 0; i < items.Count; i++) if (!items[i].IsRunning) _allItems.Add(items[i]);
            }

            AppConfig panelCfg = new AppConfig
            {
                Theme = FrostTheme.Dark,
                OpacityPercent = 82,
                BlurStrength = Math.Max(22, _cfg.BlurStrength),
                CornerRadius = 18
            };
            _glass.ApplyAppearance(panelCfg, 18, 1.0);
            _searchBox.Text = "";
            RenderTiles();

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
            PopupPositioner.ComputePosition(anchor, ActualWidth, ActualHeight, FrostedGlassHost.ShadowPad, 4.0, out left, out top, out origin, out dx, out dy);

            Left = Math.Round(left);
            Top = Math.Round(top);
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
            _glass.RenderTransformOrigin = origin;

            TimeSpan dur = TimeSpan.FromMilliseconds(260);
            ModernUi.ApplyAnimationCache(_glass);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };

            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, 1.0, dur) { EasingFunction = ease });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.42, 1.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0.0, dur) { EasingFunction = ease });
            _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0.0, dur) { EasingFunction = ease });
            DoubleAnimation fadeIn = new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(170)) { EasingFunction = ease };
            fadeIn.Completed += delegate { if (!_isClosingAnim) _glass.CacheMode = null; };
            _glass.BeginAnimation(UIElement.OpacityProperty, fadeIn);

            Activate();
        }

        private void RenderTiles()
        {
            _gridPanel.Children.Clear();
            string q = (_searchBox.Text ?? "").Trim();

            int runningCnt = 0;
            List<DockItemView> matched = new List<DockItemView>();
            for (int i = 0; i < _allItems.Count; i++)
            {
                DockItemView it = _allItems[i];
                if (it.IsRunning) runningCnt++;
                if (q.Length == 0 || (it.DisplayName != null && it.DisplayName.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0))
                    matched.Add(it);
            }
            _countLabel.Text = string.Format("{0} 个运行中 / 共 {1}", runningCnt, _allItems.Count);

            if (matched.Count == 0)
            {
                _gridPanel.Children.Add(new TextBlock
                {
                    Text = "没有匹配的软件",
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromArgb(170, 210, 220, 232)),
                    Margin = new Thickness(10, 20, 10, 20)
                });
                return;
            }

            Brush idleBg = new SolidColorBrush(Color.FromArgb(20, 255, 255, 255));
            idleBg.Freeze();
            Brush activeBg = new SolidColorBrush(Color.FromArgb(46, 62, 168, 255));
            activeBg.Freeze();
            Brush hoverBg = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255));
            hoverBg.Freeze();
            Brush idleBorder = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
            idleBorder.Freeze();
            Brush activeBorder = new SolidColorBrush(Color.FromArgb(185, 108, 204, 255));
            activeBorder.Freeze();
            Brush txtBr = new SolidColorBrush(Color.FromArgb(242, 240, 245, 252));
            txtBr.Freeze();

            for (int i = 0; i < matched.Count; i++)
            {
                DockItemView item = matched[i];
                Brush normalBg = item.IsActive ? activeBg : idleBg;
                Brush normalBr = item.IsActive ? activeBorder : idleBorder;

                Border tile = new Border
                {
                    Width = 78,
                    Height = 76,
                    Margin = new Thickness(3),
                    Padding = new Thickness(4, 7, 4, 5),
                    CornerRadius = new CornerRadius(12),
                    Background = normalBg,
                    BorderBrush = normalBr,
                    BorderThickness = new Thickness(1),
                    Cursor = Cursors.Hand,
                    ToolTip = item.DisplayName
                };

                Grid inner = new Grid();
                StackPanel sp = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                Grid iconWrap = new Grid { Width = 36, Height = 36, HorizontalAlignment = HorizontalAlignment.Center };
                Image ico = new Image
                {
                    Width = 32,
                    Height = 32,
                    Source = item.IconImage != null ? item.IconImage.Source : null,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                RenderOptions.SetBitmapScalingMode(ico, BitmapScalingMode.HighQuality);
                iconWrap.Children.Add(ico);

                if (item.Windows.Count > 1)
                {
                    iconWrap.Children.Add(new Border
                    {
                        MinWidth = 15,
                        Height = 15,
                        CornerRadius = new CornerRadius(7.5),
                        Padding = new Thickness(3, 0, 3, 0),
                        Background = new SolidColorBrush(Color.FromArgb(235, 48, 152, 248)),
                        BorderBrush = new SolidColorBrush(Color.FromArgb(170, 255, 255, 255)),
                        BorderThickness = new Thickness(0.8),
                        HorizontalAlignment = HorizontalAlignment.Right,
                        VerticalAlignment = VerticalAlignment.Top,
                        Child = new TextBlock
                        {
                            Text = item.Windows.Count > 9 ? "9+" : item.Windows.Count.ToString(),
                            FontSize = 8.8,
                            FontWeight = FontWeights.Bold,
                            Foreground = Brushes.White,
                            HorizontalAlignment = HorizontalAlignment.Center,
                            VerticalAlignment = VerticalAlignment.Center
                        }
                    });
                }
                sp.Children.Add(iconWrap);

                sp.Children.Add(new TextBlock
                {
                    Text = item.DisplayName,
                    FontSize = 10.2,
                    Foreground = txtBr,
                    TextAlignment = TextAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 68,
                    Margin = new Thickness(0, 4, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Center
                });

                if (item.IsRunning)
                {
                    sp.Children.Add(new Border
                    {
                        Width = item.IsActive ? 14 : 5,
                        Height = 2.6,
                        CornerRadius = new CornerRadius(1.3),
                        Background = item.IsActive
                            ? new SolidColorBrush(Color.FromArgb(250, 96, 206, 255))
                            : new SolidColorBrush(Color.FromArgb(175, 210, 222, 238)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 3, 0, 0)
                    });
                }

                inner.Children.Add(sp);
                tile.Child = inner;

                tile.MouseEnter += delegate { tile.Background = hoverBg; tile.BorderBrush = activeBorder; };
                tile.MouseLeave += delegate { tile.Background = normalBg; tile.BorderBrush = normalBr; };
                tile.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    Hide();
                    if (_onItemLeftClick != null) _onItemLeftClick(item);
                };
                tile.MouseUp += delegate (object s, MouseButtonEventArgs e)
                {
                    if (e.ChangedButton == MouseButton.Middle)
                    {
                        e.Handled = true;
                        // Keep AllAppsPopup open so user can middle-click close multiple apps cleanly!
                        if (_onItemMiddleClick != null) _onItemMiddleClick(item);
                        ScheduleLiveRefresh();
                    }
                };
                tile.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
                {
                    e.Handled = true;
                    if (_buildItemMenu == null) return;
                    // Keep AllAppsPopup OPEN while the frosted right-click menu is active!
                    _suppressDeactivate = true;
                    ContextMenu menu = _buildItemMenu(item);
                    if (menu == null) { _suppressDeactivate = false; return; }
                    menu.Closed += delegate
                    {
                        _suppressDeactivate = false;
                        ScheduleLiveRefresh();
                    };
                    menu.PlacementTarget = tile;
                    menu.Placement = System.Windows.Controls.Primitives.PlacementMode.MousePoint;
                    menu.IsOpen = true;
                };

                _gridPanel.Children.Add(tile);
            }
        }

        public void CloseAnimated()
        {
            if (!IsVisible || _isClosingAnim) return;
            _isClosingAnim = true;
            ModernUi.ApplyAnimationCache(_glass);

            TimeSpan dur = TimeSpan.FromMilliseconds(150);
            CubicEase easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };
            DoubleAnimation op = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(130)) { EasingFunction = easeIn };
            op.Completed += delegate
            {
                if (_isClosingAnim)
                {
                    _isClosingAnim = false;
                    _glass.CacheMode = null;
                    Hide();
                    _gridPanel.Children.Clear();
                }
            };
            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, dur) { EasingFunction = easeIn });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.55, dur) { EasingFunction = easeIn });
            _glass.BeginAnimation(UIElement.OpacityProperty, op);
        }
    }
}

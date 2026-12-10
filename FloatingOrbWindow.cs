using System;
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
    /// Resizable multi-shape frosted-glass Floating Status Orb supporting:
    /// - Pill (长条胶囊)
    /// - Circle (圆形悬浮球)
    /// - RoundedSquare (圆角方形卡片)
    /// - VerticalPill (竖条胶囊)
    /// Supports direct edge/corner drag-to-resize (70%..165%), magnetic screen-edge snap,
    /// optical cursor-following glass spotlight, and 1-click access to All Apps & Radial Wheel.
    /// </summary>
    public class FloatingOrbWindow : Window
    {
        private AppConfig _cfg;
        private Action _onRestoreBar;
        private Action<PopupAnchor, bool> _onOpenControlCenter;
        private Action<PopupAnchor> _onOpenAllApps;
        private Action<PopupAnchor> _onOpenTray;
        private Action<PopupAnchor> _onOpenDesktopStack;
        private Action<PopupAnchor> _onOpenSettings;
        private Action _onOpenRadialWheel;
        private Action _onToggleIme;
        private Action<int> _onVolumeDelta;
        private Action _onExitRequested;

        private FrostedGlassHost _glass;
        private ScaleTransform _popScale;
        private Grid _shapeHost;
        private ScaleTransform _contentScale;

        // Reusable live controls re-composed cleanly per shape
        private Border _wheelDotBtn;
        private Border _appsBtn;
        private TextBlock _appsCountText;
        private TextBlock _timeText;
        private TextBlock _dateText;
        private Border _imeChip;
        private TextBlock _imeText;
        private Border _wifiBtn;
        private Canvas _wifiIcon;
        private Border _volBtn;
        private Canvas _volIcon;
        private Border _showDeskBtn;
        private Canvas _showDeskIcon;
        private Border _thisPcBtn;
        private Canvas _thisPcIcon;
        private Border _recycleBtn;
        private Canvas _recycleIcon;
        private Border _expandBtn;

        private OrbShapeMode _builtShape = (OrbShapeMode)(-1);

        // Drag-to-move & direct edge/corner drag-to-resize state
        private bool _dragging = false;
        private bool _dragMoved = false;
        private int _resizeMask = 0; // bit 1=Left, 2=Right, 4=Top, 8=Bottom
        private Point _dragStartScreen;
        private double _dragStartLeft;
        private double _dragStartTop;
        private double _dragStartW;
        private double _dragStartH;
        private int _resizeStartScalePct = 100;
        private DateTime _lastClickTime = DateTime.MinValue;

        private NetworkStatusInfo _net;
        private int _vol = 50;
        private bool _muted = false;
        private string _imeLabel = "中";
        private bool _imeCn = true;
        private int _runningApps = 0;
        private bool _hasTrash = false;

        public FloatingOrbWindow(
            AppConfig cfg,
            Action onRestoreBar,
            Action<PopupAnchor, bool> onOpenControlCenter,
            Action<PopupAnchor> onOpenAllApps,
            Action<PopupAnchor> onOpenTray,
            Action<PopupAnchor> onOpenDesktopStack,
            Action<PopupAnchor> onOpenSettings,
            Action onOpenRadialWheel,
            Action onToggleIme,
            Action<int> onVolumeDelta,
            Action onExitRequested)
        {
            _cfg = cfg;
            _onRestoreBar = onRestoreBar;
            _onOpenControlCenter = onOpenControlCenter;
            _onOpenAllApps = onOpenAllApps;
            _onOpenTray = onOpenTray;
            _onOpenDesktopStack = onOpenDesktopStack;
            _onOpenSettings = onOpenSettings;
            _onOpenRadialWheel = onOpenRadialWheel;
            _onToggleIme = onToggleIme;
            _onVolumeDelta = onVolumeDelta;
            _onExitRequested = onExitRequested;

            Title = "FrostBar Orb";
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            SizeToContent = SizeToContent.WidthAndHeight;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            InitControls();

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                HwndSource src = HwndSource.FromHwnd(h);
                if (src != null) src.AddHook(WndProcHook);
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST);
            };

            MouseLeftButtonDown += OnOrbMouseDown;
            MouseMove += OnOrbMouseMove;
            MouseLeftButtonUp += OnOrbMouseUp;
            MouseLeave += delegate
            {
                if (_resizeMask == 0) Cursor = Cursors.Arrow;
                _glass.SetSpotlight(0.5, 0.5, false);
            };
            LostMouseCapture += delegate { _dragging = false; _resizeMask = 0; Cursor = Cursors.Arrow; };
            MouseRightButtonUp += OnOrbRightClick;
            MouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                e.Handled = true;
                if (_onVolumeDelta != null) _onVolumeDelta(e.Delta > 0 ? 4 : -4);
            };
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

        private void InitControls()
        {
            _glass = new FrostedGlassHost { InnerPadding = new Thickness(10, 6, 8, 6) };
            _popScale = new ScaleTransform(1.0, 1.0);
            _glass.RenderTransformOrigin = new Point(0.5, 0.5);
            _glass.RenderTransform = _popScale;

            _contentScale = new ScaleTransform(1.0, 1.0);
            _shapeHost = new Grid { LayoutTransform = _contentScale };
            _glass.Child = _shapeHost;
            Content = _glass;

            // 1. Glowing Wheel Hub Button
            _wheelDotBtn = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Cursor = Cursors.Hand,
                ToolTip = "点击呼出径向轮盘（按住 Ctrl 随时呼出 · 滚轮翻页）",
                Background = new LinearGradientBrush(Color.FromArgb(245, 96, 208, 255), Color.FromArgb(245, 42, 138, 245), 45),
                BorderBrush = new SolidColorBrush(Color.FromArgb(150, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = new Ellipse
                {
                    Width = 7,
                    Height = 7,
                    Fill = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            _wheelDotBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                if (_onOpenRadialWheel != null) _onOpenRadialWheel();
            };

            // 2. All-Apps Counter Pill (⊞ N)
            _appsCountText = new TextBlock
            {
                Text = "⊞",
                FontSize = 10.8,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _appsBtn = new Border
            {
                Height = 22,
                MinWidth = 28,
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(6, 0, 6, 0),
                Background = new SolidColorBrush(Color.FromArgb(30, 82, 186, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(85, 108, 202, 255)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = "点击查看全部运行中与固定软件（支持滚动与筛选）",
                Child = _appsCountText
            };
            _appsBtn.MouseEnter += delegate { _appsBtn.Background = new SolidColorBrush(Color.FromArgb(62, 86, 192, 255)); };
            _appsBtn.MouseLeave += delegate { _appsBtn.Background = new SolidColorBrush(Color.FromArgb(30, 82, 186, 255)); };
            _appsBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                if (_onOpenAllApps != null) _onOpenAllApps(BuildAnchorForElement(_appsBtn));
            };

            // 3. Time & Date
            _timeText = new TextBlock
            {
                Text = DateTime.Now.ToString("HH:mm"),
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };
            _dateText = new TextBlock
            {
                Text = DateTime.Now.ToString("M/d ddd"),
                FontSize = 9.5,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            // 4. IME Chip
            _imeText = new TextBlock
            {
                Text = "中",
                FontSize = 10.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _imeChip = new Border
            {
                Width = 20,
                Height = 20,
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                ToolTip = "点击秒切中/英输入法",
                Child = _imeText
            };
            _imeChip.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                if (_onToggleIme != null) _onToggleIme();
            };

            // 5. Wi-Fi Icon
            _wifiIcon = new Canvas { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _wifiBtn = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = "Wi-Fi 状态（点击打开快捷控制）",
                Child = _wifiIcon
            };
            _wifiBtn.MouseEnter += delegate { _wifiBtn.Background = GetHoverBrush(); };
            _wifiBtn.MouseLeave += delegate { _wifiBtn.Background = Brushes.Transparent; };
            _wifiBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                if (_onOpenControlCenter != null) _onOpenControlCenter(BuildAnchorForElement(_wifiBtn), true);
            };

            // 6. Volume Icon
            _volIcon = new Canvas { Width = 16, Height = 16, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _volBtn = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = "音量（滚轮可调 · 点击打开控制中心）",
                Child = _volIcon
            };
            _volBtn.MouseEnter += delegate { _volBtn.Background = GetHoverBrush(); };
            _volBtn.MouseLeave += delegate { _volBtn.Background = Brushes.Transparent; };
            _volBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                if (_onOpenControlCenter != null) _onOpenControlCenter(BuildAnchorForElement(_volBtn), false);
            };

            // 6b. One-Click Show Desktop Button (Win+D)
            _showDeskIcon = new Canvas { Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _showDeskBtn = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = "一键显示桌面（最小化/恢复全部窗口）",
                Child = _showDeskIcon
            };
            _showDeskBtn.MouseEnter += delegate { _showDeskBtn.Background = GetHoverBrush(); };
            _showDeskBtn.MouseLeave += delegate { _showDeskBtn.Background = Brushes.Transparent; };
            _showDeskBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                Native.SendWinCombo(Native.VK_D);
            };

            // 6c. This PC (此电脑) Quick Button
            _thisPcIcon = new Canvas { Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _thisPcBtn = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = "打开此电脑 / 我的电脑",
                Child = _thisPcIcon
            };
            _thisPcBtn.MouseEnter += delegate { _thisPcBtn.Background = GetHoverBrush(); };
            _thisPcBtn.MouseLeave += delegate { _thisPcBtn.Background = Brushes.Transparent; };
            _thisPcBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                Native.OpenThisPc();
            };

            // 6d. Recycle Bin (回收站) Quick Button (Left-click open, Right-click empty!)
            _recycleIcon = new Canvas { Width = 15, Height = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            _recycleBtn = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(7),
                Background = Brushes.Transparent,
                Cursor = Cursors.Hand,
                ToolTip = "打开回收站（右键一键清空）",
                Child = _recycleIcon
            };
            _recycleBtn.MouseEnter += delegate { _recycleBtn.Background = GetHoverBrush(); };
            _recycleBtn.MouseLeave += delegate { _recycleBtn.Background = Brushes.Transparent; };
            _recycleBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                Native.OpenRecycleBin();
            };
            _recycleBtn.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, "🗑 打开回收站", delegate { Native.OpenRecycleBin(); });
                ModernUi.AddMenuItem(menu, "✨ 清空回收站...", delegate
                {
                    Native.EmptyRecycleBinWithConfirm(new WindowInteropHelper(this).Handle);
                    _hasTrash = Native.GetRecycleBinItemCount() > 0;
                    RedrawIcons();
                });
                menu.PlacementTarget = _recycleBtn;
                IntPtr hOrb = new WindowInteropHelper(this).Handle;
                if (hOrb != IntPtr.Zero) Native.SetForegroundWindow(hOrb);
                menu.IsOpen = true;
            };

            // 7. Restore Full Bar Button (⤢)
            _expandBtn = new Border
            {
                Width = 22,
                Height = 22,
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                Cursor = Cursors.Hand,
                ToolTip = "展开完整 FrostBar 状态栏（也可双击悬浮球）",
                Child = new TextBlock
                {
                    Text = "⤢",
                    FontSize = 11.2,
                    FontWeight = FontWeights.SemiBold,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            _expandBtn.MouseEnter += delegate { _expandBtn.Background = new SolidColorBrush(Color.FromArgb(62, 86, 192, 255)); };
            _expandBtn.MouseLeave += delegate { _expandBtn.Background = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)); };
            _expandBtn.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (_dragMoved || _resizeMask != 0) return;
                e.Handled = true;
                if (_onRestoreBar != null) _onRestoreBar();
            };

            BuildShapeLayout(_cfg.OrbShape);
        }

        private void DetachFromParent(UIElement el)
        {
            if (el == null) return;
            Panel p = VisualTreeHelper.GetParent(el) as Panel;
            if (p != null) p.Children.Remove(el);
        }

        private void BuildShapeLayout(OrbShapeMode shape)
        {
            _builtShape = shape;
            DetachFromParent(_wheelDotBtn);
            DetachFromParent(_appsBtn);
            DetachFromParent(_timeText);
            DetachFromParent(_dateText);
            DetachFromParent(_imeChip);
            DetachFromParent(_wifiBtn);
            DetachFromParent(_volBtn);
            DetachFromParent(_showDeskBtn);
            DetachFromParent(_thisPcBtn);
            DetachFromParent(_recycleBtn);
            DetachFromParent(_expandBtn);
            _shapeHost.Children.Clear();
            _shapeHost.Width = double.NaN;
            _shapeHost.Height = double.NaN;

            if (shape == OrbShapeMode.Circle)
            {
                // True 1:1 Circular Floating Orb!
                _glass.InnerPadding = new Thickness(6);
                _shapeHost.Width = 92;
                _shapeHost.Height = 92;

                StackPanel col = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                // Row 1: mini wheel dot + compact All-Apps pill
                StackPanel topRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 1)
                };
                _wheelDotBtn.Width = 15;
                _wheelDotBtn.Height = 15;
                _wheelDotBtn.CornerRadius = new CornerRadius(7.5);
                _wheelDotBtn.Margin = new Thickness(0, 0, 3, 0);
                _appsBtn.Height = 16;
                _appsBtn.MinWidth = 24;
                _appsBtn.Padding = new Thickness(5, 0, 5, 0);
                _appsBtn.Margin = new Thickness(0);
                _appsCountText.FontSize = 9.0;
                topRow.Children.Add(_wheelDotBtn);
                topRow.Children.Add(_appsBtn);
                col.Children.Add(topRow);

                // Row 2: crisp bold time
                _timeText.FontSize = 16.5;
                _timeText.Margin = new Thickness(0, 0, 0, 2);
                col.Children.Add(_timeText);

                // Row 3: quick system trio [此电脑] [回收站] [一键桌面]
                StackPanel quickRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 1)
                };
                _thisPcBtn.Width = 17; _thisPcBtn.Height = 17; _thisPcBtn.Margin = new Thickness(0, 0, 2, 0);
                _recycleBtn.Width = 17; _recycleBtn.Height = 17; _recycleBtn.Margin = new Thickness(0, 0, 2, 0);
                _showDeskBtn.Width = 17; _showDeskBtn.Height = 17; _showDeskBtn.Margin = new Thickness(0);
                quickRow.Children.Add(_thisPcBtn);
                quickRow.Children.Add(_recycleBtn);
                quickRow.Children.Add(_showDeskBtn);
                col.Children.Add(quickRow);

                // Row 4: micro status trio [中] [Wi-Fi] [Vol]
                StackPanel statusRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _imeChip.Width = 15;
                _imeChip.Height = 15;
                _imeText.FontSize = 8.8;
                _imeChip.Margin = new Thickness(0, 0, 2, 0);
                _wifiBtn.Width = 16;
                _wifiBtn.Height = 16;
                _wifiBtn.Margin = new Thickness(0, 0, 1, 0);
                _volBtn.Width = 16;
                _volBtn.Height = 16;
                _volBtn.Margin = new Thickness(0);
                statusRow.Children.Add(_imeChip);
                statusRow.Children.Add(_wifiBtn);
                statusRow.Children.Add(_volBtn);
                col.Children.Add(statusRow);

                _shapeHost.Children.Add(col);
            }
            else if (shape == OrbShapeMode.RoundedSquare)
            {
                // Sleek Squircle Dashboard Card
                _glass.InnerPadding = new Thickness(9, 8, 9, 8);
                _shapeHost.Width = 104;
                _shapeHost.Height = 104;

                Grid card = new Grid();
                card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                card.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
                card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                card.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

                // Top bar: [◎] [⊞ N] [⤢]
                Grid topRow = new Grid();
                _wheelDotBtn.Width = 18;
                _wheelDotBtn.Height = 18;
                _wheelDotBtn.CornerRadius = new CornerRadius(9);
                _wheelDotBtn.Margin = new Thickness(0);
                _wheelDotBtn.HorizontalAlignment = HorizontalAlignment.Left;
                topRow.Children.Add(_wheelDotBtn);

                _appsBtn.Height = 18;
                _appsBtn.MinWidth = 26;
                _appsBtn.Padding = new Thickness(5, 0, 5, 0);
                _appsBtn.Margin = new Thickness(0);
                _appsCountText.FontSize = 9.5;
                _appsBtn.HorizontalAlignment = HorizontalAlignment.Center;
                topRow.Children.Add(_appsBtn);

                _expandBtn.Width = 18;
                _expandBtn.Height = 18;
                _expandBtn.CornerRadius = new CornerRadius(9);
                _expandBtn.Margin = new Thickness(0);
                _expandBtn.HorizontalAlignment = HorizontalAlignment.Right;
                topRow.Children.Add(_expandBtn);
                Grid.SetRow(topRow, 0);
                card.Children.Add(topRow);

                // Center: big time + date
                StackPanel mid = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _timeText.FontSize = 19.5;
                _timeText.Margin = new Thickness(0);
                _dateText.FontSize = 9.2;
                _dateText.Margin = new Thickness(0, -1, 0, 0);
                mid.Children.Add(_timeText);
                mid.Children.Add(_dateText);
                Grid.SetRow(mid, 1);
                card.Children.Add(mid);

                // Quick row: [此电脑] [回收站] [一键桌面]
                StackPanel sysQuick = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 2)
                };
                _thisPcBtn.Width = 22; _thisPcBtn.Height = 19; _thisPcBtn.Margin = new Thickness(0, 0, 4, 0);
                _recycleBtn.Width = 22; _recycleBtn.Height = 19; _recycleBtn.Margin = new Thickness(0, 0, 4, 0);
                _showDeskBtn.Width = 22; _showDeskBtn.Height = 19; _showDeskBtn.Margin = new Thickness(0);
                sysQuick.Children.Add(_thisPcBtn);
                sysQuick.Children.Add(_recycleBtn);
                sysQuick.Children.Add(_showDeskBtn);
                Grid.SetRow(sysQuick, 2);
                card.Children.Add(sysQuick);

                // Bottom: [中] [Wi-Fi] [Vol]
                StackPanel bot = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    HorizontalAlignment = HorizontalAlignment.Center
                };
                _imeChip.Width = 18;
                _imeChip.Height = 18;
                _imeText.FontSize = 9.8;
                _imeChip.Margin = new Thickness(0, 0, 5, 0);
                _wifiBtn.Width = 21;
                _wifiBtn.Height = 19;
                _wifiBtn.Margin = new Thickness(0, 0, 4, 0);
                _volBtn.Width = 21;
                _volBtn.Height = 19;
                _volBtn.Margin = new Thickness(0);
                bot.Children.Add(_imeChip);
                bot.Children.Add(_wifiBtn);
                bot.Children.Add(_volBtn);
                Grid.SetRow(bot, 3);
                card.Children.Add(bot);

                _shapeHost.Children.Add(card);
            }
            else if (shape == OrbShapeMode.VerticalPill)
            {
                // Slim Vertical Status Capsule
                _glass.InnerPadding = new Thickness(6, 9, 6, 8);

                StackPanel col = new StackPanel
                {
                    Orientation = Orientation.Vertical,
                    HorizontalAlignment = HorizontalAlignment.Center
                };

                _wheelDotBtn.Width = 22;
                _wheelDotBtn.Height = 22;
                _wheelDotBtn.CornerRadius = new CornerRadius(11);
                _wheelDotBtn.Margin = new Thickness(0, 0, 0, 5);
                _wheelDotBtn.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(_wheelDotBtn);

                _appsBtn.Height = 20;
                _appsBtn.MinWidth = 30;
                _appsBtn.Padding = new Thickness(5, 0, 5, 0);
                _appsBtn.Margin = new Thickness(0, 0, 0, 5);
                _appsCountText.FontSize = 10.0;
                _appsBtn.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(_appsBtn);

                _thisPcBtn.Width = 24; _thisPcBtn.Height = 21; _thisPcBtn.Margin = new Thickness(0, 0, 0, 2);
                col.Children.Add(_thisPcBtn);
                _recycleBtn.Width = 24; _recycleBtn.Height = 21; _recycleBtn.Margin = new Thickness(0, 0, 0, 4);
                col.Children.Add(_recycleBtn);

                _timeText.FontSize = 12.2;
                _timeText.Margin = new Thickness(0, 0, 0, 4);
                col.Children.Add(_timeText);

                _imeChip.Width = 20;
                _imeChip.Height = 20;
                _imeText.FontSize = 10.5;
                _imeChip.Margin = new Thickness(0, 0, 0, 4);
                col.Children.Add(_imeChip);

                _wifiBtn.Width = 24;
                _wifiBtn.Height = 21;
                _wifiBtn.Margin = new Thickness(0, 0, 0, 2);
                col.Children.Add(_wifiBtn);

                _volBtn.Width = 24;
                _volBtn.Height = 21;
                _volBtn.Margin = new Thickness(0, 0, 0, 2);
                col.Children.Add(_volBtn);

                _showDeskBtn.Width = 24;
                _showDeskBtn.Height = 21;
                _showDeskBtn.Margin = new Thickness(0, 0, 0, 5);
                col.Children.Add(_showDeskBtn);

                _expandBtn.Width = 22;
                _expandBtn.Height = 22;
                _expandBtn.CornerRadius = new CornerRadius(11);
                _expandBtn.Margin = new Thickness(0);
                _expandBtn.HorizontalAlignment = HorizontalAlignment.Center;
                col.Children.Add(_expandBtn);

                _shapeHost.Children.Add(col);
            }
            else
            {
                // Classic Horizontal Pill (长条胶囊)
                _glass.InnerPadding = new Thickness(10, 6, 8, 6);

                StackPanel row = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    VerticalAlignment = VerticalAlignment.Center
                };

                _wheelDotBtn.Width = 22;
                _wheelDotBtn.Height = 22;
                _wheelDotBtn.CornerRadius = new CornerRadius(11);
                _wheelDotBtn.Margin = new Thickness(0, 0, 6, 0);
                _wheelDotBtn.HorizontalAlignment = HorizontalAlignment.Center;
                row.Children.Add(_wheelDotBtn);

                _appsBtn.Height = 22;
                _appsBtn.MinWidth = 28;
                _appsBtn.Padding = new Thickness(6, 0, 6, 0);
                _appsBtn.Margin = new Thickness(0, 0, 4, 0);
                _appsCountText.FontSize = 10.8;
                _appsBtn.HorizontalAlignment = HorizontalAlignment.Center;
                row.Children.Add(_appsBtn);

                _thisPcBtn.Width = 23; _thisPcBtn.Height = 23; _thisPcBtn.Margin = new Thickness(0);
                row.Children.Add(_thisPcBtn);
                _recycleBtn.Width = 23; _recycleBtn.Height = 23; _recycleBtn.Margin = new Thickness(0, 0, 5, 0);
                row.Children.Add(_recycleBtn);

                _timeText.FontSize = 13.5;
                _timeText.Margin = new Thickness(0, 0, 7, 0);
                row.Children.Add(_timeText);

                _imeChip.Width = 20;
                _imeChip.Height = 20;
                _imeText.FontSize = 10.8;
                _imeChip.Margin = new Thickness(0, 0, 4, 0);
                row.Children.Add(_imeChip);

                _wifiBtn.Width = 23;
                _wifiBtn.Height = 23;
                _wifiBtn.Margin = new Thickness(0);
                row.Children.Add(_wifiBtn);

                _volBtn.Width = 23;
                _volBtn.Height = 23;
                _volBtn.Margin = new Thickness(0);
                row.Children.Add(_volBtn);

                _showDeskBtn.Width = 23;
                _showDeskBtn.Height = 23;
                _showDeskBtn.Margin = new Thickness(0);
                row.Children.Add(_showDeskBtn);

                _expandBtn.Width = 22;
                _expandBtn.Height = 22;
                _expandBtn.CornerRadius = new CornerRadius(11);
                _expandBtn.Margin = new Thickness(4, 0, 0, 0);
                _expandBtn.HorizontalAlignment = HorizontalAlignment.Center;
                row.Children.Add(_expandBtn);

                _shapeHost.Children.Add(row);
            }
        }

        private Brush GetHoverBrush()
        {
            return _cfg.IsLightTheme
                ? new SolidColorBrush(Color.FromArgb(30, 0, 0, 0))
                : new SolidColorBrush(Color.FromArgb(36, 255, 255, 255));
        }

        public PopupAnchor BuildAnchorForElement(FrameworkElement el)
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double cx = Left + ActualWidth / 2.0;
            double cy = Top + ActualHeight / 2.0;
            if (el != null && el.IsLoaded)
            {
                try
                {
                    Point p = el.TranslatePoint(new Point(el.ActualWidth / 2.0, el.ActualHeight / 2.0), this);
                    cx = Left + p.X;
                    cy = Top + p.Y;
                }
                catch { }
            }

            DockEdge edge;
            if (_cfg.OrbShape == OrbShapeMode.VerticalPill)
                edge = (cx < scrW / 2.0) ? DockEdge.Left : DockEdge.Right;
            else
                edge = (cy < scrH / 2.0) ? DockEdge.Top : DockEdge.Bottom;

            return new PopupAnchor
            {
                Edge = edge,
                AnchorCenterX = cx,
                AnchorCenterY = cy,
                BarVisualLeft = Left + FrostedGlassHost.ShadowPad,
                BarVisualRight = Left + ActualWidth - FrostedGlassHost.ShadowPad,
                BarVisualTop = Top + FrostedGlassHost.ShadowPad,
                BarVisualBottom = Top + ActualHeight - FrostedGlassHost.ShadowPad,
                BarOuterLeft = Left,
                BarOuterWidth = Math.Max(620.0, ActualWidth)
            };
        }

        public void ShowOrb()
        {
            ApplyAppearance();
            if (!IsVisible) Show();
            UpdateLayout();
            ApplyDynamicRadius();
            PositionOrb();

            _popScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.65, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 } });
            _popScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.65, 1.0, TimeSpan.FromMilliseconds(200)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.22 } });
            _glass.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(140)));
        }

        public void ApplyAppearance()
        {
            if (_builtShape != _cfg.OrbShape)
                BuildShapeLayout(_cfg.OrbShape);

            double s = Math.Max(0.70, Math.Min(1.65, _cfg.OrbScalePercent / 100.0));
            _contentScale.ScaleX = s;
            _contentScale.ScaleY = s;

            bool light = _cfg.IsLightTheme;
            Brush primaryFg = light
                ? new SolidColorBrush(Color.FromArgb(242, 22, 26, 34))
                : new SolidColorBrush(Color.FromArgb(248, 245, 248, 254));
            Brush subFg = light
                ? new SolidColorBrush(Color.FromArgb(165, 50, 60, 74))
                : new SolidColorBrush(Color.FromArgb(165, 195, 210, 228));

            _timeText.Foreground = primaryFg;
            _dateText.Foreground = subFg;
            if (_appsCountText != null) _appsCountText.Foreground = primaryFg;
            TextBlock expTxt = _expandBtn.Child as TextBlock;
            if (expTxt != null) expTxt.Foreground = primaryFg;

            RedrawIcons();
            UpdateImeChip();
            if (IsVisible) UpdateLayout();
            ApplyDynamicRadius();
        }

        private void ApplyDynamicRadius()
        {
            double s = Math.Max(0.70, Math.Min(1.65, _cfg.OrbScalePercent / 100.0));
            double r;
            if (_cfg.OrbShape == OrbShapeMode.Circle)
            {
                double innerDim = Math.Max(60.0, Math.Min(_glass.ActualWidth, _glass.ActualHeight));
                r = (innerDim > 0 && _glass.ActualWidth > 0) ? (innerDim / 2.0) : (45.0 * s);
            }
            else if (_cfg.OrbShape == OrbShapeMode.RoundedSquare)
            {
                r = Math.Round(22.0 * s);
            }
            else if (_cfg.OrbShape == OrbShapeMode.VerticalPill)
            {
                r = Math.Round(22.0 * s);
            }
            else
            {
                r = Math.Round(21.0 * s);
            }

            AppConfig orbCfg = new AppConfig
            {
                Theme = _cfg.Theme,
                OpacityPercent = Math.Max(32, _cfg.OpacityPercent),
                BlurStrength = Math.Max(18, _cfg.BlurStrength),
                CornerRadius = (int)Math.Round(r)
            };
            _glass.ApplyAppearance(orbCfg, r, 1.0);
            if (IsVisible)
            {
                _glass.UpdateClipGeometry();
                _glass.UpdateBackdropPosition(Left, Top);
            }
        }

        public void UpdateStatus(NetworkStatusInfo net, int vol, bool muted, string imeLabel, bool imeCn, int runningAppCount, bool hasTrash)
        {
            _net = net;
            _vol = vol;
            _muted = muted;
            _imeLabel = imeLabel;
            _imeCn = imeCn;
            _runningApps = runningAppCount;
            _hasTrash = hasTrash;
            _timeText.Text = DateTime.Now.ToString("HH:mm");
            _dateText.Text = DateTime.Now.ToString("M/d ddd");
            if (_appsCountText != null)
                _appsCountText.Text = runningAppCount > 0 ? ("⊞ " + runningAppCount.ToString()) : "⊞";
            if (_recycleBtn != null)
                _recycleBtn.ToolTip = hasTrash ? "回收站（内有文件 · 左键打开 / 右键清空）" : "回收站（空）";
            RedrawIcons();
            UpdateImeChip();
        }

        private void UpdateImeChip()
        {
            bool light = _cfg.IsLightTheme;
            _imeText.Text = _imeLabel;
            if (_imeCn)
            {
                _imeChip.Background = new SolidColorBrush(light ? Color.FromArgb(28, 0, 118, 215) : Color.FromArgb(44, 82, 186, 255));
                _imeChip.BorderBrush = new SolidColorBrush(light ? Color.FromArgb(95, 0, 118, 215) : Color.FromArgb(120, 108, 202, 255));
                _imeText.Foreground = new SolidColorBrush(light ? Color.FromArgb(245, 0, 96, 190) : Color.FromArgb(250, 238, 246, 255));
            }
            else
            {
                _imeChip.Background = new SolidColorBrush(light ? Color.FromArgb(18, 0, 0, 0) : Color.FromArgb(22, 255, 255, 255));
                _imeChip.BorderBrush = new SolidColorBrush(light ? Color.FromArgb(55, 0, 0, 0) : Color.FromArgb(62, 255, 255, 255));
                _imeText.Foreground = new SolidColorBrush(light ? Color.FromArgb(220, 32, 40, 52) : Color.FromArgb(220, 218, 226, 238));
            }
        }

        private void RedrawIcons()
        {
            bool light = _cfg.IsLightTheme;
            Brush fg = new SolidColorBrush(light ? Color.FromArgb(230, 26, 32, 42) : Color.FromArgb(240, 240, 245, 252));
            Brush muted = new SolidColorBrush(light ? Color.FromArgb(110, 40, 48, 60) : Color.FromArgb(110, 220, 228, 240));

            _wifiIcon.Children.Clear();
            Brush wOuter = (_net.IsConnected && _net.SignalPercent >= 65) ? fg : muted;
            Brush wMid = (_net.IsConnected && _net.SignalPercent >= 30) ? fg : muted;
            Brush wDot = _net.IsConnected ? fg : new SolidColorBrush(Color.FromArgb(225, 255, 110, 110));
            _wifiIcon.Children.Add(MakeArc("M 1.5,6.2 A 9,9 0 0 1 14.5,6.2", wOuter, 1.5));
            _wifiIcon.Children.Add(MakeArc("M 4.0,9.0 A 5.8,5.8 0 0 1 12.0,9.0", wMid, 1.5));
            Ellipse dot = new Ellipse { Width = 2.8, Height = 2.8, Fill = wDot };
            Canvas.SetLeft(dot, 6.6);
            Canvas.SetTop(dot, 11.0);
            _wifiIcon.Children.Add(dot);

            _volIcon.Children.Clear();
            _volIcon.Children.Add(new Path { Data = Geometry.Parse("M 1.5,6 L 4.8,6 L 8.4,2.8 L 8.4,13.2 L 4.8,10 L 1.5,10 Z"), Fill = fg });
            if (_muted || _vol == 0)
            {
                Brush xBr = new SolidColorBrush(Color.FromArgb(235, 255, 110, 110));
                _volIcon.Children.Add(new Line { X1 = 10.6, Y1 = 5.6, X2 = 14.6, Y2 = 10.2, Stroke = xBr, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                _volIcon.Children.Add(new Line { X1 = 14.6, Y1 = 5.6, X2 = 10.6, Y2 = 10.2, Stroke = xBr, StrokeThickness = 1.5, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }
            else
            {
                if (_vol >= 1) _volIcon.Children.Add(MakeArc("M 10.4,5.6 A 3.4,3.4 0 0 1 10.4,10.4", fg, 1.4));
                if (_vol >= 50) _volIcon.Children.Add(MakeArc("M 12.4,3.6 A 6.2,6.2 0 0 1 12.4,12.4", fg, 1.4));
            }

            // Crisp minimal Desktop Monitor + Taskbar Accent Vector Icon (Show Desktop)
            if (_showDeskIcon != null)
            {
                _showDeskIcon.Children.Clear();
                Border screen = new Border
                {
                    Width = 12.5,
                    Height = 9.0,
                    CornerRadius = new CornerRadius(2.0),
                    BorderBrush = fg,
                    BorderThickness = new Thickness(1.35)
                };
                Canvas.SetLeft(screen, 1.25);
                Canvas.SetTop(screen, 1.6);
                _showDeskIcon.Children.Add(screen);

                // Tiny glowing dock accent inside bottom of screen + stand
                Line dockAccent = new Line
                {
                    X1 = 4.2, Y1 = 8.2, X2 = 10.8, Y2 = 8.2,
                    Stroke = new SolidColorBrush(Color.FromArgb(240, 92, 198, 255)),
                    StrokeThickness = 1.4,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                _showDeskIcon.Children.Add(dockAccent);

                Line stand = new Line
                {
                    X1 = 5.2, Y1 = 12.6, X2 = 9.8, Y2 = 12.6,
                    Stroke = fg,
                    StrokeThickness = 1.4,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round
                };
                _showDeskIcon.Children.Add(stand);
            }

            // Crisp This PC (我的电脑) Vector Icon
            if (_thisPcIcon != null)
            {
                _thisPcIcon.Children.Clear();
                Border pcMon = new Border
                {
                    Width = 11.5,
                    Height = 8.2,
                    CornerRadius = new CornerRadius(1.8),
                    Background = new LinearGradientBrush(Color.FromArgb(145, 76, 186, 255), Color.FromArgb(135, 38, 122, 236), 45),
                    BorderBrush = fg,
                    BorderThickness = new Thickness(1.25)
                };
                Canvas.SetLeft(pcMon, 1.75);
                Canvas.SetTop(pcMon, 1.8);
                _thisPcIcon.Children.Add(pcMon);
                _thisPcIcon.Children.Add(new Line { X1 = 7.5, Y1 = 10.2, X2 = 7.5, Y2 = 12.2, Stroke = fg, StrokeThickness = 1.3 });
                _thisPcIcon.Children.Add(new Line { X1 = 4.6, Y1 = 12.6, X2 = 10.4, Y2 = 12.6, Stroke = fg, StrokeThickness = 1.35, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }

            // Crisp Recycle Bin (回收站) Vector Icon
            if (_recycleIcon != null)
            {
                _recycleIcon.Children.Clear();
                Brush binBr = _hasTrash ? new SolidColorBrush(Color.FromArgb(245, 255, 174, 82)) : fg;
                _recycleIcon.Children.Add(new Line { X1 = 5.4, Y1 = 2.2, X2 = 9.6, Y2 = 2.2, Stroke = binBr, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                _recycleIcon.Children.Add(new Line { X1 = 3.0, Y1 = 4.0, X2 = 12.0, Y2 = 4.0, Stroke = binBr, StrokeThickness = 1.3, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                _recycleIcon.Children.Add(new Path
                {
                    Data = Geometry.Parse("M 4.0,4.6 L 4.8,12.5 Q 4.9,13.2 5.7,13.2 L 9.3,13.2 Q 10.1,13.2 10.2,12.5 L 11.0,4.6"),
                    Stroke = binBr,
                    StrokeThickness = 1.25,
                    Fill = _hasTrash ? new SolidColorBrush(Color.FromArgb(55, 255, 168, 76)) : Brushes.Transparent
                });
                _recycleIcon.Children.Add(new Line { X1 = 6.4, Y1 = 6.4, X2 = 6.6, Y2 = 11.0, Stroke = binBr, StrokeThickness = 1.05, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
                _recycleIcon.Children.Add(new Line { X1 = 8.6, Y1 = 6.4, X2 = 8.4, Y2 = 11.0, Stroke = binBr, StrokeThickness = 1.05, StrokeStartLineCap = PenLineCap.Round, StrokeEndLineCap = PenLineCap.Round });
            }
        }

        private Path MakeArc(string data, Brush stroke, double thickness)
        {
            return new Path
            {
                Data = Geometry.Parse(data),
                Stroke = stroke,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round
            };
        }

        public void PositionOrb()
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double w = ActualWidth > 0 ? ActualWidth : 220;
            double h = ActualHeight > 0 ? ActualHeight : 64;

            double left = (_cfg.OrbLeft >= -FrostedGlassHost.ShadowPad)
                ? _cfg.OrbLeft
                : (scrW - w - 12.0);
            double top = (_cfg.OrbTop >= -FrostedGlassHost.ShadowPad)
                ? _cfg.OrbTop
                : (scrH - h - 14.0);

            Left = Math.Round(Math.Max(-FrostedGlassHost.ShadowPad, Math.Min(scrW - w + FrostedGlassHost.ShadowPad, left)));
            Top = Math.Round(Math.Max(-FrostedGlassHost.ShadowPad, Math.Min(scrH - h + FrostedGlassHost.ShadowPad, top)));
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
        }

        private int DetectResizeMask(Point ptInGlass)
        {
            double gw = _glass.ActualWidth;
            double gh = _glass.ActualHeight;
            if (gw <= 0 || gh <= 0) return 0;
            if (ptInGlass.X < -2 || ptInGlass.X > gw + 2 || ptInGlass.Y < -2 || ptInGlass.Y > gh + 2) return 0;

            const double edge = 7.5;
            int mask = 0;
            if (ptInGlass.X <= edge) mask |= 1;      // Left
            else if (ptInGlass.X >= gw - edge) mask |= 2; // Right
            if (ptInGlass.Y <= edge) mask |= 4;      // Top
            else if (ptInGlass.Y >= gh - edge) mask |= 8; // Bottom
            return mask;
        }

        private void ApplyResizeCursor(int mask)
        {
            if (mask == (1 | 4) || mask == (2 | 8)) Cursor = Cursors.SizeNWSE;
            else if (mask == (2 | 4) || mask == (1 | 8)) Cursor = Cursors.SizeNESW;
            else if ((mask & (1 | 2)) != 0) Cursor = Cursors.SizeWE;
            else if ((mask & (4 | 8)) != 0) Cursor = Cursors.SizeNS;
            else Cursor = Cursors.Arrow;
        }

        private Point GetCursorDip()
        {
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            PresentationSource ps = PresentationSource.FromVisual(this);
            double sx = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            double sy = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
            return new Point(pt.X / sx, pt.Y / sy);
        }

        private void OnOrbMouseDown(object sender, MouseButtonEventArgs e)
        {
            // 1. Direct edge/corner drag-to-resize takes priority!
            int mask = DetectResizeMask(e.GetPosition(_glass));
            if (mask != 0)
            {
                _resizeMask = mask;
                _dragMoved = false;
                _dragStartScreen = GetCursorDip();
                _dragStartLeft = Left;
                _dragStartTop = Top;
                _dragStartW = ActualWidth;
                _dragStartH = ActualHeight;
                _resizeStartScalePct = _cfg.OrbScalePercent;
                CaptureMouse();
                e.Handled = true;
                return;
            }

            bool onSubButton = _wifiBtn.IsMouseOver || _volBtn.IsMouseOver || _showDeskBtn.IsMouseOver || _thisPcBtn.IsMouseOver || _recycleBtn.IsMouseOver || _imeChip.IsMouseOver ||
                _expandBtn.IsMouseOver || _wheelDotBtn.IsMouseOver || _appsBtn.IsMouseOver;
            if (onSubButton) { _dragMoved = false; return; }

            // 2. Double-click anywhere on orb body restores full FrostBar immediately!
            if ((DateTime.Now - _lastClickTime).TotalMilliseconds < 320)
            {
                _lastClickTime = DateTime.MinValue;
                e.Handled = true;
                if (_onRestoreBar != null) _onRestoreBar();
                return;
            }
            _lastClickTime = DateTime.Now;

            _dragging = true;
            _dragMoved = false;
            _dragStartLeft = Left;
            _dragStartTop = Top;
            _dragStartScreen = GetCursorDip();
            CaptureMouse();
            e.Handled = true;
        }

        private void OnOrbMouseMove(object sender, MouseEventArgs e)
        {
            if (_resizeMask != 0)
            {
                Point cur = GetCursorDip();
                double dx = cur.X - _dragStartScreen.X;
                double dy = cur.Y - _dragStartScreen.Y;

                double signedDelta = 0.0;
                int axes = 0;
                if ((_resizeMask & 2) != 0) { signedDelta += dx; axes++; }
                else if ((_resizeMask & 1) != 0) { signedDelta -= dx; axes++; }
                if ((_resizeMask & 8) != 0) { signedDelta += dy; axes++; }
                else if ((_resizeMask & 4) != 0) { signedDelta -= dy; axes++; }
                if (axes > 0) signedDelta /= axes;

                int nextPct = Math.Max(70, Math.Min(165, (int)Math.Round(_resizeStartScalePct + signedDelta * 0.9)));
                if (nextPct != _cfg.OrbScalePercent)
                {
                    _cfg.OrbScalePercent = nextPct;
                    double s = nextPct / 100.0;
                    _contentScale.ScaleX = s;
                    _contentScale.ScaleY = s;
                    UpdateLayout();
                    ApplyDynamicRadius();

                    // Anchor opposite edge cleanly while resizing so orb never jumps!
                    double nextL = Left;
                    double nextT = Top;
                    if ((_resizeMask & 1) != 0) nextL = (_dragStartLeft + _dragStartW) - ActualWidth;
                    if ((_resizeMask & 4) != 0) nextT = (_dragStartTop + _dragStartH) - ActualHeight;

                    double scrW = SystemParameters.PrimaryScreenWidth;
                    double scrH = SystemParameters.PrimaryScreenHeight;
                    Left = Math.Round(Math.Max(-FrostedGlassHost.ShadowPad, Math.Min(scrW - ActualWidth + FrostedGlassHost.ShadowPad, nextL)));
                    Top = Math.Round(Math.Max(-FrostedGlassHost.ShadowPad, Math.Min(scrH - ActualHeight + FrostedGlassHost.ShadowPad, nextT)));
                    _glass.UpdateClipGeometry();
                    _glass.UpdateBackdropPosition(Left, Top);
                }
                return;
            }

            if (_dragging)
            {
                Point cur = GetCursorDip();
                double dx = cur.X - _dragStartScreen.X;
                double dy = cur.Y - _dragStartScreen.Y;
                if (Math.Abs(dx) > 4 || Math.Abs(dy) > 4) _dragMoved = true;

                double scrW = SystemParameters.PrimaryScreenWidth;
                double scrH = SystemParameters.PrimaryScreenHeight;
                double pad = FrostedGlassHost.ShadowPad;
                double nextL = _dragStartLeft + dx;
                double nextT = _dragStartTop + dy;

                // Subtle magnetic snap to clean 10px margin near screen edges
                const double snapMargin = 10.0;
                const double snapZone = 18.0;
                if (Math.Abs((nextL + pad) - snapMargin) <= snapZone) nextL = snapMargin - pad;
                else if (Math.Abs((scrW - (nextL + ActualWidth - pad)) - snapMargin) <= snapZone) nextL = scrW - ActualWidth + pad - snapMargin;

                if (Math.Abs((nextT + pad) - snapMargin) <= snapZone) nextT = snapMargin - pad;
                else if (Math.Abs((scrH - (nextT + ActualHeight - pad)) - snapMargin) <= snapZone) nextT = scrH - ActualHeight + pad - snapMargin;

                Left = Math.Round(Math.Max(-pad, Math.Min(scrW - ActualWidth + pad, nextL)));
                Top = Math.Round(Math.Max(-pad, Math.Min(scrH - ActualHeight + pad, nextT)));
                _glass.UpdateBackdropPosition(Left, Top);
                return;
            }

            // Update edge resize cursor + optical cursor-following glass spotlight
            Point pGlass = e.GetPosition(_glass);
            ApplyResizeCursor(DetectResizeMask(pGlass));
            if (_glass.ActualWidth > 0 && _glass.ActualHeight > 0)
                _glass.SetSpotlight(pGlass.X / _glass.ActualWidth, pGlass.Y / _glass.ActualHeight, true);
        }

        private void OnOrbMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (_resizeMask != 0)
            {
                _resizeMask = 0;
                ReleaseMouseCapture();
                Cursor = Cursors.Arrow;
                _cfg.OrbLeft = Left;
                _cfg.OrbTop = Top;
                _cfg.Save();
                e.Handled = true;
                return;
            }

            if (!_dragging) return;
            _dragging = false;
            ReleaseMouseCapture();
            if (_dragMoved)
            {
                _cfg.OrbLeft = Left;
                _cfg.OrbTop = Top;
                _cfg.Save();
            }
            e.Handled = true;
        }

        private void SwitchShape(OrbShapeMode shape)
        {
            _cfg.OrbShape = shape;
            _cfg.Save();
            ApplyAppearance();
            PositionOrb();
        }

        private void OnOrbRightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            ModernUi.AddMenuItem(menu, "⤢ 还原完整状态栏", delegate { if (_onRestoreBar != null) _onRestoreBar(); });
            ModernUi.AddMenuItem(menu, "📊 任务管理器", delegate { Native.OpenUri("taskmgr.exe"); });
            ModernUi.AddMenuItem(menu, "🖥 一键显示桌面 (Win+D)", delegate { Native.SendWinCombo(Native.VK_D); });
            ModernUi.AddMenuItem(menu, "💻 打开此电脑", delegate { Native.OpenThisPc(); });
            ModernUi.AddMenuItem(menu, "🗑 打开回收站", delegate { Native.OpenRecycleBin(); });
            ModernUi.AddMenuItem(menu, "⊞ 查看全部运行软件", delegate { if (_onOpenAllApps != null) _onOpenAllApps(BuildAnchorForElement(null)); });
            ModernUi.AddMenuItem(menu, "🎡 打开径向轮盘（滚轮翻页）", delegate { if (_onOpenRadialWheel != null) _onOpenRadialWheel(); });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, (_cfg.OrbShape == OrbShapeMode.Circle ? "✓ " : "   ") + "● 形态：圆形悬浮球", delegate { SwitchShape(OrbShapeMode.Circle); });
            ModernUi.AddMenuItem(menu, (_cfg.OrbShape == OrbShapeMode.RoundedSquare ? "✓ " : "   ") + "▢ 形态：圆角方形卡片", delegate { SwitchShape(OrbShapeMode.RoundedSquare); });
            ModernUi.AddMenuItem(menu, (_cfg.OrbShape == OrbShapeMode.Pill ? "✓ " : "   ") + "▬ 形态：长条胶囊", delegate { SwitchShape(OrbShapeMode.Pill); });
            ModernUi.AddMenuItem(menu, (_cfg.OrbShape == OrbShapeMode.VerticalPill ? "✓ " : "   ") + "▮ 形态：竖条胶囊", delegate { SwitchShape(OrbShapeMode.VerticalPill); });
            ModernUi.AddMenuItem(menu, "↺ 恢复悬浮球默认大小 (100%)", delegate
            {
                _cfg.OrbScalePercent = 100;
                _cfg.Save();
                ApplyAppearance();
                PositionOrb();
            });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "📥 后台运行软件（微信等）", delegate { if (_onOpenTray != null) _onOpenTray(BuildAnchorForElement(null)); });
            ModernUi.AddMenuItem(menu, "📂 桌面文件夹集合", delegate { if (_onOpenDesktopStack != null) _onOpenDesktopStack(BuildAnchorForElement(null)); });
            ModernUi.AddMenuItem(menu, "⚙ 外观与热键设置...", delegate { if (_onOpenSettings != null) _onOpenSettings(BuildAnchorForElement(null)); });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "退出 FrostBar", delegate { if (_onExitRequested != null) _onExitRequested(); });

            menu.PlacementTarget = _glass;
            IntPtr hOrb = new WindowInteropHelper(this).Handle;
            if (hOrb != IntPtr.Zero) Native.SetForegroundWindow(hOrb);
            menu.IsOpen = true;
        }
    }
}

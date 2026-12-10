using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FrostBar
{
    public class SettingsPopup : Window
    {
        private AppConfig _cfg;
        private Action _onChanged;
        private Action _onExitRequested;
        private bool _updatingUi;
        private bool _isClosingAnim;
        private DispatcherTimer _saveTimer;
        private bool _saveDirty;
        private bool _pendingLiveApply;

        private FrostedGlassHost _glass;
        private ScrollViewer _scroller;
        private PopupAnchor _lastAnchor;
        private ScaleTransform _scale;
        private TranslateTransform _translate;

        private int _activeTab = 0;
        private readonly Border[] _tabBtns = new Border[3];
        private readonly StackPanel[] _tabPages = new StackPanel[3];

        private ModernSlider _slOpacity;
        private ModernSlider _slBlur;
        private ModernSlider _slRadius;
        private ModernSlider _slIconSize;
        private ModernSlider _slBarWidth;
        private ModernSlider _slMargin;
        private ModernSlider _slStackIconSize;
        private ModernSlider _slOrbScale;

        private TextBlock _lblOpacity;
        private TextBlock _lblBlur;
        private TextBlock _lblRadius;
        private TextBlock _lblIconSize;
        private TextBlock _lblBarWidth;
        private TextBlock _lblMargin;
        private TextBlock _lblStackIconSize;
        private TextBlock _lblOrbScale;

        private readonly Dictionary<FrostTheme, Border> _themeCards = new Dictionary<FrostTheme, Border>();
        private readonly Dictionary<BarAnchorMode, Border> _anchorPills = new Dictionary<BarAnchorMode, Border>();
        private readonly Dictionary<AutoHideMode, Border> _autoHidePills = new Dictionary<AutoHideMode, Border>();
        private readonly Dictionary<HoverEffectMode, Border> _hoverPills = new Dictionary<HoverEffectMode, Border>();
        private readonly Dictionary<RadialTriggerMode, Border> _radialPills = new Dictionary<RadialTriggerMode, Border>();
        private readonly Dictionary<OrbShapeMode, Border> _orbShapePills = new Dictionary<OrbShapeMode, Border>();

        private ModernToggle _tgLockPos;
        private ModernToggle _tgHideFullscreen;
        private ModernToggle _tgDynamicIsland;
        private ModernToggle _tgMusicViz;
        private ModernToggle _tgWeatherWidget;
        private ModernToggle _tgPomodoroWidget;
        private ModernToggle _tgDesktopZones;
        private ModernToggle _tgHideNative;
        private Action _onTestMusicViz;
        private Action _onDrawDesktopZone;
        private ModernToggle _tgCustomStart;
        private ModernToggle _tgGlassAltTab;
        private ModernToggle _tgDesktopIcons;
        private ModernToggle _tgAutoStart;
        private ModernToggle _tgShowDesktopStack;
        private ModernToggle _tgShowDesktopToggle;
        private ModernToggle _tgShowSysFolders;
        private ModernToggle _tgShowTray;
        private ModernToggle _tgShowOrb;
        private ModernToggle _tgShowIme;
        private ModernToggle _tgShowSysCtrl;
        private ModernToggle _tgShowClock;
        private ModernToggle _tgShowCat;

        public bool IsShowingOrOpen
        {
            get { return IsVisible && !_isClosingAnim; }
        }

        public SettingsPopup(AppConfig cfg, Action onChanged, Action onExitRequested, Action onTestMusicViz = null, Action onDrawDesktopZone = null)
        {
            _cfg = cfg;
            _onChanged = onChanged;
            _onExitRequested = onExitRequested;
            _onTestMusicViz = onTestMusicViz;
            _onDrawDesktopZone = onDrawDesktopZone;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = 408;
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
                if (IsVisible && !_isClosingAnim) CloseAnimated();
            };

            KeyDown += delegate (object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) CloseAnimated();
            };

            _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
            _saveTimer.Tick += delegate
            {
                _saveTimer.Stop();
                if (_saveDirty)
                {
                    _saveDirty = false;
                    _cfg.Save();
                }
            };
        }

        private void ScheduleSave()
        {
            _saveDirty = true;
            _saveTimer.Stop();
            _saveTimer.Start();
        }

        private void FlushPendingSave()
        {
            if (_saveTimer != null) _saveTimer.Stop();
            if (_saveDirty)
            {
                _saveDirty = false;
                _cfg.Save();
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            FlushPendingSave();
            base.OnClosed(e);
        }

        public void OpenNearIcon(PopupAnchor anchor)
        {
            _isClosingAnim = false;
            _lastAnchor = anchor;
            AppConfig panelCfg = new AppConfig
            {
                Theme = FrostTheme.Dark,
                OpacityPercent = 82,
                BlurStrength = _cfg.BlurStrength,
                CornerRadius = 20
            };
            _glass.ApplyAppearance(panelCfg, 20, 1.0);
            SyncFromConfig(false);
            ApplyAdaptiveMaxHeight(anchor);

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

            double dx, dy;
            Point origin;
            PositionAgainstAnchor(anchor, out origin, out dx, out dy);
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

        public void CloseAnimated()
        {
            FlushPendingSave();
            if (!IsVisible || _isClosingAnim) return;
            _isClosingAnim = true;
            ModernUi.ApplyAnimationCache(_glass);

            TimeSpan dur = TimeSpan.FromMilliseconds(160);
            CubicEase easeIn = new CubicEase { EasingMode = EasingMode.EaseIn };

            DoubleAnimation op = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = easeIn };
            op.Completed += delegate
            {
                if (_isClosingAnim)
                {
                    _isClosingAnim = false;
                    _glass.CacheMode = null;
                    Hide();
                }
            };

            _scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, dur) { EasingFunction = easeIn });
            _scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.55, dur) { EasingFunction = easeIn });
            _translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(22.0, dur) { EasingFunction = easeIn });
            _glass.BeginAnimation(UIElement.OpacityProperty, op);
        }

        private void BuildUi()
        {
            _glass = new FrostedGlassHost { InnerPadding = new Thickness(16, 14, 16, 14) };

            _scale = new ScaleTransform(1.0, 1.0);
            _translate = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_scale);
            tg.Children.Add(_translate);
            _glass.RenderTransformOrigin = new Point(0.5, 1.0);
            _glass.RenderTransform = tg;

            StackPanel root = new StackPanel();
            // Cap MaxHeight dynamically above/below the Dock so SettingsPopup NEVER overlaps or hides the Dock!
            _scroller = new ScrollViewer
            {
                Content = root,
                MaxHeight = Math.Max(300.0, Math.Min(640.0, SystemParameters.PrimaryScreenHeight * 0.72)),
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            ModernUi.ApplySlimScrollBar(_scroller);
            _glass.Child = _scroller;
            Content = _glass;

            // Header
            Grid header = new Grid { Margin = new Thickness(2, 0, 2, 12) };
            StackPanel titleWrap = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            Border badge = new Border
            {
                Width = 8,
                Height = 8,
                CornerRadius = new CornerRadius(4),
                Margin = new Thickness(0, 0, 8, 0),
                Background = new LinearGradientBrush(Color.FromArgb(255, 96, 206, 255), Color.FromArgb(255, 42, 142, 245), 45)
            };
            titleWrap.Children.Add(badge);
            titleWrap.Children.Add(new TextBlock
            {
                Text = "FrostBar 定制中心",
                Foreground = Brushes.White,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold
            });
            header.Children.Add(titleWrap);

            Border closeBtn = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = "✕",
                    FontSize = 11,
                    Foreground = new SolidColorBrush(Color.FromArgb(200, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            closeBtn.MouseEnter += delegate { closeBtn.Background = new SolidColorBrush(Color.FromArgb(50, 255, 255, 255)); };
            closeBtn.MouseLeave += delegate { closeBtn.Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)); };
            closeBtn.MouseLeftButtonUp += delegate { CloseAnimated(); };
            header.Children.Add(closeBtn);
            root.Children.Add(header);

            // Segmented 3-Tab Bar
            Border segTrack = new Border
            {
                CornerRadius = new CornerRadius(11),
                Background = new SolidColorBrush(Color.FromArgb(28, 0, 0, 0)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(3),
                Margin = new Thickness(0, 0, 0, 12)
            };
            UniformGrid segGrid = new UniformGrid { Columns = 3 };
            string[] tabLabels = new string[] { "外观质感", "交互动效", "栏位模块" };
            for (int i = 0; i < 3; i++)
            {
                int tabIdx = i;
                Border tb = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Padding = new Thickness(0, 6, 0, 6),
                    Cursor = Cursors.Hand,
                    Child = new TextBlock
                    {
                        Text = tabLabels[i],
                        FontSize = 12,
                        FontWeight = FontWeights.Medium,
                        HorizontalAlignment = HorizontalAlignment.Center
                    }
                };
                tb.MouseLeftButtonUp += delegate { SwitchTab(tabIdx); };
                _tabBtns[i] = tb;
                segGrid.Children.Add(tb);
            }
            segTrack.Child = segGrid;
            root.Children.Add(segTrack);

            // ==================== TAB 0: 外观质感 ====================
            StackPanel p0 = new StackPanel();
            _tabPages[0] = p0;

            Border themeCard = MakeGroupCard("光学玻璃质感预设");
            UniformGrid swatches = new UniformGrid { Columns = 5 };
            AddThemeSwatch(swatches, FrostTheme.Dark, "黑曜", Color.FromRgb(22, 24, 32), Color.FromRgb(56, 62, 78), delegate { OnThemePresetPicked(FrostTheme.Dark, 54); });
            AddThemeSwatch(swatches, FrostTheme.Clear, "冰晶", Color.FromRgb(85, 118, 152), Color.FromRgb(165, 206, 238), delegate { OnThemePresetPicked(FrostTheme.Clear, 22); });
            AddThemeSwatch(swatches, FrostTheme.Light, "白瓷", Color.FromRgb(248, 250, 255), Color.FromRgb(210, 220, 236), delegate { OnThemePresetPicked(FrostTheme.Light, 64); });
            AddThemeSwatch(swatches, FrostTheme.Midnight, "极光", Color.FromRgb(16, 30, 62), Color.FromRgb(48, 92, 165), delegate { OnThemePresetPicked(FrostTheme.Midnight, 58); });
            AddThemeSwatch(swatches, FrostTheme.Smoked, "烟灰", Color.FromRgb(42, 36, 33), Color.FromRgb(88, 76, 68), delegate { OnThemePresetPicked(FrostTheme.Smoked, 56); });
            ((StackPanel)themeCard.Child).Children.Add(swatches);
            p0.Children.Add(themeCard);

            Border sliderCard = MakeGroupCard("玻璃材质与尺寸精调");
            StackPanel spSliders = (StackPanel)sliderCard.Child;
            _slOpacity = AddModernSliderRow(spSliders, "背景不透明度（真透视）", 0, 95, out _lblOpacity, delegate (int v)
            {
                _cfg.OpacityPercent = v;
                _lblOpacity.Text = v.ToString() + "%";
                OnLiveSliderChanged();
            });
            _slBlur = AddModernSliderRow(spSliders, "磨砂雾度强度", 0, 60, out _lblBlur, delegate (int v)
            {
                _cfg.BlurStrength = v;
                _lblBlur.Text = v.ToString();
                OnLiveSliderChanged();
            });
            _slRadius = AddModernSliderRow(spSliders, "外框圆角弧度", 0, 28, out _lblRadius, delegate (int v)
            {
                _cfg.CornerRadius = v;
                _lblRadius.Text = v.ToString() + " px";
                OnLiveSliderChanged();
            });
            _slIconSize = AddModernSliderRow(spSliders, "状态栏图标 / 高度大小", 20, 56, out _lblIconSize, delegate (int v)
            {
                _cfg.IconSize = v;
                _lblIconSize.Text = v.ToString() + " px";
                OnLiveSliderChanged();
            });
            _slBarWidth = AddModernSliderRow(spSliders, "状态栏宽度（0 为自动适配）", 0, 98, out _lblBarWidth, delegate (int v)
            {
                _cfg.BarWidthPercent = (v < 28) ? 0 : v;
                _lblBarWidth.Text = (_cfg.BarWidthPercent == 0) ? "自动" : (_cfg.BarWidthPercent.ToString() + "%");
                OnLiveSliderChanged();
            });
            _slMargin = AddModernSliderRow(spSliders, "悬浮离底高度", 0, 36, out _lblMargin, delegate (int v)
            {
                _cfg.BottomMargin = v;
                _lblMargin.Text = v.ToString() + " px";
                OnLiveSliderChanged();
            });
            p0.Children.Add(sliderCard);
            root.Children.Add(p0);

            // ==================== TAB 1: 交互动效 ====================
            StackPanel p1 = new StackPanel { Visibility = Visibility.Collapsed };
            _tabPages[1] = p1;

            Border posCard = MakeGroupCard("停靠位置与横竖屏切换");
            StackPanel spPos = (StackPanel)posCard.Child;
            UniformGrid anchorGrid = new UniformGrid { Columns = 5, Margin = new Thickness(0, 0, 0, 8) };
            AddChoicePill(anchorGrid, _anchorPills, BarAnchorMode.BottomCenter, "底横", delegate { _cfg.AnchorMode = BarAnchorMode.BottomCenter; OnControlChanged(); });
            AddChoicePill(anchorGrid, _anchorPills, BarAnchorMode.TopCenter, "顶横", delegate { _cfg.AnchorMode = BarAnchorMode.TopCenter; OnControlChanged(); });
            AddChoicePill(anchorGrid, _anchorPills, BarAnchorMode.LeftCenter, "左竖", delegate { _cfg.AnchorMode = BarAnchorMode.LeftCenter; OnControlChanged(); });
            AddChoicePill(anchorGrid, _anchorPills, BarAnchorMode.RightCenter, "右竖", delegate { _cfg.AnchorMode = BarAnchorMode.RightCenter; OnControlChanged(); });
            AddChoicePill(anchorGrid, _anchorPills, BarAnchorMode.Custom, "自由", delegate { _cfg.AnchorMode = BarAnchorMode.Custom; OnControlChanged(); });
            spPos.Children.Add(anchorGrid);
            _tgLockPos = AddToggleRow(spPos, "锁定位置（防止误拖）", "拖到左右边缘自动吸附变竖屏，拖到底/顶自动变横屏", delegate
            {
                _cfg.LockPosition = !_cfg.LockPosition;
                OnControlChanged();
            });
            p1.Children.Add(posCard);

            Border radialCard = MakeGroupCard("悬浮球形态、大小与 Ctrl 轮盘");
            StackPanel spRad = (StackPanel)radialCard.Child;
            UniformGrid orbShapeGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 8) };
            AddChoicePill(orbShapeGrid, _orbShapePills, OrbShapeMode.Circle, "● 圆形", delegate { _cfg.OrbShape = OrbShapeMode.Circle; OnControlChanged(); });
            AddChoicePill(orbShapeGrid, _orbShapePills, OrbShapeMode.RoundedSquare, "▢ 圆角方", delegate { _cfg.OrbShape = OrbShapeMode.RoundedSquare; OnControlChanged(); });
            AddChoicePill(orbShapeGrid, _orbShapePills, OrbShapeMode.Pill, "▬ 长条", delegate { _cfg.OrbShape = OrbShapeMode.Pill; OnControlChanged(); });
            AddChoicePill(orbShapeGrid, _orbShapePills, OrbShapeMode.VerticalPill, "▮ 竖条", delegate { _cfg.OrbShape = OrbShapeMode.VerticalPill; OnControlChanged(); });
            spRad.Children.Add(orbShapeGrid);

            _slOrbScale = AddModernSliderRow(spRad, "悬浮球缩放大小（也支持直接拖边缘缩放）", 70, 165, out _lblOrbScale, delegate (int v)
            {
                _cfg.OrbScalePercent = v;
                _lblOrbScale.Text = v.ToString() + "%";
                OnLiveSliderChanged();
            });

            UniformGrid radGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 2, 0, 0) };
            AddChoicePill(radGrid, _radialPills, RadialTriggerMode.HoldCtrl, "长按 Ctrl", delegate { _cfg.RadialTrigger = RadialTriggerMode.HoldCtrl; OnControlChanged(); });
            AddChoicePill(radGrid, _radialPills, RadialTriggerMode.DoubleTapCtrl, "双击按住 Ctrl", delegate { _cfg.RadialTrigger = RadialTriggerMode.DoubleTapCtrl; OnControlChanged(); });
            AddChoicePill(radGrid, _radialPills, RadialTriggerMode.Off, "关闭轮盘", delegate { _cfg.RadialTrigger = RadialTriggerMode.Off; OnControlChanged(); });
            spRad.Children.Add(radGrid);
            spRad.Children.Add(new TextBlock
            {
                Text = "按住 Ctrl 380ms 呼出轮盘并支持滚轮翻页（不影响 Ctrl+C/V 快捷键）",
                FontSize = 10.2,
                Foreground = new SolidColorBrush(Color.FromArgb(145, 210, 220, 236)),
                Margin = new Thickness(2, 6, 0, 0)
            });
            p1.Children.Add(radialCard);

            Border hideCard = MakeGroupCard("任务栏自动隐藏");
            StackPanel spHide = (StackPanel)hideCard.Child;
            UniformGrid autoHideGrid = new UniformGrid { Columns = 3 };
            AddChoicePill(autoHideGrid, _autoHidePills, AutoHideMode.Off, "常驻显示", delegate { _cfg.AutoHide = AutoHideMode.Off; OnControlChanged(); });
            AddChoicePill(autoHideGrid, _autoHidePills, AutoHideMode.Smart, "智能避让", delegate { _cfg.AutoHide = AutoHideMode.Smart; OnControlChanged(); });
            AddChoicePill(autoHideGrid, _autoHidePills, AutoHideMode.Always, "自动隐藏", delegate { _cfg.AutoHide = AutoHideMode.Always; OnControlChanged(); });
            spHide.Children.Add(autoHideGrid);
            spHide.Children.Add(new TextBlock
            {
                Text = "隐藏后将鼠标轻触屏幕最底边即可顺滑滑出",
                FontSize = 10.5,
                Foreground = new SolidColorBrush(Color.FromArgb(145, 210, 220, 236)),
                Margin = new Thickness(2, 6, 0, 0)
            });
            _tgHideFullscreen = AddToggleRow(spHide, "全屏/游戏时自动隐藏", "游戏或视频全屏时隐藏主栏与悬浮球并暂停 Ctrl 轮盘，退出自动恢复", delegate
            {
                _cfg.HideInFullscreen = !_cfg.HideInFullscreen;
                OnControlChanged();
            });
            p1.Children.Add(hideCard);

            Border animCard = MakeGroupCard("悬停放大与桌面抽屉");
            StackPanel spAnim = (StackPanel)animCard.Child;
            UniformGrid hoverGrid = new UniformGrid { Columns = 3, Margin = new Thickness(0, 0, 0, 10) };
            AddChoicePill(hoverGrid, _hoverPills, HoverEffectMode.Off, "关闭放大", delegate { _cfg.HoverEffect = HoverEffectMode.Off; OnControlChanged(); });
            AddChoicePill(hoverGrid, _hoverPills, HoverEffectMode.Subtle, "轻微抬升", delegate { _cfg.HoverEffect = HoverEffectMode.Subtle; OnControlChanged(); });
            AddChoicePill(hoverGrid, _hoverPills, HoverEffectMode.DockWave, "灵动波浪", delegate { _cfg.HoverEffect = HoverEffectMode.DockWave; OnControlChanged(); });
            spAnim.Children.Add(hoverGrid);

            _tgDynamicIsland = AddToggleRow(spAnim, "灵动岛动效（波浪 / 弹性 / 岛式展开）", "多图标置顶放大、液态划过摆动、任务栏弹性形变与岛式弹窗", delegate
            {
                _cfg.DynamicIsland = !_cfg.DynamicIsland;
                OnControlChanged();
            });

            _tgMusicViz = AddToggleRow(spAnim, "音乐律动（任务栏上方 · 无边框可拖动）", "检测到网易云、QQ音乐、酷狗、汽水、Spotify 等在 Dock 上方自动弹出实时音浪", delegate
            {
                _cfg.ShowMusicVisualizer = !_cfg.ShowMusicVisualizer;
                OnControlChanged();
            });

            AddActionButton(spAnim, "试一试音乐律动音浪效果", false, delegate
            {
                if (_onTestMusicViz != null) _onTestMusicViz();
            });

            _tgWeatherWidget = AddToggleRow(spAnim, "天气组件（集成在 Dock · 可拖到桌面）", "默认显示在任务栏右侧，左键切城市，按住可直接拖出到桌面悬浮布局", delegate
            {
                _cfg.ShowWeatherWidget = !_cfg.ShowWeatherWidget;
                OnControlChanged();
            });

            _tgPomodoroWidget = AddToggleRow(spAnim, "番茄时钟（集成在 Dock · 可拖到桌面）", "默认显示在任务栏右侧，左键启停，按住可直接拖出到桌面悬浮布局", delegate
            {
                _cfg.ShowPomodoroWidget = !_cfg.ShowPomodoroWidget;
                OnControlChanged();
            });

            _tgDesktopZones = AddToggleRow(spAnim, "桌面液态玻璃分区（框选区域 · 拖入文件固定）", "在桌面空白处按住左键框选区域即可设为同款液态玻璃分区，支持多区取名与互拖", delegate
            {
                _cfg.EnableDesktopZones = !_cfg.EnableDesktopZones;
                OnControlChanged();
            });

            AddActionButton(spAnim, "📐 立即在桌面框选新建一个液态玻璃分区", false, delegate
            {
                CloseAnimated();
                if (_onDrawDesktopZone != null) _onDrawDesktopZone();
            });

            _slStackIconSize = AddModernSliderRow(spAnim, "桌面集合抽屉图标大小（抽屉内 Ctrl+滚轮）", 32, 96, out _lblStackIconSize, delegate (int v)
            {
                _cfg.StackIconSize = v;
                _lblStackIconSize.Text = v.ToString() + " px";
                OnLiveSliderChanged();
            });
            p1.Children.Add(animCard);

            Border sysCard = MakeGroupCard("系统接管与启动");
            StackPanel spSys = (StackPanel)sysCard.Child;
            _tgHideNative = AddToggleRow(spSys, "隐藏 Win10 原生任务栏", "退出自动恢复；建议开启系统任务栏自动隐藏以满屏", delegate
            {
                _cfg.HideNativeTaskbar = !_cfg.HideNativeTaskbar;
                Native.SetNativeTaskbarVisible(!_cfg.HideNativeTaskbar);
                OnControlChanged();
            });
            _tgCustomStart = AddToggleRow(spSys, "磨砂玻璃开始菜单", "关闭则点击开始按钮打开原生 Windows 菜单", delegate
            {
                _cfg.UseCustomStartMenu = !_cfg.UseCustomStartMenu;
                OnControlChanged();
            });
            _tgGlassAltTab = AddToggleRow(spSys, "3D 倾斜液态玻璃 Alt+Tab 切换器", "按 Alt+Tab 弹出斜角 3D 磨砂玻璃窗口墙（全屏游戏自动让位）", delegate
            {
                _cfg.UseGlassAltTab = !_cfg.UseGlassAltTab;
                OnControlChanged();
            });
            _tgDesktopIcons = AddToggleRow(spSys, "隐藏桌面图标", "一键切换纯净桌面", delegate
            {
                Native.ToggleDesktopIcons();
                SyncFromConfig(true);
                if (_onChanged != null) _onChanged();
            });
            _tgAutoStart = AddToggleRow(spSys, "开机自动启动", "登录桌面后静默运行", delegate
            {
                AutoStartHelper.SetEnabled(!AutoStartHelper.IsEnabled());
                SyncFromConfig(true);
            });
            p1.Children.Add(sysCard);
            root.Children.Add(p1);

            // ==================== TAB 2: 栏位模块 ====================
            StackPanel p2 = new StackPanel { Visibility = Visibility.Collapsed };
            _tabPages[2] = p2;

            Border modCard = MakeGroupCard("自定义栏位显示模块");
            StackPanel spMod = (StackPanel)modCard.Child;
            _tgShowDesktopStack = AddToggleRow(spMod, "桌面集合图标（葫芦吸出）", "点击流线吸出桌面文件夹", delegate
            {
                _cfg.ShowDesktopStack = !_cfg.ShowDesktopStack;
                OnControlChanged();
            });
            _tgShowDesktopToggle = AddToggleRow(spMod, "一键隐藏桌面图标按钮", "任务栏直接切换纯净桌面", delegate
            {
                _cfg.ShowDesktopToggle = !_cfg.ShowDesktopToggle;
                OnControlChanged();
            });
            _tgShowSysFolders = AddToggleRow(spMod, "此电脑 与 回收站快捷图标", "一键打开我的电脑与回收站（右键可清空回收站）", delegate
            {
                _cfg.ShowSystemFolders = !_cfg.ShowSystemFolders;
                OnControlChanged();
            });
            _tgShowTray = AddToggleRow(spMod, "后台运行软件托盘 (⌃)", "点击切换微信、QQ、代理等后台驻留软件", delegate
            {
                _cfg.ShowTrayButton = !_cfg.ShowTrayButton;
                OnControlChanged();
            });
            _tgShowOrb = AddToggleRow(spMod, "一键迷你悬浮球按钮 (◎)", "收纳为时间/Wi-Fi 悬浮球，配 Ctrl 轮盘", delegate
            {
                _cfg.ShowOrbButton = !_cfg.ShowOrbButton;
                OnControlChanged();
            });
            _tgShowIme = AddToggleRow(spMod, "输入法状态（中 / 英）", "实时显示中英文，左键秒切 / 右键选输入法", delegate
            {
                _cfg.ShowImeIndicator = !_cfg.ShowImeIndicator;
                OnControlChanged();
            });
            _tgShowSysCtrl = AddToggleRow(spMod, "Wi-Fi 与音量快捷控制", "支持滚轮调音量与切换无线网", delegate
            {
                _cfg.ShowSystemControls = !_cfg.ShowSystemControls;
                OnControlChanged();
            });
            _tgShowClock = AddToggleRow(spMod, "右侧时间与日期", "点击打开系统通知中心", delegate
            {
                _cfg.ShowClock = !_cfg.ShowClock;
                OnControlChanged();
            });
            _tgShowCat = AddToggleRow(spMod, "顶部呆萌 Q 版小猫咪 🐱", "在顶边散步玩毛线球（右键可调体型/换自定义 GIF）", delegate
            {
                _cfg.ShowCatPet = !_cfg.ShowCatPet;
                OnControlChanged();
            });
            p2.Children.Add(modCard);

            Border utilCard = MakeGroupCard("维护与操作");
            UniformGrid actRow = new UniformGrid { Columns = 2 };
            AddActionButton(actRow, "↻ 刷新壁纸磨砂采样", false, delegate { WallpaperBackdrop.Reload(); });
            AddActionButton(actRow, "📂 打开配置文件夹", false, delegate { Native.OpenUri(AppDomain.CurrentDomain.BaseDirectory); });
            ((StackPanel)utilCard.Child).Children.Add(actRow);
            p2.Children.Add(utilCard);
            root.Children.Add(p2);

            // Bottom Footer Bar
            Grid footer = new Grid { Margin = new Thickness(2, 6, 2, 0) };
            footer.Children.Add(new TextBlock
            {
                Text = "FrostBar v1.0.0 · 极简磨砂 · 3D小猫 · 悬浮球轮盘",
                FontSize = 10.6,
                Foreground = new SolidColorBrush(Color.FromArgb(145, 210, 222, 238)),
                VerticalAlignment = VerticalAlignment.Center
            });

            Border exitBtn = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = new SolidColorBrush(Color.FromArgb(42, 255, 86, 86)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(75, 255, 115, 115)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 4.5, 10, 4.5),
                HorizontalAlignment = HorizontalAlignment.Right,
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = "退出 FrostBar",
                    Foreground = new SolidColorBrush(Color.FromArgb(245, 255, 180, 180)),
                    FontSize = 11.2
                }
            };
            exitBtn.MouseEnter += delegate { exitBtn.Background = new SolidColorBrush(Color.FromArgb(75, 255, 86, 86)); };
            exitBtn.MouseLeave += delegate { exitBtn.Background = new SolidColorBrush(Color.FromArgb(42, 255, 86, 86)); };
            exitBtn.MouseLeftButtonUp += delegate
            {
                Hide();
                if (_onExitRequested != null) _onExitRequested();
            };
            footer.Children.Add(exitBtn);
            root.Children.Add(footer);

            SwitchTab(0);
        }

        private void ApplyAdaptiveMaxHeight(PopupAnchor anchor)
        {
            if (_scroller == null) return;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double chromeH = FrostedGlassHost.ShadowPad * 2.0 + 28.0; // glass shadow + inner vertical padding
            double avail;
            if (anchor.Edge == DockEdge.Bottom)
                avail = anchor.BarVisualTop - 14.0 - chromeH;
            else if (anchor.Edge == DockEdge.Top)
                avail = (scrH - anchor.BarVisualBottom) - 14.0 - chromeH;
            else
                avail = scrH - 24.0 - chromeH;

            _scroller.MaxHeight = Math.Max(260.0, Math.Min(640.0, avail));
        }

        private void PositionAgainstAnchor(PopupAnchor anchor, out Point origin, out double dx, out double dy)
        {
            double left, top;
            PopupPositioner.ComputePosition(anchor, ActualWidth, ActualHeight, FrostedGlassHost.ShadowPad, 6.0, out left, out top, out origin, out dx, out dy);
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;

            if (anchor.Edge == DockEdge.Bottom)
            {
                double maxTop = anchor.BarVisualTop - ActualHeight + FrostedGlassHost.ShadowPad - 6.0;
                top = Math.Min(top, maxTop);
            }
            else if (anchor.Edge == DockEdge.Top)
            {
                double minTop = anchor.BarVisualBottom - FrostedGlassHost.ShadowPad + 6.0;
                top = Math.Max(top, minTop);
            }

            Left = Math.Round(Math.Max(4.0, Math.Min(left, scrW - ActualWidth - 4.0)));
            Top = Math.Round(Math.Max(4.0, Math.Min(top, scrH - ActualHeight - 4.0)));
        }

        private void SwitchTab(int idx)
        {
            _activeTab = idx;
            for (int i = 0; i < 3; i++)
            {
                bool active = (i == idx);
                _tabPages[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
                _tabBtns[i].Background = active
                    ? new SolidColorBrush(Color.FromArgb(46, 255, 255, 255))
                    : Brushes.Transparent;
                TextBlock tb = _tabBtns[i].Child as TextBlock;
                if (tb != null)
                {
                    tb.Foreground = active
                        ? Brushes.White
                        : new SolidColorBrush(Color.FromArgb(165, 215, 224, 238));
                }
            }

            if (IsVisible)
            {
                ApplyAdaptiveMaxHeight(_lastAnchor);
                UpdateLayout();
                Point dummyOrigin;
                double dummyDx, dummyDy;
                PositionAgainstAnchor(_lastAnchor, out dummyOrigin, out dummyDx, out dummyDy);
                _glass.UpdateClipGeometry();
                _glass.UpdateBackdropPosition(Left, Top);
            }
        }

        private Border MakeGroupCard(string headerText)
        {
            StackPanel sp = new StackPanel();
            sp.Children.Add(new TextBlock
            {
                Text = headerText,
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = new SolidColorBrush(Color.FromArgb(185, 212, 224, 240)),
                Margin = new Thickness(0, 0, 0, 8)
            });

            return new Border
            {
                CornerRadius = new CornerRadius(13),
                Background = new SolidColorBrush(Color.FromArgb(24, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(26, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 10),
                Child = sp
            };
        }

        private void AddThemeSwatch(Panel parent, FrostTheme theme, string label, Color c1, Color c2, Action onClick)
        {
            Border card = new Border
            {
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(3),
                Padding = new Thickness(4, 7, 4, 6),
                BorderThickness = new Thickness(1.4),
                Cursor = Cursors.Hand
            };

            StackPanel sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            Border preview = new Border
            {
                Width = 28,
                Height = 16,
                CornerRadius = new CornerRadius(8),
                Background = new LinearGradientBrush(c1, c2, 45),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Margin = new Thickness(0, 0, 0, 5)
            };
            sp.Children.Add(preview);
            sp.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 11,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            card.Child = sp;
            card.MouseLeftButtonUp += delegate { onClick(); };
            _themeCards[theme] = card;
            parent.Children.Add(card);
        }

        private void AddChoicePill<T>(Panel parent, Dictionary<T, Border> map, T value, string label, Action onClick)
        {
            Border b = new Border
            {
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(2.5),
                Padding = new Thickness(6, 6.5, 6, 6.5),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = 11.5,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            b.MouseLeftButtonUp += delegate { onClick(); };
            map[value] = b;
            parent.Children.Add(b);
        }

        private ModernSlider AddModernSliderRow(Panel parent, string label, int min, int max, out TextBlock valueText, Action<int> onValueChanged)
        {
            StackPanel box = new StackPanel { Margin = new Thickness(0, 0, 0, 6) };
            Grid top = new Grid();
            top.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromArgb(228, 236, 240, 248)),
                FontSize = 11.8
            });

            TextBlock valLbl = new TextBlock
            {
                Foreground = new SolidColorBrush(Color.FromArgb(250, 112, 204, 255)),
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            top.Children.Add(valLbl);
            valueText = valLbl;
            box.Children.Add(top);

            ModernSlider sl = new ModernSlider(min, max, min);
            sl.ValueChanged += delegate (double val)
            {
                if (_updatingUi) return;
                onValueChanged((int)Math.Round(val));
            };
            box.Children.Add(sl);
            parent.Children.Add(box);
            return sl;
        }

        private ModernToggle AddToggleRow(Panel parent, string label, string sub, Action onToggle)
        {
            Grid row = new Grid { Margin = new Thickness(0, 0, 0, 9), Cursor = Cursors.Hand, Background = Brushes.Transparent };
            StackPanel txts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            txts.Children.Add(new TextBlock
            {
                Text = label,
                Foreground = new SolidColorBrush(Color.FromArgb(240, 242, 246, 252)),
                FontSize = 12
            });
            if (!string.IsNullOrEmpty(sub))
            {
                txts.Children.Add(new TextBlock
                {
                    Text = sub,
                    Foreground = new SolidColorBrush(Color.FromArgb(145, 205, 216, 232)),
                    FontSize = 10.3,
                    Margin = new Thickness(0, 1, 0, 0)
                });
            }
            row.Children.Add(txts);

            ModernToggle tg = new ModernToggle
            {
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            row.Children.Add(tg);
            row.MouseLeftButtonUp += delegate { onToggle(); };
            parent.Children.Add(row);
            return tg;
        }

        private void AddActionButton(Panel parent, string label, bool danger, Action onClick)
        {
            Border b = new Border
            {
                CornerRadius = new CornerRadius(9),
                Margin = new Thickness(3),
                Padding = new Thickness(8, 8, 8, 8),
                Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                Child = new TextBlock
                {
                    Text = label,
                    FontSize = 11.5,
                    Foreground = new SolidColorBrush(Color.FromArgb(235, 232, 240, 252)),
                    HorizontalAlignment = HorizontalAlignment.Center
                }
            };
            b.MouseEnter += delegate { b.Background = new SolidColorBrush(Color.FromArgb(52, 255, 255, 255)); };
            b.MouseLeave += delegate { b.Background = new SolidColorBrush(Color.FromArgb(28, 255, 255, 255)); };
            b.MouseLeftButtonUp += delegate { onClick(); };
            parent.Children.Add(b);
        }

        private void UpdatePills<T>(Dictionary<T, Border> map, T selected)
        {
            foreach (KeyValuePair<T, Border> kv in map)
            {
                bool active = EqualityComparer<T>.Default.Equals(kv.Key, selected);
                kv.Value.Background = active
                    ? (Brush)new LinearGradientBrush(Color.FromArgb(205, 44, 148, 246), Color.FromArgb(205, 76, 184, 255), 0)
                    : new SolidColorBrush(Color.FromArgb(24, 255, 255, 255));
                kv.Value.BorderBrush = active
                    ? new SolidColorBrush(Color.FromArgb(235, 130, 210, 255))
                    : new SolidColorBrush(Color.FromArgb(26, 255, 255, 255));
            }
        }

        public void SyncFromConfig(bool animateToggles)
        {
            _updatingUi = true;
            try
            {
                UpdatePills(_themeCards, _cfg.Theme);
                UpdatePills(_anchorPills, _cfg.AnchorMode);
                UpdatePills(_autoHidePills, _cfg.AutoHide);
                UpdatePills(_hoverPills, _cfg.HoverEffect);
                UpdatePills(_radialPills, _cfg.RadialTrigger);
                UpdatePills(_orbShapePills, _cfg.OrbShape);

                _slOpacity.Value = _cfg.OpacityPercent;
                _lblOpacity.Text = _cfg.OpacityPercent.ToString() + "%";
                _slBlur.Value = _cfg.BlurStrength;
                _lblBlur.Text = _cfg.BlurStrength.ToString();
                _slRadius.Value = _cfg.CornerRadius;
                _lblRadius.Text = _cfg.CornerRadius.ToString() + " px";
                _slIconSize.Value = _cfg.IconSize;
                _lblIconSize.Text = _cfg.IconSize.ToString() + " px";
                _slBarWidth.Value = _cfg.BarWidthPercent;
                _lblBarWidth.Text = (_cfg.BarWidthPercent == 0) ? "自动" : (_cfg.BarWidthPercent.ToString() + "%");
                _slMargin.Value = _cfg.BottomMargin;
                _lblMargin.Text = _cfg.BottomMargin.ToString() + " px";
                _slStackIconSize.Value = _cfg.StackIconSize;
                _lblStackIconSize.Text = _cfg.StackIconSize.ToString() + " px";
                _slOrbScale.Value = _cfg.OrbScalePercent;
                _lblOrbScale.Text = _cfg.OrbScalePercent.ToString() + "%";

                _tgLockPos.SetState(_cfg.LockPosition, animateToggles);
                _tgHideFullscreen.SetState(_cfg.HideInFullscreen, animateToggles);
                _tgDynamicIsland.SetState(_cfg.DynamicIsland, animateToggles);
                _tgMusicViz.SetState(_cfg.ShowMusicVisualizer, animateToggles);
                _tgWeatherWidget.SetState(_cfg.ShowWeatherWidget, animateToggles);
                _tgPomodoroWidget.SetState(_cfg.ShowPomodoroWidget, animateToggles);
                _tgDesktopZones.SetState(_cfg.EnableDesktopZones, animateToggles);
                _tgHideNative.SetState(_cfg.HideNativeTaskbar, animateToggles);
                _tgCustomStart.SetState(_cfg.UseCustomStartMenu, animateToggles);
                _tgGlassAltTab.SetState(_cfg.UseGlassAltTab, animateToggles);
                _tgDesktopIcons.SetState(!Native.AreDesktopIconsVisible(), animateToggles);
                _tgAutoStart.SetState(AutoStartHelper.IsEnabled(), animateToggles);
                _tgShowDesktopStack.SetState(_cfg.ShowDesktopStack, animateToggles);
                _tgShowDesktopToggle.SetState(_cfg.ShowDesktopToggle, animateToggles);
                _tgShowSysFolders.SetState(_cfg.ShowSystemFolders, animateToggles);
                _tgShowTray.SetState(_cfg.ShowTrayButton, animateToggles);
                _tgShowOrb.SetState(_cfg.ShowOrbButton, animateToggles);
                _tgShowIme.SetState(_cfg.ShowImeIndicator, animateToggles);
                _tgShowSysCtrl.SetState(_cfg.ShowSystemControls, animateToggles);
                _tgShowClock.SetState(_cfg.ShowClock, animateToggles);
                _tgShowCat.SetState(_cfg.ShowCatPet, animateToggles);
            }
            finally
            {
                _updatingUi = false;
            }
        }

        private void OnThemePresetPicked(FrostTheme theme, int opacity)
        {
            _cfg.Theme = theme;
            _cfg.OpacityPercent = opacity;
            _updatingUi = true;
            try
            {
                UpdatePills(_themeCards, _cfg.Theme);
                _slOpacity.Value = _cfg.OpacityPercent;
                _lblOpacity.Text = _cfg.OpacityPercent.ToString() + "%";
            }
            finally
            {
                _updatingUi = false;
            }
            OnLiveSliderChanged();
        }

        private void OnLiveSliderChanged()
        {
            ScheduleSave();
            if (_onChanged == null || _pendingLiveApply) return;
            _pendingLiveApply = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Render, new Action(delegate
            {
                _pendingLiveApply = false;
                if (_onChanged != null) _onChanged();
            }));
        }

        private void OnControlChanged()
        {
            ScheduleSave();
            SyncFromConfig(true);
            if (_onChanged != null) _onChanged();
        }
    }
}

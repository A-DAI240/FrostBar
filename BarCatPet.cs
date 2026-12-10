using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FrostBar
{
    public enum CatState
    {
        Walk,
        Sit,
        Nap,
        ChaseYarn,
        Stretch,
        Groom,
        Belly,
        Wave,
        Loaf,
        Fish,
        Surprise,
        Box
    }

    /// <summary>
    /// High-definition 3D blind-box collectible Q-version kitty pet perched right on top of FrostBar's frosted glass edge.
    /// Supports 16 distinct 3D poses (walk, sit, happy, nap, pounce, stretch, groom, belly roll, wave, loaf, plush fish,
    /// surprise, cardboard box peek) + 3 selectable 3D figurine breeds (Cream-Orange, Sapphire Ragdoll, Golden-Eye Black)
    /// + 2D hand-drawn + custom GIFs, with dynamic 3D contact shadow, ambient drop shadow, and tactile squash-and-stretch physics!
    /// All empty sky space around the cat is 100% click-through.
    /// </summary>
    public class BarCatPet
    {
        public const double DefaultRoofHeight = 56.0;

        private AppConfig _cfg;
        private Action _onConfigChanged;
        private Canvas _stage;
        private DispatcherTimer _timer;
        private Random _rnd = new Random();

        // Loaded HD 160x160 frozen RGBA sprite frames
        private readonly List<BitmapSource> _walkFrames = new List<BitmapSource>();
        private readonly List<BitmapSource> _sitFrames = new List<BitmapSource>();
        private readonly List<BitmapSource> _sleepFrames = new List<BitmapSource>();
        private readonly List<BitmapSource> _happyFrames = new List<BitmapSource>();
        private readonly List<BitmapSource> _pounceFrames = new List<BitmapSource>();

        // Bonus rich 3D forms (available on 16-pose flagship pack & any pack providing them!)
        private BitmapSource _stretchFrame;
        private BitmapSource _groomFrame;
        private BitmapSource _bellyFrame;
        private BitmapSource _waveFrame;
        private BitmapSource _loafFrame;
        private BitmapSource _fishFrame;
        private BitmapSource _surpriseFrame;
        private BitmapSource _boxFrame;

        private bool _compactPerchMode = false;

        // Visuals (with separate grounded 3D shadow + tilted/squashed 3D figurine)
        private Canvas _catRoot;
        private Image _catImage;
        private Ellipse _shadow;
        private ScaleTransform _shadowScale;
        private TranslateTransform _shadowPos;
        private ScaleTransform _catFlip;
        private ScaleTransform _catBreath;
        private RotateTransform _catTilt;
        private TranslateTransform _catPos;
        private BitmapSource _lastDisplayedSource;

        // Playable 3D-shaded pastel yarn ball toy
        private Canvas _yarnRoot;
        private TranslateTransform _yarnPos;
        private RotateTransform _yarnRot;
        private bool _yarnActive = false;
        private double _yarnX = 120;
        private double _yarnY = 0;
        private double _yarnVx = 0;
        private double _yarnVy = 0;
        private double _yarnAngle = 0;

        // Floating reaction particle (♥ / ♪ / z / ★ / 🐟)
        private TextBlock _floatGlyph;
        private TranslateTransform _floatPos;
        private double _floatLife = 0;

        // Physics & AI state
        private double _petSize = 54.0;
        private double _stageWidth = 400.0;
        private double _catX = 120.0;
        private double _catY = 0.0;
        private double _catVy = 0.0;
        private double _landSquash = 0.0;
        private int _facing = 1; // 1 = right, -1 = left
        private CatState _state = CatState.Walk;
        private double _stateTimer = 4.2;
        private double _timeSec = 0;
        private double _animFrameAccum = 0;
        private int _animFrameIdx = 0;
        private double _happyRemain = 0;
        private double _pounceRemain = 0;
        private double _nextYarnCooldown = 16.0;
        private double _particleCooldown = 0;
        private DateTime _lastPetClick = DateTime.MinValue;

        public Canvas Stage { get { return _stage; } }
        public double RoofHeight { get { return _petSize + 4.0; } }

        public BarCatPet(AppConfig cfg, Action onConfigChanged)
        {
            _cfg = cfg;
            _onConfigChanged = onConfigChanged;
            _petSize = Math.Max(40, Math.Min(76, _cfg.CatSize));

            // Background = null ensures all empty space around the cat is 100% click-through!
            _stage = new Canvas
            {
                Height = RoofHeight + 2.0,
                Background = null,
                ClipToBounds = false,
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };

            BuildYarnBall();
            BuildCatVisual();
            BuildFloatParticle();
            if (_cfg.ShowCatPet) ReloadSprites();

            _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
            _timer.Tick += OnTick;
        }

        private void ReleaseSprites()
        {
            _walkFrames.Clear();
            _sitFrames.Clear();
            _sleepFrames.Clear();
            _happyFrames.Clear();
            _pounceFrames.Clear();
            _stretchFrame = null;
            _groomFrame = null;
            _bellyFrame = null;
            _waveFrame = null;
            _loafFrame = null;
            _fishFrame = null;
            _surpriseFrame = null;
            _boxFrame = null;
            _lastDisplayedSource = null;
            if (_catImage != null) _catImage.Source = null;
        }

        public void SetEnabled(bool enabled)
        {
            _stage.Visibility = enabled ? Visibility.Visible : Visibility.Collapsed;
            if (enabled)
            {
                if (_walkFrames.Count == 0) ReloadSprites();
                if (!_timer.IsEnabled) _timer.Start();
            }
            else
            {
                _timer.Stop();
                if (!_cfg.ShowCatPet && _walkFrames.Count > 0) ReleaseSprites();
            }
        }

        public void ApplySettings()
        {
            double nextSize = Math.Max(40, Math.Min(76, _cfg.CatSize));
            if (Math.Abs(nextSize - _petSize) > 0.5)
            {
                _petSize = nextSize;
                _stage.Height = RoofHeight + 2.0;
                _catRoot.Width = _petSize;
                _catRoot.Height = _petSize;
                _catImage.Width = _petSize;
                _catImage.Height = _petSize;
                _catFlip.CenterX = _petSize / 2.0;
                _catFlip.CenterY = _petSize;
                _catBreath.CenterX = _petSize / 2.0;
                _catBreath.CenterY = _petSize;
                _catTilt.CenterX = _petSize / 2.0;
                _catTilt.CenterY = _petSize * 0.85;
                _shadow.Width = _petSize * 0.66;
                _shadow.Height = Math.Max(5.5, _petSize * 0.11);
                _shadowScale.CenterX = _shadow.Width / 2.0;
                _shadowScale.CenterY = _shadow.Height / 2.0;
                UpdateCatTransform();
            }
        }

        public void SetCompactPerchMode(bool compact)
        {
            _compactPerchMode = compact;
            if (compact)
            {
                _yarnActive = false;
                if (_yarnRoot != null) _yarnRoot.Visibility = Visibility.Collapsed;
                if (_state == CatState.Walk || _state == CatState.ChaseYarn)
                {
                    _state = (_boxFrame != null && _rnd.NextDouble() < 0.35) ? CatState.Box : CatState.Sit;
                    _stateTimer = 8.0;
                }
                _catX = _stageWidth / 2.0;
                UpdateCatTransform();
            }
        }

        public void UpdateStageWidth(double barInnerWidth)
        {
            if (_compactPerchMode)
            {
                _stageWidth = Math.Max(40.0, barInnerWidth);
                _catX = _stageWidth / 2.0;
                UpdateCatTransform();
                return;
            }
            _stageWidth = Math.Max(140.0, barInnerWidth);
            double pad = _petSize * 0.55;
            double minX = pad;
            double maxX = Math.Max(minX + 10.0, _stageWidth - pad);
            if (_catX < minX) _catX = minX;
            if (_catX > maxX) _catX = maxX;
            UpdateCatTransform();
        }

        public void ReloadSprites()
        {
            _walkFrames.Clear();
            _sitFrames.Clear();
            _sleepFrames.Clear();
            _happyFrames.Clear();
            _pounceFrames.Clear();
            _stretchFrame = null;
            _groomFrame = null;
            _bellyFrame = null;
            _waveFrame = null;
            _loafFrame = null;
            _fishFrame = null;
            _surpriseFrame = null;
            _boxFrame = null;

            string basePets = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Pets");
            string customDir = System.IO.Path.Combine(basePets, "Custom");
            string cat3dDir = System.IO.Path.Combine(basePets, "Cat3D");
            string ragdollDir = System.IO.Path.Combine(basePets, "Cat3D_Ragdoll");
            string blackDir = System.IO.Path.Combine(basePets, "Cat3D_Black");
            string cat2dDir = System.IO.Path.Combine(basePets, "DefaultCat");

            try { Directory.CreateDirectory(customDir); } catch { }

            string pack = string.IsNullOrEmpty(_cfg.CatPack) ? "Cat3D" : _cfg.CatPack;

            if (string.Equals(pack, "Custom", StringComparison.OrdinalIgnoreCase))
            {
                string customWalkGif = System.IO.Path.Combine(customDir, "walk.gif");
                if (File.Exists(customWalkGif))
                {
                    LoadGifFrames(customWalkGif, _walkFrames);
                    if (_walkFrames.Count > 0)
                    {
                        LoadGifFrames(System.IO.Path.Combine(customDir, "sit.gif"), _sitFrames);
                        LoadGifFrames(System.IO.Path.Combine(customDir, "sleep.gif"), _sleepFrames);
                        LoadGifFrames(System.IO.Path.Combine(customDir, "happy.gif"), _happyFrames);
                        LoadGifFrames(System.IO.Path.Combine(customDir, "pounce.gif"), _pounceFrames);
                    }
                }
            }

            string preferredDir = cat3dDir;
            if (string.Equals(pack, "Cat3D_Ragdoll", StringComparison.OrdinalIgnoreCase)) preferredDir = ragdollDir;
            else if (string.Equals(pack, "Cat3D_Black", StringComparison.OrdinalIgnoreCase)) preferredDir = blackDir;
            else if (string.Equals(pack, "DefaultCat", StringComparison.OrdinalIgnoreCase)) preferredDir = cat2dDir;

            if (_walkFrames.Count == 0 && Directory.Exists(preferredDir))
                LoadPngPack(preferredDir);
            if (_walkFrames.Count == 0 && Directory.Exists(cat3dDir))
                LoadPngPack(cat3dDir);
            if (_walkFrames.Count == 0 && Directory.Exists(cat2dDir))
                LoadPngPack(cat2dDir);

            // Safe fallbacks between pose sets
            if (_sitFrames.Count == 0 && _walkFrames.Count > 0) _sitFrames.Add(_walkFrames[0]);
            if (_sleepFrames.Count == 0 && _sitFrames.Count > 0) _sleepFrames.Add(_sitFrames[0]);
            if (_happyFrames.Count == 0 && _sitFrames.Count > 0) _happyFrames.Add(_sitFrames[0]);
            if (_pounceFrames.Count == 0 && _walkFrames.Count > 0) _pounceFrames.Add(_walkFrames[0]);

            // Ensure current state is valid for the newly loaded breed
            if (!IsStateSupported(_state)) _state = CatState.Sit;

            _lastDisplayedSource = null;
            if (_walkFrames.Count > 0) SetSprite(_walkFrames[0]);
        }

        private bool IsStateSupported(CatState st)
        {
            if (st == CatState.Stretch) return _stretchFrame != null;
            if (st == CatState.Groom) return _groomFrame != null;
            if (st == CatState.Belly) return _bellyFrame != null;
            if (st == CatState.Wave) return _waveFrame != null;
            if (st == CatState.Loaf) return _loafFrame != null;
            if (st == CatState.Fish) return _fishFrame != null;
            if (st == CatState.Surprise) return _surpriseFrame != null;
            if (st == CatState.Box) return _boxFrame != null;
            return true;
        }

        private void LoadPngPack(string dir)
        {
            for (int i = 0; i < 4; i++)
            {
                BitmapSource f = LoadPng(System.IO.Path.Combine(dir, string.Format("walk_{0}.png", i)));
                if (f != null) _walkFrames.Add(f);
            }
            AddIfNotNull(_sitFrames, LoadPng(System.IO.Path.Combine(dir, "sit.png")));
            AddIfNotNull(_happyFrames, LoadPng(System.IO.Path.Combine(dir, "happy.png")));
            AddIfNotNull(_sleepFrames, LoadPng(System.IO.Path.Combine(dir, "sleep.png")));
            AddIfNotNull(_pounceFrames, LoadPng(System.IO.Path.Combine(dir, "pounce.png")));

            // Optional 8 rich bonus forms
            _stretchFrame = LoadPng(System.IO.Path.Combine(dir, "stretch.png"));
            _groomFrame = LoadPng(System.IO.Path.Combine(dir, "groom.png"));
            _bellyFrame = LoadPng(System.IO.Path.Combine(dir, "belly.png"));
            _waveFrame = LoadPng(System.IO.Path.Combine(dir, "wave.png"));
            _loafFrame = LoadPng(System.IO.Path.Combine(dir, "loaf.png"));
            _fishFrame = LoadPng(System.IO.Path.Combine(dir, "fish.png"));
            _surpriseFrame = LoadPng(System.IO.Path.Combine(dir, "surprise.png"));
            _boxFrame = LoadPng(System.IO.Path.Combine(dir, "box.png"));
        }

        private void AddIfNotNull(List<BitmapSource> list, BitmapSource src)
        {
            if (src != null) list.Add(src);
        }

        private BitmapSource LoadPng(string path)
        {
            if (!File.Exists(path)) return null;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    BitmapImage bi = new BitmapImage();
                    bi.BeginInit();
                    bi.CacheOption = BitmapCacheOption.OnLoad;
                    bi.DecodePixelWidth = 112; // 2x retina crisp at 56px while cutting decoded sprite RAM in half!
                    bi.StreamSource = fs;
                    bi.EndInit();
                    bi.Freeze();
                    return bi;
                }
            }
            catch { return null; }
        }

        private void LoadGifFrames(string path, List<BitmapSource> target)
        {
            if (!File.Exists(path)) return;
            try
            {
                using (FileStream fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    GifBitmapDecoder dec = new GifBitmapDecoder(fs, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                    for (int i = 0; i < dec.Frames.Count && i < 32; i++)
                    {
                        BitmapSource f = dec.Frames[i].Clone();
                        f.Freeze();
                        target.Add(f);
                    }
                }
            }
            catch { }
        }

        private void SetSprite(BitmapSource src)
        {
            if (src != null && !object.ReferenceEquals(src, _lastDisplayedSource))
            {
                _lastDisplayedSource = src;
                _catImage.Source = src;
            }
        }

        private void BuildYarnBall()
        {
            _yarnRoot = new Canvas
            {
                Width = 15,
                Height = 15,
                Visibility = Visibility.Collapsed,
                Cursor = Cursors.Hand
            };
            _yarnRot = new RotateTransform(0, 7.5, 7.5);
            _yarnPos = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_yarnRot);
            tg.Children.Add(_yarnPos);
            _yarnRoot.RenderTransform = tg;

            RadialGradientBrush yarnBr = new RadialGradientBrush(Color.FromRgb(255, 206, 218), Color.FromRgb(226, 74, 114));
            yarnBr.GradientOrigin = new Point(0.32, 0.28);
            yarnBr.Freeze();

            Ellipse ball = new Ellipse
            {
                Width = 14,
                Height = 14,
                Fill = yarnBr,
                Stroke = new SolidColorBrush(Color.FromArgb(145, 255, 255, 255)),
                StrokeThickness = 0.8,
                Effect = new DropShadowEffect { BlurRadius = 5, ShadowDepth = 1.5, Opacity = 0.35, Color = Colors.Black }
            };
            _yarnRoot.Children.Add(ball);

            System.Windows.Shapes.Path stripes = new System.Windows.Shapes.Path
            {
                Data = Geometry.Parse("M 2.5,5.5 Q 7,2.2 11.8,5.5 M 2.5,9.5 Q 7,6.2 11.2,10"),
                Stroke = new SolidColorBrush(Color.FromArgb(170, 255, 240, 244)),
                StrokeThickness = 1.0
            };
            _yarnRoot.Children.Add(stripes);

            _yarnRoot.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                _yarnVx = (_rnd.Next(2) == 0 ? -1 : 1) * 105.0;
                _yarnVy = -125.0;
                _state = CatState.ChaseYarn;
                _stateTimer = 7.5;
            };

            _stage.Children.Add(_yarnRoot);
        }

        private void BuildFloatParticle()
        {
            _floatPos = new TranslateTransform(0, 0);
            _floatGlyph = new TextBlock
            {
                Text = "♥",
                FontSize = 13.5,
                FontWeight = FontWeights.Bold,
                Foreground = new SolidColorBrush(Color.FromRgb(255, 112, 152)),
                Opacity = 0,
                IsHitTestVisible = false,
                RenderTransform = _floatPos,
                Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 1, Opacity = 0.4, Color = Colors.Black }
            };
            _stage.Children.Add(_floatGlyph);
        }

        private void BuildCatVisual()
        {
            // Separate grounded 3D contact shadow (stays anchored on the glass rim even when cat jumps!)
            RadialGradientBrush shadowBrush = new RadialGradientBrush(
                Color.FromArgb(128, 0, 0, 0),
                Color.FromArgb(0, 0, 0, 0));
            shadowBrush.Freeze();

            double shW = _petSize * 0.66;
            double shH = Math.Max(5.5, _petSize * 0.11);
            _shadowScale = new ScaleTransform(1.0, 1.0, shW / 2.0, shH / 2.0);
            _shadowPos = new TranslateTransform(0, 0);
            TransformGroup shTg = new TransformGroup();
            shTg.Children.Add(_shadowScale);
            shTg.Children.Add(_shadowPos);

            _shadow = new Ellipse
            {
                Width = shW,
                Height = shH,
                Fill = shadowBrush,
                IsHitTestVisible = false,
                RenderTransform = shTg
            };
            _stage.Children.Add(_shadow);

            // 3D Figurine Container
            _catRoot = new Canvas
            {
                Width = _petSize,
                Height = _petSize,
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent
            };

            _catFlip = new ScaleTransform(1.0, 1.0, _petSize / 2.0, _petSize);
            _catBreath = new ScaleTransform(1.0, 1.0, _petSize / 2.0, _petSize);
            _catTilt = new RotateTransform(0.0, _petSize / 2.0, _petSize * 0.85);
            _catPos = new TranslateTransform(0, 0);
            TransformGroup tg = new TransformGroup();
            tg.Children.Add(_catFlip);
            tg.Children.Add(_catBreath);
            tg.Children.Add(_catTilt);
            tg.Children.Add(_catPos);
            _catRoot.RenderTransform = tg;

            _catImage = new Image
            {
                Width = _petSize,
                Height = _petSize,
                Stretch = Stretch.Uniform,
                IsHitTestVisible = true,
                // Soft sculptural drop shadow makes the 3D figurine pop richly off any wallpaper!
                Effect = new DropShadowEffect
                {
                    BlurRadius = 10,
                    ShadowDepth = 2.5,
                    Direction = 270,
                    Opacity = 0.36,
                    Color = Colors.Black
                }
            };
            RenderOptions.SetBitmapScalingMode(_catImage, BitmapScalingMode.HighQuality);
            _catRoot.Children.Add(_catImage);

            _catRoot.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                if ((DateTime.Now - _lastPetClick).TotalMilliseconds < 320)
                {
                    _lastPetClick = DateTime.MinValue;
                    TriggerSurpriseFun();
                }
                else
                {
                    _lastPetClick = DateTime.Now;
                    PetCat();
                }
            };
            _catRoot.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ShowCatMenu();
            };

            _stage.Children.Add(_catRoot);
        }

        private void TriggerSurpriseFun()
        {
            // Double-click the cat -> switches into a fun surprise form (box / plush fish / belly roll / yarn ball)!
            List<CatState> fun = new List<CatState>();
            if (_boxFrame != null) fun.Add(CatState.Box);
            if (_fishFrame != null) fun.Add(CatState.Fish);
            if (_bellyFrame != null) fun.Add(CatState.Belly);
            if (_waveFrame != null) fun.Add(CatState.Wave);
            if (fun.Count > 0)
            {
                CatState chosen = fun[_rnd.Next(fun.Count)];
                TriggerPose(chosen, 7.5);
                return;
            }
            if (!_compactPerchMode) ThrowYarnBall();
            else PetCat();
        }

        public void ThrowYarnBall()
        {
            if (_compactPerchMode) { PetCat(); return; }
            double pad = _petSize * 0.6;
            double minX = pad;
            double maxX = Math.Max(minX + 40.0, _stageWidth - pad);
            _yarnX = (_catX < _stageWidth * 0.5)
                ? Math.Min(maxX, _catX + 130.0 + _rnd.NextDouble() * 140.0)
                : Math.Max(minX, _catX - 130.0 - _rnd.NextDouble() * 140.0);
            _yarnY = -20.0;
            _yarnVx = (_catX < _yarnX ? -1.0 : 1.0) * (36.0 + _rnd.NextDouble() * 36.0);
            _yarnVy = -68.0;
            _yarnActive = true;
            _yarnRoot.Visibility = Visibility.Visible;

            _state = CatState.ChaseYarn;
            _stateTimer = 8.5;
            _catVy = -120.0;
            _pounceRemain = 0.25;
        }

        private void TriggerPose(CatState pose, double durationSec)
        {
            _yarnActive = false;
            _yarnRoot.Visibility = Visibility.Collapsed;
            _happyRemain = 0;
            _pounceRemain = 0;
            _state = IsStateSupported(pose) ? pose : CatState.Sit;
            _stateTimer = durationSec;
            _catVy = -92.0;

            if (_state == CatState.Fish) SpawnFloatParticle("🐟", Color.FromRgb(120, 212, 255));
            else if (_state == CatState.Box) SpawnFloatParticle("✨", Color.FromRgb(255, 224, 120));
            else if (_state == CatState.Belly) SpawnFloatParticle("♥", Color.FromRgb(255, 130, 175));
            else if (_state == CatState.Wave) SpawnFloatParticle("♪", Color.FromRgb(130, 220, 255));
            else if (_state == CatState.Stretch) SpawnFloatParticle("~", Color.FromRgb(255, 210, 145));
            else if (_state == CatState.Surprise) SpawnFloatParticle("!", Color.FromRgb(255, 200, 95));
            else SpawnFloatParticle("♥", Color.FromRgb(255, 118, 162));
        }

        private void PetCat()
        {
            _happyRemain = 1.45;
            _catVy = -142.0;
            if (_state == CatState.Nap || _state == CatState.Loaf)
            {
                _state = (_waveFrame != null && _rnd.NextDouble() < 0.5) ? CatState.Wave : CatState.Sit;
                _stateTimer = 3.8;
            }
            else if (_rnd.NextDouble() < 0.35 && _bellyFrame != null)
            {
                _state = CatState.Belly;
                _stateTimer = 4.5;
            }
            SpawnFloatParticle("♥", Color.FromRgb(255, 112, 158));
        }

        private void SpawnFloatParticle(string text, Color color)
        {
            _floatGlyph.Text = text;
            _floatGlyph.Foreground = new SolidColorBrush(color);
            _floatLife = 1.0;
            _floatPos.X = _catX - 6;
            _floatPos.Y = 2;
            _floatGlyph.Opacity = 1.0;
        }

        private void ShowCatMenu()
        {
            string pack = string.IsNullOrEmpty(_cfg.CatPack) ? "Cat3D" : _cfg.CatPack;
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();

            ModernUi.AddMenuItem(menu, "💕 摸摸小猫头（单击）", delegate { PetCat(); });
            if (!_compactPerchMode)
                ModernUi.AddMenuItem(menu, "🧶 扔个毛线球陪它玩", delegate { ThrowYarnBall(); });

            // Direct adorable pose triggers!
            if (_boxFrame != null || _fishFrame != null || _bellyFrame != null)
            {
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                if (_boxFrame != null) ModernUi.AddMenuItem(menu, "📦 形态：钻进迷你纸箱探头", delegate { TriggerPose(CatState.Box, 12.0); });
                if (_fishFrame != null) ModernUi.AddMenuItem(menu, "🐟 形态：抱紧小鱼干开心", delegate { TriggerPose(CatState.Fish, 10.0); });
                if (_bellyFrame != null) ModernUi.AddMenuItem(menu, "🐾 形态：翻肚皮露粉肉垫", delegate { TriggerPose(CatState.Belly, 8.5); });
                if (_stretchFrame != null) ModernUi.AddMenuItem(menu, "🙆 形态：伸个大懒腰", delegate { TriggerPose(CatState.Stretch, 5.5); });
                if (_groomFrame != null) ModernUi.AddMenuItem(menu, "🧼 形态：乖乖洗脸舔爪", delegate { TriggerPose(CatState.Groom, 7.0); });
                if (_loafFrame != null) ModernUi.AddMenuItem(menu, "🍞 形态：揣手吐司面包蹲", delegate { TriggerPose(CatState.Loaf, 11.0); });
                if (_waveFrame != null) ModernUi.AddMenuItem(menu, "👋 形态：招手卖萌打招呼", delegate { TriggerPose(CatState.Wave, 6.5); });
            }
            ModernUi.AddMenuItem(menu, "😴 形态：蜷成一团打个盹", delegate
            {
                _yarnActive = false;
                _yarnRoot.Visibility = Visibility.Collapsed;
                _state = CatState.Nap;
                _stateTimer = 15.0;
            });

            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, (pack == "Cat3D" ? "✓ " : "   ") + "🍯 3D 盲盒·奶橘猫（16 萌态旗舰版）", delegate { SetCatPack("Cat3D"); });
            ModernUi.AddMenuItem(menu, (pack == "Cat3D_Ragdoll" ? "✓ " : "   ") + "💎 3D 盲盒·蓝眼布偶猫", delegate { SetCatPack("Cat3D_Ragdoll"); });
            ModernUi.AddMenuItem(menu, (pack == "Cat3D_Black" ? "✓ " : "   ") + "🖤 3D 盲盒·金眼小黑猫", delegate { SetCatPack("Cat3D_Black"); });
            ModernUi.AddMenuItem(menu, (pack == "DefaultCat" ? "✓ " : "   ") + "🎨 2D 日系手绘 Q 版小猫", delegate { SetCatPack("DefaultCat"); });
            ModernUi.AddMenuItem(menu, (pack == "Custom" ? "✓ " : "   ") + "🎞 使用自定义 GIF 宠物", delegate { SetCatPack("Custom"); });

            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, (_cfg.CatSize <= 48 ? "✓ " : "   ") + "体型：小巧 (46px)", delegate { SetCatSize(46); });
            ModernUi.AddMenuItem(menu, (_cfg.CatSize > 48 && _cfg.CatSize <= 60 ? "✓ " : "   ") + "体型：标准立体 (56px)", delegate { SetCatSize(56); });
            ModernUi.AddMenuItem(menu, (_cfg.CatSize > 60 ? "✓ " : "   ") + "体型：大只手办感 (68px)", delegate { SetCatSize(68); });

            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "📂 打开自定义宠物文件夹 (Pets\\Custom)", delegate
            {
                string dir = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, @"Pets\Custom");
                try { Directory.CreateDirectory(dir); } catch { }
                Native.OpenUri(dir);
            });
            ModernUi.AddMenuItem(menu, "隐藏小猫咪（设置里可重新开启）", delegate
            {
                _cfg.ShowCatPet = false;
                _cfg.Save();
                if (_onConfigChanged != null) _onConfigChanged();
            });
            menu.PlacementTarget = _catRoot;
            Window hostWin = Window.GetWindow(_catRoot);
            if (hostWin != null)
            {
                IntPtr hWin = new System.Windows.Interop.WindowInteropHelper(hostWin).Handle;
                if (hWin != IntPtr.Zero) Native.SetForegroundWindow(hWin);
            }
            menu.IsOpen = true;
        }

        private void SetCatPack(string pack)
        {
            _cfg.CatPack = pack;
            _cfg.Save();
            ReloadSprites();
            PetCat();
        }

        private void SetCatSize(int sz)
        {
            _cfg.CatSize = sz;
            _cfg.Save();
            ApplySettings();
            if (_onConfigChanged != null) _onConfigChanged();
            PetCat();
        }

        private void OnTick(object sender, EventArgs e)
        {
            const double dt = 0.033;
            _timeSec += dt;
            _stateTimer -= dt;
            if (_happyRemain > 0) _happyRemain -= dt;
            if (_pounceRemain > 0) _pounceRemain -= dt;
            if (_landSquash > 0) _landSquash = Math.Max(0.0, _landSquash - dt * 5.2);

            double pad = _petSize * 0.55;
            double minX = pad;
            double maxX = Math.Max(minX + 20.0, _stageWidth - pad);

            double walkSpeed = 0;

            // Vertical hop gravity + elastic landing squash
            if (_catY < 0 || _catVy != 0)
            {
                _catVy += 470.0 * dt;
                _catY += _catVy * dt;
                if (_catY >= 0)
                {
                    _catY = 0;
                    if (_catVy > 65.0) _landSquash = 1.0;
                    _catVy = 0;
                }
            }

            if (_compactPerchMode)
            {
                // Perched atop vertical FrostBar -> cycles gracefully through all cute stationary 3D forms!
                _catX = _stageWidth / 2.0;
                if (_state == CatState.Walk || _state == CatState.ChaseYarn)
                {
                    PickNextBehavior(true);
                }
                else if (_stateTimer <= 0)
                {
                    PickNextBehavior(true);
                }
            }
            else
            {
                // Yarn ball physics
                if (_yarnActive)
                {
                    _yarnVy += 400.0 * dt;
                    _yarnX += _yarnVx * dt;
                    _yarnY += _yarnVy * dt;
                    _yarnAngle += _yarnVx * dt * 4.2;

                    if (_yarnY > 0)
                    {
                        _yarnY = 0;
                        _yarnVy = -_yarnVy * 0.52;
                        if (Math.Abs(_yarnVy) < 16) _yarnVy = 0;
                        _yarnVx *= 0.94;
                    }
                    if (_yarnX < minX) { _yarnX = minX; _yarnVx = Math.Abs(_yarnVx) * 0.78; }
                    if (_yarnX > maxX) { _yarnX = maxX; _yarnVx = -Math.Abs(_yarnVx) * 0.78; }

                    _yarnPos.X = _yarnX - 7.5;
                    _yarnPos.Y = RoofHeight - 14.0 + _yarnY;
                    _yarnRot.Angle = _yarnAngle;
                }
                else
                {
                    _nextYarnCooldown -= dt;
                    if (_nextYarnCooldown <= 0 && _state != CatState.Nap && _state != CatState.Box)
                    {
                        _nextYarnCooldown = 24.0 + _rnd.NextDouble() * 20.0;
                        ThrowYarnBall();
                    }
                }

                // State behavior
                if (_state == CatState.Walk)
                {
                    walkSpeed = 36.0;
                    _catX += _facing * walkSpeed * dt;
                    if (_catX <= minX) { _catX = minX; _facing = 1; }
                    else if (_catX >= maxX) { _catX = maxX; _facing = -1; }
                    if (_stateTimer <= 0) PickNextBehavior(false);
                }
                else if (_state == CatState.ChaseYarn)
                {
                    if (!_yarnActive)
                    {
                        PickNextBehavior(false);
                    }
                    else
                    {
                        double dx = _yarnX - _catX;
                        _facing = dx >= 0 ? 1 : -1;
                        walkSpeed = 78.0;
                        if (Math.Abs(dx) > _petSize * 0.42)
                        {
                            _catX += _facing * walkSpeed * dt;
                        }
                        else
                        {
                            _yarnVx = _facing * (95.0 + _rnd.NextDouble() * 60.0);
                            _yarnVy = -95.0 - _rnd.NextDouble() * 45.0;
                            _catVy = -92.0;
                            _pounceRemain = 0.48;
                            SpawnFloatParticle("♪", Color.FromRgb(120, 212, 255));
                        }

                        if (_stateTimer <= 0)
                        {
                            _yarnActive = false;
                            _yarnRoot.Visibility = Visibility.Collapsed;
                            PickNextBehavior(false);
                        }
                    }
                }
                else
                {
                    if (_stateTimer <= 0) PickNextBehavior(false);
                }
            }

            // Ambient gentle particles for sleepy / happy / playful forms
            if (_state == CatState.Nap || _state == CatState.Loaf)
            {
                _particleCooldown -= dt;
                if (_particleCooldown <= 0)
                {
                    _particleCooldown = (_state == CatState.Nap) ? 2.4 : 4.2;
                    SpawnFloatParticle("z", Color.FromRgb(165, 215, 255));
                }
            }
            else if (_state == CatState.Fish || _state == CatState.Belly)
            {
                _particleCooldown -= dt;
                if (_particleCooldown <= 0)
                {
                    _particleCooldown = 3.2;
                    SpawnFloatParticle(_state == CatState.Fish ? "♪" : "♥", Color.FromRgb(255, 165, 198));
                }
            }

            // Select crisp 3D frame + lively volumetric squash-stretch & tilt!
            double scaleX = 1.0;
            double scaleY = 1.0;
            double tiltDeg = 0.0;

            if (_happyRemain > 0 && _happyFrames.Count > 0)
            {
                SetSprite(PickFrame(_happyFrames, dt, 8.0));
                scaleY = 1.0 + Math.Sin(_timeSec * 14.0) * 0.04;
                scaleX = 1.0 - Math.Sin(_timeSec * 14.0) * 0.025;
                tiltDeg = Math.Sin(_timeSec * 12.0) * 4.0;
            }
            else if (_pounceRemain > 0 && _pounceFrames.Count > 0)
            {
                SetSprite(PickFrame(_pounceFrames, dt, 10.0));
                scaleY = 0.94;
                scaleX = 1.05;
                tiltDeg = _facing * 3.5;
            }
            else if (walkSpeed > 1.0 && _walkFrames.Count > 0)
            {
                double fps = (walkSpeed > 55.0) ? 11.5 : 7.5;
                SetSprite(PickFrame(_walkFrames, dt, fps));
                double bounce = Math.Abs(Math.Sin(_timeSec * fps * 1.4));
                scaleY = 1.0 + bounce * 0.032;
                scaleX = 1.0 - bounce * 0.018;
                tiltDeg = Math.Sin(_timeSec * fps * 1.4) * 2.2;
            }
            else if (_state == CatState.Stretch && _stretchFrame != null)
            {
                SetSprite(_stretchFrame);
                double stretchPulse = Math.Sin(_timeSec * 2.4);
                scaleX = 1.03 + stretchPulse * 0.035;
                scaleY = 0.98 - stretchPulse * 0.025;
            }
            else if (_state == CatState.Groom && _groomFrame != null)
            {
                SetSprite(_groomFrame);
                tiltDeg = Math.Sin(_timeSec * 7.0) * 3.2;
                scaleY = 1.0 + Math.Sin(_timeSec * 7.0) * 0.02;
            }
            else if (_state == CatState.Belly && _bellyFrame != null)
            {
                SetSprite(_bellyFrame);
                tiltDeg = Math.Sin(_timeSec * 5.2) * 5.0;
                scaleY = 1.0 + Math.Sin(_timeSec * 4.0) * 0.025;
            }
            else if (_state == CatState.Wave && _waveFrame != null)
            {
                SetSprite(_waveFrame);
                tiltDeg = Math.Sin(_timeSec * 7.5) * 4.2;
                scaleY = 1.0 + Math.Abs(Math.Sin(_timeSec * 3.8)) * 0.025;
            }
            else if (_state == CatState.Loaf && _loafFrame != null)
            {
                SetSprite(_loafFrame);
                scaleY = 0.98 + Math.Sin(_timeSec * 2.2) * 0.03;
                scaleX = 1.02 - Math.Sin(_timeSec * 2.2) * 0.018;
            }
            else if (_state == CatState.Fish && _fishFrame != null)
            {
                SetSprite(_fishFrame);
                tiltDeg = Math.Sin(_timeSec * 6.0) * 3.6;
                scaleY = 1.0 + Math.Abs(Math.Sin(_timeSec * 6.0)) * 0.03;
            }
            else if (_state == CatState.Surprise && _surpriseFrame != null)
            {
                SetSprite(_surpriseFrame);
                scaleY = 1.04 + Math.Sin(_timeSec * 10.0) * 0.02;
                scaleX = 0.97;
            }
            else if (_state == CatState.Box && _boxFrame != null)
            {
                SetSprite(_boxFrame);
                scaleY = 1.0 + Math.Sin(_timeSec * 3.4) * 0.022;
                tiltDeg = Math.Sin(_timeSec * 2.2) * 1.6;
            }
            else if (_state == CatState.Nap && _sleepFrames.Count > 0)
            {
                SetSprite(PickFrame(_sleepFrames, dt, 4.0));
                scaleY = 0.96 + Math.Sin(_timeSec * 2.1) * 0.038;
                scaleX = 1.02 - Math.Sin(_timeSec * 2.1) * 0.022;
            }
            else if (_sitFrames.Count > 0)
            {
                SetSprite(PickFrame(_sitFrames, dt, 5.0));
                scaleY = 1.0 + Math.Sin(_timeSec * 3.0) * 0.02;
            }

            // Apply elastic landing squash-and-stretch!
            if (_landSquash > 0.01)
            {
                double sq = Math.Sin(_landSquash * Math.PI) * 0.12;
                scaleY -= sq;
                scaleX += sq * 0.85;
            }
            // Mid-air stretch during jump
            if (_catY < -2.0)
            {
                double air = Math.Min(0.10, Math.Abs(_catVy) / 1400.0);
                scaleY += air;
                scaleX -= air * 0.6;
            }

            _catBreath.ScaleX = scaleX;
            _catBreath.ScaleY = scaleY;
            _catTilt.Angle = tiltDeg;

            // Floating particle animation
            if (_floatLife > 0)
            {
                _floatLife = Math.Max(0, _floatLife - dt * 0.82);
                _floatPos.Y -= dt * 18.0;
                _floatPos.X += Math.Sin(_timeSec * 8.0) * 0.4;
                _floatGlyph.Opacity = _floatLife;
            }

            UpdateCatTransform();
        }

        private BitmapSource PickFrame(List<BitmapSource> frames, double dt, double fps)
        {
            if (frames.Count == 1) return frames[0];
            _animFrameAccum += dt * fps;
            if (_animFrameAccum >= 1.0)
            {
                _animFrameIdx = (_animFrameIdx + (int)_animFrameAccum) % frames.Count;
                _animFrameAccum -= (int)_animFrameAccum;
            }
            return frames[_animFrameIdx % frames.Count];
        }

        private void PickNextBehavior(bool stationaryOnly)
        {
            // Collect all cute stationary forms supported by current breed
            List<CatState> idleForms = new List<CatState>();
            idleForms.Add(CatState.Sit);
            idleForms.Add(CatState.Nap);
            if (_stretchFrame != null) idleForms.Add(CatState.Stretch);
            if (_groomFrame != null) idleForms.Add(CatState.Groom);
            if (_bellyFrame != null) idleForms.Add(CatState.Belly);
            if (_waveFrame != null) idleForms.Add(CatState.Wave);
            if (_loafFrame != null) idleForms.Add(CatState.Loaf);
            if (_fishFrame != null) idleForms.Add(CatState.Fish);
            if (_surpriseFrame != null) idleForms.Add(CatState.Surprise);
            if (_boxFrame != null) idleForms.Add(CatState.Box);

            double roll = _rnd.NextDouble();
            if (!stationaryOnly && roll < 0.42)
            {
                _state = CatState.Walk;
                _facing = (_rnd.Next(2) == 0) ? 1 : -1;
                _stateTimer = 3.2 + _rnd.NextDouble() * 4.5;
            }
            else
            {
                CatState next = idleForms[_rnd.Next(idleForms.Count)];
                // Avoid repeating exact same idle pose twice in a row when we have plenty of forms!
                if (next == _state && idleForms.Count > 2)
                    next = idleForms[(_rnd.Next(idleForms.Count - 1) + 1) % idleForms.Count];

                _state = next;
                if (_rnd.NextDouble() < 0.45) _facing = -_facing;

                if (next == CatState.Nap || next == CatState.Loaf || next == CatState.Box)
                    _stateTimer = 7.0 + _rnd.NextDouble() * 7.0;
                else if (next == CatState.Stretch || next == CatState.Surprise)
                    _stateTimer = 2.6 + _rnd.NextDouble() * 2.2;
                else
                    _stateTimer = 4.2 + _rnd.NextDouble() * 4.5;

                if (next == CatState.Wave || next == CatState.Fish || next == CatState.Box)
                    _catVy = -68.0;
            }
        }

        private void UpdateCatTransform()
        {
            if (_catPos == null || _catFlip == null) return;
            // Front-facing / symmetrical poses stay un-flipped or subtly oriented cleanly
            bool keepRight = (_state == CatState.Box || _state == CatState.Surprise);
            _catFlip.ScaleX = keepRight ? 1.0 : ((_facing >= 0) ? 1.0 : -1.0);
            _catPos.X = _catX - _petSize / 2.0;
            _catPos.Y = RoofHeight - _petSize + 2.0 + _catY;

            // Grounded 3D shadow dynamically shrinks & softens as the cat jumps higher!
            if (_shadow != null && _shadowPos != null && _shadowScale != null)
            {
                double heightFactor = Math.Max(0.35, 1.0 + _catY / 65.0);
                _shadowScale.ScaleX = heightFactor;
                _shadowScale.ScaleY = heightFactor;
                _shadow.Opacity = Math.Max(0.22, heightFactor);
                _shadowPos.X = _catX - _shadow.Width / 2.0;
                _shadowPos.Y = RoofHeight - _shadow.Height * 0.55;
            }
        }
    }
}

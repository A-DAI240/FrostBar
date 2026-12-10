using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace FrostBar
{
    public class DesktopZoneData
    {
        public string Id;
        public string Name;
        public double Left;
        public double Top;
        public double Width;
        public double Height;
        public bool Collapsed;
        public List<string> Items = new List<string>();
    }

    /// <summary>
    /// Handles real filesystem Move operations into/between/out of Desktop Liquid Glass Zones.
    /// Every zone owns a real subfolder under DesktopZones\&lt;zoneId&gt;\ so dragging a file/shortcut
    /// from Desktop into a zone truly MOVES it off the original Desktop location (never leaves
    /// a duplicate!), and deleting a zone or right-clicking "移回桌面" safely moves files back.
    /// </summary>
    public static class DesktopZoneFileOps
    {
        public static Action<string, string> OnEntryMoved;

        public static string ZonesRootDir
        {
            get
            {
                string cfgDir = Path.GetDirectoryName(AppConfig.ConfigPath);
                if (string.IsNullOrEmpty(cfgDir)) cfgDir = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(cfgDir, "DesktopZones");
            }
        }

        public static string GetZoneDir(string zoneId)
        {
            string safeId = string.IsNullOrEmpty(zoneId) ? "default" : zoneId;
            return Path.Combine(ZonesRootDir, safeId);
        }

        public static string EnsureZoneDir(string zoneId)
        {
            string dir = GetZoneDir(zoneId);
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        public static bool IsInsideDirectory(string fileOrDirPath, string dirPath)
        {
            if (string.IsNullOrEmpty(fileOrDirPath) || string.IsNullOrEmpty(dirPath)) return false;
            try
            {
                string fullItem = Path.GetFullPath(fileOrDirPath).TrimEnd('\\', '/');
                string fullDir = Path.GetFullPath(dirPath).TrimEnd('\\', '/') + "\\";
                return fullItem.StartsWith(fullDir, StringComparison.OrdinalIgnoreCase);
            }
            catch { return false; }
        }

        /// <summary>
        /// Moves a file or folder into targetDir (true move: original location is removed).
        /// Supports both same-volume instant moves and cross-volume safe copy+delete moves.
        /// Returns the resulting path inside targetDir, or null if move failed.
        /// </summary>
        public static string MoveEntryIntoDir(string srcPath, string targetDir)
        {
            if (string.IsNullOrEmpty(srcPath) || string.IsNullOrEmpty(targetDir)) return null;
            bool isFile = File.Exists(srcPath);
            bool isDir = !isFile && Directory.Exists(srcPath);
            if (!isFile && !isDir) return null;

            try
            {
                if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

                string normSrc = Path.GetFullPath(srcPath).TrimEnd('\\', '/');
                string normTargetDir = Path.GetFullPath(targetDir).TrimEnd('\\', '/');

                // Already inside this exact target directory? Nothing to move!
                string srcParent = Path.GetDirectoryName(normSrc);
                if (!string.IsNullOrEmpty(srcParent) &&
                    string.Equals(srcParent.TrimEnd('\\', '/'), normTargetDir, StringComparison.OrdinalIgnoreCase))
                {
                    return normSrc;
                }

                // Prevent moving a folder inside itself
                if (isDir && normTargetDir.StartsWith(normSrc + "\\", StringComparison.OrdinalIgnoreCase))
                    return null;

                string name = Path.GetFileName(normSrc);
                if (string.IsNullOrEmpty(name)) return null;
                string dstPath = MakeUniqueDestPath(normTargetDir, name, isDir);

                if (isFile)
                {
                    try
                    {
                        File.Move(normSrc, dstPath);
                    }
                    catch (IOException)
                    {
                        // Cross-volume or locked-rename fallback: copy then delete original atomically
                        File.Copy(normSrc, dstPath, false);
                        try
                        {
                            try { File.SetAttributes(normSrc, FileAttributes.Normal); } catch { }
                            File.Delete(normSrc);
                        }
                        catch (UnauthorizedAccessException)
                        {
                            // Source lives in UAC-protected folder (e.g. Win11 C:\Users\Public\Desktop):
                            // keep the copied shortcut in the zone instead of failing the drop!
                        }
                        catch
                        {
                            try { if (File.Exists(dstPath)) File.Delete(dstPath); } catch { }
                            throw;
                        }
                    }
                    catch (UnauthorizedAccessException)
                    {
                        // Win11 standard user dragging a Public Desktop shortcut (C:\Users\Public\Desktop\*.lnk):
                        // File.Move cannot delete from Public Desktop without UAC elevation, so copy into zone!
                        File.Copy(normSrc, dstPath, false);
                    }
                }
                else
                {
                    try
                    {
                        Directory.Move(normSrc, dstPath);
                    }
                    catch (IOException)
                    {
                        CopyDirectoryRecursive(normSrc, dstPath);
                        try { Directory.Delete(normSrc, true); } catch (UnauthorizedAccessException) { }
                    }
                    catch (UnauthorizedAccessException)
                    {
                        CopyDirectoryRecursive(normSrc, dstPath);
                    }
                }

                if (!string.IsNullOrEmpty(srcParent)) Native.NotifyShellDirUpdated(srcParent);
                Native.NotifyShellDirUpdated(normTargetDir);
                Action<string, string> movedCb = OnEntryMoved;
                if (movedCb != null)
                {
                    try { movedCb(normSrc, dstPath); } catch { }
                }
                return dstPath;
            }
            catch (Exception ex)
            {
                FrostLog.Write("移动文件到分区失败: " + srcPath + " -> " + targetDir, ex);
                return null;
            }
        }

        public static bool IsOnUserDesktop(string itemPath)
        {
            if (string.IsNullOrEmpty(itemPath)) return false;
            try
            {
                string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                if (!string.IsNullOrEmpty(desktop) && IsInsideDirectory(itemPath, desktop)) return true;
                string pubDesktop = Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory);
                if (!string.IsNullOrEmpty(pubDesktop) && IsInsideDirectory(itemPath, pubDesktop)) return true;
            }
            catch { }
            return false;
        }

        public static string MoveBackToDesktop(string itemPath)
        {
            string desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
            if (string.IsNullOrEmpty(desktop) || !Directory.Exists(desktop)) return null;
            return MoveEntryIntoDir(itemPath, desktop);
        }

        public static void CleanupEmptyZoneDir(string zoneId)
        {
            try
            {
                string dir = GetZoneDir(zoneId);
                if (Directory.Exists(dir) &&
                    Directory.GetFiles(dir).Length == 0 &&
                    Directory.GetDirectories(dir).Length == 0)
                {
                    Directory.Delete(dir, false);
                }
            }
            catch { }
        }

        private static string MakeUniqueDestPath(string targetDir, string fileName, bool isDir)
        {
            string candidate = Path.Combine(targetDir, fileName);
            if (!File.Exists(candidate) && !Directory.Exists(candidate)) return candidate;

            string baseName = isDir ? fileName : Path.GetFileNameWithoutExtension(fileName);
            string ext = isDir ? "" : Path.GetExtension(fileName);
            for (int n = 2; n < 999; n++)
            {
                string next = Path.Combine(targetDir, string.Format("{0} ({1}){2}", baseName, n, ext));
                if (!File.Exists(next) && !Directory.Exists(next)) return next;
            }
            return Path.Combine(targetDir, baseName + "_" + Guid.NewGuid().ToString("N").Substring(0, 6) + ext);
        }

        private static void CopyDirectoryRecursive(string srcDir, string dstDir)
        {
            Directory.CreateDirectory(dstDir);
            string[] files = Directory.GetFiles(srcDir);
            for (int i = 0; i < files.Length; i++)
                File.Copy(files[i], Path.Combine(dstDir, Path.GetFileName(files[i])), false);
            string[] dirs = Directory.GetDirectories(srcDir);
            for (int i = 0; i < dirs.Length; i++)
                CopyDirectoryRecursive(dirs[i], Path.Combine(dstDir, Path.GetFileName(dirs[i])));
        }
    }

    public static class DesktopZoneStore
    {
        private static string StorePath
        {
            get
            {
                string cfgDir = Path.GetDirectoryName(AppConfig.ConfigPath);
                if (string.IsNullOrEmpty(cfgDir)) cfgDir = AppDomain.CurrentDomain.BaseDirectory;
                return Path.Combine(cfgDir, "FrostBarZones.ini");
            }
        }

        public static List<DesktopZoneData> Load()
        {
            List<DesktopZoneData> list = new List<DesktopZoneData>();
            string path = StorePath;
            if (!File.Exists(path)) return list;

            try
            {
                string[] lines = File.ReadAllLines(path, Encoding.UTF8);
                DesktopZoneData cur = null;
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    if (line.StartsWith("[Zone:") && line.EndsWith("]"))
                    {
                        string id = line.Substring(6, line.Length - 7).Trim();
                        if (string.IsNullOrEmpty(id)) id = Guid.NewGuid().ToString("N");
                        cur = new DesktopZoneData
                        {
                            Id = id,
                            Name = "桌面分区",
                            Left = 80,
                            Top = 80,
                            Width = 280,
                            Height = 220
                        };
                        list.Add(cur);
                        continue;
                    }
                    if (cur == null) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim();
                    string v = line.Substring(eq + 1).Trim();

                    if (k == "Name") cur.Name = string.IsNullOrEmpty(v) ? "桌面分区" : v;
                    else if (k == "Left") { double d; if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d)) cur.Left = d; }
                    else if (k == "Top") { double d; if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d)) cur.Top = d; }
                    else if (k == "Width") { double d; if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d)) cur.Width = Math.Max(176, d); }
                    else if (k == "Height") { double d; if (double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out d) && !double.IsNaN(d)) cur.Height = Math.Max(128, d); }
                    else if (k == "Collapsed") { bool b; if (bool.TryParse(v, out b)) cur.Collapsed = b; }
                    else if (k.StartsWith("Item"))
                    {
                        if (!string.IsNullOrEmpty(v) && !AppConfig.ContainsPath(cur.Items, v))
                            cur.Items.Add(v);
                    }
                }
            }
            catch (Exception ex)
            {
                FrostLog.Write("读取桌面分区配置失败: " + path, ex);
            }
            return list;
        }

        public static void Save(List<DesktopZoneData> zones)
        {
            string path = StorePath;
            string tmp = path + ".tmp";
            try
            {
                List<string> lines = new List<string>();
                lines.Add("# FrostBar Liquid Glass Desktop Zones");
                for (int i = 0; i < zones.Count; i++)
                {
                    DesktopZoneData z = zones[i];
                    lines.Add("");
                    lines.Add("[Zone:" + z.Id + "]");
                    lines.Add("Name=" + (z.Name ?? "桌面分区").Replace("\r", "").Replace("\n", ""));
                    lines.Add("Left=" + z.Left.ToString("F1", CultureInfo.InvariantCulture));
                    lines.Add("Top=" + z.Top.ToString("F1", CultureInfo.InvariantCulture));
                    lines.Add("Width=" + z.Width.ToString("F1", CultureInfo.InvariantCulture));
                    lines.Add("Height=" + z.Height.ToString("F1", CultureInfo.InvariantCulture));
                    lines.Add("Collapsed=" + z.Collapsed.ToString());
                    for (int j = 0; j < z.Items.Count; j++)
                        lines.Add(string.Format("Item{0}={1}", j, z.Items[j]));
                }
                File.WriteAllLines(tmp, lines.ToArray(), Encoding.UTF8);
                if (File.Exists(path)) File.Delete(path);
                File.Move(tmp, path);
            }
            catch (Exception ex)
            {
                FrostLog.Write("保存桌面分区配置失败: " + path, ex);
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            }
        }
    }

    internal class ZoneTileVisual
    {
        public string FullPath;
        public Border Root;
        public TextBlock Label;
        public ScaleTransform Scale;
        public TranslateTransform Translate;
    }

    /// <summary>
    /// A single Liquid Glass Desktop Zone (Fence) matching FrostBar's optical glass material
    /// AND the exact tactile click / hover / FLIP drag-reorder / native DragDrop-Move physics
    /// of FrostBar's Desktop Drawer (DesktopStackPopup).
    /// Files dragged in are truly MOVED into the zone's dedicated folder (removing them from
    /// their original Desktop spot) and cleanly moved between zones or back to Desktop on demand.
    /// </summary>
    public class DesktopZoneWindow : Window
    {
        public const string ZoneItemDragFormat = "FrostBarDesktopZoneItemV1";
        private const double CollapsedOuterHeight = 36.0 + FrostedGlassHost.ShadowPad * 2.0;

        private static readonly DropShadowEffect DragTileShadow = CreateDragShadow();
        private static DropShadowEffect CreateDragShadow()
        {
            DropShadowEffect fx = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 5, Opacity = 0.45, Color = Colors.Black };
            fx.Freeze();
            return fx;
        }

        private readonly AppConfig _cfg;
        private readonly DesktopZoneData _data;
        private readonly DesktopZoneManager _manager;
        private readonly FrostedGlassHost _glass;
        private readonly Border _dropGlowRim;
        private readonly Grid _headerGrid;
        private readonly TextBlock _titleText;
        private readonly TextBox _titleEdit;
        private readonly TextBlock _countBadge;
        private readonly StackPanel _headerBtns;
        private readonly TextBlock _collapseGlyph;
        private readonly ScrollViewer _scroll;
        private readonly WrapPanel _wrap;
        private readonly TextBlock _emptyHint;
        private readonly Border _resizeGrip;

        // Exact DesktopStackPopup-style intra-zone FLIP drag-reorder state
        private readonly List<ZoneTileVisual> _tileVisuals = new List<ZoneTileVisual>();
        private ZoneTileVisual _draggingTile;
        private Action<MouseEventArgs> _activeTileMove;
        private Action<MouseButtonEventArgs> _activeTileUp;
        private Action _activeTileLost;
        private DispatcherTimer _escTimer;
        private Action _escCancelAction;

        private bool _draggingZone = false;
        private bool _resizingZone = false;
        private Point _dragStartDip;
        private double _dragStartL;
        private double _dragStartT;
        private double _resizeStartW;
        private double _resizeStartH;
        private double _dragDpiX = 1.0;
        private double _dragDpiY = 1.0;
        private IntPtr _hwnd = IntPtr.Zero;
        private IntPtr _boundDesktopHost = IntPtr.Zero;
        private bool? _lastAppliedLight = null;
        private double _lastAppliedRadius = -1.0;
        private bool _backdropRefreshPending = false;

        public DesktopZoneData Data { get { return _data; } }

        public DesktopZoneWindow(AppConfig cfg, DesktopZoneData data, DesktopZoneManager manager)
        {
            _cfg = cfg;
            _data = data;
            _manager = manager;

            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = false;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            AllowDrop = !Native.IsElevatedOverDesktop();
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            Grid outer = new Grid();
            _glass = new FrostedGlassHost();
            _glass.UseLiquidLensMode = true;
            _glass.InnerPadding = new Thickness(0);

            Grid rootGrid = new Grid();
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(34) });
            rootGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header Bar (drag zone + double-click rename + quick actions)
            _headerGrid = new Grid
            {
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                Cursor = Cursors.SizeAll
            };
            _headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _headerGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            StackPanel titleWrap = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(12, 0, 6, 0)
            };

            _titleText = new TextBlock
            {
                Text = _data.Name,
                FontSize = 12.2,
                FontWeight = FontWeights.SemiBold,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 220,
                ToolTip = "双击重命名分区 · 按住拖动分区位置"
            };
            titleWrap.Children.Add(_titleText);

            _titleEdit = new TextBox
            {
                Text = _data.Name,
                FontSize = 12,
                Padding = new Thickness(5, 1, 5, 1),
                MinWidth = 100,
                MaxWidth = 200,
                VerticalAlignment = VerticalAlignment.Center,
                BorderThickness = new Thickness(1),
                BorderBrush = new SolidColorBrush(Color.FromArgb(140, 100, 196, 255)),
                Visibility = Visibility.Collapsed
            };
            _titleEdit.KeyDown += delegate (object s, KeyEventArgs ke)
            {
                if (ke.Key == Key.Enter) { CommitRename(); ke.Handled = true; }
                else if (ke.Key == Key.Escape) { CancelRename(); ke.Handled = true; }
            };
            _titleEdit.LostFocus += delegate { CommitRename(); };
            titleWrap.Children.Add(_titleEdit);

            _countBadge = new TextBlock
            {
                Text = "",
                FontSize = 10.2,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(7, 1, 0, 0)
            };
            titleWrap.Children.Add(_countBadge);
            Grid.SetColumn(titleWrap, 0);
            _headerGrid.Children.Add(titleWrap);

            _headerBtns = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                Opacity = 0.55
            };
            _headerBtns.Children.Add(MakeHeaderBtn("＋", "框选新建另一个桌面分区", delegate { _manager.StartInteractiveDrawMode(); }));
            Border collapseBtn = MakeHeaderBtn("⏷", "收起 / 展开此分区", delegate { ToggleCollapse(); });
            _collapseGlyph = (TextBlock)collapseBtn.Child;
            _headerBtns.Children.Add(collapseBtn);
            _headerBtns.Children.Add(MakeHeaderBtn("✕", "删除此分区（区内置文件自动退回桌面）", delegate { RequestDeleteZone(); }));
            Grid.SetColumn(_headerBtns, 1);
            _headerGrid.Children.Add(_headerBtns);

            Border headerLine = new Border
            {
                Height = 1,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(10, 0, 10, 0),
                Background = new SolidColorBrush(Color.FromArgb(30, 255, 255, 255)),
                IsHitTestVisible = false
            };
            Grid.SetColumnSpan(headerLine, 2);
            _headerGrid.Children.Add(headerLine);

            _headerGrid.MouseLeftButtonDown += OnHeaderMouseDown;
            _headerGrid.MouseMove += OnHeaderMouseMove;
            _headerGrid.MouseLeftButtonUp += OnHeaderMouseUp;
            _headerGrid.LostMouseCapture += delegate
            {
                if (_draggingZone)
                {
                    _draggingZone = false;
                    _glass.EndFastMove(Left, Top);
                    if (_manager != null) _manager.HideSnapGuides();
                }
            };

            Grid.SetRow(_headerGrid, 0);
            rootGrid.Children.Add(_headerGrid);

            // Body: WrapPanel inside ScrollViewer (1/255 alpha hit-test surface ensures Win11 DWM layered-window OLE Drop never falls through!)
            Grid bodyHost = new Grid
            {
                ClipToBounds = true,
                AllowDrop = true,
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0))
            };

            _wrap = new WrapPanel
            {
                Margin = new Thickness(8, 6, 8, 10),
                Orientation = Orientation.Horizontal,
                AllowDrop = true,
                Background = Brushes.Transparent
            };
            _wrap.MouseMove += delegate (object s, MouseEventArgs e) { if (_activeTileMove != null) _activeTileMove(e); };
            _wrap.MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e) { if (_activeTileUp != null) _activeTileUp(e); };
            _wrap.LostMouseCapture += delegate { if (_activeTileLost != null) _activeTileLost(); };

            _scroll = new ScrollViewer
            {
                Content = _wrap,
                AllowDrop = true,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                Background = Brushes.Transparent,
                Focusable = false
            };
            ModernUi.ApplySlimScrollBar(_scroll);
            bodyHost.Children.Add(_scroll);

            _emptyHint = new TextBlock
            {
                Text = "将桌面软件或文件直接拖入\n（自动移入此区 · 单击打开 · 拖出可还原桌面）",
                FontSize = 11.2,
                TextAlignment = TextAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false,
                Margin = new Thickness(12)
            };
            bodyHost.Children.Add(_emptyHint);

            _resizeGrip = new Border
            {
                Width = 18,
                Height = 18,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Bottom,
                Background = Brushes.Transparent,
                Cursor = Cursors.SizeNWSE,
                ToolTip = "拖动调整分区大小",
                Child = new TextBlock
                {
                    Text = "◢",
                    FontSize = 9,
                    Foreground = new SolidColorBrush(Color.FromArgb(95, 220, 236, 255)),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 4, 2)
                }
            };
            _resizeGrip.MouseLeftButtonDown += OnResizeStart;
            _resizeGrip.MouseMove += OnResizeMove;
            _resizeGrip.MouseLeftButtonUp += OnResizeEnd;
            _resizeGrip.LostMouseCapture += delegate
            {
                if (_resizingZone)
                {
                    _resizingZone = false;
                    _glass.EndFastMove(Left, Top);
                    if (_manager != null) _manager.HideSnapGuides();
                }
            };
            bodyHost.Children.Add(_resizeGrip);

            Grid.SetRow(bodyHost, 1);
            rootGrid.Children.Add(bodyHost);

            _glass.Child = rootGrid;
            outer.Children.Add(_glass);

            _dropGlowRim = new Border
            {
                Margin = new Thickness(FrostedGlassHost.ShadowPad),
                CornerRadius = new CornerRadius(18),
                BorderThickness = new Thickness(2.0),
                BorderBrush = new SolidColorBrush(Color.FromArgb(230, 96, 212, 255)),
                Background = new SolidColorBrush(Color.FromArgb(28, 86, 198, 255)),
                IsHitTestVisible = false,
                Visibility = Visibility.Collapsed
            };
            outer.Children.Add(_dropGlowRim);

            Content = outer;

            MouseEnter += delegate { _headerBtns.Opacity = 0.96; };
            MouseLeave += delegate { _headerBtns.Opacity = 0.55; };
            MouseRightButtonUp += OnZoneRightClick;
            PreviewDragEnter += OnZoneDragEnter;
            PreviewDragOver += OnZoneDragOver;
            PreviewDragLeave += OnZoneDragLeave;
            PreviewDrop += OnZoneDrop;

            SourceInitialized += OnSourceInit;
            Loaded += delegate
            {
                EnsureDesktopOwnerBinding();
                _glass.UpdateClipGeometry();
                _glass.UpdateBackdropPosition(Left, Top);
            };

            ReconcileBackingFolder(false);
            ApplyBoundsFromData();
            ApplyVisualStyle();
            RebuildItems();
        }

        private void OnSourceInit(object sender, EventArgs e)
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            int ex = Native.GetWindowLong(_hwnd, Native.GWL_EXSTYLE);
            Native.SetWindowLong(_hwnd, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW);
            HwndSource src = HwndSource.FromHwnd(_hwnd);
            if (src != null) src.AddHook(WndProc);
            Native.EnableWindowFileDrop(_hwnd, this);
            EnsureDesktopOwnerBinding();
        }

        private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            // Never allow Win+D / Win+M / Show Desktop to minimize a Desktop Zone!
            if (msg == Native.WM_SYSCOMMAND && ((wParam.ToInt64() & 0xFFF0) == Native.SC_MINIMIZE))
            {
                handled = true;
                return IntPtr.Zero;
            }
            // Win11 UIPI fallback: accept WM_DROPFILES even if FrostBar is launched elevated while Explorer is Medium IL!
            if (msg == Native.WM_DROPFILES)
            {
                string[] dropped = Native.ExtractDropFiles(wParam);
                if (dropped != null && dropped.Length > 0)
                {
                    Dispatcher.BeginInvoke(new Action(delegate { MoveItemsIntoZone(dropped, -1); }));
                }
                handled = true;
                return IntPtr.Zero;
            }
            return IntPtr.Zero;
        }

        /// <summary>
        /// Binds this Liquid Glass Zone's Win32 owner (GWLP_HWNDPARENT) directly to Windows'
        /// Desktop Shell host (the WorkerW or Progman that owns SHELLDLL_DefView).
        /// Because Win32k always keeps an owned window strictly above its owner:
        ///   1) It NEVER sinks behind Progman / WorkerW / Wallpaper Engine;
        ///   2) Clicking "Show Desktop" or pressing Win+D raises WorkerW AND automatically
        ///      raises all Liquid Glass Zones right along with the Desktop!
        ///   3) Normal app windows cleanly cover it when focused, and it is NEVER linked
        ///      to any third-party application window.
        /// </summary>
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
            EnsureDesktopOwnerBinding();
            if (_hwnd != IntPtr.Zero)
            {
                // Keep non-topmost right above our desktop owner (Progman / WorkerW)
                Native.SetWindowPos(_hwnd, Native.HWND_NOTOPMOST, 0, 0, 0, 0,
                    Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
            }
            _glass.UpdateBackdropPosition(Left, Top);
        }

        public void SendToDesktopBottom()
        {
            EnsureDesktopOwnerBinding();
            if (_hwnd == IntPtr.Zero || !IsVisible) return;
            try
            {
                // Since GWLP_HWNDPARENT is bound to desktopHost, HWND_BOTTOM places this zone
                // strictly BELOW all normal application windows while Win32k guarantees it
                // stays strictly ABOVE desktopHost & Wallpaper Engine!
                if (_boundDesktopHost != IntPtr.Zero)
                {
                    Native.SetWindowPos(_hwnd, Native.HWND_BOTTOM, 0, 0, 0, 0,
                        Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
                }
            }
            catch { }
        }

        /// <summary>
        /// Keeps _data.Items in sync with the zone's real backing folder:
        /// - If an item was safely returned to Desktop when FrostBar exited, automatically
        ///   re-packs it back into this zone's backing folder in its exact original order!
        /// - Removes items that were deleted externally, and picks up any item placed directly in the folder.
        /// </summary>
        public void ReconcileBackingFolder(bool saveIfChanged = true)
        {
            bool changed = false;
            string dir = DesktopZoneFileOps.GetZoneDir(_data.Id);
            string userDesktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

            for (int i = 0; i < _data.Items.Count; i++)
            {
                string p = _data.Items[i];
                if (string.IsNullOrEmpty(p))
                {
                    _data.Items.RemoveAt(i);
                    i--;
                    changed = true;
                    continue;
                }

                bool exists = File.Exists(p) || Directory.Exists(p);
                if (exists)
                {
                    // Remembered Desktop item from previous exit -> re-pack back into this zone!
                    if (!DesktopZoneFileOps.IsInsideDirectory(p, dir) && DesktopZoneFileOps.IsOnUserDesktop(p))
                    {
                        string moved = DesktopZoneFileOps.MoveEntryIntoDir(p, DesktopZoneFileOps.EnsureZoneDir(_data.Id));
                        if (!string.IsNullOrEmpty(moved))
                        {
                            _data.Items[i] = moved;
                            changed = true;
                        }
                    }
                    continue;
                }

                // Missing at recorded path -> check same filename inside zone folder or on User Desktop
                string name = Path.GetFileName(p.TrimEnd('\\', '/'));
                string found = null;
                if (!string.IsNullOrEmpty(name))
                {
                    string inZone = Path.Combine(dir, name);
                    if (File.Exists(inZone) || Directory.Exists(inZone))
                    {
                        found = inZone;
                    }
                    else if (!string.IsNullOrEmpty(userDesktop))
                    {
                        string onDesk = Path.Combine(userDesktop, name);
                        if (File.Exists(onDesk) || Directory.Exists(onDesk))
                        {
                            found = DesktopZoneFileOps.MoveEntryIntoDir(onDesk, DesktopZoneFileOps.EnsureZoneDir(_data.Id));
                        }
                    }
                }

                if (!string.IsNullOrEmpty(found))
                {
                    _data.Items[i] = found;
                    changed = true;
                }
                else
                {
                    _data.Items.RemoveAt(i);
                    i--;
                    changed = true;
                }
            }

            if (Directory.Exists(dir))
            {
                try
                {
                    string[] entries = Directory.GetFileSystemEntries(dir);
                    for (int i = 0; i < entries.Length; i++)
                    {
                        if (!AppConfig.ContainsPath(_data.Items, entries[i]))
                        {
                            _data.Items.Add(entries[i]);
                            changed = true;
                        }
                    }
                }
                catch { }
            }

            if (changed && saveIfChanged && _manager != null) _manager.SaveZones();
        }

        /// <summary>
        /// Safely returns all files inside this zone back onto the Windows Desktop when FrostBar
        /// exits or Desktop Zones are turned off — while updating _data.Items to their Desktop paths
        /// so the exact zone layout and item order are automatically restored next time FrostBar starts!
        /// </summary>
        public void SuspendToDesktopPreservingLayout()
        {
            string zoneDir = DesktopZoneFileOps.GetZoneDir(_data.Id);
            for (int i = 0; i < _data.Items.Count; i++)
            {
                string p = _data.Items[i];
                if (string.IsNullOrEmpty(p)) continue;
                if (DesktopZoneFileOps.IsInsideDirectory(p, zoneDir) && (File.Exists(p) || Directory.Exists(p)))
                {
                    string movedBack = DesktopZoneFileOps.MoveBackToDesktop(p);
                    if (!string.IsNullOrEmpty(movedBack))
                        _data.Items[i] = movedBack;
                }
            }

            // Sweep any remaining untracked files inside the zone directory back to Desktop as well
            if (Directory.Exists(zoneDir))
            {
                try
                {
                    string[] rem = Directory.GetFileSystemEntries(zoneDir);
                    for (int i = 0; i < rem.Length; i++)
                    {
                        string movedBack = DesktopZoneFileOps.MoveBackToDesktop(rem[i]);
                        if (!string.IsNullOrEmpty(movedBack) && !AppConfig.ContainsPath(_data.Items, movedBack))
                            _data.Items.Add(movedBack);
                    }
                }
                catch { }
            }

            DesktopZoneFileOps.CleanupEmptyZoneDir(_data.Id);
        }

        private Border MakeHeaderBtn(string glyph, string tip, Action onClick)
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
            b.MouseEnter += delegate { b.Background = new SolidColorBrush(Color.FromArgb(46, 255, 255, 255)); };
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
            bool light = _cfg.IsLightTheme;
            double r = Math.Max(14, Math.Min(24, _cfg.CornerRadius));
            bool lightChanged = (_lastAppliedLight == null || _lastAppliedLight.Value != light);
            bool radiusChanged = Math.Abs(r - _lastAppliedRadius) > 0.1;

            _glass.ApplyAppearance(_cfg, r, 1.0);
            if (radiusChanged)
            {
                _dropGlowRim.CornerRadius = new CornerRadius(r);
                _lastAppliedRadius = r;
            }

            if (lightChanged)
            {
                Brush fg = light ? new SolidColorBrush(Color.FromArgb(242, 22, 28, 38)) : new SolidColorBrush(Color.FromArgb(245, 244, 248, 255));
                Brush sub = light ? new SolidColorBrush(Color.FromArgb(165, 58, 70, 86)) : new SolidColorBrush(Color.FromArgb(172, 204, 218, 236));
                Brush tileFg = light ? new SolidColorBrush(Color.FromArgb(238, 22, 28, 38)) : new SolidColorBrush(Color.FromArgb(242, 242, 247, 255));
                fg.Freeze();
                sub.Freeze();
                tileFg.Freeze();

                _titleText.Foreground = fg;
                _countBadge.Foreground = sub;
                _emptyHint.Foreground = sub;
                _titleEdit.Foreground = fg;
                _titleEdit.CaretBrush = fg;
                _titleEdit.Background = light
                    ? new SolidColorBrush(Color.FromArgb(220, 255, 255, 255))
                    : new SolidColorBrush(Color.FromArgb(62, 20, 28, 42));

                for (int i = 0; i < _headerBtns.Children.Count; i++)
                {
                    Border b = _headerBtns.Children[i] as Border;
                    if (b != null && b.Child is TextBlock)
                        ((TextBlock)b.Child).Foreground = fg;
                }

                // Update existing tile label colors in-place (ZERO WrapPanel rebuilds during theme/color tweaks!)
                for (int i = 0; i < _tileVisuals.Count; i++)
                {
                    if (_tileVisuals[i].Label != null)
                        _tileVisuals[i].Label.Foreground = tileFg;
                }

                _lastAppliedLight = light;
            }

            if (IsVisible)
            {
                if (radiusChanged) _glass.UpdateClipGeometry();
                if ((lightChanged || radiusChanged) && !_backdropRefreshPending)
                {
                    _backdropRefreshPending = true;
                    Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
                    {
                        _backdropRefreshPending = false;
                        if (IsVisible) _glass.UpdateBackdropPosition(Left, Top);
                    }));
                }
            }
        }

        private void ApplyBoundsFromData()
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double outerW = Math.Max(176.0, _data.Width) + FrostedGlassHost.ShadowPad * 2.0;
            double outerH = _data.Collapsed
                ? CollapsedOuterHeight
                : (Math.Max(128.0, _data.Height) + FrostedGlassHost.ShadowPad * 2.0);

            Width = Math.Min(scrW, outerW);
            Height = Math.Min(scrH, outerH);
            Left = Math.Round(Math.Max(-FrostedGlassHost.ShadowPad, Math.Min(scrW - Width + FrostedGlassHost.ShadowPad, _data.Left - FrostedGlassHost.ShadowPad)));
            Top = Math.Round(Math.Max(-FrostedGlassHost.ShadowPad, Math.Min(scrH - Height + FrostedGlassHost.ShadowPad, _data.Top - FrostedGlassHost.ShadowPad)));
            _scroll.Visibility = _data.Collapsed ? Visibility.Collapsed : Visibility.Visible;
            _resizeGrip.Visibility = _data.Collapsed ? Visibility.Collapsed : Visibility.Visible;
            _collapseGlyph.Text = _data.Collapsed ? "⏶" : "⏷";
            UpdateEmptyHintVisibility();
        }

        private void UpdateEmptyHintVisibility()
        {
            _emptyHint.Visibility = (!_data.Collapsed && _data.Items.Count == 0) ? Visibility.Visible : Visibility.Collapsed;
            _countBadge.Text = _data.Items.Count > 0 ? string.Format("{0} 项", _data.Items.Count) : "";
        }

        public void BeginInlineRename()
        {
            _titleEdit.Text = _data.Name;
            _titleText.Visibility = Visibility.Collapsed;
            _titleEdit.Visibility = Visibility.Visible;
            Activate();
            _titleEdit.Focus();
            _titleEdit.SelectAll();
        }

        private void CommitRename()
        {
            if (_titleEdit.Visibility != Visibility.Visible) return;
            string next = (_titleEdit.Text ?? "").Trim();
            if (!string.IsNullOrEmpty(next))
            {
                _data.Name = next;
                _titleText.Text = next;
                _manager.SaveZones();
            }
            _titleEdit.Visibility = Visibility.Collapsed;
            _titleText.Visibility = Visibility.Visible;
        }

        private void CancelRename()
        {
            _titleEdit.Visibility = Visibility.Collapsed;
            _titleText.Visibility = Visibility.Visible;
        }

        private void ToggleCollapse()
        {
            _data.Collapsed = !_data.Collapsed;
            ApplyBoundsFromData();
            _manager.SaveZones();
            _glass.UpdateClipGeometry();
            _glass.UpdateBackdropPosition(Left, Top);
        }

        private void RequestDeleteZone()
        {
            _manager.DeleteZone(this);
        }

        /// <summary>
        /// Moves external files/folders/shortcuts physically into this zone's backing folder
        /// so they disappear from their original Desktop location (true move, never copy!).
        /// </summary>
        public void MoveItemsIntoZone(IEnumerable<string> paths, int insertIndex = -1)
        {
            string zoneDir = DesktopZoneFileOps.EnsureZoneDir(_data.Id);
            bool changed = false;
            int idx = insertIndex;

            foreach (string raw in paths)
            {
                if (string.IsNullOrEmpty(raw)) continue;
                if (!File.Exists(raw) && !Directory.Exists(raw)) continue;

                // Physically move into DesktopZones\<zoneId>\ (no-op if already in this zone's folder)
                string movedPath = DesktopZoneFileOps.MoveEntryIntoDir(raw, zoneDir);
                if (string.IsNullOrEmpty(movedPath)) continue;

                int existing = FindItemIndex(movedPath);
                if (existing >= 0)
                {
                    if (idx >= 0 && idx != existing)
                    {
                        _data.Items.RemoveAt(existing);
                        int adj = idx > existing ? idx - 1 : idx;
                        adj = Math.Max(0, Math.Min(_data.Items.Count, adj));
                        _data.Items.Insert(adj, movedPath);
                        idx = adj + 1;
                        changed = true;
                    }
                    continue;
                }

                if (idx >= 0 && idx <= _data.Items.Count)
                {
                    _data.Items.Insert(idx, movedPath);
                    idx++;
                }
                else
                {
                    _data.Items.Add(movedPath);
                }
                changed = true;
            }

            if (changed)
            {
                if (_data.Collapsed)
                {
                    _data.Collapsed = false;
                    ApplyBoundsFromData();
                }
                RebuildItems();
                _manager.SaveZones();
            }
        }

        public bool RemoveItemReference(string path)
        {
            int idx = FindItemIndex(path);
            if (idx < 0) return false;
            _data.Items.RemoveAt(idx);
            RebuildItems();
            _manager.SaveZones();
            return true;
        }

        public void MoveItemBackToDesktop(string path)
        {
            string zoneDir = DesktopZoneFileOps.GetZoneDir(_data.Id);
            if (DesktopZoneFileOps.IsInsideDirectory(path, zoneDir))
                DesktopZoneFileOps.MoveBackToDesktop(path);
            RemoveItemReference(path);
        }

        public void RestoreAllFilesToDesktop()
        {
            string zoneDir = DesktopZoneFileOps.GetZoneDir(_data.Id);
            for (int i = _data.Items.Count - 1; i >= 0; i--)
            {
                string p = _data.Items[i];
                if (DesktopZoneFileOps.IsInsideDirectory(p, zoneDir))
                    DesktopZoneFileOps.MoveBackToDesktop(p);
            }
            if (Directory.Exists(zoneDir))
            {
                try
                {
                    string[] rem = Directory.GetFileSystemEntries(zoneDir);
                    for (int i = 0; i < rem.Length; i++)
                        DesktopZoneFileOps.MoveBackToDesktop(rem[i]);
                }
                catch { }
            }
            DesktopZoneFileOps.CleanupEmptyZoneDir(_data.Id);
        }

        private int FindItemIndex(string path)
        {
            for (int i = 0; i < _data.Items.Count; i++)
                if (string.Equals(_data.Items[i], path, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        private Point TileLayoutPos(ZoneTileVisual tv)
        {
            try
            {
                Point p = tv.Root.TranslatePoint(new Point(0, 0), _wrap);
                return new Point(p.X - tv.Translate.X, p.Y - tv.Translate.Y);
            }
            catch { return new Point(0, 0); }
        }

        private void FlipTile(ZoneTileVisual tv, double dx, double dy)
        {
            if (Math.Abs(dx) < 0.5 && Math.Abs(dy) < 0.5) return;
            tv.Translate.BeginAnimation(TranslateTransform.XProperty, null);
            tv.Translate.BeginAnimation(TranslateTransform.YProperty, null);
            tv.Translate.X = dx;
            tv.Translate.Y = dy;
            TimeSpan dur = TimeSpan.FromMilliseconds(185);
            CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
            tv.Translate.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(dx, 0.0, dur) { EasingFunction = ease });
            tv.Translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(dy, 0.0, dur) { EasingFunction = ease });
        }

        private void StartEscWatcher(Action onEsc)
        {
            StopEscWatcher();
            _escCancelAction = onEsc;
            _escTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            _escTimer.Tick += delegate
            {
                if ((Native.GetAsyncKeyState(0x1B /* VK_ESCAPE */) & 0x8000) != 0)
                {
                    Action cb = _escCancelAction;
                    StopEscWatcher();
                    if (cb != null) cb();
                }
            };
            _escTimer.Start();
        }

        private void StopEscWatcher()
        {
            if (_escTimer != null) { _escTimer.Stop(); _escTimer = null; }
            _escCancelAction = null;
        }

        private void SaveOrderFromVisuals()
        {
            List<string> next = new List<string>();
            for (int i = 0; i < _tileVisuals.Count; i++)
            {
                string p = _tileVisuals[i].FullPath;
                if (!AppConfig.ContainsPath(next, p)) next.Add(p);
            }
            _data.Items = next;
            _manager.SaveZones();
        }

        public void RebuildItems()
        {
            StopEscWatcher();
            _draggingTile = null;
            _activeTileMove = null;
            _activeTileUp = null;
            _activeTileLost = null;
            _tileVisuals.Clear();
            _wrap.Children.Clear();

            bool light = _cfg.IsLightTheme;
            Brush fg = light ? new SolidColorBrush(Color.FromArgb(238, 22, 28, 38)) : new SolidColorBrush(Color.FromArgb(242, 242, 247, 255));
            Brush hoverBg = light ? new SolidColorBrush(Color.FromArgb(30, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(38, 255, 255, 255));
            Brush hoverBorder = light ? new SolidColorBrush(Color.FromArgb(48, 0, 0, 0)) : new SolidColorBrush(Color.FromArgb(72, 255, 255, 255));
            hoverBg.Freeze();
            hoverBorder.Freeze();

            for (int i = 0; i < _data.Items.Count; i++)
                _wrap.Children.Add(BuildItemTile(_data.Items[i], fg, hoverBg, hoverBorder));

            UpdateEmptyHintVisibility();
        }

        private UIElement BuildItemTile(string itemPath, Brush fg, Brush hoverBg, Brush hoverBorder)
        {
            bool isDir = Directory.Exists(itemPath);
            string displayName = isDir
                ? Path.GetFileName(itemPath.TrimEnd('\\', '/'))
                : ((itemPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) || itemPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    ? Path.GetFileNameWithoutExtension(itemPath)
                    : Path.GetFileName(itemPath));
            if (string.IsNullOrEmpty(displayName)) displayName = itemPath;

            ScaleTransform tileScale = new ScaleTransform(1.0, 1.0);
            TranslateTransform tileShift = new TranslateTransform(0.0, 0.0);
            TransformGroup tileTg = new TransformGroup();
            tileTg.Children.Add(tileScale);
            tileTg.Children.Add(tileShift);

            Border tile = new Border
            {
                Width = 86,
                Height = 98,
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(5, 8, 5, 5),
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                Cursor = Cursors.Hand,
                RenderTransformOrigin = new Point(0.5, 0.5),
                RenderTransform = tileTg,
                ToolTip = displayName + "\n单击打开 · 按住拖动可排序、跨区移动或拖回桌面"
            };

            StackPanel sp = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Top,
                HorizontalAlignment = HorizontalAlignment.Center
            };

            Image ico = new Image
            {
                Width = 42,
                Height = 42,
                Source = HighResIconCache.GetIcon("dz:" + itemPath, itemPath, IntPtr.Zero, true),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            RenderOptions.SetBitmapScalingMode(ico, BitmapScalingMode.HighQuality);

            ScaleTransform iconScale = new ScaleTransform(1.0, 1.0);
            TranslateTransform iconLift = new TranslateTransform(0.0, 0.0);
            TransformGroup icoTg = new TransformGroup();
            icoTg.Children.Add(iconScale);
            icoTg.Children.Add(iconLift);
            ico.RenderTransformOrigin = new Point(0.5, 0.5);
            ico.RenderTransform = icoTg;
            sp.Children.Add(ico);

            TextBlock lbl = new TextBlock
            {
                Text = displayName,
                Width = 74,
                FontSize = 11.0,
                LineHeight = 14.5,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                Foreground = fg,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 30.0,
                Margin = new Thickness(0, 5, 0, 0)
            };
            sp.Children.Add(lbl);
            tile.Child = sp;

            ZoneTileVisual ztv = new ZoneTileVisual { FullPath = itemPath, Root = tile, Label = lbl, Scale = tileScale, Translate = tileShift };
            _tileVisuals.Add(ztv);

            // Identical DesktopStackPopup hover lift (1.12x + -2.5px)
            bool pressed = false;
            bool dragging = false;
            Point pressGridPt = new Point();
            Point dragBaseLayout = new Point();
            Point dragOffsetInTile = new Point();
            List<ZoneTileVisual> origOrder = null;
            DispatcherTimer holdTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };

            Action resetDragVisualImmediate = delegate
            {
                dragging = false;
                pressed = false;
                StopEscWatcher();
                tileShift.BeginAnimation(TranslateTransform.XProperty, null);
                tileShift.BeginAnimation(TranslateTransform.YProperty, null);
                tileScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
                tileScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
                tileShift.X = 0; tileShift.Y = 0;
                tileScale.ScaleX = 1.0; tileScale.ScaleY = 1.0;
                tile.Effect = null;
                Panel.SetZIndex(tile, 0);
                tile.Background = Brushes.Transparent;
                tile.BorderBrush = Brushes.Transparent;
                if (_draggingTile == ztv) _draggingTile = null;
            };

            Action beginDrag = delegate
            {
                if (dragging || !pressed || _draggingTile != null) return;
                dragging = true;
                _draggingTile = ztv;
                holdTimer.Stop();
                origOrder = new List<ZoneTileVisual>(_tileVisuals);
                dragBaseLayout = TileLayoutPos(ztv);
                dragOffsetInTile = new Point(pressGridPt.X - dragBaseLayout.X, pressGridPt.Y - dragBaseLayout.Y);
                Panel.SetZIndex(tile, 200);
                tile.Effect = DragTileShadow;
                tile.Background = hoverBg;
                tile.BorderBrush = hoverBorder;
                TimeSpan liftDur = TimeSpan.FromMilliseconds(120);
                CubicEase easeOut = new CubicEase { EasingMode = EasingMode.EaseOut };
                tileScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.08, liftDur) { EasingFunction = easeOut });
                tileScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.08, liftDur) { EasingFunction = easeOut });

                StartEscWatcher(delegate
                {
                    if (!dragging) return;
                    dragging = false;
                    pressed = false;
                    _activeTileMove = null; _activeTileUp = null; _activeTileLost = null;
                    _wrap.ReleaseMouseCapture();
                    if (origOrder != null)
                    {
                        Dictionary<ZoneTileVisual, Point> oldPos = new Dictionary<ZoneTileVisual, Point>();
                        for (int i = 0; i < _tileVisuals.Count; i++) oldPos[_tileVisuals[i]] = TileLayoutPos(_tileVisuals[i]);
                        Point curVisual = new Point(dragBaseLayout.X + tileShift.X, dragBaseLayout.Y + tileShift.Y);
                        _wrap.Children.Clear();
                        _tileVisuals.Clear();
                        _tileVisuals.AddRange(origOrder);
                        for (int i = 0; i < _tileVisuals.Count; i++) _wrap.Children.Add(_tileVisuals[i].Root);
                        _wrap.UpdateLayout();
                        for (int i = 0; i < _tileVisuals.Count; i++)
                        {
                            ZoneTileVisual other = _tileVisuals[i];
                            Point np = TileLayoutPos(other);
                            if (other == ztv)
                            {
                                tileShift.BeginAnimation(TranslateTransform.XProperty, null);
                                tileShift.BeginAnimation(TranslateTransform.YProperty, null);
                                tileShift.X = curVisual.X - np.X;
                                tileShift.Y = curVisual.Y - np.Y;
                            }
                            else if (oldPos.ContainsKey(other))
                            {
                                FlipTile(other, oldPos[other].X - np.X, oldPos[other].Y - np.Y);
                            }
                        }
                    }
                    TimeSpan dropDur = TimeSpan.FromMilliseconds(175);
                    CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                    DoubleAnimation settle = new DoubleAnimation(0.0, dropDur) { EasingFunction = ease };
                    settle.Completed += delegate
                    {
                        tile.Effect = null;
                        Panel.SetZIndex(tile, 0);
                        tile.Background = Brushes.Transparent;
                        tile.BorderBrush = Brushes.Transparent;
                        if (_draggingTile == ztv) _draggingTile = null;
                    };
                    tileShift.BeginAnimation(TranslateTransform.XProperty, settle);
                    tileShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, dropDur) { EasingFunction = ease });
                    tileScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dropDur) { EasingFunction = ease });
                    tileScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dropDur) { EasingFunction = ease });
                });
            };

            holdTimer.Tick += delegate
            {
                holdTimer.Stop();
                if (pressed && !dragging) beginDrag();
            };

            tile.MouseEnter += delegate
            {
                if (_draggingTile != null) return;
                tile.Background = hoverBg;
                tile.BorderBrush = hoverBorder;
                DoubleAnimation sAnim = new DoubleAnimation(1.12, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                DoubleAnimation yAnim = new DoubleAnimation(-2.5, TimeSpan.FromMilliseconds(120)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim);
                iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim);
                iconLift.BeginAnimation(TranslateTransform.YProperty, yAnim);
            };
            tile.MouseLeave += delegate
            {
                if (dragging) return;
                tile.Background = Brushes.Transparent;
                tile.BorderBrush = Brushes.Transparent;
                DoubleAnimation sAnim = new DoubleAnimation(1.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                DoubleAnimation yAnim = new DoubleAnimation(0.0, TimeSpan.FromMilliseconds(140)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
                iconScale.BeginAnimation(ScaleTransform.ScaleXProperty, sAnim);
                iconScale.BeginAnimation(ScaleTransform.ScaleYProperty, sAnim);
                iconLift.BeginAnimation(TranslateTransform.YProperty, yAnim);
            };

            Action<MouseEventArgs> onMove = delegate (MouseEventArgs e)
            {
                if (!pressed) return;
                Point cur = e.GetPosition(_wrap);
                if (!dragging)
                {
                    if ((cur - pressGridPt).Length >= 6.0) beginDrag();
                    else return;
                }
                if (!dragging) return;

                // Dragging outside this zone window seamlessly switches to Windows native MOVE DragDrop
                // (drop onto another zone -> moves to that zone; drop onto Desktop/Explorer -> moves back!)
                Point winPt = e.GetPosition(this);
                if (winPt.X < -10 || winPt.Y < -10 || winPt.X > ActualWidth + 10 || winPt.Y > ActualHeight + 10)
                {
                    _activeTileMove = null; _activeTileUp = null; _activeTileLost = null;
                    _wrap.ReleaseMouseCapture();
                    resetDragVisualImmediate();
                    try
                    {
                        DataObject dobj = new DataObject();
                        dobj.SetData(DataFormats.FileDrop, new string[] { itemPath });
                        dobj.SetData(ZoneItemDragFormat, _data.Id + "\n" + itemPath);
                        DragDropEffects dropRes = DragDrop.DoDragDrop(tile, dobj, DragDropEffects.Move);
                        if (dropRes == DragDropEffects.None && Native.IsElevatedOverDesktop() && Native.InProcessDropRouter != null)
                        {
                            Native.POINT ptDrop;
                            Native.GetCursorPos(out ptDrop);
                            double sx, sy;
                            Native.GetDpiScale(this, out sx, out sy);
                            Native.InProcessDropRouter(new Point(ptDrop.X / sx, ptDrop.Y / sy), new string[] { itemPath }, _data.Id);
                        }
                    }
                    catch { }
                    // If Explorer or another Zone moved the file away, immediately sync this zone!
                    if (!File.Exists(itemPath) && !Directory.Exists(itemPath))
                    {
                        RemoveItemReference(itemPath);
                    }
                    return;
                }

                double visLeft = cur.X - dragOffsetInTile.X;
                double visTop = cur.Y - dragOffsetInTile.Y;
                tileShift.BeginAnimation(TranslateTransform.XProperty, null);
                tileShift.BeginAnimation(TranslateTransform.YProperty, null);
                tileShift.X = visLeft - dragBaseLayout.X;
                tileShift.Y = visTop - dragBaseLayout.Y;

                double centerX = visLeft + tile.ActualWidth * 0.5;
                double centerY = visTop + tile.ActualHeight * 0.5;
                int curIdx = _tileVisuals.IndexOf(ztv);
                int targetIdx = curIdx;
                for (int i = 0; i < _tileVisuals.Count; i++)
                {
                    if (i == curIdx) continue;
                    Point op = TileLayoutPos(_tileVisuals[i]);
                    if (centerX >= op.X && centerX <= op.X + _tileVisuals[i].Root.ActualWidth &&
                        centerY >= op.Y && centerY <= op.Y + _tileVisuals[i].Root.ActualHeight)
                    {
                        targetIdx = i;
                        break;
                    }
                }
                if (targetIdx != curIdx && curIdx >= 0)
                {
                    Dictionary<ZoneTileVisual, Point> oldPos = new Dictionary<ZoneTileVisual, Point>();
                    for (int i = 0; i < _tileVisuals.Count; i++) oldPos[_tileVisuals[i]] = TileLayoutPos(_tileVisuals[i]);

                    _tileVisuals.RemoveAt(curIdx);
                    _tileVisuals.Insert(targetIdx, ztv);
                    _wrap.Children.Remove(tile);
                    _wrap.Children.Insert(targetIdx, tile);
                    _wrap.UpdateLayout();

                    dragBaseLayout = TileLayoutPos(ztv);
                    tileShift.X = visLeft - dragBaseLayout.X;
                    tileShift.Y = visTop - dragBaseLayout.Y;

                    for (int i = 0; i < _tileVisuals.Count; i++)
                    {
                        ZoneTileVisual other = _tileVisuals[i];
                        if (other == ztv) continue;
                        Point np = TileLayoutPos(other);
                        if (oldPos.ContainsKey(other))
                            FlipTile(other, oldPos[other].X - np.X, oldPos[other].Y - np.Y);
                    }
                }
            };

            Action<MouseButtonEventArgs> onUp = delegate (MouseButtonEventArgs e)
            {
                holdTimer.Stop();
                _activeTileMove = null; _activeTileUp = null; _activeTileLost = null;
                if (!pressed) return;
                pressed = false;
                _wrap.ReleaseMouseCapture();
                e.Handled = true;

                if (!dragging)
                {
                    // Identical to Desktop Drawer: single click directly opens app/file/folder!
                    Native.OpenUri(itemPath);
                    return;
                }

                dragging = false;
                StopEscWatcher();
                SaveOrderFromVisuals();

                TimeSpan dropDur = TimeSpan.FromMilliseconds(165);
                CubicEase ease = new CubicEase { EasingMode = EasingMode.EaseOut };
                DoubleAnimation settle = new DoubleAnimation(0.0, dropDur) { EasingFunction = ease };
                settle.Completed += delegate
                {
                    tile.Effect = null;
                    Panel.SetZIndex(tile, 0);
                    tile.Background = tile.IsMouseOver ? hoverBg : Brushes.Transparent;
                    tile.BorderBrush = tile.IsMouseOver ? hoverBorder : Brushes.Transparent;
                    if (_draggingTile == ztv) _draggingTile = null;
                };
                tileShift.BeginAnimation(TranslateTransform.XProperty, settle);
                tileShift.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(0.0, dropDur) { EasingFunction = ease });
                tileScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(1.0, dropDur) { EasingFunction = ease });
                tileScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(1.0, dropDur) { EasingFunction = ease });
            };

            Action onLost = delegate
            {
                holdTimer.Stop();
                _activeTileMove = null; _activeTileUp = null; _activeTileLost = null;
                if (dragging) resetDragVisualImmediate();
                else pressed = false;
            };

            tile.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                if (_draggingTile != null) return;
                pressed = true;
                dragging = false;
                pressGridPt = e.GetPosition(_wrap);
                _activeTileMove = onMove;
                _activeTileUp = onUp;
                _activeTileLost = onLost;
                _wrap.CaptureMouse();
                holdTimer.Start();
                e.Handled = true;
            };

            tile.MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                ContextMenu menu = ModernUi.CreateFrostedContextMenu();
                ModernUi.AddMenuItem(menu, "打开", delegate { Native.OpenUri(itemPath); });
                ModernUi.AddMenuItem(menu, "在资源管理器中定位", delegate
                {
                    try { Process.Start("explorer.exe", "/select,\"" + itemPath + "\""); } catch { }
                });
                string pinPath = ShortcutHelper.ResolvePinPath(itemPath);
                if (!string.IsNullOrEmpty(pinPath) && File.Exists(pinPath) &&
                    (pinPath.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || pinPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)))
                {
                    ModernUi.AddMenuItem(menu, "📌 固定到 FrostBar 任务栏", delegate { _manager.PinToDock(pinPath); });
                }
                menu.Items.Add(ModernUi.MakeMenuSeparator());
                ModernUi.AddMenuItem(menu, "↩ 移回桌面", delegate { MoveItemBackToDesktop(itemPath); });
                menu.PlacementTarget = tile;
                menu.IsOpen = true;
            };

            return tile;
        }

        private static bool HasSupportedDropData(IDataObject data)
        {
            if (data == null) return false;
            return data.GetDataPresent(ZoneItemDragFormat)
                || data.GetDataPresent(DataFormats.FileDrop)
                || data.GetDataPresent("FileNameW")
                || data.GetDataPresent("Shell IDList Array");
        }

        private static DragDropEffects PickSupportedDropEffect(DragDropEffects allowed)
        {
            return Native.PickSupportedDropEffect(allowed);
        }

        private void OnZoneDragEnter(object sender, DragEventArgs e)
        {
            if (HasSupportedDropData(e.Data))
            {
                DragDropEffects eff = PickSupportedDropEffect(e.AllowedEffects);
                e.Effects = eff;
                _dropGlowRim.Visibility = (eff != DragDropEffects.None) ? Visibility.Visible : Visibility.Collapsed;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnZoneDragOver(object sender, DragEventArgs e)
        {
            if (HasSupportedDropData(e.Data))
            {
                DragDropEffects eff = PickSupportedDropEffect(e.AllowedEffects);
                e.Effects = eff;
                if (eff != DragDropEffects.None && _dropGlowRim.Visibility != Visibility.Visible)
                    _dropGlowRim.Visibility = Visibility.Visible;
            }
            else
            {
                e.Effects = DragDropEffects.None;
            }
            e.Handled = true;
        }

        private void OnZoneDragLeave(object sender, DragEventArgs e)
        {
            _dropGlowRim.Visibility = Visibility.Collapsed;
        }

        private void OnZoneDrop(object sender, DragEventArgs e)
        {
            _dropGlowRim.Visibility = Visibility.Collapsed;
            e.Handled = true;

            int insertIdx = ComputeInsertIndex(e.GetPosition(_wrap));
            DragDropEffects chosenEff = PickSupportedDropEffect(e.AllowedEffects);

            if (e.Data.GetDataPresent(ZoneItemDragFormat))
            {
                string payload = e.Data.GetData(ZoneItemDragFormat) as string;
                if (!string.IsNullOrEmpty(payload))
                {
                    int nl = payload.IndexOf('\n');
                    if (nl > 0)
                    {
                        string srcZoneId = payload.Substring(0, nl);
                        string itemPath = payload.Substring(nl + 1);
                        if (string.Equals(srcZoneId, _data.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            MoveItemsIntoZone(new string[] { itemPath }, insertIdx);
                        }
                        else
                        {
                            _manager.MoveItemBetweenZones(srcZoneId, _data.Id, itemPath, insertIdx);
                        }
                        e.Effects = chosenEff;
                        return;
                    }
                }
            }

            string[] files = Native.ExtractDroppedFilePaths(e.Data);
            if (files != null && files.Length > 0)
            {
                MoveItemsIntoZone(files, insertIdx);
                e.Effects = chosenEff;
            }
        }

        private int ComputeInsertIndex(Point ptInWrap)
        {
            for (int i = 0; i < _wrap.Children.Count; i++)
            {
                FrameworkElement child = _wrap.Children[i] as FrameworkElement;
                if (child == null) continue;
                try
                {
                    Point topLeft = child.TranslatePoint(new Point(0, 0), _wrap);
                    Rect r = new Rect(topLeft, new Size(child.ActualWidth, child.ActualHeight));
                    if (r.Contains(ptInWrap)) return i;
                }
                catch { }
            }
            return _data.Items.Count;
        }

        private void CacheDragDpi()
        {
            PresentationSource ps = PresentationSource.FromVisual(this);
            _dragDpiX = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M11 : 1.0;
            _dragDpiY = (ps != null && ps.CompositionTarget != null) ? ps.CompositionTarget.TransformToDevice.M22 : 1.0;
        }

        private Point GetFastCursorDip()
        {
            Native.POINT pt;
            Native.GetCursorPos(out pt);
            return new Point(pt.X / _dragDpiX, pt.Y / _dragDpiY);
        }

        public Rect GetVisualRectDip()
        {
            double w = (Width > 0 && !double.IsNaN(Width)) ? Math.Max(40.0, Width - FrostedGlassHost.ShadowPad * 2.0) : Math.Max(176.0, _data.Width);
            double h = (Height > 0 && !double.IsNaN(Height)) ? Math.Max(30.0, Height - FrostedGlassHost.ShadowPad * 2.0) : (_data.Collapsed ? 36.0 : Math.Max(128.0, _data.Height));
            double l = !double.IsNaN(Left) ? (Left + FrostedGlassHost.ShadowPad) : _data.Left;
            double t = !double.IsNaN(Top) ? (Top + FrostedGlassHost.ShadowPad) : _data.Top;
            return new Rect(l, t, w, h);
        }

        private void OnHeaderMouseDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount >= 2)
            {
                e.Handled = true;
                BeginInlineRename();
                return;
            }
            _draggingZone = true;
            _dragStartL = Left;
            _dragStartT = Top;
            CacheDragDpi();
            _dragStartDip = GetFastCursorDip();
            _glass.BeginFastMove();
            _headerGrid.CaptureMouse();
            e.Handled = true;
        }

        private void OnHeaderMouseMove(object sender, MouseEventArgs e)
        {
            if (!_draggingZone) return;
            Point cur = GetFastCursorDip();
            double pad = FrostedGlassHost.ShadowPad;
            double visW = Math.Max(40.0, Width - pad * 2.0);
            double visH = Math.Max(30.0, Height - pad * 2.0);
            double desiredVisL = (_dragStartL + pad) + (cur.X - _dragStartDip.X);
            double desiredVisT = (_dragStartT + pad) + (cur.Y - _dragStartDip.Y);
            Rect desiredVis = new Rect(desiredVisL, desiredVisT, visW, visH);
            Rect prevVis = GetVisualRectDip();

            Rect resolvedVis = (_manager != null)
                ? _manager.ResolveZoneMoveAndShowGuides(this, desiredVis, prevVis)
                : desiredVis;

            double nextL = Math.Round(resolvedVis.Left - pad);
            double nextT = Math.Round(resolvedVis.Top - pad);
            if (nextL != Left || nextT != Top)
            {
                Left = nextL;
                Top = nextT;
                _glass.UpdateBackdropPosition(Left, Top);
            }
        }

        private void OnHeaderMouseUp(object sender, MouseButtonEventArgs e)
        {
            if (!_draggingZone) return;
            _draggingZone = false;
            _headerGrid.ReleaseMouseCapture();
            if (_manager != null) _manager.HideSnapGuides();
            _glass.EndFastMove(Left, Top);
            _data.Left = Left + FrostedGlassHost.ShadowPad;
            _data.Top = Top + FrostedGlassHost.ShadowPad;
            _manager.SaveZones();
            e.Handled = true;
        }

        private void OnResizeStart(object sender, MouseButtonEventArgs e)
        {
            if (_data.Collapsed) return;
            _resizingZone = true;
            _resizeStartW = Width;
            _resizeStartH = Height;
            CacheDragDpi();
            _dragStartDip = GetFastCursorDip();
            _glass.BeginFastMove();
            _resizeGrip.CaptureMouse();
            e.Handled = true;
        }

        private void OnResizeMove(object sender, MouseEventArgs e)
        {
            if (!_resizingZone) return;
            Point cur = GetFastCursorDip();
            double pad = FrostedGlassHost.ShadowPad;
            double visL = Left + pad;
            double visT = Top + pad;
            double desiredVisW = Math.Max(176.0, (_resizeStartW - pad * 2.0) + (cur.X - _dragStartDip.X));
            double desiredVisH = Math.Max(128.0, (_resizeStartH - pad * 2.0) + (cur.Y - _dragStartDip.Y));
            Rect desiredVis = new Rect(visL, visT, desiredVisW, desiredVisH);
            Rect prevVis = GetVisualRectDip();

            Rect resolvedVis = (_manager != null)
                ? _manager.ResolveZoneResizeAndShowGuides(this, desiredVis, prevVis)
                : desiredVis;

            double nw = Math.Round(resolvedVis.Width + pad * 2.0);
            double nh = Math.Round(resolvedVis.Height + pad * 2.0);
            if (nw != Width || nh != Height)
            {
                Width = nw;
                Height = nh;
                _glass.UpdateClipGeometry();
                _glass.UpdateBackdropPosition(Left, Top);
            }
        }

        private void OnResizeEnd(object sender, MouseButtonEventArgs e)
        {
            if (!_resizingZone) return;
            _resizingZone = false;
            _resizeGrip.ReleaseMouseCapture();
            if (_manager != null) _manager.HideSnapGuides();
            _glass.UpdateClipGeometry();
            _glass.EndFastMove(Left, Top);
            _data.Width = Math.Max(176.0, Width - FrostedGlassHost.ShadowPad * 2.0);
            _data.Height = Math.Max(128.0, Height - FrostedGlassHost.ShadowPad * 2.0);
            _manager.SaveZones();
            e.Handled = true;
        }

        private void OnZoneRightClick(object sender, MouseButtonEventArgs e)
        {
            e.Handled = true;
            ContextMenu menu = ModernUi.CreateFrostedContextMenu();
            ModernUi.AddMenuItem(menu, "✏ 重命名此分区", delegate { BeginInlineRename(); });
            ModernUi.AddMenuItem(menu, _data.Collapsed ? "⏶ 展开此分区" : "⏷ 收起为标题条", delegate { ToggleCollapse(); });
            ModernUi.AddMenuItem(menu, "📐 框选新建另一个桌面分区", delegate { _manager.StartInteractiveDrawMode(); });
            ModernUi.AddMenuItem(menu, "📂 打开分区文件夹", delegate
            {
                string dir = DesktopZoneFileOps.EnsureZoneDir(_data.Id);
                Native.OpenUri(dir);
            });
            menu.Items.Add(ModernUi.MakeMenuSeparator());
            ModernUi.AddMenuItem(menu, "🗑 删除此分区（文件自动退回桌面）", delegate { RequestDeleteZone(); });
            menu.PlacementTarget = this;
            menu.IsOpen = true;
        }

        protected override void OnClosed(EventArgs e)
        {
            StopEscWatcher();
            _draggingTile = null;
            _activeTileMove = null;
            _activeTileUp = null;
            _activeTileLost = null;
            _tileVisuals.Clear();
            _wrap.Children.Clear();
            if (_hwnd != IntPtr.Zero)
            {
                HwndSource src = HwndSource.FromHwnd(_hwnd);
                if (src != null) src.RemoveHook(WndProc);
            }
            _hwnd = IntPtr.Zero;
            _boundDesktopHost = IntPtr.Zero;
            base.OnClosed(e);
        }
    }

    /// <summary>
    /// Full-screen interactive Liquid Glass marquee draw overlay triggered on demand
    /// (left-click &amp; drag anywhere on screen, release to instantly spawn a named Liquid Glass Zone).
    /// </summary>
    public class DesktopZoneDrawOverlay : Window
    {
        private readonly Canvas _canvas;
        private readonly Border _selBox;
        private readonly TextBlock _sizeHint;
        private readonly Action<Rect> _onCommitted;
        private bool _drawing = false;
        private Point _startPt;

        public DesktopZoneDrawOverlay(Action<Rect> onCommitted)
        {
            _onCommitted = onCommitted;
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = new SolidColorBrush(Color.FromArgb(26, 8, 16, 28));
            Cursor = Cursors.Cross;
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            _canvas = new Canvas();

            Border banner = new Border
            {
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 8, 16, 8),
                Background = new SolidColorBrush(Color.FromArgb(210, 16, 24, 38)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(120, 108, 206, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "按住鼠标左键在桌面框选一块区域，松开即生成液态玻璃分区（右键或 Esc 取消）",
                    FontSize = 12.5,
                    FontWeight = FontWeights.Medium,
                    Foreground = Brushes.White
                }
            };
            Canvas.SetTop(banner, 26);
            banner.Loaded += delegate
            {
                Canvas.SetLeft(banner, Math.Round((SystemParameters.PrimaryScreenWidth - banner.ActualWidth) * 0.5));
            };
            _canvas.Children.Add(banner);

            _sizeHint = new TextBlock
            {
                Text = "",
                FontSize = 11.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            _selBox = new Border
            {
                CornerRadius = new CornerRadius(18),
                Background = new SolidColorBrush(Color.FromArgb(58, 96, 198, 255)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(235, 130, 224, 255)),
                BorderThickness = new Thickness(2.0),
                Visibility = Visibility.Collapsed,
                Child = _sizeHint
            };
            _canvas.Children.Add(_selBox);

            Content = _canvas;

            MouseLeftButtonDown += OnDown;
            MouseMove += OnMove;
            MouseLeftButtonUp += OnUp;
            MouseRightButtonUp += delegate { Close(); };
            KeyDown += delegate (object s, KeyEventArgs ke) { if (ke.Key == Key.Escape) Close(); };
        }

        private void OnDown(object sender, MouseButtonEventArgs e)
        {
            _drawing = true;
            _startPt = e.GetPosition(_canvas);
            Canvas.SetLeft(_selBox, _startPt.X);
            Canvas.SetTop(_selBox, _startPt.Y);
            _selBox.Width = 0;
            _selBox.Height = 0;
            _selBox.Visibility = Visibility.Visible;
            CaptureMouse();
        }

        private void OnMove(object sender, MouseEventArgs e)
        {
            if (!_drawing) return;
            Point cur = e.GetPosition(_canvas);
            double x = Math.Min(_startPt.X, cur.X);
            double y = Math.Min(_startPt.Y, cur.Y);
            double w = Math.Abs(cur.X - _startPt.X);
            double h = Math.Abs(cur.Y - _startPt.Y);
            Canvas.SetLeft(_selBox, x);
            Canvas.SetTop(_selBox, y);
            _selBox.Width = w;
            _selBox.Height = h;
            _sizeHint.Text = string.Format("{0:0} × {1:0}", w, h);
        }

        private void OnUp(object sender, MouseButtonEventArgs e)
        {
            if (!_drawing) return;
            _drawing = false;
            ReleaseMouseCapture();
            Point cur = e.GetPosition(_canvas);
            double x = Math.Min(_startPt.X, cur.X);
            double y = Math.Min(_startPt.Y, cur.Y);
            double w = Math.Abs(cur.X - _startPt.X);
            double h = Math.Abs(cur.Y - _startPt.Y);
            Close();
            if (w >= 96 && h >= 72 && _onCommitted != null)
            {
                _onCommitted(new Rect(x, y, Math.Max(200, w), Math.Max(150, h)));
            }
        }
    }

    /// <summary>
    /// Passive low-level desktop drag watcher: triggers ONLY when clicking genuine empty
    /// desktop space (verified via SysListView32 LVM_GETSELECTEDCOUNT == 0, never when clicking
    /// a file/folder icon!). Renders a live Liquid Glass preview box and pops a 1-click
    /// "✨ 设为液态玻璃分区" pill right beside the cursor.
    /// </summary>
    public class DesktopMarqueeWatcher : IDisposable
    {
        private readonly Dispatcher _dispatcher;
        private readonly Action<Rect> _onCreateZone;
        private IntPtr _hook = IntPtr.Zero;
        private Native.LowLevelMouseProc _proc;

        private bool _tracking = false;
        private bool _emptyVerified = false;
        private bool _emptyCheckQueued = false;
        private IntPtr _hitListView = IntPtr.Zero;
        private Native.POINT _startPx;
        private Native.POINT _curPx;
        private bool _previewShown = false;

        private Window _previewWin;
        private Window _confirmPill;
        private DispatcherTimer _confirmHideTimer;
        private Rect _pendingRectDip = Rect.Empty;
        public bool Enabled { get; set; }

        public DesktopMarqueeWatcher(Dispatcher dispatcher, Action<Rect> onCreateZone)
        {
            _dispatcher = dispatcher;
            _onCreateZone = onCreateZone;
            Enabled = true;
            _proc = HookCallback;
            try
            {
                using (Process cur = Process.GetCurrentProcess())
                using (ProcessModule mod = cur.MainModule)
                {
                    IntPtr hMod = (mod != null) ? Native.GetModuleHandle(mod.ModuleName) : IntPtr.Zero;
                    _hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _proc, hMod, 0);
                }
            }
            catch { _hook = IntPtr.Zero; }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && Enabled)
            {
                int msg = wParam.ToInt32();
                if (msg == (int)Native.WM_LBUTTONDOWN)
                {
                    Native.MSLLHOOKSTRUCT info = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    bool modHeld = ((Native.GetAsyncKeyState(0x11) & 0x8000) != 0)
                                || ((Native.GetAsyncKeyState(0x10) & 0x8000) != 0)
                                || ((Native.GetAsyncKeyState(0x12) & 0x8000) != 0);
                    IntPtr hitLv;
                    if (!modHeld && Native.IsPointOnDesktopSurface(info.pt, out hitLv))
                    {
                        _tracking = true;
                        _emptyVerified = (hitLv == IntPtr.Zero);
                        _emptyCheckQueued = false;
                        _hitListView = hitLv;
                        _previewShown = false;
                        _startPx = info.pt;
                        _curPx = info.pt;
                        _dispatcher.BeginInvoke(new Action(HideConfirmPill));
                    }
                    else
                    {
                        _tracking = false;
                        _emptyVerified = false;
                        _hitListView = IntPtr.Zero;
                    }
                }
                else if (msg == Native.WM_MOUSEMOVE && _tracking)
                {
                    Native.MSLLHOOKSTRUCT info = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    _curPx = info.pt;
                    int dx = Math.Abs(_curPx.X - _startPx.X);
                    int dy = Math.Abs(_curPx.Y - _startPx.Y);

                    if (!_emptyVerified && !_emptyCheckQueued && (dx >= 10 || dy >= 10))
                    {
                        _emptyCheckQueued = true;
                        IntPtr lv = _hitListView;
                        _dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (!_tracking) return;
                            try
                            {
                                int selCount = (lv != IntPtr.Zero)
                                    ? Native.SendMessage(lv, Native.LVM_GETSELECTEDCOUNT, IntPtr.Zero, IntPtr.Zero).ToInt32()
                                    : 0;
                                if (selCount > 0)
                                {
                                    _tracking = false;
                                    _emptyVerified = false;
                                    _previewShown = false;
                                    HidePreviewAndConfirm();
                                    return;
                                }
                                _emptyVerified = true;
                            }
                            catch
                            {
                                _tracking = false;
                                _emptyVerified = false;
                            }
                        }));
                    }

                    if (_emptyVerified && dx >= 56 && dy >= 44)
                    {
                        _previewShown = true;
                        Native.POINT s = _startPx;
                        Native.POINT c = _curPx;
                        _dispatcher.BeginInvoke(new Action(delegate { UpdatePreviewBox(s, c); }));
                    }
                }
                else if (msg == (int)Native.WM_LBUTTONUP && _tracking)
                {
                    _tracking = false;
                    bool hadPreview = _previewShown && _emptyVerified;
                    _previewShown = false;
                    _emptyVerified = false;
                    _hitListView = IntPtr.Zero;
                    Native.POINT s = _startPx;
                    Native.POINT c = _curPx;
                    _dispatcher.BeginInvoke(new Action(delegate { OnDragReleased(hadPreview, s, c); }));
                }
            }
            return Native.CallNextHookEx(_hook, nCode, wParam, lParam);
        }

        private void GetDpiScale(out double sx, out double sy)
        {
            Native.GetDpiScale(null, out sx, out sy);
        }

        private Rect PixelsToDipRect(Native.POINT a, Native.POINT b)
        {
            double sx, sy;
            GetDpiScale(out sx, out sy);
            double x = Math.Min(a.X, b.X) / sx;
            double y = Math.Min(a.Y, b.Y) / sy;
            double w = Math.Abs(b.X - a.X) / sx;
            double h = Math.Abs(b.Y - a.Y) / sy;
            return new Rect(x, y, w, h);
        }

        private void EnsurePreviewWindow()
        {
            if (_previewWin != null) return;
            _previewWin = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                IsHitTestVisible = false,
                Content = new Border
                {
                    CornerRadius = new CornerRadius(18),
                    Background = new SolidColorBrush(Color.FromArgb(42, 92, 198, 255)),
                    BorderBrush = new SolidColorBrush(Color.FromArgb(215, 130, 224, 255)),
                    BorderThickness = new Thickness(1.8)
                }
            };
            _previewWin.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(_previewWin).Handle;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT);
            };
        }

        private void UpdatePreviewBox(Native.POINT a, Native.POINT b)
        {
            Rect r = PixelsToDipRect(a, b);
            EnsurePreviewWindow();
            _previewWin.Left = Math.Round(r.Left);
            _previewWin.Top = Math.Round(r.Top);
            _previewWin.Width = Math.Max(10, Math.Round(r.Width));
            _previewWin.Height = Math.Max(10, Math.Round(r.Height));
            if (!_previewWin.IsVisible) _previewWin.Show();
        }

        private void OnDragReleased(bool hadPreview, Native.POINT a, Native.POINT b)
        {
            Rect r = PixelsToDipRect(a, b);
            if (!hadPreview || r.Width < 110 || r.Height < 80)
            {
                HidePreviewAndConfirm();
                return;
            }
            _pendingRectDip = new Rect(r.Left, r.Top, Math.Max(200, r.Width), Math.Max(150, r.Height));
            ShowConfirmPill(r);
        }

        private void ShowConfirmPill(Rect selRect)
        {
            HideConfirmPill();

            Window pill = new Window
            {
                WindowStyle = WindowStyle.None,
                ResizeMode = ResizeMode.NoResize,
                ShowInTaskbar = false,
                ShowActivated = false,
                Topmost = true,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                SizeToContent = SizeToContent.WidthAndHeight,
                FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI")
            };
            pill.SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(pill).Handle;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE, ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE);
            };

            StackPanel row = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            Border createBtn = new Border
            {
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(12, 6, 12, 6),
                Cursor = Cursors.Hand,
                Background = new LinearGradientBrush(Color.FromArgb(240, 44, 158, 250), Color.FromArgb(240, 88, 124, 252), 20),
                BorderBrush = new SolidColorBrush(Color.FromArgb(145, 220, 245, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "✨ 设为液态玻璃分区",
                    FontSize = 11.8,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = Brushes.White
                }
            };
            createBtn.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                Rect target = _pendingRectDip;
                HidePreviewAndConfirm();
                if (!target.IsEmpty && _onCreateZone != null) _onCreateZone(target);
            };
            row.Children.Add(createBtn);

            Border cancelBtn = new Border
            {
                Width = 26,
                Height = 26,
                CornerRadius = new CornerRadius(13),
                Margin = new Thickness(5, 0, 0, 0),
                Cursor = Cursors.Hand,
                Background = new SolidColorBrush(Color.FromArgb(210, 26, 32, 46)),
                BorderBrush = new SolidColorBrush(Color.FromArgb(90, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = new TextBlock
                {
                    Text = "✕",
                    FontSize = 11,
                    Foreground = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                }
            };
            cancelBtn.MouseLeftButtonDown += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                HidePreviewAndConfirm();
            };
            row.Children.Add(cancelBtn);

            pill.Content = new Border { Padding = new Thickness(6), Child = row };
            _confirmPill = pill;
            pill.Show();
            pill.UpdateLayout();

            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double px = selRect.Right - pill.ActualWidth + 6;
            double py = selRect.Bottom + 4;
            if (py + pill.ActualHeight > scrH - 10) py = selRect.Top - pill.ActualHeight - 4;
            pill.Left = Math.Round(Math.Max(8, Math.Min(scrW - pill.ActualWidth - 8, px)));
            pill.Top = Math.Round(Math.Max(8, Math.Min(scrH - pill.ActualHeight - 8, py)));

            if (_confirmHideTimer == null)
            {
                _confirmHideTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.5) };
                _confirmHideTimer.Tick += delegate { HidePreviewAndConfirm(); };
            }
            _confirmHideTimer.Stop();
            _confirmHideTimer.Start();
        }

        private void HideConfirmPill()
        {
            if (_confirmHideTimer != null) _confirmHideTimer.Stop();
            if (_confirmPill != null)
            {
                try { _confirmPill.Close(); } catch { }
                _confirmPill = null;
            }
        }

        private void HidePreviewAndConfirm()
        {
            HideConfirmPill();
            if (_previewWin != null && _previewWin.IsVisible)
                _previewWin.Hide();
            _pendingRectDip = Rect.Empty;
        }

        public void Dispose()
        {
            HidePreviewAndConfirm();
            if (_previewWin != null) { try { _previewWin.Close(); } catch { } _previewWin = null; }
            if (_hook != IntPtr.Zero)
            {
                Native.UnhookWindowsHookEx(_hook);
                _hook = IntPtr.Zero;
            }
        }
    }

    /// <summary>
    /// Coordinates all Liquid Glass Desktop Zones: persistence, live theme sync,
    /// true filesystem moving between zones/Desktop, desktop left-drag creation, and cleanup.
    /// </summary>
    public class DesktopZoneManager : IDisposable
    {
        private readonly AppConfig _cfg;
        private readonly Dispatcher _dispatcher;
        private readonly Action<string> _onPinToDock;
        private readonly List<DesktopZoneWindow> _windows = new List<DesktopZoneWindow>();
        private DesktopMarqueeWatcher _watcher;
        private DesktopZoneDrawOverlay _drawOverlay;

        private bool _suspendedToDesktop = false;

        public int ZoneCount { get { return _windows.Count; } }

        public DesktopZoneManager(AppConfig cfg, Dispatcher dispatcher, Action<string> onPinToDock)
        {
            _cfg = cfg;
            _dispatcher = dispatcher;
            _onPinToDock = onPinToDock;
        }

        public void Initialize()
        {
            if (_watcher == null)
                _watcher = new DesktopMarqueeWatcher(_dispatcher, delegate (Rect r) { CreateZoneAt(r, true); });
            _watcher.Enabled = _cfg.EnableDesktopZones;

            if (_cfg.EnableDesktopZones && _windows.Count == 0)
            {
                _suspendedToDesktop = false;
                List<DesktopZoneData> saved = DesktopZoneStore.Load();
                for (int i = 0; i < saved.Count; i++)
                    SpawnZoneWindow(saved[i], false);
                if (saved.Count > 0) SaveZones();
            }
        }

        public void SuspendAllZonesToDesktop()
        {
            if (_suspendedToDesktop || _windows.Count == 0) return;
            _suspendedToDesktop = true;
            for (int i = 0; i < _windows.Count; i++)
            {
                try { _windows[i].SuspendToDesktopPreservingLayout(); } catch { }
            }
            SaveZones();
        }

        private bool _visualHidden = false;
        public bool IsVisualHidden { get { return _visualHidden; } }

        public bool ToggleVisualHidden()
        {
            SetVisualHidden(!_visualHidden);
            return _visualHidden;
        }

        /// <summary>
        /// Visually hides or restores all Desktop Liquid Glass Zones WITHOUT moving organized files
        /// back to the desktop, so users can enjoy a clean wallpaper at any moment and bring every
        /// zone right back with one click.
        /// </summary>
        public void SetVisualHidden(bool hidden)
        {
            if (_visualHidden == hidden) return;
            _visualHidden = hidden;

            if (hidden)
            {
                HideSnapGuides();
                if (_watcher != null) _watcher.Enabled = false;
                for (int i = 0; i < _windows.Count; i++)
                {
                    try { if (_windows[i].IsVisible) _windows[i].Hide(); } catch { }
                }
            }
            else
            {
                if (!_cfg.EnableDesktopZones)
                {
                    _cfg.EnableDesktopZones = true;
                    _cfg.Save();
                }
                if (_windows.Count == 0)
                {
                    SyncSettings();
                    return;
                }
                if (_watcher != null) _watcher.Enabled = true;
                for (int i = 0; i < _windows.Count; i++)
                {
                    try
                    {
                        _windows[i].ApplyVisualStyle();
                        if (!_windows[i].IsVisible) _windows[i].Show();
                        _windows[i].EnsureVisibleOnDesktop();
                        _windows[i].SendToDesktopBottom();
                    }
                    catch { }
                }
            }
        }

        public void EnsureVisibleOnDesktop()
        {
            if (!_cfg.EnableDesktopZones || _visualHidden) return;
            for (int i = 0; i < _windows.Count; i++)
                _windows[i].EnsureVisibleOnDesktop();
        }

        public void SyncAppearanceFast()
        {
            if (!_cfg.EnableDesktopZones || _visualHidden) return;
            for (int i = 0; i < _windows.Count; i++)
            {
                if (_windows[i].IsVisible)
                    _windows[i].ApplyVisualStyle();
            }
        }

        public void SyncSettings()
        {
            if (_watcher != null) _watcher.Enabled = (_cfg.EnableDesktopZones && !_visualHidden);
            if (!_cfg.EnableDesktopZones)
            {
                _visualHidden = false;
                if (_windows.Count > 0)
                {
                    SuspendAllZonesToDesktop();
                    for (int i = 0; i < _windows.Count; i++)
                    {
                        try { _windows[i].Close(); } catch { }
                    }
                    _windows.Clear();
                }
                return;
            }

            if (_windows.Count == 0)
            {
                _suspendedToDesktop = false;
                List<DesktopZoneData> saved = DesktopZoneStore.Load();
                for (int i = 0; i < saved.Count; i++)
                    SpawnZoneWindow(saved[i], false);
                if (saved.Count > 0) SaveZones();
            }
            for (int i = 0; i < _windows.Count; i++)
            {
                if (_visualHidden)
                {
                    if (_windows[i].IsVisible) _windows[i].Hide();
                    continue;
                }
                bool wasVisible = _windows[i].IsVisible;
                _windows[i].ApplyVisualStyle();
                if (!wasVisible)
                {
                    _windows[i].Show();
                    _windows[i].SendToDesktopBottom();
                }
            }
        }

        public void StartInteractiveDrawMode()
        {
            if (_visualHidden) SetVisualHidden(false);
            if (!_cfg.EnableDesktopZones)
            {
                _cfg.EnableDesktopZones = true;
                _cfg.Save();
                SyncSettings();
            }
            if (_drawOverlay != null)
            {
                try { _drawOverlay.Close(); } catch { }
                _drawOverlay = null;
            }
            _drawOverlay = new DesktopZoneDrawOverlay(delegate (Rect r)
            {
                _drawOverlay = null;
                CreateZoneAt(r, true);
            });
            _drawOverlay.Closed += delegate { _drawOverlay = null; };
            _drawOverlay.Show();
            _drawOverlay.Activate();
        }

        public void CreateZoneAt(Rect rectDip, bool startRename)
        {
            if (!_cfg.EnableDesktopZones)
            {
                _cfg.EnableDesktopZones = true;
                _cfg.Save();
            }
            DesktopZoneData data = new DesktopZoneData
            {
                Id = Guid.NewGuid().ToString("N"),
                Name = "分区 " + (_windows.Count + 1).ToString(),
                Left = Math.Round(rectDip.Left),
                Top = Math.Round(rectDip.Top),
                Width = Math.Max(200, Math.Round(rectDip.Width)),
                Height = Math.Max(150, Math.Round(rectDip.Height)),
                Collapsed = false
            };
            DesktopZoneFileOps.EnsureZoneDir(data.Id);
            DesktopZoneWindow win = SpawnZoneWindow(data, true);
            SaveZones();
            if (startRename && win != null)
                _dispatcher.BeginInvoke(DispatcherPriority.Input, new Action(delegate { win.BeginInlineRename(); }));
        }

        private DesktopZoneWindow SpawnZoneWindow(DesktopZoneData data, bool animateIn)
        {
            DesktopZoneWindow win = new DesktopZoneWindow(_cfg, data, this);
            _windows.Add(win);
            if (animateIn)
            {
                win.Opacity = 0.0;
                win.Show();
                win.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(200)));
            }
            else
            {
                win.Show();
                win.SendToDesktopBottom();
            }
            return win;
        }

        public void DeleteZone(DesktopZoneWindow win)
        {
            if (win == null) return;
            win.RestoreAllFilesToDesktop();
            _windows.Remove(win);
            try { win.Close(); } catch { }
            SaveZones();
        }

        public bool TryHandleInProcessDrop(Point screenDip, string[] paths, string srcZoneId)
        {
            if (!_cfg.EnableDesktopZones || paths == null || paths.Length == 0) return false;
            for (int i = _windows.Count - 1; i >= 0; i--)
            {
                DesktopZoneWindow z = _windows[i];
                if (!z.IsVisible) continue;
                Rect r = new Rect(z.Left, z.Top, z.ActualWidth, z.ActualHeight);
                if (r.Contains(screenDip))
                {
                    if (!string.IsNullOrEmpty(srcZoneId) && string.Equals(srcZoneId, z.Data.Id, StringComparison.OrdinalIgnoreCase))
                        return false;
                    z.MoveItemsIntoZone(paths, -1);
                    if (!string.IsNullOrEmpty(srcZoneId))
                    {
                        DesktopZoneWindow src = FindZone(srcZoneId);
                        if (src != null)
                        {
                            for (int k = 0; k < paths.Length; k++) src.RemoveItemReference(paths[k]);
                        }
                    }
                    return true;
                }
            }
            return false;
        }

        public void MoveItemBetweenZones(string srcId, string dstId, string itemPath, int dstInsertIndex)
        {
            DesktopZoneWindow src = FindZone(srcId);
            DesktopZoneWindow dst = FindZone(dstId);
            if (dst == null) return;
            dst.MoveItemsIntoZone(new string[] { itemPath }, dstInsertIndex);
            if (src != null) src.RemoveItemReference(itemPath);
        }

        public void PinToDock(string path)
        {
            if (_onPinToDock != null) _onPinToDock(path);
        }

        private DesktopZoneWindow FindZone(string id)
        {
            for (int i = 0; i < _windows.Count; i++)
                if (string.Equals(_windows[i].Data.Id, id, StringComparison.OrdinalIgnoreCase))
                    return _windows[i];
            return null;
        }

        public void SaveZones()
        {
            List<DesktopZoneData> list = new List<DesktopZoneData>();
            for (int i = 0; i < _windows.Count; i++) list.Add(_windows[i].Data);
            DesktopZoneStore.Save(list);
        }

        // ==================== SMART DASHED ALIGNMENT GUIDES + MAGNETIC DOCKING + ANTI-OVERLAP ====================
        private const double SnapTolerance = 11.0;
        private const double MagneticSeamGap = 4.0;
        private ZoneSnapGuideOverlay _snapGuideOverlay;

        /// <summary>
        /// Optional external peer provider (e.g. detached Weather & Pomodoro desktop cards) so
        /// Zones, Weather, and Pomodoro all snap, align, and avoid overlapping one another!
        /// </summary>
        public Func<Window, List<Rect>> ExternalDesktopRectsProvider;

        private List<Rect> CollectOtherZoneRects(Window exclude)
        {
            List<Rect> rects = new List<Rect>();
            for (int i = 0; i < _windows.Count; i++)
            {
                DesktopZoneWindow z = _windows[i];
                if (z == exclude || !z.IsVisible) continue;
                rects.Add(z.GetVisualRectDip());
            }
            if (ExternalDesktopRectsProvider != null)
            {
                try
                {
                    List<Rect> ext = ExternalDesktopRectsProvider(exclude);
                    if (ext != null)
                    {
                        for (int i = 0; i < ext.Count; i++)
                            if (!ext[i].IsEmpty && ext[i].Width > 10 && ext[i].Height > 10)
                                rects.Add(ext[i]);
                    }
                }
                catch { }
            }
            return rects;
        }

        private static bool RectsOverlapWithSeam(Rect a, Rect b, double seam)
        {
            double eps = 0.5;
            return a.Left < b.Right + seam - eps
                && a.Right > b.Left - seam + eps
                && a.Top < b.Bottom + seam - eps
                && a.Bottom > b.Top - seam + eps;
        }

        private static int FindFirstOverlap(Rect r, List<Rect> others, double seam)
        {
            for (int i = 0; i < others.Count; i++)
            {
                if (RectsOverlapWithSeam(r, others[i], seam)) return i;
            }
            return -1;
        }

        public Rect ResolveZoneMoveAndShowGuides(DesktopZoneWindow moving, Rect desired, Rect prevValid)
        {
            return ResolveDesktopItemMoveAndShowGuides(moving, desired, prevValid);
        }

        public Rect ResolveDesktopItemMoveAndShowGuides(Window moving, Rect desired, Rect prevValid)
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double w = desired.Width;
            double h = desired.Height;
            double candL = Math.Max(0.0, Math.Min(scrW - w, desired.Left));
            double candT = Math.Max(0.0, Math.Min(scrH - h, desired.Top));

            List<Rect> others = CollectOtherZoneRects(moving);

            // 1. Magnetic X Snap (other zones' edges/centers + magnetic side-by-side docking + screen center/edges)
            double bestDx = SnapTolerance + 1.0;
            double snappedL = candL;
            Action<double> trySnapX = delegate (double targetL)
            {
                double d = Math.Abs(targetL - candL);
                if (d < bestDx && targetL >= 0.0 && targetL + w <= scrW)
                {
                    bestDx = d;
                    snappedL = targetL;
                }
            };
            trySnapX(8.0);
            trySnapX(scrW - 8.0 - w);
            trySnapX((scrW - w) * 0.5);
            for (int i = 0; i < others.Count; i++)
            {
                Rect o = others[i];
                trySnapX(o.Left);
                trySnapX(o.Right - w);
                trySnapX(o.Left + (o.Width - w) * 0.5);
                trySnapX(o.Right + MagneticSeamGap);
                trySnapX(o.Left - MagneticSeamGap - w);
            }
            if (bestDx <= SnapTolerance) candL = snappedL;

            // 2. Magnetic Y Snap (other zones' edges/centers + magnetic top-bottom docking + screen center/edges)
            double bestDy = SnapTolerance + 1.0;
            double snappedT = candT;
            Action<double> trySnapY = delegate (double targetT)
            {
                double d = Math.Abs(targetT - candT);
                if (d < bestDy && targetT >= 0.0 && targetT + h <= scrH)
                {
                    bestDy = d;
                    snappedT = targetT;
                }
            };
            trySnapY(8.0);
            trySnapY(scrH - 8.0 - h);
            trySnapY((scrH - h) * 0.5);
            for (int i = 0; i < others.Count; i++)
            {
                Rect o = others[i];
                trySnapY(o.Top);
                trySnapY(o.Bottom - h);
                trySnapY(o.Top + (o.Height - h) * 0.5);
                trySnapY(o.Bottom + MagneticSeamGap);
                trySnapY(o.Top - MagneticSeamGap - h);
            }
            if (bestDy <= SnapTolerance) candT = snappedT;

            Rect resolved = new Rect(Math.Round(candL), Math.Round(candT), w, h);

            // 3. Strict Non-Overlapping Collision Resolution (magnetic slide around blocking zones!)
            int hitIdx = FindFirstOverlap(resolved, others, MagneticSeamGap);
            if (hitIdx >= 0)
            {
                Rect blocker = others[hitIdx];
                List<Rect> candidates = new List<Rect>();

                double[] xs = new double[] { blocker.Left - MagneticSeamGap - w, blocker.Right + MagneticSeamGap, resolved.Left, prevValid.Left };
                double[] ys = new double[] { blocker.Top - MagneticSeamGap - h, blocker.Bottom + MagneticSeamGap, resolved.Top, prevValid.Top };

                // Single-axis push-outs (smoothly glides along the touched edge!)
                candidates.Add(new Rect(blocker.Left - MagneticSeamGap - w, resolved.Top, w, h));
                candidates.Add(new Rect(blocker.Right + MagneticSeamGap, resolved.Top, w, h));
                candidates.Add(new Rect(resolved.Left, blocker.Top - MagneticSeamGap - h, w, h));
                candidates.Add(new Rect(resolved.Left, blocker.Bottom + MagneticSeamGap, w, h));

                // Corner & multi-zone combinations (when wedged between 2 zones)
                for (int xi = 0; xi < xs.Length; xi++)
                {
                    for (int yi = 0; yi < ys.Length; yi++)
                        candidates.Add(new Rect(xs[xi], ys[yi], w, h));
                }

                // Also try pushing relative to any secondary overlapping zone
                for (int j = 0; j < others.Count; j++)
                {
                    if (j == hitIdx) continue;
                    Rect o2 = others[j];
                    candidates.Add(new Rect(blocker.Left - MagneticSeamGap - w, o2.Top - MagneticSeamGap - h, w, h));
                    candidates.Add(new Rect(blocker.Left - MagneticSeamGap - w, o2.Bottom + MagneticSeamGap, w, h));
                    candidates.Add(new Rect(blocker.Right + MagneticSeamGap, o2.Top - MagneticSeamGap - h, w, h));
                    candidates.Add(new Rect(blocker.Right + MagneticSeamGap, o2.Bottom + MagneticSeamGap, w, h));
                    candidates.Add(new Rect(o2.Left - MagneticSeamGap - w, blocker.Top - MagneticSeamGap - h, w, h));
                    candidates.Add(new Rect(o2.Right + MagneticSeamGap, blocker.Top - MagneticSeamGap - h, w, h));
                    candidates.Add(new Rect(o2.Left - MagneticSeamGap - w, blocker.Bottom + MagneticSeamGap, w, h));
                    candidates.Add(new Rect(o2.Right + MagneticSeamGap, blocker.Bottom + MagneticSeamGap, w, h));
                }

                double bestScore = double.MaxValue;
                Rect bestFree = prevValid;
                bool foundFree = false;
                for (int c = 0; c < candidates.Count; c++)
                {
                    Rect cr = candidates[c];
                    if (cr.Left < 0.0 || cr.Top < 0.0 || cr.Right > scrW || cr.Bottom > scrH) continue;
                    if (FindFirstOverlap(cr, others, MagneticSeamGap) >= 0) continue;
                    double dx = cr.Left - desired.Left;
                    double dy = cr.Top - desired.Top;
                    double score = dx * dx + dy * dy;
                    if (score < bestScore)
                    {
                        bestScore = score;
                        bestFree = new Rect(Math.Round(cr.Left), Math.Round(cr.Top), w, h);
                        foundFree = true;
                    }
                }
                resolved = foundFree ? bestFree : prevValid;
            }

            UpdateSnapGuides(resolved, others, scrW, scrH);
            return resolved;
        }

        public Rect ResolveZoneResizeAndShowGuides(DesktopZoneWindow resizing, Rect desired, Rect prevValid)
        {
            return ResolveDesktopItemResizeAndShowGuides(resizing, desired, prevValid, 176.0, 128.0);
        }

        public Rect ResolveDesktopItemResizeAndShowGuides(Window resizing, Rect desired, Rect prevValid, double minW, double minH)
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            double l = desired.Left;
            double t = desired.Top;
            double candR = Math.Max(l + minW, Math.Min(scrW, desired.Right));
            double candB = Math.Max(t + minH, Math.Min(scrH, desired.Bottom));

            List<Rect> others = CollectOtherZoneRects(resizing);

            // Magnetic snap Right & Bottom edges
            double bestDr = SnapTolerance + 1.0;
            double snappedR = candR;
            Action<double> trySnapR = delegate (double targetR)
            {
                double d = Math.Abs(targetR - candR);
                if (d < bestDr && targetR >= l + minW && targetR <= scrW)
                {
                    bestDr = d;
                    snappedR = targetR;
                }
            };
            trySnapR(scrW - 8.0);
            trySnapR(scrW * 0.5);
            for (int i = 0; i < others.Count; i++)
            {
                Rect o = others[i];
                trySnapR(o.Right);
                trySnapR(o.Left - MagneticSeamGap);
            }
            if (bestDr <= SnapTolerance) candR = snappedR;

            double bestDb = SnapTolerance + 1.0;
            double snappedB = candB;
            Action<double> trySnapB = delegate (double targetB)
            {
                double d = Math.Abs(targetB - candB);
                if (d < bestDb && targetB >= t + minH && targetB <= scrH)
                {
                    bestDb = d;
                    snappedB = targetB;
                }
            };
            trySnapB(scrH - 8.0);
            trySnapB(scrH * 0.5);
            for (int i = 0; i < others.Count; i++)
            {
                Rect o = others[i];
                trySnapB(o.Bottom);
                trySnapB(o.Top - MagneticSeamGap);
            }
            if (bestDb <= SnapTolerance) candB = snappedB;

            // Strict anti-overlap clamp during resize!
            for (int i = 0; i < others.Count; i++)
            {
                Rect o = others[i];
                Rect cur = new Rect(l, t, Math.Max(minW, candR - l), Math.Max(minH, candB - t));
                if (!RectsOverlapWithSeam(cur, o, MagneticSeamGap)) continue;

                bool wasLeftOf = (prevValid.Right <= o.Left - MagneticSeamGap + 1.0);
                bool wasAbove = (prevValid.Bottom <= o.Top - MagneticSeamGap + 1.0);
                if (wasLeftOf && !wasAbove)
                    candR = Math.Max(l + minW, Math.Min(candR, o.Left - MagneticSeamGap));
                else if (wasAbove && !wasLeftOf)
                    candB = Math.Max(t + minH, Math.Min(candB, o.Top - MagneticSeamGap));
                else
                {
                    double penX = candR - (o.Left - MagneticSeamGap);
                    double penY = candB - (o.Top - MagneticSeamGap);
                    if (penX < penY) candR = Math.Max(l + minW, Math.Min(candR, o.Left - MagneticSeamGap));
                    else candB = Math.Max(t + minH, Math.Min(candB, o.Top - MagneticSeamGap));
                }
            }

            Rect resolved = new Rect(l, t, Math.Round(Math.Max(minW, candR - l)), Math.Round(Math.Max(minH, candB - t)));
            if (FindFirstOverlap(resolved, others, MagneticSeamGap) >= 0) resolved = prevValid;

            UpdateSnapGuides(resolved, others, scrW, scrH);
            return resolved;
        }

        private void UpdateSnapGuides(Rect active, List<Rect> others, double scrW, double scrH)
        {
            List<ZoneGuideLine> lines = new List<ZoneGuideLine>();
            double tol = 1.5;
            double actCx = active.Left + active.Width * 0.5;
            double actCy = active.Top + active.Height * 0.5;

            if (Math.Abs(actCx - scrW * 0.5) <= tol)
                lines.Add(new ZoneGuideLine(scrW * 0.5, 0, scrW * 0.5, scrH, true));
            if (Math.Abs(actCy - scrH * 0.5) <= tol)
                lines.Add(new ZoneGuideLine(0, scrH * 0.5, scrW, scrH * 0.5, true));

            for (int i = 0; i < others.Count; i++)
            {
                Rect o = others[i];
                double oCx = o.Left + o.Width * 0.5;
                double oCy = o.Top + o.Height * 0.5;
                double spanTop = Math.Max(0, Math.Min(active.Top, o.Top) - 18.0);
                double spanBot = Math.Min(scrH, Math.Max(active.Bottom, o.Bottom) + 18.0);
                double spanLeft = Math.Max(0, Math.Min(active.Left, o.Left) - 18.0);
                double spanRight = Math.Min(scrW, Math.Max(active.Right, o.Right) + 18.0);

                // Vertical dashed alignment guides
                if (Math.Abs(active.Left - o.Left) <= tol)
                    lines.Add(new ZoneGuideLine(o.Left, spanTop, o.Left, spanBot, false));
                if (Math.Abs(active.Right - o.Right) <= tol)
                    lines.Add(new ZoneGuideLine(o.Right, spanTop, o.Right, spanBot, false));
                if (Math.Abs(actCx - oCx) <= tol)
                    lines.Add(new ZoneGuideLine(oCx, spanTop, oCx, spanBot, false));
                if (Math.Abs(active.Left - (o.Right + MagneticSeamGap)) <= tol)
                {
                    double seamX = o.Right + MagneticSeamGap * 0.5;
                    lines.Add(new ZoneGuideLine(seamX, spanTop, seamX, spanBot, true));
                }
                if (Math.Abs(active.Right - (o.Left - MagneticSeamGap)) <= tol)
                {
                    double seamX = o.Left - MagneticSeamGap * 0.5;
                    lines.Add(new ZoneGuideLine(seamX, spanTop, seamX, spanBot, true));
                }

                // Horizontal dashed alignment guides
                if (Math.Abs(active.Top - o.Top) <= tol)
                    lines.Add(new ZoneGuideLine(spanLeft, o.Top, spanRight, o.Top, false));
                if (Math.Abs(active.Bottom - o.Bottom) <= tol)
                    lines.Add(new ZoneGuideLine(spanLeft, o.Bottom, spanRight, o.Bottom, false));
                if (Math.Abs(actCy - oCy) <= tol)
                    lines.Add(new ZoneGuideLine(spanLeft, oCy, spanRight, oCy, false));
                if (Math.Abs(active.Top - (o.Bottom + MagneticSeamGap)) <= tol)
                {
                    double seamY = o.Bottom + MagneticSeamGap * 0.5;
                    lines.Add(new ZoneGuideLine(spanLeft, seamY, spanRight, seamY, true));
                }
                if (Math.Abs(active.Bottom - (o.Top - MagneticSeamGap)) <= tol)
                {
                    double seamY = o.Top - MagneticSeamGap * 0.5;
                    lines.Add(new ZoneGuideLine(spanLeft, seamY, spanRight, seamY, true));
                }
            }

            if (lines.Count == 0)
            {
                HideSnapGuides();
                return;
            }
            if (_snapGuideOverlay == null) _snapGuideOverlay = new ZoneSnapGuideOverlay();
            _snapGuideOverlay.ShowGuides(lines);
        }

        public void HideSnapGuides()
        {
            if (_snapGuideOverlay != null) _snapGuideOverlay.HideGuides();
        }

        public void ReleaseIdleSnapOverlay()
        {
            if (_snapGuideOverlay != null && !_snapGuideOverlay.IsVisible)
            {
                try { _snapGuideOverlay.Close(); } catch { }
                _snapGuideOverlay = null;
            }
        }

        public void Dispose()
        {
            if (_snapGuideOverlay != null) { try { _snapGuideOverlay.Close(); } catch { } _snapGuideOverlay = null; }
            if (_drawOverlay != null) { try { _drawOverlay.Close(); } catch { } _drawOverlay = null; }
            if (_watcher != null) { _watcher.Dispose(); _watcher = null; }
            // Always return zoned files cleanly back to Desktop on exit while keeping zone layout saved!
            try { SuspendAllZonesToDesktop(); } catch { }
            for (int i = 0; i < _windows.Count; i++)
            {
                try { _windows[i].Close(); } catch { }
            }
            _windows.Clear();
        }
    }

    internal struct ZoneGuideLine
    {
        public double X1, Y1, X2, Y2;
        public bool IsMagneticSeam;
        public ZoneGuideLine(double x1, double y1, double x2, double y2, bool isMagneticSeam)
        {
            X1 = x1; Y1 = y1; X2 = x2; Y2 = y2; IsMagneticSeam = isMagneticSeam;
        }
    }

    /// <summary>
    /// Ultra-lightweight transparent click-through overlay that draws crisp dashed alignment
    /// and magnetic docking guides while dragging/resizing Desktop Liquid Glass Zones.
    /// Reuses a tiny Line pool (0 per-frame allocations) and hides immediately on mouse up!
    /// </summary>
    internal class ZoneSnapGuideOverlay : Window
    {
        private static readonly Brush AlignBrush = FreezeBr(new SolidColorBrush(Color.FromArgb(225, 130, 224, 255)));
        private static readonly Brush SeamBrush = FreezeBr(new SolidColorBrush(Color.FromArgb(245, 255, 255, 255)));
        private static readonly DoubleCollection DashPattern = CreateDash();

        private static Brush FreezeBr(Brush b) { b.Freeze(); return b; }
        private static DoubleCollection CreateDash()
        {
            DoubleCollection dc = new DoubleCollection { 4.5, 4.0 };
            dc.Freeze();
            return dc;
        }

        private readonly Canvas _canvas;
        private readonly List<System.Windows.Shapes.Line> _pool = new List<System.Windows.Shapes.Line>();

        public ZoneSnapGuideOverlay()
        {
            WindowStyle = WindowStyle.None;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            IsHitTestVisible = false;
            Left = 0;
            Top = 0;
            Width = SystemParameters.PrimaryScreenWidth;
            Height = SystemParameters.PrimaryScreenHeight;

            _canvas = new Canvas { Background = Brushes.Transparent, IsHitTestVisible = false };
            Content = _canvas;

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOPMOST);
                try
                {
                    int disableAnim = 1;
                    Native.DwmSetWindowAttribute(h, Native.DWMWA_TRANSITIONS_FORCEDISABLED, ref disableAnim, 4);
                }
                catch { }
            };
        }

        public void ShowGuides(List<ZoneGuideLine> guides)
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            if (Width != scrW) Width = scrW;
            if (Height != scrH) Height = scrH;

            int count = Math.Min(guides.Count, 12);
            while (_pool.Count < count)
            {
                System.Windows.Shapes.Line ln = new System.Windows.Shapes.Line
                {
                    StrokeThickness = 1.4,
                    StrokeDashArray = DashPattern,
                    SnapsToDevicePixels = true,
                    IsHitTestVisible = false,
                    Visibility = Visibility.Collapsed
                };
                _canvas.Children.Add(ln);
                _pool.Add(ln);
            }

            for (int i = 0; i < count; i++)
            {
                ZoneGuideLine g = guides[i];
                System.Windows.Shapes.Line ln = _pool[i];
                ln.X1 = Math.Round(g.X1) + 0.5;
                ln.Y1 = Math.Round(g.Y1) + 0.5;
                ln.X2 = Math.Round(g.X2) + 0.5;
                ln.Y2 = Math.Round(g.Y2) + 0.5;
                ln.Stroke = g.IsMagneticSeam ? SeamBrush : AlignBrush;
                ln.StrokeThickness = g.IsMagneticSeam ? 1.8 : 1.3;
                if (ln.Visibility != Visibility.Visible) ln.Visibility = Visibility.Visible;
            }
            for (int i = count; i < _pool.Count; i++)
            {
                if (_pool[i].Visibility != Visibility.Collapsed) _pool[i].Visibility = Visibility.Collapsed;
            }
            if (!IsVisible) Show();
        }

        public void HideGuides()
        {
            for (int i = 0; i < _pool.Count; i++)
                if (_pool[i].Visibility != Visibility.Collapsed) _pool[i].Visibility = Visibility.Collapsed;
            if (IsVisible) Hide();
        }
    }
}

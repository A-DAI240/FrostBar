using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

namespace FrostBar
{
    public enum FrostTheme
    {
        Dark,
        Light,
        Clear,
        Midnight,
        Smoked
    }

    public enum BarAnchorMode
    {
        BottomCenter,
        TopCenter,
        LeftCenter,
        RightCenter,
        Custom
    }

    public enum DockEdge
    {
        Bottom,
        Top,
        Left,
        Right
    }

    public enum RadialTriggerMode
    {
        HoldCtrl,
        DoubleTapCtrl,
        Off
    }

    public enum OrbShapeMode
    {
        Pill,
        Circle,
        RoundedSquare,
        VerticalPill
    }

    public struct PopupAnchor
    {
        public DockEdge Edge;
        public double AnchorCenterX;
        public double AnchorCenterY;
        public double BarVisualLeft;
        public double BarVisualRight;
        public double BarVisualTop;
        public double BarVisualBottom;
        public double BarOuterLeft;
        public double BarOuterWidth;
    }

    public static class PopupPositioner
    {
        public static void ComputePosition(PopupAnchor anchor, double popupW, double popupH, double shadowPad, double gap, out double left, out double top, out Point origin, out double slideDx, out double slideDy)
        {
            double scrW = SystemParameters.PrimaryScreenWidth;
            double scrH = SystemParameters.PrimaryScreenHeight;
            slideDx = 0.0;
            slideDy = 0.0;

            if (anchor.Edge == DockEdge.Left)
            {
                left = Math.Min(scrW - popupW - 4.0, anchor.BarVisualRight - shadowPad + gap);
                top = anchor.AnchorCenterY - popupH / 2.0;
                if (top < 4.0) top = 4.0;
                if (top + popupH > scrH - 4.0) top = Math.Max(4.0, scrH - popupH - 4.0);
                double innerH = Math.Max(1.0, popupH - shadowPad * 2.0);
                double relY = Math.Max(0.1, Math.Min(0.9, (anchor.AnchorCenterY - (top + shadowPad)) / innerH));
                origin = new Point(0.0, relY);
                slideDx = -18.0;
            }
            else if (anchor.Edge == DockEdge.Right)
            {
                left = Math.Max(4.0, anchor.BarVisualLeft - popupW + shadowPad - gap);
                top = anchor.AnchorCenterY - popupH / 2.0;
                if (top < 4.0) top = 4.0;
                if (top + popupH > scrH - 4.0) top = Math.Max(4.0, scrH - popupH - 4.0);
                double innerH = Math.Max(1.0, popupH - shadowPad * 2.0);
                double relY = Math.Max(0.1, Math.Min(0.9, (anchor.AnchorCenterY - (top + shadowPad)) / innerH));
                origin = new Point(1.0, relY);
                slideDx = 18.0;
            }
            else if (anchor.Edge == DockEdge.Top)
            {
                left = anchor.AnchorCenterX - popupW / 2.0;
                if (left < 4.0) left = 4.0;
                if (left + popupW > scrW - 4.0) left = Math.Max(4.0, scrW - popupW - 4.0);
                top = Math.Min(scrH - popupH - 4.0, anchor.BarVisualBottom - shadowPad + gap);
                double innerW = Math.Max(1.0, popupW - shadowPad * 2.0);
                double relX = Math.Max(0.1, Math.Min(0.9, (anchor.AnchorCenterX - (left + shadowPad)) / innerW));
                origin = new Point(relX, 0.0);
                slideDy = -18.0;
            }
            else
            {
                left = anchor.AnchorCenterX - popupW / 2.0;
                if (left < 4.0) left = 4.0;
                if (left + popupW > scrW - 4.0) left = Math.Max(4.0, scrW - popupW - 4.0);
                top = Math.Max(4.0, anchor.BarVisualTop - popupH + shadowPad - gap);
                double innerW = Math.Max(1.0, popupW - shadowPad * 2.0);
                double relX = Math.Max(0.1, Math.Min(0.9, (anchor.AnchorCenterX - (left + shadowPad)) / innerW));
                origin = new Point(relX, 1.0);
                slideDy = 18.0;
            }
        }
    }

    public enum AutoHideMode
    {
        Off,
        Smart,
        Always
    }

    public enum HoverEffectMode
    {
        Off,
        Subtle,
        DockWave
    }

    public enum CatCoatStyle
    {
        CreamOrange,
        SnowWhite,
        MidnightBlack,
        Calico
    }

    public static class Native
    {
        public const int WS_EX_TOPMOST = 0x00000008;
        public const int WS_EX_TOOLWINDOW = 0x00000080;
        public const int WS_EX_APPWINDOW = 0x00040000;
        public const int WS_EX_NOACTIVATE = 0x08000000;

        public const int GWL_STYLE = -16;
        public const int GWL_EXSTYLE = -20;
        public const int WS_CAPTION = 0x00C00000;
        public const uint MONITOR_DEFAULTTONEAREST = 0x00000002;
        public const int GCLP_HICON = -14;
        public const int GCLP_HICONSM = -34;

        public const int WM_GETICON = 0x007F;
        public const int WM_CLOSE = 0x0010;
        public const int WM_COMMAND = 0x0111;
        public const int WM_SYSCOMMAND = 0x0112;
        public const int WM_MOUSEACTIVATE = 0x0021;
        public const int MA_NOACTIVATE = 3;

        public const int SC_TASKLIST = 0xF130;
        public const int ICON_BIG = 1;
        public const int ICON_SMALL2 = 2;

        public const int SW_HIDE = 0;
        public const int SW_SHOW = 5;
        public const int SW_MINIMIZE = 6;
        public const int SW_RESTORE = 9;

        public const uint GW_OWNER = 4;
        public const int DWMWA_CLOAKED = 14;
        public const uint SPI_GETDESKWALLPAPER = 0x0073;

        public const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        public const uint EVENT_SYSTEM_FOREGROUND = 0x0003;
        public const uint EVENT_OBJECT_CREATE = 0x8000;
        public const uint EVENT_OBJECT_HIDE = 0x8003;
        public const uint WINEVENT_OUTOFCONTEXT = 0x0000;

        public const byte VK_CONTROL = 0x11;
        public const byte VK_SHIFT = 0x10;
        public const byte VK_LSHIFT = 0xA0;
        public const byte VK_ESCAPE = 0x1B;
        public const byte VK_SPACE = 0x20;
        public const byte VK_LWIN = 0x5B;
        public const byte VK_RWIN = 0x5C;
        public const byte VK_F24 = 0x87;
        public const byte VK_D = 0x44;
        public const byte VK_X = 0x58;
        public const byte VK_A = 0x41;
        public const uint KEYEVENTF_KEYUP = 0x0002;
        public const uint INPUT_KEYBOARD = 1;

        [StructLayout(LayoutKind.Sequential)]
        public struct KEYBDINPUT
        {
            public ushort wVk;
            public ushort wScan;
            public uint dwFlags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit)]
        public struct INPUTUNION
        {
            [FieldOffset(0)] public KEYBDINPUT ki;
            [FieldOffset(0)] public long pad1;
            [FieldOffset(8)] public long pad2;
            [FieldOffset(16)] public long pad3;
            [FieldOffset(24)] public long pad4;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct INPUT
        {
            public uint type;
            public INPUTUNION u;
        }

        [DllImport("user32.dll", SetLastError = true)]
        public static extern uint SendInput(uint nInputs, INPUT[] pInputs, int cbSize);

        [DllImport("user32.dll")]
        public static extern uint MapVirtualKey(uint uCode, uint uMapType);

        public static void SendKeyTap(ushort vk)
        {
            ushort scan = (ushort)MapVirtualKey(vk, 0);
            INPUT[] inputs = new INPUT[2];
            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = vk;
            inputs[0].u.ki.wScan = scan;
            inputs[0].u.ki.dwFlags = 0;

            inputs[1].type = INPUT_KEYBOARD;
            inputs[1].u.ki.wVk = vk;
            inputs[1].u.ki.wScan = scan;
            inputs[1].u.ki.dwFlags = KEYEVENTF_KEYUP;

            SendInput(2, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public static void SendKeyCombo(ushort modVk, ushort keyVk)
        {
            ushort modScan = (ushort)MapVirtualKey(modVk, 0);
            ushort keyScan = (ushort)MapVirtualKey(keyVk, 0);
            INPUT[] inputs = new INPUT[4];

            inputs[0].type = INPUT_KEYBOARD;
            inputs[0].u.ki.wVk = modVk;
            inputs[0].u.ki.wScan = modScan;

            inputs[1].type = INPUT_KEYBOARD;
            inputs[1].u.ki.wVk = keyVk;
            inputs[1].u.ki.wScan = keyScan;

            inputs[2].type = INPUT_KEYBOARD;
            inputs[2].u.ki.wVk = keyVk;
            inputs[2].u.ki.wScan = keyScan;
            inputs[2].u.ki.dwFlags = KEYEVENTF_KEYUP;

            inputs[3].type = INPUT_KEYBOARD;
            inputs[3].u.ki.wVk = modVk;
            inputs[3].u.ki.wScan = modScan;
            inputs[3].u.ki.dwFlags = KEYEVENTF_KEYUP;

            SendInput(4, inputs, Marshal.SizeOf(typeof(INPUT)));
        }

        public const uint WM_IME_CONTROL = 0x0283;
        public const int IMC_GETCONVERSIONMODE = 0x0001;
        public const int IMC_SETCONVERSIONMODE = 0x0002;
        public const int IMC_GETOPENSTATUS = 0x0005;
        public const int IMC_SETOPENSTATUS = 0x0006;
        public const int IME_CMODE_NATIVE = 0x0001;

        public const uint SHGFI_ICON = 0x000000100;
        public const uint SHGFI_SYSICONINDEX = 0x000004000;
        public const uint SHGFI_LARGEICON = 0x000000000;
        public const int SHIL_EXTRALARGE = 0x2; // 48x48
        public const int SHIL_JUMBO = 0x4;      // 256x256 HD
        public const int ILD_TRANSPARENT = 0x1;

        [StructLayout(LayoutKind.Sequential)]
        public struct RECT
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MONITORINFO
        {
            public int cbSize;
            public RECT rcMonitor;
            public RECT rcWork;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct POINT
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct GUITHREADINFO
        {
            public int cbSize;
            public int flags;
            public IntPtr hwndActive;
            public IntPtr hwndFocus;
            public IntPtr hwndCapture;
            public IntPtr hwndMenuOwner;
            public IntPtr hwndMoveSize;
            public IntPtr hwndCaret;
            public RECT rcCaret;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct SHFILEINFO
        {
            public IntPtr hIcon;
            public int iIcon;
            public uint dwAttributes;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
            public string szDisplayName;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
            public string szTypeName;
        }

        [ComImport]
        [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        public interface IImageList
        {
            [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
            [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, ref int pi);
            [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
            [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
            [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
            [PreserveSig] int Draw(IntPtr pimldp);
            [PreserveSig] int Remove(int i);
            [PreserveSig] int GetIcon(int i, int flags, ref IntPtr picon);
        }

        public delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);
        public delegate void WinEventDelegate(IntPtr hWinEventHook, uint eventType, IntPtr hwnd, int idObject, int idChild, uint dwEventThread, uint dwmsEventTime);

        [DllImport("dwmapi.dll")]
        public static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool SystemParametersInfo(uint uiAction, uint uiParam, StringBuilder pvParam, uint fWinIni);

        [DllImport("user32.dll")]
        public static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool EnumChildWindows(IntPtr hWndParent, EnumWindowsProc lpEnumFunc, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool IsWindowVisible(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsIconic(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool IsZoomed(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr GetWindow(IntPtr hWnd, uint uCmd);

        [DllImport("user32.dll")]
        public static extern int GetWindowLong(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll")]
        public static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowTextLength(IntPtr hWnd);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetWindowText(IntPtr hWnd, StringBuilder lpString, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("user32.dll")]
        public static extern bool PostMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam, uint fuFlags, uint uTimeout, out IntPtr lpdwResult);

        [DllImport("user32.dll", EntryPoint = "GetClassLongPtr")]
        private static extern IntPtr GetClassLongPtr64(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "GetClassLong")]
        private static extern uint GetClassLong32(IntPtr hWnd, int nIndex);

        public static IntPtr GetClassLongPtr(IntPtr hWnd, int nIndex)
        {
            if (IntPtr.Size == 8) return GetClassLongPtr64(hWnd, nIndex);
            return new IntPtr(GetClassLong32(hWnd, nIndex));
        }

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindow(string lpClassName, string lpWindowName);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr FindWindowEx(IntPtr hwndParent, IntPtr hwndChildAfter, string lpszClass, string lpszWindow);

        [DllImport("user32.dll")]
        public static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

        [DllImport("user32.dll")]
        public static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern bool GetMonitorInfo(IntPtr hMonitor, ref MONITORINFO lpmi);

        [DllImport("shell32.dll")]
        public static extern int SHQueryUserNotificationState(out int pquns);

        // True when the foreground app owns the whole monitor: a borderless
        // fullscreen game/video, an exclusive Direct3D fullscreen app, or a
        // presentation. A merely maximized window still has a caption and
        // does not count, so normal desktop work never triggers game mode.
        public static bool IsForegroundFullscreen()
        {
            try
            {
                int state;
                // QUNS_RUNNING_D3D_FULL_SCREEN = 3, QUNS_PRESENTATION_MODE = 4
                if (SHQueryUserNotificationState(out state) == 0 && (state == 3 || state == 4))
                    return true;
            }
            catch { }

            IntPtr fg = GetForegroundWindow();
            if (fg == IntPtr.Zero || !IsWindowVisible(fg) || IsIconic(fg) || IsZoomed(fg))
                return false;

            uint pid;
            GetWindowThreadProcessId(fg, out pid);
            if (pid == (uint)Process.GetCurrentProcess().Id) return false;

            StringBuilder cls = new StringBuilder(64);
            GetClassName(fg, cls, cls.Capacity);
            string c = cls.ToString();
            if (c == "Progman" || c == "WorkerW" || c == "Shell_TrayWnd" ||
                c == "Shell_SecondaryTrayWnd" || c == "MultitaskingViewFrame" ||
                c == "TaskSwitcherWnd" || c == "XamlExplorerHostIslandWindow")
                return false;

            int style = GetWindowLong(fg, GWL_STYLE);
            if ((style & WS_CAPTION) != 0) return false;

            RECT r;
            if (!GetWindowRect(fg, out r)) return false;

            IntPtr monitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
            if (monitor == IntPtr.Zero) return false;

            MONITORINFO mi = new MONITORINFO();
            mi.cbSize = Marshal.SizeOf(typeof(MONITORINFO));
            if (!GetMonitorInfo(monitor, ref mi)) return false;

            const int tol = 2;
            return r.Left <= mi.rcMonitor.Left + tol &&
                   r.Top <= mi.rcMonitor.Top + tol &&
                   r.Right >= mi.rcMonitor.Right - tol &&
                   r.Bottom >= mi.rcMonitor.Bottom - tol;
        }

        [DllImport("user32.dll")]
        public static extern bool PrintWindow(IntPtr hwnd, IntPtr hdcBlt, uint nFlags);

        [DllImport("gdi32.dll")]
        public static extern bool DeleteObject(IntPtr hObject);

        public const uint PW_RENDERFULLCONTENT = 0x00000002;

        public static BitmapSource CaptureWindowThumbnail(IntPtr hwnd, int maxW, int maxH)
        {
            if (hwnd == IntPtr.Zero || !IsWindowVisible(hwnd) || IsIconic(hwnd)) return null;
            try
            {
                RECT r;
                if (!GetWindowRect(hwnd, out r)) return null;
                int w = r.Right - r.Left;
                int h = r.Bottom - r.Top;
                if (w < 40 || h < 40) return null;

                using (System.Drawing.Bitmap full = new System.Drawing.Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                {
                    bool ok = false;
                    using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(full))
                    {
                        IntPtr hdc = g.GetHdc();
                        try
                        {
                            ok = PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT);
                            if (!ok) ok = PrintWindow(hwnd, hdc, 0);
                        }
                        finally { g.ReleaseHdc(hdc); }
                    }
                    if (!ok) return null;

                    // Downscale cleanly to compact thumbnail size (~100KB) so memory stays tiny!
                    double scale = Math.Min((double)maxW / w, (double)maxH / h);
                    if (scale > 1.0) scale = 1.0;
                    int tw = Math.Max(32, (int)Math.Round(w * scale));
                    int th = Math.Max(20, (int)Math.Round(h * scale));

                    using (System.Drawing.Bitmap thumb = new System.Drawing.Bitmap(tw, th, System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    {
                        using (System.Drawing.Graphics tg = System.Drawing.Graphics.FromImage(thumb))
                        {
                            tg.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                            tg.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.HighQuality;
                            tg.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                            tg.DrawImage(full, 0, 0, tw, th);
                        }

                        IntPtr hBmp = thumb.GetHbitmap();
                        try
                        {
                            BitmapSource src = Imaging.CreateBitmapSourceFromHBitmap(
                                hBmp, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                            src.Freeze();
                            return src;
                        }
                        finally { DeleteObject(hBmp); }
                    }
                }
            }
            catch { return null; }
        }

        [DllImport("user32.dll")]
        public static extern bool GetCursorPos(out POINT lpPoint);

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

        [DllImport("user32.dll")]
        public static extern bool LockWorkStation();

        [DllImport("user32.dll")]
        public static extern IntPtr GetKeyboardLayout(uint idThread);

        [DllImport("user32.dll")]
        public static extern bool GetGUIThreadInfo(uint idThread, ref GUITHREADINFO lpgui);

        [DllImport("imm32.dll")]
        public static extern IntPtr ImmGetDefaultIMEWnd(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern IntPtr SetWinEventHook(uint eventMin, uint eventMax, IntPtr hmodWinEventProc, WinEventDelegate lpfnWinEventProc, uint idProcess, uint idThread, uint dwFlags);

        [DllImport("user32.dll")]
        public static extern bool UnhookWinEvent(IntPtr hWinEventHook);

        [DllImport("kernel32.dll")]
        public static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, uint dwProcessId);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern bool QueryFullProcessImageName(IntPtr hProcess, int dwFlags, StringBuilder lpExeName, ref int lpdwSize);

        [DllImport("kernel32.dll")]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll")]
        public static extern bool SetProcessWorkingSetSize(IntPtr proc, int min, int max);

        // Win32 cross-process memory & window helpers for System Tray reader
        public const uint PROCESS_VM_OPERATION = 0x0008;
        public const uint PROCESS_VM_READ = 0x0010;
        public const uint MEM_COMMIT = 0x1000;
        public const uint MEM_RESERVE = 0x2000;
        public const uint MEM_RELEASE = 0x8000;
        public const uint PAGE_READWRITE = 0x04;
        public const uint TB_BUTTONCOUNT = 0x0418;
        public const uint TB_GETBUTTON = 0x0417;
        public const byte TBSTATE_HIDDEN = 0x08;
        public const uint WM_LBUTTONDOWN = 0x0201;
        public const uint WM_LBUTTONUP = 0x0202;
        public const uint WM_LBUTTONDBLCLK = 0x0203;
        public const uint WM_RBUTTONDOWN = 0x0204;
        public const uint WM_RBUTTONUP = 0x0205;
        public const uint WM_CONTEXTMENU = 0x007B;
        public const uint NIN_SELECT = 0x0400;
        public const uint ASFW_ANY = 0xFFFFFFFF;

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr VirtualAllocEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint flAllocationType, uint flProtect);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool VirtualFreeEx(IntPtr hProcess, IntPtr lpAddress, uint dwSize, uint dwFreeType);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int dwSize, out IntPtr lpNumberOfBytesRead);

        [DllImport("user32.dll")]
        public static extern bool IsWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool AllowSetForegroundWindow(uint dwProcessId);

        [DllImport("user32.dll")]
        public static extern bool SendNotifyMessage(IntPtr hWnd, uint Msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern IntPtr CopyIcon(IntPtr hIcon);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern IntPtr WindowFromPoint(POINT point);

        // Low-level global keyboard & mouse hooks (for Ctrl Radial Wheel + wheel page flip)
        public const int WH_KEYBOARD_LL = 13;
        public const int WH_MOUSE_LL = 14;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;
        public const int WM_MOUSEWHEEL = 0x020A;
        public const int VK_LCONTROL = 0xA2;
        public const int VK_RCONTROL = 0xA3;

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT
        {
            public POINT pt;
            public uint mouseData;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);
        public delegate IntPtr LowLevelMouseProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelMouseProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes, ref SHFILEINFO psfi, uint cbFileInfo, uint uFlags);

        [DllImport("shell32.dll", EntryPoint = "#727")]
        public static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList ppv);

        [StructLayout(LayoutKind.Sequential)]
        public struct SHQUERYRBINFO
        {
            public int cbSize;
            public long i64Size;
            public long i64NumItems;
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHQueryRecycleBin(string pszRootPath, ref SHQUERYRBINFO pSHQueryRBInfo);

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        public static extern int SHEmptyRecycleBin(IntPtr hwnd, string pszRootPath, uint dwFlags);

        public static void OpenThisPc()
        {
            try { Process.Start("explorer.exe", "shell:MyComputerFolder"); } catch { }
        }

        public static void OpenRecycleBin()
        {
            try { Process.Start("explorer.exe", "shell:RecycleBinFolder"); } catch { }
        }

        public static long GetRecycleBinItemCount()
        {
            try
            {
                SHQUERYRBINFO info = new SHQUERYRBINFO();
                info.cbSize = Marshal.SizeOf(typeof(SHQUERYRBINFO));
                if (SHQueryRecycleBin(null, ref info) == 0)
                    return info.i64NumItems;
            }
            catch { }
            return 0;
        }

        public static void EmptyRecycleBinWithConfirm(IntPtr ownerHwnd)
        {
            try { SHEmptyRecycleBin(ownerHwnd, null, 0); } catch { }
        }

        public static string GetProcessPath(uint pid)
        {
            IntPtr hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (hProc == IntPtr.Zero) return null;
            try
            {
                int size = 1024;
                StringBuilder sb = new StringBuilder(size);
                if (QueryFullProcessImageName(hProc, 0, sb, ref size))
                    return sb.ToString();
                return null;
            }
            finally { CloseHandle(hProc); }
        }

        // Tracks what FrostBar actually did, independently of the saved setting.
        // Exit paths use this so a config/actual-state mismatch cannot strand
        // the native taskbar in a hidden state.
        private static bool _nativeTaskbarHiddenByUs;

        public static bool NativeTaskbarHiddenByUs
        {
            get { return _nativeTaskbarHiddenByUs; }
        }

        public static void SetNativeTaskbarVisible(bool visible)
        {
            int cmd = visible ? SW_SHOW : SW_HIDE;
            IntPtr tray = FindWindow("Shell_TrayWnd", null);
            if (tray != IntPtr.Zero) ShowWindow(tray, cmd);

            IntPtr sec = IntPtr.Zero;
            while (true)
            {
                sec = FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null);
                if (sec == IntPtr.Zero) break;
                ShowWindow(sec, cmd);
            }

            _nativeTaskbarHiddenByUs = !visible;
        }

        public static void RestoreNativeTaskbarIfHiddenByUs()
        {
            if (_nativeTaskbarHiddenByUs)
                SetNativeTaskbarVisible(true);
        }

        public static void EnforceNativeTaskbarHidden()
        {
            // Claim responsibility even if a previous crashed instance already
            // hid the taskbar, so this instance restores it on exit.
            _nativeTaskbarHiddenByUs = true;

            IntPtr tray = FindWindow("Shell_TrayWnd", null);
            if (tray != IntPtr.Zero && IsWindowVisible(tray))
                ShowWindow(tray, SW_HIDE);

            IntPtr sec = IntPtr.Zero;
            while (true)
            {
                sec = FindWindowEx(IntPtr.Zero, sec, "Shell_SecondaryTrayWnd", null);
                if (sec == IntPtr.Zero) break;
                if (IsWindowVisible(sec)) ShowWindow(sec, SW_HIDE);
            }
        }

        public static void OpenNativeStartMenu()
        {
            IntPtr tray = FindWindow("Shell_TrayWnd", null);
            if (tray != IntPtr.Zero)
            {
                PostMessage(tray, WM_SYSCOMMAND, new IntPtr(SC_TASKLIST), IntPtr.Zero);
                return;
            }
            keybd_event(VK_CONTROL, 0, 0, UIntPtr.Zero);
            keybd_event(VK_ESCAPE, 0, 0, UIntPtr.Zero);
            keybd_event(VK_ESCAPE, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_CONTROL, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        public static void SendWinCombo(byte vk)
        {
            keybd_event(VK_LWIN, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, 0, UIntPtr.Zero);
            keybd_event(vk, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
            keybd_event(VK_LWIN, 0, KEYEVENTF_KEYUP, UIntPtr.Zero);
        }

        private static IntPtr FindDesktopShellView()
        {
            IntPtr progman = FindWindow("Progman", null);
            if (progman != IntPtr.Zero)
            {
                IntPtr defView = FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero) return defView;
            }
            IntPtr found = IntPtr.Zero;
            EnumWindows(delegate (IntPtr hwnd, IntPtr lp)
            {
                IntPtr defView = FindWindowEx(hwnd, IntPtr.Zero, "SHELLDLL_DefView", null);
                if (defView != IntPtr.Zero) { found = defView; return false; }
                return true;
            }, IntPtr.Zero);
            return found;
        }

        public static bool AreDesktopIconsVisible()
        {
            IntPtr defView = FindDesktopShellView();
            if (defView == IntPtr.Zero) return true;
            IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
            if (listView == IntPtr.Zero) return true;
            return IsWindowVisible(listView);
        }

        // Show desktop (minimize all) via Shell COM, not synthesized
        // Win+D, so the Win-key hook can never interfere.
        public static void ShowDesktop()
        {
            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                object shell = Activator.CreateInstance(shellType);
                shellType.InvokeMember("ToggleDesktop",
                    System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
                System.Runtime.InteropServices.Marshal.ReleaseComObject(shell);
            }
            catch { SendWinCombo(VK_D); }
        }

        public static void ToggleDesktopIcons()
        {
            // Directly show/hide the desktop icon layer. The WM_COMMAND
            // toggle is unreliable while screen-recording overlays are
            // active, so do both: direct visibility first, then the
            // shell command only if visibility did not change.
            IntPtr defView = FindDesktopShellView();
            if (defView == IntPtr.Zero) return;
            IntPtr listView = FindWindowEx(defView, IntPtr.Zero, "SysListView32", "FolderView");
            if (listView != IntPtr.Zero)
            {
                bool visible = IsWindowVisible(listView);
                ShowWindow(listView, visible ? SW_HIDE : SW_SHOW);
                if (IsWindowVisible(listView) != visible) return;
            }
            SendMessage(defView, WM_COMMAND, new IntPtr(0x7402), IntPtr.Zero);
        }

        public static void OpenUri(string uri)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(uri);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            catch { }
        }
    }

    public static class CoreAudioHelper
    {
        [ComImport]
        [Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")]
        private class MMDeviceEnumeratorComObject { }

        [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDeviceEnumerator
        {
            int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
            int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
        }

        [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IMMDevice
        {
            int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
        }

        [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IAudioEndpointVolume
        {
            int RegisterControlChangeNotify(IntPtr pNotify);
            int UnregisterControlChangeNotify(IntPtr pNotify);
            int GetChannelCount(out uint pnChannelCount);
            int SetMasterVolumeLevel(float fLevelDB, Guid pguidEventContext);
            int SetMasterVolumeLevelScalar(float fLevel, Guid pguidEventContext);
            int GetMasterVolumeLevel(out float pfLevelDB);
            int GetMasterVolumeLevelScalar(out float pfLevel);
            int SetChannelVolumeLevel(uint nChannel, float fLevelDB, Guid pguidEventContext);
            int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, Guid pguidEventContext);
            int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
            int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
            int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, Guid pguidEventContext);
            int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
        }

        private static IAudioEndpointVolume GetEndpoint()
        {
            try
            {
                IMMDeviceEnumerator enumerator = (IMMDeviceEnumerator)(new MMDeviceEnumeratorComObject());
                IMMDevice device;
                int hr = enumerator.GetDefaultAudioEndpoint(0, 1, out device);
                Marshal.ReleaseComObject(enumerator);
                if (hr != 0 || device == null) return null;

                Guid iid = new Guid("5CDF2C82-841E-4546-9722-0CF74078229A");
                object obj;
                hr = device.Activate(ref iid, 23, IntPtr.Zero, out obj);
                Marshal.ReleaseComObject(device);
                if (hr != 0) return null;
                return obj as IAudioEndpointVolume;
            }
            catch { return null; }
        }

        public static int GetVolumePercent()
        {
            IAudioEndpointVolume ep = GetEndpoint();
            if (ep == null) return 50;
            try
            {
                float level;
                if (ep.GetMasterVolumeLevelScalar(out level) == 0)
                    return Math.Max(0, Math.Min(100, (int)Math.Round(level * 100f)));
                return 50;
            }
            catch { return 50; }
            finally { try { Marshal.ReleaseComObject(ep); } catch { } }
        }

        public static void SetVolumePercent(int percent)
        {
            IAudioEndpointVolume ep = GetEndpoint();
            if (ep == null) return;
            try
            {
                float scalar = Math.Max(0f, Math.Min(1f, percent / 100f));
                ep.SetMasterVolumeLevelScalar(scalar, Guid.Empty);
                if (percent > 0) ep.SetMute(false, Guid.Empty);
            }
            catch { }
            finally { try { Marshal.ReleaseComObject(ep); } catch { } }
        }

        public static bool IsMuted()
        {
            IAudioEndpointVolume ep = GetEndpoint();
            if (ep == null) return false;
            try
            {
                bool muted;
                if (ep.GetMute(out muted) == 0) return muted;
                return false;
            }
            catch { return false; }
            finally { try { Marshal.ReleaseComObject(ep); } catch { } }
        }

        [DllImport("winmm.dll", CharSet = CharSet.Unicode)]
        private static extern bool PlaySound(string pszSound, IntPtr hmod, uint fdwSound);

        private const uint SND_ASYNC = 0x0001;
        private const uint SND_NODEFAULT = 0x0002;
        private const uint SND_FILENAME = 0x00020000;

        public static void PlayVolumeFeedback()
        {
            try
            {
                if (IsMuted() || GetVolumePercent() <= 0) return;
                string wav = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Media\Windows Background.wav");
                if (File.Exists(wav))
                    PlaySound(wav, IntPtr.Zero, SND_FILENAME | SND_ASYNC | SND_NODEFAULT);
                else
                    System.Media.SystemSounds.Asterisk.Play();
            }
            catch { }
        }

        public static void ToggleMute()
        {
            IAudioEndpointVolume ep = GetEndpoint();
            if (ep == null) return;
            try
            {
                bool muted;
                if (ep.GetMute(out muted) == 0)
                    ep.SetMute(!muted, Guid.Empty);
            }
            catch { }
            finally { try { Marshal.ReleaseComObject(ep); } catch { } }
        }
    }

    public struct NetworkStatusInfo
    {
        public bool IsConnected;
        public bool IsWifi;
        public string Name;
        public int SignalPercent;
    }

    public struct WifiNetworkItem
    {
        public string Ssid;
        public string ProfileName;
        public int SignalPercent;
        public bool IsConnected;
        public bool IsSecured;
        public bool HasProfile;
    }

    public static class WifiHelper
    {
        [DllImport("wlanapi.dll")]
        private static extern uint WlanOpenHandle(uint dwClientVersion, IntPtr pReserved, out uint pdwNegotiatedVersion, out IntPtr phClientHandle);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanEnumInterfaces(IntPtr hClientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanQueryInterface(IntPtr hClientHandle, ref Guid pInterfaceGuid, int OpCode, IntPtr pReserved, out uint pdwDataSize, out IntPtr ppData, IntPtr pWlanOpcodeValueType);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanGetAvailableNetworkList(IntPtr hClientHandle, ref Guid pInterfaceGuid, uint dwFlags, IntPtr pReserved, out IntPtr ppAvailableNetworkList);
        [DllImport("wlanapi.dll")]
        private static extern uint WlanConnect(IntPtr hClientHandle, ref Guid pInterfaceGuid, ref WLAN_CONNECTION_PARAMETERS pConnectionParameters, IntPtr pReserved);
        [DllImport("wlanapi.dll")]
        private static extern void WlanFreeMemory(IntPtr pMemory);

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_AVAILABLE_NETWORK
        {
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string strProfileName;
            public DOT11_SSID dot11Ssid;
            public int dot11BssType;
            public uint uNumberOfBssids;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bNetworkConnectable;
            public uint wlanNotConnectableReason;
            public uint uNumberOfPhyTypes;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 8)]
            public int[] dot11PhyTypes;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bMorePhyTypes;
            public uint wlanSignalQuality;
            [MarshalAs(UnmanagedType.Bool)]
            public bool bSecurityEnabled;
            public int dot11DefaultAuthAlgorithm;
            public int dot11DefaultCipherAlgorithm;
            public uint dwFlags;
            public uint dwReserved;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_CONNECTION_PARAMETERS
        {
            public int wlanConnectionMode;
            [MarshalAs(UnmanagedType.LPWStr)]
            public string strProfile;
            public IntPtr pDot11Ssid;
            public IntPtr pDesiredBssidList;
            public int dot11BssType;
            public uint dwFlags;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_INTERFACE_INFO
        {
            public Guid InterfaceGuid;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string strInterfaceDescription;
            public int isState;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct DOT11_SSID
        {
            public uint uSSIDLength;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            public byte[] ucSSID;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct WLAN_ASSOCIATION_ATTRIBUTES
        {
            public DOT11_SSID dot11Ssid;
            public int dot11BssType;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
            public byte[] dot11Bssid;
            public int dot11PhyType;
            public uint uDot11PhyIndex;
            public uint wlanSignalQuality;
            public uint ulRxRate;
            public uint ulTxRate;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct WLAN_CONNECTION_ATTRIBUTES
        {
            public int isState;
            public int wlanConnectionMode;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
            public string strProfileName;
            public WLAN_ASSOCIATION_ATTRIBUTES wlanAssociationAttributes;
        }

        public static NetworkStatusInfo GetStatus()
        {
            NetworkStatusInfo info = new NetworkStatusInfo { IsConnected = false, IsWifi = false, Name = "未连接网络", SignalPercent = 0 };

            IntPtr handle = IntPtr.Zero;
            IntPtr ifList = IntPtr.Zero;
            try
            {
                uint negotiated;
                if (WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle) == 0 && handle != IntPtr.Zero)
                {
                    if (WlanEnumInterfaces(handle, IntPtr.Zero, out ifList) == 0 && ifList != IntPtr.Zero)
                    {
                        int count = Marshal.ReadInt32(ifList, 0);
                        int itemOffset = 8;
                        int itemSize = Marshal.SizeOf(typeof(WLAN_INTERFACE_INFO));
                        for (int i = 0; i < count; i++)
                        {
                            IntPtr itemPtr = new IntPtr(ifList.ToInt64() + itemOffset + i * itemSize);
                            WLAN_INTERFACE_INFO iface = (WLAN_INTERFACE_INFO)Marshal.PtrToStructure(itemPtr, typeof(WLAN_INTERFACE_INFO));
                            if (iface.isState == 1)
                            {
                                IntPtr connPtr = IntPtr.Zero;
                                uint dataSize;
                                if (WlanQueryInterface(handle, ref iface.InterfaceGuid, 7, IntPtr.Zero, out dataSize, out connPtr, IntPtr.Zero) == 0 && connPtr != IntPtr.Zero)
                                {
                                    try
                                    {
                                        WLAN_CONNECTION_ATTRIBUTES attr = (WLAN_CONNECTION_ATTRIBUTES)Marshal.PtrToStructure(connPtr, typeof(WLAN_CONNECTION_ATTRIBUTES));
                                        string ssid = attr.strProfileName;
                                        if (attr.wlanAssociationAttributes.dot11Ssid.uSSIDLength > 0 && attr.wlanAssociationAttributes.dot11Ssid.ucSSID != null)
                                        {
                                            int len = (int)Math.Min(32u, attr.wlanAssociationAttributes.dot11Ssid.uSSIDLength);
                                            ssid = Encoding.UTF8.GetString(attr.wlanAssociationAttributes.dot11Ssid.ucSSID, 0, len);
                                        }
                                        info.IsConnected = true;
                                        info.IsWifi = true;
                                        info.Name = string.IsNullOrEmpty(ssid) ? "Wi-Fi 已连接" : ssid;
                                        info.SignalPercent = (int)Math.Min(100u, attr.wlanAssociationAttributes.wlanSignalQuality);
                                        return info;
                                    }
                                    finally { WlanFreeMemory(connPtr); }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (ifList != IntPtr.Zero) WlanFreeMemory(ifList);
                if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
            }

            try
            {
                NetworkInterface[] nics = NetworkInterface.GetAllNetworkInterfaces();
                for (int i = 0; i < nics.Length; i++)
                {
                    NetworkInterface nic = nics[i];
                    if (nic.OperationalStatus == OperationalStatus.Up &&
                        nic.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                        nic.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    {
                        info.IsConnected = true;
                        info.IsWifi = (nic.NetworkInterfaceType == NetworkInterfaceType.Wireless80211);
                        info.Name = info.IsWifi ? "Wi-Fi 已连接" : ("以太网 (" + nic.Name + ")");
                        info.SignalPercent = 100;
                        return info;
                    }
                }
            }
            catch { }

            return info;
        }

        public static List<WifiNetworkItem> GetAvailableNetworks()
        {
            List<WifiNetworkItem> list = new List<WifiNetworkItem>();
            Dictionary<string, WifiNetworkItem> dedup = new Dictionary<string, WifiNetworkItem>(StringComparer.OrdinalIgnoreCase);

            IntPtr handle = IntPtr.Zero;
            IntPtr ifList = IntPtr.Zero;
            IntPtr netList = IntPtr.Zero;
            try
            {
                uint negotiated;
                if (WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle) == 0 && handle != IntPtr.Zero)
                {
                    if (WlanEnumInterfaces(handle, IntPtr.Zero, out ifList) == 0 && ifList != IntPtr.Zero)
                    {
                        int ifCount = Marshal.ReadInt32(ifList, 0);
                        if (ifCount > 0)
                        {
                            IntPtr ifacePtr = new IntPtr(ifList.ToInt64() + 8);
                            WLAN_INTERFACE_INFO iface = (WLAN_INTERFACE_INFO)Marshal.PtrToStructure(ifacePtr, typeof(WLAN_INTERFACE_INFO));

                            if (WlanGetAvailableNetworkList(handle, ref iface.InterfaceGuid, 0, IntPtr.Zero, out netList) == 0 && netList != IntPtr.Zero)
                            {
                                int count = Marshal.ReadInt32(netList, 0);
                                int itemSize = Marshal.SizeOf(typeof(WLAN_AVAILABLE_NETWORK));
                                for (int i = 0; i < count; i++)
                                {
                                    IntPtr pItem = new IntPtr(netList.ToInt64() + 8 + i * itemSize);
                                    WLAN_AVAILABLE_NETWORK net = (WLAN_AVAILABLE_NETWORK)Marshal.PtrToStructure(pItem, typeof(WLAN_AVAILABLE_NETWORK));
                                    if (net.dot11Ssid.uSSIDLength == 0 || net.dot11Ssid.ucSSID == null) continue;

                                    int len = (int)Math.Min(32u, net.dot11Ssid.uSSIDLength);
                                    string ssid = Encoding.UTF8.GetString(net.dot11Ssid.ucSSID, 0, len).Trim();
                                    if (ssid.Length == 0) continue;

                                    WifiNetworkItem item = new WifiNetworkItem
                                    {
                                        Ssid = ssid,
                                        ProfileName = net.strProfileName ?? "",
                                        SignalPercent = (int)Math.Min(100u, net.wlanSignalQuality),
                                        IsConnected = (net.dwFlags & 1u) != 0,
                                        HasProfile = (net.dwFlags & 2u) != 0 || !string.IsNullOrEmpty(net.strProfileName),
                                        IsSecured = net.bSecurityEnabled
                                    };

                                    WifiNetworkItem existing;
                                    if (!dedup.TryGetValue(ssid, out existing) || item.IsConnected || (!existing.IsConnected && item.SignalPercent > existing.SignalPercent))
                                        dedup[ssid] = item;
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (netList != IntPtr.Zero) WlanFreeMemory(netList);
                if (ifList != IntPtr.Zero) WlanFreeMemory(ifList);
                if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
            }

            list.AddRange(dedup.Values);
            list.Sort(delegate (WifiNetworkItem a, WifiNetworkItem b)
            {
                if (a.IsConnected != b.IsConnected) return a.IsConnected ? -1 : 1;
                if (a.HasProfile != b.HasProfile) return a.HasProfile ? -1 : 1;
                return b.SignalPercent.CompareTo(a.SignalPercent);
            });
            return list;
        }

        public static bool ConnectSavedProfile(string profileName)
        {
            if (string.IsNullOrEmpty(profileName)) return false;
            IntPtr handle = IntPtr.Zero;
            IntPtr ifList = IntPtr.Zero;
            try
            {
                uint negotiated;
                if (WlanOpenHandle(2, IntPtr.Zero, out negotiated, out handle) == 0 && handle != IntPtr.Zero)
                {
                    if (WlanEnumInterfaces(handle, IntPtr.Zero, out ifList) == 0 && ifList != IntPtr.Zero)
                    {
                        int ifCount = Marshal.ReadInt32(ifList, 0);
                        if (ifCount > 0)
                        {
                            IntPtr ifacePtr = new IntPtr(ifList.ToInt64() + 8);
                            WLAN_INTERFACE_INFO iface = (WLAN_INTERFACE_INFO)Marshal.PtrToStructure(ifacePtr, typeof(WLAN_INTERFACE_INFO));

                            WLAN_CONNECTION_PARAMETERS p = new WLAN_CONNECTION_PARAMETERS
                            {
                                wlanConnectionMode = 0, // wlan_connection_mode_profile
                                strProfile = profileName,
                                pDot11Ssid = IntPtr.Zero,
                                pDesiredBssidList = IntPtr.Zero,
                                dot11BssType = 1, // infrastructure
                                dwFlags = 0
                            };
                            return WlanConnect(handle, ref iface.InterfaceGuid, ref p, IntPtr.Zero) == 0;
                        }
                    }
                }
            }
            catch { }
            finally
            {
                if (ifList != IntPtr.Zero) WlanFreeMemory(ifList);
                if (handle != IntPtr.Zero) WlanCloseHandle(handle, IntPtr.Zero);
            }
            return false;
        }

        public static void OpenWifiSettings()
        {
            Native.OpenUri("ms-settings:network-wifi");
        }

        public static void OpenWifiFlyout()
        {
            Native.OpenUri("ms-settings:network-wifi");
        }
    }

    public static class ImeHelper
    {
        public static bool GetForegroundImeInfo(IntPtr excludeHwnd, out string shortLabel, out string fullTip, out bool isChineseNative)
        {
            shortLabel = "中";
            fullTip = "中文输入法";
            isChineseNative = true;

            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == excludeHwnd) return false;

                uint pid;
                uint threadId = Native.GetWindowThreadProcessId(fg, out pid);
                if (threadId == 0) return false;

                IntPtr targetHwnd = fg;
                Native.GUITHREADINFO gti = new Native.GUITHREADINFO();
                gti.cbSize = Marshal.SizeOf(typeof(Native.GUITHREADINFO));
                if (Native.GetGUIThreadInfo(threadId, ref gti) && gti.hwndFocus != IntPtr.Zero)
                    targetHwnd = gti.hwndFocus;

                IntPtr hkl = Native.GetKeyboardLayout(threadId);
                int langId = (int)(hkl.ToInt64() & 0xFFFF);
                int primaryLang = langId & 0x3FF;

                // Non-CJK layouts (e.g. English US 0x0409)
                if (primaryLang == 0x09)
                {
                    shortLabel = "英";
                    fullTip = "英语键盘 (ENG) · 左键切换 / 右键选输入法";
                    isChineseNative = false;
                    return true;
                }
                if (primaryLang == 0x11)
                {
                    shortLabel = "日";
                    fullTip = "日语输入法 · 左键切换 / 右键更多";
                    isChineseNative = true;
                    return true;
                }
                if (primaryLang == 0x12)
                {
                    shortLabel = "韩";
                    fullTip = "韩语输入法 · 左键切换 / 右键更多";
                    isChineseNative = true;
                    return true;
                }

                // Chinese layout (0x0804 / 0x0404): query live IME open status & conversion mode
                IntPtr imeWnd = Native.ImmGetDefaultIMEWnd(targetHwnd);
                if (imeWnd == IntPtr.Zero && targetHwnd != fg)
                    imeWnd = Native.ImmGetDefaultIMEWnd(fg);

                if (imeWnd != IntPtr.Zero)
                {
                    IntPtr openRes;
                    IntPtr convRes;
                    IntPtr ok1 = Native.SendMessageTimeout(imeWnd, Native.WM_IME_CONTROL, new IntPtr(Native.IMC_GETOPENSTATUS), IntPtr.Zero, 2, 60, out openRes);
                    IntPtr ok2 = Native.SendMessageTimeout(imeWnd, Native.WM_IME_CONTROL, new IntPtr(Native.IMC_GETCONVERSIONMODE), IntPtr.Zero, 2, 60, out convRes);

                    if (ok1 != IntPtr.Zero && ok2 != IntPtr.Zero)
                    {
                        bool isOpen = openRes != IntPtr.Zero;
                        int mode = convRes.ToInt32();
                        bool nativeMode = (mode & Native.IME_CMODE_NATIVE) != 0;
                        isChineseNative = isOpen && nativeMode;
                        shortLabel = isChineseNative ? "中" : "英";
                        fullTip = isChineseNative
                            ? "输入法：中文（左键切换中/英 · 右键切换输入法）"
                            : "输入法：英文（左键切换中/英 · 右键切换输入法）";
                        return true;
                    }
                }

                shortLabel = "中";
                fullTip = "中文输入法（左键切换中/英 · 右键切换输入法）";
                isChineseNative = true;
                return true;
            }
            catch
            {
                return false;
            }
        }

        public static void ToggleChineseEnglish(IntPtr excludeHwnd, IntPtr lastRealFg)
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if (fg == IntPtr.Zero || fg == excludeHwnd)
                {
                    if (lastRealFg != IntPtr.Zero && Native.IsWindowVisible(lastRealFg))
                    {
                        Native.SetForegroundWindow(lastRealFg);
                        fg = lastRealFg;
                    }
                }

                if (fg != IntPtr.Zero && fg != excludeHwnd)
                {
                    uint pid;
                    uint threadId = Native.GetWindowThreadProcessId(fg, out pid);
                    IntPtr hkl = Native.GetKeyboardLayout(threadId);
                    int primaryLang = ((int)(hkl.ToInt64() & 0xFFFF)) & 0x3FF;
                    if (primaryLang == 0x09)
                    {
                        SwitchInputMethod(excludeHwnd, lastRealFg);
                        return;
                    }
                }
            }
            catch { }

            // Reliable instant toggle for BOTH Sogou Pinyin & Microsoft Pinyin (TSF IMEs ignore cross-process IMC_SETCONVERSIONMODE):
            // SendInput with VK_LSHIFT + real hardware scan code (0x2A) toggles 中 <-> 英 in <15ms!
            Native.SendKeyTap(Native.VK_LSHIFT);
        }

        public static void SwitchInputMethod(IntPtr excludeHwnd, IntPtr lastRealFg)
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if ((fg == IntPtr.Zero || fg == excludeHwnd) && lastRealFg != IntPtr.Zero && Native.IsWindowVisible(lastRealFg))
                    Native.SetForegroundWindow(lastRealFg);
            }
            catch { }
            // Ctrl + Shift cycles TSF IMEs (e.g. Sogou <-> Microsoft Pinyin) instantaneously without popup delay!
            Native.SendKeyCombo(Native.VK_CONTROL, Native.VK_LSHIFT);
        }

        public static void OpenSystemImeSwitcher(IntPtr excludeHwnd, IntPtr lastRealFg)
        {
            try
            {
                IntPtr fg = Native.GetForegroundWindow();
                if ((fg == IntPtr.Zero || fg == excludeHwnd) && lastRealFg != IntPtr.Zero && Native.IsWindowVisible(lastRealFg))
                    Native.SetForegroundWindow(lastRealFg);
            }
            catch { }
            Native.SendKeyCombo(Native.VK_LWIN, Native.VK_SPACE);
        }
    }

    public static class FrostLog
    {
        private static readonly object SyncRoot = new object();
        private const long MaxLogBytes = 1024 * 1024;

        public static void Write(string message)
        {
            Write(message, null);
        }

        public static void Write(string message, Exception ex)
        {
            try
            {
                string line = string.Format("{0:yyyy-MM-dd HH:mm:ss} {1}{2}",
                    DateTime.Now,
                    message,
                    ex == null ? "" : " | " + ex.GetType().Name + ": " + ex.Message);
                lock (SyncRoot)
                {
                    if (!TryAppend(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FrostBar.log"), line))
                    {
                        string dir = Path.Combine(
                            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                            "FrostBar");
                        Directory.CreateDirectory(dir);
                        TryAppend(Path.Combine(dir, "FrostBar.log"), line);
                    }
                }
            }
            catch { }
        }

        private static bool TryAppend(string path, string line)
        {
            try
            {
                if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                {
                    string oldPath = path + ".old";
                    if (File.Exists(oldPath)) File.Delete(oldPath);
                    File.Move(path, oldPath);
                }
                File.AppendAllText(path, line + Environment.NewLine, Encoding.UTF8);
                return true;
            }
            catch
            {
                return false;
            }
        }
    }

    public static class DesktopOrganizer
    {
        private static readonly string UndoLogPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "last_organize.log");

        private static readonly Dictionary<string, string> ExtToCategory = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Shortcuts / Apps
            { ".lnk", "常用软件" }, { ".url", "常用软件" }, { ".appref-ms", "常用软件" },
            // Images
            { ".jpg", "图片素材" }, { ".jpeg", "图片素材" }, { ".png", "图片素材" }, { ".gif", "图片素材" },
            { ".bmp", "图片素材" }, { ".webp", "图片素材" }, { ".svg", "图片素材" }, { ".ico", "图片素材" },
            { ".psd", "图片素材" }, { ".heic", "图片素材" }, { ".tif", "图片素材" }, { ".tiff", "图片素材" },
            // Documents
            { ".doc", "文档资料" }, { ".docx", "文档资料" }, { ".pdf", "文档资料" }, { ".xls", "文档资料" },
            { ".xlsx", "文档资料" }, { ".ppt", "文档资料" }, { ".pptx", "文档资料" }, { ".txt", "文档资料" },
            { ".md", "文档资料" }, { ".csv", "文档资料" }, { ".wps", "文档资料" }, { ".rtf", "文档资料" },
            { ".epub", "文档资料" }, { ".et", "文档资料" }, { ".dps", "文档资料" },
            // Audio / Video
            { ".mp4", "音视频" }, { ".mkv", "音视频" }, { ".avi", "音视频" }, { ".mov", "音视频" },
            { ".wmv", "音视频" }, { ".flv", "音视频" }, { ".webm", "音视频" }, { ".mp3", "音视频" },
            { ".wav", "音视频" }, { ".flac", "音视频" }, { ".aac", "音视频" }, { ".m4a", "音视频" }, { ".ogg", "音视频" },
            // Archives & Installers
            { ".zip", "压缩与安装包" }, { ".rar", "压缩与安装包" }, { ".7z", "压缩与安装包" }, { ".tar", "压缩与安装包" },
            { ".gz", "压缩与安装包" }, { ".iso", "压缩与安装包" }, { ".exe", "压缩与安装包" }, { ".msi", "压缩与安装包" },
            { ".apk", "压缩与安装包" }, { ".cab", "压缩与安装包" },
            // Code & Config
            { ".cs", "代码与脚本" }, { ".py", "代码与脚本" }, { ".js", "代码与脚本" }, { ".ts", "代码与脚本" },
            { ".html", "代码与脚本" }, { ".css", "代码与脚本" }, { ".json", "代码与脚本" }, { ".xml", "代码与脚本" },
            { ".yaml", "代码与脚本" }, { ".yml", "代码与脚本" }, { ".ini", "代码与脚本" }, { ".bat", "代码与脚本" },
            { ".ps1", "代码与脚本" }, { ".sh", "代码与脚本" }, { ".sql", "代码与脚本" }, { ".java", "代码与脚本" },
            { ".cpp", "代码与脚本" }, { ".c", "代码与脚本" }, { ".h", "代码与脚本" }, { ".log", "代码与脚本" }
        };

        public static bool CanUndo()
        {
            try
            {
                if (!File.Exists(UndoLogPath)) return false;
                foreach (string line in File.ReadAllLines(UndoLogPath, Encoding.UTF8))
                {
                    if (!string.IsNullOrEmpty(line) && line[0] != '#' && line.IndexOf('|') > 0)
                        return true;
                }
                return false;
            }
            catch (Exception ex)
            {
                FrostLog.Write("读取整理撤销记录失败", ex);
                return false;
            }
        }

        private static List<List<string>> ReadUndoBatches()
        {
            List<List<string>> batches = new List<List<string>>();
            if (!File.Exists(UndoLogPath)) return batches;

            List<string> current = null;
            foreach (string line in File.ReadAllLines(UndoLogPath, Encoding.UTF8))
            {
                if (line.StartsWith("#batch ", StringComparison.Ordinal))
                {
                    current = new List<string>();
                    current.Add(line);
                    batches.Add(current);
                }
                else if (!string.IsNullOrEmpty(line))
                {
                    if (current == null)
                    {
                        // Legacy single-batch log written by older versions.
                        current = new List<string>();
                        batches.Add(current);
                    }
                    current.Add(line);
                }
            }
            return batches;
        }

        private static bool WriteUndoBatches(List<List<string>> batches)
        {
            try
            {
                if (batches.Count == 0)
                {
                    if (File.Exists(UndoLogPath)) File.Delete(UndoLogPath);
                    return true;
                }

                List<string> lines = new List<string>();
                foreach (List<string> batch in batches) lines.AddRange(batch);

                string tmpPath = UndoLogPath + ".tmp";
                File.WriteAllLines(tmpPath, lines.ToArray(), Encoding.UTF8);
                if (File.Exists(UndoLogPath))
                    File.Replace(tmpPath, UndoLogPath, null);
                else
                    File.Move(tmpPath, UndoLogPath);
                return true;
            }
            catch (Exception ex)
            {
                FrostLog.Write("写入整理撤销记录失败", ex);
                return false;
            }
        }

        private static bool IsFrostBarOwnFile(string path)
        {
            string name = Path.GetFileName(path);
            if (string.Equals(path, UndoLogPath, StringComparison.OrdinalIgnoreCase)) return true;

            string baseDir = AppDomain.CurrentDomain.BaseDirectory;
            string dir = Path.GetDirectoryName(path);
            if (!string.Equals(dir, baseDir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                    StringComparison.OrdinalIgnoreCase))
                return false;

            return string.Equals(name, "FrostBar.ini", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "FrostBar.ini.bak", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "FrostBar.ini.tmp", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "FrostBar.log", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "FrostBar.log.old", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "last_organize.log", StringComparison.OrdinalIgnoreCase)
                || string.Equals(name, "恢复原生任务栏.bat", StringComparison.OrdinalIgnoreCase);
        }

        private static string GetActiveWallpaperPath()
        {
            try
            {
                StringBuilder sb = new StringBuilder(512);
                if (Native.SystemParametersInfo(Native.SPI_GETDESKWALLPAPER, (uint)sb.Capacity, sb, 0))
                    return sb.ToString();
            }
            catch { }
            return null;
        }

        public static string OrganizeFolder(string folderPath, out int movedCount, out int folderCount)
        {
            movedCount = 0;
            folderCount = 0;
            if (string.IsNullOrEmpty(folderPath) || !Directory.Exists(folderPath))
                return "目标文件夹不存在";

            try
            {
                if ((File.GetAttributes(folderPath) & FileAttributes.ReparsePoint) != 0)
                    return "目标是链接文件夹，为避免误移链接外文件，已取消整理";
            }
            catch (Exception ex)
            {
                FrostLog.Write("检查整理目标文件夹失败: " + folderPath, ex);
                return "无法确认目标文件夹状态，已取消整理";
            }

            string activeWallpaper = GetActiveWallpaperPath();
            string selfExe = null;
            try { selfExe = Process.GetCurrentProcess().MainModule.FileName; } catch { }

            List<string> plannedSrc = new List<string>();
            List<string> plannedDst = new List<string>();
            List<string> createdDirs = new List<string>();
            int skippedCount = 0;

            string[] files;
            try
            {
                files = Directory.GetFiles(folderPath);
            }
            catch (Exception ex)
            {
                FrostLog.Write("读取整理目标文件夹失败: " + folderPath, ex);
                return "无法读取目标文件夹，已取消整理";
            }

            foreach (string src in files)
            {
                try
                {
                    string name = Path.GetFileName(src);
                    if (string.Equals(name, "desktop.ini", StringComparison.OrdinalIgnoreCase)) { skippedCount++; continue; }

                    FileAttributes attr = File.GetAttributes(src);
                    if ((attr & FileAttributes.Hidden) != 0
                        || (attr & FileAttributes.System) != 0
                        || (attr & FileAttributes.ReparsePoint) != 0)
                    {
                        skippedCount++;
                        continue;
                    }

                    // Never move the active wallpaper, FrostBar itself, or its
                    // config/log/undo files when the portable folder is organized.
                    if (!string.IsNullOrEmpty(activeWallpaper)
                        && string.Equals(src, activeWallpaper, StringComparison.OrdinalIgnoreCase)) { skippedCount++; continue; }
                    if (!string.IsNullOrEmpty(selfExe)
                        && string.Equals(src, selfExe, StringComparison.OrdinalIgnoreCase)) { skippedCount++; continue; }
                    if (IsFrostBarOwnFile(src)) { skippedCount++; continue; }

                    string ext = Path.GetExtension(src) ?? "";
                    string category;
                    if (!ExtToCategory.TryGetValue(ext, out category))
                        category = "其他文件";

                    string catDir = Path.Combine(folderPath, category);
                    if (Directory.Exists(catDir)
                        && (File.GetAttributes(catDir) & FileAttributes.ReparsePoint) != 0)
                    {
                        // A pre-planted junction/symlink must not redirect
                        // organized files outside the chosen folder.
                        skippedCount++;
                        continue;
                    }
                    if (!Directory.Exists(catDir) && !createdDirs.Contains(catDir))
                        createdDirs.Add(catDir);

                    string dst = GetUniqueDestPath(catDir, name);
                    if (plannedDst.Contains(dst)) { skippedCount++; continue; }

                    plannedSrc.Add(src);
                    plannedDst.Add(dst);
                }
                catch (Exception ex)
                {
                    skippedCount++;
                    FrostLog.Write("规划整理文件失败: " + src, ex);
                }
            }

            if (plannedSrc.Count == 0)
                return skippedCount > 0
                    ? string.Format("没有可整理的文件（跳过 {0} 个受保护或链接文件）", skippedCount)
                    : "当前文件夹已经很整洁，无需整理";

            // Persist the undo batch BEFORE moving anything. If this fails,
            // abort instead of moving files with no way back.
            List<List<string>> batches;
            try
            {
                batches = ReadUndoBatches();
            }
            catch (Exception ex)
            {
                FrostLog.Write("读取整理撤销记录失败", ex);
                return "无法读取撤销记录，已取消整理，未移动任何文件";
            }

            List<string> batch = new List<string>();
            batch.Add("#batch " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            foreach (string dir in createdDirs) batch.Add("#created|" + dir);
            for (int i = 0; i < plannedSrc.Count; i++)
                batch.Add(plannedSrc[i] + "|" + plannedDst[i]);
            batches.Add(batch);

            if (!WriteUndoBatches(batches))
                return "无法写入撤销记录，已取消整理，未移动任何文件";

            HashSet<string> touchedFolders = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int failedCount = 0;
            for (int i = 0; i < plannedSrc.Count; i++)
            {
                try
                {
                    string catDir = Path.GetDirectoryName(plannedDst[i]);
                    if (!Directory.Exists(catDir)) Directory.CreateDirectory(catDir);
                    File.Move(plannedSrc[i], plannedDst[i]);
                    touchedFolders.Add(catDir);
                    movedCount++;
                }
                catch (Exception ex)
                {
                    failedCount++;
                    FrostLog.Write("整理移动文件失败: " + plannedSrc[i] + " -> " + plannedDst[i], ex);
                }
            }

            folderCount = touchedFolders.Count;

            if (movedCount == 0)
            {
                // Nothing actually moved; drop the batch we just recorded.
                batches.RemoveAt(batches.Count - 1);
                WriteUndoBatches(batches);
                return string.Format("整理失败，{0} 个文件未能移动，未改变原文件位置", failedCount);
            }

            string message = string.Format("已整理 {0} 个文件到 {1} 个分类文件夹", movedCount, folderCount);
            if (failedCount > 0) message += string.Format("；{0} 个未能移动", failedCount);
            if (skippedCount > 0) message += string.Format("；跳过 {0} 个受保护或链接文件", skippedCount);
            return message;
        }

        public static string UndoLastOrganize(out int restoredCount)
        {
            restoredCount = 0;
            if (!CanUndo()) return "暂无可撤销的整理记录";

            List<List<string>> batches;
            try
            {
                batches = ReadUndoBatches();
            }
            catch (Exception ex)
            {
                FrostLog.Write("读取整理撤销记录失败", ex);
                return "无法读取撤销记录，未移动任何文件";
            }
            if (batches.Count == 0) return "暂无可撤销的整理记录";

            List<string> batch = batches[batches.Count - 1];
            List<string> createdDirs = new List<string>();
            List<string> entries = new List<string>();
            foreach (string line in batch)
            {
                if (line.StartsWith("#created|", StringComparison.Ordinal))
                    createdDirs.Add(line.Substring("#created|".Length));
                else if (!string.IsNullOrEmpty(line) && line[0] != '#')
                    entries.Add(line);
            }

            List<string> remainingEntries = new List<string>();
            int failedCount = 0;
            int missingCount = 0;

            for (int i = entries.Count - 1; i >= 0; i--)
            {
                string line = entries[i];
                int sep = line.IndexOf('|');
                if (sep <= 0) continue;
                string origSrc = line.Substring(0, sep);
                string movedDst = line.Substring(sep + 1);

                if (!File.Exists(movedDst))
                {
                    if (File.Exists(origSrc))
                    {
                        // Never moved, or already restored by hand.
                        continue;
                    }
                    missingCount++;
                    remainingEntries.Insert(0, line);
                    continue;
                }

                try
                {
                    string parentDir = Path.GetDirectoryName(origSrc);
                    if (!string.IsNullOrEmpty(parentDir) && !Directory.Exists(parentDir))
                        Directory.CreateDirectory(parentDir);

                    string target = File.Exists(origSrc)
                        ? GetUniqueDestPath(parentDir, Path.GetFileName(origSrc))
                        : origSrc;
                    File.Move(movedDst, target);
                    restoredCount++;
                }
                catch (Exception ex)
                {
                    failedCount++;
                    remainingEntries.Insert(0, line);
                    FrostLog.Write("撤销整理失败: " + movedDst + " -> " + origSrc, ex);
                }
            }

            // Only remove category folders this batch created, and only
            // when they are empty. Pre-existing user folders stay untouched.
            foreach (string dir in createdDirs)
            {
                try
                {
                    if (Directory.Exists(dir)
                        && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) == 0
                        && Directory.GetFiles(dir).Length == 0
                        && Directory.GetDirectories(dir).Length == 0)
                    {
                        Directory.Delete(dir, false);
                    }
                }
                catch (Exception ex)
                {
                    FrostLog.Write("清理整理分类文件夹失败: " + dir, ex);
                }
            }

            batches.RemoveAt(batches.Count - 1);
            if (remainingEntries.Count > 0)
            {
                List<string> remainingBatch = new List<string>();
                remainingBatch.Add("#batch " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " (partial undo)");
                foreach (string dir in createdDirs) remainingBatch.Add("#created|" + dir);
                remainingBatch.AddRange(remainingEntries);
                batches.Add(remainingBatch);
            }

            bool saved = WriteUndoBatches(batches);

            string message;
            if (restoredCount > 0)
                message = string.Format("已撤销整理，恢复 {0} 个文件原位", restoredCount);
            else if (failedCount == 0 && missingCount == 0)
                message = "文件已在原位，无需恢复";
            else
                message = "未能恢复文件";

            if (failedCount > 0) message += string.Format("；{0} 个恢复失败，记录已保留可重试", failedCount);
            if (missingCount > 0) message += string.Format("；{0} 个文件未找到，记录已保留", missingCount);
            if (!saved) message += "；撤销记录更新失败，请查看 FrostBar.log";
            return message;
        }

        private static string GetUniqueDestPath(string dir, string fileName)
        {
            string dst = Path.Combine(dir, fileName);
            if (!File.Exists(dst)) return dst;
            string stem = Path.GetFileNameWithoutExtension(fileName);
            string ext = Path.GetExtension(fileName);
            for (int n = 1; n < 999; n++)
            {
                string alt = Path.Combine(dir, string.Format("{0} ({1}){2}", stem, n, ext));
                if (!File.Exists(alt)) return alt;
            }
            return dst;
        }
    }

    public static class ShortcutHelper
    {
        public static string ResolveShortcut(string lnkPath)
        {
            if (string.IsNullOrEmpty(lnkPath)) return null;
            if (!lnkPath.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) return lnkPath;
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return null;
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut",
                    System.Reflection.BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                object target = shortcut.GetType().InvokeMember("TargetPath",
                    System.Reflection.BindingFlags.GetProperty, null, shortcut, null);
                Marshal.ReleaseComObject(shortcut);
                Marshal.ReleaseComObject(shell);
                return target as string;
            }
            catch { return null; }
        }
    }

    public class AppConfig
    {
        public FrostTheme Theme;
        public int OpacityPercent;    // 10..92
        public int BlurStrength;      // 10..60
        public int CornerRadius;      // 0..28
        public int IconSize;          // 24..44
        public int StackIconSize;     // 32..96 (desktop drawer icons, Ctrl+wheel resizable)
        public int BarWidthPercent;   // 0 = Auto compact, 30..98 = % of screen width
        public int BottomMargin;      // 0..36
        public BarAnchorMode AnchorMode;
        public double CustomLeft;
        public double CustomTop;
        public bool LockPosition;
        public AutoHideMode AutoHide;
        public bool HideInFullscreen;
        public HoverEffectMode HoverEffect;
        public bool HideNativeTaskbar;
        public bool UseCustomStartMenu;
        public bool DefaultsV2Applied;
        public bool ShowClock;
        public bool ShowImeIndicator;
        public bool ShowSystemControls;
        public bool ShowDesktopStack;
        public bool ShowDesktopToggle;
        public bool ShowSystemFolders; // This PC + Recycle Bin quick icons
        public bool ShowTrayButton;
        public bool ShowOrbButton;
        public bool ShowSettingsButton;
        public bool ShowCatPet;
        public int CatSize;
        public string CatPack; // "Cat3D", "DefaultCat", or "Custom"
        public CatCoatStyle CatCoat;
        public bool OrbMode;
        public double OrbLeft;
        public double OrbTop;
        public OrbShapeMode OrbShape;
        public int OrbScalePercent; // 70..165
        public RadialTriggerMode RadialTrigger;
        public List<string> PinnedPaths;

        public AppConfig()
        {
            Theme = FrostTheme.Dark;
            OpacityPercent = 54;
            BlurStrength = 34;
            CornerRadius = 20;
            IconSize = 32;
            StackIconSize = 54;
            BarWidthPercent = 0;
            BottomMargin = 12;
            AnchorMode = BarAnchorMode.BottomCenter;
            CustomLeft = -1;
            CustomTop = -1;
            LockPosition = false;
            AutoHide = AutoHideMode.Off;
            HideInFullscreen = true;
            HoverEffect = HoverEffectMode.DockWave;
            HideNativeTaskbar = true;
            UseCustomStartMenu = true;
            DefaultsV2Applied = true;
            ShowClock = true;
            ShowImeIndicator = true;
            ShowSystemControls = true;
            ShowDesktopStack = true;
            ShowDesktopToggle = true;
            ShowSystemFolders = true;
            ShowTrayButton = true;
            ShowOrbButton = true;
            ShowSettingsButton = true;
            ShowCatPet = true;
            CatSize = 54;
            CatPack = "Cat3D";
            CatCoat = CatCoatStyle.CreamOrange;
            OrbMode = false;
            OrbLeft = -1;
            OrbTop = -1;
            OrbShape = OrbShapeMode.Pill;
            OrbScalePercent = 100;
            RadialTrigger = RadialTriggerMode.HoldCtrl;
            PinnedPaths = new List<string>();
        }

        private static string _resolvedConfigPath;

        public static string ConfigPath
        {
            get
            {
                if (_resolvedConfigPath != null) return _resolvedConfigPath;

                string portablePath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "FrostBar.ini");
                if (File.Exists(portablePath) || IsDirectoryWritable(AppDomain.CurrentDomain.BaseDirectory))
                {
                    _resolvedConfigPath = portablePath;
                    return _resolvedConfigPath;
                }

                // Installed into a read-only location (e.g. Program Files):
                // fall back to per-user AppData instead of silently losing
                // every setting change.
                try
                {
                    string dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "FrostBar");
                    Directory.CreateDirectory(dir);
                    _resolvedConfigPath = Path.Combine(dir, "FrostBar.ini");
                }
                catch (Exception ex)
                {
                    FrostLog.Write("无法创建 AppData 配置目录，回退到便携路径", ex);
                    _resolvedConfigPath = portablePath;
                }
                return _resolvedConfigPath;
            }
        }

        private static bool IsDirectoryWritable(string dir)
        {
            string probe = Path.Combine(dir, ".frostbar-write-test-" + Guid.NewGuid().ToString("N"));
            try
            {
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return true;
            }
            catch
            {
                try { if (File.Exists(probe)) File.Delete(probe); } catch { }
                return false;
            }
        }

        public bool IsLightTheme { get { return Theme == FrostTheme.Light; } }

        public Color GetTintColor()
        {
            byte alpha = (byte)Math.Max(0, Math.Min(242, (int)Math.Round(OpacityPercent * 2.55)));
            if (Theme == FrostTheme.Light) return Color.FromArgb(alpha, 246, 249, 255);
            if (Theme == FrostTheme.Clear) return Color.FromArgb((byte)Math.Min((int)alpha, 95), 34, 40, 52);
            if (Theme == FrostTheme.Midnight) return Color.FromArgb(alpha, 14, 24, 48);
            if (Theme == FrostTheme.Smoked) return Color.FromArgb(alpha, 34, 30, 28);
            return Color.FromArgb(alpha, 18, 20, 26);
        }

        public static AppConfig Load()
        {
            AppConfig cfg = new AppConfig();
            if (!File.Exists(ConfigPath))
            {
                cfg.ImportDefaultPinnedApps();
                cfg.Save();
                return cfg;
            }

            try
            {
                string[] lines = File.ReadAllLines(ConfigPath, Encoding.UTF8);
                cfg.DefaultsV2Applied = false; // set true only if the key exists
                foreach (string raw in lines)
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line.StartsWith("#")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string key = line.Substring(0, eq).Trim();
                    string val = line.Substring(eq + 1).Trim();

                    if (key == "Theme") { FrostTheme t; if (Enum.TryParse<FrostTheme>(val, true, out t)) cfg.Theme = t; }
                    else if (key == "OpacityPercent") { int v; if (int.TryParse(val, out v)) cfg.OpacityPercent = Clamp(v, 0, 95); }
                    else if (key == "BlurStrength") { int v; if (int.TryParse(val, out v)) cfg.BlurStrength = Clamp(v, 0, 60); }
                    else if (key == "CornerRadius") { int v; if (int.TryParse(val, out v)) cfg.CornerRadius = Clamp(v, 0, 28); }
                    else if (key == "IconSize") { int v; if (int.TryParse(val, out v)) cfg.IconSize = Clamp(v, 20, 56); }
                    else if (key == "StackIconSize") { int v; if (int.TryParse(val, out v)) cfg.StackIconSize = Clamp(v, 32, 96); }
                    else if (key == "BarWidthPercent") { int v; if (int.TryParse(val, out v)) cfg.BarWidthPercent = (v == 0) ? 0 : Clamp(v, 30, 98); }
                    else if (key == "BottomMargin") { int v; if (int.TryParse(val, out v)) cfg.BottomMargin = Clamp(v, 0, 36); }
                    else if (key == "AnchorMode") { BarAnchorMode am; if (Enum.TryParse<BarAnchorMode>(val, true, out am)) cfg.AnchorMode = am; }
                    else if (key == "CustomLeft") { double d; if (double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) cfg.CustomLeft = d; }
                    else if (key == "CustomTop") { double d; if (double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) cfg.CustomTop = d; }
                    else if (key == "LockPosition") { bool b; if (bool.TryParse(val, out b)) cfg.LockPosition = b; }
                    else if (key == "AutoHide") { AutoHideMode m; if (Enum.TryParse<AutoHideMode>(val, true, out m)) cfg.AutoHide = m; }
                    else if (key == "HideInFullscreen") { bool b; if (bool.TryParse(val, out b)) cfg.HideInFullscreen = b; }
                    else if (key == "HoverEffect") { HoverEffectMode h; if (Enum.TryParse<HoverEffectMode>(val, true, out h)) cfg.HoverEffect = h; }
                    else if (key == "HideNativeTaskbar") { bool b; if (bool.TryParse(val, out b)) cfg.HideNativeTaskbar = b; }
                    else if (key == "UseCustomStartMenu") { bool b; if (bool.TryParse(val, out b)) cfg.UseCustomStartMenu = b; }
                    else if (key == "DefaultsV2Applied") { bool b; if (bool.TryParse(val, out b)) cfg.DefaultsV2Applied = b; }
                    else if (key == "ShowClock") { bool b; if (bool.TryParse(val, out b)) cfg.ShowClock = b; }
                    else if (key == "ShowImeIndicator") { bool b; if (bool.TryParse(val, out b)) cfg.ShowImeIndicator = b; }
                    else if (key == "ShowSystemControls") { bool b; if (bool.TryParse(val, out b)) cfg.ShowSystemControls = b; }
                    else if (key == "ShowDesktopStack") { bool b; if (bool.TryParse(val, out b)) cfg.ShowDesktopStack = b; }
                    else if (key == "ShowDesktopToggle") { bool b; if (bool.TryParse(val, out b)) cfg.ShowDesktopToggle = b; }
                    else if (key == "ShowSystemFolders") { bool b; if (bool.TryParse(val, out b)) cfg.ShowSystemFolders = b; }
                    else if (key == "ShowTrayButton") { bool b; if (bool.TryParse(val, out b)) cfg.ShowTrayButton = b; }
                    else if (key == "ShowOrbButton") { bool b; if (bool.TryParse(val, out b)) cfg.ShowOrbButton = b; }
                    else if (key == "ShowSettingsButton") { bool b; if (bool.TryParse(val, out b)) cfg.ShowSettingsButton = b; }
                    else if (key == "ShowCatPet") { bool b; if (bool.TryParse(val, out b)) cfg.ShowCatPet = b; }
                    else if (key == "CatSize") { int v; if (int.TryParse(val, out v)) cfg.CatSize = Clamp(v, 38, 76); }
                    else if (key == "CatPack") { if (!string.IsNullOrEmpty(val)) cfg.CatPack = val; }
                    else if (key == "CatCoat") { CatCoatStyle cc; if (Enum.TryParse<CatCoatStyle>(val, true, out cc)) cfg.CatCoat = cc; }
                    else if (key == "OrbMode") { bool b; if (bool.TryParse(val, out b)) cfg.OrbMode = b; }
                    else if (key == "OrbLeft") { double d; if (double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) cfg.OrbLeft = d; }
                    else if (key == "OrbTop") { double d; if (double.TryParse(val, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out d)) cfg.OrbTop = d; }
                    else if (key == "OrbShape") { OrbShapeMode os; if (Enum.TryParse<OrbShapeMode>(val, true, out os)) cfg.OrbShape = os; }
                    else if (key == "OrbScalePercent") { int v; if (int.TryParse(val, out v)) cfg.OrbScalePercent = Clamp(v, 70, 165); }
                    else if (key == "RadialTrigger") { RadialTriggerMode rt; if (Enum.TryParse<RadialTriggerMode>(val, true, out rt)) cfg.RadialTrigger = rt; }
                    else if (key.StartsWith("Pinned"))
                    {
                        // Keep entries whose target is temporarily unavailable
                        // (removable/network drive) instead of discarding them
                        // permanently on the next save.
                        if (!string.IsNullOrEmpty(val) && !ContainsPath(cfg.PinnedPaths, val))
                            cfg.PinnedPaths.Add(val);
                    }
                }

                // Enum.TryParse also accepts undefined numeric values such as
                // "999"; reset those to defaults instead of running with an
                // invalid mode. Coordinates must be finite numbers.
                if (!Enum.IsDefined(typeof(FrostTheme), cfg.Theme)) cfg.Theme = FrostTheme.Dark;
                if (!Enum.IsDefined(typeof(BarAnchorMode), cfg.AnchorMode)) cfg.AnchorMode = BarAnchorMode.BottomCenter;
                if (!Enum.IsDefined(typeof(AutoHideMode), cfg.AutoHide)) cfg.AutoHide = AutoHideMode.Off;
                if (!Enum.IsDefined(typeof(HoverEffectMode), cfg.HoverEffect)) cfg.HoverEffect = HoverEffectMode.DockWave;
                if (!Enum.IsDefined(typeof(CatCoatStyle), cfg.CatCoat)) cfg.CatCoat = CatCoatStyle.CreamOrange;
                if (!Enum.IsDefined(typeof(OrbShapeMode), cfg.OrbShape)) cfg.OrbShape = OrbShapeMode.Pill;
                if (!Enum.IsDefined(typeof(RadialTriggerMode), cfg.RadialTrigger)) cfg.RadialTrigger = RadialTriggerMode.HoldCtrl;
                if (double.IsNaN(cfg.CustomLeft) || double.IsInfinity(cfg.CustomLeft)) cfg.CustomLeft = -1;
                if (double.IsNaN(cfg.CustomTop) || double.IsInfinity(cfg.CustomTop)) cfg.CustomTop = -1;
                if (double.IsNaN(cfg.OrbLeft) || double.IsInfinity(cfg.OrbLeft)) cfg.OrbLeft = -1;
                if (double.IsNaN(cfg.OrbTop) || double.IsInfinity(cfg.OrbTop)) cfg.OrbTop = -1;

                // CatPack is a folder name under Pets\, never a path.
                cfg.CatPack = string.IsNullOrEmpty(cfg.CatPack)
                    ? "Cat3D"
                    : Path.GetFileName(cfg.CatPack.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
                if (string.IsNullOrEmpty(cfg.CatPack) || cfg.CatPack == "." || cfg.CatPack == "..")
                    cfg.CatPack = "Cat3D";

                if (!cfg.DefaultsV2Applied)
                {
                    cfg.HideNativeTaskbar = true;
                    cfg.UseCustomStartMenu = true;
                    cfg.DefaultsV2Applied = true;
                    cfg.Save();
                }
            }
            catch (Exception ex)
            {
                FrostLog.Write("读取配置文件失败，使用默认配置: " + ConfigPath, ex);
                try
                {
                    string corruptPath = ConfigPath + ".corrupt-" + DateTime.Now.ToString("yyyyMMddHHmmss");
                    if (File.Exists(ConfigPath) && !File.Exists(corruptPath))
                        File.Copy(ConfigPath, corruptPath);
                }
                catch { }
            }

            return cfg;
        }

        public bool Save()
        {
            string tmpPath = ConfigPath + ".tmp";
            try
            {
                List<string> lines = new List<string>();
                lines.Add("# FrostBar v1.0 Configuration");
                lines.Add("Theme=" + Theme.ToString());
                lines.Add("OpacityPercent=" + OpacityPercent.ToString());
                lines.Add("BlurStrength=" + BlurStrength.ToString());
                lines.Add("CornerRadius=" + CornerRadius.ToString());
                lines.Add("IconSize=" + IconSize.ToString());
                lines.Add("StackIconSize=" + StackIconSize.ToString());
                lines.Add("BarWidthPercent=" + BarWidthPercent.ToString());
                lines.Add("BottomMargin=" + BottomMargin.ToString());
                lines.Add("AnchorMode=" + AnchorMode.ToString());
                lines.Add("CustomLeft=" + CustomLeft.ToString(System.Globalization.CultureInfo.InvariantCulture));
                lines.Add("CustomTop=" + CustomTop.ToString(System.Globalization.CultureInfo.InvariantCulture));
                lines.Add("LockPosition=" + LockPosition.ToString());
                lines.Add("AutoHide=" + AutoHide.ToString());
                lines.Add("HideInFullscreen=" + HideInFullscreen.ToString());
                lines.Add("HoverEffect=" + HoverEffect.ToString());
                lines.Add("HideNativeTaskbar=" + HideNativeTaskbar.ToString());
                lines.Add("UseCustomStartMenu=" + UseCustomStartMenu.ToString());
                lines.Add("DefaultsV2Applied=" + DefaultsV2Applied.ToString());
                lines.Add("ShowClock=" + ShowClock.ToString());
                lines.Add("ShowImeIndicator=" + ShowImeIndicator.ToString());
                lines.Add("ShowSystemControls=" + ShowSystemControls.ToString());
                lines.Add("ShowDesktopStack=" + ShowDesktopStack.ToString());
                lines.Add("ShowDesktopToggle=" + ShowDesktopToggle.ToString());
                lines.Add("ShowSystemFolders=" + ShowSystemFolders.ToString());
                lines.Add("ShowTrayButton=" + ShowTrayButton.ToString());
                lines.Add("ShowOrbButton=" + ShowOrbButton.ToString());
                lines.Add("ShowSettingsButton=" + ShowSettingsButton.ToString());
                lines.Add("ShowCatPet=" + ShowCatPet.ToString());
                lines.Add("CatSize=" + CatSize.ToString());
                lines.Add("CatPack=" + (string.IsNullOrEmpty(CatPack) ? "Cat3D" : CatPack));
                lines.Add("CatCoat=" + CatCoat.ToString());
                lines.Add("OrbMode=" + OrbMode.ToString());
                lines.Add("OrbLeft=" + OrbLeft.ToString(System.Globalization.CultureInfo.InvariantCulture));
                lines.Add("OrbTop=" + OrbTop.ToString(System.Globalization.CultureInfo.InvariantCulture));
                lines.Add("OrbShape=" + OrbShape.ToString());
                lines.Add("OrbScalePercent=" + OrbScalePercent.ToString());
                lines.Add("RadialTrigger=" + RadialTrigger.ToString());
                for (int i = 0; i < PinnedPaths.Count; i++)
                    lines.Add(string.Format("Pinned{0}={1}", i, PinnedPaths[i]));

                // Write to a temp file first, then replace, keeping the
                // previous config as .bak. A crash mid-save can no longer
                // leave a truncated ini behind.
                File.WriteAllLines(tmpPath, lines.ToArray(), Encoding.UTF8);
                if (File.Exists(ConfigPath))
                {
                    string bakPath = ConfigPath + ".bak";
                    if (File.Exists(bakPath)) File.Delete(bakPath);
                    File.Replace(tmpPath, ConfigPath, bakPath);
                }
                else
                {
                    File.Move(tmpPath, ConfigPath);
                }
                return true;
            }
            catch (Exception ex)
            {
                FrostLog.Write("保存配置文件失败: " + ConfigPath, ex);
                try { if (File.Exists(tmpPath)) File.Delete(tmpPath); } catch { }
                return false;
            }
        }

        private void ImportDefaultPinnedApps()
        {
            try
            {
                string pinnedDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar");
                if (Directory.Exists(pinnedDir))
                {
                    string[] lnks = Directory.GetFiles(pinnedDir, "*.lnk");
                    foreach (string lnk in lnks)
                    {
                        string target = ShortcutHelper.ResolveShortcut(lnk);
                        if (!string.IsNullOrEmpty(target) && File.Exists(target) &&
                            target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                        {
                            if (!ContainsPath(PinnedPaths, target))
                                PinnedPaths.Add(target);
                        }
                        if (PinnedPaths.Count >= 10) break;
                    }
                }
            }
            catch { }

            if (PinnedPaths.Count == 0)
            {
                string explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
                if (File.Exists(explorer)) PinnedPaths.Add(explorer);
            }
        }

        public static bool ContainsPath(List<string> list, string path)
        {
            for (int i = 0; i < list.Count; i++)
                if (string.Equals(list[i], path, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        private static int Clamp(int v, int min, int max)
        {
            if (v < min) return min;
            if (v > max) return max;
            return v;
        }
    }

    public static class AutoStartHelper
    {
        private const string RegPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "FrostBar";

        public static bool IsEnabled()
        {
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(RegPath, false))
                {
                    if (rk == null) return false;
                    object val = rk.GetValue(ValueName);
                    if (val == null || string.IsNullOrEmpty(val.ToString())) return false;
                    // Self-heal if the exe moved since enabling.
                    string exe = Process.GetCurrentProcess().MainModule.FileName;
                    if (val.ToString().IndexOf(exe, StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        try { using (RegistryKey wk = Registry.CurrentUser.OpenSubKey(RegPath, true)) { if (wk != null) wk.SetValue(ValueName, "\"" + exe + "\""); } } catch { }
                    }
                    return true;
                }
            }
            catch { return false; }
        }

        public static void SetEnabled(bool enabled)
        {
            try
            {
                using (RegistryKey rk = Registry.CurrentUser.OpenSubKey(RegPath, true))
                {
                    if (rk == null) return;
                    if (enabled)
                    {
                        string exe = Process.GetCurrentProcess().MainModule.FileName;
                        rk.SetValue(ValueName, "\"" + exe + "\"");
                    }
                    else
                    {
                        rk.DeleteValue(ValueName, false);
                    }
                }
            }
            catch { }
        }
    }

    public static class HighResIconCache
    {
        private static readonly Dictionary<string, ImageSource> _cache = new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);

        public static ImageSource GetIcon(string key, string path, IntPtr hwnd, bool preferJumbo)
        {
            string cacheKey = (preferJumbo ? "J:" : "L:") + (key ?? "");
            ImageSource cached;
            if (!string.IsNullOrEmpty(key) && _cache.TryGetValue(cacheKey, out cached) && cached != null)
                return cached;

            ImageSource img = null;
            if (!string.IsNullOrEmpty(path) && (File.Exists(path) || Directory.Exists(path)))
            {
                if (preferJumbo) img = ExtractSmartJumboIcon(path);
                if (img == null) img = ExtractShellIconByList(path, Native.SHIL_EXTRALARGE);
            }

            if (img == null && hwnd != IntPtr.Zero)
                img = ExtractWindowIcon(hwnd);

            if (img == null)
                img = HIconToImageSource(System.Drawing.SystemIcons.Application.Handle, false);

            if (!string.IsNullOrEmpty(key) && img != null)
                _cache[cacheKey] = img;

            return img;
        }

        public static ImageSource GetIcon(string key, string path, IntPtr hwnd)
        {
            return GetIcon(key, path, hwnd, false);
        }

        /// <summary>
        /// Tries 256x256 SHIL_JUMBO for ultra-sharp large icons, automatically verifying it's truly
        /// full-bleed (not a legacy 32px icon padded in the top-left corner of a 256px canvas).
        /// </summary>
        private static ImageSource ExtractSmartJumboIcon(string fileOrDirPath)
        {
            BitmapSource jumbo = ExtractShellIconByList(fileOrDirPath, Native.SHIL_JUMBO);
            if (jumbo == null) return null;
            if (IsFullBleedJumbo(jumbo)) return jumbo;
            return null;
        }

        private static bool IsFullBleedJumbo(BitmapSource bmp)
        {
            try
            {
                int w = bmp.PixelWidth;
                int h = bmp.PixelHeight;
                if (w < 48 || h < 48) return true;
                // Sample bottom-right quadrant; legacy 32px icons padded in 256x256 leave this 100% transparent!
                int sampleW = w / 2;
                int sampleH = h / 2;
                int stride = sampleW * 4;
                byte[] buf = new byte[stride * sampleH];
                bmp.CopyPixels(new Int32Rect(w / 2, h / 2, sampleW, sampleH), buf, stride, 0);
                int nonZero = 0;
                for (int i = 3; i < buf.Length; i += 8)
                {
                    if (buf[i] > 20)
                    {
                        nonZero++;
                        if (nonZero >= 6) return true;
                    }
                }
                return false;
            }
            catch { return false; }
        }

        private static BitmapSource ExtractShellIconByList(string fileOrDirPath, int shil)
        {
            try
            {
                Native.SHFILEINFO shfi = new Native.SHFILEINFO();
                IntPtr res = Native.SHGetFileInfo(fileOrDirPath, 0, ref shfi, (uint)Marshal.SizeOf(shfi), Native.SHGFI_SYSICONINDEX);
                if (res != IntPtr.Zero)
                {
                    Guid iid = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
                    Native.IImageList iml;
                    if (Native.SHGetImageList(shil, ref iid, out iml) == 0 && iml != null)
                    {
                        try
                        {
                            IntPtr hIcon = IntPtr.Zero;
                            if (iml.GetIcon(shfi.iIcon, Native.ILD_TRANSPARENT, ref hIcon) == 0 && hIcon != IntPtr.Zero)
                                return HIconToImageSource(hIcon, true);
                        }
                        finally { Marshal.ReleaseComObject(iml); }
                    }
                }
            }
            catch { }

            if (shil == Native.SHIL_EXTRALARGE)
            {
                try
                {
                    Native.SHFILEINFO shfi = new Native.SHFILEINFO();
                    IntPtr res = Native.SHGetFileInfo(fileOrDirPath, 0, ref shfi, (uint)Marshal.SizeOf(shfi), Native.SHGFI_ICON | Native.SHGFI_LARGEICON);
                    if (res != IntPtr.Zero && shfi.hIcon != IntPtr.Zero)
                        return HIconToImageSource(shfi.hIcon, true);
                }
                catch { }
            }
            return null;
        }

        private static BitmapSource ExtractWindowIcon(IntPtr hwnd)
        {
            try
            {
                IntPtr res;
                Native.SendMessageTimeout(hwnd, Native.WM_GETICON, new IntPtr(Native.ICON_BIG), IntPtr.Zero, 2, 80, out res);
                IntPtr hIcon = res;
                if (hIcon == IntPtr.Zero)
                {
                    Native.SendMessageTimeout(hwnd, Native.WM_GETICON, new IntPtr(Native.ICON_SMALL2), IntPtr.Zero, 2, 80, out res);
                    hIcon = res;
                }
                if (hIcon == IntPtr.Zero) hIcon = Native.GetClassLongPtr(hwnd, Native.GCLP_HICON);
                if (hIcon == IntPtr.Zero) hIcon = Native.GetClassLongPtr(hwnd, Native.GCLP_HICONSM);
                if (hIcon != IntPtr.Zero) return HIconToImageSource(hIcon, false);
            }
            catch { }
            return null;
        }

        public static void TrimIfLarge()
        {
            if (_cache.Count > 56) _cache.Clear();
        }

        private static BitmapSource HIconToImageSource(IntPtr hIcon, bool destroyAfter)
        {
            if (hIcon == IntPtr.Zero) return null;
            try
            {
                BitmapSource raw = Imaging.CreateBitmapSourceFromHIcon(
                    hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());

                // Downsample huge 256x256 Jumbo icons to crisp 64x64 (16x less RAM than 256px, sharp at max 56px!)
                if (raw.PixelWidth > 64 || raw.PixelHeight > 64)
                {
                    DrawingVisual dv = new DrawingVisual();
                    using (DrawingContext dc = dv.RenderOpen())
                    {
                        RenderOptions.SetBitmapScalingMode(dv, BitmapScalingMode.HighQuality);
                        dc.DrawImage(raw, new Rect(0, 0, 64, 64));
                    }
                    RenderTargetBitmap small = new RenderTargetBitmap(64, 64, 96, 96, PixelFormats.Pbgra32);
                    small.Render(dv);
                    small.Freeze();
                    return small;
                }

                raw.Freeze();
                return raw;
            }
            catch { return null; }
            finally { if (destroyAfter) Native.DestroyIcon(hIcon); }
        }
    }
}

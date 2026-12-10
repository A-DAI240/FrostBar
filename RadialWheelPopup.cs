using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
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
    public class RadialWheelSlot
    {
        public string Label;
        public string SubLabel;
        public ImageSource Icon;
        public string Glyph;
        public bool IsRunning;
        public int WindowCount;
        public Action OnExecute;
    }

    /// <summary>
    /// Non-blocking global low-level keyboard hook that detects either:
    /// - Smart Hold Ctrl (>= 380ms with NO other key pressed -> zero conflict with Ctrl+C/V/S!)
    /// - Double-Tap & Hold Ctrl (0ms instant trigger!)
    /// Always calls CallNextHookEx so normal shortcuts and games are never blocked.
    /// </summary>
    public class GlobalCtrlMonitor : IDisposable
    {
        private AppConfig _cfg;
        private Dispatcher _dispatcher;
        private Action _onTriggerOpen;
        private Action _onTriggerRelease;
        private Action _onTriggerCancel;
        private Action _onNextPage;
        private Action _onWinKeyTap;
        private Action<int> _onAltTabStep;
        private Action _onAltTabCommit;
        private Action _onAltTabCancel;

        private IntPtr _hookId = IntPtr.Zero;
        private Native.LowLevelKeyboardProc _proc;
        private DispatcherTimer _holdTimer;

        private bool _leftCtrlDown = false;
        private bool _rightCtrlDown = false;
        private bool _ctrlDown { get { return _leftCtrlDown || _rightCtrlDown; } }
        private bool _leftAltDown = false;
        private bool _rightAltDown = false;
        private bool _altDown { get { return _leftAltDown || _rightAltDown; } }
        private bool _altTabActive = false;
        private bool _altTabSticky = false;
        private bool _chordDirty = false;
        private bool _wheelTriggered = false;
        private bool _openedByDoubleTap = false;
        private bool _doubleTapPinnedOpen = false;
        private DateTime _wheelOpenedUtc = DateTime.MinValue;
        private DateTime _ctrlDownTime = DateTime.MinValue;
        private DateTime _lastCleanCtrlTapTime = DateTime.MinValue;
        private bool _winDown = false;
        private bool _winChordDirty = false;
        private bool _winSynthDown = false;
        private byte _winVk = Native.VK_LWIN;
        private DateTime _winSynthDownUtc = DateTime.MinValue;
        private DateTime _winDownUtc = DateTime.MinValue;
        private DateTime _lastHookRefreshUtc = DateTime.UtcNow;
        private DateTime _lastHookEventUtc = DateTime.UtcNow;
        private bool _hookSuspectedDropped = false;
        private bool _ctrlAdopted = false;
        private DateTime _lastResyncLogUtc = DateTime.MinValue;

        // Recovery events can repeat while a key is being rescued; writing
        // to disk on the UI thread for every one of them adds jitter to
        // the very trigger path we are protecting, so log at most 1/min.
        private void LogResync(string message)
        {
            if ((DateTime.UtcNow - _lastResyncLogUtc).TotalSeconds < 60) return;
            _lastResyncLogUtc = DateTime.UtcNow;
            FrostLog.Write(message);
        }

        public GlobalCtrlMonitor(AppConfig cfg, Dispatcher dispatcher, Action onTriggerOpen, Action onTriggerRelease, Action onTriggerCancel, Action onNextPage, Action onWinKeyTap,
            Action<int> onAltTabStep = null, Action onAltTabCommit = null, Action onAltTabCancel = null)
        {
            _cfg = cfg;
            _dispatcher = dispatcher;
            _onTriggerOpen = onTriggerOpen;
            _onTriggerRelease = onTriggerRelease;
            _onTriggerCancel = onTriggerCancel;
            _onNextPage = onNextPage;
            _onWinKeyTap = onWinKeyTap;
            _onAltTabStep = onAltTabStep;
            _onAltTabCommit = onAltTabCommit;
            _onAltTabCancel = onAltTabCancel;

            _holdTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher);
            _holdTimer.Interval = TimeSpan.FromMilliseconds(380);
            _holdTimer.Tick += delegate
            {
                _holdTimer.Stop();
                if (!Suppressed && _ctrlDown && !_chordDirty && !_wheelTriggered && _cfg.RadialTrigger == RadialTriggerMode.HoldCtrl)
                {
                    bool lmbDown = (Native.GetAsyncKeyState(0x01) & 0x8000) != 0;
                    bool rmbDown = (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;
                    if (lmbDown || rmbDown)
                    {
                        _chordDirty = true;
                        return;
                    }
                    _wheelTriggered = true;
                    if (_onTriggerOpen != null) _onTriggerOpen();
                }
            };

            Install();
        }

        public bool IsInstalled
        {
            get { return _hookId != IntPtr.Zero; }
        }

        // Game/fullscreen mode: pass every key through untouched so holding
        // Ctrl in a game can never pop the wheel over it.
        public bool Suppressed { get; set; }

        // Fullscreen/game mode only: leave the Win key completely alone.
        public bool WinKeySuppressed { get; set; }


        // Ctrl was used for something else (e.g. Ctrl+wheel resize):
        // do not bloom the wheel when the hold timer fires.
        public void CancelPendingTrigger()
        {
            _chordDirty = true;
            _wheelTriggered = false;
            _openedByDoubleTap = false;
            if (_holdTimer != null) _holdTimer.Stop();
        }

        public void NotifyWheelClosed()
        {
            _doubleTapPinnedOpen = false;
            _wheelTriggered = false;
            _openedByDoubleTap = false;
        }

        public void NotifyAltTabClosed()
        {
            _altTabActive = false;
            _altTabSticky = false;
        }

        private static bool PhysDown(int vk)
        {
            return (Native.GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        // Self-heal for long runs: Windows can silently drop a low-level
        // keyboard hook (e.g. when the UI thread stalls on a forced GC),
        // and a single missed key-up then leaves our Ctrl/Win state stuck:
        // the wheel never triggers, Win falls back to the native menu, and
        // a synthesized Win key left down turns plain typing into Win+key
        // shortcuts. Called on the UI thread from the app's poll timer;
        // reconciles our flags with the physical key state.
        public void ResyncKeyState()
        {
            try
            {
                bool lPhys = PhysDown(Native.VK_LCONTROL);
                bool rPhys = PhysDown(Native.VK_RCONTROL);

                if (_ctrlDown && !lPhys && !rPhys)
                {
                    // Missed Ctrl key-up (e.g. elevated UIPI window or dropped hook):
                    // preserve clean tap timing so DoubleTapCtrl fallback still works!
                    double heldMs = (DateTime.UtcNow - _ctrlDownTime).TotalMilliseconds;
                    bool wasCleanTap = (!_chordDirty && !_wheelTriggered && heldMs < 420);
                    bool wasOpenDouble = (_wheelTriggered && _openedByDoubleTap);
                    _leftCtrlDown = false;
                    _rightCtrlDown = false;
                    _ctrlAdopted = false;
                    _chordDirty = false;
                    _wheelTriggered = false;
                    _openedByDoubleTap = false;
                    _hookSuspectedDropped = true;
                    if (_holdTimer != null) _holdTimer.Stop();
                    if (wasOpenDouble)
                    {
                        _doubleTapPinnedOpen = true;
                    }
                    else if (wasCleanTap && _cfg.RadialTrigger == RadialTriggerMode.DoubleTapCtrl)
                    {
                        _lastCleanCtrlTapTime = DateTime.UtcNow;
                    }
                    LogResync("Ctrl 状态卡住（漏掉抬起事件），已自动恢复");
                }
                else if (Suppressed)
                {
                    if (_holdTimer != null) _holdTimer.Stop();
                    _ctrlAdopted = false;
                }
                else if (!_ctrlDown && (lPhys || rPhys) && !_wheelTriggered
                    && _cfg.RadialTrigger != RadialTriggerMode.Off)
                {
                    // Missed Ctrl key-down (hook dropped or blocked by elevated UIPI window):
                    // adopt the physical press for both HoldCtrl and DoubleTapCtrl!
                    _leftCtrlDown = lPhys;
                    _rightCtrlDown = rPhys;
                    _ctrlAdopted = true;
                    _chordDirty = false;
                    _ctrlDownTime = DateTime.UtcNow;
                    _hookSuspectedDropped = true;
                    if (_cfg.RadialTrigger == RadialTriggerMode.HoldCtrl)
                    {
                        if (_holdTimer != null) { _holdTimer.Stop(); _holdTimer.Start(); }
                    }
                    else if (_cfg.RadialTrigger == RadialTriggerMode.DoubleTapCtrl)
                    {
                        double sinceTap = (DateTime.UtcNow - _lastCleanCtrlTapTime).TotalMilliseconds;
                        if (sinceTap >= 10 && sinceTap <= 520)
                        {
                            _lastCleanCtrlTapTime = DateTime.MinValue;
                            if (_doubleTapPinnedOpen)
                            {
                                _doubleTapPinnedOpen = false;
                                _wheelTriggered = false;
                                _openedByDoubleTap = false;
                                if (_onTriggerCancel != null) _onTriggerCancel();
                            }
                            else
                            {
                                _wheelTriggered = true;
                                _openedByDoubleTap = true;
                                _wheelOpenedUtc = DateTime.UtcNow;
                                if (_onTriggerOpen != null) _onTriggerOpen();
                            }
                        }
                    }
                    LogResync("Ctrl 按下事件丢失，已按物理状态自动恢复");
                }

                bool lAltPhys = PhysDown(Native.VK_LMENU);
                bool rAltPhys = PhysDown(Native.VK_RMENU);
                if (_altDown && !lAltPhys && !rAltPhys)
                {
                    _leftAltDown = false;
                    _rightAltDown = false;
                    if (_altTabActive && !_altTabSticky)
                    {
                        _altTabActive = false;
                        if (_onAltTabCommit != null) _onAltTabCommit();
                    }
                }

                if (_winSynthDown && _winSynthDownUtc != DateTime.MinValue
                    && (DateTime.UtcNow - _winSynthDownUtc).TotalMilliseconds > 3000)
                {
                    // A synthesized Win key must never stay down: while it
                    // is stuck, every letter typed fires a Win+key system
                    // shortcut. Legit Win chords finish far faster than 3s.
                    Native.keybd_event(_winVk, 0, Native.KEYEVENTF_KEYUP, Native.FROSTBAR_SYNTH_EXTRA_U);
                    _winSynthDown = false;
                    _winDown = false;
                    _winChordDirty = false;
                    LogResync("合成 Win 键卡住超过 3 秒，已强制抬起恢复");
                }
                else if (_winDown && !_winSynthDown && _winDownUtc != DateTime.MinValue
                    && (DateTime.UtcNow - _winDownUtc).TotalMilliseconds > 2500)
                {
                    // NOTE: do NOT gate this on GetAsyncKeyState for Win.
                    // The hook swallows the Win press, so the async state
                    // does not reliably show it as down; clearing on that
                    // signal races the poll timer and eats normal presses
                    // (menu then opens only "sometimes"). A bare Win press
                    // stuck for >2.5s with no chord can only be a missed
                    // key-up from a dropped hook, so time alone decides.
                    _winDown = false;
                    _winChordDirty = false;
                    LogResync("Win 按下状态卡住超过 2.5 秒，已自动清除");
                }
            }
            catch { }
        }

        // Windows can silently evict a low-level hook after stalls or sleep/resume.
        // Only reinstall when genuinely needed (hook handle lost, a missed key was
        // detected by ResyncKeyState, or >20 min of complete keyboard silence),
        // avoiding unnecessary 4-minute reinstall churn and log spam.
        public void RefreshHookIfIdle()
        {
            try
            {
                DateTime now = DateTime.UtcNow;
                bool needsHeal = (_hookId == IntPtr.Zero)
                    || (_hookSuspectedDropped && (now - _lastHookRefreshUtc).TotalSeconds >= 20)
                    || ((now - _lastHookEventUtc).TotalMinutes >= 20 && (now - _lastHookRefreshUtc).TotalMinutes >= 20);
                if (!needsHeal) return;
                if (_ctrlDown || _winDown || _winSynthDown || _wheelTriggered) return;
                if (PhysDown(Native.VK_LCONTROL) || PhysDown(Native.VK_RCONTROL)
                    || PhysDown(Native.VK_LWIN) || PhysDown(Native.VK_RWIN)) return;
                _lastHookRefreshUtc = now;
                bool wasSuspected = _hookSuspectedDropped;
                _hookSuspectedDropped = false;
                if (_hookId != IntPtr.Zero)
                {
                    Native.UnhookWindowsHookEx(_hookId);
                    _hookId = IntPtr.Zero;
                }
                Install();
                if (_hookId != IntPtr.Zero && wasSuspected)
                    FrostLog.Write("检测到键盘钩子漏键，已自动重装恢复");
            }
            catch { }
        }

        private void Install()
        {
            try
            {
                _proc = new Native.LowLevelKeyboardProc(HookCallback);
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    IntPtr hMod = Native.GetModuleHandle(curModule.ModuleName);
                    _hookId = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, _proc, hMod, 0);
                }
                if (_hookId == IntPtr.Zero)
                {
                    FrostLog.Write("Ctrl 径向轮盘键盘钩子注册失败，Win32 错误码 "
                        + Marshal.GetLastWin32Error().ToString());
                }
            }
            catch (Exception ex)
            {
                FrostLog.Write("Ctrl 径向轮盘键盘钩子注册异常", ex);
            }
        }

        private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                _lastHookEventUtc = DateTime.UtcNow;
                _hookSuspectedDropped = false;
                int msg0 = wParam.ToInt32();
                int vk0 = Marshal.ReadInt32(lParam);
                IntPtr extra0 = Marshal.ReadIntPtr(lParam, 16);
                // Ignore ONLY FrostBar's own synthetic keystrokes (tagged with FROSTBAR_SYNTH_EXTRA_I)
                // while ALLOWING remote-desktop tools (ToDesk / Sunlogin / RDP / Parsec) and virtual
                // keyboard drivers whose keystrokes carry LLKHF_INJECTED!
                if (extra0 == Native.FROSTBAR_SYNTH_EXTRA_I)
                    return Native.CallNextHookEx(_hookId, nCode, wParam, lParam);


                // Liquid Glass Alt+Tab Switcher (disabled cleanly in fullscreen games!)
                // Supports Alt+Tab, Alt+Shift+Tab, Ctrl+Alt+Tab (sticky browse), 1-9 direct jump,
                // Enter/Space confirm, Delete/W quick-close, Arrow stepping, and Esc cancel.
                if (_cfg.UseGlassAltTab && !WinKeySuppressed && _onAltTabStep != null)
                {
                    bool isAltKey = (vk0 == Native.VK_LMENU || vk0 == Native.VK_RMENU);
                    bool isDown0 = (msg0 == Native.WM_KEYDOWN || msg0 == Native.WM_SYSKEYDOWN);
                    bool isUp0 = (msg0 == Native.WM_KEYUP || msg0 == Native.WM_SYSKEYUP);

                    if (isAltKey && isDown0)
                    {
                        if (vk0 == Native.VK_LMENU) _leftAltDown = true;
                        else _rightAltDown = true;
                    }
                    else if (isAltKey && isUp0)
                    {
                        if (vk0 == Native.VK_LMENU) _leftAltDown = false;
                        else _rightAltDown = false;
                        if (!_altDown && _altTabActive && !_altTabSticky)
                        {
                            _altTabActive = false;
                            Native.SuppressAltMenuActivation();
                            _dispatcher.BeginInvoke(new Action(delegate { if (_onAltTabCommit != null) _onAltTabCommit(); }));
                            return Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
                        }
                    }
                    else if (isDown0 && (_altDown || PhysDown(Native.VK_LMENU) || PhysDown(Native.VK_RMENU))
                        && !_winDown && vk0 == Native.VK_TAB)
                    {
                        if (!_altDown)
                        {
                            _leftAltDown = PhysDown(Native.VK_LMENU);
                            _rightAltDown = PhysDown(Native.VK_RMENU);
                            if (!_altDown) _leftAltDown = true;
                        }
                        bool ctrlHeld = _ctrlDown || PhysDown(Native.VK_LCONTROL) || PhysDown(Native.VK_RCONTROL);
                        if (ctrlHeld)
                        {
                            _altTabSticky = true;
                            CancelPendingTrigger(); // Prevent Ctrl radial wheel from firing on Ctrl+Alt+Tab
                        }
                        _altTabActive = true;
                        Native.SuppressAltMenuActivation();
                        int step = PhysDown(Native.VK_SHIFT) ? -1 : 1;
                        _dispatcher.BeginInvoke(new Action(delegate { _onAltTabStep(step); }));
                        return (IntPtr)1;
                    }
                    else if (_altTabActive && isDown0)
                    {
                        if (vk0 == Native.VK_ESCAPE)
                        {
                            _altTabActive = false;
                            _altTabSticky = false;
                            Native.SuppressAltMenuActivation();
                            _dispatcher.BeginInvoke(new Action(delegate { if (_onAltTabCancel != null) _onAltTabCancel(); }));
                            return (IntPtr)1;
                        }
                        if (vk0 == Native.VK_RETURN || vk0 == Native.VK_SPACE)
                        {
                            _altTabActive = false;
                            _altTabSticky = false;
                            Native.SuppressAltMenuActivation();
                            _dispatcher.BeginInvoke(new Action(delegate { if (_onAltTabCommit != null) _onAltTabCommit(); }));
                            return (IntPtr)1;
                        }
                        if (vk0 == Native.VK_TAB)
                        {
                            int step = PhysDown(Native.VK_SHIFT) ? -1 : 1;
                            _dispatcher.BeginInvoke(new Action(delegate { _onAltTabStep(step); }));
                            return (IntPtr)1;
                        }
                        if (vk0 == Native.VK_RIGHT || vk0 == Native.VK_DOWN)
                        {
                            _dispatcher.BeginInvoke(new Action(delegate { _onAltTabStep(1); }));
                            return (IntPtr)1;
                        }
                        if (vk0 == Native.VK_LEFT || vk0 == Native.VK_UP)
                        {
                            _dispatcher.BeginInvoke(new Action(delegate { _onAltTabStep(-1); }));
                            return (IntPtr)1;
                        }
                        // Number keys 1..9 (top row 0x31..0x39 or numpad 0x61..0x69): instant 1-key jump & switch!
                        if ((vk0 >= 0x31 && vk0 <= 0x39) || (vk0 >= 0x61 && vk0 <= 0x69))
                        {
                            int num = (vk0 >= 0x61) ? (vk0 - 0x60) : (vk0 - 0x30);
                            _altTabActive = false;
                            _altTabSticky = false;
                            Native.SuppressAltMenuActivation();
                            int cmd = 1000 + num;
                            _dispatcher.BeginInvoke(new Action(delegate { _onAltTabStep(cmd); }));
                            return (IntPtr)1;
                        }
                        // Delete or W: quickly close the currently highlighted window right from Alt+Tab!
                        if (vk0 == Native.VK_DELETE || vk0 == Native.VK_W)
                        {
                            _dispatcher.BeginInvoke(new Action(delegate { _onAltTabStep(2000); }));
                            return (IntPtr)1;
                        }
                    }
                }
                else if (_altTabActive)
                {
                    _altTabActive = false;
                    _altTabSticky = false;
                    _dispatcher.BeginInvoke(new Action(delegate { if (_onAltTabCancel != null) _onAltTabCancel(); }));
                }

                // Bare Win-key tap opens the FrostBar Start menu instead of
                // the native one. The real Win press is swallowed entirely
                // (passing it through lets Windows pop its own menu on
                // release no matter what dummy keys we inject). If another
                // key follows, we synthesize Win-down first so Win+E / Win+D
                // / Win+L etc. still work, and synthesize Win-up on release.
                if (_cfg.UseCustomStartMenu && !WinKeySuppressed)
                {
                    bool isWin = (vk0 == Native.VK_LWIN || vk0 == Native.VK_RWIN);
                    bool isDown = (msg0 == Native.WM_KEYDOWN || msg0 == Native.WM_SYSKEYDOWN);
                    bool isUp = (msg0 == Native.WM_KEYUP || msg0 == Native.WM_SYSKEYUP);
                    if (isWin && isDown)
                    {
                        if (!_winDown)
                        {
                            _winDown = true;
                            _winDownUtc = DateTime.UtcNow;
                            _winChordDirty = false;
                            _winSynthDown = false;
                            _winVk = (byte)vk0;
                        }
                        return (IntPtr)1;
                    }
                    if (isWin && isUp)
                    {
                        bool cleanTap = _winDown && !_winChordDirty;
                        if (_winSynthDown)
                            Native.keybd_event(_winVk, 0, Native.KEYEVENTF_KEYUP, Native.FROSTBAR_SYNTH_EXTRA_U);
                        _winDown = false;
                        _winChordDirty = false;
                        _winSynthDown = false;
                        if (cleanTap && _onWinKeyTap != null)
                            _dispatcher.BeginInvoke(new Action(delegate { _onWinKeyTap(); }));
                        return (IntPtr)1;
                    }
                    if (_winDown && isDown && !isWin && !_winChordDirty)
                    {
                        _winChordDirty = true;
                        _winSynthDown = true;
                        _winSynthDownUtc = DateTime.UtcNow;
                        Native.keybd_event(_winVk, 0, 0, Native.FROSTBAR_SYNTH_EXTRA_U);
                    }
                }
                else if (_winDown)
                {
                    // Setting turned off / fullscreen entered mid-press:
                    // never leave a synthesized Win key stuck down.
                    if (_winSynthDown)
                        Native.keybd_event(_winVk, 0, Native.KEYEVENTF_KEYUP, Native.FROSTBAR_SYNTH_EXTRA_U);
                    _winDown = false;
                    _winChordDirty = false;
                    _winSynthDown = false;
                }
            }

            if (nCode >= 0 && Suppressed)
            {
                int suppressedMsg = wParam.ToInt32();
                int suppressedVk = Marshal.ReadInt32(lParam);
                if (suppressedMsg == Native.WM_KEYDOWN || suppressedMsg == Native.WM_SYSKEYDOWN)
                {
                    if (suppressedVk == Native.VK_RCONTROL) _rightCtrlDown = true;
                    else if (suppressedVk == Native.VK_LCONTROL || suppressedVk == Native.VK_CONTROL) _leftCtrlDown = true;
                }
                else if (suppressedMsg == Native.WM_KEYUP || suppressedMsg == Native.WM_SYSKEYUP)
                {
                    if (suppressedVk == Native.VK_RCONTROL) _rightCtrlDown = false;
                    else if (suppressedVk == Native.VK_LCONTROL || suppressedVk == Native.VK_CONTROL) _leftCtrlDown = false;
                }
                _wheelTriggered = false;
                _chordDirty = true;
                return Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
            }

            if (nCode >= 0 && _cfg.RadialTrigger != RadialTriggerMode.Off)
            {
                int msg = wParam.ToInt32();
                int vk = Marshal.ReadInt32(lParam);

                bool isLeftCtrl = (vk == Native.VK_LCONTROL);
                bool isRightCtrl = (vk == Native.VK_RCONTROL);
                bool isCtrl = (isLeftCtrl || isRightCtrl || vk == Native.VK_CONTROL);

                if (msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN)
                {
                    if (isCtrl)
                    {
                        bool wasDown = _ctrlDown;
                        if (_ctrlAdopted)
                        {
                            // The poll timer rescued this press before the
                            // hook event arrived; re-time it from the real
                            // event so trigger latency matches stock.
                            _ctrlAdopted = false;
                            wasDown = false;
                        }
                        if (isRightCtrl) _rightCtrlDown = true;
                        else _leftCtrlDown = true;

                        if (!wasDown)
                        {
                            _chordDirty = false;
                            _ctrlDownTime = DateTime.UtcNow;

                            if (_cfg.RadialTrigger == RadialTriggerMode.DoubleTapCtrl)
                            {
                                double sinceTap = (DateTime.UtcNow - _lastCleanCtrlTapTime).TotalMilliseconds;
                                if (sinceTap >= 10 && sinceTap <= 480)
                                {
                                    _lastCleanCtrlTapTime = DateTime.MinValue;
                                    if (_doubleTapPinnedOpen)
                                    {
                                        // Double-tap Ctrl again while open cleanly toggles/closes the wheel
                                        _doubleTapPinnedOpen = false;
                                        _wheelTriggered = false;
                                        _openedByDoubleTap = false;
                                        _dispatcher.BeginInvoke(new Action(delegate { if (_onTriggerCancel != null) _onTriggerCancel(); }));
                                    }
                                    else
                                    {
                                        _wheelTriggered = true;
                                        _openedByDoubleTap = true;
                                        _wheelOpenedUtc = DateTime.UtcNow;
                                        _dispatcher.BeginInvoke(new Action(delegate { if (_onTriggerOpen != null) _onTriggerOpen(); }));
                                    }
                                }
                            }
                            else if (_cfg.RadialTrigger == RadialTriggerMode.HoldCtrl)
                            {
                                _openedByDoubleTap = false;
                                _dispatcher.BeginInvoke(new Action(delegate { _holdTimer.Stop(); _holdTimer.Start(); }));
                            }
                        }
                    }
                    else if (vk == Native.VK_ESCAPE && (_wheelTriggered || _doubleTapPinnedOpen))
                    {
                        // Esc cancels the open wheel and is swallowed, so it
                        // does not also reach (and possibly close) the
                        // foreground app's dialog. This applies whether or
                        // not Ctrl is still held.
                        _wheelTriggered = false;
                        _openedByDoubleTap = false;
                        _doubleTapPinnedOpen = false;
                        _chordDirty = true;
                        _dispatcher.BeginInvoke(new Action(delegate
                        {
                            _holdTimer.Stop();
                            if (_onTriggerCancel != null) _onTriggerCancel();
                        }));
                        return new IntPtr(1);
                    }
                    else
                    {
                        // While wheel is ALREADY open, pressing Tab or Space cleanly flips wheel pages!
                        if ((_wheelTriggered || _doubleTapPinnedOpen) && (vk == 0x09 || vk == Native.VK_SPACE))
                        {
                            _dispatcher.BeginInvoke(new Action(delegate { if (_onNextPage != null) _onNextPage(); }));
                            return new IntPtr(1);
                        }

                        if (_ctrlDown)
                        {
                            _chordDirty = true;
                            _lastCleanCtrlTapTime = DateTime.MinValue;
                            bool wasOpen = _wheelTriggered;
                            _wheelTriggered = false;
                            _openedByDoubleTap = false;
                            _dispatcher.BeginInvoke(new Action(delegate
                            {
                                _holdTimer.Stop();
                                if (wasOpen && _onTriggerCancel != null) _onTriggerCancel();
                            }));
                        }
                    }
                }
                else if (msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP)
                {
                    if (isCtrl)
                    {
                        if (isRightCtrl) _rightCtrlDown = false;
                        else _leftCtrlDown = false;

                        // Only the release of the LAST held Ctrl counts.
                        // Releasing one of two held Ctrls must not execute
                        // the wheel while the other is still down.
                        if (!_ctrlDown)
                        {
                            _ctrlAdopted = false;
                            double heldMs = (DateTime.UtcNow - _ctrlDownTime).TotalMilliseconds;
                            bool wasCleanTap = (!_chordDirty && !_wheelTriggered && heldMs < 380);
                            if (wasCleanTap) _lastCleanCtrlTapTime = DateTime.UtcNow;
                            else _lastCleanCtrlTapTime = DateTime.MinValue;

                            bool wasOpen = _wheelTriggered;
                            bool wasDoubleTap = _openedByDoubleTap;
                            double sinceOpenMs = (DateTime.UtcNow - _wheelOpenedUtc).TotalMilliseconds;
                            _wheelTriggered = false;
                            _openedByDoubleTap = false;
                            _chordDirty = false;

                            if (wasOpen && wasDoubleTap && sinceOpenMs < 280)
                            {
                                // Normal quick Double-Tap Ctrl (tap-tap): KEEP wheel open in click-to-select mode!
                                _doubleTapPinnedOpen = true;
                                _dispatcher.BeginInvoke(new Action(delegate { _holdTimer.Stop(); }));
                            }
                            else
                            {
                                _dispatcher.BeginInvoke(new Action(delegate
                                {
                                    _holdTimer.Stop();
                                    if (wasOpen && _onTriggerRelease != null) _onTriggerRelease();
                                }));
                            }
                        }
                    }
                }
            }
            return Native.CallNextHookEx(_hookId, nCode, wParam, lParam);
        }

        public void Dispose()
        {
            try
            {
                if (_holdTimer != null) _holdTimer.Stop();
                if (_hookId != IntPtr.Zero)
                {
                    Native.UnhookWindowsHookEx(_hookId);
                    _hookId = IntPtr.Zero;
                }
            }
            catch { }
        }
    }

    /// <summary>
    /// Frosted-glass circular Radial Wheel menu with seamless mouse-wheel pagination!
    /// Handles unlimited running/pinned apps across pages (Page 1: top 5 apps + 3 core tools;
    /// Page 2+: 8 apps per page). Temporarily intercepts WM_MOUSEWHEEL ONLY while visibly open
    /// so holding Ctrl + scrolling flips pages cleanly WITHOUT zooming the window behind it!
    /// </summary>
    public class RadialWheelPopup : Window
    {
        private const double CanvasSize = 360.0;
        private const double Center = 180.0;
        private const double OuterRadius = 152.0;
        private const double InnerRadius = 50.0;
        private const double IconRadius = 102.0;

        private AppConfig _cfg;
        private Canvas _rootCanvas;
        private ScaleTransform _wheelScale;
        private Path _highlightWedge;
        private Canvas _itemsLayer;
        private TextBlock _hubTitle;
        private TextBlock _hubSub;
        private StackPanel _pageDotsPanel;
        private Ellipse _ringBg;
        private Ellipse _hubCircle;

        private List<List<RadialWheelSlot>> _pages = new List<List<RadialWheelSlot>>();
        private int _currentPage = 0;
        private List<RadialWheelSlot> _slots = new List<RadialWheelSlot>();
        private int _hoveredIndex = -1;
        private bool _clickToSelectMode = false;
        private DispatcherTimer _trackTimer;

        // Temporary mouse-wheel hook active ONLY while the wheel is open (prevents Ctrl+Wheel zooming!)
        private IntPtr _mouseHookId = IntPtr.Zero;
        private Native.LowLevelMouseProc _mouseHookProc;

        public bool IsOpen { get { return IsVisible; } }
        public event Action WheelClosed;

        public RadialWheelPopup(AppConfig cfg)
        {
            _cfg = cfg;

            WindowStyle = WindowStyle.None;
            WindowStartupLocation = WindowStartupLocation.Manual;
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            ShowActivated = false;
            Topmost = true;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            Width = CanvasSize;
            Height = CanvasSize;
            FontFamily = new FontFamily("Microsoft YaHei UI, Segoe UI");

            BuildUi();

            SourceInitialized += delegate
            {
                IntPtr h = new WindowInteropHelper(this).Handle;
                HwndSource src = HwndSource.FromHwnd(h);
                if (src != null) src.AddHook(WndProcHook);
                int ex = Native.GetWindowLong(h, Native.GWL_EXSTYLE);
                Native.SetWindowLong(h, Native.GWL_EXSTYLE,
                    ex | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST);
            };

            Closed += delegate { UninstallWheelHook(); };

            _trackTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(16) };
            _trackTimer.Tick += OnTrackTick;

            MouseLeftButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                if (!IsVisible) return;
                e.Handled = true;
                if (_hoveredIndex < 0 && _pages.Count > 1)
                {
                    // Clicking center hub flips to next page in click mode!
                    StepPage(1);
                    return;
                }
                ExecuteAndClose();
            };
            MouseRightButtonUp += delegate (object s, MouseButtonEventArgs e)
            {
                e.Handled = true;
                CancelAndClose();
            };
            MouseWheel += delegate (object s, MouseWheelEventArgs e)
            {
                if (_pages.Count > 1)
                {
                    e.Handled = true;
                    StepPage(e.Delta < 0 ? 1 : -1);
                }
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

        private void InstallWheelHook()
        {
            if (_mouseHookId != IntPtr.Zero) return;
            try
            {
                _mouseHookProc = new Native.LowLevelMouseProc(MouseWheelHookCallback);
                using (Process curProcess = Process.GetCurrentProcess())
                using (ProcessModule curModule = curProcess.MainModule)
                {
                    IntPtr hMod = Native.GetModuleHandle(curModule.ModuleName);
                    _mouseHookId = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, _mouseHookProc, hMod, 0);
                }
            }
            catch { }
        }

        private void UninstallWheelHook()
        {
            if (_mouseHookId != IntPtr.Zero)
            {
                try { Native.UnhookWindowsHookEx(_mouseHookId); } catch { }
                _mouseHookId = IntPtr.Zero;
            }
        }

        private IntPtr MouseWheelHookCallback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0 && IsVisible)
            {
                int msg = wParam.ToInt32();
                if (msg == Native.WM_MOUSEWHEEL)
                {
                    Native.MSLLHOOKSTRUCT info = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    short delta = (short)((info.mouseData >> 16) & 0xFFFF);
                    if (delta != 0 && _pages.Count > 1)
                    {
                        int dir = (delta < 0) ? 1 : -1;
                        Dispatcher.BeginInvoke(new Action(delegate { StepPage(dir); }));
                        // Swallow wheel so Ctrl+Wheel NEVER accidentally zooms the browser behind the wheel!
                        return new IntPtr(1);
                    }
                }
                else if (_clickToSelectMode && (msg == (int)Native.WM_LBUTTONDOWN || msg == 0x0204 /* WM_RBUTTONDOWN */))
                {
                    Native.MSLLHOOKSTRUCT info = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                    Native.POINT pt = info.pt;
                    Dispatcher.BeginInvoke(new Action(delegate
                    {
                        if (!IsVisible) return;
                        double sx, sy;
                        Native.GetDpiScale(this, out sx, out sy);
                        double dx = (pt.X / sx) - (Left + Center);
                        double dy = (pt.Y / sy) - (Top + Center);
                        if (Math.Sqrt(dx * dx + dy * dy) > OuterRadius + 10.0)
                            CancelAndClose();
                    }));
                }
            }
            return Native.CallNextHookEx(_mouseHookId, nCode, wParam, lParam);
        }

        private void BuildUi()
        {
            _rootCanvas = new Canvas
            {
                Width = CanvasSize,
                Height = CanvasSize,
                Background = Brushes.Transparent,
                RenderTransformOrigin = new Point(0.5, 0.5)
            };
            _wheelScale = new ScaleTransform(1.0, 1.0);
            _rootCanvas.RenderTransform = _wheelScale;
            Content = _rootCanvas;

            _ringBg = new Ellipse
            {
                Width = OuterRadius * 2.0,
                Height = OuterRadius * 2.0,
                Fill = new SolidColorBrush(Color.FromArgb(215, 20, 24, 34)),
                Stroke = new SolidColorBrush(Color.FromArgb(75, 255, 255, 255)),
                StrokeThickness = 1.2,
                Effect = new DropShadowEffect { BlurRadius = 22, ShadowDepth = 3, Opacity = 0.45, Color = Colors.Black }
            };
            Canvas.SetLeft(_ringBg, Center - OuterRadius);
            Canvas.SetTop(_ringBg, Center - OuterRadius);
            _rootCanvas.Children.Add(_ringBg);

            _highlightWedge = new Path
            {
                Fill = new LinearGradientBrush(Color.FromArgb(190, 52, 168, 255), Color.FromArgb(145, 32, 126, 238), 45),
                Stroke = new SolidColorBrush(Color.FromArgb(200, 145, 222, 255)),
                StrokeThickness = 1.2,
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false
            };
            _rootCanvas.Children.Add(_highlightWedge);

            _itemsLayer = new Canvas
            {
                Width = CanvasSize,
                Height = CanvasSize,
                IsHitTestVisible = false
            };
            _rootCanvas.Children.Add(_itemsLayer);

            _hubCircle = new Ellipse
            {
                Width = InnerRadius * 2.0,
                Height = InnerRadius * 2.0,
                Fill = new SolidColorBrush(Color.FromArgb(238, 16, 20, 30)),
                Stroke = new SolidColorBrush(Color.FromArgb(95, 118, 206, 255)),
                StrokeThickness = 1.3,
                IsHitTestVisible = false
            };
            Canvas.SetLeft(_hubCircle, Center - InnerRadius);
            Canvas.SetTop(_hubCircle, Center - InnerRadius);
            _rootCanvas.Children.Add(_hubCircle);

            StackPanel hubTexts = new StackPanel
            {
                Width = InnerRadius * 1.84,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            _hubTitle = new TextBlock
            {
                Text = "快捷轮盘",
                FontSize = 11.6,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextAlignment = TextAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
            _hubSub = new TextBlock
            {
                Text = "滑动选择",
                FontSize = 9.2,
                Foreground = new SolidColorBrush(Color.FromArgb(180, 175, 212, 245)),
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 2, 0, 0)
            };
            _pageDotsPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 0),
                Visibility = Visibility.Collapsed
            };
            hubTexts.Children.Add(_hubTitle);
            hubTexts.Children.Add(_hubSub);
            hubTexts.Children.Add(_pageDotsPanel);

            Border hubCenterWrap = new Border
            {
                Width = InnerRadius * 2.0,
                Height = InnerRadius * 2.0,
                IsHitTestVisible = false,
                Child = hubTexts
            };
            Canvas.SetLeft(hubCenterWrap, Center - InnerRadius);
            Canvas.SetTop(hubCenterWrap, Center - InnerRadius);
            _rootCanvas.Children.Add(hubCenterWrap);
        }

        public void OpenAtCursor(List<RadialWheelSlot> appSlots, List<RadialWheelSlot> fixedToolSlots, bool clickToSelectMode)
        {
            _pages.Clear();
            int toolCount = (fixedToolSlots != null) ? fixedToolSlots.Count : 0;
            int firstPageAppCap = Math.Max(4, 8 - toolCount);

            // Page 0: first N apps + fixed tools
            List<RadialWheelSlot> p0 = new List<RadialWheelSlot>();
            int idx = 0;
            if (appSlots != null)
            {
                while (idx < appSlots.Count && p0.Count < firstPageAppCap)
                {
                    p0.Add(appSlots[idx]);
                    idx++;
                }
            }
            if (fixedToolSlots != null)
            {
                for (int t = 0; t < fixedToolSlots.Count; t++) p0.Add(fixedToolSlots[t]);
            }
            if (p0.Count == 0) return;
            _pages.Add(p0);

            // Page 1..K: ALL remaining apps (8 per page so ZERO apps are ever missing!)
            if (appSlots != null)
            {
                while (idx < appSlots.Count)
                {
                    List<RadialWheelSlot> page = new List<RadialWheelSlot>();
                    while (idx < appSlots.Count && page.Count < 8)
                    {
                        page.Add(appSlots[idx]);
                        idx++;
                    }
                    _pages.Add(page);
                }
            }

            _currentPage = 0;
            _slots = _pages[0];
            _clickToSelectMode = clickToSelectMode;
            _hoveredIndex = -1;

            bool light = _cfg.IsLightTheme;
            _ringBg.Fill = new SolidColorBrush(light ? Color.FromArgb(228, 242, 246, 252) : Color.FromArgb(218, 18, 22, 32));
            _ringBg.Stroke = new SolidColorBrush(light ? Color.FromArgb(70, 0, 0, 0) : Color.FromArgb(75, 255, 255, 255));
            _hubCircle.Fill = new SolidColorBrush(light ? Color.FromArgb(245, 250, 252, 255) : Color.FromArgb(242, 16, 20, 30));
            _hubTitle.Foreground = light ? new SolidColorBrush(Color.FromArgb(240, 22, 28, 38)) : Brushes.White;
            _hubSub.Foreground = light ? new SolidColorBrush(Color.FromArgb(175, 30, 110, 210)) : new SolidColorBrush(Color.FromArgb(185, 165, 212, 250));

            RebuildWheelItems();
            RebuildPageDots();

            Native.POINT pt;
            Native.GetCursorPos(out pt);
            PositionCenteredOnPixelPoint(pt);

            _highlightWedge.Visibility = Visibility.Collapsed;
            UpdateDefaultHubText();

            bool wasVisible = IsVisible;
            if (!wasVisible) Show();
            // Re-verify position once WPF's PresentationSource is attached on first Show (critical on Win11 125%/150%/175% DPI!)
            if (!wasVisible) PositionCenteredOnPixelPoint(pt);
            if (_pages.Count > 1 || _clickToSelectMode) InstallWheelHook();

            TimeSpan dur = TimeSpan.FromMilliseconds(165);
            BackEase pop = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.24 };
            _wheelScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.55, 1.0, dur) { EasingFunction = pop });
            _wheelScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.55, 1.0, dur) { EasingFunction = pop });
            _rootCanvas.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0.0, 1.0, TimeSpan.FromMilliseconds(120)));

            _trackTimer.Start();
        }

        private void PositionCenteredOnPixelPoint(Native.POINT pt)
        {
            double sx, sy;
            Native.GetDpiScale(this, out sx, out sy);
            double cx = pt.X / sx;
            double cy = pt.Y / sy;
            double vLeft = SystemParameters.VirtualScreenLeft;
            double vTop = SystemParameters.VirtualScreenTop;
            double vRight = vLeft + SystemParameters.VirtualScreenWidth;
            double vBottom = vTop + SystemParameters.VirtualScreenHeight;

            Left = Math.Round(Math.Max(vLeft + 8.0, Math.Min(vRight - CanvasSize - 8.0, cx - Center)));
            Top = Math.Round(Math.Max(vTop + 8.0, Math.Min(vBottom - CanvasSize - 8.0, cy - Center)));
        }

        public void StepPage(int delta)
        {
            if (!IsVisible || _pages.Count <= 1) return;
            _currentPage = (_currentPage + delta + _pages.Count) % _pages.Count;
            _slots = _pages[_currentPage];
            _hoveredIndex = -1;
            _highlightWedge.Visibility = Visibility.Collapsed;
            RebuildWheelItems();
            RebuildPageDots();
            UpdateDefaultHubText();

            // Crisp micro-pulse feedback on page flip
            _wheelScale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(110)));
            _wheelScale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.94, 1.0, TimeSpan.FromMilliseconds(110)));
        }

        private void UpdateDefaultHubText()
        {
            if (_pages.Count > 1)
            {
                _hubTitle.Text = string.Format("第 {0}/{1} 页", _currentPage + 1, _pages.Count);
                _hubSub.Text = "滚轮翻看全部软件";
            }
            else
            {
                _hubTitle.Text = "快捷轮盘";
                _hubSub.Text = _clickToSelectMode ? "点击项目 · 右键取消" : "移向目标后松开 Ctrl";
            }
        }

        private void RebuildPageDots()
        {
            _pageDotsPanel.Children.Clear();
            if (_pages.Count <= 1)
            {
                _pageDotsPanel.Visibility = Visibility.Collapsed;
                return;
            }
            _pageDotsPanel.Visibility = Visibility.Visible;
            for (int i = 0; i < _pages.Count; i++)
            {
                bool active = (i == _currentPage);
                _pageDotsPanel.Children.Add(new Ellipse
                {
                    Width = active ? 6.5 : 4.5,
                    Height = active ? 6.5 : 4.5,
                    Margin = new Thickness(2.2, 0, 2.2, 0),
                    Fill = active
                        ? new SolidColorBrush(Color.FromArgb(245, 96, 206, 255))
                        : new SolidColorBrush(Color.FromArgb(95, 200, 214, 232))
                });
            }
        }

        private void RebuildWheelItems()
        {
            _itemsLayer.Children.Clear();
            int n = _slots.Count;
            if (n == 0) return;

            bool light = _cfg.IsLightTheme;
            Brush divBrush = new SolidColorBrush(light ? Color.FromArgb(35, 0, 0, 0) : Color.FromArgb(32, 255, 255, 255));
            double stepRad = (Math.PI * 2.0) / n;
            double startOffset = -Math.PI / 2.0 - stepRad / 2.0;

            for (int i = 0; i < n; i++)
            {
                double edgeAngle = startOffset + i * stepRad;
                _itemsLayer.Children.Add(new Line
                {
                    X1 = Center + Math.Cos(edgeAngle) * InnerRadius,
                    Y1 = Center + Math.Sin(edgeAngle) * InnerRadius,
                    X2 = Center + Math.Cos(edgeAngle) * OuterRadius,
                    Y2 = Center + Math.Sin(edgeAngle) * OuterRadius,
                    Stroke = divBrush,
                    StrokeThickness = 1.0
                });

                double midAngle = startOffset + (i + 0.5) * stepRad;
                double ix = Center + Math.Cos(midAngle) * IconRadius;
                double iy = Center + Math.Sin(midAngle) * IconRadius;

                RadialWheelSlot slot = _slots[i];
                Grid badge = new Grid { Width = 58, Height = 58 };

                StackPanel sp = new StackPanel
                {
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };

                if (slot.Icon != null)
                {
                    Grid iconWrap = new Grid { Width = 34, Height = 34, HorizontalAlignment = HorizontalAlignment.Center };
                    Image img = new Image
                    {
                        Width = 30,
                        Height = 30,
                        Source = slot.Icon,
                        HorizontalAlignment = HorizontalAlignment.Center,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                    iconWrap.Children.Add(img);

                    if (slot.WindowCount > 1)
                    {
                        iconWrap.Children.Add(new Border
                        {
                            MinWidth = 14,
                            Height = 14,
                            CornerRadius = new CornerRadius(7),
                            Padding = new Thickness(3, 0, 3, 0),
                            Background = new SolidColorBrush(Color.FromArgb(235, 48, 152, 248)),
                            HorizontalAlignment = HorizontalAlignment.Right,
                            VerticalAlignment = VerticalAlignment.Top,
                            Child = new TextBlock
                            {
                                Text = slot.WindowCount > 9 ? "9+" : slot.WindowCount.ToString(),
                                FontSize = 8.5,
                                FontWeight = FontWeights.Bold,
                                Foreground = Brushes.White,
                                HorizontalAlignment = HorizontalAlignment.Center,
                                VerticalAlignment = VerticalAlignment.Center
                            }
                        });
                    }
                    sp.Children.Add(iconWrap);
                }
                else
                {
                    sp.Children.Add(new TextBlock
                    {
                        Text = string.IsNullOrEmpty(slot.Glyph) ? "●" : slot.Glyph,
                        FontSize = 22,
                        Foreground = light ? new SolidColorBrush(Color.FromArgb(240, 26, 32, 44)) : Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center
                    });
                }

                sp.Children.Add(new TextBlock
                {
                    Text = slot.Label,
                    FontSize = 9.5,
                    Foreground = light ? new SolidColorBrush(Color.FromArgb(225, 26, 32, 42)) : new SolidColorBrush(Color.FromArgb(235, 240, 245, 252)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxWidth = 56,
                    Margin = new Thickness(0, 2, 0, 0)
                });

                if (slot.IsRunning)
                {
                    sp.Children.Add(new Ellipse
                    {
                        Width = 4.5,
                        Height = 4.5,
                        Fill = new SolidColorBrush(Color.FromArgb(245, 96, 204, 255)),
                        HorizontalAlignment = HorizontalAlignment.Center,
                        Margin = new Thickness(0, 2, 0, 0)
                    });
                }

                badge.Children.Add(sp);
                Canvas.SetLeft(badge, ix - 29);
                Canvas.SetTop(badge, iy - 29);
                _itemsLayer.Children.Add(badge);
            }
        }

        private void OnTrackTick(object sender, EventArgs e)
        {
            if (!IsVisible || _slots.Count == 0) { _trackTimer.Stop(); return; }

            Native.POINT pt;
            Native.GetCursorPos(out pt);
            double sx, sy;
            Native.GetDpiScale(this, out sx, out sy);
            double localX = (pt.X / sx) - Left;
            double localY = (pt.Y / sy) - Top;
            double dx = localX - Center;
            double dy = localY - Center;
            double dist = Math.Sqrt(dx * dx + dy * dy);

            int nextIdx = -1;
            if (dist >= InnerRadius - 4.0)
            {
                int n = _slots.Count;
                double stepRad = (Math.PI * 2.0) / n;
                double startOffset = -Math.PI / 2.0 - stepRad / 2.0;
                double ang = Math.Atan2(dy, dx) - startOffset;
                while (ang < 0) ang += Math.PI * 2.0;
                while (ang >= Math.PI * 2.0) ang -= Math.PI * 2.0;
                nextIdx = (int)(ang / stepRad) % n;
            }

            if (nextIdx != _hoveredIndex)
            {
                _hoveredIndex = nextIdx;
                UpdateHighlightVisual();
            }
        }

        private void UpdateHighlightVisual()
        {
            if (_hoveredIndex < 0 || _hoveredIndex >= _slots.Count)
            {
                _highlightWedge.Visibility = Visibility.Collapsed;
                UpdateDefaultHubText();
                return;
            }

            int n = _slots.Count;
            double stepRad = (Math.PI * 2.0) / n;
            double startOffset = -Math.PI / 2.0 - stepRad / 2.0;
            double a0 = startOffset + _hoveredIndex * stepRad;
            double a1 = a0 + stepRad;

            _highlightWedge.Data = BuildAnnularSectorGeometry(Center, Center, InnerRadius + 1.0, OuterRadius - 1.0, a0, a1);
            _highlightWedge.Visibility = Visibility.Visible;

            RadialWheelSlot slot = _slots[_hoveredIndex];
            _hubTitle.Text = slot.Label;
            _hubSub.Text = string.IsNullOrEmpty(slot.SubLabel)
                ? (_clickToSelectMode ? "点击执行" : "松开 Ctrl 执行")
                : slot.SubLabel;
        }

        private static Geometry BuildAnnularSectorGeometry(double cx, double cy, double rIn, double rOut, double a0, double a1)
        {
            Point pOut0 = new Point(cx + Math.Cos(a0) * rOut, cy + Math.Sin(a0) * rOut);
            Point pOut1 = new Point(cx + Math.Cos(a1) * rOut, cy + Math.Sin(a1) * rOut);
            Point pIn1 = new Point(cx + Math.Cos(a1) * rIn, cy + Math.Sin(a1) * rIn);
            Point pIn0 = new Point(cx + Math.Cos(a0) * rIn, cy + Math.Sin(a0) * rIn);

            bool largeArc = (a1 - a0) > Math.PI;
            PathFigure fig = new PathFigure { StartPoint = pOut0, IsClosed = true };
            fig.Segments.Add(new ArcSegment(pOut1, new Size(rOut, rOut), 0, largeArc, SweepDirection.Clockwise, true));
            fig.Segments.Add(new LineSegment(pIn1, true));
            fig.Segments.Add(new ArcSegment(pIn0, new Size(rIn, rIn), 0, largeArc, SweepDirection.Counterclockwise, true));

            PathGeometry geom = new PathGeometry();
            geom.Figures.Add(fig);
            geom.Freeze();
            return geom;
        }

        public void ExecuteAndClose()
        {
            if (!IsVisible) return;
            _trackTimer.Stop();
            UninstallWheelHook();
            Action act = null;
            if (_hoveredIndex >= 0 && _hoveredIndex < _slots.Count)
                act = _slots[_hoveredIndex].OnExecute;
            Hide();
            if (WheelClosed != null) WheelClosed();
            if (act != null)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    try { act(); } catch { }
                }));
            }
        }

        public void CancelAndClose()
        {
            _trackTimer.Stop();
            UninstallWheelHook();
            _hoveredIndex = -1;
            if (IsVisible) Hide();
            if (WheelClosed != null) WheelClosed();
        }
    }
}

using System.Diagnostics;
using System.Runtime.InteropServices;
using WinDiagPro.Models;

namespace WinDiagPro.Services;

public enum InputHookMode
{
    /// <summary>Full keyboard testing: reports every key and swallows system/shortcut keys while window is focused.</summary>
    KeyboardTest,

    /// <summary>Touchpad gesture guard: blocks Windows 3-finger &amp; 4-finger Precision Touchpad synthetic hotkeys (Win+D, Win+Tab, Alt+Tab, Win+S, Win+A, Ctrl+Win+Arrows) so gestures never minimize/maximize/switch windows.</summary>
    TouchpadGestureGuard
}

public sealed class KeyboardHookService : IDisposable
{
    private const int WH_KEYBOARD_LL = 13;
    private const int WM_KEYDOWN = 0x0100;
    private const int WM_KEYUP = 0x0101;
    private const int WM_SYSKEYDOWN = 0x0104;
    private const int WM_SYSKEYUP = 0x0105;
    private const uint LLKHF_EXTENDED = 0x01;
    private const uint LLKHF_INJECTED = 0x10;
    private const uint LLKHF_ALTDOWN = 0x20;

    private delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

    [StructLayout(LayoutKind.Sequential)]
    private struct KBDLLHOOKSTRUCT
    {
        public uint vkCode;
        public uint scanCode;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    private IntPtr _hookId = IntPtr.Zero;
    private LowLevelKeyboardProc? _proc;
    private IntPtr _targetHwnd = IntPtr.Zero;
    private bool _winDownTracked;
    private bool _altDownTracked;
    private bool _ctrlDownTracked;

    public InputHookMode Mode { get; set; } = InputHookMode.KeyboardTest;
    public bool SuppressSystemKeys { get; set; } = true;
    public bool IsHookActive => _hookId != IntPtr.Zero;

    public event Action<KeyboardEventInfo>? KeyEventReceived;
    public event Action<string>? TouchpadGestureBlocked;
    public event Action? EscapePressed;

    public void Start(IntPtr appWindowHwnd, InputHookMode mode = InputHookMode.KeyboardTest)
    {
        Stop();
        _targetHwnd = appWindowHwnd;
        Mode = mode;
        _winDownTracked = false;
        _altDownTracked = false;
        _ctrlDownTracked = false;
        _proc = HookCallback;
        using var curProcess = Process.GetCurrentProcess();
        using var curModule = curProcess.MainModule;
        _hookId = SetWindowsHookEx(WH_KEYBOARD_LL, _proc, GetModuleHandle(curModule?.ModuleName), 0);
    }

    public void Stop()
    {
        if (_hookId != IntPtr.Zero)
        {
            UnhookWindowsHookEx(_hookId);
            _hookId = IntPtr.Zero;
        }
        _proc = null;
        _winDownTracked = false;
        _altDownTracked = false;
        _ctrlDownTracked = false;
    }

    private IntPtr HookCallback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && _targetHwnd != IntPtr.Zero && GetForegroundWindow() == _targetHwnd)
        {
            int msg = wParam.ToInt32();
            bool isDown = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
            bool isUp = msg == WM_KEYUP || msg == WM_SYSKEYUP;

            if (isDown || isUp)
            {
                var kb = Marshal.PtrToStructure<KBDLLHOOKSTRUCT>(lParam);
                int vk = (int)kb.vkCode;
                bool isExtended = (kb.flags & LLKHF_EXTENDED) != 0;
                bool isInjected = (kb.flags & LLKHF_INJECTED) != 0;
                bool altDownFlag = (kb.flags & LLKHF_ALTDOWN) != 0;

                if (vk is 0x5B or 0x5C) _winDownTracked = isDown;
                if (vk is 0xA4 or 0xA5 or 0x12) _altDownTracked = isDown;
                if (vk is 0xA2 or 0xA3 or 0x11) _ctrlDownTracked = isDown;

                bool winActive = _winDownTracked || (GetAsyncKeyState(0x5B) & 0x8000) != 0 || (GetAsyncKeyState(0x5C) & 0x8000) != 0;
                bool altActive = _altDownTracked || altDownFlag || (GetAsyncKeyState(0x12) & 0x8000) != 0;
                bool ctrlActive = _ctrlDownTracked || (GetAsyncKeyState(0x11) & 0x8000) != 0;

                if (isDown && vk == 0x1B && !isInjected)
                {
                    EscapePressed?.Invoke();
                }

                if (Mode == InputHookMode.TouchpadGestureGuard)
                {
                    if (SuppressSystemKeys)
                    {
                        string? gestureLabel = ClassifyAndCheckTouchpadGesture(vk, isInjected, winActive, altActive, ctrlActive);
                        if (gestureLabel is not null)
                        {
                            if (isDown && gestureLabel != "Modifier")
                            {
                                TouchpadGestureBlocked?.Invoke(gestureLabel);
                            }
                            return (IntPtr)1;
                        }
                    }
                }
                else // KeyboardTest mode
                {
                    // Ignore injected synthetic Precision Touchpad gestures when testing physical keyboard keys, AND block them from minimizing/switching!
                    if (isInjected && SuppressSystemKeys)
                    {
                        if (ClassifyAndCheckTouchpadGesture(vk, true, winActive, altActive, ctrlActive) is not null)
                        {
                            return (IntPtr)1;
                        }
                    }

                    var info = new KeyboardEventInfo
                    {
                        VirtualKey = vk,
                        ScanCode = (int)kb.scanCode,
                        IsExtended = isExtended,
                        IsKeyDown = isDown,
                        KeyName = FormatVkName(vk, isExtended)
                    };
                    KeyEventReceived?.Invoke(info);

                    if (SuppressSystemKeys && ShouldSuppressInKeyboardTest(vk, winActive, altActive, ctrlActive))
                    {
                        return (IntPtr)1;
                    }
                }
            }
        }

        return CallNextHookEx(_hookId, nCode, wParam, lParam);
    }

    private static string? ClassifyAndCheckTouchpadGesture(int vk, bool isInjected, bool winActive, bool altActive, bool ctrlActive)
    {
        // Windows 10/11 Precision Touchpad injects keyboard shortcuts for 3-finger & 4-finger gestures:
        // - 3-finger swipe down: Win + D (Show Desktop / Minimize All) or Win + Down
        // - 3-finger swipe up:   Win + Tab (Task View) or Win + Up
        // - 3-finger swipe L/R:  Alt + Tab / Alt + Shift + Tab (App Switch)
        // - 3-finger tap:        Win + S (Search)
        // - 4-finger tap:        Win + A (Action Center)
        // - 4-finger swipe L/R:  Ctrl + Win + Left / Right (Virtual Desktop Switch)
        if (vk is 0x5B or 0x5C) // LWin / RWin
            return "Modifier";

        if (isInjected && vk is 0xA4 or 0xA5 or 0x12 or 0xA2 or 0xA3 or 0x11 or 0xA0 or 0xA1)
            return "Modifier";

        if (winActive || isInjected)
        {
            if (vk == 0x44 && (winActive || isInjected)) return Loc.T("3-Finger Swipe Down (Win+D blocked)", "Gestur 3 Jari Bawah (Win+D dicegah)");
            if (vk == 0x09 && (winActive || altActive || isInjected))
                return altActive
                    ? Loc.T("3-Finger Swipe Left/Right (Alt+Tab blocked)", "Gestur 3 Jari Kiri/Kanan (Alt+Tab dicegah)")
                    : Loc.T("3-Finger Swipe Up (Win+Tab blocked)", "Gestur 3 Jari Atas (Win+Tab dicegah)");
            if (vk == 0x53 && winActive) return Loc.T("3-Finger Tap (Win+S blocked)", "Tap 3 Jari (Win+S dicegah)");
            if (vk == 0x41 && winActive) return Loc.T("4-Finger Tap (Win+A blocked)", "Tap 4 Jari (Win+A dicegah)");
            if (vk is 0x25 or 0x27 && (ctrlActive && winActive || isInjected)) return Loc.T("4-Finger Swipe Left/Right (Desktop Switch blocked)", "Gestur 4 Jari Kiri/Kanan (Desktop Switch dicegah)");
            if (vk is 0x26 or 0x28 && winActive) return Loc.T("Maximize/Minimize Gesture (Win+Arrow blocked)", "Gestur Maximize/Minimize (Win+Panah dicegah)");
            if (vk == 0x4D && winActive) return Loc.T("Minimize All (Win+M blocked)", "Minimize All (Win+M dicegah)");
            if (winActive) return Loc.T("Windows Shortcut (blocked during test)", "Shortcut Windows (dicegah saat tes)");
        }

        if (altActive && vk is 0x09 or 0x73 or 0x20 or 0x1B) // Alt+Tab, Alt+F4, Alt+Space, Alt+Esc
            return Loc.T("Gesture / Alt Shortcut blocked", "Gestur / Alt Shortcut dicegah");

        if (isInjected)
            return Loc.T("Touchpad Gesture Detected", "Gestur Touchpad Terdeteksi");

        return null;
    }

    private static bool ShouldSuppressInKeyboardTest(int vk, bool winActive, bool altActive, bool ctrlActive)
    {
        // When any modifier like Win or Alt is held, swallow EVERY combo (Alt+F4, Alt+Tab, Alt+Space, Win+D, Win+E, Win+Tab, Win+Down, etc.)
        if (winActive || altActive) return true;
        if (ctrlActive && vk is 0x1B or 0x57 or 0x51 or 0x09) return true; // Ctrl+Esc, Ctrl+W, Ctrl+Q, Ctrl+Tab

        return vk switch
        {
            0x09 => true, // Tab
            0x0D => true, // Enter
            0x1B => true, // Esc (swallow so dialogs don't close; still fires KeyEventReceived so Esc turns GREEN!)
            0x20 => true, // Space
            0x2C => true, // PrintScreen
            0x5B or 0x5C or 0x5D => true, // LWin, RWin, ContextMenu
            0xA4 or 0xA5 or 0x12 => true, // LAlt, RAlt
            >= 0x70 and <= 0x7B => true, // F1 - F12
            >= 0x21 and <= 0x28 => true, // PgUp, PgDn, End, Home, Arrows
            _ => false
        };
    }

    public static string FormatVkName(int vk, bool isExtended) => vk switch
    {
        0x08 => "Backspace",
        0x09 => "Tab",
        0x0D => isExtended ? "Numpad Enter" : "Enter",
        0x13 => "Pause / Break",
        0x14 => "Caps Lock",
        0x1B => "Esc",
        0x20 => "Space",
        0x21 => "Page Up",
        0x22 => "Page Down",
        0x23 => "End",
        0x24 => "Home",
        0x25 => "Left Arrow",
        0x26 => "Up Arrow",
        0x27 => "Right Arrow",
        0x28 => "Down Arrow",
        0x2C => "Print Screen",
        0x2D => "Insert",
        0x2E => "Delete",
        0x5B => "Left Windows",
        0x5C => "Right Windows",
        0x5D => "Context Menu",
        0x60 => "Numpad 0",
        0x61 => "Numpad 1",
        0x62 => "Numpad 2",
        0x63 => "Numpad 3",
        0x64 => "Numpad 4",
        0x65 => "Numpad 5",
        0x66 => "Numpad 6",
        0x67 => "Numpad 7",
        0x68 => "Numpad 8",
        0x69 => "Numpad 9",
        0x6A => "Numpad *",
        0x6B => "Numpad +",
        0x6D => "Numpad -",
        0x6E => "Numpad .",
        0x6F => "Numpad /",
        >= 0x70 and <= 0x7B => $"F{vk - 0x6F}",
        0x90 => "Num Lock",
        0x91 => "Scroll Lock",
        0xA0 => "Left Shift",
        0xA1 => "Right Shift",
        0xA2 => "Left Ctrl",
        0xA3 => "Right Ctrl",
        0xA4 => "Left Alt",
        0xA5 => "Right Alt",
        0xBA => "; :",
        0xBB => "= +",
        0xBC => ", <",
        0xBD => "- _",
        0xBE => ". >",
        0xBF => "/ ?",
        0xC0 => "` ~",
        0xDB => "[ {",
        0xDC => "\\ |",
        0xDD => "] }",
        0xDE => "' \"",
        >= 0x30 and <= 0x39 => ((char)vk).ToString(),
        >= 0x41 and <= 0x5A => ((char)vk).ToString(),
        _ => $"VK 0x{vk:X2}"
    };

    public void Dispose() => Stop();
}

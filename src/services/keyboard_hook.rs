use crate::loc;
use crate::models::KeyboardEventInfo;
use std::sync::atomic::{AtomicBool, AtomicIsize, AtomicU32, AtomicU8, Ordering};
use std::sync::mpsc::Sender;
use std::sync::Mutex;
use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, WPARAM};
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::System::Threading::GetCurrentProcessId;
use windows::Win32::UI::Input::KeyboardAndMouse::{
    GetAsyncKeyState, MapVirtualKeyW, MAPVK_VSC_TO_VK_EX,
};
use windows::Win32::UI::Shell::{DefSubclassProc, RemoveWindowSubclass, SetWindowSubclass};
use windows::Win32::UI::WindowsAndMessaging::{
    CallNextHookEx, GetForegroundWindow, GetWindowThreadProcessId, SetWindowsHookExW,
    UnhookWindowsHookEx, HHOOK, KBDLLHOOKSTRUCT, LLKHF_ALTDOWN, LLKHF_EXTENDED, LLKHF_INJECTED,
    WH_KEYBOARD_LL, WM_KEYDOWN, WM_KEYUP, WM_SYSKEYDOWN, WM_SYSKEYUP,
};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum InputHookMode {
    KeyboardTest = 0,
    TouchpadGestureGuard = 1,
}

const KBD_SUBCLASS_ID: usize = 0x5744_4B42;

static HOOK_HANDLE: AtomicIsize = AtomicIsize::new(0);
static SUBCLASS_HWND: AtomicIsize = AtomicIsize::new(0);
static OUR_PID: AtomicU32 = AtomicU32::new(0);
static HOOK_MODE: AtomicU8 = AtomicU8::new(0);
static WIN_DOWN: AtomicBool = AtomicBool::new(false);
static ALT_DOWN: AtomicBool = AtomicBool::new(false);
static CTRL_DOWN: AtomicBool = AtomicBool::new(false);

pub enum HookMessage {
    KeyEvent(KeyboardEventInfo),
    GestureBlocked(String),
    EscapePressed,
}

static HOOK_SENDER: Mutex<Option<Sender<HookMessage>>> = Mutex::new(None);

pub struct KeyboardHookService {
    active: bool,
}

impl Default for KeyboardHookService {
    fn default() -> Self {
        Self { active: false }
    }
}

impl KeyboardHookService {
    pub fn start(&mut self, hwnd: isize, mode: InputHookMode, tx: Sender<HookMessage>) -> bool {
        self.stop();

        unsafe {
            OUR_PID.store(GetCurrentProcessId(), Ordering::SeqCst);
        }
        HOOK_MODE.store(mode as u8, Ordering::SeqCst);
        WIN_DOWN.store(false, Ordering::SeqCst);
        ALT_DOWN.store(false, Ordering::SeqCst);
        CTRL_DOWN.store(false, Ordering::SeqCst);

        if let Ok(mut g) = HOOK_SENDER.lock() {
            *g = Some(tx);
        }

        // 1. Primary: WH_KEYBOARD_LL with GetModuleHandleW(None) first (verified err=0 on Win11)
        let ll_ok = unsafe {
            let hmod = GetModuleHandleW(None).unwrap_or_default();
            let attempt =
                SetWindowsHookExW(WH_KEYBOARD_LL, Some(hook_proc), Some(hmod.into()), 0)
                    .or_else(|_| SetWindowsHookExW(WH_KEYBOARD_LL, Some(hook_proc), None, 0));
            match attempt {
                Ok(h) => {
                    HOOK_HANDLE.store(h.0 as isize, Ordering::SeqCst);
                    true
                }
                Err(_) => false,
            }
        };

        // 2. Always attach direct WM_KEYDOWN/WM_KEYUP subclass on our window too
        let mut sub_ok = false;
        if hwnd != 0 && mode == InputHookMode::KeyboardTest {
            unsafe {
                let h = HWND(hwnd as *mut _);
                if SetWindowSubclass(h, Some(kbd_subclass_proc), KBD_SUBCLASS_ID, 0).as_bool() {
                    SUBCLASS_HWND.store(hwnd, Ordering::SeqCst);
                    sub_ok = true;
                }
            }
        }

        self.active = ll_ok || sub_ok;
        self.active
    }

    pub fn stop(&mut self) {
        let raw = HOOK_HANDLE.swap(0, Ordering::SeqCst);
        if raw != 0 {
            unsafe {
                let _ = UnhookWindowsHookEx(HHOOK(raw as *mut _));
            }
        }
        let sub_hwnd = SUBCLASS_HWND.swap(0, Ordering::SeqCst);
        if sub_hwnd != 0 {
            unsafe {
                let _ = RemoveWindowSubclass(
                    HWND(sub_hwnd as *mut _),
                    Some(kbd_subclass_proc),
                    KBD_SUBCLASS_ID,
                );
            }
        }
        if let Ok(mut g) = HOOK_SENDER.lock() {
            g.take();
        }
        WIN_DOWN.store(false, Ordering::SeqCst);
        ALT_DOWN.store(false, Ordering::SeqCst);
        CTRL_DOWN.store(false, Ordering::SeqCst);
        self.active = false;
    }
}

impl Drop for KeyboardHookService {
    fn drop(&mut self) {
        self.stop();
    }
}

pub fn is_our_process_foreground() -> bool {
    unsafe {
        let fg = GetForegroundWindow();
        if fg.0.is_null() {
            return false;
        }
        let mut fg_pid = 0u32;
        GetWindowThreadProcessId(fg, Some(&mut fg_pid));
        let mut expected = OUR_PID.load(Ordering::Relaxed);
        if expected == 0 {
            expected = GetCurrentProcessId();
            OUR_PID.store(expected, Ordering::Relaxed);
        }
        fg_pid == expected
    }
}

/// Reads the live hardware key state directly from the Windows kernel input table.
/// Returns `(is_currently_down, was_pressed_since_last_poll)`.
pub fn poll_async_vk(vk: i32) -> (bool, bool) {
    let raw = unsafe { GetAsyncKeyState(vk) as u16 };
    ((raw & 0x8000) != 0, (raw & 0x0001) != 0)
}

unsafe extern "system" fn kbd_subclass_proc(
    hwnd: HWND,
    msg: u32,
    wparam: WPARAM,
    lparam: LPARAM,
    _uid: usize,
    _ref_data: usize,
) -> LRESULT {
    if HOOK_MODE.load(Ordering::Relaxed) == InputHookMode::KeyboardTest as u8 {
        let is_down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
        let is_up = msg == WM_KEYUP || msg == WM_SYSKEYUP;
        if is_down || is_up {
            let mut vk = wparam.0 as i32;
            let scan = ((lparam.0 >> 16) & 0xFF) as u32;
            let is_extended = (lparam.0 & (1 << 24)) != 0;

            vk = match vk {
                0x10 => {
                    let mapped = MapVirtualKeyW(scan, MAPVK_VSC_TO_VK_EX) as i32;
                    if mapped == 0xA0 || mapped == 0xA1 { mapped } else { 0xA0 }
                }
                0x11 => if is_extended { 0xA3 } else { 0xA2 },
                0x12 => if is_extended { 0xA5 } else { 0xA4 },
                other => other,
            };

            send_msg(HookMessage::KeyEvent(KeyboardEventInfo {
                virtual_key: vk,
                scan_code: scan as i32,
                is_extended,
                is_key_down: is_down,
                key_name: format_vk_name(vk, is_extended),
            }));

            if matches!(
                vk,
                0x09 | 0x0D | 0x1B | 0x20 | 0x21..=0x28 | 0x70..=0x7B | 0xA4 | 0xA5
            ) {
                return LRESULT(0);
            }
        }
    }

    DefSubclassProc(hwnd, msg, wparam, lparam)
}

unsafe extern "system" fn hook_proc(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    // Keep WH_KEYBOARD_LL ultra-fast & lock-free of any GUI mutexes so Windows never drops it!
    if code >= 0 && is_our_process_foreground() {
        let msg = wparam.0 as u32;
        let is_down = msg == WM_KEYDOWN || msg == WM_SYSKEYDOWN;
        let is_up = msg == WM_KEYUP || msg == WM_SYSKEYUP;

        if is_down || is_up {
            let kb = &*(lparam.0 as *const KBDLLHOOKSTRUCT);
            let vk = kb.vkCode as i32;
            let is_extended = (kb.flags.0 & LLKHF_EXTENDED.0) != 0;
            let is_injected = (kb.flags.0 & LLKHF_INJECTED.0) != 0;
            let alt_flag = (kb.flags.0 & LLKHF_ALTDOWN.0) != 0;

            if matches!(vk, 0x5B | 0x5C) {
                WIN_DOWN.store(is_down, Ordering::Relaxed);
            }
            if matches!(vk, 0xA4 | 0xA5 | 0x12) {
                ALT_DOWN.store(is_down, Ordering::Relaxed);
            }
            if matches!(vk, 0xA2 | 0xA3 | 0x11) {
                CTRL_DOWN.store(is_down, Ordering::Relaxed);
            }

            let win_active = WIN_DOWN.load(Ordering::Relaxed)
                || (GetAsyncKeyState(0x5B) as u16 & 0x8000) != 0
                || (GetAsyncKeyState(0x5C) as u16 & 0x8000) != 0;
            let alt_active = ALT_DOWN.load(Ordering::Relaxed)
                || alt_flag
                || (GetAsyncKeyState(0x12) as u16 & 0x8000) != 0;
            let ctrl_active = CTRL_DOWN.load(Ordering::Relaxed)
                || (GetAsyncKeyState(0x11) as u16 & 0x8000) != 0;

            if is_down && vk == 0x1B && !is_injected {
                send_msg(HookMessage::EscapePressed);
            }

            let mode = HOOK_MODE.load(Ordering::Relaxed);
            if mode == InputHookMode::TouchpadGestureGuard as u8 {
                if let Some(label) =
                    classify_touchpad_gesture(vk, is_injected, win_active, alt_active, ctrl_active)
                {
                    if is_down && label != "Modifier" {
                        send_msg(HookMessage::GestureBlocked(label.to_owned()));
                    }
                    return LRESULT(1);
                }
            } else {
                if is_injected
                    && classify_touchpad_gesture(vk, true, win_active, alt_active, ctrl_active)
                        .is_some()
                {
                    return LRESULT(1);
                }

                send_msg(HookMessage::KeyEvent(KeyboardEventInfo {
                    virtual_key: vk,
                    scan_code: kb.scanCode as i32,
                    is_extended,
                    is_key_down: is_down,
                    key_name: format_vk_name(vk, is_extended),
                }));

                if should_suppress_keyboard_test(vk, win_active, alt_active, ctrl_active) {
                    return LRESULT(1);
                }
            }
        }
    }

    let hh = HOOK_HANDLE.load(Ordering::Relaxed);
    CallNextHookEx(Some(HHOOK(hh as *mut _)), code, wparam, lparam)
}

fn send_msg(msg: HookMessage) {
    if let Ok(guard) = HOOK_SENDER.try_lock() {
        if let Some(tx) = guard.as_ref() {
            let _ = tx.send(msg);
        }
    }
}

fn classify_touchpad_gesture(
    vk: i32,
    is_injected: bool,
    win_active: bool,
    alt_active: bool,
    ctrl_active: bool,
) -> Option<&'static str> {
    if matches!(vk, 0x5B | 0x5C) {
        return Some("Modifier");
    }
    if is_injected && matches!(vk, 0xA4 | 0xA5 | 0x12 | 0xA2 | 0xA3 | 0x11 | 0xA0 | 0xA1) {
        return Some("Modifier");
    }
    if win_active || is_injected {
        if vk == 0x44 {
            return Some(loc::t(
                "3-Finger Swipe Down (Win+D blocked)",
                "Gestur 3 Jari Bawah (Win+D dicegah)",
            ));
        }
        if vk == 0x09 && (win_active || alt_active || is_injected) {
            return Some(if alt_active {
                loc::t(
                    "3-Finger Swipe Left/Right (Alt+Tab blocked)",
                    "Gestur 3 Jari Kiri/Kanan (Alt+Tab dicegah)",
                )
            } else {
                loc::t(
                    "3-Finger Swipe Up (Win+Tab blocked)",
                    "Gestur 3 Jari Atas (Win+Tab dicegah)",
                )
            });
        }
        if vk == 0x53 && win_active {
            return Some(loc::t("3-Finger Tap (Win+S blocked)", "Tap 3 Jari (Win+S dicegah)"));
        }
        if vk == 0x41 && win_active {
            return Some(loc::t("4-Finger Tap (Win+A blocked)", "Tap 4 Jari (Win+A dicegah)"));
        }
        if matches!(vk, 0x25 | 0x27) && ((ctrl_active && win_active) || is_injected) {
            return Some(loc::t(
                "4-Finger Swipe Left/Right (Desktop Switch blocked)",
                "Gestur 4 Jari Kiri/Kanan (Desktop Switch dicegah)",
            ));
        }
        if matches!(vk, 0x26 | 0x28) && win_active {
            return Some(loc::t(
                "Maximize/Minimize Gesture (Win+Arrow blocked)",
                "Gestur Maximize/Minimize (Win+Panah dicegah)",
            ));
        }
        if vk == 0x4D && win_active {
            return Some(loc::t(
                "Minimize All (Win+M blocked)",
                "Minimize All (Win+M dicegah)",
            ));
        }
        if win_active {
            return Some(loc::t(
                "Windows Shortcut (blocked during test)",
                "Shortcut Windows (dicegah saat tes)",
            ));
        }
    }
    if alt_active && matches!(vk, 0x09 | 0x73 | 0x20 | 0x1B) {
        return Some(loc::t(
            "Gesture / Alt Shortcut blocked",
            "Gestur / Alt Shortcut dicegah",
        ));
    }
    if is_injected {
        return Some(loc::t(
            "Touchpad Gesture Detected",
            "Gestur Touchpad Terdeteksi",
        ));
    }
    None
}

fn should_suppress_keyboard_test(
    vk: i32,
    win_active: bool,
    alt_active: bool,
    ctrl_active: bool,
) -> bool {
    if win_active || alt_active {
        return true;
    }
    if ctrl_active && matches!(vk, 0x1B | 0x57 | 0x51 | 0x09) {
        return true;
    }
    matches!(
        vk,
        0x09 | 0x0D | 0x1B | 0x20 | 0x2C | 0x5B..=0x5D | 0xA4 | 0xA5 | 0x12 | 0x70..=0x7B | 0x21..=0x28
    )
}

pub fn format_vk_name(vk: i32, is_extended: bool) -> String {
    match vk {
        0x08 => "Backspace".into(),
        0x09 => "Tab".into(),
        0x0D => if is_extended { "Numpad Enter" } else { "Enter" }.into(),
        0x13 => "Pause / Break".into(),
        0x14 => "Caps Lock".into(),
        0x1B => "Esc".into(),
        0x20 => "Space".into(),
        0x21 => "Page Up".into(),
        0x22 => "Page Down".into(),
        0x23 => "End".into(),
        0x24 => "Home".into(),
        0x25 => "Left Arrow".into(),
        0x26 => "Up Arrow".into(),
        0x27 => "Right Arrow".into(),
        0x28 => "Down Arrow".into(),
        0x2C => "Print Screen".into(),
        0x2D => "Insert".into(),
        0x2E => "Delete".into(),
        0x5B => "Left Windows".into(),
        0x5C => "Right Windows".into(),
        0x5D => "Context Menu".into(),
        0x60..=0x69 => format!("Numpad {}", vk - 0x60),
        0x6A => "Numpad *".into(),
        0x6B => "Numpad +".into(),
        0x6D => "Numpad -".into(),
        0x6E => "Numpad .".into(),
        0x6F => "Numpad /".into(),
        0x70..=0x7B => format!("F{}", vk - 0x6F),
        0x90 => "Num Lock".into(),
        0x91 => "Scroll Lock".into(),
        0xA0 => "Left Shift".into(),
        0xA1 => "Right Shift".into(),
        0xA2 => "Left Ctrl".into(),
        0xA3 => "Right Ctrl".into(),
        0xA4 => "Left Alt".into(),
        0xA5 => "Right Alt".into(),
        0xBA => "; :".into(),
        0xBB => "= +".into(),
        0xBC => ", <".into(),
        0xBD => "- _".into(),
        0xBE => ". >".into(),
        0xBF => "/ ?".into(),
        0xC0 => "` ~".into(),
        0xDB => "[ {".into(),
        0xDC => "\\ |".into(),
        0xDD => "] }".into(),
        0xDE => "' \"".into(),
        0xE2 => "\\ | (ISO)".into(),
        0x30..=0x39 | 0x41..=0x5A => (vk as u8 as char).to_string(),
        _ => format!("VK 0x{vk:02X}"),
    }
}

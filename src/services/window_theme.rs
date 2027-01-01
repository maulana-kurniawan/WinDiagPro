use windows::Win32::Foundation::HWND;
use windows::Win32::Graphics::Dwm::{DwmSetWindowAttribute, DWMWINDOWATTRIBUTE};

const DWMWA_USE_IMMUTABLE_DARK_MODE_ID: i32 = 20;
const DWMWA_WINDOW_CORNER_PREFERENCE_ID: i32 = 33;
const DWMWA_BORDER_COLOR_ID: i32 = 34;

const DWMWCP_DONOTROUND: u32 = 1;
const DWMWCP_ROUND: u32 = 2;

/// Synchronizes native Windows 11 DWM rounded corners, border tint, and dark/light frame attributes
/// for our custom frameless Rust window.
pub fn apply_window_chrome(hwnd_raw: isize, dark_mode: bool, maximized: bool) {
    if hwnd_raw == 0 {
        return;
    }
    let hwnd = HWND(hwnd_raw as *mut _);
    let dark_flag: i32 = if dark_mode { 1 } else { 0 };
    let corner_pref: u32 = if maximized {
        DWMWCP_DONOTROUND
    } else {
        DWMWCP_ROUND
    };
    // COLORREF is 0x00BBGGRR
    let border_color: u32 = if dark_mode {
        0x0044_3A33 // subtle slate border (#333A44)
    } else {
        0x00DB_CFCA // subtle cool light border (#CACFDB)
    };

    unsafe {
        let _ = DwmSetWindowAttribute(
            hwnd,
            DWMWINDOWATTRIBUTE(DWMWA_USE_IMMUTABLE_DARK_MODE_ID),
            &dark_flag as *const i32 as *const _,
            std::mem::size_of::<i32>() as u32,
        );
        let _ = DwmSetWindowAttribute(
            hwnd,
            DWMWINDOWATTRIBUTE(DWMWA_WINDOW_CORNER_PREFERENCE_ID),
            &corner_pref as *const u32 as *const _,
            std::mem::size_of::<u32>() as u32,
        );
        let _ = DwmSetWindowAttribute(
            hwnd,
            DWMWINDOWATTRIBUTE(DWMWA_BORDER_COLOR_ID),
            &border_color as *const u32 as *const _,
            std::mem::size_of::<u32>() as u32,
        );
    }
}

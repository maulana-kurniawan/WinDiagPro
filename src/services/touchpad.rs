use crate::models::{TouchContact, TouchpadDeviceInfo, TouchpadFrame};
use crate::services::gesture_guard;
use serde::Deserialize;
use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, AtomicIsize, AtomicU32, Ordering};
use std::sync::mpsc::Sender;
use std::sync::Mutex;
use std::time::Instant;
use windows::Win32::Devices::HumanInterfaceDevice::{
    HidP_GetCaps, HidP_GetUsageValue, HidP_GetUsages, HidP_GetValueCaps, HidP_Input,
    HIDP_CAPS, HIDP_STATUS_SUCCESS, HIDP_VALUE_CAPS, PHIDP_PREPARSED_DATA,
};
use windows::Win32::Foundation::{HWND, LPARAM, LRESULT, POINT, RECT, WPARAM};
use windows::Win32::Graphics::Gdi::ClientToScreen;
use windows::Win32::System::LibraryLoader::GetModuleHandleW;
use windows::Win32::System::Threading::GetCurrentProcessId;
use windows::Win32::UI::Input::{
    GetRawInputData, GetRawInputDeviceInfoW, RegisterRawInputDevices, HRAWINPUT,
    RAWINPUTDEVICE, RAWINPUTHEADER, RIDEV_REMOVE, RIDI_PREPARSEDDATA, RID_INPUT, RIM_TYPEHID,
};
use windows::Win32::UI::Shell::{DefSubclassProc, RemoveWindowSubclass, SetWindowSubclass};
use windows::Win32::UI::WindowsAndMessaging::{
    CallNextHookEx, ClipCursor, EnumChildWindows, GetClientRect, GetForegroundWindow,
    GetWindowThreadProcessId, LoadCursorW, SetCursor, SetCursorPos, SetWindowsHookExW, ShowCursor,
    UnhookWindowsHookEx, HHOOK, IDC_ARROW, MSLLHOOKSTRUCT, WH_MOUSE_LL, WM_ACTIVATE, WM_INPUT,
    WM_LBUTTONDOWN, WM_LBUTTONUP, WM_MOUSEHWHEEL, WM_MOUSEMOVE, WM_MOUSEWHEEL, WM_RBUTTONDOWN,
    WM_RBUTTONUP, WM_SETCURSOR,
};
use wmi::WMIConnection;

const HID_USAGE_PAGE_DIGITIZER: u16 = 0x0D;
const HID_USAGE_DIGITIZER_TOUCH_PAD: u16 = 0x05;
const HID_USAGE_PAGE_GENERIC: u16 = 0x01;
const HID_USAGE_GENERIC_X: u16 = 0x30;
const HID_USAGE_GENERIC_Y: u16 = 0x31;
const HID_USAGE_DIGITIZER_TIP_SWITCH: u16 = 0x42;
const HID_USAGE_DIGITIZER_CONTACT_ID: u16 = 0x51;
const HID_USAGE_DIGITIZER_CONTACT_COUNT: u16 = 0x54;
const HID_USAGE_PAGE_BUTTON: u16 = 0x09;
const SUBCLASS_ID: usize = 0x5744_5450;

pub enum TouchpadEvent {
    Frame(TouchpadFrame),
    Wheel { dx: i32, dy: i32 },
    Click { is_right: bool },
    GlobalGesture(String),
    WindowDeactivated,
}

#[derive(Clone)]
struct ContactCollectionInfo {
    link_collection: u16,
    min_x: i32,
    max_x: i32,
    min_y: i32,
    max_y: i32,
}

struct DeviceHidCache {
    preparsed: Vec<u8>,
    collections: Vec<ContactCollectionInfo>,
}

struct TouchpadRuntime {
    tx: Option<Sender<TouchpadEvent>>,
    cache: HashMap<isize, DeviceHidCache>,
    pending_contacts: Vec<TouchContact>,
    expected_remaining: i32,
    child_hwnds: Vec<isize>,
}

impl Default for TouchpadRuntime {
    fn default() -> Self {
        Self {
            tx: None,
            cache: HashMap::new(),
            pending_contacts: Vec::new(),
            expected_remaining: 0,
            child_hwnds: Vec::new(),
        }
    }
}

static RUNTIME: Mutex<Option<TouchpadRuntime>> = Mutex::new(None);
static TARGET_HWND: AtomicIsize = AtomicIsize::new(0);
static OUR_PID: AtomicU32 = AtomicU32::new(0);
static MOUSE_HOOK: AtomicIsize = AtomicIsize::new(0);
static LOCK_CURSOR: AtomicBool = AtomicBool::new(false);
static HIDE_CURSOR: AtomicBool = AtomicBool::new(false);
static CURSOR_HIDDEN_BY_US: AtomicBool = AtomicBool::new(false);

pub struct TouchpadService {
    is_listening: bool,
    hwnd: isize,
}

impl Default for TouchpadService {
    fn default() -> Self {
        Self {
            is_listening: false,
            hwnd: 0,
        }
    }
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct PnPEntity {
    Name: Option<String>,
    DeviceID: Option<String>,
}

pub fn detect_touchpad() -> TouchpadDeviceInfo {
    let mut info = TouchpadDeviceInfo::default();
    if let Ok(wmi) = WMIConnection::new() {
            if let Ok(rows) = wmi.raw_query::<PnPEntity>(
                "SELECT Name, DeviceID FROM Win32_PnPEntity WHERE Status='OK'",
            ) {
                for r in rows {
                    let name = r.Name.unwrap_or_default();
                    let low = name.to_ascii_lowercase();
                    if low.contains("touch pad") || low.contains("touchpad") {
                        info.has_precision_touchpad = true;
                        info.device_name = name;
                        info.hardware_id = r.DeviceID.unwrap_or_else(|| "-".into());
                        break;
                    }
                }
            }
    }
    info
}

impl TouchpadService {
    pub fn start_listening(&mut self, hwnd: isize, tx: Sender<TouchpadEvent>) -> bool {
        self.stop_listening();
        if hwnd == 0 {
            return false;
        }
        self.hwnd = hwnd;
        TARGET_HWND.store(hwnd, Ordering::SeqCst);
        unsafe {
            OUR_PID.store(GetCurrentProcessId(), Ordering::SeqCst);
        }

        // Forward Win11 global gesture events into same TouchpadEvent channel
        let (gtx, grx) = std::sync::mpsc::channel::<String>();
        let tx_clone = tx.clone();
        std::thread::spawn(move || {
            while let Ok(msg) = grx.recv() {
                if tx_clone.send(TouchpadEvent::GlobalGesture(msg)).is_err() {
                    break;
                }
            }
        });
        gesture_guard::set_sender(Some(gtx));
        gesture_guard::set_enabled(true);

        if let Ok(mut rt) = RUNTIME.lock() {
            *rt = Some(TouchpadRuntime {
                tx: Some(tx),
                ..Default::default()
            });
        }

        unsafe {
            let h = HWND(hwnd as *mut _);
            let _ = SetWindowSubclass(h, Some(window_subclass_proc), SUBCLASS_ID, 0);

            // Also subclass child HWNDs (e.g., OpenGL child viewport) so WM_SETCURSOR hides cursor reliably
            let _ = EnumChildWindows(Some(h), Some(enum_child_cb), LPARAM(0));

            let rid = [RAWINPUTDEVICE {
                usUsagePage: HID_USAGE_PAGE_DIGITIZER,
                usUsage: HID_USAGE_DIGITIZER_TOUCH_PAD,
                dwFlags: Default::default(),
                hwndTarget: h,
            }];
            let ok = RegisterRawInputDevices(&rid, std::mem::size_of::<RAWINPUTDEVICE>() as u32)
                .is_ok();
            self.is_listening = ok;

            let hmod = GetModuleHandleW(None).unwrap_or_default();
            let hook_res = SetWindowsHookExW(WH_MOUSE_LL, Some(mouse_hook_proc), Some(hmod.into()), 0)
                .or_else(|_| SetWindowsHookExW(WH_MOUSE_LL, Some(mouse_hook_proc), None, 0));
            if let Ok(hh) = hook_res {
                MOUSE_HOOK.store(hh.0 as isize, Ordering::SeqCst);
            }

            ok
        }
    }

    pub fn stop_listening(&mut self) {
        self.unlock_and_restore_cursor();
        gesture_guard::set_enabled(false);
        gesture_guard::set_sender(None);

        let hh = MOUSE_HOOK.swap(0, Ordering::SeqCst);
        if hh != 0 {
            unsafe {
                let _ = UnhookWindowsHookEx(HHOOK(hh as *mut _));
            }
        }

        if let Ok(mut rt_opt) = RUNTIME.lock() {
            if let Some(rt) = rt_opt.take() {
                unsafe {
                    for ch in rt.child_hwnds {
                        let _ = RemoveWindowSubclass(HWND(ch as *mut _), Some(window_subclass_proc), SUBCLASS_ID);
                    }
                }
            }
        }

        let hwnd = TARGET_HWND.swap(0, Ordering::SeqCst);
        if hwnd != 0 {
            unsafe {
                if self.is_listening {
                    let rid = [RAWINPUTDEVICE {
                        usUsagePage: HID_USAGE_PAGE_DIGITIZER,
                        usUsage: HID_USAGE_DIGITIZER_TOUCH_PAD,
                        dwFlags: RIDEV_REMOVE,
                        hwndTarget: HWND::default(),
                    }];
                    let _ = RegisterRawInputDevices(&rid, std::mem::size_of::<RAWINPUTDEVICE>() as u32);
                    self.is_listening = false;
                }
                let _ = RemoveWindowSubclass(HWND(hwnd as *mut _), Some(window_subclass_proc), SUBCLASS_ID);
            }
        }
        self.hwnd = 0;
    }

    pub fn lock_and_hide_cursor(&self) {
        LOCK_CURSOR.store(true, Ordering::SeqCst);
        let hwnd = TARGET_HWND.load(Ordering::Relaxed);
        if hwnd != 0 {
            unsafe {
                let h = HWND(hwnd as *mut _);
                let mut rc = RECT::default();
                if GetClientRect(h, &mut rc).is_ok() {
                    let mut pt = POINT {
                        x: (rc.left + rc.right) / 2,
                        y: (rc.top + rc.bottom) / 2,
                    };
                    if ClientToScreen(h, &mut pt).as_bool() {
                        let _ = SetCursorPos(pt.x, pt.y);
                        let clip = RECT {
                            left: pt.x,
                            top: pt.y,
                            right: pt.x + 2,
                            bottom: pt.y + 2,
                        };
                        let _ = ClipCursor(Some(&clip));
                    }
                }
            }
        }
        set_cursor_hidden(true);
    }

    pub fn unlock_and_restore_cursor(&self) {
        LOCK_CURSOR.store(false, Ordering::SeqCst);
        unsafe {
            let _ = ClipCursor(None);
        }
        set_cursor_hidden(false);
    }

    pub fn is_cursor_locked(&self) -> bool {
        LOCK_CURSOR.load(Ordering::Relaxed)
    }

    pub fn is_os_gesture_guard_active(&self) -> bool {
        gesture_guard::is_active()
    }
}

impl Drop for TouchpadService {
    fn drop(&mut self) {
        self.stop_listening();
    }
}

fn set_cursor_hidden(hidden: bool) {
    HIDE_CURSOR.store(hidden, Ordering::SeqCst);
    unsafe {
        if hidden && !CURSOR_HIDDEN_BY_US.swap(true, Ordering::SeqCst) {
            SetCursor(None);
            while ShowCursor(false) >= 0 {}
        } else if !hidden && CURSOR_HIDDEN_BY_US.swap(false, Ordering::SeqCst) {
            while ShowCursor(true) < 0 {}
            if let Ok(arrow) = LoadCursorW(None, IDC_ARROW) {
                SetCursor(Some(arrow));
            }
        }
    }
}

unsafe extern "system" fn enum_child_cb(child: HWND, _lparam: LPARAM) -> windows::core::BOOL {
    if SetWindowSubclass(child, Some(window_subclass_proc), SUBCLASS_ID, 0).as_bool() {
        if let Ok(mut g) = RUNTIME.try_lock() {
            if let Some(rt) = g.as_mut() {
                rt.child_hwnds.push(child.0 as isize);
            }
        }
    }
    true.into()
}

unsafe fn is_our_process_foreground() -> bool {
    let fg = GetForegroundWindow();
    if fg.0.is_null() {
        return false;
    }
    let mut fg_pid = 0u32;
    GetWindowThreadProcessId(fg, Some(&mut fg_pid));
    let expected = OUR_PID.load(Ordering::Relaxed);
    expected != 0 && fg_pid == expected
}

unsafe extern "system" fn mouse_hook_proc(code: i32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    if code >= 0 && is_our_process_foreground() {
        let msg = wparam.0 as u32;
        if msg == WM_MOUSEWHEEL || msg == WM_MOUSEHWHEEL {
            let ms = &*(lparam.0 as *const MSLLHOOKSTRUCT);
            let delta = ((ms.mouseData >> 16) & 0xFFFF) as i16 as i32;
            emit_event(if msg == WM_MOUSEWHEEL {
                TouchpadEvent::Wheel { dx: 0, dy: delta }
            } else {
                TouchpadEvent::Wheel { dx: delta, dy: 0 }
            });
            return LRESULT(1);
        }

        if LOCK_CURSOR.load(Ordering::Relaxed) {
            match msg {
                WM_MOUSEMOVE | WM_LBUTTONUP | WM_RBUTTONUP => return LRESULT(1),
                WM_LBUTTONDOWN => {
                    emit_event(TouchpadEvent::Click { is_right: false });
                    return LRESULT(1);
                }
                WM_RBUTTONDOWN => {
                    emit_event(TouchpadEvent::Click { is_right: true });
                    return LRESULT(1);
                }
                _ => {}
            }
        }
    }

    let hh = MOUSE_HOOK.load(Ordering::Relaxed);
    CallNextHookEx(Some(HHOOK(hh as *mut _)), code, wparam, lparam)
}

unsafe extern "system" fn window_subclass_proc(
    hwnd: HWND,
    msg: u32,
    wparam: WPARAM,
    lparam: LPARAM,
    _uid: usize,
    _ref_data: usize,
) -> LRESULT {
    if msg == WM_INPUT {
        process_raw_input(HRAWINPUT(lparam.0 as *mut _));
    } else if msg == WM_SETCURSOR && (HIDE_CURSOR.load(Ordering::Relaxed) || LOCK_CURSOR.load(Ordering::Relaxed)) {
        SetCursor(None);
        return LRESULT(1);
    } else if msg == WM_ACTIVATE {
        let state = (wparam.0 & 0xFFFF) as u32;
        if state == 0 {
            LOCK_CURSOR.store(false, Ordering::SeqCst);
            let _ = ClipCursor(None);
            set_cursor_hidden(false);
            emit_event(TouchpadEvent::WindowDeactivated);
        }
    } else if msg == WM_MOUSEWHEEL || msg == WM_MOUSEHWHEEL {
        let delta = ((wparam.0 >> 16) & 0xFFFF) as i16 as i32;
        emit_event(if msg == WM_MOUSEWHEEL {
            TouchpadEvent::Wheel { dx: 0, dy: delta }
        } else {
            TouchpadEvent::Wheel { dx: delta, dy: 0 }
        });
        return LRESULT(0);
    }

    DefSubclassProc(hwnd, msg, wparam, lparam)
}

fn emit_event(ev: TouchpadEvent) {
    if let Ok(g) = RUNTIME.try_lock() {
        if let Some(rt) = g.as_ref() {
            if let Some(tx) = rt.tx.as_ref() {
                let _ = tx.send(ev);
            }
        }
    }
}

unsafe fn process_raw_input(hraw: HRAWINPUT) {
    let header_size = std::mem::size_of::<RAWINPUTHEADER>() as u32;
    let mut size = 0u32;
    if GetRawInputData(hraw, RID_INPUT, None, &mut size, header_size) != 0 || size <= header_size {
        return;
    }

    let mut buf = vec![0u8; size as usize];
    if GetRawInputData(
        hraw,
        RID_INPUT,
        Some(buf.as_mut_ptr() as *mut _),
        &mut size,
        header_size,
    ) != size
    {
        return;
    }

    let header = *(buf.as_ptr() as *const RAWINPUTHEADER);
    if header.dwType != RIM_TYPEHID.0 {
        return;
    }

    let hid_off = header_size as usize;
    if hid_off + 8 > buf.len() {
        return;
    }
    let dw_size_hid = u32::from_le_bytes(buf[hid_off..hid_off + 4].try_into().unwrap()) as usize;
    let dw_count = u32::from_le_bytes(buf[hid_off + 4..hid_off + 8].try_into().unwrap()) as usize;
    if dw_size_hid == 0 || dw_count == 0 {
        return;
    }

    let Ok(mut g) = RUNTIME.try_lock() else {
        return;
    };
    let Some(rt) = g.as_mut() else {
        return;
    };

    let dev_key = header.hDevice.0 as isize;
    if !rt.cache.contains_key(&dev_key) {
        if let Some(info) = build_device_cache(header.hDevice) {
            rt.cache.insert(dev_key, info);
        } else {
            return;
        }
    }

    let cache = rt.cache.get(&dev_key).unwrap();
    if cache.collections.is_empty() {
        return;
    }

    let preparsed = PHIDP_PREPARSED_DATA(cache.preparsed.as_ptr() as isize);
    let cols = cache.collections.clone();

    for r in 0..dw_count {
        let start = hid_off + 8 + r * dw_size_hid;
        if start + dw_size_hid > buf.len() {
            break;
        }
        let report = &mut buf[start..start + dw_size_hid];

        let mut btn_usages = [0u16; 8];
        let mut btn_count = btn_usages.len() as u32;
        let button_down = HidP_GetUsages(
            HidP_Input,
            HID_USAGE_PAGE_BUTTON,
            Some(0),
            btn_usages.as_mut_ptr(),
            &mut btn_count,
            preparsed,
            report,
        ) == HIDP_STATUS_SUCCESS
            && btn_count > 0;

        let mut contact_count = 0u32;
        let has_cc = HidP_GetUsageValue(
            HidP_Input,
            HID_USAGE_PAGE_DIGITIZER,
            Some(0),
            HID_USAGE_DIGITIZER_CONTACT_COUNT,
            &mut contact_count,
            preparsed,
            report,
        ) == HIDP_STATUS_SUCCESS;

        if has_cc && contact_count > 0 {
            rt.pending_contacts.clear();
            rt.expected_remaining = contact_count as i32;
        }

        let mut read_slots = 0i32;
        for col in &cols {
            if rt.expected_remaining > 0 && read_slots >= rt.expected_remaining {
                break;
            }
            let mut raw_x = 0u32;
            let mut raw_y = 0u32;
            if HidP_GetUsageValue(
                HidP_Input,
                HID_USAGE_PAGE_GENERIC,
                Some(col.link_collection),
                HID_USAGE_GENERIC_X,
                &mut raw_x,
                preparsed,
                report,
            ) != HIDP_STATUS_SUCCESS
            {
                continue;
            }
            if HidP_GetUsageValue(
                HidP_Input,
                HID_USAGE_PAGE_GENERIC,
                Some(col.link_collection),
                HID_USAGE_GENERIC_Y,
                &mut raw_y,
                preparsed,
                report,
            ) != HIDP_STATUS_SUCCESS
            {
                continue;
            }

            let mut contact_id = 0u32;
            let _ = HidP_GetUsageValue(
                HidP_Input,
                HID_USAGE_PAGE_DIGITIZER,
                Some(col.link_collection),
                HID_USAGE_DIGITIZER_CONTACT_ID,
                &mut contact_id,
                preparsed,
                report,
            );

            let mut dig_usages = [0u16; 8];
            let mut dig_count = dig_usages.len() as u32;
            let mut tip_switch = false;
            if HidP_GetUsages(
                HidP_Input,
                HID_USAGE_PAGE_DIGITIZER,
                Some(col.link_collection),
                dig_usages.as_mut_ptr(),
                &mut dig_count,
                preparsed,
                report,
            ) == HIDP_STATUS_SUCCESS
            {
                tip_switch = dig_usages[..dig_count as usize].contains(&HID_USAGE_DIGITIZER_TIP_SWITCH);
            }

            read_slots += 1;
            if tip_switch {
                let nx = ((raw_x as i32 - col.min_x) as f64 / (col.max_x - col.min_x) as f64)
                    .clamp(0.0, 1.0);
                let ny = ((raw_y as i32 - col.min_y) as f64 / (col.max_y - col.min_y) as f64)
                    .clamp(0.0, 1.0);
                rt.pending_contacts.push(TouchContact {
                    contact_id: contact_id as i32,
                    norm_x: nx,
                    norm_y: ny,
                    is_touching: true,
                });
            }
        }

        if rt.expected_remaining > 0 {
            rt.expected_remaining = (rt.expected_remaining - read_slots).max(0);
        }

        if rt.expected_remaining == 0 {
            let frame = TouchpadFrame {
                contacts: std::mem::take(&mut rt.pending_contacts),
                physical_button_down: button_down,
                timestamp: Instant::now(),
            };
            if let Some(tx) = rt.tx.as_ref() {
                let _ = tx.send(TouchpadEvent::Frame(frame));
            }
        }
    }
}

unsafe fn build_device_cache(hdev: windows::Win32::Foundation::HANDLE) -> Option<DeviceHidCache> {
    let mut size = 0u32;
    let _ = GetRawInputDeviceInfoW(Some(hdev), RIDI_PREPARSEDDATA, None, &mut size);
    if size == 0 {
        return None;
    }
    let mut preparsed = vec![0u8; size as usize];
    if GetRawInputDeviceInfoW(
        Some(hdev),
        RIDI_PREPARSEDDATA,
        Some(preparsed.as_mut_ptr() as *mut _),
        &mut size,
    ) == u32::MAX
    {
        return None;
    }

    let pp = PHIDP_PREPARSED_DATA(preparsed.as_ptr() as isize);
    let mut caps = HIDP_CAPS::default();
    if HidP_GetCaps(pp, &mut caps) != HIDP_STATUS_SUCCESS {
        return None;
    }
    let mut val_count = caps.NumberInputValueCaps;
    if val_count == 0 {
        return None;
    }
    let mut val_caps = vec![HIDP_VALUE_CAPS::default(); val_count as usize];
    if HidP_GetValueCaps(HidP_Input, val_caps.as_mut_ptr(), &mut val_count, pp)
        != HIDP_STATUS_SUCCESS
    {
        return None;
    }

    let mut map: HashMap<u16, ContactCollectionInfo> = HashMap::new();
    for vc in val_caps.iter().take(val_count as usize) {
        let usage_min = vc.Anonymous.Range.UsageMin;
        if vc.UsagePage == HID_USAGE_PAGE_GENERIC
            && (usage_min == HID_USAGE_GENERIC_X || usage_min == HID_USAGE_GENERIC_Y)
        {
            let entry = map.entry(vc.LinkCollection).or_insert(ContactCollectionInfo {
                link_collection: vc.LinkCollection,
                min_x: 0,
                max_x: 0,
                min_y: 0,
                max_y: 0,
            });
            if usage_min == HID_USAGE_GENERIC_X {
                entry.min_x = vc.LogicalMin;
                entry.max_x = vc.LogicalMax.max(vc.LogicalMin + 1);
            } else {
                entry.min_y = vc.LogicalMin;
                entry.max_y = vc.LogicalMax.max(vc.LogicalMin + 1);
            }
        }
    }

    let mut collections: Vec<ContactCollectionInfo> = map
        .into_values()
        .filter(|c| c.max_x > c.min_x && c.max_y > c.min_y)
        .collect();
    collections.sort_by_key(|c| c.link_collection);

    Some(DeviceHidCache {
        preparsed,
        collections,
    })
}

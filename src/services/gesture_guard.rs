use crate::loc;
use std::ffi::c_void;
use std::sync::atomic::{AtomicBool, AtomicIsize, AtomicU32, Ordering};
use std::sync::mpsc::Sender;
use std::sync::Mutex;
use windows::core::{GUID, HRESULT, HSTRING, PCWSTR};
use windows::Win32::System::WinRT::{
    RoGetActivationFactory, RoInitialize, RO_INIT_MULTITHREADED,
};

const ALL_GLOBAL_GESTURES: u32 = 1 | 2 | 4 | 8 | 16 | 32;

const IID_IUNKNOWN: GUID = GUID::from_u128(0x00000000_0000_0000_c000_000000000046);
const IID_STATICS: GUID = GUID::from_u128(0x207ef171_1a73_51cd_a694_8840e09dbafa);
const IID_GLOBAL_ACTION_ARGS: GUID = GUID::from_u128(0x6edad206_e4e3_5f39_9d13_8575e8e2a12b);
const IID_HANDLER_GLOBAL_ACTION: GUID = GUID::from_u128(0x3fdb14d0_c3b2_576e_b900_aaa14e0ff77c);
const IID_HANDLER_POINTER: GUID = GUID::from_u128(0x0b05a28c_2064_5b06_94f3_324fb004ece0);

static CONTROLLER_PTR: AtomicIsize = AtomicIsize::new(0);
static IS_ENABLED: AtomicBool = AtomicBool::new(false);
static TRACKING_MANIP: AtomicBool = AtomicBool::new(false);
static START_X_BITS: AtomicU32 = AtomicU32::new(0);
static START_Y_BITS: AtomicU32 = AtomicU32::new(0);
static ACTION_TOKEN: Mutex<i64> = Mutex::new(0);
static PRESSED_TOKEN: Mutex<i64> = Mutex::new(0);
static MOVED_TOKEN: Mutex<i64> = Mutex::new(0);
static RELEASED_TOKEN: Mutex<i64> = Mutex::new(0);
static GESTURE_SENDER: Mutex<Option<Sender<String>>> = Mutex::new(None);
static SINK_KEEPALIVE: Mutex<Vec<isize>> = Mutex::new(Vec::new());

pub fn is_active() -> bool {
    CONTROLLER_PTR.load(Ordering::Relaxed) != 0 && IS_ENABLED.load(Ordering::Relaxed)
}

pub fn set_sender(tx: Option<Sender<String>>) {
    if let Ok(mut g) = GESTURE_SENDER.lock() {
        *g = tx;
    }
}

fn emit_gesture(label: &str) {
    if let Ok(g) = GESTURE_SENDER.try_lock() {
        if let Some(tx) = g.as_ref() {
            let _ = tx.send(label.to_owned());
        }
    }
}

// --- Minimal COM vtable wrappers matching Windows.UI.Input.TouchpadGesturesController ---

#[repr(C)]
struct StaticsVtbl {
    query_interface: unsafe extern "system" fn(*mut c_void, *const GUID, *mut *mut c_void) -> HRESULT,
    add_ref: unsafe extern "system" fn(*mut c_void) -> u32,
    release: unsafe extern "system" fn(*mut c_void) -> u32,
    get_iids: unsafe extern "system" fn(*mut c_void, *mut u32, *mut *mut GUID) -> HRESULT,
    get_runtime_class_name: unsafe extern "system" fn(*mut c_void, *mut *mut c_void) -> HRESULT,
    get_trust_level: unsafe extern "system" fn(*mut c_void, *mut u32) -> HRESULT,
    is_supported: unsafe extern "system" fn(*mut c_void, *mut bool) -> HRESULT,
    create_for_process: unsafe extern "system" fn(*mut c_void, *mut *mut c_void) -> HRESULT,
}

#[repr(C)]
struct ControllerVtbl {
    query_interface: unsafe extern "system" fn(*mut c_void, *const GUID, *mut *mut c_void) -> HRESULT,
    add_ref: unsafe extern "system" fn(*mut c_void) -> u32,
    release: unsafe extern "system" fn(*mut c_void) -> u32,
    get_iids: unsafe extern "system" fn(*mut c_void, *mut u32, *mut *mut GUID) -> HRESULT,
    get_runtime_class_name: unsafe extern "system" fn(*mut c_void, *mut *mut c_void) -> HRESULT,
    get_trust_level: unsafe extern "system" fn(*mut c_void, *mut u32) -> HRESULT,
    get_enabled: unsafe extern "system" fn(*mut c_void, *mut bool) -> HRESULT,
    put_enabled: unsafe extern "system" fn(*mut c_void, bool) -> HRESULT,
    get_supported_gestures: unsafe extern "system" fn(*mut c_void, *mut u32) -> HRESULT,
    put_supported_gestures: unsafe extern "system" fn(*mut c_void, u32) -> HRESULT,
    add_pointer_pressed: unsafe extern "system" fn(*mut c_void, *mut c_void, *mut i64) -> HRESULT,
    remove_pointer_pressed: unsafe extern "system" fn(*mut c_void, i64) -> HRESULT,
    add_pointer_moved: unsafe extern "system" fn(*mut c_void, *mut c_void, *mut i64) -> HRESULT,
    remove_pointer_moved: unsafe extern "system" fn(*mut c_void, i64) -> HRESULT,
    add_pointer_released: unsafe extern "system" fn(*mut c_void, *mut c_void, *mut i64) -> HRESULT,
    remove_pointer_released: unsafe extern "system" fn(*mut c_void, i64) -> HRESULT,
    add_global_action_performed: unsafe extern "system" fn(*mut c_void, *mut c_void, *mut i64) -> HRESULT,
    remove_global_action_performed: unsafe extern "system" fn(*mut c_void, i64) -> HRESULT,
}

#[repr(C)]
struct GlobalActionArgsVtbl {
    query_interface: unsafe extern "system" fn(*mut c_void, *const GUID, *mut *mut c_void) -> HRESULT,
    add_ref: unsafe extern "system" fn(*mut c_void) -> u32,
    release: unsafe extern "system" fn(*mut c_void) -> u32,
    get_iids: unsafe extern "system" fn(*mut c_void, *mut u32, *mut *mut GUID) -> HRESULT,
    get_runtime_class_name: unsafe extern "system" fn(*mut c_void, *mut *mut c_void) -> HRESULT,
    get_trust_level: unsafe extern "system" fn(*mut c_void, *mut u32) -> HRESULT,
    get_action: unsafe extern "system" fn(*mut c_void, *mut i32) -> HRESULT,
}

#[repr(C)]
struct HandlerVtbl {
    query_interface: unsafe extern "system" fn(*mut c_void, *const GUID, *mut *mut c_void) -> HRESULT,
    add_ref: unsafe extern "system" fn(*mut c_void) -> u32,
    release: unsafe extern "system" fn(*mut c_void) -> u32,
    invoke: unsafe extern "system" fn(*mut c_void, *mut c_void, *mut c_void) -> HRESULT,
}

#[repr(C)]
struct ComSink {
    vtbl: *const HandlerVtbl,
    refs: AtomicU32,
    is_global_action: bool,
    pointer_kind: u8, // 0=Pressed, 1=Moved, 2=Released
}

const E_NOINTERFACE: HRESULT = HRESULT(0x8000_4002u32 as i32);

unsafe extern "system" fn sink_qi(
    this: *mut c_void,
    iid: *const GUID,
    out: *mut *mut c_void,
) -> HRESULT {
    if out.is_null() || iid.is_null() {
        return E_NOINTERFACE;
    }
    let sink = &*(this as *const ComSink);
    let wanted = *iid;
    let ok = wanted == IID_IUNKNOWN
        || (sink.is_global_action && wanted == IID_HANDLER_GLOBAL_ACTION)
        || (!sink.is_global_action && wanted == IID_HANDLER_POINTER);
    if ok {
        sink.refs.fetch_add(1, Ordering::Relaxed);
        *out = this;
        HRESULT(0)
    } else {
        *out = std::ptr::null_mut();
        E_NOINTERFACE
    }
}

unsafe extern "system" fn sink_add_ref(this: *mut c_void) -> u32 {
    let sink = &*(this as *const ComSink);
    sink.refs.fetch_add(1, Ordering::Relaxed) + 1
}

unsafe extern "system" fn sink_release(this: *mut c_void) -> u32 {
    let sink = &*(this as *const ComSink);
    let prev = sink.refs.fetch_sub(1, Ordering::Release);
    if prev == 1 {
        std::sync::atomic::fence(Ordering::Acquire);
        drop(Box::from_raw(this as *mut ComSink));
    }
    prev.saturating_sub(1)
}

unsafe extern "system" fn global_action_invoke(
    _this: *mut c_void,
    _sender: *mut c_void,
    args: *mut c_void,
) -> HRESULT {
    let mut action = -1i32;
    if !args.is_null() {
        let vtbl = *(args as *mut *const GlobalActionArgsVtbl);
        let mut qi_out = std::ptr::null_mut();
        if ((*vtbl).query_interface)(args, &IID_GLOBAL_ACTION_ARGS, &mut qi_out).is_ok()
            && !qi_out.is_null()
        {
            let ga_vtbl = *(qi_out as *mut *const GlobalActionArgsVtbl);
            let _ = ((*ga_vtbl).get_action)(qi_out, &mut action);
            ((*ga_vtbl).release)(qi_out);
        } else {
            let _ = ((*vtbl).get_action)(args, &mut action);
        }
    }

    let label = match action {
        0 => loc::t(
            "3-Finger Tap Detected (OS Blocked) ✓",
            "Tap 3 Jari Terdeteksi (OS Dicegah) ✓",
        ),
        1 => loc::t(
            "4-Finger Tap Detected (OS Blocked) ✓",
            "Tap 4 Jari Terdeteksi (OS Dicegah) ✓",
        ),
        2 => loc::t("5-Finger Tap Detected ✓", "Tap 5 Jari Terdeteksi ✓"),
        3 => loc::t("3-Finger Press Detected ✓", "Tekan 3 Jari Terdeteksi ✓"),
        4 => loc::t("4-Finger Press Detected ✓", "Tekan 4 Jari Terdeteksi ✓"),
        5 => loc::t("5-Finger Press Detected ✓", "Tekan 5 Jari Terdeteksi ✓"),
        _ => loc::t(
            "Multi-Finger Gesture Detected ✓",
            "Aksi Gestur Multi-Jari Terdeteksi ✓",
        ),
    };
    emit_gesture(label);
    HRESULT(0)
}

unsafe extern "system" fn pointer_invoke(
    this: *mut c_void,
    _sender: *mut c_void,
    args: *mut c_void,
) -> HRESULT {
    let sink = &*(this as *const ComSink);
    if args.is_null() {
        return HRESULT(0);
    }

    // Minimal IPointerEventArgs layout (WinRT IInspectable + 6 methods):
    // 6: get_CurrentPoint(out IPointerPoint), 7: get_Handled(out bool), 8: put_Handled(bool)
    // Mark event handled so Windows Shell does not act on 3/4/5-finger swipes.
    #[repr(C)]
    struct PointerArgsVtbl {
        pad: [*const c_void; 6],
        get_current_point: unsafe extern "system" fn(*mut c_void, *mut *mut c_void) -> HRESULT,
        get_handled: unsafe extern "system" fn(*mut c_void, *mut bool) -> HRESULT,
        put_handled: unsafe extern "system" fn(*mut c_void, bool) -> HRESULT,
    }
    #[repr(C)]
    struct PointerPointVtbl {
        pad: [*const c_void; 8], // IInspectable(6) + get_PointerDevice(1) + get_PointerId(1)
        get_position: unsafe extern "system" fn(*mut c_void, *mut [f32; 2]) -> HRESULT,
        pad2: [*const c_void; 2],
        release_idx: usize,
    }
    #[repr(C)]
    struct IUnknownVtbl {
        qi: *const c_void,
        add_ref: *const c_void,
        release: unsafe extern "system" fn(*mut c_void) -> u32,
    }

    let args_vtbl = *(args as *mut *const PointerArgsVtbl);
    let _ = ((*args_vtbl).put_handled)(args, true);

    let mut pt_obj = std::ptr::null_mut();
    let mut pos = [0.0f32; 2];
    if ((*args_vtbl).get_current_point)(args, &mut pt_obj).is_ok() && !pt_obj.is_null() {
        let pt_vtbl = *(pt_obj as *mut *const PointerPointVtbl);
        let _ = ((*pt_vtbl).get_position)(pt_obj, &mut pos);
        let unk_vtbl = *(pt_obj as *mut *const IUnknownVtbl);
        ((*unk_vtbl).release)(pt_obj);
    }

    match sink.pointer_kind {
        0 => {
            TRACKING_MANIP.store(true, Ordering::Relaxed);
            START_X_BITS.store(pos[0].to_bits(), Ordering::Relaxed);
            START_Y_BITS.store(pos[1].to_bits(), Ordering::Relaxed);
        }
        1 => {
            if TRACKING_MANIP.load(Ordering::Relaxed) {
                let sx = f32::from_bits(START_X_BITS.load(Ordering::Relaxed));
                let sy = f32::from_bits(START_Y_BITS.load(Ordering::Relaxed));
                let dx = pos[0] - sx;
                let dy = pos[1] - sy;
                if (dx * dx + dy * dy).sqrt() >= 24.0 || (dx == 0.0 && dy == 0.0) {
                    let label = if dy.abs() >= dx.abs() {
                        if dy > 0.0 {
                            loc::t(
                                "3/4-Finger Swipe Down (Minimize Blocked) ✓",
                                "Swipe 3/4 Jari Bawah (Minimize Dicegah) ✓",
                            )
                        } else {
                            loc::t(
                                "3/4-Finger Swipe Up (Task View Blocked) ✓",
                                "Swipe 3/4 Jari Atas (Task View Dicegah) ✓",
                            )
                        }
                    } else if dx > 0.0 {
                        loc::t(
                            "3/4-Finger Swipe Right (App Switch Blocked) ✓",
                            "Swipe 3/4 Jari Kanan (Switch App Dicegah) ✓",
                        )
                    } else {
                        loc::t(
                            "3/4-Finger Swipe Left (App Switch Blocked) ✓",
                            "Swipe 3/4 Jari Kiri (Switch App Dicegah) ✓",
                        )
                    };
                    emit_gesture(label);
                    START_X_BITS.store(pos[0].to_bits(), Ordering::Relaxed);
                    START_Y_BITS.store(pos[1].to_bits(), Ordering::Relaxed);
                }
            }
        }
        _ => {
            TRACKING_MANIP.store(false, Ordering::Relaxed);
        }
    }

    HRESULT(0)
}

static GLOBAL_ACTION_VTBL: HandlerVtbl = HandlerVtbl {
    query_interface: sink_qi,
    add_ref: sink_add_ref,
    release: sink_release,
    invoke: global_action_invoke,
};

static POINTER_VTBL: HandlerVtbl = HandlerVtbl {
    query_interface: sink_qi,
    add_ref: sink_add_ref,
    release: sink_release,
    invoke: pointer_invoke,
};

fn alloc_sink(is_global_action: bool, pointer_kind: u8) -> *mut c_void {
    let boxed = Box::new(ComSink {
        vtbl: if is_global_action {
            &GLOBAL_ACTION_VTBL
        } else {
            &POINTER_VTBL
        },
        refs: AtomicU32::new(1),
        is_global_action,
        pointer_kind,
    });
    Box::into_raw(boxed) as *mut c_void
}

pub fn set_enabled(enabled: bool) -> bool {
    unsafe {
        if !enabled {
            IS_ENABLED.store(false, Ordering::SeqCst);
            let ctrl = CONTROLLER_PTR.load(Ordering::Relaxed) as *mut c_void;
            if !ctrl.is_null() {
                let vtbl = *(ctrl as *mut *const ControllerVtbl);
                let _ = ((*vtbl).put_enabled)(ctrl, false);
            }
            return false;
        }

        let _ = RoInitialize(RO_INIT_MULTITHREADED);

        let mut ctrl = CONTROLLER_PTR.load(Ordering::Relaxed) as *mut c_void;
        if ctrl.is_null() {
            let class_name = HSTRING::from("Windows.UI.Input.TouchpadGesturesController");
            let factory: Result<windows_core::IInspectable, _> = RoGetActivationFactory(&class_name);
            let Ok(factory_insp) = factory else {
                return false;
            };
            let raw_factory = windows_core::Interface::as_raw(&factory_insp);
            let f_vtbl = *(raw_factory as *mut *const StaticsVtbl);
            let mut statics_ptr = std::ptr::null_mut();
            if ((*f_vtbl).query_interface)(raw_factory, &IID_STATICS, &mut statics_ptr).is_err()
                || statics_ptr.is_null()
            {
                return false;
            }
            let s_vtbl = *(statics_ptr as *mut *const StaticsVtbl);
            let mut supported = false;
            if ((*s_vtbl).is_supported)(statics_ptr, &mut supported).is_err() || !supported {
                ((*s_vtbl).release)(statics_ptr);
                return false;
            }

            let mut new_ctrl = std::ptr::null_mut();
            let hr = ((*s_vtbl).create_for_process)(statics_ptr, &mut new_ctrl);
            ((*s_vtbl).release)(statics_ptr);
            if hr.is_err() || new_ctrl.is_null() {
                return false;
            }

            let c_vtbl = *(new_ctrl as *mut *const ControllerVtbl);
            let _ = ((*c_vtbl).put_supported_gestures)(new_ctrl, ALL_GLOBAL_GESTURES);

            let action_sink = alloc_sink(true, 0);
            let p_press = alloc_sink(false, 0);
            let p_move = alloc_sink(false, 1);
            let p_rel = alloc_sink(false, 2);

            let mut tok = 0i64;
            if ((*c_vtbl).add_global_action_performed)(new_ctrl, action_sink, &mut tok).is_ok() {
                if let Ok(mut g) = ACTION_TOKEN.lock() {
                    *g = tok;
                }
            }
            if ((*c_vtbl).add_pointer_pressed)(new_ctrl, p_press, &mut tok).is_ok() {
                if let Ok(mut g) = PRESSED_TOKEN.lock() {
                    *g = tok;
                }
            }
            if ((*c_vtbl).add_pointer_moved)(new_ctrl, p_move, &mut tok).is_ok() {
                if let Ok(mut g) = MOVED_TOKEN.lock() {
                    *g = tok;
                }
            }
            if ((*c_vtbl).add_pointer_released)(new_ctrl, p_rel, &mut tok).is_ok() {
                if let Ok(mut g) = RELEASED_TOKEN.lock() {
                    *g = tok;
                }
            }

            if let Ok(mut keep) = SINK_KEEPALIVE.lock() {
                keep.push(action_sink as isize);
                keep.push(p_press as isize);
                keep.push(p_move as isize);
                keep.push(p_rel as isize);
            }

            CONTROLLER_PTR.store(new_ctrl as isize, Ordering::SeqCst);
            ctrl = new_ctrl;
        }

        let _ = PCWSTR::null(); // silence unused import if any
        let c_vtbl = *(ctrl as *mut *const ControllerVtbl);
        if ((*c_vtbl).put_enabled)(ctrl, true).is_ok() {
            IS_ENABLED.store(true, Ordering::SeqCst);
            true
        } else {
            false
        }
    }
}

use crate::loc;
use crate::models::{FanInfo, FanSnapshot, ThermalReading};
use crate::services::elevation;
use serde::Deserialize;
use std::collections::HashMap;
use std::ffi::{c_char, c_void, CStr};
use std::os::windows::process::CommandExt;
use std::path::PathBuf;
use std::process::Command;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::{Arc, Mutex};
use std::time::{Duration, Instant};
use windows::core::{PCSTR, PCWSTR};
use windows::Win32::Foundation::{FreeLibrary, HMODULE};
use windows::Win32::System::LibraryLoader::{GetProcAddress, LoadLibraryW};
use wmi::WMIConnection;

const CREATE_NO_WINDOW: u32 = 0x0800_0000;

type NvmlInitFn = unsafe extern "C" fn() -> i32;
type NvmlShutdownFn = unsafe extern "C" fn() -> i32;
type NvmlGetCountFn = unsafe extern "C" fn(*mut u32) -> i32;
type NvmlGetHandleFn = unsafe extern "C" fn(u32, *mut *mut c_void) -> i32;
type NvmlGetNameFn = unsafe extern "C" fn(*mut c_void, *mut c_char, u32) -> i32;
type NvmlGetNumFansFn = unsafe extern "C" fn(*mut c_void, *mut u32) -> i32;
type NvmlGetFanSpeedV2Fn = unsafe extern "C" fn(*mut c_void, u32, *mut u32) -> i32;
type NvmlSetFanSpeedV2Fn = unsafe extern "C" fn(*mut c_void, u32, u32) -> i32;
type NvmlSetDefaultFanSpeedV2Fn = unsafe extern "C" fn(*mut c_void, u32) -> i32;
type NvmlGetTempFn = unsafe extern "C" fn(*mut c_void, u32, *mut u32) -> i32;

struct NvmlApi {
    module: isize,
    initialized: bool,
    shutdown: Option<NvmlShutdownFn>,
    get_count: Option<NvmlGetCountFn>,
    get_handle: Option<NvmlGetHandleFn>,
    get_name: Option<NvmlGetNameFn>,
    get_num_fans: Option<NvmlGetNumFansFn>,
    get_fan_speed_v2: Option<NvmlGetFanSpeedV2Fn>,
    set_fan_speed_v2: Option<NvmlSetFanSpeedV2Fn>,
    set_default_fan_speed_v2: Option<NvmlSetDefaultFanSpeedV2Fn>,
    get_temp: Option<NvmlGetTempFn>,
    controls: HashMap<String, (isize, u32)>,
}

impl Default for NvmlApi {
    fn default() -> Self {
        Self {
            module: 0,
            initialized: false,
            shutdown: None,
            get_count: None,
            get_handle: None,
            get_name: None,
            get_num_fans: None,
            get_fan_speed_v2: None,
            set_fan_speed_v2: None,
            set_default_fan_speed_v2: None,
            get_temp: None,
            controls: HashMap::new(),
        }
    }
}

pub struct FanService {
    nvml: Mutex<NvmlApi>,
    init_done: AtomicBool,
    max_observed_rpm: Mutex<HashMap<String, f64>>,
}

impl Default for FanService {
    fn default() -> Self {
        Self {
            nvml: Mutex::new(NvmlApi::default()),
            init_done: AtomicBool::new(false),
            max_observed_rpm: Mutex::new(HashMap::new()),
        }
    }
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct PnPEntity {
    Name: Option<String>,
    DeviceID: Option<String>,
    HardwareID: Option<Vec<String>>,
    Status: Option<String>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct Win32Fan {
    DesiredSpeed: Option<u64>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct ThermalZonePerf {
    Name: Option<String>,
    Temperature: Option<f64>,
    HighPrecisionTemperature: Option<f64>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct AcpiThermalZone {
    CurrentTemperature: Option<f64>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct ExternalSensor {
    Identifier: Option<String>,
    Name: Option<String>,
    Value: Option<f64>,
    SensorType: Option<String>,
}

impl FanService {
    fn ensure_init(&self) {
        if self.init_done.swap(true, Ordering::SeqCst) {
            return;
        }
        let sys_dir = std::env::var_os("SystemRoot")
            .map(|r| PathBuf::from(r).join("System32").join("nvml.dll"));
        let prog_dir = std::env::var_os("ProgramFiles")
            .map(|r| PathBuf::from(r).join("NVIDIA Corporation").join("NVSMI").join("nvml.dll"));

        let candidate = [sys_dir, prog_dir]
            .into_iter()
            .flatten()
            .find(|p| p.is_file());
        let Some(path) = candidate else {
            return;
        };

        let mut wide: Vec<u16> = path.as_os_str().to_string_lossy().encode_utf16().collect();
        wide.push(0);
        unsafe {
            let Ok(hmod) = LoadLibraryW(PCWSTR(wide.as_ptr())) else {
                return;
            };
            if hmod.is_invalid() {
                return;
            }
            let get_fn = |name: &str| -> Option<usize> {
                let mut c = name.as_bytes().to_vec();
                c.push(0);
                GetProcAddress(hmod, PCSTR(c.as_ptr())).map(|f| f as usize)
            };

            let init_fn: Option<NvmlInitFn> = get_fn("nvmlInit_v2")
                .or_else(|| get_fn("nvmlInit"))
                .map(|p| std::mem::transmute(p));

            if let Ok(mut api) = self.nvml.lock() {
                api.module = hmod.0 as isize;
                api.shutdown = get_fn("nvmlShutdown").map(|p| std::mem::transmute(p));
                api.get_count = get_fn("nvmlDeviceGetCount_v2").map(|p| std::mem::transmute(p));
                api.get_handle = get_fn("nvmlDeviceGetHandleByIndex_v2").map(|p| std::mem::transmute(p));
                api.get_name = get_fn("nvmlDeviceGetName").map(|p| std::mem::transmute(p));
                api.get_num_fans = get_fn("nvmlDeviceGetNumFans").map(|p| std::mem::transmute(p));
                api.get_fan_speed_v2 = get_fn("nvmlDeviceGetFanSpeed_v2").map(|p| std::mem::transmute(p));
                api.set_fan_speed_v2 = get_fn("nvmlDeviceSetFanSpeed_v2").map(|p| std::mem::transmute(p));
                api.set_default_fan_speed_v2 = get_fn("nvmlDeviceSetDefaultFanSpeed_v2").map(|p| std::mem::transmute(p));
                api.get_temp = get_fn("nvmlDeviceGetTemperature").map(|p| std::mem::transmute(p));
                if let Some(init) = init_fn {
                    api.initialized = init() == 0;
                }
            }
        }
    }

    pub fn read_snapshot(&self) -> FanSnapshot {
        self.ensure_init();
        let is_admin = elevation::is_administrator();
        let mut snap = FanSnapshot {
            is_administrator: is_admin,
            ..Default::default()
        };

        self.read_nvml(&mut snap, is_admin);

        let before_ext = snap.fans.len();
        self.read_external_wmi_bridge(&mut snap, r"ROOT\LibreHardwareMonitor");
        self.read_external_wmi_bridge(&mut snap, r"ROOT\OpenHardwareMonitor");
        let has_external_fans = snap.fans.len() > before_ext;

        read_thermal_perf_counters(&mut snap);
        if snap.temperatures.is_empty() {
            read_acpi_thermal_zones(&mut snap);
        }

        if !has_external_fans {
            read_physical_system_fans(&mut snap);
        }

        snap.has_hardware_rpm_sensors = snap
            .fans
            .iter()
            .any(|f| f.rpm.is_some() || f.speed_percent.is_some());
        snap.has_controllable_fans = snap.fans.iter().any(|f| f.can_control_speed);

        snap.telemetry_note = if snap.fans.is_empty() {
            loc::t(
                "No active cooling fans exposed in ACPI/drivers (device may be fanless or firmware EC is closed).",
                "Tidak ada kipas aktif terdeteksi di ACPI/driver (perangkat mungkin fanless atau EC tertutup).",
            )
            .to_owned()
        } else if snap.has_controllable_fans {
            loc::t(
                &format!(
                    "Detected {} physical fan(s) with official PWM speed control enabled.",
                    snap.fans.len()
                ),
                &format!(
                    "Terdeteksi {} kipas fisik dengan kontrol kecepatan PWM resmi aktif.",
                    snap.fans.len()
                ),
            )
            .to_owned()
        } else if loc::is_id() {
            format!(
                "Terdeteksi {} kipas fisik (dikontrol otomatis oleh Firmware BIOS/EC). Windows tidak menyediakan API untuk memaksa RPM langsung pada EC laptop terkunci tanpa driver vendor — gunakan tombol level Beban Uji (Sedang / Kencang / Ramp) pada kartu kipas untuk memicu dan menguji perubahan kecepatan putarannya secara aman.",
                snap.fans.len()
            )
        } else {
            format!(
                "Detected {} physical fan(s) managed automatically by BIOS/EC firmware. Windows does not provide an API to force manual RPM on locked laptop ECs without vendor drivers — use the safe load-level buttons (Medium / High / Ramp) on the fan card to trigger and verify fan spin-up.",
                snap.fans.len()
            )
        };

        snap
    }

    fn read_nvml(&self, snap: &mut FanSnapshot, is_admin: bool) {
        let Ok(mut api) = self.nvml.lock() else {
            return;
        };
        if !api.initialized {
            return;
        }
        api.controls.clear();

        let (Some(get_count), Some(get_handle)) = (api.get_count, api.get_handle) else {
            return;
        };
        unsafe {
            let mut count = 0u32;
            if get_count(&mut count) != 0 || count == 0 {
                return;
            }
            for d in 0..count {
                let mut dev = std::ptr::null_mut();
                if get_handle(d, &mut dev) != 0 || dev.is_null() {
                    continue;
                }
                let mut gpu_name = format!("NVIDIA GPU #{}", d + 1);
                if let Some(get_name) = api.get_name {
                    let mut buf = [0 as c_char; 96];
                    if get_name(dev, buf.as_mut_ptr(), buf.len() as u32) == 0 {
                        if let Ok(s) = CStr::from_ptr(buf.as_ptr()).to_str() {
                            let trimmed = s.trim();
                            if !trimmed.is_empty() {
                                gpu_name = trimmed.to_owned();
                            }
                        }
                    }
                }
                if let Some(get_temp) = api.get_temp {
                    let mut tc = 0u32;
                    if get_temp(dev, 0, &mut tc) == 0 && (1..130).contains(&tc) {
                        snap.temperatures.push(ThermalReading {
                            name: "GPU Core".into(),
                            source: gpu_name.clone(),
                            temperature_c: tc as f64,
                        });
                    }
                }
                if let Some(get_num_fans) = api.get_num_fans {
                    let mut num_fans = 0u32;
                    if get_num_fans(dev, &mut num_fans) == 0 && num_fans > 0 {
                        for f in 0..num_fans {
                            let pct = api.get_fan_speed_v2.and_then(|gs| {
                                let mut sp = 0u32;
                                (gs(dev, f, &mut sp) == 0).then_some(sp.min(100) as f64)
                            });
                            let id = format!("NVML_{d}_FAN_{f}");
                            let can_ctrl = api.set_fan_speed_v2.is_some() && is_admin;
                            if can_ctrl {
                                api.controls.insert(id.clone(), (dev as isize, f));
                            }
                            let status_text = match pct {
                                Some(p) if p > 0.0 => {
                                    if loc::is_id() {
                                        format!("Berputar ({p:.0}%)")
                                    } else {
                                        format!("Spinning ({p:.0}%)")
                                    }
                                }
                                Some(_) => "Zero-RPM Mode (0%)".into(),
                                None => loc::t("GPU Sensor Active", "Sensor GPU Aktif").into(),
                            };
                            snap.fans.push(FanInfo {
                                id,
                                name: format!("{gpu_name} Fan #{}", f + 1),
                                hardware_source: "NVIDIA Official Driver (NVML)".into(),
                                category: "GPU".into(),
                                rpm: None,
                                speed_percent: pct,
                                max_observed_rpm: None,
                                can_control_speed: can_ctrl,
                                is_active: pct.unwrap_or(0.0) > 0.0,
                                status_text,
                            });
                        }
                    }
                }
            }
        }
    }

    fn read_external_wmi_bridge(&self, snap: &mut FanSnapshot, namespace: &str) {
        let Ok(wmi) = WMIConnection::with_namespace_path(namespace) else {
            return;
        };
        let Ok(rows) = wmi.raw_query::<ExternalSensor>(
            "SELECT Identifier, Name, Value, SensorType FROM Sensor WHERE SensorType='Fan' OR SensorType='Temperature'",
        ) else {
            return;
        };
        for obj in rows {
            let Some(val) = obj.Value else {
                continue;
            };
            let stype = obj.SensorType.unwrap_or_default();
            let name = obj.Name.unwrap_or_else(|| "Sensor".into());
            let id = obj.Identifier.unwrap_or_else(|| name.clone());
            if stype == "Fan" {
                let max_rpm = if let Ok(mut m) = self.max_observed_rpm.lock() {
                    let e = m.entry(id.clone()).or_insert(val);
                    if val > *e {
                        *e = val;
                    }
                    Some(*e)
                } else {
                    None
                };
                snap.fans.push(FanInfo {
                    id,
                    name,
                    hardware_source: "Hardware Monitor WMI Bridge".into(),
                    category: "System".into(),
                    rpm: Some(val.round()),
                    speed_percent: Some(((val / 4500.0) * 100.0).clamp(0.0, 100.0)),
                    max_observed_rpm: max_rpm,
                    can_control_speed: false,
                    is_active: val > 0.0,
                    status_text: if val > 0.0 {
                        if loc::is_id() {
                            format!("Berputar ({val:.0} RPM)")
                        } else {
                            format!("Spinning ({val:.0} RPM)")
                        }
                    } else {
                        "0 RPM (Idle)".into()
                    },
                });
            } else if stype == "Temperature" && val > 5.0 && val < 125.0 && snap.temperatures.len() < 8 {
                snap.temperatures.push(ThermalReading {
                    name,
                    source: "Hardware Monitor".into(),
                    temperature_c: (val * 10.0).round() / 10.0,
                });
            }
        }
    }

    pub fn try_set_fan_speed(&self, fan_id: &str, percent: f32) -> bool {
        let Ok(api) = self.nvml.lock() else {
            return false;
        };
        let (Some(set_fn), Some(&(dev, idx))) = (api.set_fan_speed_v2, api.controls.get(fan_id))
        else {
            return false;
        };
        unsafe { set_fn(dev as *mut c_void, idx, percent.round().clamp(0.0, 100.0) as u32) == 0 }
    }

    pub fn try_reset_fan_to_auto(&self, fan_id: &str) -> bool {
        let Ok(api) = self.nvml.lock() else {
            return false;
        };
        let (Some(reset_fn), Some(&(dev, idx))) =
            (api.set_default_fan_speed_v2, api.controls.get(fan_id))
        else {
            return false;
        };
        unsafe { reset_fn(dev as *mut c_void, idx) == 0 }
    }

    pub fn reset_all_to_auto(&self) {
        let Ok(api) = self.nvml.lock() else {
            return;
        };
        let Some(reset_fn) = api.set_default_fan_speed_v2 else {
            return;
        };
        unsafe {
            for &(dev, idx) in api.controls.values() {
                let _ = reset_fn(dev as *mut c_void, idx);
            }
        }
    }

    pub fn set_windows_cooling_policy(active: bool) {
        let val = if active { "1" } else { "0" };
        for args in [
            ["/setacvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "SYSCOOLPOL", val].as_slice(),
            ["/setdcvalueindex", "SCHEME_CURRENT", "SUB_PROCESSOR", "SYSCOOLPOL", val].as_slice(),
            ["/setactive", "SCHEME_CURRENT"].as_slice(),
        ] {
            let _ = Command::new("powercfg")
                .args(args)
                .creation_flags(CREATE_NO_WINDOW)
                .output();
        }
    }
}

impl Drop for FanService {
    fn drop(&mut self) {
        self.reset_all_to_auto();
        if let Ok(mut api) = self.nvml.lock() {
            if api.initialized {
                if let Some(sd) = api.shutdown {
                    unsafe {
                        let _ = sd();
                    }
                }
                api.initialized = false;
            }
            if api.module != 0 {
                unsafe {
                    let _ = FreeLibrary(HMODULE(api.module as *mut _));
                }
                api.module = 0;
            }
        }
    }
}

fn read_physical_system_fans(snap: &mut FanSnapshot) {
    let mut ipf_fans: Vec<(String, String, String)> = Vec::new();
    let mut acpi_fans: Vec<(String, String, String)> = Vec::new();
    let mut win32_trip_count = 0usize;
    let mut win32_desired_rpm: Option<f64> = None;

    if let Ok(wmi) = WMIConnection::new() {
            if let Ok(rows) = wmi.raw_query::<PnPEntity>(
                "SELECT Name, DeviceID, HardwareID, Status FROM Win32_PnPEntity WHERE Status='OK'",
            ) {
                for r in rows {
                    let name = r.Name.unwrap_or_default().trim().to_owned();
                    let dev_id = r.DeviceID.unwrap_or_default().trim().to_owned();
                    let status = r.Status.unwrap_or_else(|| "OK".into());
                    let hw_joined = r.HardwareID.unwrap_or_default().join(" ").to_ascii_uppercase();
                    let is_ipf = hw_joined.contains("INTC1048")
                        || hw_joined.contains("INTC1063")
                        || hw_joined.contains("INTC10A2")
                        || hw_joined.contains("INT3404")
                        || name.to_ascii_lowercase().contains("fan participant");
                    if is_ipf {
                        ipf_fans.push((dev_id, name, status));
                    } else if hw_joined.contains("PNP0C0B") {
                        acpi_fans.push((dev_id, name, status));
                    }
                }
            }

            if let Ok(rows) = wmi.raw_query::<Win32Fan>("SELECT DesiredSpeed FROM Win32_Fan") {
                for r in rows {
                    win32_trip_count += 1;
                    if let Some(ds) = r.DesiredSpeed {
                        if ds > 0 && win32_desired_rpm.is_none() {
                            win32_desired_rpm = Some(ds as f64);
                        }
                    }
                }
            }
    }

    if !ipf_fans.is_empty() {
        let total = ipf_fans.len();
        for (i, (dev_id, name, status)) in ipf_fans.into_iter().enumerate() {
            let tag = dev_id.rsplit('\\').next().unwrap_or("FAN").to_owned();
            let trip_note = if win32_trip_count > 1 {
                if loc::is_id() {
                    format!(" • {win32_trip_count} tingkat kecepatan ACPI")
                } else {
                    format!(" • {win32_trip_count} ACPI speed stages")
                }
            } else {
                String::new()
            };
            let fan_name = if total == 1 {
                if loc::is_id() {
                    format!("Kipas Sistem / CPU ({tag})")
                } else {
                    format!("System / CPU Fan ({tag})")
                }
            } else if loc::is_id() {
                format!("Kipas #{} ({tag})", i + 1)
            } else {
                format!("Fan #{} ({tag})", i + 1)
            };
            let status_text = match win32_desired_rpm {
                Some(rpm) => {
                    if loc::is_id() {
                        format!("Aktif ({rpm:.0} RPM)")
                    } else {
                        format!("Active ({rpm:.0} RPM)")
                    }
                }
                None => loc::t(
                    "Active — Speed managed automatically by EC Firmware",
                    "Aktif — Kecepatan dikontrol otomatis oleh Firmware EC",
                )
                .into(),
            };
            snap.fans.push(FanInfo {
                id: dev_id,
                name: fan_name,
                hardware_source: format!("{name} (BIOS/EC){trip_note}"),
                category: if i == 0 {
                    loc::t("CPU / Primary", "CPU / Utama")
                } else {
                    loc::t("GPU / Secondary", "GPU / Tambahan")
                }
                .into(),
                rpm: win32_desired_rpm,
                speed_percent: None,
                max_observed_rpm: None,
                can_control_speed: false,
                is_active: status.eq_ignore_ascii_case("OK"),
                status_text,
            });
        }
        return;
    }

    if !acpi_fans.is_empty() {
        let all_generic =
            acpi_fans.len() > 1 && acpi_fans.iter().all(|(_, n, _)| n.eq_ignore_ascii_case("ACPI Fan"));
        if all_generic {
            let count = acpi_fans.len();
            snap.fans.push(FanInfo {
                id: acpi_fans[0].0.clone(),
                name: loc::t("System / CPU Fan (ACPI)", "Kipas Sistem / CPU (ACPI)").into(),
                hardware_source: if loc::is_id() {
                    format!("ACPI Fan Controller ({count} tingkat kecepatan ACPI)")
                } else {
                    format!("ACPI Fan Controller ({count} ACPI speed stages)")
                },
                category: loc::t("CPU / Primary", "CPU / Utama").into(),
                rpm: win32_desired_rpm,
                speed_percent: None,
                max_observed_rpm: None,
                can_control_speed: false,
                is_active: true,
                status_text: loc::t(
                    "Active — Speed managed automatically by BIOS/EC",
                    "Aktif — Kecepatan dikontrol otomatis oleh Firmware BIOS/EC",
                )
                .into(),
            });
        } else {
            let total = acpi_fans.len();
            for (i, (dev_id, name, status)) in acpi_fans.into_iter().enumerate() {
                snap.fans.push(FanInfo {
                    id: dev_id.clone(),
                    name: if total == 1 {
                        loc::t("System / CPU Fan (ACPI)", "Kipas Sistem / CPU (ACPI)").into()
                    } else {
                        format!("{name} #{}", i + 1)
                    },
                    hardware_source: format!("ACPI Controller ({dev_id})"),
                    category: if i == 0 {
                        loc::t("CPU / Primary", "CPU / Utama")
                    } else {
                        "System"
                    }
                    .into(),
                    rpm: win32_desired_rpm,
                    speed_percent: None,
                    max_observed_rpm: None,
                    can_control_speed: false,
                    is_active: status.eq_ignore_ascii_case("OK"),
                    status_text: loc::t("Active — BIOS/EC Auto Control", "Aktif — Kontrol Otomatis BIOS/EC").into(),
                });
            }
        }
        return;
    }

    if win32_trip_count > 0 {
        snap.fans.push(FanInfo {
            id: "ACPI_COOLING_PRIMARY".into(),
            name: loc::t("System / CPU Fan", "Kipas Sistem / CPU").into(),
            hardware_source: if loc::is_id() {
                format!("Windows ACPI Cooling ({win32_trip_count} level aktif)")
            } else {
                format!("Windows ACPI Cooling ({win32_trip_count} active levels)")
            },
            category: loc::t("CPU / Primary", "CPU / Utama").into(),
            rpm: win32_desired_rpm,
            speed_percent: None,
            max_observed_rpm: None,
            can_control_speed: false,
            is_active: true,
            status_text: match win32_desired_rpm {
                Some(rpm) => format!("Active ({rpm:.0} RPM)"),
                None => loc::t("Active — EC Auto Control", "Aktif — Kontrol Otomatis EC").into(),
            },
        });
    }
}

pub fn read_max_temp_c() -> f64 {
    let mut snap = FanSnapshot::default();
    read_thermal_perf_counters(&mut snap);
    if snap.temperatures.is_empty() {
        read_acpi_thermal_zones(&mut snap);
    }
    snap.temperatures
        .into_iter()
        .map(|t| t.temperature_c)
        .fold(0.0f64, f64::max)
}

fn read_thermal_perf_counters(snap: &mut FanSnapshot) {
    let Ok(wmi) = WMIConnection::new() else {
        return;
    };
    let Ok(rows) = wmi.raw_query::<ThermalZonePerf>(
        "SELECT Name, Temperature, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation",
    ) else {
        return;
    };
    for (idx, obj) in rows.into_iter().enumerate() {
        let raw_name = obj
            .Name
            .as_deref()
            .map(str::trim)
            .filter(|s| !s.is_empty())
            .unwrap_or("Thermal Zone")
            .to_owned();
        let celsius = if let Some(hp) = obj.HighPrecisionTemperature.filter(|&v| v > 2732.0) {
            (hp / 10.0) - 273.15
        } else if let Some(k) = obj.Temperature.filter(|&v| v > 273.0) {
            k - 273.15
        } else {
            0.0
        };
        if (5.0..120.0).contains(&celsius) {
            let friendly = if raw_name.to_ascii_uppercase().contains("TZ00") {
                format!("System Thermal Zone #{} ({raw_name})", idx + 1)
            } else {
                raw_name
            };
            snap.temperatures.push(ThermalReading {
                name: friendly,
                source: "Windows ACPI Thermal Counter".into(),
                temperature_c: (celsius * 10.0).round() / 10.0,
            });
        }
    }
}

fn read_acpi_thermal_zones(snap: &mut FanSnapshot) {
    let Ok(wmi) = WMIConnection::with_namespace_path(r"ROOT\WMI") else {
        return;
    };
    let Ok(rows) =
        wmi.raw_query::<AcpiThermalZone>("SELECT CurrentTemperature FROM MSAcpi_ThermalZoneTemperature")
    else {
        return;
    };
    for (idx, obj) in rows.into_iter().enumerate() {
        if let Some(tk) = obj.CurrentTemperature.filter(|&v| v > 2732.0) {
            let celsius = (tk / 10.0) - 273.15;
            if (5.0..120.0).contains(&celsius) {
                snap.temperatures.push(ThermalReading {
                    name: format!("ACPI Thermal Zone #{}", idx + 1),
                    source: "Windows ACPI WMI".into(),
                    temperature_c: (celsius * 10.0).round() / 10.0,
                });
            }
        }
    }
}

pub struct ThermalTestProgress {
    pub run_id: u64,
    pub sec: u32,
    pub total_sec: u32,
    pub intensity: f64,
    pub max_temp: f64,
    pub is_ramp: bool,
    pub finished: bool,
    pub thermal_cutoff: bool,
}

pub fn spawn_thermal_spin_up(
    run_id: u64,
    duration_sec: u32,
    intensity: f64,
    cancel: Arc<AtomicBool>,
    run_guard: Arc<AtomicU64>,
    tx: std::sync::mpsc::Sender<ThermalTestProgress>,
) {
    let duration_sec = duration_sec.clamp(5, 30);
    let intensity = intensity.clamp(0.25, 1.0);
    let cores = std::thread::available_parallelism()
        .map(|n| n.get())
        .unwrap_or(2);
    let threads = ((cores as f64 * intensity).round() as usize).max(1);

    std::thread::spawn(move || {
        FanService::set_windows_cooling_policy(true);
        let worker_stop = Arc::new(AtomicBool::new(false));
        let mut handles = Vec::with_capacity(threads);
        for _ in 0..threads {
            let ws = Arc::clone(&worker_stop);
            let c = Arc::clone(&cancel);
            let rg = Arc::clone(&run_guard);
            handles.push(std::thread::spawn(move || {
                let mut acc = 1.0001f64;
                while !ws.load(Ordering::Relaxed)
                    && !c.load(Ordering::Relaxed)
                    && rg.load(Ordering::Relaxed) == run_id
                {
                    for _ in 0..45_000 {
                        acc = (acc * acc + 1.234_567).sqrt() % 10_000.0 + 1.0;
                    }
                    if intensity < 0.85 {
                        std::thread::sleep(Duration::from_millis(3));
                    }
                }
                std::hint::black_box(acc);
            }));
        }

        let mut cutoff = false;
        for sec in 1..=duration_sec {
            std::thread::sleep(Duration::from_secs(1));
            if cancel.load(Ordering::Relaxed) || run_guard.load(Ordering::Relaxed) != run_id {
                break;
            }
            let max_temp = read_max_temp_c();
            let _ = tx.send(ThermalTestProgress {
                run_id,
                sec,
                total_sec: duration_sec,
                intensity,
                max_temp,
                is_ramp: false,
                finished: false,
                thermal_cutoff: false,
            });
            if max_temp >= 86.0 {
                cutoff = true;
                break;
            }
        }

        worker_stop.store(true, Ordering::SeqCst);
        for h in handles {
            let _ = h.join();
        }
        if !cancel.load(Ordering::Relaxed) && run_guard.load(Ordering::Relaxed) == run_id {
            let _ = tx.send(ThermalTestProgress {
                run_id,
                sec: duration_sec,
                total_sec: duration_sec,
                intensity,
                max_temp: read_max_temp_c(),
                is_ramp: false,
                finished: true,
                thermal_cutoff: cutoff,
            });
        }
    });
}

/// Smooth gradual PWM duty-cycle ramp (e.g. 20% -> 100% over 20s) with 86°C thermal safety cutoff.
pub fn spawn_thermal_ramp(
    run_id: u64,
    duration_sec: u32,
    start_intensity: f64,
    end_intensity: f64,
    cancel: Arc<AtomicBool>,
    run_guard: Arc<AtomicU64>,
    tx: std::sync::mpsc::Sender<ThermalTestProgress>,
) {
    let duration_sec = duration_sec.clamp(6, 30);
    let start_i = start_intensity.clamp(0.15, 1.0);
    let end_i = end_intensity.clamp(start_i, 1.0);
    let threads = std::thread::available_parallelism()
        .map(|n| n.get())
        .unwrap_or(2)
        .max(1);

    std::thread::spawn(move || {
        FanService::set_windows_cooling_policy(true);
        let duty_bits = Arc::new(AtomicU64::new(start_i.to_bits()));
        let worker_stop = Arc::new(AtomicBool::new(false));
        let window = Duration::from_millis(20); // 20 ms PWM duty window

        let mut handles = Vec::with_capacity(threads);
        for _ in 0..threads {
            let ws = Arc::clone(&worker_stop);
            let c = Arc::clone(&cancel);
            let rg = Arc::clone(&run_guard);
            let db = Arc::clone(&duty_bits);
            handles.push(std::thread::spawn(move || {
                let mut acc = 1.0001f64;
                while !ws.load(Ordering::Relaxed)
                    && !c.load(Ordering::Relaxed)
                    && rg.load(Ordering::Relaxed) == run_id
                {
                    let duty = f64::from_bits(db.load(Ordering::Relaxed)).clamp(0.15, 1.0);
                    if duty >= 0.98 {
                        for _ in 0..45_000 {
                            acc = (acc * acc + 1.234_567).sqrt() % 10_000.0 + 1.0;
                        }
                        continue;
                    }
                    let t0 = Instant::now();
                    let busy = Duration::from_secs_f64(window.as_secs_f64() * duty);
                    while t0.elapsed() < busy
                        && !ws.load(Ordering::Relaxed)
                        && !c.load(Ordering::Relaxed)
                        && rg.load(Ordering::Relaxed) == run_id
                    {
                        for _ in 0..6_000 {
                            acc = (acc * acc + 1.234_567).sqrt() % 10_000.0 + 1.0;
                        }
                    }
                    let elapsed = t0.elapsed();
                    if elapsed < window {
                        std::thread::sleep(window - elapsed);
                    }
                }
                std::hint::black_box(acc);
            }));
        }

        let _ = tx.send(ThermalTestProgress {
            run_id,
            sec: 0,
            total_sec: duration_sec,
            intensity: start_i,
            max_temp: 0.0,
            is_ramp: true,
            finished: false,
            thermal_cutoff: false,
        });

        let mut cutoff = false;
        for sec in 1..=duration_sec {
            let progress = if duration_sec <= 1 {
                1.0
            } else {
                (sec - 1) as f64 / (duration_sec - 1) as f64
            };
            let intensity = start_i + (end_i - start_i) * progress;
            duty_bits.store(intensity.to_bits(), Ordering::Relaxed);

            std::thread::sleep(Duration::from_secs(1));
            if cancel.load(Ordering::Relaxed) || run_guard.load(Ordering::Relaxed) != run_id {
                break;
            }
            let max_temp = read_max_temp_c();
            let _ = tx.send(ThermalTestProgress {
                run_id,
                sec,
                total_sec: duration_sec,
                intensity,
                max_temp,
                is_ramp: true,
                finished: false,
                thermal_cutoff: false,
            });
            if max_temp >= 86.0 {
                cutoff = true;
                break;
            }
        }

        worker_stop.store(true, Ordering::SeqCst);
        for h in handles {
            let _ = h.join();
        }
        if !cancel.load(Ordering::Relaxed) && run_guard.load(Ordering::Relaxed) == run_id {
            let _ = tx.send(ThermalTestProgress {
                run_id,
                sec: duration_sec,
                total_sec: duration_sec,
                intensity: end_i,
                max_temp: read_max_temp_c(),
                is_ramp: true,
                finished: true,
                thermal_cutoff: cutoff,
            });
        }
    });
}

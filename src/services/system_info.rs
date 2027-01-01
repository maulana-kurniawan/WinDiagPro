use crate::models::SystemOverviewInfo;
use crate::services::elevation;
use serde::Deserialize;
use windows::core::w;
use windows::Win32::System::Registry::{
    RegCloseKey, RegOpenKeyExW, RegQueryValueExW, HKEY, HKEY_LOCAL_MACHINE, KEY_READ,
    REG_VALUE_TYPE,
};
use windows::Win32::System::SystemInformation::{GlobalMemoryStatusEx, MEMORYSTATUSEX};
use wmi::WMIConnection;

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct Win32ComputerSystem {
    Manufacturer: Option<String>,
    Model: Option<String>,
    TotalPhysicalMemory: Option<u64>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct Win32Processor {
    Name: Option<String>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct Win32VideoController {
    Name: Option<String>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct Win32OperatingSystem {
    Caption: Option<String>,
    BuildNumber: Option<String>,
}

pub fn get_overview() -> SystemOverviewInfo {
    let mut info = SystemOverviewInfo::default();
    info.is_administrator = elevation::is_administrator();

    // Fast native RAM lookup
    unsafe {
        let mut mem = MEMORYSTATUSEX {
            dwLength: std::mem::size_of::<MEMORYSTATUSEX>() as u32,
            ..Default::default()
        };
        if GlobalMemoryStatusEx(&mut mem).is_ok() && mem.ullTotalPhys > 0 {
            let gb = mem.ullTotalPhys as f64 / (1024.0 * 1024.0 * 1024.0);
            info.ram_summary = format!("{gb:.1} GB RAM");
        }
    }

    // Fast Registry fallbacks (zero latency)
    if let Some(cpu) = read_hklm_string(
        w!(r"HARDWARE\DESCRIPTION\System\CentralProcessor\0"),
        w!("ProcessorNameString"),
    ) {
        info.cpu_name = cpu;
    }
    if let Some(mfg) = read_hklm_string(
        w!(r"HARDWARE\DESCRIPTION\System\BIOS"),
        w!("SystemManufacturer"),
    ) {
        info.manufacturer = mfg;
    }
    if let Some(model) = read_hklm_string(
        w!(r"HARDWARE\DESCRIPTION\System\BIOS"),
        w!("SystemProductName"),
    ) {
        info.model = model;
    }
    if let Some(prod) = read_hklm_string(
        w!(r"SOFTWARE\Microsoft\Windows NT\CurrentVersion"),
        w!("ProductName"),
    ) {
        let build = read_hklm_string(
            w!(r"SOFTWARE\Microsoft\Windows NT\CurrentVersion"),
            w!("CurrentBuildNumber"),
        )
        .unwrap_or_default();
        let build_num: u32 = build.parse().unwrap_or(0);
        let caption = if build_num >= 22000 && prod.contains("Windows 10") {
            prod.replace("Windows 10", "Windows 11")
        } else {
            prod
        };
        info.os_version = if build.is_empty() {
            caption
        } else {
            format!("{caption} (Build {build})")
        };
    }

    // Enrich via native COM WMI (zero PowerShell spawn)
    if let Ok(wmi) = WMIConnection::new() {
            if let Ok(rows) = wmi.raw_query::<Win32ComputerSystem>(
                "SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem",
            ) {
                if let Some(cs) = rows.first() {
                    if let Some(m) = cs.Manufacturer.as_deref().map(str::trim).filter(|s| !s.is_empty()) {
                        info.manufacturer = m.to_owned();
                    }
                    if let Some(md) = cs.Model.as_deref().map(str::trim).filter(|s| !s.is_empty()) {
                        info.model = md.to_owned();
                    }
                    if let Some(bytes) = cs.TotalPhysicalMemory {
                        if bytes > 0 {
                            let gb = bytes as f64 / (1024.0 * 1024.0 * 1024.0);
                            info.ram_summary = format!("{gb:.1} GB RAM");
                        }
                    }
                }
            }

            if let Ok(rows) = wmi.raw_query::<Win32Processor>("SELECT Name FROM Win32_Processor") {
                if let Some(p) = rows.first() {
                    if let Some(n) = p.Name.as_deref().map(str::trim).filter(|s| !s.is_empty()) {
                        info.cpu_name = n.to_owned();
                    }
                }
            }

            if let Ok(rows) = wmi.raw_query::<Win32VideoController>("SELECT Name FROM Win32_VideoController") {
                let gpus: Vec<String> = rows
                    .into_iter()
                    .filter_map(|g| g.Name.map(|s| s.trim().to_owned()))
                    .filter(|s| !s.is_empty())
                    .take(2)
                    .collect();
                if !gpus.is_empty() {
                    info.gpu_name = gpus.join(" • ");
                }
            }

            if let Ok(rows) = wmi.raw_query::<Win32OperatingSystem>(
                "SELECT Caption, BuildNumber FROM Win32_OperatingSystem",
            ) {
                if let Some(os) = rows.first() {
                    if let Some(cap) = os.Caption.as_deref().map(str::trim).filter(|s| !s.is_empty()) {
                        let b = os.BuildNumber.as_deref().map(str::trim).unwrap_or("");
                        info.os_version = if b.is_empty() {
                            cap.to_owned()
                        } else {
                            format!("{cap} (Build {b})")
                        };
                    }
                }
            }
    }

    info
}

fn read_hklm_string(
    subkey: windows::core::PCWSTR,
    value_name: windows::core::PCWSTR,
) -> Option<String> {
    unsafe {
        let mut hkey = HKEY::default();
        if RegOpenKeyExW(HKEY_LOCAL_MACHINE, subkey, Some(0), KEY_READ, &mut hkey).is_err() {
            return None;
        }
        let mut buf = vec![0u16; 256];
        let mut size = (buf.len() * 2) as u32;
        let mut kind = REG_VALUE_TYPE::default();
        let res = RegQueryValueExW(
            hkey,
            value_name,
            None,
            Some(&mut kind),
            Some(buf.as_mut_ptr() as *mut u8),
            Some(&mut size),
        );
        let _ = RegCloseKey(hkey);
        if res.is_err() || size < 2 {
            return None;
        }
        let chars = (size as usize) / 2;
        let s = String::from_utf16_lossy(&buf[..chars])
            .trim_end_matches('\0')
            .trim()
            .to_owned();
        if s.is_empty() { None } else { Some(s) }
    }
}

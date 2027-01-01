use crate::models::{
    SmartAttributeInfo, StorageDriveInfo, StorageMediaKind, StoragePartitionInfo,
};
use serde::Deserialize;
use std::collections::HashMap;
use std::fs::{self, File};
use std::io::{Read, Write};
use std::path::PathBuf;
use std::sync::atomic::{AtomicBool, Ordering};
use std::time::Instant;
use windows::core::PCWSTR;
use windows::Win32::Foundation::GENERIC_READ;
use windows::Win32::Storage::FileSystem::{
    CreateFileW, GetDiskFreeSpaceExW, GetVolumeInformationW, FILE_SHARE_READ, FILE_SHARE_WRITE,
    OPEN_EXISTING,
};
use windows::Win32::System::IO::DeviceIoControl;
use windows::Win32::System::Ioctl::IOCTL_STORAGE_QUERY_PROPERTY;
use wmi::WMIConnection;

const GENERIC_WRITE: u32 = 0x4000_0000;

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct MsftPhysicalDisk {
    DeviceId: Option<String>,
    FriendlyName: Option<String>,
    Model: Option<String>,
    SerialNumber: Option<String>,
    FirmwareVersion: Option<String>,
    MediaType: Option<u32>,
    BusType: Option<u32>,
    HealthStatus: Option<u32>,
    OperationalStatus: Option<Vec<u16>>,
    Size: Option<u64>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct MsftPartition {
    DiskNumber: Option<u32>,
    DriveLetter: Option<String>,
    Size: Option<u64>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct MsftReliability {
    DeviceId: Option<String>,
    Temperature: Option<i32>,
    Wear: Option<i32>,
    PowerOnHours: Option<i64>,
    ReadErrorsTotal: Option<i64>,
    WriteErrorsTotal: Option<i64>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct Win32DiskDrive {
    Index: Option<i32>,
    Model: Option<String>,
    SerialNumber: Option<String>,
    InterfaceType: Option<String>,
    Size: Option<u64>,
    Status: Option<String>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct FailurePredictStatus {
    InstanceName: Option<String>,
    PredictFailure: Option<bool>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct FailurePredictData {
    InstanceName: Option<String>,
    VendorSpecific: Option<Vec<u8>>,
}

pub fn scan_drives() -> Vec<StorageDriveInfo> {
    let mut drives: Vec<StorageDriveInfo> = Vec::new();
    let partition_map = build_partition_map();

    if let Ok(wmi_st) =
        WMIConnection::with_namespace_path(r"ROOT\Microsoft\Windows\Storage")
    {
            let mut rel_map: HashMap<String, MsftReliability> = HashMap::new();
            if let Ok(rels) = wmi_st.raw_query::<MsftReliability>(
                "SELECT DeviceId, Temperature, Wear, PowerOnHours, ReadErrorsTotal, WriteErrorsTotal FROM MSFT_StorageReliabilityCounter",
            ) {
                for r in rels {
                    if let Some(id) = r.DeviceId.clone() {
                        rel_map.insert(id, r);
                    }
                }
            }

            if let Ok(disks) = wmi_st.raw_query::<MsftPhysicalDisk>(
                "SELECT DeviceId, FriendlyName, Model, SerialNumber, FirmwareVersion, MediaType, BusType, HealthStatus, OperationalStatus, Size FROM MSFT_PhysicalDisk",
            ) {
                for disk in disks {
                    let dev_id = disk.DeviceId.clone().unwrap_or_default();
                    let disk_num: i32 = dev_id.parse().unwrap_or(-1);
                    let media_type = disk.MediaType.unwrap_or(0);
                    let bus_type = disk.BusType.unwrap_or(0);
                    let friendly = disk
                        .FriendlyName
                        .as_deref()
                        .map(str::trim)
                        .filter(|s| !s.is_empty())
                        .unwrap_or("Disk")
                        .to_owned();
                    let model = disk
                        .Model
                        .as_deref()
                        .map(str::trim)
                        .filter(|s| !s.is_empty())
                        .unwrap_or(&friendly)
                        .to_owned();

                    let mut info = StorageDriveInfo {
                        disk_number: disk_num,
                        friendly_name: friendly.clone(),
                        model,
                        serial_number: clean_serial(disk.SerialNumber.as_deref()),
                        firmware_version: disk
                            .FirmwareVersion
                            .as_deref()
                            .map(str::trim)
                            .filter(|s| !s.is_empty())
                            .unwrap_or("-")
                            .to_owned(),
                        bus_type_name: map_bus_type(bus_type).into(),
                        media_kind: classify_media(media_type, bus_type, &friendly),
                        size_bytes: disk.Size.unwrap_or(0),
                        health_status: map_health_status(disk.HealthStatus.unwrap_or(0)).into(),
                        operational_status: map_op_status(disk.OperationalStatus.as_deref()),
                        health_percent: None,
                        temperature_c: None,
                        wear_percent: None,
                        power_on_hours: None,
                        power_cycles: None,
                        total_written_tb: None,
                        total_read_tb: None,
                        read_errors: None,
                        write_errors: None,
                        available_spare_percent: None,
                        predict_failure: false,
                        has_deep_smart_data: false,
                        telemetry_source: "Windows Storage WMI".into(),
                        partitions: partition_map.get(&disk_num).cloned().unwrap_or_default(),
                        smart_attributes: Vec::new(),
                    };

                    if let Some(rel) = rel_map.get(&dev_id) {
                        let mut any = false;
                        if let Some(t) = rel.Temperature {
                            if (1..150).contains(&t) {
                                info.temperature_c = Some(t);
                                any = true;
                            }
                        }
                        if let Some(w) = rel.Wear {
                            if (0..=100).contains(&w) {
                                info.wear_percent = Some(w);
                                any = true;
                            }
                        }
                        if let Some(poh) = rel.PowerOnHours {
                            if poh > 0 {
                                info.power_on_hours = Some(poh);
                                any = true;
                            }
                        }
                        if let Some(re) = rel.ReadErrorsTotal {
                            info.read_errors = Some(re);
                            any = true;
                        }
                        if let Some(we) = rel.WriteErrorsTotal {
                            info.write_errors = Some(we);
                            any = true;
                        }
                        if any {
                            info.has_deep_smart_data = true;
                            info.telemetry_source = "Windows Storage Reliability SMART".into();
                        }
                    }

                    if disk_num >= 0 && info.media_kind != StorageMediaKind::Virtual {
                        read_storage_temp_ioctl(disk_num, &mut info);
                        if bus_type == 17 || info.media_kind == StorageMediaKind::NvmeSsd {
                            read_nvme_smart_ioctl(disk_num, &mut info);
                        }
                    }

                    drives.push(info);
                }
            }
        }

        if drives.is_empty() {
            fallback_win32_disks(&mut drives, &partition_map);
        }

        read_wmi_sata_smart(&mut drives);

    for d in &mut drives {
        if d.health_percent.is_none() {
            d.health_percent = Some(if let Some(wear) = d.wear_percent {
                (100 - wear).clamp(0, 100)
            } else if d.predict_failure || d.health_status == "Unhealthy" {
                25
            } else if d.health_status == "Warning" {
                65
            } else {
                100
            });
        }
    }

    drives.sort_by_key(|d| (d.media_kind == StorageMediaKind::Virtual, d.disk_number));
    drives
}

fn build_partition_map() -> HashMap<i32, Vec<StoragePartitionInfo>> {
    let mut map: HashMap<i32, Vec<StoragePartitionInfo>> = HashMap::new();
    let Ok(wmi_st) = WMIConnection::with_namespace_path(r"ROOT\Microsoft\Windows\Storage")
    else {
        return map;
    };
    let Ok(rows) =
        wmi_st.raw_query::<MsftPartition>("SELECT DiskNumber, DriveLetter, Size FROM MSFT_Partition")
    else {
        return map;
    };

    for p in rows {
        let Some(disk_num) = p.DiskNumber else {
            continue;
        };
        let Some(letter_raw) = p.DriveLetter else {
            continue;
        };
        let Some(ch) = letter_raw.chars().next().map(|c| c.to_ascii_uppercase()) else {
            continue;
        };
        if !ch.is_ascii_uppercase() {
            continue;
        }
        let root = format!("{ch}:\\");
        let (label, fs_name, total, free) = query_volume_info(&root);
        map.entry(disk_num as i32).or_default().push(StoragePartitionInfo {
            drive_letter: format!("{ch}:"),
            volume_label: label,
            file_system: fs_name,
            total_bytes: if total > 0 { total } else { p.Size.unwrap_or(0) },
            free_bytes: free,
        });
    }
    map
}

fn query_volume_info(root: &str) -> (String, String, u64, u64) {
    let mut wide: Vec<u16> = root.encode_utf16().collect();
    wide.push(0);
    let mut free_avail = 0u64;
    let mut total = 0u64;
    let mut total_free = 0u64;
    let mut vol_name = vec![0u16; 128];
    let mut fs_name = vec![0u16; 64];

    unsafe {
        let _ = GetDiskFreeSpaceExW(
            PCWSTR(wide.as_ptr()),
            Some(&mut free_avail),
            Some(&mut total),
            Some(&mut total_free),
        );
        let _ = GetVolumeInformationW(
            PCWSTR(wide.as_ptr()),
            Some(&mut vol_name),
            None,
            None,
            None,
            Some(&mut fs_name),
        );
    }

    let vn = String::from_utf16_lossy(&vol_name)
        .trim_end_matches('\0')
        .trim()
        .to_owned();
    let fn_s = String::from_utf16_lossy(&fs_name)
        .trim_end_matches('\0')
        .trim()
        .to_owned();
    (vn, fn_s, total, free_avail)
}

fn open_physical_drive(disk_number: i32, rw: bool) -> Option<windows::Win32::Foundation::HANDLE> {
    let path = format!(r"\\.\PhysicalDrive{disk_number}");
    let mut wide: Vec<u16> = path.encode_utf16().collect();
    wide.push(0);
    let access = if rw {
        GENERIC_READ.0 | GENERIC_WRITE
    } else {
        0
    };
    unsafe {
        let h = CreateFileW(
            PCWSTR(wide.as_ptr()),
            access,
            FILE_SHARE_READ | FILE_SHARE_WRITE,
            None,
            OPEN_EXISTING,
            Default::default(),
            None,
        )
        .ok()?;
        (!h.is_invalid()).then_some(h)
    }
}

fn read_storage_temp_ioctl(disk_number: i32, info: &mut StorageDriveInfo) {
    let Some(h) = open_physical_drive(disk_number, false) else {
        return;
    };
    let mut query = [0u8; 12];
    query[0..4].copy_from_slice(&14u32.to_le_bytes()); // StorageDeviceTemperatureProperty
    let mut output = [0u8; 512];
    let mut returned = 0u32;
    unsafe {
        let ok = DeviceIoControl(
            h,
            IOCTL_STORAGE_QUERY_PROPERTY,
            Some(query.as_ptr() as *const _),
            query.len() as u32,
            Some(output.as_mut_ptr() as *mut _),
            output.len() as u32,
            Some(&mut returned),
            None,
        )
        .is_ok();
        let _ = windows::Win32::Foundation::CloseHandle(h);
        if ok && returned >= 40 {
            let count = i16::from_le_bytes([output[12], output[13]]);
            if count > 0 {
                let temp = i16::from_le_bytes([output[34], output[35]]) as i32;
                if (1..120).contains(&temp) {
                    info.temperature_c.get_or_insert(temp);
                    info.has_deep_smart_data = true;
                }
            }
        }
    }
}

fn read_nvme_smart_ioctl(disk_number: i32, info: &mut StorageDriveInfo) {
    let Some(h) = open_physical_drive(disk_number, true) else {
        return;
    };
    const HDR: usize = 8;
    const PROTO: usize = 40;
    const LOG: usize = 512;
    let mut buf = vec![0u8; HDR + PROTO + LOG];

    buf[0..4].copy_from_slice(&50u32.to_le_bytes()); // StorageDeviceProtocolSpecificProperty
    buf[4..8].copy_from_slice(&0u32.to_le_bytes());
    buf[8..12].copy_from_slice(&3u32.to_le_bytes()); // ProtocolTypeNvme
    buf[12..16].copy_from_slice(&2u32.to_le_bytes()); // NVMeDataTypeLogPage
    buf[16..20].copy_from_slice(&0x02u32.to_le_bytes()); // Health Info log page
    buf[20..24].copy_from_slice(&0u32.to_le_bytes());
    buf[24..28].copy_from_slice(&(PROTO as u32).to_le_bytes());
    buf[28..32].copy_from_slice(&(LOG as u32).to_le_bytes());

    let mut returned = 0u32;
    let ok = unsafe {
        let mut res = DeviceIoControl(
            h,
            IOCTL_STORAGE_QUERY_PROPERTY,
            Some(buf.as_ptr() as *const _),
            buf.len() as u32,
            Some(buf.as_mut_ptr() as *mut _),
            buf.len() as u32,
            Some(&mut returned),
            None,
        )
        .is_ok();
        if !res {
            buf[0..4].copy_from_slice(&49u32.to_le_bytes()); // StorageAdapterProtocolSpecificProperty
            res = DeviceIoControl(
                h,
                IOCTL_STORAGE_QUERY_PROPERTY,
                Some(buf.as_ptr() as *const _),
                buf.len() as u32,
                Some(buf.as_mut_ptr() as *mut _),
                buf.len() as u32,
                Some(&mut returned),
                None,
            )
            .is_ok();
        }
        let _ = windows::Win32::Foundation::CloseHandle(h);
        res
    };

    if !ok || (returned as usize) < HDR + PROTO + 192 {
        return;
    }

    let o = HDR + PROTO;
    let crit_warn = buf[o];
    let temp_k = u16::from_le_bytes([buf[o + 1], buf[o + 2]]) as i32;
    let temp_c = temp_k - 273;
    let avail_spare = buf[o + 3] as i32;
    let spare_thresh = buf[o + 4] as i32;
    let pct_used = buf[o + 5] as i32;
    let read_lo = u64::from_le_bytes(buf[o + 32..o + 40].try_into().unwrap());
    let write_lo = u64::from_le_bytes(buf[o + 48..o + 56].try_into().unwrap());
    let power_cycles = u64::from_le_bytes(buf[o + 112..o + 120].try_into().unwrap());
    let poh = u64::from_le_bytes(buf[o + 128..o + 136].try_into().unwrap());
    let unsafe_shutdowns = u64::from_le_bytes(buf[o + 144..o + 152].try_into().unwrap());
    let media_errors = u64::from_le_bytes(buf[o + 160..o + 168].try_into().unwrap());

    if (1..125).contains(&temp_c) {
        info.temperature_c = Some(temp_c);
    }
    info.available_spare_percent = Some(avail_spare);
    info.wear_percent = Some(pct_used.clamp(0, 100));
    info.health_percent = Some((100 - pct_used).clamp(0, 100));
    info.power_cycles = Some(power_cycles.min(i64::MAX as u64) as i64);
    info.power_on_hours = Some(poh.min(i64::MAX as u64) as i64);
    info.total_read_tb = Some((read_lo as f64 * 512_000.0) / 1e12);
    info.total_written_tb = Some((write_lo as f64 * 512_000.0) / 1e12);
    info.read_errors = Some(media_errors.min(i64::MAX as u64) as i64);
    info.predict_failure = crit_warn != 0;
    info.has_deep_smart_data = true;
    info.telemetry_source = "NVMe SMART Health Log (IOCTL)".into();

    info.smart_attributes = vec![
        SmartAttributeInfo {
            id: "0x00".into(),
            name: "Critical Warning".into(),
            value_display: format!("0x{crit_warn:02X}"),
            status: if crit_warn == 0 { "Normal" } else { "Warning" }.into(),
            is_warning: false,
            is_critical: crit_warn != 0,
        },
        SmartAttributeInfo {
            id: "0x01".into(),
            name: "Composite Temperature".into(),
            value_display: format!("{temp_c} °C"),
            status: if temp_c >= 70 { "Hot" } else { "Normal" }.into(),
            is_warning: temp_c >= 65,
            is_critical: temp_c >= 75,
        },
        SmartAttributeInfo {
            id: "0x03".into(),
            name: "Available Spare".into(),
            value_display: format!("{avail_spare}% (Min {spare_thresh}%)"),
            status: if avail_spare <= spare_thresh { "Critical" } else { "Normal" }.into(),
            is_warning: false,
            is_critical: avail_spare <= spare_thresh,
        },
        SmartAttributeInfo {
            id: "0x05".into(),
            name: "Percentage Used (Wear)".into(),
            value_display: format!("{pct_used}%"),
            status: if pct_used >= 90 { "High" } else { "Normal" }.into(),
            is_warning: pct_used >= 80,
            is_critical: false,
        },
        SmartAttributeInfo {
            id: "0x20".into(),
            name: "Total Data Read".into(),
            value_display: format!("{:.2} TB", info.total_read_tb.unwrap_or(0.0)),
            status: "Normal".into(),
            is_warning: false,
            is_critical: false,
        },
        SmartAttributeInfo {
            id: "0x30".into(),
            name: "Total Data Written (TBW)".into(),
            value_display: format!("{:.2} TB", info.total_written_tb.unwrap_or(0.0)),
            status: "Normal".into(),
            is_warning: false,
            is_critical: false,
        },
        SmartAttributeInfo {
            id: "0x70".into(),
            name: "Power Cycles".into(),
            value_display: format!("{power_cycles}x"),
            status: "Normal".into(),
            is_warning: false,
            is_critical: false,
        },
        SmartAttributeInfo {
            id: "0x80".into(),
            name: "Power-On Hours".into(),
            value_display: format!("{poh} h"),
            status: "Normal".into(),
            is_warning: false,
            is_critical: false,
        },
        SmartAttributeInfo {
            id: "0x90".into(),
            name: "Unsafe Shutdowns".into(),
            value_display: format!("{unsafe_shutdowns}x"),
            status: if unsafe_shutdowns > 50 { "Watch" } else { "Normal" }.into(),
            is_warning: unsafe_shutdowns > 50,
            is_critical: false,
        },
        SmartAttributeInfo {
            id: "0xA0".into(),
            name: "Media & Data Integrity Errors".into(),
            value_display: format!("{media_errors}"),
            status: if media_errors == 0 { "Normal" } else { "Error" }.into(),
            is_warning: false,
            is_critical: media_errors > 0,
        },
    ];
}

fn read_wmi_sata_smart(drives: &mut [StorageDriveInfo]) {
    let Ok(wmi_hw) = WMIConnection::with_namespace_path(r"ROOT\WMI") else {
        return;
    };
    let predict_rows = wmi_hw
        .raw_query::<FailurePredictStatus>(
            "SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus",
        )
        .unwrap_or_default();
    let Ok(data_rows) = wmi_hw.raw_query::<FailurePredictData>(
        "SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictData",
    ) else {
        return;
    };

    for (idx, row) in data_rows.into_iter().enumerate() {
        let Some(raw) = row.VendorSpecific else {
            continue;
        };
        if raw.len() < 14 {
            continue;
        }
        let inst = row.InstanceName.unwrap_or_default();
        let inst_low = inst.to_ascii_lowercase();

        let target_pos = drives
            .iter()
            .position(|d| {
                d.media_kind != StorageMediaKind::Virtual
                    && !d.has_deep_smart_data
                    && d.model
                        .split_whitespace()
                        .next()
                        .is_some_and(|tok| !tok.is_empty() && inst_low.contains(&tok.to_ascii_lowercase()))
            })
            .or_else(|| {
                drives
                    .iter()
                    .enumerate()
                    .filter(|(_, d)| d.media_kind != StorageMediaKind::Virtual && !d.has_deep_smart_data)
                    .nth(idx)
                    .map(|(i, _)| i)
            });

        let Some(pos) = target_pos else {
            continue;
        };
        let target = &mut drives[pos];
        if predict_rows
            .iter()
            .any(|p| p.InstanceName.as_deref() == Some(inst.as_str()) && p.PredictFailure == Some(true))
        {
            target.predict_failure = true;
        }

        let mut off = 2usize;
        while off + 11 < raw.len() {
            let attr_id = raw[off];
            off += 12;
            if attr_id == 0 {
                continue;
            }
            let base = off - 12;
            let current_val = raw[base + 3] as i32;
            let mut raw_val = 0i64;
            for b in 0..6 {
                raw_val |= (raw[base + 5 + b] as i64) << (b * 8);
            }
            let name = map_smart_attr_name(attr_id);
            if name.is_empty() {
                continue;
            }
            let mut warn = false;
            let mut crit = false;
            let mut display = format!("{raw_val}");
            match attr_id {
                0xC2 | 0xBE => {
                    let tc = (raw_val & 0xFF) as i32;
                    if (1..110).contains(&tc) {
                        target.temperature_c.get_or_insert(tc);
                        display = format!("{tc} °C");
                        warn = tc >= 55;
                        crit = tc >= 65;
                    }
                }
                0x09 => {
                    let poh = raw_val & 0xFF_FFFF;
                    target.power_on_hours.get_or_insert(poh);
                    display = format!("{poh} h");
                }
                0x0C => {
                    let pc = raw_val & 0xFF_FFFF;
                    target.power_cycles.get_or_insert(pc);
                    display = format!("{pc}x");
                }
                0x05 | 0xC5 | 0xC6 => {
                    warn = raw_val > 0;
                    crit = raw_val > 10;
                    if attr_id == 0x05 && raw_val > 0 {
                        target.read_errors = Some(target.read_errors.unwrap_or(0) + raw_val);
                    }
                }
                0xE7 | 0xCA => {
                    if (0..=100).contains(&current_val) {
                        target.health_percent = Some(current_val);
                        target.wear_percent = Some(100 - current_val);
                        display = format!("{current_val}% left");
                    }
                }
                _ => {}
            }

            target.smart_attributes.push(SmartAttributeInfo {
                id: format!("0x{attr_id:02X}"),
                name: name.into(),
                value_display: display,
                status: if crit {
                    "Critical"
                } else if warn {
                    "Watch"
                } else {
                    "Normal"
                }
                .into(),
                is_warning: warn,
                is_critical: crit,
            });
            target.has_deep_smart_data = true;
            target.telemetry_source = "SATA / ATA SMART (WMI)".into();
        }
    }
}

fn fallback_win32_disks(
    drives: &mut Vec<StorageDriveInfo>,
    partition_map: &HashMap<i32, Vec<StoragePartitionInfo>>,
) {
    let Ok(wmi) = WMIConnection::new() else {
        return;
    };
    let Ok(rows) = wmi.raw_query::<Win32DiskDrive>(
        "SELECT Index, Model, SerialNumber, InterfaceType, Size, Status FROM Win32_DiskDrive",
    ) else {
        return;
    };
    for r in rows {
        let idx = r.Index.unwrap_or(-1);
        let model = r
            .Model
            .as_deref()
            .map(str::trim)
            .filter(|s| !s.is_empty())
            .unwrap_or("Disk")
            .to_owned();
        let low = model.to_ascii_lowercase();
        let status = r.Status.unwrap_or_else(|| "OK".into());
        drives.push(StorageDriveInfo {
            disk_number: idx,
            friendly_name: model.clone(),
            model,
            serial_number: clean_serial(r.SerialNumber.as_deref()),
            firmware_version: "-".into(),
            bus_type_name: r.InterfaceType.unwrap_or_else(|| "Storage".into()),
            media_kind: if low.contains("ssd") || low.contains("nvme") {
                StorageMediaKind::NvmeSsd
            } else {
                StorageMediaKind::Hdd
            },
            size_bytes: r.Size.unwrap_or(0),
            health_status: if status == "OK" { "Healthy" } else { "Warning" }.into(),
            operational_status: status,
            health_percent: None,
            temperature_c: None,
            wear_percent: None,
            power_on_hours: None,
            power_cycles: None,
            total_written_tb: None,
            total_read_tb: None,
            read_errors: None,
            write_errors: None,
            available_spare_percent: None,
            predict_failure: false,
            has_deep_smart_data: false,
            telemetry_source: "Win32_DiskDrive".into(),
            partitions: partition_map.get(&idx).cloned().unwrap_or_default(),
            smart_attributes: Vec::new(),
        });
    }
}

pub fn measure_quick_read_speed_mbps(drive_letter: &str, cancel: &AtomicBool) -> f64 {
    let root = if drive_letter.ends_with('\\') {
        drive_letter.to_owned()
    } else {
        format!("{drive_letter}\\")
    };
    let mut buf = vec![0u8; 1024 * 1024]; // 1 MB chunk
    let probe = PathBuf::from(&root).join(format!(
        ".windiag_speed_{}.tmp",
        chrono::Local::now().timestamp_millis()
    ));

    let created = (|| -> std::io::Result<()> {
        let mut f = File::create(&probe)?;
        for (i, b) in buf.iter_mut().enumerate() {
            *b = (i.wrapping_mul(31) ^ 0xA5) as u8;
        }
        for _ in 0..64 {
            if cancel.load(Ordering::Relaxed) {
                return Err(std::io::Error::new(std::io::ErrorKind::Interrupted, "cancelled"));
            }
            f.write_all(&buf)?;
        }
        f.sync_all()?;
        Ok(())
    })()
    .is_ok();

    let mut total_bytes = 0u64;
    let t0 = Instant::now();

    if created {
        if let Ok(mut f) = File::open(&probe) {
            while !cancel.load(Ordering::Relaxed) {
                match f.read(&mut buf) {
                    Ok(0) | Err(_) => break,
                    Ok(n) => total_bytes += n as u64,
                }
            }
        }
        let _ = fs::remove_file(&probe);
    } else {
        // Read-only fallback scanning existing files up to 64 MB
        let mut queue = vec![PathBuf::from(&root)];
        let mut visited = 0usize;
        'outer: while let Some(dir) = queue.pop() {
            if visited >= 40 || cancel.load(Ordering::Relaxed) || t0.elapsed().as_secs_f64() > 3.0 {
                break;
            }
            visited += 1;
            let Ok(entries) = fs::read_dir(&dir) else {
                continue;
            };
            let mut sub_added = 0usize;
            for entry in entries.flatten() {
                let p = entry.path();
                if p.is_dir() && sub_added < 8 {
                    queue.push(p);
                    sub_added += 1;
                } else if p.is_file() {
                    if entry.metadata().is_ok_and(|m| m.len() >= 512 * 1024) {
                        if let Ok(mut f) = File::open(&p) {
                            loop {
                                if cancel.load(Ordering::Relaxed) {
                                    break 'outer;
                                }
                                match f.read(&mut buf) {
                                    Ok(0) | Err(_) => break,
                                    Ok(n) => total_bytes += n as u64,
                                }
                                if total_bytes >= 64 * 1024 * 1024
                                    || t0.elapsed().as_secs_f64() > 3.0
                                {
                                    break 'outer;
                                }
                            }
                        }
                    }
                }
            }
        }
    }

    let elapsed = t0.elapsed().as_secs_f64();
    if total_bytes == 0 || elapsed <= 0.001 {
        0.0
    } else {
        (total_bytes as f64 / (1024.0 * 1024.0)) / elapsed
    }
}

fn clean_serial(s: Option<&str>) -> String {
    let cleaned = s.unwrap_or("").trim();
    if cleaned.len() <= 1 { "-".into() } else { cleaned.to_owned() }
}

fn map_bus_type(code: u32) -> &'static str {
    match code {
        3 => "ATA",
        7 => "USB",
        8 => "RAID",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        14 => "Virtual",
        15 => "File-Backed Virtual",
        17 => "NVMe (PCIe)",
        _ => "Storage",
    }
}

fn classify_media(media_type: u32, bus_type: u32, name: &str) -> StorageMediaKind {
    let low = name.to_ascii_lowercase();
    if matches!(bus_type, 14 | 15) || low.contains("virtual") {
        StorageMediaKind::Virtual
    } else if bus_type == 17 {
        StorageMediaKind::NvmeSsd
    } else if bus_type == 7 {
        if media_type == 4 {
            StorageMediaKind::SataSsd
        } else {
            StorageMediaKind::UsbExternal
        }
    } else if media_type == 4 {
        StorageMediaKind::SataSsd
    } else if media_type == 3 {
        StorageMediaKind::Hdd
    } else if low.contains("ssd") || low.contains("nvme") {
        StorageMediaKind::NvmeSsd
    } else {
        StorageMediaKind::Unknown
    }
}

fn map_health_status(code: u32) -> &'static str {
    match code {
        0 => "Healthy",
        1 => "Warning",
        2 => "Unhealthy",
        _ => "Unknown",
    }
}

fn map_op_status(ops: Option<&[u16]>) -> String {
    match ops.and_then(|s| s.first()).copied() {
        Some(2) => "OK (Normal)".into(),
        Some(3) => "Degraded".into(),
        Some(6) => "Error".into(),
        Some(10) => "Stopped".into(),
        Some(x) => format!("Status {x}"),
        None => "OK".into(),
    }
}

fn map_smart_attr_name(id: u8) -> &'static str {
    match id {
        0x01 => "Read Error Rate",
        0x05 => "Reallocated Sectors Count",
        0x09 => "Power-On Hours",
        0x0C => "Power Cycle Count",
        0xAB => "SSD Program Fail Count",
        0xAC => "SSD Erase Fail Count",
        0xAD => "SSD Wear Leveling Count",
        0xAE => "Unexpected Power Loss",
        0xBE => "Airflow Temperature",
        0xC2 => "Drive Temperature",
        0xC4 => "Reallocation Event Count",
        0xC5 => "Current Pending Sector Count",
        0xC6 => "Offline Uncorrectable Sectors",
        0xC7 => "UltraDMA CRC Error Count",
        0xCA => "Percent Lifetime Remaining",
        0xE7 => "SSD Life Left",
        0xF1 => "Total LBAs Written",
        0xF2 => "Total LBAs Read",
        _ => "",
    }
}

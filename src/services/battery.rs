use crate::models::{
    BatteryCapacityHistoryEntry, BatteryReportData, BatterySnapshot, BatteryUsageEntry,
};
use chrono::Local;
use quick_xml::events::Event;
use quick_xml::Reader;
use serde::Deserialize;
use std::os::windows::process::CommandExt;
use std::path::PathBuf;
use std::process::Command;
use std::time::Duration;
use windows::Win32::System::Power::{GetSystemPowerStatus, SYSTEM_POWER_STATUS};
use quick_xml::XmlVersion;
use wmi::WMIConnection;

const CREATE_NO_WINDOW: u32 = 0x0800_0000;

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct Win32Battery {
    Name: Option<String>,
    EstimatedChargeRemaining: Option<i32>,
    DesignVoltage: Option<u32>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct WmiBatteryStatus {
    RemainingCapacity: Option<u32>,
    Voltage: Option<u32>,
    ChargeRate: Option<u32>,
    DischargeRate: Option<u32>,
    Charging: Option<bool>,
    Discharging: Option<bool>,
    PowerOnline: Option<bool>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct WmiFullCap {
    FullChargedCapacity: Option<u32>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct WmiCycleCount {
    CycleCount: Option<i32>,
}

#[derive(Deserialize)]
#[allow(non_snake_case)]
struct WmiStaticData {
    DeviceName: Option<String>,
    ManufactureName: Option<String>,
    SerialNumber: Option<String>,
    DesignedCapacity: Option<u32>,
}

pub fn get_live_snapshot() -> BatterySnapshot {
    let mut snap = BatterySnapshot {
        name: "Not Detected".into(),
        manufacturer: "-".into(),
        serial_number: "-".into(),
        chemistry: "-".into(),
        ..Default::default()
    };

    unsafe {
        let mut sps = SYSTEM_POWER_STATUS::default();
        if GetSystemPowerStatus(&mut sps).is_ok() {
            snap.is_ac_online = sps.ACLineStatus == 1;
            snap.has_battery = (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255;
            snap.charge_percent = if sps.BatteryLifePercent <= 100 {
                sps.BatteryLifePercent as i32
            } else {
                0
            };
            snap.is_charging = (sps.BatteryFlag & 8) != 0;
            if sps.BatteryLifeTime != u32::MAX && sps.BatteryLifeTime > 0 && sps.BatteryLifeTime < 86400 * 5 {
                snap.estimated_remaining = Some(Duration::from_secs(sps.BatteryLifeTime as u64));
            }
        }
    }

    if let Ok(wmi) = WMIConnection::new() {
            if let Ok(rows) = wmi.raw_query::<Win32Battery>(
                "SELECT Name, EstimatedChargeRemaining, DesignVoltage FROM Win32_Battery",
            ) {
                if let Some(b) = rows.first() {
                    snap.has_battery = true;
                    if let Some(n) = b.Name.as_deref().map(str::trim).filter(|s| !s.is_empty()) {
                        snap.name = n.to_owned();
                    }
                    if let Some(pct) = b.EstimatedChargeRemaining {
                        snap.charge_percent = pct.clamp(0, 100);
                    }
                    if let Some(dv) = b.DesignVoltage {
                        if dv > 0 && snap.voltage_volts <= 0.0 {
                            snap.voltage_volts = dv as f64 / 1000.0;
                        }
                    }
                }
            }
    }

    if let Ok(wmi_hw) = WMIConnection::with_namespace_path(r"ROOT\WMI") {
            if let Ok(rows) = wmi_hw.raw_query::<WmiBatteryStatus>(
                "SELECT RemainingCapacity, Voltage, ChargeRate, DischargeRate, Charging, Discharging, PowerOnline FROM BatteryStatus",
            ) {
                if let Some(b) = rows.first() {
                    snap.has_battery = true;
                    if let Some(rem) = b.RemainingCapacity {
                        if rem > 0 {
                            snap.remaining_capacity_mwh = rem as f64;
                        }
                    }
                    if let Some(v) = b.Voltage {
                        if v > 0 {
                            snap.voltage_volts = v as f64 / 1000.0;
                        }
                    }
                    let chg = b.Charging.unwrap_or(false);
                    let dis = b.Discharging.unwrap_or(false);
                    snap.is_charging = chg;
                    snap.is_discharging = dis;
                    snap.is_ac_online = b.PowerOnline.unwrap_or(snap.is_ac_online);
                    let cr = b.ChargeRate.unwrap_or(0) as f64;
                    let dr = b.DischargeRate.unwrap_or(0) as f64;
                    if chg && cr > 0.0 && cr < 500_000.0 {
                        snap.power_rate_watts = cr / 1000.0;
                    } else if dis && dr > 0.0 && dr < 500_000.0 {
                        snap.power_rate_watts = -(dr / 1000.0);
                    }
                }
            }
            if let Ok(rows) = wmi_hw.raw_query::<WmiFullCap>(
                "SELECT FullChargedCapacity FROM BatteryFullChargedCapacity",
            ) {
                if let Some(f) = rows.first().and_then(|r| r.FullChargedCapacity) {
                    if f > 0 {
                        snap.full_charge_capacity_mwh = f as f64;
                    }
                }
            }
            if let Ok(rows) =
                wmi_hw.raw_query::<WmiCycleCount>("SELECT CycleCount FROM BatteryCycleCount")
            {
                if let Some(cc) = rows.first().and_then(|r| r.CycleCount) {
                    if cc >= 0 {
                        snap.cycle_count = cc;
                    }
                }
            }
            if let Ok(rows) = wmi_hw.raw_query::<WmiStaticData>(
                "SELECT DeviceName, ManufactureName, SerialNumber, DesignedCapacity FROM BatteryStaticData",
            ) {
                if let Some(s) = rows.first() {
                    if let Some(des) = s.DesignedCapacity {
                        if des > 0 {
                            snap.design_capacity_mwh = des as f64;
                        }
                    }
                    if let Some(dn) = s.DeviceName.as_deref().map(str::trim).filter(|x| !x.is_empty()) {
                        snap.name = dn.to_owned();
                    }
                    if let Some(mf) = s.ManufactureName.as_deref().map(str::trim).filter(|x| !x.is_empty()) {
                        snap.manufacturer = mf.to_owned();
                    }
                    if let Some(sn) = s.SerialNumber.as_deref().map(str::trim).filter(|x| !x.is_empty()) {
                        snap.serial_number = sn.to_owned();
                    }
                }
            }
    }

    snap
}

pub fn load_full_report() -> BatteryReportData {
    let mut data = BatteryReportData {
        live: get_live_snapshot(),
        report_generated_at: Local::now().format("%Y-%m-%d %H:%M:%S").to_string(),
        ..Default::default()
    };

    let tmp_xml = std::env::temp_dir().join(format!(
        "WinDiagPro_Bat_{}.xml",
        chrono::Local::now().timestamp_millis()
    ));

    let res = Command::new("powercfg")
        .args(["/batteryreport", "/xml", "/output"])
        .arg(&tmp_xml)
        .creation_flags(CREATE_NO_WINDOW)
        .output();

    match res {
        Ok(_) if tmp_xml.exists() => {
            if let Ok(xml_text) = std::fs::read_to_string(&tmp_xml) {
                parse_battery_xml(&xml_text, &mut data);
            }
            let _ = std::fs::remove_file(&tmp_xml);
        }
        Err(e) => data.error_message = Some(e.to_string()),
        _ => {}
    }

    data
}

pub fn export_html_report() -> Option<PathBuf> {
    let docs = std::env::var_os("USERPROFILE")
        .map(|p| PathBuf::from(p).join("Documents").join("WinDiagPro"))?;
    let _ = std::fs::create_dir_all(&docs);
    let html_path = docs.join(format!(
        "BatteryReport_{}.html",
        Local::now().format("%Y%m%d_%H%M%S")
    ));
    let _ = Command::new("powercfg")
        .args(["/batteryreport", "/output"])
        .arg(&html_path)
        .creation_flags(CREATE_NO_WINDOW)
        .output();
    html_path.exists().then_some(html_path)
}

fn parse_battery_xml(xml: &str, data: &mut BatteryReportData) {
    let mut reader = Reader::from_str(xml);
    reader.config_mut().trim_text(true);

    let mut path: Vec<String> = Vec::new();
    let mut buf = Vec::new();

    loop {
        match reader.read_event_into(&mut buf) {
            Ok(Event::Start(e)) => {
                let tag = local_name(e.name().as_ref());
                path.push(tag.clone());
                if tag == "UsageEntry" {
                    handle_usage_entry(&e, data);
                } else if tag == "HistoryEntry" {
                    handle_history_entry(&e, data);
                }
            }
            Ok(Event::Empty(e)) => {
                let tag = local_name(e.name().as_ref());
                if tag == "UsageEntry" {
                    handle_usage_entry(&e, data);
                } else if tag == "HistoryEntry" {
                    handle_history_entry(&e, data);
                }
            }
            Ok(Event::Text(e)) => {
                let txt = e.xml_content(XmlVersion::Implicit1_0);
                {
                    let val = txt.trim();
                    if val.is_empty() {
                        buf.clear();
                        continue;
                    }
                    let tail = path.last().map(String::as_str).unwrap_or("");
                    let parent = if path.len() >= 2 {
                        path[path.len() - 2].as_str()
                    } else {
                        ""
                    };
                    if parent == "Battery" {
                        data.live.has_battery = true;
                        match tail {
                            "Id" => data.live.name = val.to_owned(),
                            "Manufacturer" => data.live.manufacturer = val.to_owned(),
                            "SerialNumber" => data.live.serial_number = val.to_owned(),
                            "Chemistry" => data.live.chemistry = val.to_owned(),
                            "DesignCapacity" => {
                                if let Ok(v) = val.parse::<f64>() {
                                    if v > 0.0 {
                                        data.live.design_capacity_mwh = v;
                                    }
                                }
                            }
                            "FullChargeCapacity" => {
                                if let Ok(v) = val.parse::<f64>() {
                                    if v > 0.0 {
                                        data.live.full_charge_capacity_mwh = v;
                                    }
                                }
                            }
                            "CycleCount" => {
                                if let Ok(v) = val.parse::<i32>() {
                                    if v >= 0 {
                                        data.live.cycle_count = v;
                                    }
                                }
                            }
                            _ => {}
                        }
                    } else if parent == "FullChargeCapacity"
                        && path.iter().any(|s| s == "RuntimeEstimates")
                    {
                        match tail {
                            "ActiveRuntime" => {
                                data.estimates.full_charge_active = parse_iso_duration(val)
                            }
                            "ConnectedStandbyRuntime" => {
                                data.estimates.full_charge_standby = parse_iso_duration(val)
                            }
                            _ => {}
                        }
                    } else if parent == "DesignCapacity"
                        && path.iter().any(|s| s == "RuntimeEstimates")
                    {
                        match tail {
                            "ActiveRuntime" => {
                                data.estimates.design_active = parse_iso_duration(val)
                            }
                            "ConnectedStandbyRuntime" => {
                                data.estimates.design_standby = parse_iso_duration(val)
                            }
                            _ => {}
                        }
                    }
                }
            }
            Ok(Event::End(_)) => {
                path.pop();
            }
            Ok(Event::Eof) | Err(_) => break,
            _ => {}
        }
        buf.clear();
    }
}

fn local_name(raw: &str) -> String {
    raw.rsplit(':').next().unwrap_or(raw).to_owned()
}

fn attr_val(e: &quick_xml::events::BytesStart<'_>, name: &str) -> Option<String> {
    for a in e.attributes().flatten() {
        if a.key.as_ref() == name {
            return a.normalized_value(XmlVersion::Implicit1_0).ok().map(|s| s.into_owned());
        }
    }
    None
}

fn handle_usage_entry(e: &quick_xml::events::BytesStart<'_>, data: &mut BatteryReportData) {
    let ts = attr_val(e, "LocalTimestamp")
        .or_else(|| attr_val(e, "Timestamp"))
        .unwrap_or_default();
    if ts.is_empty() {
        return;
    }
    let chg = attr_val(e, "ChargeCapacity")
        .and_then(|s| s.parse::<f64>().ok())
        .unwrap_or(0.0);
    let mut full = attr_val(e, "FullChargeCapacity")
        .and_then(|s| s.parse::<f64>().ok())
        .unwrap_or(0.0);
    if full <= 0.0 {
        full = data.live.full_charge_capacity_mwh;
    }
    data.recent_usage.push(BatteryUsageEntry {
        timestamp: ts.replace('T', " "),
        entry_type: attr_val(e, "EntryType").unwrap_or_else(|| "Active".into()),
        is_ac: attr_val(e, "Ac").as_deref() == Some("1"),
        charge_capacity_mwh: chg,
        full_charge_capacity_mwh: full,
    });
}

fn handle_history_entry(e: &quick_xml::events::BytesStart<'_>, data: &mut BatteryReportData) {
    let dt = attr_val(e, "LocalStartDate")
        .or_else(|| attr_val(e, "StartDate"))
        .unwrap_or_default();
    if dt.is_empty() {
        return;
    }
    let des = attr_val(e, "DesignCapacity")
        .and_then(|s| s.parse::<f64>().ok())
        .unwrap_or(0.0);
    let full = attr_val(e, "FullChargeCapacity")
        .and_then(|s| s.parse::<f64>().ok())
        .unwrap_or(0.0);
    if des <= 0.0 && full <= 0.0 {
        return;
    }
    data.capacity_history.push(BatteryCapacityHistoryEntry {
        date: dt.chars().take(10).collect(),
        design_capacity_mwh: if des > 0.0 {
            des
        } else {
            data.live.design_capacity_mwh
        },
        full_charge_capacity_mwh: if full > 0.0 {
            full
        } else {
            data.live.full_charge_capacity_mwh
        },
        cycle_count: attr_val(e, "CycleCount")
            .and_then(|s| s.parse::<i32>().ok())
            .unwrap_or(0),
        active_ac_time: attr_val(e, "ActiveAcTime")
            .as_deref()
            .map(parse_iso_duration)
            .unwrap_or_default(),
        active_dc_time: attr_val(e, "ActiveDcTime")
            .as_deref()
            .map(parse_iso_duration)
            .unwrap_or_default(),
        standby_ac_time: attr_val(e, "CsAcTime")
            .as_deref()
            .map(parse_iso_duration)
            .unwrap_or_default(),
        standby_dc_time: attr_val(e, "CsDcTime")
            .as_deref()
            .map(parse_iso_duration)
            .unwrap_or_default(),
    });
}

fn parse_iso_duration(raw: &str) -> Duration {
    let s = raw.trim();
    if !s.starts_with('P') {
        return Duration::ZERO;
    }
    let rest = &s[1..];
    let (date_part, time_part) = match rest.split_once('T') {
        Some((d, t)) => (d, t),
        None => (rest, ""),
    };
    let mut total_secs = 0f64;
    let mut num = String::new();
    for ch in date_part.chars() {
        if ch.is_ascii_digit() || ch == '.' {
            num.push(ch);
        } else {
            let v: f64 = num.parse().unwrap_or(0.0);
            num.clear();
            if ch == 'D' {
                total_secs += v * 86400.0;
            }
        }
    }
    num.clear();
    for ch in time_part.chars() {
        if ch.is_ascii_digit() || ch == '.' {
            num.push(ch);
        } else {
            let v: f64 = num.parse().unwrap_or(0.0);
            num.clear();
            match ch {
                'H' => total_secs += v * 3600.0,
                'M' => total_secs += v * 60.0,
                'S' => total_secs += v,
                _ => {}
            }
        }
    }
    Duration::from_secs_f64(total_secs.max(0.0))
}

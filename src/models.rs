#![allow(dead_code)]
use serde::Serialize;
use std::time::{Duration, Instant};

#[derive(Debug, Clone, Copy, PartialEq, Eq, Hash, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum ModuleKey {
    Dashboard,
    Speaker,
    Microphone,
    Camera,
    Keyboard,
    Touchpad,
    Battery,
    Storage,
    Fan,
}

impl ModuleKey {
    pub fn from_cli(s: &str) -> Option<Self> {
        match s.trim().to_ascii_lowercase().as_str() {
            "dashboard" | "home" | "overview" => Some(Self::Dashboard),
            "speaker" | "audio" | "speakers" => Some(Self::Speaker),
            "microphone" | "mic" => Some(Self::Microphone),
            "camera" | "webcam" | "cam" => Some(Self::Camera),
            "keyboard" | "kbd" | "keys" => Some(Self::Keyboard),
            "touchpad" | "trackpad" | "pad" => Some(Self::Touchpad),
            "battery" | "bat" | "power" => Some(Self::Battery),
            "storage" | "ssd" | "hdd" | "disk" => Some(Self::Storage),
            "fan" | "fans" | "cooling" | "thermal" => Some(Self::Fan),
            _ => None,
        }
    }

    pub fn as_str(self) -> &'static str {
        match self {
            Self::Dashboard => "dashboard",
            Self::Speaker => "speaker",
            Self::Microphone => "microphone",
            Self::Camera => "camera",
            Self::Keyboard => "keyboard",
            Self::Touchpad => "touchpad",
            Self::Battery => "battery",
            Self::Storage => "storage",
            Self::Fan => "fan",
        }
    }

    pub const ALL_MODULES: [ModuleKey; 8] = [
        ModuleKey::Speaker,
        ModuleKey::Microphone,
        ModuleKey::Camera,
        ModuleKey::Keyboard,
        ModuleKey::Battery,
        ModuleKey::Storage,
        ModuleKey::Fan,
        ModuleKey::Touchpad,
    ];
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum TestStatus {
    Untested,
    Testing,
    Passed,
    Warning,
    Failed,
}

#[derive(Debug, Clone, Serialize)]
pub struct ModuleSummary {
    pub key: ModuleKey,
    pub accent_rgb: [u8; 3],
    pub status: TestStatus,
    pub status_text: String,
    pub detail_text: String,
    pub progress: f32, // 0..100
}

#[derive(Debug, Clone, Serialize)]
pub struct SystemOverviewInfo {
    pub device_name: String,
    pub manufacturer: String,
    pub model: String,
    pub cpu_name: String,
    pub gpu_name: String,
    pub ram_summary: String,
    pub os_version: String,
    pub is_administrator: bool,
}

impl Default for SystemOverviewInfo {
    fn default() -> Self {
        Self {
            device_name: std::env::var("COMPUTERNAME").unwrap_or_else(|_| "Windows PC".into()),
            manufacturer: "Windows PC".into(),
            model: "-".into(),
            cpu_name: "-".into(),
            gpu_name: "-".into(),
            ram_summary: "-".into(),
            os_version: "Windows".into(),
            is_administrator: false,
        }
    }
}

// --- Audio / Speaker ---

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum SpeakerChannelMode {
    Left,
    Right,
    Both,
    Alternating,
}

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
#[serde(rename_all = "lowercase")]
pub enum TestToneType {
    MusicalChime,
    PureSine440,
    FrequencySweep,
    DeepBass110,
    PinkNoise,
}

#[derive(Debug, Clone, Serialize)]
pub struct AudioDeviceInfo {
    pub id: String,
    pub friendly_name: String,
    pub is_default: bool,
}

impl AudioDeviceInfo {
    pub fn display_name(&self) -> String {
        if self.is_default {
            format!("{} (Default)", self.friendly_name)
        } else {
            self.friendly_name.clone()
        }
    }
}

// --- Microphone ---

#[derive(Debug, Clone, Serialize)]
pub struct MicLevelData {
    pub peak_linear: f32,
    pub rms_linear: f32,
    pub decibels: f64,
    pub waveform: Vec<f32>,
}

impl Default for MicLevelData {
    fn default() -> Self {
        Self {
            peak_linear: 0.0,
            rms_linear: 0.0,
            decibels: -60.0,
            waveform: vec![0.0; 96],
        }
    }
}

// --- Camera ---

#[derive(Debug, Clone, Serialize)]
pub struct CameraDeviceInfo {
    pub id: String,
    pub name: String,
    pub location: String,
}

#[derive(Debug, Clone, Serialize)]
pub struct CameraStreamInfo {
    pub width: u32,
    pub height: u32,
    pub fps: f64,
    pub subtype: String,
}

impl CameraStreamInfo {
    pub fn resolution_text(&self) -> String {
        format!("{} x {} @ {:.0} FPS ({})", self.width, self.height, self.fps, self.subtype)
    }
}

#[derive(Debug, Clone)]
pub struct CameraFrame {
    pub width: usize,
    pub height: usize,
    pub rgba: Vec<u8>,
}

// --- Keyboard ---

#[derive(Debug, Clone, Copy, PartialEq, Eq, Serialize)]
pub enum KeyboardLayoutMode {
    UsLaptop78Ultrabook,
    UsLaptop84Compact,
    UsLaptop101Numpad,
    UsDesktop104Ansi,
    UsDesktop87Tkl,
    IsoDesktop105UkEu,
}

impl KeyboardLayoutMode {
    pub const ALL: [KeyboardLayoutMode; 6] = [
        Self::UsLaptop78Ultrabook,
        Self::UsLaptop84Compact,
        Self::UsLaptop101Numpad,
        Self::UsDesktop104Ansi,
        Self::UsDesktop87Tkl,
        Self::IsoDesktop105UkEu,
    ];

    pub fn id_str(self) -> &'static str {
        match self {
            Self::UsLaptop78Ultrabook => "us_78",
            Self::UsLaptop84Compact => "us_84",
            Self::UsLaptop101Numpad => "us_101",
            Self::UsDesktop104Ansi => "us_104",
            Self::UsDesktop87Tkl => "us_87",
            Self::IsoDesktop105UkEu => "iso_105",
        }
    }

    pub fn from_id(s: &str) -> Option<Self> {
        match s {
            "us_78" => Some(Self::UsLaptop78Ultrabook),
            "us_84" => Some(Self::UsLaptop84Compact),
            "us_101" => Some(Self::UsLaptop101Numpad),
            "us_104" => Some(Self::UsDesktop104Ansi),
            "us_87" => Some(Self::UsDesktop87Tkl),
            "iso_105" => Some(Self::IsoDesktop105UkEu),
            _ => None,
        }
    }

    pub fn display_name(self) -> &'static str {
        match self {
            Self::UsLaptop78Ultrabook => "US - 78 Keys (Notebook Compact, No Numpad / No Home-PgUp-PgDn)",
            Self::UsLaptop84Compact => "US - 84 Keys (Notebook 75%, No Numpad + Home/PgUp/PgDn)",
            Self::UsLaptop101Numpad => "US - 101 Keys (Notebook Full with Numpad)",
            Self::UsDesktop104Ansi => "US - 104 Keys (Standard Desktop ANSI)",
            Self::UsDesktop87Tkl => "US - 87 Keys (Desktop Tenkeyless / TKL)",
            Self::IsoDesktop105UkEu => "UK / ISO - 105 Keys (Standard Desktop ISO)",
        }
    }
}

#[derive(Debug, Clone, Serialize)]
pub struct KeyDefinition {
    pub id: &'static str,
    pub label: &'static str,
    pub sub_label: Option<&'static str>,
    pub virtual_key: i32,
    pub is_extended: Option<bool>,
    pub x: f32,
    pub y: f32,
    pub width: f32,
    pub height: f32,
}

#[derive(Debug, Clone, Serialize)]
pub struct KeyboardEventInfo {
    pub virtual_key: i32,
    pub scan_code: i32,
    pub is_extended: bool,
    pub is_key_down: bool,
    pub key_name: String,
}

// --- Touchpad ---

#[derive(Debug, Clone, Serialize)]
pub struct TouchContact {
    pub contact_id: i32,
    pub norm_x: f64,
    pub norm_y: f64,
    pub is_touching: bool,
}

#[derive(Debug, Clone)]
pub struct TouchpadFrame {
    pub contacts: Vec<TouchContact>,
    pub physical_button_down: bool,
    pub timestamp: Instant,
}

#[derive(Debug, Clone, Serialize)]
pub struct TouchpadDeviceInfo {
    pub has_precision_touchpad: bool,
    pub device_name: String,
    pub hardware_id: String,
    pub max_contacts: i32,
}

impl Default for TouchpadDeviceInfo {
    fn default() -> Self {
        Self {
            has_precision_touchpad: false,
            device_name: "Standard Pointer / Touchpad".into(),
            hardware_id: "-".into(),
            max_contacts: 5,
        }
    }
}

// --- Battery ---

#[derive(Debug, Clone, Default)]
pub struct BatterySnapshot {
    pub has_battery: bool,
    pub name: String,
    pub manufacturer: String,
    pub serial_number: String,
    pub chemistry: String,
    pub charge_percent: i32,
    pub is_ac_online: bool,
    pub is_charging: bool,
    pub is_discharging: bool,
    pub design_capacity_mwh: f64,
    pub full_charge_capacity_mwh: f64,
    pub remaining_capacity_mwh: f64,
    pub voltage_volts: f64,
    pub power_rate_watts: f64,
    pub cycle_count: i32,
    pub estimated_remaining: Option<Duration>,
}

impl BatterySnapshot {
    pub fn health_percent(&self) -> f64 {
        if self.design_capacity_mwh > 0.0 {
            ((self.full_charge_capacity_mwh / self.design_capacity_mwh) * 100.0).clamp(0.0, 100.0)
        } else {
            0.0
        }
    }

    pub fn wear_level_percent(&self) -> f64 {
        if self.design_capacity_mwh > 0.0 {
            (100.0 - self.health_percent()).clamp(0.0, 100.0)
        } else {
            0.0
        }
    }
}

#[derive(Debug, Clone)]
pub struct BatteryUsageEntry {
    pub timestamp: String,
    pub entry_type: String,
    pub is_ac: bool,
    pub charge_capacity_mwh: f64,
    pub full_charge_capacity_mwh: f64,
}

impl BatteryUsageEntry {
    pub fn percent(&self) -> f64 {
        if self.full_charge_capacity_mwh > 0.0 {
            ((self.charge_capacity_mwh / self.full_charge_capacity_mwh) * 100.0).clamp(0.0, 100.0)
        } else {
            0.0
        }
    }
}

#[derive(Debug, Clone)]
pub struct BatteryCapacityHistoryEntry {
    pub date: String,
    pub design_capacity_mwh: f64,
    pub full_charge_capacity_mwh: f64,
    pub cycle_count: i32,
    pub active_ac_time: Duration,
    pub active_dc_time: Duration,
    pub standby_ac_time: Duration,
    pub standby_dc_time: Duration,
}

impl BatteryCapacityHistoryEntry {
    pub fn health_percent(&self) -> f64 {
        if self.design_capacity_mwh > 0.0 {
            ((self.full_charge_capacity_mwh / self.design_capacity_mwh) * 100.0).clamp(0.0, 100.0)
        } else {
            0.0
        }
    }
}

#[derive(Debug, Clone, Default)]
pub struct BatteryRuntimeEstimate {
    pub full_charge_active: Duration,
    pub full_charge_standby: Duration,
    pub design_active: Duration,
    pub design_standby: Duration,
}

#[derive(Debug, Clone, Default)]
pub struct BatteryReportData {
    pub live: BatterySnapshot,
    pub estimates: BatteryRuntimeEstimate,
    pub recent_usage: Vec<BatteryUsageEntry>,
    pub capacity_history: Vec<BatteryCapacityHistoryEntry>,
    pub report_generated_at: String,
    pub error_message: Option<String>,
}

// --- Storage ---

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum StorageMediaKind {
    NvmeSsd,
    SataSsd,
    Hdd,
    UsbExternal,
    Virtual,
    Unknown,
}

impl StorageMediaKind {
    pub fn label(self) -> &'static str {
        match self {
            Self::NvmeSsd => "NVMe SSD",
            Self::SataSsd => "SATA SSD",
            Self::Hdd => "HDD (Hard Disk)",
            Self::UsbExternal => "USB / External",
            Self::Virtual => "Virtual Disk",
            Self::Unknown => "Storage",
        }
    }
}

#[derive(Debug, Clone)]
pub struct StoragePartitionInfo {
    pub drive_letter: String,
    pub volume_label: String,
    pub file_system: String,
    pub total_bytes: u64,
    pub free_bytes: u64,
}

impl StoragePartitionInfo {
    pub fn used_percent(&self) -> f64 {
        if self.total_bytes > 0 {
            ((self.total_bytes.saturating_sub(self.free_bytes)) as f64 / self.total_bytes as f64) * 100.0
        } else {
            0.0
        }
    }

    pub fn format_size(bytes: u64) -> String {
        if bytes == 0 {
            return "0 B".into();
        }
        const UNITS: [&str; 5] = ["B", "KB", "MB", "GB", "TB"];
        let mut val = bytes as f64;
        let mut idx = 0;
        while val >= 1024.0 && idx < UNITS.len() - 1 {
            val /= 1024.0;
            idx += 1;
        }
        if (val - val.round()).abs() < 0.005 {
            format!("{val:.0} {}", UNITS[idx])
        } else {
            format!("{val:.2} {}", UNITS[idx])
        }
    }

    pub fn summary_text(&self) -> String {
        let label = if self.volume_label.trim().is_empty() {
            "Local Disk"
        } else {
            self.volume_label.trim()
        };
        format!(
            "{} ({}) • {} / {}",
            self.drive_letter,
            label,
            Self::format_size(self.total_bytes.saturating_sub(self.free_bytes)),
            Self::format_size(self.total_bytes)
        )
    }
}

#[derive(Debug, Clone, Serialize)]
pub struct SmartAttributeInfo {
    pub id: String,
    pub name: String,
    pub value_display: String,
    pub status: String,
    pub is_warning: bool,
    pub is_critical: bool,
}

#[derive(Debug, Clone)]
pub struct StorageDriveInfo {
    pub disk_number: i32,
    pub friendly_name: String,
    pub model: String,
    pub serial_number: String,
    pub firmware_version: String,
    pub bus_type_name: String,
    pub media_kind: StorageMediaKind,
    pub size_bytes: u64,
    pub health_status: String,
    pub operational_status: String,
    pub health_percent: Option<i32>,
    pub temperature_c: Option<i32>,
    pub wear_percent: Option<i32>,
    pub power_on_hours: Option<i64>,
    pub power_cycles: Option<i64>,
    pub total_written_tb: Option<f64>,
    pub total_read_tb: Option<f64>,
    pub read_errors: Option<i64>,
    pub write_errors: Option<i64>,
    pub available_spare_percent: Option<i32>,
    pub predict_failure: bool,
    pub has_deep_smart_data: bool,
    pub telemetry_source: String,
    pub partitions: Vec<StoragePartitionInfo>,
    pub smart_attributes: Vec<SmartAttributeInfo>,
}

// --- Cooling & Fans ---

#[derive(Debug, Clone, Serialize)]
pub struct FanInfo {
    pub id: String,
    pub name: String,
    pub hardware_source: String,
    pub category: String,
    pub rpm: Option<f64>,
    pub speed_percent: Option<f64>,
    pub max_observed_rpm: Option<f64>,
    pub can_control_speed: bool,
    pub is_active: bool,
    pub status_text: String,
}

#[derive(Debug, Clone, Serialize)]
pub struct ThermalReading {
    pub name: String,
    pub source: String,
    pub temperature_c: f64,
}

#[derive(Debug, Clone, Default, Serialize)]
pub struct FanSnapshot {
    pub fans: Vec<FanInfo>,
    pub temperatures: Vec<ThermalReading>,
    pub has_hardware_rpm_sensors: bool,
    pub has_controllable_fans: bool,
    pub is_administrator: bool,
    pub telemetry_note: String,
}

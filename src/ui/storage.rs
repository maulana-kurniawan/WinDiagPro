use crate::loc;
use crate::models::{ModuleKey, StorageDriveInfo, StorageMediaKind, StoragePartitionInfo, TestStatus};
use crate::services::storage;
use crate::state::DiagnosticState;
use crate::ui::icons::{paint_icon, IconKind};
use crate::ui::theme::{with_alpha, ThemePalette, AMBER, EMERALD, GREEN, ROSE, SKY, VIOLET};
use crate::ui::widgets::{
    accent_button, card_frame, kpi_tile, page_header, progress_bar, responsive_cards_grid,
    solid_button, status_pill, sub_card_frame,
};
use egui::{CornerRadius, RichText, Sense, Stroke, StrokeKind, Ui, Vec2};
use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, Ordering};
use std::sync::mpsc::{self, Receiver};
use std::sync::Arc;

pub struct StorageView {
    pub drives: Vec<StorageDriveInfo>,
    pub selected_idx: usize,
    pub loading: bool,
    pub rx: Option<Receiver<Vec<StorageDriveInfo>>>,
    pub bench_running: Option<String>,
    pub bench_cancel: Arc<AtomicBool>,
    pub bench_rx: Option<Receiver<(String, f64)>>,
    pub bench_results: HashMap<String, f64>,
}

impl Default for StorageView {
    fn default() -> Self {
        Self {
            drives: Vec::new(),
            selected_idx: 0,
            loading: false,
            rx: None,
            bench_running: None,
            bench_cancel: Arc::new(AtomicBool::new(false)),
            bench_rx: None,
            bench_results: HashMap::new(),
        }
    }
}

fn media_icon(kind: StorageMediaKind) -> IconKind {
    match kind {
        StorageMediaKind::NvmeSsd | StorageMediaKind::SataSsd => IconKind::Nvme,
        StorageMediaKind::Hdd => IconKind::Hdd,
        StorageMediaKind::UsbExternal => IconKind::Usb,
        _ => IconKind::Storage,
    }
}

impl StorageView {
    pub fn trigger_scan(&mut self, ctx: &egui::Context) {
        if self.loading {
            return;
        }
        self.loading = true;
        let (tx, rx) = mpsc::channel();
        self.rx = Some(rx);
        let ctx = ctx.clone();
        std::thread::spawn(move || {
            let drives = storage::scan_drives();
            let _ = tx.send(drives);
            ctx.request_repaint();
        });
    }

    pub fn poll(&mut self, diag: &mut DiagnosticState) -> Option<String> {
        if let Some(rx) = &self.bench_rx {
            if let Ok((letter, mbps)) = rx.try_recv() {
                self.bench_running = None;
                self.bench_rx = None;
                if mbps > 0.0 {
                    self.bench_results.insert(letter, mbps);
                }
            }
        }

        let mut quick_badge = None;
        if let Some(rx) = &self.rx {
            if let Ok(drives) = rx.try_recv() {
                self.loading = false;
                self.rx = None;
                let phys: Vec<&StorageDriveInfo> = drives
                    .iter()
                    .filter(|d| d.media_kind != StorageMediaKind::Virtual)
                    .collect();
                let worst = phys
                    .iter()
                    .filter_map(|d| d.health_percent)
                    .min()
                    .unwrap_or(100);
                let any_fail = phys
                    .iter()
                    .any(|d| d.predict_failure || d.health_status == "Unhealthy");
                let status = if any_fail || worst < 50 {
                    TestStatus::Failed
                } else if worst < 80 {
                    TestStatus::Warning
                } else {
                    TestStatus::Passed
                };
                let count = phys.len().max(drives.len());
                diag.update(
                    ModuleKey::Storage,
                    status,
                    format!("{count} Drive(s) • {worst}%"),
                    phys.first().map(|d| {
                        format!(
                            "{} ({})",
                            d.friendly_name,
                            StoragePartitionInfo::format_size(d.size_bytes)
                        )
                    }),
                    Some(worst as f32),
                );
                quick_badge = Some(format!(
                    "Storage: {count} ({worst}% {})",
                    loc::t("Healthy", "Sehat")
                ));
                self.drives = drives;
                if self.selected_idx >= self.drives.len() {
                    self.selected_idx = 0;
                }
            }
        }
        quick_badge
    }

    pub fn stop_benchmark(&mut self) {
        self.bench_cancel.store(true, Ordering::SeqCst);
        self.bench_running = None;
    }

    fn start_benchmark(&mut self, drive_letter: String, ctx: &egui::Context) {
        self.bench_cancel.store(true, Ordering::SeqCst);
        self.bench_cancel = Arc::new(AtomicBool::new(false));
        let cancel = Arc::clone(&self.bench_cancel);
        let (tx, rx) = mpsc::channel();
        self.bench_rx = Some(rx);
        self.bench_running = Some(drive_letter.clone());
        let ctx = ctx.clone();
        std::thread::spawn(move || {
            let speed = storage::measure_quick_read_speed_mbps(&drive_letter, &cancel);
            let _ = tx.send((drive_letter, speed));
            ctx.request_repaint();
        });
    }

    pub fn show(&mut self, ui: &mut Ui, p: &ThemePalette, _diag: &mut DiagnosticState) {
        if self.drives.is_empty() && !self.loading {
            self.trigger_scan(ui.ctx());
        }

        ui.horizontal_wrapped(|ui| {
            page_header(
                ui,
                p,
                IconKind::Storage,
                AMBER,
                loc::t("SSD & HDD Health (S.M.A.R.T.)", "Kesehatan SSD & HDD (S.M.A.R.T.)"),
                loc::t(
                    "Hardware NVMe Health Log IOCTL & SATA S.M.A.R.T. diagnostics, temperature, wear level, partitions & quick read benchmark.",
                    "Diagnostik hardware NVMe Health Log IOCTL & SATA S.M.A.R.T., suhu, wear level, partisi & tes kecepatan baca cepat.",
                ),
            );
            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                if solid_button(
                    ui,
                    if self.loading {
                        loc::t("Scanning...", "Memindai...")
                    } else {
                        loc::t("Rescan Storage", "Pindai Ulang")
                    },
                    AMBER,
                    Vec2::new(145.0, 34.0),
                )
                .clicked()
                    && !self.loading
                {
                    self.trigger_scan(ui.ctx());
                }
            });
        });
        ui.add_space(12.0);

        if self.drives.is_empty() {
            card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal(|ui| {
                    if self.loading {
                        ui.spinner();
                    }
                    ui.label(loc::t(
                        "Reading physical disks and S.M.A.R.T. health logs...",
                        "Membaca disk fisik dan log kesehatan S.M.A.R.T...",
                    ));
                });
            });
            return;
        }

        // --- Strictly Bounded Drive Selector Strip ---
        let mut next_sel = self.selected_idx;
        let drives_snapshot = self.drives.clone();
        responsive_cards_grid(ui, &drives_snapshot, 240.0, 3, 10.0, 96.0, |ui, idx, d, _| {
            let selected = idx == self.selected_idx;
            let hp = d.health_percent.unwrap_or(100);
            let hcol = if d.predict_failure || hp < 50 {
                ROSE
            } else if hp < 80 {
                AMBER
            } else {
                GREEN
            };

            let resp = sub_card_frame(p)
                .fill(if selected { p.bg_active } else { p.bg_card })
                .stroke(Stroke::new(
                    if selected { 1.6 } else { 1.0 },
                    if selected { AMBER } else { p.border },
                ))
                .show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.horizontal(|ui| {
                        let (ir, _) = ui.allocate_exact_size(Vec2::splat(30.0), Sense::hover());
                        ui.painter().rect(
                            ir,
                            CornerRadius::same(8),
                            with_alpha(AMBER, if p.dark { 40 } else { 28 }),
                            Stroke::NONE,
                            StrokeKind::Inside,
                        );
                        paint_icon(ui.painter(), ir.shrink(6.0), media_icon(d.media_kind), AMBER);
                        ui.vertical(|ui| {
                            ui.spacing_mut().item_spacing.y = 1.0;
                            ui.label(
                                RichText::new(&d.friendly_name)
                                    .strong()
                                    .size(13.0)
                                    .color(p.text_primary),
                            );
                            ui.label(
                                RichText::new(format!(
                                    "{} • {}",
                                    d.media_kind.label(),
                                    StoragePartitionInfo::format_size(d.size_bytes)
                                ))
                                .size(11.0)
                                .color(p.text_muted),
                            );
                        });
                    });
                    ui.add_space(6.0);
                    ui.horizontal_wrapped(|ui| {
                        status_pill(ui, &format!("{hp}% {}", d.health_status), hcol, p.dark);
                        if let Some(t) = d.temperature_c {
                            status_pill(
                                ui,
                                &format!("{t} °C"),
                                if t >= 65 { ROSE } else { SKY },
                                p.dark,
                            );
                        }
                    });
                })
                .response
                .interact(Sense::click());
            if resp.hovered() {
                ui.ctx().set_cursor_icon(egui::CursorIcon::PointingHand);
            }
            if resp.clicked() {
                next_sel = idx;
            }
        });
        self.selected_idx = next_sel;

        let Some(drive) = self.drives.get(self.selected_idx).cloned() else {
            return;
        };

        // --- Selected Drive Detail Card ---
        let mut bench_start: Option<String> = None;

        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new(&drive.model)
                        .size(17.5)
                        .strong()
                        .color(p.text_primary),
                );
                status_pill(ui, &drive.bus_type_name, SKY, p.dark);
                status_pill(ui, &drive.telemetry_source, VIOLET, p.dark);
            });
            ui.label(
                RichText::new(format!(
                    "Disk #{}  •  {}: {}  •  Firmware: {}  •  S/N: {}",
                    drive.disk_number,
                    loc::t("Capacity", "Kapasitas"),
                    StoragePartitionInfo::format_size(drive.size_bytes),
                    drive.firmware_version,
                    drive.serial_number
                ))
                .size(12.0)
                .color(p.text_secondary),
            );
            ui.add_space(12.0);

            // 5 Strictly Bounded Responsive KPI Cards
            let hp = drive.health_percent.unwrap_or(100);
            let kpis = [
                (
                    loc::t("HEALTH", "KESEHATAN"),
                    format!("{hp}%"),
                    drive.health_status.clone(),
                    if hp >= 80 { GREEN } else if hp >= 50 { AMBER } else { ROSE },
                ),
                (
                    loc::t("TEMPERATURE", "SUHU"),
                    drive
                        .temperature_c
                        .map(|t| format!("{t} °C"))
                        .unwrap_or_else(|| "-".into()),
                    drive
                        .temperature_c
                        .map(|t| {
                            if t >= 65 {
                                loc::t("Warm / Hot", "Panas").into()
                            } else {
                                loc::t("Normal", "Normal").into()
                            }
                        })
                        .unwrap_or_else(|| loc::t("Sensor N/A", "Sensor Tdk Ada").into()),
                    drive
                        .temperature_c
                        .map(|t| if t >= 65 { ROSE } else { SKY })
                        .unwrap_or(p.text_muted),
                ),
                (
                    loc::t("WEAR LEVEL", "TINGKAT AUS"),
                    drive
                        .wear_percent
                        .map(|w| format!("{w}%"))
                        .unwrap_or_else(|| "-".into()),
                    drive
                        .available_spare_percent
                        .map(|s| format!("Spare: {s}%"))
                        .unwrap_or_else(|| "-".into()),
                    AMBER,
                ),
                (
                    loc::t("POWER-ON HOURS", "JAM AKTIF"),
                    drive
                        .power_on_hours
                        .map(|h| format!("{h} h"))
                        .unwrap_or_else(|| "-".into()),
                    drive
                        .power_cycles
                        .map(|c| format!("{c} cycles"))
                        .unwrap_or_else(|| "-".into()),
                    VIOLET,
                ),
                (
                    loc::t("TOTAL WRITTEN", "TOTAL TULIS (TBW)"),
                    drive
                        .total_written_tb
                        .map(|tb| format!("{tb:.2} TB"))
                        .unwrap_or_else(|| "-".into()),
                    drive
                        .total_read_tb
                        .map(|tb| format!("Read: {tb:.2} TB"))
                        .unwrap_or_else(|| "-".into()),
                    EMERALD,
                ),
            ];

            responsive_cards_grid(ui, &kpis, 155.0, 5, 10.0, 88.0, |ui, _, (lbl, val, sub, col), _| {
                kpi_tile(ui, p, lbl, val, sub, *col);
            });

            // Partitions + Quick Read Speed Test
            if !drive.partitions.is_empty() {
                ui.add_space(6.0);
                ui.label(
                    RichText::new(loc::t(
                        "Partitions & Quick Read Benchmark",
                        "Partisi & Tes Baca Cepat",
                    ))
                    .size(14.0)
                    .strong()
                    .color(p.text_primary),
                );
                ui.add_space(6.0);

                for part in &drive.partitions {
                    sub_card_frame(p).show(ui, |ui| {
                        ui.set_width(ui.available_width());
                        ui.horizontal_wrapped(|ui| {
                            ui.label(
                                RichText::new(part.summary_text())
                                    .strong()
                                    .color(p.text_primary),
                            );
                            if !part.file_system.is_empty() {
                                status_pill(ui, &part.file_system, SKY, p.dark);
                            }
                            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                                let is_this_running = self.bench_running.as_deref()
                                    == Some(part.drive_letter.as_str());
                                if is_this_running {
                                    ui.spinner();
                                    ui.label(loc::t("Testing...", "Menguji..."));
                                } else {
                                    if accent_button(
                                        ui,
                                        loc::t("Quick Read Test", "Tes Baca Cepat"),
                                        SKY,
                                        false,
                                        p.dark,
                                        Vec2::new(135.0, 28.0),
                                    )
                                    .clicked()
                                    {
                                        bench_start = Some(part.drive_letter.clone());
                                    }
                                    if let Some(mbps) = self.bench_results.get(&part.drive_letter) {
                                        status_pill(ui, &format!("{mbps:.0} MB/s"), EMERALD, p.dark);
                                    }
                                }
                            });
                        });
                        ui.add_space(5.0);
                        let used_frac = (part.used_percent() / 100.0) as f32;
                        let bar_col = if used_frac > 0.90 {
                            ROSE
                        } else if used_frac > 0.75 {
                            AMBER
                        } else {
                            SKY
                        };
                        progress_bar(ui, p, used_frac, bar_col, 7.0);
                    });
                    ui.add_space(6.0);
                }
            }

            // Responsive full-width S.M.A.R.T. Attributes Rows (never overflows!)
            if !drive.smart_attributes.is_empty() {
                ui.add_space(8.0);
                ui.label(
                    RichText::new(loc::t(
                        "S.M.A.R.T. Hardware Attributes",
                        "Atribut Hardware S.M.A.R.T.",
                    ))
                    .size(14.0)
                    .strong()
                    .color(p.text_primary),
                );
                ui.add_space(6.0);

                for (i, attr) in drive.smart_attributes.iter().enumerate() {
                    let row_bg = if i % 2 == 0 {
                        p.bg_card_alt
                    } else {
                        p.bg_card
                    };
                    egui::Frame::NONE
                        .fill(row_bg)
                        .corner_radius(CornerRadius::same(6))
                        .inner_margin(egui::Margin::symmetric(10, 6))
                        .show(ui, |ui| {
                            ui.set_width(ui.available_width());
                            ui.horizontal_wrapped(|ui| {
                                ui.label(
                                    RichText::new(&attr.id)
                                        .monospace()
                                        .size(12.0)
                                        .color(p.text_muted),
                                );
                                ui.label(
                                    RichText::new(&attr.name)
                                        .size(12.5)
                                        .color(p.text_primary),
                                );
                                ui.with_layout(
                                    egui::Layout::right_to_left(egui::Align::Center),
                                    |ui| {
                                        let col = if attr.is_critical {
                                            ROSE
                                        } else if attr.is_warning {
                                            AMBER
                                        } else {
                                            GREEN
                                        };
                                        status_pill(ui, &attr.status, col, p.dark);
                                        ui.add_space(8.0);
                                        ui.label(
                                            RichText::new(&attr.value_display)
                                                .monospace()
                                                .strong()
                                                .size(12.5)
                                                .color(p.text_primary),
                                        );
                                    },
                                );
                            });
                        });
                }
            }
        });

        if let Some(letter) = bench_start {
            self.start_benchmark(letter, ui.ctx());
        }
    }
}

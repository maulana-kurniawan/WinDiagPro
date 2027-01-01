use crate::loc;
use crate::models::{FanSnapshot, ModuleKey, TestStatus};
use crate::services::fan::{self, FanService, ThermalTestProgress};
use crate::state::DiagnosticState;
use crate::ui::icons::{paint_icon_angled, IconKind};
use crate::ui::theme::{with_alpha, ThemePalette, AMBER, CYAN, EMERALD, GREEN, ROSE, SKY, VIOLET};
use crate::ui::widgets::{
    accent_button, card_frame, kpi_tile, page_header, progress_bar, responsive_cards_grid,
    sized_col, solid_button, status_pill, sub_card_frame, weighted_two_col,
};
use egui::{CornerRadius, RichText, Sense, Stroke, StrokeKind, Ui, Vec2};
use std::collections::HashMap;
use std::sync::atomic::{AtomicBool, AtomicU64, Ordering};
use std::sync::mpsc::{self, Receiver};
use std::sync::Arc;
use std::time::Instant;

#[derive(Clone, Copy, PartialEq, Eq)]
pub enum ThermalLoadProfile {
    IdleAuto,
    Medium50,
    High100,
    Ramp,
}

pub struct FanView {
    pub service: Arc<FanService>,
    pub snapshot: Option<FanSnapshot>,
    pub loading: bool,
    pub snap_rx: Option<Receiver<FanSnapshot>>,
    pub last_poll: Instant,

    pub profile: ThermalLoadProfile,
    pub run_guard: Arc<AtomicU64>,
    pub cancel_flag: Arc<AtomicBool>,
    pub prog_rx: Option<Receiver<ThermalTestProgress>>,
    pub active_progress: Option<ThermalTestProgress>,
    pub test_status_text: String,

    pub pwm_targets: HashMap<String, f32>,
    pub blade_angle: f32,
}

impl Default for FanView {
    fn default() -> Self {
        Self {
            service: Arc::new(FanService::default()),
            snapshot: None,
            loading: false,
            snap_rx: None,
            last_poll: Instant::now() - std::time::Duration::from_secs(10),
            profile: ThermalLoadProfile::IdleAuto,
            run_guard: Arc::new(AtomicU64::new(0)),
            cancel_flag: Arc::new(AtomicBool::new(false)),
            prog_rx: None,
            active_progress: None,
            test_status_text: String::new(),
            pwm_targets: HashMap::new(),
            blade_angle: 0.0,
        }
    }
}

impl FanView {
    pub fn trigger_refresh(&mut self, ctx: &egui::Context) {
        if self.loading {
            return;
        }
        self.loading = true;
        self.last_poll = Instant::now();
        let (tx, rx) = mpsc::channel();
        self.snap_rx = Some(rx);
        let svc = Arc::clone(&self.service);
        let ctx = ctx.clone();
        std::thread::spawn(move || {
            let snap = svc.read_snapshot();
            let _ = tx.send(snap);
            ctx.request_repaint();
        });
    }

    pub fn is_test_running(&self) -> bool {
        self.profile != ThermalLoadProfile::IdleAuto || self.active_progress.is_some()
    }

    pub fn stop_thermal_test(&mut self) {
        self.run_guard.fetch_add(1, Ordering::SeqCst);
        self.cancel_flag.store(true, Ordering::SeqCst);
        self.prog_rx = None;
        self.active_progress = None;
        self.profile = ThermalLoadProfile::IdleAuto;
        self.service.reset_all_to_auto();
        std::thread::spawn(|| {
            FanService::set_windows_cooling_policy(false);
        });
        self.test_status_text = loc::t(
            "Idle / Auto is active — returning to default settings.",
            "Idle / Auto sedang dijalankan — kembali ke setelan bawaan.",
        )
        .to_owned();
    }

    fn start_medium(&mut self) {
        self.start_spin(ThermalLoadProfile::Medium50, 15, 0.50);
    }

    fn start_high(&mut self) {
        self.start_spin(ThermalLoadProfile::High100, 15, 1.00);
    }

    fn start_spin(&mut self, prof: ThermalLoadProfile, secs: u32, intensity: f64) {
        self.cancel_flag.store(true, Ordering::SeqCst);
        self.cancel_flag = Arc::new(AtomicBool::new(false));
        let run_id = self.run_guard.fetch_add(1, Ordering::SeqCst) + 1;
        let (tx, rx) = mpsc::channel();
        self.prog_rx = Some(rx);
        self.profile = prof;
        self.active_progress = Some(ThermalTestProgress {
            run_id,
            sec: 0,
            total_sec: secs,
            intensity,
            max_temp: 0.0,
            is_ramp: false,
            finished: false,
            thermal_cutoff: false,
        });
        self.test_status_text = if prof == ThermalLoadProfile::Medium50 {
            loc::t(
                "Running Medium (50%) safe thermal load — listen for fan spin-up...",
                "Menjalankan beban termal aman Sedang (50%) — dengarkan kipas mulai naik...",
            )
            .into()
        } else {
            loc::t(
                "Running High (100%) safe thermal load — auto-protected at 86 °C...",
                "Menjalankan beban termal aman Kencang (100%) — proteksi otomatis di 86 °C...",
            )
            .into()
        };
        fan::spawn_thermal_spin_up(
            run_id,
            secs,
            intensity,
            Arc::clone(&self.cancel_flag),
            Arc::clone(&self.run_guard),
            tx,
        );
    }

    fn start_ramp(&mut self) {
        self.cancel_flag.store(true, Ordering::SeqCst);
        self.cancel_flag = Arc::new(AtomicBool::new(false));
        let run_id = self.run_guard.fetch_add(1, Ordering::SeqCst) + 1;
        let (tx, rx) = mpsc::channel();
        self.prog_rx = Some(rx);
        self.profile = ThermalLoadProfile::Ramp;
        self.active_progress = Some(ThermalTestProgress {
            run_id,
            sec: 0,
            total_sec: 20,
            intensity: 0.20,
            max_temp: 0.0,
            is_ramp: true,
            finished: false,
            thermal_cutoff: false,
        });
        self.test_status_text = loc::t(
            "Running gradual Ramp-Up (20% -> 100% over 20s) with 86 °C thermal safety guard...",
            "Menjalankan Ramp-Up bertahap (20% -> 100% selama 20 detik) dengan proteksi suhu 86 °C...",
        )
        .into();
        fan::spawn_thermal_ramp(
            run_id,
            20,
            0.20,
            1.00,
            Arc::clone(&self.cancel_flag),
            Arc::clone(&self.run_guard),
            tx,
        );
    }

    pub fn poll(&mut self, diag: &mut DiagnosticState) {
        if let Some(rx) = &self.snap_rx {
            if let Ok(snap) = rx.try_recv() {
                self.loading = false;
                self.snap_rx = None;
                let max_t = snap
                    .temperatures
                    .iter()
                    .map(|t| t.temperature_c)
                    .fold(0.0f64, f64::max);
                let fan_n = snap.fans.len();
                let st = if max_t >= 88.0 {
                    TestStatus::Warning
                } else if fan_n > 0 {
                    TestStatus::Passed
                } else {
                    TestStatus::Warning
                };
                let temp_txt = if max_t > 1.0 {
                    format!(" • {max_t:.0} °C")
                } else {
                    String::new()
                };
                diag.update(
                    ModuleKey::Fan,
                    st,
                    format!("{fan_n} {}{temp_txt}", loc::t("Fan(s)", "Kipas")),
                    snap.fans.first().map(|f| f.name.clone()),
                    Some(100.0),
                );
                for f in &snap.fans {
                    if f.can_control_speed {
                        self.pwm_targets
                            .entry(f.id.clone())
                            .or_insert_with(|| f.speed_percent.unwrap_or(50.0) as f32);
                    }
                }
                self.snapshot = Some(snap);
            }
        }

        if let Some(rx) = &self.prog_rx {
            let cur_run = self.run_guard.load(Ordering::Relaxed);
            while let Ok(pr) = rx.try_recv() {
                if pr.run_id != cur_run {
                    continue;
                }
                if pr.finished {
                    self.test_status_text = if pr.thermal_cutoff {
                        loc::t(
                            "Stopped automatically at 86 °C thermal safety cutoff — returning to Idle / Auto.",
                            "Dihentikan otomatis pada batas keamanan termal 86 °C — kembali ke Idle / Auto.",
                        )
                        .into()
                    } else {
                        loc::t(
                            "Thermal spin-up test complete — returning to Idle / Auto.",
                            "Tes putaran termal selesai — kembali ke Idle / Auto.",
                        )
                        .into()
                    };
                    self.profile = ThermalLoadProfile::IdleAuto;
                    self.active_progress = None;
                } else {
                    let pct = (pr.intensity * 100.0).round();
                    self.test_status_text = if pr.is_ramp {
                        if loc::is_id() {
                            format!(
                                "Ramp-Up Bertahap: {pct:.0}% ({}/{} dtk) • Suhu Puncak: {:.1} °C",
                                pr.sec, pr.total_sec, pr.max_temp
                            )
                        } else {
                            format!(
                                "Gradual Ramp-Up: {pct:.0}% ({}/{}s) • Peak Temp: {:.1} °C",
                                pr.sec, pr.total_sec, pr.max_temp
                            )
                        }
                    } else if loc::is_id() {
                        format!(
                            "Beban Termal {pct:.0}% ({}/{} dtk) • Suhu Puncak: {:.1} °C",
                            pr.sec, pr.total_sec, pr.max_temp
                        )
                    } else {
                        format!(
                            "Thermal Load {pct:.0}% ({}/{}s) • Peak Temp: {:.1} °C",
                            pr.sec, pr.total_sec, pr.max_temp
                        )
                    };
                    self.active_progress = Some(pr);
                }
            }
        }
    }

    pub fn show(&mut self, ui: &mut Ui, p: &ThemePalette, diag: &mut DiagnosticState) {
        self.poll(diag);
        if self.snapshot.is_none() && !self.loading {
            self.trigger_refresh(ui.ctx());
        } else if self.last_poll.elapsed().as_secs() >= 3 && !self.loading {
            self.trigger_refresh(ui.ctx());
        }

        let dt = ui.input(|i| i.stable_dt).clamp(0.001, 0.05);
        let spin_rate = match self.profile {
            ThermalLoadProfile::IdleAuto => 2.2,
            ThermalLoadProfile::Medium50 => 6.8,
            ThermalLoadProfile::High100 => 13.5,
            ThermalLoadProfile::Ramp => {
                let frac = self
                    .active_progress
                    .as_ref()
                    .map(|pr| pr.intensity as f32)
                    .unwrap_or(0.35);
                2.5 + frac * 11.5
            }
        };
        self.blade_angle = (self.blade_angle + dt * spin_rate) % std::f32::consts::TAU;
        ui.ctx().request_repaint();

        // --- Prior-Style Header with Reset All Auto + Refresh Sensors ---
        ui.horizontal_wrapped(|ui| {
            page_header(
                ui,
                p,
                IconKind::Fan,
                CYAN,
                loc::t("Cooling & Fan Diagnostics", "Diagnostik Kipas & Pendingin"),
                loc::t(
                    "Detect physical cooling fans, monitor real-time temperatures & RPM, and run safe spin-up tests.",
                    "Deteksi kipas pendingin fisik, pantau suhu & RPM real-time, serta jalankan tes putar aman.",
                ),
            );
            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                if solid_button(
                    ui,
                    if self.loading {
                        loc::t("Refreshing...", "Menyegarkan...")
                    } else {
                        loc::t("Refresh Sensors", "Segarkan Sensor")
                    },
                    CYAN,
                    Vec2::new(140.0, 34.0),
                )
                .clicked()
                {
                    self.trigger_refresh(ui.ctx());
                }
                if ui
                    .button(loc::t("Reset All Auto", "Reset Semua Auto"))
                    .clicked()
                {
                    self.stop_thermal_test();
                }
            });
        });
        ui.add_space(12.0);

        let Some(snap) = self.snapshot.clone() else {
            card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal(|ui| {
                    ui.spinner();
                    ui.label(loc::t(
                        "Detecting physical cooling fans & thermal zones...",
                        "Mendeteksi kipas pendingin fisik & zona termal...",
                    ));
                });
            });
            return;
        };

        // --- Prior-Style 4-Column Summary KPI Strip ---
        let max_rpm = snap
            .fans
            .iter()
            .filter_map(|f| f.rpm)
            .fold(0.0f64, f64::max);
        let max_pct = snap
            .fans
            .iter()
            .filter_map(|f| f.speed_percent)
            .fold(0.0f64, f64::max);
        let peak_temp = snap
            .temperatures
            .iter()
            .map(|t| t.temperature_c)
            .fold(0.0f64, f64::max);

        let speed_val = if max_rpm > 0.0 {
            format!("{max_rpm:.0} RPM")
        } else if max_pct > 0.0 {
            format!("{max_pct:.0}%")
        } else {
            "EC Auto".into()
        };
        let temp_val = if peak_temp > 1.0 {
            format!("{peak_temp:.1} °C")
        } else {
            "-- °C".into()
        };
        let pwm_val: String = if snap.has_controllable_fans {
            loc::t("PWM Active", "PWM Aktif").to_owned()
        } else {
            loc::t("BIOS/EC Auto", "Otomatis EC").to_owned()
        };

        let kpis = [
            (
                loc::t("DETECTED FANS", "KIPAS TERDETEKSI"),
                format!("{} {}", snap.fans.len(), loc::t("Fan(s)", "Kipas")),
                loc::t("Zero WinRing0 • Official API", "Tanpa WinRing0 • API Resmi"),
                CYAN,
            ),
            (
                loc::t("HIGHEST SPEED", "KECEPATAN TERTINGGI"),
                speed_val,
                loc::t("Real-time RPM / EC state", "Status RPM / EC real-time"),
                GREEN,
            ),
            (
                loc::t("PEAK SYSTEM TEMP", "SUHU PUNCAK SISTEM"),
                temp_val,
                loc::t("CPU / GPU / ACPI Sensors", "Sensor CPU / GPU / ACPI"),
                if peak_temp >= 75.0 { ROSE } else { AMBER },
            ),
            (
                loc::t("FAN PWM CONTROL", "KONTROL PWM KIPAS"),
                pwm_val,
                if snap.has_controllable_fans {
                    loc::t("Direct driver PWM ready", "Kontrol PWM driver aktif")
                } else {
                    loc::t("Safe thermal spin test ready", "Uji putar termal aman siap")
                },
                if snap.has_controllable_fans { EMERALD } else { SKY },
            ),
        ];

        responsive_cards_grid(ui, &kpis, 185.0, 4, 10.0, 88.0, |ui, _, (lbl, val, sub, col), _| {
            kpi_tile(ui, p, lbl, val, sub, *col);
        });

        // Telemetry info note
        sub_card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(
                RichText::new(&snap.telemetry_note)
                    .size(12.0)
                    .color(p.text_secondary),
            );
        });
        ui.add_space(12.0);

        // --- Detected Fans & Individual Spin Controls ---
        ui.label(
            RichText::new(loc::t(
                "Detected Fans & Individual Spin Tests",
                "Kipas Terdeteksi & Uji Putaran Masing-Masing",
            ))
            .size(15.0)
            .strong()
            .color(p.text_primary),
        );
        ui.add_space(8.0);

        let mut action_idle = false;
        let mut action_med = false;
        let mut action_high = false;
        let mut action_ramp = false;
        let mut pwm_apply: Option<(String, f32)> = None;
        let mut pwm_auto: Option<String> = None;

        if snap.fans.is_empty() {
            card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.label(
                    RichText::new(loc::t(
                        "No physical fans exposed by ACPI/NVML.",
                        "Tidak ada kipas fisik yang diekspos oleh ACPI/NVML.",
                    ))
                    .color(AMBER),
                );
            });
            ui.add_space(12.0);
        } else {
            let fan_count = snap.fans.len();
            let max_cols = if fan_count == 1 { 1 } else { 2 };
            let prof = self.profile;
            let blade_angle = self.blade_angle;

            responsive_cards_grid(ui, &snap.fans, 380.0, max_cols, 12.0, 0.0, |ui, _, fan, _| {
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    let inner_w = ui.available_width();
                    let side_controls = inner_w >= 620.0;

                    let draw_fan_meta = |ui: &mut Ui| {
                        ui.horizontal(|ui| {
                            let (fr, _) = ui.allocate_exact_size(Vec2::splat(52.0), Sense::hover());
                            ui.painter().rect(
                                fr,
                                CornerRadius::same(12),
                                with_alpha(CYAN, if p.dark { 36 } else { 24 }),
                                Stroke::new(1.0, with_alpha(CYAN, 90)),
                                StrokeKind::Inside,
                            );
                            paint_icon_angled(
                                ui.painter(),
                                fr.shrink(7.0),
                                IconKind::Fan,
                                CYAN,
                                blade_angle,
                            );
                            ui.add_space(6.0);
                            ui.vertical(|ui| {
                                ui.spacing_mut().item_spacing.y = 2.0;
                                ui.horizontal_wrapped(|ui| {
                                    ui.label(
                                        RichText::new(&fan.name)
                                            .size(15.0)
                                            .strong()
                                            .color(p.text_primary),
                                    );
                                    status_pill(ui, &fan.category, CYAN, p.dark);
                                });
                                ui.label(
                                    RichText::new(&fan.hardware_source)
                                        .size(11.5)
                                        .color(p.text_muted),
                                );
                                ui.label(
                                    RichText::new(&fan.status_text)
                                        .size(12.0)
                                        .color(if fan.is_active { EMERALD } else { p.text_secondary }),
                                );
                            });
                        });
                    };

                    let mut draw_fan_controls = |ui: &mut Ui| {
                        if fan.can_control_speed {
                            let cur = self
                                .pwm_targets
                                .entry(fan.id.clone())
                                .or_insert_with(|| fan.speed_percent.unwrap_or(50.0) as f32);
                            ui.horizontal_wrapped(|ui| {
                                ui.label(
                                    RichText::new(format!("PWM: {:.0}%", *cur))
                                        .strong()
                                        .color(SKY),
                                );
                                ui.add(egui::Slider::new(cur, 20.0..=100.0).show_value(false));
                                let val = *cur;
                                if solid_button(ui, loc::t("Apply", "Terapkan"), SKY, Vec2::new(82.0, 28.0))
                                    .clicked()
                                {
                                    pwm_apply = Some((fan.id.clone(), val));
                                }
                                if ui.button("Auto").clicked() {
                                    pwm_auto = Some(fan.id.clone());
                                }
                            });
                        } else {
                            ui.label(
                                RichText::new("EC Auto")
                                    .size(18.0)
                                    .strong()
                                    .color(CYAN),
                            );
                            ui.add_space(6.0);
                            let bw = ((ui.available_width() - 8.0) * 0.5).max(115.0);
                            let bh = 36.0;

                            ui.horizontal(|ui| {
                                ui.spacing_mut().item_spacing.x = 8.0;
                                if accent_button(
                                    ui,
                                    "Idle / Auto",
                                    SKY,
                                    prof == ThermalLoadProfile::IdleAuto,
                                    p.dark,
                                    Vec2::new(bw, bh),
                                )
                                .clicked()
                                {
                                    action_idle = true;
                                }
                                if accent_button(
                                    ui,
                                    loc::t("Medium (50%)", "Sedang (50%)"),
                                    GREEN,
                                    prof == ThermalLoadProfile::Medium50,
                                    p.dark,
                                    Vec2::new(bw, bh),
                                )
                                .clicked()
                                {
                                    action_med = true;
                                }
                            });
                            ui.add_space(8.0);
                            ui.horizontal(|ui| {
                                ui.spacing_mut().item_spacing.x = 8.0;
                                if accent_button(
                                    ui,
                                    loc::t("High (100%)", "Kencang (100%)"),
                                    ROSE,
                                    prof == ThermalLoadProfile::High100,
                                    p.dark,
                                    Vec2::new(bw, bh),
                                )
                                .clicked()
                                {
                                    action_high = true;
                                }
                                if accent_button(
                                    ui,
                                    loc::t("Ramp Up", "Ramp (Bertahap)"),
                                    VIOLET,
                                    prof == ThermalLoadProfile::Ramp,
                                    p.dark,
                                    Vec2::new(bw, bh),
                                )
                                .clicked()
                                {
                                    action_ramp = true;
                                }
                            });
                        }
                    };

                    if side_controls {
                        let gap_in = 16.0;
                        let left_w = (inner_w - gap_in) * 0.52;
                        let right_w = (inner_w - gap_in) - left_w;
                        ui.horizontal_top(|ui| {
                            ui.spacing_mut().item_spacing.x = gap_in;
                            sized_col(ui, left_w, 0.0, draw_fan_meta);
                            sized_col(ui, right_w, 0.0, draw_fan_controls);
                        });
                    } else {
                        draw_fan_meta(ui);
                        ui.add_space(10.0);
                        draw_fan_controls(ui);
                    }
                });
            });
        }

        if action_idle {
            self.stop_thermal_test();
        } else if action_med {
            self.start_medium();
        } else if action_high {
            self.start_high();
        } else if action_ramp {
            self.start_ramp();
        }
        if let Some((id, val)) = pwm_apply {
            self.service.try_set_fan_speed(&id, val);
        }
        if let Some(id) = pwm_auto {
            self.service.try_reset_fan_to_auto(&id);
        }

        // --- Prior-Style Bottom 2-Column Grid: Safe Thermal Spin-Up Test (with STOP button!) | Real-Time Temperature Sensors ---
        let running = self.is_test_running();
        let mut toggle_thermal_btn = false;

        weighted_two_col(
            ui,
            1.2,
            1.0,
            720.0,
            14.0,
            |ui| {
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.horizontal_wrapped(|ui| {
                        ui.label(
                            RichText::new(loc::t(
                                "Safe Thermal Fan Spin-Up Test (15 Seconds)",
                                "Tes Putaran Kipas via Beban Termal Aman (15 Detik)",
                            ))
                            .size(14.5)
                            .strong()
                            .color(p.text_primary),
                        );
                        let pill_col = match self.profile {
                            ThermalLoadProfile::IdleAuto => SKY,
                            ThermalLoadProfile::Medium50 => GREEN,
                            ThermalLoadProfile::High100 => ROSE,
                            ThermalLoadProfile::Ramp => VIOLET,
                        };
                        let pill_lbl = match self.profile {
                            ThermalLoadProfile::IdleAuto => "Idle / Auto",
                            ThermalLoadProfile::Medium50 => loc::t("Medium 50%", "Sedang 50%"),
                            ThermalLoadProfile::High100 => loc::t("High 100%", "Kencang 100%"),
                            ThermalLoadProfile::Ramp => loc::t("Ramp 20->100%", "Ramp 20->100%"),
                        };
                        status_pill(ui, pill_lbl, pill_col, p.dark);
                    });

                    ui.add_space(6.0);
                    ui.label(
                        RichText::new(loc::t(
                            "On many modern laptops, BIOS/EC firmware locks manual PWM speed control. Use this test to apply a controlled CPU load (auto thermal cutoff at 86 °C) so you can safely hear and verify fan ramp-up response.",
                            "Pada banyak laptop modern, firmware BIOS/EC mengunci kontrol PWM manual. Gunakan tes ini untuk memberi beban CPU terkontrol (batas aman otomatis 86 °C) agar Anda bisa menguji respon kipas dengan aman.",
                        ))
                        .size(12.0)
                        .color(p.text_muted),
                    );
                    ui.add_space(10.0);

                    // Prominent Start / STOP Action Button + Live Progress Bar
                    ui.horizontal_wrapped(|ui| {
                        if running {
                            if solid_button(
                                ui,
                                loc::t("■  Stop Fan Test", "■  Hentikan Tes Kipas"),
                                ROSE,
                                Vec2::new(180.0, 38.0),
                            )
                            .clicked()
                            {
                                toggle_thermal_btn = true;
                            }
                        } else if solid_button(
                            ui,
                            loc::t("▶  Start Thermal Spin Test", "▶  Mulai Tes Putar Termal"),
                            AMBER,
                            Vec2::new(205.0, 38.0),
                        )
                        .clicked()
                        {
                            toggle_thermal_btn = true;
                        }
                    });

                    ui.add_space(10.0);
                    let frac = self
                        .active_progress
                        .as_ref()
                        .map(|pr| pr.sec as f32 / pr.total_sec.max(1) as f32)
                        .unwrap_or(0.0);
                    let bar_col = match self.profile {
                        ThermalLoadProfile::Ramp => VIOLET,
                        ThermalLoadProfile::High100 => ROSE,
                        ThermalLoadProfile::Medium50 => GREEN,
                        ThermalLoadProfile::IdleAuto => AMBER,
                    };
                    progress_bar(ui, p, frac, bar_col, 8.0);
                    ui.add_space(6.0);

                    let status_line = if self.test_status_text.is_empty() {
                        loc::t(
                            "Ready — thermal safety guard active (max 86 °C)",
                            "Siap — proteksi suhu aktif (maks 86 °C)",
                        )
                    } else {
                        &self.test_status_text
                    };
                    ui.label(
                        RichText::new(status_line)
                            .size(12.0)
                            .color(if running { p.text_primary } else { p.text_secondary }),
                    );
                });
            },
            |ui| {
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.label(
                        RichText::new(loc::t(
                            "Real-Time Temperature Sensors",
                            "Sensor Suhu Real-Time",
                        ))
                        .size(14.5)
                        .strong()
                        .color(p.text_primary),
                    );
                    ui.add_space(8.0);

                    if snap.temperatures.is_empty() {
                        ui.label(
                            RichText::new(loc::t(
                                "No ACPI/GPU thermal counters exposed on this system.",
                                "Tidak ada sensor suhu ACPI/GPU yang diekspos pada sistem ini.",
                            ))
                            .color(p.text_muted),
                        );
                    } else {
                        for th in &snap.temperatures {
                            let tc = th.temperature_c;
                            let col = if tc >= 75.0 {
                                ROSE
                            } else if tc >= 55.0 {
                                AMBER
                            } else {
                                SKY
                            };
                            sub_card_frame(p).show(ui, |ui| {
                                ui.set_width(ui.available_width());
                                ui.horizontal(|ui| {
                                    ui.label(
                                        RichText::new(&th.name)
                                            .size(12.0)
                                            .strong()
                                            .color(p.text_primary),
                                    );
                                    ui.with_layout(
                                        egui::Layout::right_to_left(egui::Align::Center),
                                        |ui| {
                                            ui.label(
                                                RichText::new(format!("{tc:.1} °C"))
                                                    .size(14.5)
                                                    .strong()
                                                    .color(col),
                                            );
                                        },
                                    );
                                });
                                ui.label(RichText::new(&th.source).size(10.5).color(p.text_muted));
                                ui.add_space(4.0);
                                progress_bar(ui, p, (tc as f32 / 100.0).clamp(0.0, 1.0), col, 5.0);
                            });
                            ui.add_space(6.0);
                        }
                    }
                });
            },
        );

        if toggle_thermal_btn {
            if running {
                self.stop_thermal_test();
            } else {
                self.start_high();
            }
        }
    }
}

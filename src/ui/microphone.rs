use crate::loc;
use crate::models::{AudioDeviceInfo, ModuleKey, TestStatus};
use crate::services::microphone::MicrophoneService;
use crate::state::DiagnosticState;
use crate::ui::icons::IconKind;
use crate::ui::theme::{with_alpha, ThemePalette, AMBER, EMERALD, GREEN, ROSE, SKY, TEAL};
use crate::ui::widgets::{
    accent_button, card_frame, page_header, solid_button, status_pill, sub_card_frame,
};
use egui::{
    Align2, Color32, CornerRadius, FontId, Pos2, Rect, RichText, Sense, Shape, Stroke, StrokeKind,
    Ui, Vec2,
};
use std::sync::atomic::Ordering;

pub struct MicrophoneView {
    pub service: MicrophoneService,
    pub devices: Vec<AudioDeviceInfo>,
    pub selected_idx: usize,
    pub live_monitor: bool,
    pub peak_hold: f32,
    pub voice_detected: bool,
    pub error_msg: Option<String>,
    pub devices_loaded: bool,
}

impl Default for MicrophoneView {
    fn default() -> Self {
        Self {
            service: MicrophoneService::default(),
            devices: Vec::new(),
            selected_idx: 0,
            live_monitor: false,
            peak_hold: 0.0,
            voice_detected: false,
            error_msg: None,
            devices_loaded: false,
        }
    }
}

impl MicrophoneView {
    pub fn ensure_devices(&mut self) {
        if !self.devices_loaded {
            self.refresh_devices();
        }
    }

    pub fn refresh_devices(&mut self) {
        self.devices = MicrophoneService::get_input_devices();
        self.selected_idx = 0;
        self.devices_loaded = true;
    }

    pub fn stop(&mut self) {
        self.service.stop_capture();
    }

    fn start(&mut self, diag: &mut DiagnosticState) {
        let dev = self
            .devices
            .get(self.selected_idx)
            .map(|d| d.friendly_name.as_str());
        match self.service.start_capture(dev, self.live_monitor) {
            Ok(()) => {
                self.error_msg = None;
                self.peak_hold = 0.0;
                diag.update(
                    ModuleKey::Microphone,
                    TestStatus::Testing,
                    loc::t("Listening...", "Mendengarkan..."),
                    Some(loc::t("Speak into your microphone", "Berbicaralah ke mikrofon Anda").into()),
                    Some(50.0),
                );
            }
            Err(e) => self.error_msg = Some(e),
        }
    }

    pub fn show(&mut self, ui: &mut Ui, p: &ThemePalette, diag: &mut DiagnosticState) {
        self.ensure_devices();
        let capturing = self.service.is_capturing.load(Ordering::Relaxed);
        let recording = self.service.state.is_recording.load(Ordering::Relaxed);
        let playing_back = self.service.state.is_playing_back.load(Ordering::Relaxed);
        let has_rec = self.service.has_recording();
        let rec_secs = self.service.recorded_seconds();

        let level = self
            .service
            .state
            .level
            .lock()
            .map(|g| g.clone())
            .unwrap_or_default();

        if capturing || playing_back {
            if level.peak_linear > self.peak_hold {
                self.peak_hold = level.peak_linear;
            } else {
                self.peak_hold = (self.peak_hold - 0.004).max(0.0);
            }
            if level.decibels > -34.0 {
                self.voice_detected = true;
            }
            ui.ctx().request_repaint();
        }

        page_header(
            ui,
            p,
            IconKind::Microphone,
            TEAL,
            loc::t("Microphone Diagnostics", "Diagnostik Mikrofon"),
            loc::t(
                "Real-time voice oscilloscope, dBFS peak hold meter, 15s voice recorder/replay, and loopback monitor.",
                "Osiloskop suara real-time, meter dBFS peak hold, rekam & putar ulang 15 detik, dan monitor loopback.",
            ),
        );
        ui.add_space(12.0);

        // --- Input Device & Primary Controls ---
        let avail_w = ui.available_width();
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new(loc::t("Input Device:", "Perangkat Input:"))
                        .strong()
                        .color(p.text_primary),
                );
                let cur_label = self
                    .devices
                    .get(self.selected_idx)
                    .map(|d| d.display_name())
                    .unwrap_or_else(|| loc::t("No Microphone Detected", "Mikrofon Tidak Terdeteksi").into());

                let mut new_idx = None;
                egui::ComboBox::from_id_salt("mic_dev_combo")
                    .selected_text(cur_label)
                    .width((avail_w - 260.0).clamp(180.0, 440.0))
                    .show_ui(ui, |ui| {
                        for (idx, d) in self.devices.iter().enumerate() {
                            if ui
                                .selectable_label(idx == self.selected_idx, d.display_name())
                                .clicked()
                            {
                                new_idx = Some(idx);
                            }
                        }
                    });
                if let Some(idx) = new_idx {
                    self.selected_idx = idx;
                    if capturing {
                        self.start(diag);
                    }
                }

                if ui.button(loc::t("Refresh", "Segarkan")).clicked() {
                    self.refresh_devices();
                }
            });

            ui.add_space(10.0);
            ui.horizontal_wrapped(|ui| {
                if capturing {
                    if solid_button(ui, loc::t("Stop Mic", "Hentikan Mic"), ROSE, Vec2::new(130.0, 36.0))
                        .clicked()
                    {
                        self.stop();
                    }
                } else if solid_button(ui, loc::t("Start Mic", "Mulai Mic"), TEAL, Vec2::new(130.0, 36.0))
                    .clicked()
                {
                    self.start(diag);
                }

                if capturing {
                    if recording {
                        let lbl = format!("{} ({rec_secs:.1}s / 15s)", loc::t("Stop Rec", "Stop Rekam"));
                        if solid_button(ui, &lbl, ROSE, Vec2::new(175.0, 36.0)).clicked() {
                            self.service.stop_recording();
                        }
                    } else if accent_button(
                        ui,
                        loc::t("Record Voice (15s)", "Rekam Suara (15d)"),
                        ROSE,
                        false,
                        p.dark,
                        Vec2::new(160.0, 36.0),
                    )
                    .clicked()
                    {
                        self.service.start_recording();
                    }
                }

                if has_rec && !recording {
                    if playing_back {
                        if solid_button(
                            ui,
                            loc::t("Stop Replay", "Hentikan Putar"),
                            AMBER,
                            Vec2::new(150.0, 36.0),
                        )
                        .clicked()
                        {
                            self.service.stop_playback();
                        }
                    } else {
                        let lbl = format!("{} ({rec_secs:.1}s)", loc::t("Play Recording", "Putar Rekaman"));
                        if accent_button(ui, &lbl, SKY, false, p.dark, Vec2::new(170.0, 36.0))
                            .clicked()
                        {
                            if let Err(e) = self.service.play_recording() {
                                self.error_msg = Some(e);
                            }
                        }
                    }
                }

                if ui
                    .checkbox(
                        &mut self.live_monitor,
                        loc::t("Live Monitor (Loopback)", "Monitor Langsung (Loopback)"),
                    )
                    .changed()
                {
                    self.service.set_live_monitor(self.live_monitor);
                }
            });

            if let Ok(fmt) = self.service.active_format.lock() {
                if *fmt != "-" {
                    ui.add_space(6.0);
                    ui.label(
                        RichText::new(format!("{}: {}", loc::t("Active Stream Format", "Format Stream Aktif"), *fmt))
                            .size(11.5)
                            .color(p.text_muted),
                    );
                }
            }
            if let Some(err) = &self.error_msg {
                ui.add_space(6.0);
                ui.label(RichText::new(err).color(ROSE).size(12.0));
            }
        });

        ui.add_space(12.0);

        // --- Live Oscilloscope & dBFS Meter ---
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new(loc::t("Live Voice Oscilloscope", "Osiloskop Suara Live"))
                        .size(14.5)
                        .strong()
                        .color(p.text_primary),
                );
                ui.add_space(8.0);
                if self.voice_detected {
                    status_pill(
                        ui,
                        loc::t("Voice Signal Detected", "Sinyal Suara Terdeteksi"),
                        GREEN,
                        p.dark,
                    );
                } else if capturing {
                    status_pill(
                        ui,
                        loc::t("Waiting for voice...", "Menunggu suara..."),
                        SKY,
                        p.dark,
                    );
                } else {
                    status_pill(ui, loc::t("Standby", "Siaga"), p.text_muted, p.dark);
                }
                ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                    ui.label(
                        RichText::new(format!("{:.1} dBFS", level.decibels))
                            .monospace()
                            .strong()
                            .color(TEAL),
                    );
                });
            });

            ui.add_space(8.0);

            // Oscilloscope canvas
            let (rect, _) = ui.allocate_exact_size(Vec2::new(ui.available_width(), 160.0), Sense::hover());
            let painter = ui.painter();
            painter.rect(
                rect,
                CornerRadius::same(10),
                if p.dark {
                    Color32::from_rgb(12, 18, 28)
                } else {
                    Color32::from_rgb(241, 246, 252)
                },
                Stroke::new(1.0, p.border),
                StrokeKind::Inside,
            );

            // Subtle grid lines
            let mid_y = rect.center().y;
            let grid_col = with_alpha(p.border_strong, 90);
            painter.line_segment([Pos2::new(rect.left(), mid_y), Pos2::new(rect.right(), mid_y)], Stroke::new(1.0, grid_col));
            for frac in [0.25f32, 0.75] {
                let y = rect.top() + rect.height() * frac;
                painter.line_segment([Pos2::new(rect.left(), y), Pos2::new(rect.right(), y)], Stroke::new(0.7, with_alpha(p.border, 70)));
            }

            // Waveform polyline
            let samples = &level.waveform;
            if samples.len() >= 2 {
                let n = samples.len();
                let amp = rect.height() * 0.44;
                let pts: Vec<Pos2> = samples
                    .iter()
                    .enumerate()
                    .map(|(i, &s)| {
                        let x = rect.left() + (i as f32 / (n - 1) as f32) * rect.width();
                        let y = mid_y - s.clamp(-1.0, 1.0) * amp;
                        Pos2::new(x, y)
                    })
                    .collect();
                painter.add(Shape::line(pts.clone(), Stroke::new(4.5, with_alpha(TEAL, 45))));
                painter.add(Shape::line(pts, Stroke::new(2.0, TEAL)));
            }

            ui.add_space(10.0);

            // dBFS Level bar + Peak Hold indicator
            sub_card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal(|ui| {
                    ui.label(
                        RichText::new(loc::t("Input Level & Peak Hold", "Level Input & Peak Hold"))
                            .size(12.0)
                            .color(p.text_secondary),
                    );
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        ui.label(
                            RichText::new(format!(
                                "Peak: {:.0}%  |  RMS: {:.0}%",
                                self.peak_hold * 100.0,
                                level.rms_linear * 100.0
                            ))
                            .size(11.5)
                            .monospace()
                            .color(p.text_muted),
                        );
                    });
                });
                ui.add_space(6.0);

                let (bar, _) = ui.allocate_exact_size(Vec2::new(ui.available_width(), 16.0), Sense::hover());
                let bp = ui.painter();
                bp.rect_filled(
                    bar,
                    CornerRadius::same(8),
                    if p.dark {
                        Color32::from_rgb(28, 36, 51)
                    } else {
                        Color32::from_rgb(225, 232, 240)
                    },
                );
                let fill_frac = ((level.decibels + 60.0) / 60.0).clamp(0.0, 1.0) as f32;
                if fill_frac > 0.005 {
                    let col = if level.decibels > -6.0 {
                        ROSE
                    } else if level.decibels > -18.0 {
                        AMBER
                    } else {
                        EMERALD
                    };
                    bp.rect_filled(
                        Rect::from_min_size(bar.min, Vec2::new(bar.width() * fill_frac, bar.height())),
                        CornerRadius::same(8),
                        col,
                    );
                }
                if self.peak_hold > 0.01 {
                    let peak_db = (20.0 * self.peak_hold.log10()).clamp(-60.0, 0.0);
                    let px = bar.left() + ((peak_db + 60.0) / 60.0).clamp(0.0, 1.0) * bar.width();
                    bp.line_segment(
                        [Pos2::new(px, bar.top() - 2.0), Pos2::new(px, bar.bottom() + 2.0)],
                        Stroke::new(2.5, Color32::WHITE),
                    );
                }
                bp.text(
                    Pos2::new(bar.left() + 6.0, bar.center().y),
                    Align2::LEFT_CENTER,
                    "-60 dB",
                    FontId::monospace(9.5),
                    p.text_muted,
                );
                bp.text(
                    Pos2::new(bar.right() - 6.0, bar.center().y),
                    Align2::RIGHT_CENTER,
                    "0 dB",
                    FontId::monospace(9.5),
                    p.text_muted,
                );
            });

            ui.add_space(12.0);
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new(loc::t("Test Verdict:", "Hasil Uji:"))
                        .strong()
                        .color(p.text_primary),
                );
                if solid_button(
                    ui,
                    loc::t("Mark Passed", "Tandai Lulus"),
                    GREEN,
                    Vec2::new(130.0, 34.0),
                )
                .clicked()
                {
                    diag.update(
                        ModuleKey::Microphone,
                        TestStatus::Passed,
                        loc::t("Passed", "Lulus"),
                        Some(loc::t("Microphone audio verified", "Suara mikrofon terverifikasi").into()),
                        Some(100.0),
                    );
                }
                if accent_button(
                    ui,
                    loc::t("Mark Failed", "Tandai Bermasalah"),
                    ROSE,
                    false,
                    p.dark,
                    Vec2::new(140.0, 34.0),
                )
                .clicked()
                {
                    diag.update(
                        ModuleKey::Microphone,
                        TestStatus::Failed,
                        loc::t("Issue Reported", "Bermasalah"),
                        Some(loc::t("Microphone issue flagged by user", "Masalah mikrofon ditandai pengguna").into()),
                        Some(100.0),
                    );
                }
            });
        });
    }
}

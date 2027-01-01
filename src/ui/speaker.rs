use crate::loc;
use crate::models::{AudioDeviceInfo, ModuleKey, SpeakerChannelMode, TestStatus, TestToneType};
use crate::services::audio::AudioTestService;
use crate::state::DiagnosticState;
use crate::ui::icons::IconKind;
use crate::ui::theme::{with_alpha, ThemePalette, AMBER, EMERALD, GREEN, ROSE, SKY, VIOLET};
use crate::ui::widgets::{
    accent_button, card_frame, page_header, responsive_cards_grid, solid_button, status_pill,
    sub_card_frame, weighted_two_col,
};
use egui::{Align2, Color32, CornerRadius, FontId, Pos2, Rect, RichText, Sense, Stroke, Ui, Vec2};

pub struct SpeakerView {
    pub service: AudioTestService,
    pub devices: Vec<AudioDeviceInfo>,
    pub selected_idx: usize,
    pub tone: TestToneType,
    pub volume: f32,
    pub active_mode: Option<SpeakerChannelMode>,
    pub smooth_l: f32,
    pub smooth_r: f32,
    pub left_ok: bool,
    pub right_ok: bool,
    pub stereo_ok: bool,
    pub error_msg: Option<String>,
    pub devices_loaded: bool,
}

impl Default for SpeakerView {
    fn default() -> Self {
        Self {
            service: AudioTestService::default(),
            devices: Vec::new(),
            selected_idx: 0,
            tone: TestToneType::MusicalChime,
            volume: 0.65,
            active_mode: None,
            smooth_l: 0.0,
            smooth_r: 0.0,
            left_ok: false,
            right_ok: false,
            stereo_ok: false,
            error_msg: None,
            devices_loaded: false,
        }
    }
}

impl SpeakerView {
    pub fn ensure_devices(&mut self) {
        if !self.devices_loaded {
            self.refresh_devices();
        }
    }

    pub fn refresh_devices(&mut self) {
        self.devices = AudioTestService::get_output_devices();
        self.selected_idx = 0;
        self.devices_loaded = true;
    }

    pub fn stop(&mut self) {
        self.service.stop();
        self.active_mode = None;
    }

    fn selected_device_name(&self) -> Option<&str> {
        self.devices
            .get(self.selected_idx)
            .map(|d| d.friendly_name.as_str())
    }

    fn start_channel(&mut self, mode: SpeakerChannelMode, diag: &mut DiagnosticState) {
        let dev = self.selected_device_name().map(str::to_owned);
        match self
            .service
            .start_test(dev.as_deref(), mode, self.tone, self.volume)
        {
            Ok(()) => {
                self.active_mode = Some(mode);
                self.error_msg = None;
                let detail = match mode {
                    SpeakerChannelMode::Left => {
                        loc::t("Testing Left channel...", "Menguji saluran Kiri...")
                    }
                    SpeakerChannelMode::Right => {
                        loc::t("Testing Right channel...", "Menguji saluran Kanan...")
                    }
                    SpeakerChannelMode::Both => {
                        loc::t("Testing Stereo (L+R)...", "Menguji Stereo (L+R)...")
                    }
                    SpeakerChannelMode::Alternating => loc::t(
                        "Running Auto Sequence (L -> R -> L+R)...",
                        "Menjalankan Sekuens Otomatis (L -> R -> L+R)...",
                    ),
                };
                if !(self.left_ok && self.right_ok && self.stereo_ok) {
                    diag.update(
                        ModuleKey::Speaker,
                        TestStatus::Testing,
                        loc::t("Testing", "Menguji"),
                        Some(detail.into()),
                        None,
                    );
                }
            }
            Err(e) => {
                self.error_msg = Some(e);
                self.active_mode = None;
            }
        }
    }

    fn sync_verdict(&self, diag: &mut DiagnosticState) {
        let count = [self.left_ok, self.right_ok, self.stereo_ok]
            .into_iter()
            .filter(|&b| b)
            .count();
        let pct = (count as f32 / 3.0) * 100.0;
        if count == 3 {
            diag.update(
                ModuleKey::Speaker,
                TestStatus::Passed,
                loc::t("Passed (3/3)", "Lulus (3/3)"),
                Some(
                    loc::t("Left, Right & Stereo verified", "Kiri, Kanan & Stereo terverifikasi")
                        .into(),
                ),
                Some(100.0),
            );
        } else if count > 0 {
            diag.update(
                ModuleKey::Speaker,
                TestStatus::Testing,
                format!("{count}/3 OK"),
                Some(loc::t("Verify remaining channels", "Verifikasi saluran tersisa").into()),
                Some(pct),
            );
        } else {
            diag.update(
                ModuleKey::Speaker,
                TestStatus::Untested,
                loc::t("Ready", "Siap Diuji"),
                Some(
                    loc::t(
                        "Test left, right, stereo output + live VU meter",
                        "Uji output kiri, kanan, keduanya + VU meter",
                    )
                    .into(),
                ),
                Some(0.0),
            );
        }
    }

    pub fn show(&mut self, ui: &mut Ui, p: &ThemePalette, diag: &mut DiagnosticState) {
        self.ensure_devices();
        let is_playing = self.service.is_playing();
        let (raw_l, raw_r, eff_ch) = self.service.telemetry.levels();

        if is_playing {
            self.smooth_l = self.smooth_l * 0.72 + raw_l * 0.28;
            self.smooth_r = self.smooth_r * 0.72 + raw_r * 0.28;
            ui.ctx().request_repaint();
        } else {
            self.smooth_l *= 0.80;
            self.smooth_r *= 0.80;
            if self.smooth_l > 0.005 || self.smooth_r > 0.005 {
                ui.ctx().request_repaint();
            } else {
                self.smooth_l = 0.0;
                self.smooth_r = 0.0;
            }
        }

        page_header(
            ui,
            p,
            IconKind::Speaker,
            SKY,
            "Speaker & Audio",
            loc::t(
                "Test Left, Right, Stereo, and Auto Sequence channels with live WASAPI audio synthesis and VU metering.",
                "Uji saluran Kiri, Kanan, Stereo, dan Sekuens Otomatis dengan sintesis audio WASAPI & VU meter live.",
            ),
        );
        ui.add_space(12.0);

        // --- Output Device Card ---
        let avail_w = ui.available_width();
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new(loc::t("Audio Output Device:", "Perangkat Output Audio:"))
                        .strong()
                        .color(p.text_primary),
                );
                let cur_label = self
                    .devices
                    .get(self.selected_idx)
                    .map(|d| d.display_name())
                    .unwrap_or_else(|| loc::t("Default Output", "Output Default").into());

                let mut new_idx = None;
                egui::ComboBox::from_id_salt("speaker_dev_combo")
                    .selected_text(cur_label)
                    .width((avail_w - 280.0).clamp(180.0, 440.0))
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
                    if let Some(mode) = self.active_mode {
                        self.start_channel(mode, diag);
                    }
                }

                if ui.button(loc::t("Refresh", "Segarkan")).clicked() {
                    self.refresh_devices();
                }
            });
            if let Some(err) = &self.error_msg {
                ui.add_space(6.0);
                ui.label(RichText::new(err).color(ROSE).size(12.0));
            }
        });

        ui.add_space(12.0);

        // --- Speaker Cones + Live Stereo VU Meter + Channel Buttons ---
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());

            let left_active = is_playing
                && matches!(eff_ch, SpeakerChannelMode::Left | SpeakerChannelMode::Both);
            let right_active = is_playing
                && matches!(eff_ch, SpeakerChannelMode::Right | SpeakerChannelMode::Both);
            let sl = self.smooth_l;
            let sr = self.smooth_r;

            weighted_two_col(
                ui,
                1.0,
                1.0,
                560.0,
                14.0,
                |ui| {
                    Self::draw_speaker_stage(
                        ui,
                        p,
                        loc::t("LEFT CHANNEL (L)", "SALURAN KIRI (L)"),
                        SKY,
                        sl,
                        left_active,
                    );
                },
                |ui| {
                    Self::draw_speaker_stage(
                        ui,
                        p,
                        loc::t("RIGHT CHANNEL (R)", "SALURAN KANAN (R)"),
                        VIOLET,
                        sr,
                        right_active,
                    );
                },
            );

            ui.add_space(14.0);

            // Responsive Channel Action Buttons (guaranteed race-free Stop button!)
            let mut next_mode: Option<SpeakerChannelMode> = None;
            let mut want_stop = false;
            let cur_mode = self.active_mode;
            let btn_defs = [
                (0u8, loc::t("Test Left (L)", "Tes Kiri (L)"), SKY),
                (1u8, loc::t("Test Right (R)", "Tes Kanan (R)"), VIOLET),
                (2u8, loc::t("Test Both (Stereo)", "Tes Keduanya (Stereo)"), EMERALD),
                (3u8, loc::t("Auto (L -> R -> L+R)", "Otomatis (L -> R -> L+R)"), AMBER),
                (4u8, loc::t("■ Stop Audio", "■ Hentikan Audio"), ROSE),
            ];
            responsive_cards_grid(ui, &btn_defs, 145.0, 5, 8.0, 38.0, |ui, _, &(id, lbl, col), _| {
                let w = ui.available_width();
                match id {
                    0 => {
                        if accent_button(
                            ui,
                            lbl,
                            col,
                            is_playing && cur_mode == Some(SpeakerChannelMode::Left),
                            p.dark,
                            Vec2::new(w, 38.0),
                        )
                        .clicked()
                        {
                            next_mode = Some(SpeakerChannelMode::Left);
                        }
                    }
                    1 => {
                        if accent_button(
                            ui,
                            lbl,
                            col,
                            is_playing && cur_mode == Some(SpeakerChannelMode::Right),
                            p.dark,
                            Vec2::new(w, 38.0),
                        )
                        .clicked()
                        {
                            next_mode = Some(SpeakerChannelMode::Right);
                        }
                    }
                    2 => {
                        if accent_button(
                            ui,
                            lbl,
                            col,
                            is_playing && cur_mode == Some(SpeakerChannelMode::Both),
                            p.dark,
                            Vec2::new(w, 38.0),
                        )
                        .clicked()
                        {
                            next_mode = Some(SpeakerChannelMode::Both);
                        }
                    }
                    3 => {
                        if accent_button(
                            ui,
                            lbl,
                            col,
                            is_playing && cur_mode == Some(SpeakerChannelMode::Alternating),
                            p.dark,
                            Vec2::new(w, 38.0),
                        )
                        .clicked()
                        {
                            next_mode = Some(SpeakerChannelMode::Alternating);
                        }
                    }
                    _ => {
                        if is_playing {
                            if solid_button(ui, lbl, ROSE, Vec2::new(w, 38.0)).clicked() {
                                want_stop = true;
                            }
                        } else {
                            let _ = accent_button(
                                ui,
                                lbl,
                                p.text_muted,
                                false,
                                p.dark,
                                Vec2::new(w, 38.0),
                            );
                        }
                    }
                }
            });

            if let Some(m) = next_mode {
                self.start_channel(m, diag);
            } else if want_stop {
                self.stop();
            }
        });

        ui.add_space(12.0);

        // --- Prior-Style Bottom 2-Column Split: Tone & Volume | Confirmation Checklist ---
        let mut check_changed = false;
        let mut tone_changed = None;
        let mut vol_changed = false;

        weighted_two_col(
            ui,
            1.2,
            1.0,
            680.0,
            14.0,
            |ui| {
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.label(
                        RichText::new(loc::t("Test Tone & Volume Settings", "Pengaturan Nada Uji & Volume"))
                            .size(14.5)
                            .strong()
                            .color(p.text_primary),
                    );
                    ui.add_space(8.0);

                    let tones = [
                        (
                            TestToneType::MusicalChime,
                            loc::t("Musical Chime (Pleasant)", "Chime Musikal (Nyaman)"),
                        ),
                        (
                            TestToneType::PureSine440,
                            loc::t("Sine Wave 440 Hz (Standard)", "Gelombang Sinus 440 Hz"),
                        ),
                        (
                            TestToneType::FrequencySweep,
                            loc::t("Frequency Sweep (220-3520 Hz)", "Sweep Frekuensi (220-3520 Hz)"),
                        ),
                        (
                            TestToneType::DeepBass110,
                            loc::t("Deep Bass Test (110 Hz)", "Tes Bass Dalam (110 Hz)"),
                        ),
                        (
                            TestToneType::PinkNoise,
                            loc::t("Pink Noise (Acoustic)", "Pink Noise (Akustik)"),
                        ),
                    ];
                    let cur_tone_lbl = tones
                        .iter()
                        .find(|(t, _)| *t == self.tone)
                        .map(|(_, l)| *l)
                        .unwrap_or("Musical Chime");

                    ui.label(
                        RichText::new(loc::t("Test Signal Type", "Jenis Sinyal Uji"))
                            .size(12.0)
                            .color(p.text_muted),
                    );
                    egui::ComboBox::from_id_salt("speaker_tone_combo")
                        .selected_text(cur_tone_lbl)
                        .width((ui.available_width() - 8.0).max(160.0))
                        .show_ui(ui, |ui| {
                            for (t, lbl) in tones {
                                if ui.selectable_label(self.tone == t, lbl).clicked() {
                                    tone_changed = Some(t);
                                }
                            }
                        });

                    ui.add_space(10.0);
                    ui.horizontal(|ui| {
                        ui.label(
                            RichText::new(loc::t("Test Output Volume", "Volume Output Tes"))
                                .size(12.0)
                                .color(p.text_muted),
                        );
                        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                            ui.label(
                                RichText::new(format!("{:.0}%", self.volume * 100.0))
                                    .strong()
                                    .color(SKY),
                            );
                        });
                    });
                    ui.spacing_mut().slider_width = (ui.available_width() - 8.0).max(120.0);
                    if ui
                        .add(egui::Slider::new(&mut self.volume, 0.05..=1.0).show_value(false))
                        .changed()
                    {
                        vol_changed = true;
                    }
                });
            },
            |ui| {
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.label(
                        RichText::new(loc::t("Speaker Test Confirmation", "Konfirmasi Tes Speaker"))
                            .size(14.5)
                            .strong()
                            .color(p.text_primary),
                    );
                    ui.label(
                        RichText::new(loc::t(
                            "Check each channel that sounds clear without distortion:",
                            "Centang saluran yang terdengar jernih tanpa distorsi:",
                        ))
                        .size(12.0)
                        .color(p.text_muted),
                    );
                    ui.add_space(10.0);
                    ui.horizontal_wrapped(|ui| {
                        check_changed |= ui
                            .checkbox(&mut self.left_ok, loc::t("Left (L) OK", "Kiri (L) OK"))
                            .changed();
                        check_changed |= ui
                            .checkbox(&mut self.right_ok, loc::t("Right (R) OK", "Kanan (R) OK"))
                            .changed();
                        check_changed |= ui
                            .checkbox(&mut self.stereo_ok, loc::t("Stereo OK", "Stereo OK"))
                            .changed();
                    });
                    if self.left_ok && self.right_ok && self.stereo_ok {
                        ui.add_space(8.0);
                        status_pill(
                            ui,
                            loc::t("ALL CHANNELS PASSED", "SEMUA SALURAN LULUS"),
                            GREEN,
                            p.dark,
                        );
                    }
                });
            },
        );

        if let Some(t) = tone_changed {
            self.tone = t;
            self.service.set_tone(t);
        }
        if vol_changed {
            self.service.set_volume(self.volume);
        }
        if check_changed {
            self.sync_verdict(diag);
        }
    }

    fn draw_speaker_stage(
        ui: &mut Ui,
        p: &ThemePalette,
        label: &str,
        accent: Color32,
        level: f32,
        active: bool,
    ) {
        sub_card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.horizontal(|ui| {
                ui.label(
                    RichText::new(label)
                        .size(12.0)
                        .strong()
                        .color(p.text_secondary),
                );
                ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                    let badge = if active {
                        loc::t("ACTIVE", "AKTIF")
                    } else {
                        loc::t("IDLE", "DIAM")
                    };
                    status_pill(ui, badge, if active { accent } else { p.text_muted }, p.dark);
                });
            });

            let (rect, _) =
                ui.allocate_exact_size(Vec2::new(ui.available_width(), 120.0), Sense::hover());
            let painter = ui.painter();
            let c = rect.center();
            let base_r = 30.0 + level * 9.0;

            if active || level > 0.02 {
                let time = ui.input(|i| i.time) as f32;
                for ring in 0..3 {
                    let phase = ((time * 1.8 + ring as f32 * 0.33) % 1.0).clamp(0.0, 1.0);
                    let r = base_r + phase * 28.0;
                    let alpha = ((1.0 - phase) * (130.0 * level.max(0.25))) as u8;
                    painter.circle_stroke(c, r, Stroke::new(2.0, with_alpha(accent, alpha)));
                }
            }

            painter.circle(
                c,
                base_r,
                with_alpha(accent, if active { 45 } else { 18 }),
                Stroke::new(2.2, if active { accent } else { p.border_strong }),
            );
            painter.circle(
                c,
                base_r * 0.56,
                if p.dark {
                    Color32::from_rgb(20, 27, 38)
                } else {
                    Color32::from_rgb(236, 242, 249)
                },
                Stroke::new(1.5, if active { accent } else { p.border }),
            );
            painter.circle_filled(
                c,
                base_r * 0.22,
                if active { accent } else { p.text_muted },
            );

            let (vu_rect, _) =
                ui.allocate_exact_size(Vec2::new(ui.available_width(), 18.0), Sense::hover());
            let painter = ui.painter();
            let segs = 24;
            let gap = 2.5;
            let seg_w = (vu_rect.width() - gap * (segs - 1) as f32) / segs as f32;
            let lit = (level.clamp(0.0, 1.0) * segs as f32).round() as usize;
            for i in 0..segs {
                let x = vu_rect.left() + i as f32 * (seg_w + gap);
                let r = Rect::from_min_size(
                    Pos2::new(x, vu_rect.top()),
                    Vec2::new(seg_w.max(2.0), vu_rect.height()),
                );
                let col = if i < lit {
                    if i >= 20 {
                        ROSE
                    } else if i >= 15 {
                        AMBER
                    } else {
                        accent
                    }
                } else if p.dark {
                    Color32::from_rgb(31, 40, 56)
                } else {
                    Color32::from_rgb(225, 232, 241)
                };
                painter.rect_filled(r, CornerRadius::same(3), col);
            }

            let db = if level > 0.001 {
                (20.0 * level.log10()).clamp(-60.0, 0.0)
            } else {
                -60.0
            };
            painter.text(
                Pos2::new(vu_rect.right() - 4.0, vu_rect.top() - 10.0),
                Align2::RIGHT_BOTTOM,
                format!("{db:.1} dB"),
                FontId::monospace(11.0),
                p.text_muted,
            );
        });
    }
}

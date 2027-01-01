use crate::loc;
use crate::models::{BatteryReportData, ModuleKey, TestStatus};
use crate::services::battery;
use crate::state::DiagnosticState;
use crate::ui::icons::{paint_smooth_arc, paint_smooth_ring, IconKind};
use crate::ui::theme::{with_alpha, ThemePalette, AMBER, EMERALD, GREEN, ROSE, SKY, VIOLET};
use crate::ui::widgets::{
    card_frame, format_duration_hm, page_header, responsive_cards_grid, solid_button, status_pill,
    sub_card_frame, weighted_two_col,
};
use egui::{
    Align2, Color32, CornerRadius, FontId, Pos2, Rect, RichText, Sense, Shape, Stroke, StrokeKind,
    Ui, Vec2,
};
use std::f32::consts::{FRAC_PI_2, TAU};
use std::sync::mpsc::{self, Receiver};

pub struct BatteryView {
    pub data: Option<BatteryReportData>,
    pub loading: bool,
    pub rx: Option<Receiver<BatteryReportData>>,
    pub export_rx: Option<Receiver<Option<std::path::PathBuf>>>,
    pub export_msg: Option<String>,
}

impl Default for BatteryView {
    fn default() -> Self {
        Self {
            data: None,
            loading: false,
            rx: None,
            export_rx: None,
            export_msg: None,
        }
    }
}

impl BatteryView {
    pub fn trigger_load(&mut self, ctx: &egui::Context) {
        if self.loading {
            return;
        }
        self.loading = true;
        let (tx, rx) = mpsc::channel();
        self.rx = Some(rx);
        let ctx = ctx.clone();
        std::thread::spawn(move || {
            let rep = battery::load_full_report();
            let _ = tx.send(rep);
            ctx.request_repaint();
        });
    }

    pub fn poll(&mut self, diag: &mut DiagnosticState) -> Option<String> {
        if let Some(rx) = &self.export_rx {
            if let Ok(path_opt) = rx.try_recv() {
                self.export_rx = None;
                self.export_msg = match path_opt {
                    Some(p) => Some(format!(
                        "{}: {}",
                        loc::t("HTML Report exported to", "Laporan HTML diekspor ke"),
                        p.display()
                    )),
                    None => Some(
                        loc::t("Failed to export HTML report.", "Gagal mengekspor laporan HTML.")
                            .into(),
                    ),
                };
            }
        }

        let mut quick_badge = None;
        if let Some(rx) = &self.rx {
            if let Ok(rep) = rx.try_recv() {
                self.loading = false;
                self.rx = None;
                let live = &rep.live;
                if !live.has_battery {
                    diag.update(
                        ModuleKey::Battery,
                        TestStatus::Warning,
                        loc::t("Desktop / No Battery", "Desktop / Tanpa Baterai"),
                        Some(loc::t("AC Power Only", "Daya Listrik AC").into()),
                        Some(100.0),
                    );
                    quick_badge = Some(loc::t("Battery: AC / Desktop", "Baterai: AC / Desktop").into());
                } else {
                    let h = live.health_percent();
                    let status = if h >= 80.0 {
                        TestStatus::Passed
                    } else if h >= 60.0 {
                        TestStatus::Warning
                    } else {
                        TestStatus::Failed
                    };
                    let detail = format!(
                        "{}% {} • {:.0} / {:.0} mWh • {} {}",
                        live.charge_percent,
                        if live.is_charging {
                            loc::t("Charging", "Mengisi")
                        } else if live.is_ac_online {
                            "AC"
                        } else {
                            loc::t("Battery", "Baterai")
                        },
                        live.full_charge_capacity_mwh,
                        live.design_capacity_mwh,
                        live.cycle_count,
                        loc::t("cycles", "siklus")
                    );
                    diag.update(
                        ModuleKey::Battery,
                        status,
                        format!("{h:.0}% Health"),
                        Some(detail),
                        Some(h as f32),
                    );
                    quick_badge = Some(format!(
                        "{}: {}% (Health {h:.0}%)",
                        loc::t("Battery", "Baterai"),
                        live.charge_percent
                    ));
                }
                self.data = Some(rep);
            }
        }
        quick_badge
    }

    pub fn show(&mut self, ui: &mut Ui, p: &ThemePalette, _diag: &mut DiagnosticState) {
        if self.data.is_none() && !self.loading {
            self.trigger_load(ui.ctx());
        }

        // Header + Right-aligned action buttons
        ui.horizontal_wrapped(|ui| {
            page_header(
                ui,
                p,
                IconKind::Battery,
                GREEN,
                loc::t("Battery & Health Analytics", "Baterai & Analitik Kesehatan"),
                loc::t(
                    "Interactive analytics equivalent to powercfg /batteryreport: health ring, wear level, capacity history & HTML export.",
                    "Statistik interaktif setara powercfg /batteryreport: ring kesehatan, tingkat aus, riwayat kapasitas & ekspor HTML.",
                ),
            );
            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                if solid_button(
                    ui,
                    if self.loading {
                        loc::t("Analyzing...", "Menganalisis...")
                    } else {
                        loc::t("Refresh", "Segarkan")
                    },
                    GREEN,
                    Vec2::new(112.0, 34.0),
                )
                .clicked()
                    && !self.loading
                {
                    self.trigger_load(ui.ctx());
                }
                if ui
                    .button(loc::t("Export HTML Report", "Ekspor Laporan HTML"))
                    .clicked()
                {
                    let (tx, rx) = mpsc::channel();
                    self.export_rx = Some(rx);
                    let ctx = ui.ctx().clone();
                    std::thread::spawn(move || {
                        let _ = tx.send(battery::export_html_report());
                        ctx.request_repaint();
                    });
                }
            });
        });

        if let Some(msg) = &self.export_msg {
            ui.add_space(6.0);
            ui.label(RichText::new(msg).color(EMERALD).size(12.0));
        }
        ui.add_space(12.0);

        let Some(rep) = self.data.clone() else {
            card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal(|ui| {
                    ui.spinner();
                    ui.label(loc::t(
                        "Collecting live battery telemetry & Windows powercfg history...",
                        "Mengambil telemetri baterai live & riwayat powercfg Windows...",
                    ));
                });
            });
            return;
        };

        let live = &rep.live;
        if !live.has_battery {
            card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.label(
                    RichText::new(loc::t(
                        "No internal battery detected (Desktop PC or battery removed).",
                        "Tidak ada baterai internal terdeteksi (PC Desktop atau baterai dilepas).",
                    ))
                    .size(15.0)
                    .strong()
                    .color(AMBER),
                );
            });
            return;
        }

        let health = live.health_percent();
        let wear = live.wear_level_percent();
        let health_col = if health >= 80.0 {
            GREEN
        } else if health >= 60.0 {
            AMBER
        } else {
            ROSE
        };
        let health_grade = if health >= 85.0 {
            loc::t("Excellent", "Sangat Sehat")
        } else if health >= 70.0 {
            loc::t("Good", "Baik")
        } else if health >= 55.0 {
            loc::t("Fair / Aging", "Mulai Menurun")
        } else {
            loc::t("Replace Soon", "Perlu Diganti")
        };

        // --- Prior-Style 2-Column Hero Row: Left = Smooth Ring + Specs | Right = Live Charge Bar + Mini Metrics ---
        weighted_two_col(
            ui,
            1.0,
            1.45,
            780.0,
            14.0,
            |ui| {
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.set_min_height(198.0);
                    let inner_w = ui.available_width();
                    let ring_side_by_side = inner_w >= 310.0;

                    let draw_smooth_gauge = |ui: &mut Ui| {
                        let (rect, _) = ui.allocate_exact_size(Vec2::splat(154.0), Sense::hover());
                        let painter = ui.painter();
                        let c = rect.center();
                        let r = 62.0;
                        let thickness = 13.0;

                        // 144-segment ultra-smooth circular track
                        let track_col = if p.dark {
                            Color32::from_rgb(33, 43, 60)
                        } else {
                            Color32::from_rgb(224, 232, 241)
                        };
                        paint_smooth_ring(painter, c, r, thickness, track_col);

                        // Soft glow ring behind progress arc
                        let sweep = ((health / 100.0).clamp(0.01, 1.0) as f32) * TAU;
                        paint_smooth_arc(
                            painter,
                            c,
                            r,
                            -FRAC_PI_2,
                            -FRAC_PI_2 + sweep,
                            thickness + 5.0,
                            with_alpha(health_col, 32),
                        );

                        // Crisp 180-segment progress arc with rounded endcaps
                        paint_smooth_arc(
                            painter,
                            c,
                            r,
                            -FRAC_PI_2,
                            -FRAC_PI_2 + sweep,
                            thickness,
                            health_col,
                        );

                        painter.text(
                            Pos2::new(c.x, c.y - 8.0),
                            Align2::CENTER_CENTER,
                            format!("{health:.1}%"),
                            FontId::proportional(23.0),
                            p.text_primary,
                        );
                        painter.text(
                            Pos2::new(c.x, c.y + 15.0),
                            Align2::CENTER_CENTER,
                            health_grade,
                            FontId::proportional(11.0),
                            health_col,
                        );
                    };

                    let draw_specs = |ui: &mut Ui| {
                        ui.vertical(|ui| {
                            ui.spacing_mut().item_spacing.y = 8.0;
                            ui.label(
                                RichText::new(loc::t("BATTERY HEALTH", "KESEHATAN BATERAI"))
                                    .size(11.0)
                                    .strong()
                                    .color(p.text_muted),
                            );
                            let rows = [
                                (
                                    loc::t("Design Cap.", "Desain"),
                                    format!("{:.0} mWh", live.design_capacity_mwh),
                                    p.text_primary,
                                ),
                                (
                                    loc::t("Full Charge", "Penuh"),
                                    format!("{:.0} mWh", live.full_charge_capacity_mwh),
                                    GREEN,
                                ),
                                (
                                    loc::t("Wear Level", "Aus"),
                                    format!("{wear:.1}%"),
                                    if wear > 30.0 { ROSE } else if wear > 15.0 { AMBER } else { EMERALD },
                                ),
                                (
                                    loc::t("Cycle Count", "Siklus"),
                                    if live.cycle_count > 0 {
                                        format!("{}x", live.cycle_count)
                                    } else {
                                        "-".into()
                                    },
                                    VIOLET,
                                ),
                            ];
                            for (k, v, col) in rows {
                                ui.horizontal(|ui| {
                                    ui.label(RichText::new(k).size(12.0).color(p.text_secondary));
                                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                                        ui.label(RichText::new(v).size(12.5).strong().color(col));
                                    });
                                });
                            }
                        });
                    };

                    if ring_side_by_side {
                        ui.horizontal_centered(|ui| {
                            draw_smooth_gauge(ui);
                            ui.add_space(12.0);
                            draw_specs(ui);
                        });
                    } else {
                        ui.vertical_centered(|ui| draw_smooth_gauge(ui));
                        ui.add_space(10.0);
                        draw_specs(ui);
                    }
                });
            },
            |ui| {
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.set_min_height(198.0);

                    ui.horizontal_wrapped(|ui| {
                        ui.vertical(|ui| {
                            ui.spacing_mut().item_spacing.y = 2.0;
                            ui.label(
                                RichText::new(&live.name)
                                    .size(17.0)
                                    .strong()
                                    .color(p.text_primary),
                            );
                            ui.label(
                                RichText::new(format!(
                                    "{}: {}  •  S/N: {}  •  {}: {}",
                                    loc::t("Mfg", "Produsen"),
                                    live.manufacturer,
                                    live.serial_number,
                                    loc::t("Chem", "Kimia"),
                                    live.chemistry
                                ))
                                .size(11.5)
                                .color(p.text_muted),
                            );
                        });
                        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                            let st_txt = if live.is_charging {
                                loc::t("Charging (AC)", "Mengisi (AC)")
                            } else if live.is_ac_online {
                                loc::t("Plugged In (AC)", "Terhubung AC")
                            } else {
                                loc::t("On Battery (DC)", "Baterai (DC)")
                            };
                            status_pill(
                                ui,
                                st_txt,
                                if live.is_charging { SKY } else { GREEN },
                                p.dark,
                            );
                        });
                    });

                    ui.add_space(12.0);

                    // Prior-Style Tall 30px Green Charge Bar with Centered Overlay + Big XX% Readout
                    ui.horizontal(|ui| {
                        let bar_w = (ui.available_width() - 82.0).max(120.0);
                        let (bar_rect, _) =
                            ui.allocate_exact_size(Vec2::new(bar_w, 30.0), Sense::hover());
                        let bp = ui.painter();
                        bp.rect(
                            bar_rect,
                            CornerRadius::same(8),
                            if p.dark {
                                Color32::from_rgb(28, 37, 52)
                            } else {
                                Color32::from_rgb(225, 232, 241)
                            },
                            Stroke::new(1.2, p.border_strong),
                            StrokeKind::Inside,
                        );
                        let inner = bar_rect.shrink(3.0);
                        let frac = (live.charge_percent as f32 / 100.0).clamp(0.0, 1.0);
                        if frac > 0.01 {
                            let fill_col = if live.charge_percent <= 15 {
                                ROSE
                            } else if live.charge_percent <= 35 {
                                AMBER
                            } else {
                                GREEN
                            };
                            let fill_r = Rect::from_min_size(
                                inner.min,
                                Vec2::new(inner.width() * frac, inner.height()),
                            );
                            bp.rect_filled(fill_r, CornerRadius::same(5), fill_col);
                        }
                        let overlay_txt = if live.remaining_capacity_mwh > 0.0 {
                            format!(
                                "{}%  •  {:.0} mWh {}",
                                live.charge_percent,
                                live.remaining_capacity_mwh,
                                loc::t("remaining", "tersisa")
                            )
                        } else {
                            format!("{}%", live.charge_percent)
                        };
                        bp.text(
                            bar_rect.center(),
                            Align2::CENTER_CENTER,
                            overlay_txt,
                            FontId::proportional(12.0),
                            Color32::WHITE,
                        );

                        ui.add_space(8.0);
                        ui.label(
                            RichText::new(format!("{}%", live.charge_percent))
                                .size(24.0)
                                .strong()
                                .color(p.text_primary),
                        );
                    });

                    ui.add_space(12.0);

                    // 4 Live Telemetry Mini-Metrics
                    let power_str = if live.power_rate_watts.abs() > 0.05 {
                        format!("{:+.1} W", live.power_rate_watts)
                    } else {
                        "0.0 W".into()
                    };
                    let rem_str = live
                        .estimated_remaining
                        .map(format_duration_hm)
                        .unwrap_or_else(|| {
                            if live.is_ac_online {
                                "AC".into()
                            } else {
                                "-".into()
                            }
                        });
                    let minis = [
                        (
                            loc::t("VOLTAGE", "TEGANGAN"),
                            if live.voltage_volts > 0.1 {
                                format!("{:.2} V", live.voltage_volts)
                            } else {
                                "-".into()
                            },
                            SKY,
                        ),
                        (loc::t("POWER RATE", "LAJU DAYA"), power_str, AMBER),
                        (loc::t("EST. TIME", "ESTIMASI"), rem_str, GREEN),
                        (
                            loc::t("REMAINING", "TERSISA"),
                            if live.remaining_capacity_mwh > 0.0 {
                                format!("{:.0} mWh", live.remaining_capacity_mwh)
                            } else {
                                "-".into()
                            },
                            VIOLET,
                        ),
                    ];
                    responsive_cards_grid(ui, &minis, 115.0, 4, 8.0, 56.0, |ui, _, (lbl, val, col), _| {
                        sub_card_frame(p).show(ui, |ui| {
                            ui.set_min_size(Vec2::new(ui.available_width(), 32.0));
                            ui.label(RichText::new(*lbl).size(10.0).strong().color(p.text_muted));
                            ui.label(RichText::new(val).size(14.0).strong().color(*col));
                        });
                    });
                });
            },
        );

        ui.add_space(12.0);

        // --- Interactive Capacity History Chart ---
        if !rep.capacity_history.is_empty() {
            card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal_wrapped(|ui| {
                    ui.label(
                        RichText::new(loc::t(
                            "Battery Capacity History (Hover to Inspect)",
                            "Riwayat Kapasitas Baterai (Arahkan Kursor untuk Detail)",
                        ))
                        .size(15.0)
                        .strong()
                        .color(p.text_primary),
                    );
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        status_pill(ui, loc::t("Full Charge", "Kapasitas Penuh"), GREEN, p.dark);
                        status_pill(ui, loc::t("Design Cap.", "Desain"), SKY, p.dark);
                    });
                });
                ui.add_space(8.0);
                self.draw_capacity_chart(ui, p, &rep);
            });
            ui.add_space(12.0);
        }

        // --- Bottom 2-Column Split: Runtime Estimates | Recent Power Usage ---
        weighted_two_col(
            ui,
            1.0,
            1.0,
            680.0,
            12.0,
            |ui| self.draw_runtime_estimates(ui, p, &rep),
            |ui| self.draw_recent_usage(ui, p, &rep),
        );
    }

    fn draw_capacity_chart(&self, ui: &mut Ui, p: &ThemePalette, rep: &BatteryReportData) {
        let hist = &rep.capacity_history;
        let (rect, resp) =
            ui.allocate_exact_size(Vec2::new(ui.available_width(), 200.0), Sense::hover());
        let painter = ui.painter();

        painter.rect(
            rect,
            CornerRadius::same(10),
            p.bg_card_alt,
            Stroke::new(1.0, p.border),
            StrokeKind::Inside,
        );

        let plot = rect.shrink2(Vec2::new(56.0, 24.0));
        let max_cap = hist
            .iter()
            .map(|h| h.design_capacity_mwh.max(h.full_charge_capacity_mwh))
            .fold(1000.0f64, f64::max)
            * 1.08;

        for step in 0..=4 {
            let frac = step as f32 / 4.0;
            let y = plot.bottom() - frac * plot.height();
            painter.line_segment(
                [Pos2::new(plot.left(), y), Pos2::new(plot.right(), y)],
                Stroke::new(0.8, with_alpha(p.border_strong, 95)),
            );
            let mwh = (max_cap * frac as f64).round();
            painter.text(
                Pos2::new(plot.left() - 6.0, y),
                Align2::RIGHT_CENTER,
                format!("{:.0}k", mwh / 1000.0),
                FontId::monospace(10.0),
                p.text_muted,
            );
        }

        let n = hist.len();
        let x_of = |i: usize| -> f32 {
            if n <= 1 {
                plot.center().x
            } else {
                plot.left() + (i as f32 / (n - 1) as f32) * plot.width()
            }
        };
        let y_of = |val: f64| -> f32 {
            let f = (val / max_cap).clamp(0.0, 1.0) as f32;
            plot.bottom() - f * plot.height()
        };

        let design_pts: Vec<Pos2> = hist
            .iter()
            .enumerate()
            .map(|(i, h)| Pos2::new(x_of(i), y_of(h.design_capacity_mwh)))
            .collect();
        let full_pts: Vec<Pos2> = hist
            .iter()
            .enumerate()
            .map(|(i, h)| Pos2::new(x_of(i), y_of(h.full_charge_capacity_mwh)))
            .collect();

        if design_pts.len() >= 2 {
            painter.add(Shape::line(design_pts, Stroke::new(1.5, with_alpha(SKY, 180))));
        }
        if full_pts.len() >= 2 {
            for w in full_pts.windows(2) {
                let quad = vec![
                    w[0],
                    w[1],
                    Pos2::new(w[1].x, plot.bottom()),
                    Pos2::new(w[0].x, plot.bottom()),
                ];
                painter.add(Shape::convex_polygon(
                    quad,
                    with_alpha(GREEN, 28),
                    Stroke::NONE,
                ));
            }
            painter.add(Shape::line(full_pts.clone(), Stroke::new(2.4, GREEN)));
        }

        if let (Some(first), Some(last)) = (hist.first(), hist.last()) {
            painter.text(
                Pos2::new(plot.left(), rect.bottom() - 6.0),
                Align2::LEFT_BOTTOM,
                &first.date,
                FontId::monospace(10.0),
                p.text_muted,
            );
            painter.text(
                Pos2::new(plot.right(), rect.bottom() - 6.0),
                Align2::RIGHT_BOTTOM,
                &last.date,
                FontId::monospace(10.0),
                p.text_muted,
            );
        }

        if let Some(hover_pos) = resp.hover_pos() {
            if plot.contains(hover_pos) && n > 0 {
                let norm = ((hover_pos.x - plot.left()) / plot.width().max(1.0)).clamp(0.0, 1.0);
                let idx = ((norm * (n - 1) as f32).round() as usize).min(n - 1);
                let h = &hist[idx];
                let pt = full_pts[idx];

                painter.line_segment(
                    [Pos2::new(pt.x, plot.top()), Pos2::new(pt.x, plot.bottom())],
                    Stroke::new(1.0, with_alpha(p.text_secondary, 140)),
                );
                painter.circle_filled(pt, 5.0, GREEN);
                painter.circle_stroke(pt, 7.0, Stroke::new(1.5, Color32::WHITE));

                let tip = format!(
                    "{}\nFull: {:.0} mWh ({:.1}%)\nDesign: {:.0} mWh",
                    h.date,
                    h.full_charge_capacity_mwh,
                    h.health_percent(),
                    h.design_capacity_mwh
                );
                let galley =
                    painter.layout_no_wrap(tip, FontId::proportional(11.5), p.text_primary);
                let box_sz = galley.size() + Vec2::new(16.0, 12.0);
                let bx = if pt.x + box_sz.x + 14.0 < plot.right() {
                    pt.x + 10.0
                } else {
                    (pt.x - box_sz.x - 10.0).max(plot.left())
                };
                let by = (pt.y - box_sz.y * 0.5).clamp(plot.top(), plot.bottom() - box_sz.y);
                let tip_rect = Rect::from_min_size(Pos2::new(bx, by), box_sz);
                painter.rect(
                    tip_rect,
                    CornerRadius::same(8),
                    p.bg_card,
                    Stroke::new(1.0, p.border_strong),
                    StrokeKind::Inside,
                );
                painter.galley(tip_rect.min + Vec2::new(8.0, 6.0), galley, p.text_primary);
            }
        }
    }

    fn draw_runtime_estimates(&self, ui: &mut Ui, p: &ThemePalette, rep: &BatteryReportData) {
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(
                RichText::new(loc::t(
                    "Battery Life Estimates",
                    "Estimasi Daya Tahan Baterai",
                ))
                .size(14.5)
                .strong()
                .color(p.text_primary),
            );
            ui.add_space(8.0);
            let e = &rep.estimates;
            sub_card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal_wrapped(|ui| {
                    ui.label(
                        RichText::new(loc::t(
                            "At Full Charge (Current)",
                            "Saat Penuh (Sekarang)",
                        ))
                        .color(p.text_secondary),
                    );
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        ui.label(
                            RichText::new(format!(
                                "{} {}  |  {} Standby",
                                format_duration_hm(e.full_charge_active),
                                loc::t("Active", "Aktif"),
                                format_duration_hm(e.full_charge_standby),
                            ))
                            .strong()
                            .color(GREEN),
                        );
                    });
                });
            });
            ui.add_space(6.0);
            sub_card_frame(p).show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal_wrapped(|ui| {
                    ui.label(
                        RichText::new(loc::t("At Design Capacity (New)", "Saat Baru (Desain)"))
                            .color(p.text_secondary),
                    );
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        ui.label(
                            RichText::new(format!(
                                "{} {}  |  {} Standby",
                                format_duration_hm(e.design_active),
                                loc::t("Active", "Aktif"),
                                format_duration_hm(e.design_standby),
                            ))
                            .strong()
                            .color(SKY),
                        );
                    });
                });
            });
        });
    }

    fn draw_recent_usage(&self, ui: &mut Ui, p: &ThemePalette, rep: &BatteryReportData) {
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.label(
                RichText::new(loc::t("Recent Power Usage", "Riwayat Penggunaan Daya"))
                    .size(14.5)
                    .strong()
                    .color(p.text_primary),
            );
            ui.add_space(8.0);
            if rep.recent_usage.is_empty() {
                ui.label(RichText::new("-").color(p.text_muted));
            } else {
                for u in rep.recent_usage.iter().rev().take(6) {
                    ui.horizontal(|ui| {
                        ui.label(
                            RichText::new(&u.timestamp)
                                .monospace()
                                .size(11.0)
                                .color(p.text_muted),
                        );
                        ui.label(RichText::new(&u.entry_type).size(12.0).color(p.text_primary));
                        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                            status_pill(
                                ui,
                                &format!(
                                    "{:.0}% ({})",
                                    u.percent(),
                                    if u.is_ac { "AC" } else { "DC" }
                                ),
                                if u.is_ac { SKY } else { GREEN },
                                p.dark,
                            );
                        });
                    });
                    ui.add_space(2.0);
                }
            }
        });
    }
}

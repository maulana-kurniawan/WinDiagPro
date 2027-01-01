use crate::loc;
use crate::models::{ModuleKey, SystemOverviewInfo, TestStatus};
use crate::state::DiagnosticState;
use crate::ui::icons::{paint_icon, IconKind};
use crate::ui::theme::{
    with_alpha, ThemePalette, AMBER, CYAN, EMERALD, GREEN, PINK, SKY, TEAL, VIOLET,
};
use crate::ui::widgets::{
    card_frame, progress_bar, responsive_cards_grid, solid_button, status_color, status_pill,
};
use egui::{
    Align, Color32, CornerRadius, Frame, Label, Layout, Margin, Pos2, Rect, RichText, Sense, Stroke,
    StrokeKind, TextureHandle, Ui, Vec2,
};

pub struct DashboardView {
    pub quick_scanning: bool,
    pub quick_scan_progress: f32,
}

impl Default for DashboardView {
    fn default() -> Self {
        Self {
            quick_scanning: false,
            quick_scan_progress: 0.0,
        }
    }
}

pub enum DashboardAction {
    None,
    Navigate(ModuleKey),
    StartQuickScan,
}

fn module_icon(key: ModuleKey) -> IconKind {
    match key {
        ModuleKey::Dashboard => IconKind::Home,
        ModuleKey::Speaker => IconKind::Speaker,
        ModuleKey::Microphone => IconKind::Microphone,
        ModuleKey::Camera => IconKind::Camera,
        ModuleKey::Keyboard => IconKind::Keyboard,
        ModuleKey::Touchpad => IconKind::Touchpad,
        ModuleKey::Battery => IconKind::Battery,
        ModuleKey::Storage => IconKind::Storage,
        ModuleKey::Fan => IconKind::Fan,
    }
}

fn module_accent(key: ModuleKey) -> Color32 {
    match key {
        ModuleKey::Speaker => SKY,
        ModuleKey::Microphone => TEAL,
        ModuleKey::Camera => VIOLET,
        ModuleKey::Keyboard => EMERALD,
        ModuleKey::Battery => GREEN,
        ModuleKey::Storage => AMBER,
        ModuleKey::Fan => CYAN,
        ModuleKey::Touchpad => PINK,
        ModuleKey::Dashboard => SKY,
    }
}

impl DashboardView {
    pub fn show(
        &mut self,
        ui: &mut Ui,
        p: &ThemePalette,
        sys: &SystemOverviewInfo,
        diag: &DiagnosticState,
        logo_tex: Option<&TextureHandle>,
        battery_quick: &str,
        storage_quick: &str,
    ) -> DashboardAction {
        let mut action = DashboardAction::None;
        let avail_w = ui.available_width();

        // --- Prior-Style Deep Navy Hero Banner ---
        let hero_frame = Frame::NONE
            .fill(p.hero_top)
            .stroke(Stroke::new(1.0, p.hero_border))
            .corner_radius(CornerRadius::same(14))
            .inner_margin(Margin::same(18));

        hero_frame.show(ui, |ui| {
            ui.set_width(ui.available_width());
            let wide = avail_w >= 680.0;

            let title_text = if sys.model != "-" && !sys.model.is_empty() {
                if !sys.manufacturer.is_empty()
                    && sys.manufacturer != "Windows PC"
                    && !sys
                        .model
                        .to_ascii_lowercase()
                        .contains(&sys.manufacturer.to_ascii_lowercase())
                {
                    format!("{} {}", sys.manufacturer, sys.model)
                } else {
                    sys.model.clone()
                }
            } else {
                sys.device_name.clone()
            };

            let render_info = |ui: &mut Ui| {
                ui.horizontal(|ui| {
                    if let Some(tex) = logo_tex {
                        let (rect, _) = ui.allocate_exact_size(Vec2::splat(52.0), Sense::hover());
                        ui.painter().image(
                            tex.id(),
                            rect,
                            Rect::from_min_max(Pos2::ZERO, Pos2::new(1.0, 1.0)),
                            Color32::WHITE,
                        );
                    }
                    ui.add_space(6.0);
                    ui.vertical(|ui| {
                        ui.spacing_mut().item_spacing.y = 4.0;
                        ui.horizontal_wrapped(|ui| {
                            ui.label(
                                RichText::new(&title_text)
                                    .size(21.0)
                                    .strong()
                                    .color(p.text_primary),
                            );
                            status_pill(ui, &sys.os_version, EMERALD, p.dark);
                        });
                        ui.label(
                            RichText::new(format!(
                                "{}  •  {}  •  {}",
                                sys.cpu_name, sys.gpu_name, sys.ram_summary
                            ))
                            .size(12.5)
                            .color(p.text_secondary),
                        );
                        ui.add_space(2.0);
                        ui.horizontal_wrapped(|ui| {
                            let checked = diag.checked_count();
                            let chk_lbl = if loc::is_id() {
                                format!("{checked} / 8 Modul Diperiksa")
                            } else {
                                format!("{checked} / 8 Modules Checked")
                            };
                            status_pill(ui, &chk_lbl, SKY, p.dark);
                            status_pill(ui, battery_quick, GREEN, p.dark);
                            status_pill(ui, storage_quick, AMBER, p.dark);
                        });
                    });
                });
            };

            let mut render_scan_btn = |ui: &mut Ui| {
                let lbl = if self.quick_scanning {
                    loc::t("Scanning...", "Memindai...")
                } else {
                    loc::t("Quick Scan", "Scan Cepat")
                };
                if solid_button(ui, lbl, SKY, Vec2::new(140.0, 38.0)).clicked()
                    && !self.quick_scanning
                {
                    action = DashboardAction::StartQuickScan;
                }
            };

            if wide {
                ui.horizontal(|ui| {
                    ui.vertical(|ui| {
                        ui.set_max_width((ui.available_width() - 156.0).max(200.0));
                        render_info(ui);
                    });
                    ui.with_layout(Layout::right_to_left(Align::Center), |ui| {
                        render_scan_btn(ui);
                    });
                });
            } else {
                render_info(ui);
                ui.add_space(10.0);
                render_scan_btn(ui);
            }

            if self.quick_scanning || self.quick_scan_progress > 0.0 {
                ui.add_space(10.0);
                progress_bar(ui, p, self.quick_scan_progress / 100.0, SKY, 6.0);
            }
        });

        ui.add_space(16.0);

        ui.label(
            RichText::new(loc::t(
                "Hardware Diagnostics Suite",
                "Suite Diagnostik Hardware",
            ))
            .size(17.5)
            .strong()
            .color(p.text_primary),
        );
        ui.label(
            RichText::new(loc::t(
                "Select a module below to run interactive hardware tests or inspect real-time telemetry.",
                "Pilih modul di bawah untuk menjalankan tes interaktif atau melihat laporan kesehatan mendalam.",
            ))
            .size(12.5)
            .color(p.text_secondary),
        );
        ui.add_space(12.0);

        // --- Uniform Equal-Height Module Cards (Exact 148px height, 2-col desktop / 4-col ultrawide / 1-col narrow) ---
        const CARD_OUTER_H: f32 = 148.0;
        responsive_cards_grid(
            ui,
            &ModuleKey::ALL_MODULES,
            340.0,
            4,
            12.0,
            CARD_OUTER_H,
            |ui, _, &key, _| {
                if self.render_module_card(ui, p, diag, key, CARD_OUTER_H) {
                    action = DashboardAction::Navigate(key);
                }
            },
        );

        action
    }

    fn render_module_card(
        &self,
        ui: &mut Ui,
        p: &ThemePalette,
        diag: &DiagnosticState,
        key: ModuleKey,
        outer_h: f32,
    ) -> bool {
        let accent = module_accent(key);
        let summary = diag.get(key);
        let status = summary.map(|m| m.status).unwrap_or(TestStatus::Untested);
        let status_text = summary.map(|m| m.status_text.as_str()).unwrap_or("Ready");
        let detail_text = summary.map(|m| m.detail_text.as_str()).unwrap_or("");
        let progress = summary.map(|m| m.progress).unwrap_or(0.0);

        let card_id = ui.scope_id().with(("dash_card", key.as_str()));
        let was_hovered = ui
            .ctx()
            .data(|d| d.get_temp::<bool>(card_id).unwrap_or(false));

        let border_col = if was_hovered {
            with_alpha(accent, 195)
        } else {
            p.border
        };
        let fill_col = if was_hovered { p.bg_hover } else { p.bg_card };
        let inner_h = (outer_h - 32.0).max(96.0);

        let resp = card_frame(p)
            .fill(fill_col)
            .stroke(Stroke::new(if was_hovered { 1.4 } else { 1.0 }, border_col))
            .show(ui, |ui| {
                let inner_w = ui.available_width();
                ui.set_min_size(Vec2::new(inner_w, inner_h));
                ui.set_max_size(Vec2::new(inner_w, inner_h));

                // 1. Top Row: Icon + Title/Subtitle on left, Status Pill top-right (just like WinUI 3!)
                ui.horizontal(|ui| {
                    let (icon_rect, _) = ui.allocate_exact_size(Vec2::splat(38.0), Sense::hover());
                    ui.painter().rect(
                        icon_rect,
                        CornerRadius::same(10),
                        with_alpha(accent, if p.dark { 40 } else { 26 }),
                        Stroke::new(1.0, with_alpha(accent, 85)),
                        StrokeKind::Inside,
                    );
                    paint_icon(
                        ui.painter(),
                        icon_rect.shrink(8.0),
                        module_icon(key),
                        accent,
                    );

                    ui.add_space(4.0);

                    let title_w = (ui.available_width() - 96.0).max(80.0);
                    ui.allocate_ui_with_layout(
                        Vec2::new(title_w, 38.0),
                        Layout::top_down(Align::Min),
                        |ui| {
                            ui.set_max_width(title_w);
                            ui.spacing_mut().item_spacing.y = 1.0;
                            ui.add(
                                Label::new(
                                    RichText::new(DiagnosticState::module_title(key))
                                        .size(14.5)
                                        .strong()
                                        .color(p.text_primary),
                                )
                                .truncate(),
                            );
                            ui.add(
                                Label::new(
                                    RichText::new(DiagnosticState::module_subtitle(key))
                                        .size(11.0)
                                        .color(p.text_muted),
                                )
                                .truncate(),
                            );
                        },
                    );

                    ui.with_layout(Layout::right_to_left(Align::TOP), |ui| {
                        status_pill(ui, status_text, status_color(status, p), p.dark);
                    });
                });

                ui.add_space(8.0);

                // 2. Middle Description (cleanly clipped so it never alters card height)
                ui.add(
                    Label::new(
                        RichText::new(detail_text)
                            .size(12.0)
                            .color(p.text_secondary),
                    )
                    .truncate(),
                );

                // 3. Bottom Footer pinned to the exact bottom of every card
                ui.with_layout(Layout::bottom_up(Align::Min), |ui| {
                    ui.horizontal(|ui| {
                        ui.with_layout(Layout::right_to_left(Align::Center), |ui| {
                            ui.label(
                                RichText::new(loc::t("Open Test  >", "Buka Tes  >"))
                                    .size(12.0)
                                    .strong()
                                    .color(accent),
                            );
                        });
                    });
                    ui.add_space(4.0);
                    if progress > 0.0 {
                        progress_bar(ui, p, progress / 100.0, accent, 4.0);
                    } else {
                        let (line_r, _) =
                            ui.allocate_exact_size(Vec2::new(ui.available_width(), 1.0), Sense::hover());
                        ui.painter().rect_filled(line_r, CornerRadius::ZERO, p.border);
                    }
                });
            })
            .response
            .interact(Sense::click());

        ui.ctx()
            .data_mut(|d| d.insert_temp(card_id, resp.hovered()));

        if resp.hovered() {
            ui.ctx().set_cursor_icon(egui::CursorIcon::PointingHand);
        }
        resp.clicked()
    }
}

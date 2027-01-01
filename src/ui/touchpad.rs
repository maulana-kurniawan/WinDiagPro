use crate::loc;
use crate::models::{ModuleKey, TestStatus, TouchContact, TouchpadDeviceInfo};
use crate::services::keyboard_hook::{HookMessage, InputHookMode, KeyboardHookService};
use crate::services::touchpad::{detect_touchpad, TouchpadEvent, TouchpadService};
use crate::state::DiagnosticState;
use crate::ui::icons::IconKind;
use crate::ui::theme::{with_alpha, ThemePalette, AMBER, EMERALD, GREEN, PINK, ROSE, SKY, VIOLET};
use crate::ui::widgets::{
    accent_button, card_frame, page_header, progress_bar, solid_button, status_pill,
    sub_card_frame, weighted_two_col,
};
use egui::{
    Align2, Color32, CornerRadius, FontId, Frame, Margin, Pos2, Rect, RichText, Sense, Stroke,
    StrokeKind, Ui, Vec2,
};
use std::collections::VecDeque;
use std::sync::mpsc::{self, Receiver};
use std::time::Instant;

const GRID_COLS: usize = 12;
const GRID_ROWS: usize = 8;
const TOTAL_ZONES: usize = GRID_COLS * GRID_ROWS;

struct TrailPoint {
    nx: f32,
    ny: f32,
    born: Instant,
}

pub struct TouchpadView {
    pub service: TouchpadService,
    pub kbd_guard: KeyboardHookService,
    pub tp_rx: Option<Receiver<TouchpadEvent>>,
    pub kbd_rx: Option<Receiver<HookMessage>>,
    pub device_info: TouchpadDeviceInfo,
    pub info_loaded: bool,

    pub zones: [bool; TOTAL_ZONES],
    pub active_contacts: Vec<TouchContact>,
    trail: VecDeque<TrailPoint>,
    pub max_fingers: usize,
    pub left_clicks: u32,
    pub right_clicks: u32,
    pub left_flash: Option<Instant>,
    pub right_flash: Option<Instant>,
    pub scroll_v: i32,
    pub scroll_h: i32,
    pub pinch_detected: bool,
    pub prev_two_finger_dist: Option<f64>,
    pub last_gesture_label: String,
    pub cursor_locked: bool,
    pub esc_unlocked_until_release: bool,
}

impl Default for TouchpadView {
    fn default() -> Self {
        Self {
            service: TouchpadService::default(),
            kbd_guard: KeyboardHookService::default(),
            tp_rx: None,
            kbd_rx: None,
            device_info: TouchpadDeviceInfo::default(),
            info_loaded: false,
            zones: [false; TOTAL_ZONES],
            active_contacts: Vec::new(),
            trail: VecDeque::with_capacity(200),
            max_fingers: 0,
            left_clicks: 0,
            right_clicks: 0,
            left_flash: None,
            right_flash: None,
            scroll_v: 0,
            scroll_h: 0,
            pinch_detected: false,
            prev_two_finger_dist: None,
            last_gesture_label: String::new(),
            cursor_locked: false,
            esc_unlocked_until_release: false,
        }
    }
}

impl TouchpadView {
    pub fn activate(&mut self, hwnd: isize) {
        if !self.info_loaded {
            self.device_info = detect_touchpad();
            self.info_loaded = true;
        }
        self.esc_unlocked_until_release = false;

        let (ttx, trx) = mpsc::channel();
        self.tp_rx = Some(trx);
        self.service.start_listening(hwnd, ttx);

        let (ktx, krx) = mpsc::channel();
        self.kbd_rx = Some(krx);
        self.kbd_guard
            .start(hwnd, InputHookMode::TouchpadGestureGuard, ktx);
    }

    pub fn deactivate(&mut self) {
        self.unlock_cursor();
        self.service.stop_listening();
        self.kbd_guard.stop();
        self.tp_rx = None;
        self.kbd_rx = None;
        self.active_contacts.clear();
    }

    pub fn lock_cursor(&mut self) {
        self.esc_unlocked_until_release = false;
        self.service.lock_and_hide_cursor();
        self.cursor_locked = true;
    }

    pub fn unlock_cursor(&mut self) {
        self.service.unlock_and_restore_cursor();
        self.cursor_locked = false;
        self.esc_unlocked_until_release = true;
    }

    pub fn reset(&mut self, diag: &mut DiagnosticState) {
        self.zones = [false; TOTAL_ZONES];
        self.active_contacts.clear();
        self.trail.clear();
        self.max_fingers = 0;
        self.left_clicks = 0;
        self.right_clicks = 0;
        self.scroll_v = 0;
        self.scroll_h = 0;
        self.pinch_detected = false;
        self.prev_two_finger_dist = None;
        self.last_gesture_label.clear();
        self.update_diag(diag);
    }

    fn covered_zones(&self) -> usize {
        self.zones.iter().filter(|&&b| b).count()
    }

    fn update_diag(&self, diag: &mut DiagnosticState) {
        let cov = self.covered_zones();
        let pct = (cov as f32 / TOTAL_ZONES as f32) * 100.0;
        if cov == 0 && self.left_clicks == 0 && self.right_clicks == 0 {
            diag.update(
                ModuleKey::Touchpad,
                TestStatus::Untested,
                loc::t("0% Area", "0% Area"),
                Some(
                    loc::t(
                        "1:1 touch coverage overlay, scroll & gesture guard",
                        "Area sentuhan hijau 1:1, scroll & proteksi gestur",
                    )
                    .into(),
                ),
                Some(0.0),
            );
        } else if pct >= 85.0 && self.left_clicks > 0 && self.right_clicks > 0 {
            diag.update(
                ModuleKey::Touchpad,
                TestStatus::Passed,
                format!("{pct:.0}% OK"),
                Some(format!(
                    "{cov}/{TOTAL_ZONES} {} • Max {} {}",
                    loc::t("zones", "zona"),
                    self.max_fingers,
                    loc::t("fingers", "jari")
                )),
                Some(pct),
            );
        } else {
            diag.update(
                ModuleKey::Touchpad,
                TestStatus::Testing,
                format!("{pct:.0}% Area"),
                Some(format!(
                    "{cov}/{TOTAL_ZONES} {} • L:{} R:{}",
                    loc::t("zones", "zona"),
                    self.left_clicks,
                    self.right_clicks
                )),
                Some(pct),
            );
        }
    }

    fn poll_events(&mut self, diag: &mut DiagnosticState) {
        let mut dirty = false;

        let mut unlock_requested = false;
        if let Some(rx) = &self.kbd_rx {
            while let Ok(msg) = rx.try_recv() {
                match msg {
                    HookMessage::EscapePressed => {
                        unlock_requested = true;
                    }
                    HookMessage::GestureBlocked(label) => {
                        self.last_gesture_label = label;
                    }
                    HookMessage::KeyEvent(_) => {}
                }
            }
        }
        if unlock_requested {
            self.unlock_cursor();
        }

        let mut tp_events = Vec::new();
        if let Some(rx) = &self.tp_rx {
            while let Ok(ev) = rx.try_recv() {
                tp_events.push(ev);
            }
        }

        for ev in tp_events {
            match ev {
                TouchpadEvent::Frame(frame) => {
                    let count = frame.contacts.len();
                    if count > self.max_fingers {
                        self.max_fingers = count;
                    }

                    // Auto-hide & lock cursor immediately when touching physical touchpad
                    // (matching prior WinUI 3 UX; ESC releases until user clicks surface/button again)
                    if count > 0 && !self.cursor_locked && !self.esc_unlocked_until_release {
                        self.lock_cursor();
                    }

                    if count == 2 {
                        let dx = frame.contacts[0].norm_x - frame.contacts[1].norm_x;
                        let dy = frame.contacts[0].norm_y - frame.contacts[1].norm_y;
                        let dist = (dx * dx + dy * dy).sqrt();
                        if let Some(prev) = self.prev_two_finger_dist {
                            if (dist - prev).abs() > 0.045 {
                                self.pinch_detected = true;
                                self.last_gesture_label = if dist > prev {
                                    loc::t("2-Finger Zoom Out / Spread ✓", "Zoom Out / Rentang 2 Jari ✓").into()
                                } else {
                                    loc::t("2-Finger Pinch In ✓", "Cubit / Pinch 2 Jari ✓").into()
                                };
                                self.prev_two_finger_dist = Some(dist);
                            }
                        } else {
                            self.prev_two_finger_dist = Some(dist);
                        }
                    } else {
                        self.prev_two_finger_dist = None;
                    }

                    for c in &frame.contacts {
                        let gx =
                            ((c.norm_x * GRID_COLS as f64).floor() as usize).min(GRID_COLS - 1);
                        let gy =
                            ((c.norm_y * GRID_ROWS as f64).floor() as usize).min(GRID_ROWS - 1);
                        let idx = gy * GRID_COLS + gx;
                        if !self.zones[idx] {
                            self.zones[idx] = true;
                            dirty = true;
                        }
                        self.trail.push_back(TrailPoint {
                            nx: c.norm_x as f32,
                            ny: c.norm_y as f32,
                            born: Instant::now(),
                        });
                        while self.trail.len() > 160 {
                            self.trail.pop_front();
                        }
                    }
                    self.active_contacts = frame.contacts;
                }
                TouchpadEvent::Wheel { dx, dy } => {
                    self.scroll_h += dx;
                    self.scroll_v += dy;
                    self.last_gesture_label = if dy != 0 {
                        loc::t("2-Finger Vertical Scroll ✓", "Scroll Vertikal 2 Jari ✓").into()
                    } else {
                        loc::t("2-Finger Horizontal Scroll ✓", "Scroll Horizontal 2 Jari ✓").into()
                    };
                }
                TouchpadEvent::Click { is_right } => {
                    if is_right {
                        self.right_clicks += 1;
                        self.right_flash = Some(Instant::now());
                    } else {
                        self.left_clicks += 1;
                        self.left_flash = Some(Instant::now());
                    }
                    dirty = true;
                }
                TouchpadEvent::GlobalGesture(label) => {
                    self.last_gesture_label = label;
                }
                TouchpadEvent::WindowDeactivated => {
                    self.cursor_locked = false;
                }
            }
        }

        let now = Instant::now();
        while self
            .trail
            .front()
            .is_some_and(|pt| now.duration_since(pt.born).as_secs_f32() > 1.4)
        {
            self.trail.pop_front();
        }

        if dirty {
            self.update_diag(diag);
        }
    }

    pub fn show(&mut self, ui: &mut Ui, p: &ThemePalette, diag: &mut DiagnosticState) {
        self.poll_events(diag);
        self.cursor_locked = self.service.is_cursor_locked();

        if self.cursor_locked {
            ui.ctx().set_cursor_icon(egui::CursorIcon::None);
        }
        if ui.input(|i| i.key_pressed(egui::Key::Escape)) && self.cursor_locked {
            self.unlock_cursor();
        }
        // Smooth 60Hz polling on Touchpad page so HID frames & gesture badges respond instantly
        ui.ctx()
            .request_repaint_after(std::time::Duration::from_millis(16));

        // Header + Reset button
        ui.horizontal_wrapped(|ui| {
            page_header(
                ui,
                p,
                IconKind::Touchpad,
                PINK,
                loc::t("Touchpad 1:1 Green Overlay", "Touchpad Overlay Hijau 1:1"),
                loc::t(
                    "Pure 1:1 Precision Touchpad HID diagnostics (96 zones, 1-5 fingers, scroll, pinch & OS gesture guard).",
                    "Diagnostik HID Precision Touchpad 1:1 murni (96 zona, 1-5 jari, scroll, pinch & proteksi gestur OS).",
                ),
            );
            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                if ui.button(loc::t("Reset Surface", "Reset Area")).clicked() {
                    self.reset(diag);
                }
            });
        });
        ui.add_space(10.0);

        // --- Prior-Style Green Status & Gesture Guard Banner ---
        let banner_col = if self.cursor_locked { AMBER } else { EMERALD };
        Frame::NONE
            .fill(with_alpha(banner_col, if p.dark { 32 } else { 22 }))
            .stroke(Stroke::new(1.0, with_alpha(banner_col, 110)))
            .corner_radius(CornerRadius::same(10))
            .inner_margin(Margin::symmetric(14, 10))
            .show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal_wrapped(|ui| {
                    let msg = if self.cursor_locked {
                        loc::t(
                            "1:1 Test Active — Cursor hidden & locked. Press ESC anytime to restore cursor.",
                            "Tes 1:1 Aktif — Kursor disembunyikan & dikunci. Tekan ESC kapan saja untuk memunculkan kursor.",
                        )
                    } else {
                        loc::t(
                            "Ready for 1:1 Test — Touch your physical touchpad (or click pad) to hide cursor • Press ESC to restore.",
                            "Siap Tes 1:1 — Sentuh touchpad fisik Anda (atau klik area pad) untuk sembunyikan kursor • Tekan ESC untuk kembalikan.",
                        )
                    };
                    ui.label(
                        RichText::new(msg)
                            .size(12.5)
                            .strong()
                            .color(if self.cursor_locked { AMBER } else { GREEN }),
                    );
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        status_pill(
                            ui,
                            if self.service.is_os_gesture_guard_active() {
                                loc::t("3/4/5-Finger OS Guard Active", "Proteksi Gestur 3/4/5 Jari Aktif")
                            } else {
                                loc::t("Gesture Hook Guard Active", "Proteksi Gestur Hook Aktif")
                            },
                            SKY,
                            p.dark,
                        );
                    });
                });
            });
        ui.add_space(12.0);

        let cov = self.covered_zones();
        let pct = (cov as f32 / TOTAL_ZONES as f32) * 100.0;
        let mut click_lock_left = false;
        let mut click_lock_right = false;
        let mut mark_pass = false;
        let mut mark_fail = false;

        // --- Prior-Style 2-Column Layout: Realistic Touchpad Surface (1.6*) + Telemetry Sidebar (1*) ---
        weighted_two_col(
            ui,
            1.6,
            1.0,
            780.0,
            14.0,
            |ui| {
                // LEFT: Touchpad Chassis
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    let (cx, cy) = self
                        .active_contacts
                        .first()
                        .map(|c| (c.norm_x, c.norm_y))
                        .unwrap_or((0.0, 0.0));

                    ui.horizontal_wrapped(|ui| {
                        ui.label(
                            RichText::new(&self.device_info.device_name)
                                .strong()
                                .size(13.0)
                                .color(p.text_primary),
                        );
                        ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                            ui.label(
                                RichText::new(format!(
                                    "X: {cx:.2}  Y: {cy:.2}  •  {} {}",
                                    self.active_contacts.len(),
                                    loc::t("Fingers", "Jari")
                                ))
                                .monospace()
                                .size(12.0)
                                .color(GREEN),
                            );
                        });
                    });
                    ui.add_space(8.0);

                    let pad_w = ui.available_width().max(240.0);
                    let pad_h = (pad_w * 0.60).clamp(260.0, 410.0);
                    let (outer, resp) =
                        ui.allocate_exact_size(Vec2::new(pad_w, pad_h), Sense::click());
                    if resp.clicked() && !self.cursor_locked {
                        click_lock_left = true;
                    }

                    let painter = ui.painter();
                    painter.rect(
                        outer,
                        CornerRadius::same(14),
                        if p.dark {
                            Color32::from_rgb(11, 17, 30)
                        } else {
                            Color32::from_rgb(236, 242, 249)
                        },
                        Stroke::new(
                            1.8,
                            if self.cursor_locked { EMERALD } else { p.border_strong },
                        ),
                        StrokeKind::Inside,
                    );

                    let grid_h = outer.height() * 0.82;
                    let grid_rect = Rect::from_min_size(
                        outer.min + Vec2::splat(7.0),
                        Vec2::new(outer.width() - 14.0, grid_h - 11.0),
                    );
                    let cell_w = grid_rect.width() / GRID_COLS as f32;
                    let cell_h = grid_rect.height() / GRID_ROWS as f32;

                    for r in 0..GRID_ROWS {
                        for c in 0..GRID_COLS {
                            let covered = self.zones[r * GRID_COLS + c];
                            let crect = Rect::from_min_size(
                                Pos2::new(
                                    grid_rect.left() + c as f32 * cell_w + 1.5,
                                    grid_rect.top() + r as f32 * cell_h + 1.5,
                                ),
                                Vec2::new((cell_w - 3.0).max(2.0), (cell_h - 3.0).max(2.0)),
                            );
                            let fill = if covered {
                                with_alpha(EMERALD, if p.dark { 185 } else { 205 })
                            } else if p.dark {
                                Color32::from_rgb(22, 30, 44)
                            } else {
                                Color32::from_rgb(226, 234, 244)
                            };
                            painter.rect_filled(crect, CornerRadius::same(4), fill);
                        }
                    }

                    let now = Instant::now();
                    for pt in &self.trail {
                        let age = now.duration_since(pt.born).as_secs_f32();
                        let alpha = ((1.0 - age / 1.4).clamp(0.0, 1.0) * 145.0) as u8;
                        let pos = Pos2::new(
                            grid_rect.left() + pt.nx * grid_rect.width(),
                            grid_rect.top() + pt.ny * grid_rect.height(),
                        );
                        painter.circle_filled(pos, 5.0, with_alpha(GREEN, alpha));
                    }

                    let finger_colors = [SKY, PINK, AMBER, VIOLET, GREEN];
                    for (i, ct) in self.active_contacts.iter().enumerate() {
                        let pos = Pos2::new(
                            grid_rect.left() + (ct.norm_x as f32) * grid_rect.width(),
                            grid_rect.top() + (ct.norm_y as f32) * grid_rect.height(),
                        );
                        let col = finger_colors[i % finger_colors.len()];
                        painter.circle(pos, 20.0, with_alpha(col, 65), Stroke::new(2.4, col));
                        painter.circle_filled(pos, 11.0, col);
                        painter.text(
                            pos,
                            Align2::CENTER_CENTER,
                            format!("{}", i + 1),
                            FontId::proportional(13.0),
                            Color32::WHITE,
                        );
                    }

                    if cov == 0 && self.active_contacts.is_empty() {
                        painter.text(
                            grid_rect.center(),
                            Align2::CENTER_CENTER,
                            loc::t(
                                "Slide 1-5 fingers across your physical touchpad",
                                "Usap 1-5 jari pada touchpad fisik Anda",
                            ),
                            FontId::proportional(13.5),
                            Color32::from_rgb(185, 200, 218),
                        );
                    }

                    // Bottom Left & Right Click buttons
                    let btn_top = outer.top() + grid_h + 2.0;
                    let btn_h = (outer.bottom() - btn_top - 7.0).max(30.0);
                    let half_w = (outer.width() - 20.0) * 0.5;
                    let l_rect = Rect::from_min_size(
                        Pos2::new(outer.left() + 7.0, btn_top),
                        Vec2::new(half_w, btn_h),
                    );
                    let r_rect = Rect::from_min_size(
                        Pos2::new(l_rect.right() + 6.0, btn_top),
                        Vec2::new(half_w, btn_h),
                    );

                    let l_hot = self
                        .left_flash
                        .is_some_and(|t| now.duration_since(t).as_secs_f32() < 0.35);
                    let r_hot = self
                        .right_flash
                        .is_some_and(|t| now.duration_since(t).as_secs_f32() < 0.35);

                    let draw_btn = |rect: Rect, hot: bool, tested: bool, lbl: String| {
                        let fill = if hot {
                            SKY
                        } else if tested {
                            with_alpha(EMERALD, if p.dark { 85 } else { 65 })
                        } else if p.dark {
                            Color32::from_rgb(24, 32, 46)
                        } else {
                            Color32::from_rgb(218, 228, 240)
                        };
                        let stroke = if hot {
                            SKY
                        } else if tested {
                            EMERALD
                        } else {
                            p.border_strong
                        };
                        painter.rect(
                            rect,
                            CornerRadius::same(8),
                            fill,
                            Stroke::new(1.2, stroke),
                            StrokeKind::Inside,
                        );
                        painter.text(
                            rect.center(),
                            Align2::CENTER_CENTER,
                            lbl,
                            FontId::proportional(12.5),
                            if hot { Color32::WHITE } else { p.text_primary },
                        );
                    };

                    draw_btn(
                        l_rect,
                        l_hot,
                        self.left_clicks > 0,
                        format!("{} ({})", loc::t("Left Click", "Klik Kiri"), self.left_clicks),
                    );
                    draw_btn(
                        r_rect,
                        r_hot,
                        self.right_clicks > 0,
                        format!("{} ({})", loc::t("Right Click", "Klik Kanan"), self.right_clicks),
                    );
                });
            },
            |ui| {
                // RIGHT: Telemetry Sidebar
                card_frame(p).show(ui, |ui| {
                    ui.set_width(ui.available_width());
                    ui.label(
                        RichText::new(loc::t("TOUCHPAD TELEMETRY", "TELEMETRI TOUCHPAD"))
                            .size(11.0)
                            .strong()
                            .color(p.text_muted),
                    );
                    ui.add_space(6.0);

                    sub_card_frame(p).show(ui, |ui| {
                        ui.set_width(ui.available_width());
                        ui.horizontal(|ui| {
                            ui.label(RichText::new(loc::t("Surface Coverage", "Cakupan Area")).color(p.text_secondary));
                            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                                ui.label(RichText::new(format!("{pct:.0}%")).size(16.0).strong().color(EMERALD));
                            });
                        });
                        progress_bar(ui, p, cov as f32 / TOTAL_ZONES as f32, EMERALD, 7.0);
                        ui.label(
                            RichText::new(format!("{cov} / {TOTAL_ZONES} {}", loc::t("zones covered", "zona tercakup")))
                                .size(11.0)
                                .color(p.text_muted),
                        );
                    });
                    ui.add_space(8.0);

                    sub_card_frame(p).show(ui, |ui| {
                        ui.set_width(ui.available_width());
                        ui.horizontal(|ui| {
                            ui.label(RichText::new(loc::t("Multi-Touch", "Multi-Jari")).color(p.text_secondary));
                            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                                ui.label(
                                    RichText::new(format!(
                                        "{} {} (Max {})",
                                        self.active_contacts.len(),
                                        loc::t("active", "aktif"),
                                        self.max_fingers
                                    ))
                                    .strong()
                                    .color(SKY),
                                );
                            });
                        });
                        ui.add_space(4.0);
                        ui.horizontal(|ui| {
                            ui.label(RichText::new(loc::t("2-Finger Scroll", "Scroll 2 Jari")).color(p.text_secondary));
                            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                                ui.label(
                                    RichText::new(format!(
                                        "V: {}  H: {}",
                                        self.scroll_v / 120,
                                        self.scroll_h / 120
                                    ))
                                    .monospace()
                                    .strong()
                                    .color(VIOLET),
                                );
                            });
                        });
                        ui.add_space(4.0);
                        ui.horizontal(|ui| {
                            ui.label(RichText::new("Pinch / Zoom").color(p.text_secondary));
                            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                                status_pill(
                                    ui,
                                    if self.pinch_detected {
                                        loc::t("Verified ✓", "Teruji ✓")
                                    } else {
                                        loc::t("Waiting", "Menunggu")
                                    },
                                    if self.pinch_detected { GREEN } else { p.text_muted },
                                    p.dark,
                                );
                            });
                        });
                    });

                    if !self.last_gesture_label.is_empty() {
                        ui.add_space(8.0);
                        sub_card_frame(p).show(ui, |ui| {
                            ui.set_width(ui.available_width());
                            ui.label(
                                RichText::new(loc::t("Last Gesture Intercepted", "Gestur Terakhir"))
                                    .size(11.0)
                                    .color(p.text_muted),
                            );
                            ui.label(RichText::new(&self.last_gesture_label).strong().color(VIOLET));
                        });
                    }

                    ui.add_space(10.0);
                    let btn_w = ui.available_width();
                    if !self.cursor_locked {
                        if solid_button(
                            ui,
                            loc::t("Lock & Hide Cursor (1:1)", "Kunci & Sembunyikan Kursor"),
                            PINK,
                            Vec2::new(btn_w, 34.0),
                        )
                        .clicked()
                        {
                            click_lock_right = true;
                        }
                        ui.add_space(8.0);
                    }

                    if solid_button(
                        ui,
                        loc::t("Mark Touchpad Passed", "Tandai Touchpad Lulus"),
                        GREEN,
                        Vec2::new(btn_w, 34.0),
                    )
                    .clicked()
                    {
                        mark_pass = true;
                    }
                    ui.add_space(6.0);
                    if accent_button(
                        ui,
                        loc::t("Report Touchpad Issue", "Laporkan Masalah"),
                        ROSE,
                        false,
                        p.dark,
                        Vec2::new(btn_w, 32.0),
                    )
                    .clicked()
                    {
                        mark_fail = true;
                    }
                });
            },
        );

        if click_lock_left || click_lock_right {
            self.lock_cursor();
        }
        if mark_pass {
            diag.update(
                ModuleKey::Touchpad,
                TestStatus::Passed,
                loc::t("Passed", "Lulus"),
                Some(format!("{pct:.0}% area • Max {} fingers", self.max_fingers)),
                Some(100.0),
            );
        }
        if mark_fail {
            diag.update(
                ModuleKey::Touchpad,
                TestStatus::Failed,
                loc::t("Failed", "Bermasalah"),
                Some(loc::t("Touchpad issue reported", "Masalah touchpad dilaporkan").into()),
                Some(100.0),
            );
        }
    }
}

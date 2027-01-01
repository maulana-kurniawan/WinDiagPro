use crate::loc;
use crate::models::{KeyDefinition, KeyboardEventInfo, KeyboardLayoutMode, ModuleKey, TestStatus};
use crate::services::keyboard_hook::{
    format_vk_name, is_our_process_foreground, poll_async_vk, HookMessage, InputHookMode,
    KeyboardHookService,
};
use crate::services::keyboard_layouts;
use crate::state::DiagnosticState;
use crate::ui::icons::IconKind;
use crate::ui::theme::{with_alpha, ThemePalette, EMERALD, GREEN, SKY, VIOLET};
use crate::ui::widgets::{
    card_frame, kpi_tile, page_header, progress_bar, responsive_cards_grid, status_pill,
};
use egui::{
    Align2, Color32, CornerRadius, Event, FontId, Key, Pos2, Rect, RichText, Sense, Stroke,
    StrokeKind, Ui, Vec2,
};
use std::collections::{HashMap, HashSet};
use std::sync::mpsc::{self, Receiver};
use std::time::Instant;

pub struct KeyboardView {
    pub layout: KeyboardLayoutMode,
    pub keys: Vec<KeyDefinition>,
    pub total_w: f32,
    pub total_h: f32,
    pub pressed_ids: HashSet<&'static str>,
    pub tested_ids: HashSet<&'static str>,
    pub last_event: Option<KeyboardEventInfo>,
    pub max_rollover: usize,
    pub total_presses: u64,
    pub hook: KeyboardHookService,
    pub rx: Option<Receiver<HookMessage>>,
    // Deduplication + kernel async state tracking for 100% guaranteed capture
    async_prev_down: HashMap<i32, bool>,
    last_hook_down: HashMap<i32, Instant>,
    last_hook_up: HashMap<i32, Instant>,
}

impl Default for KeyboardView {
    fn default() -> Self {
        let layout = KeyboardLayoutMode::UsLaptop78Ultrabook;
        let (keys, total_w, total_h) = keyboard_layouts::get_layout(layout);
        Self {
            layout,
            keys,
            total_w,
            total_h,
            pressed_ids: HashSet::new(),
            tested_ids: HashSet::new(),
            last_event: None,
            max_rollover: 0,
            total_presses: 0,
            hook: KeyboardHookService::default(),
            rx: None,
            async_prev_down: HashMap::new(),
            last_hook_down: HashMap::new(),
            last_hook_up: HashMap::new(),
        }
    }
}

impl KeyboardView {
    pub fn activate(&mut self, hwnd: isize) {
        let (tx, rx) = mpsc::channel();
        self.rx = Some(rx);
        self.hook.start(hwnd, InputHookMode::KeyboardTest, tx);
        self.flush_async_key_state();
    }

    pub fn deactivate(&mut self) {
        self.hook.stop();
        self.rx = None;
        self.pressed_ids.clear();
        self.async_prev_down.clear();
    }

    /// Flushes any stale GetAsyncKeyState "pressed since last call" bits before testing begins.
    fn flush_async_key_state(&mut self) {
        self.async_prev_down.clear();
        for k in &self.keys {
            let (down, _) = poll_async_vk(k.virtual_key);
            self.async_prev_down.insert(k.virtual_key, down);
        }
    }

    pub fn set_layout(&mut self, mode: KeyboardLayoutMode, diag: &mut DiagnosticState) {
        self.layout = mode;
        let (keys, w, h) = keyboard_layouts::get_layout(mode);
        self.keys = keys;
        self.total_w = w;
        self.total_h = h;
        let valid: HashSet<&'static str> = self.keys.iter().map(|k| k.id).collect();
        self.tested_ids.retain(|id| valid.contains(id));
        self.pressed_ids.retain(|id| valid.contains(id));
        self.flush_async_key_state();
        self.update_diag(diag);
    }

    pub fn reset(&mut self, diag: &mut DiagnosticState) {
        self.pressed_ids.clear();
        self.tested_ids.clear();
        self.last_event = None;
        self.max_rollover = 0;
        self.total_presses = 0;
        self.last_hook_down.clear();
        self.last_hook_up.clear();
        self.flush_async_key_state();
        self.update_diag(diag);
    }

    fn match_key_id(&self, ev: &KeyboardEventInfo) -> Option<&'static str> {
        if let Some(k) = self.keys.iter().find(|k| {
            k.virtual_key == ev.virtual_key
                && k.is_extended.is_some_and(|ext| ext == ev.is_extended)
        }) {
            return Some(k.id);
        }
        let norm_vk = match ev.virtual_key {
            0x10 => 0xA0,
            0x11 => 0xA2,
            0x12 => 0xA4,
            other => other,
        };
        self.keys
            .iter()
            .find(|k| k.virtual_key == norm_vk && k.is_extended.is_none())
            .or_else(|| self.keys.iter().find(|k| k.virtual_key == norm_vk))
            .map(|k| k.id)
    }

    fn apply_key_event(&mut self, ev: KeyboardEventInfo, from_hook: bool) -> bool {
        let now = Instant::now();
        let vk = ev.virtual_key;

        // Deduplicate between WH_KEYBOARD_LL, WM_KEYDOWN subclass, and GetAsyncKeyState
        if ev.is_key_down {
            if let Some(&prev) = self.last_hook_down.get(&vk) {
                if !from_hook && now.duration_since(prev).as_millis() < 45 {
                    return false;
                }
            }
            if from_hook {
                self.last_hook_down.insert(vk, now);
            }
        } else {
            if let Some(&prev) = self.last_hook_up.get(&vk) {
                if !from_hook && now.duration_since(prev).as_millis() < 45 {
                    return false;
                }
            }
            if from_hook {
                self.last_hook_up.insert(vk, now);
            }
        }

        let matched = self.match_key_id(&ev);
        if ev.is_key_down {
            let was_already_down = matched.is_some_and(|id| self.pressed_ids.contains(id));
            if !was_already_down {
                self.total_presses += 1;
            }
            if let Some(id) = matched {
                self.pressed_ids.insert(id);
                self.tested_ids.insert(id);
            }
            if self.pressed_ids.len() > self.max_rollover {
                self.max_rollover = self.pressed_ids.len();
            }
            self.last_event = Some(ev);
        } else if let Some(id) = matched {
            self.pressed_ids.remove(id);
        }
        true
    }

    fn update_diag(&self, diag: &mut DiagnosticState) {
        let total = self.keys.len().max(1);
        let tested = self.tested_ids.len();
        let pct = (tested as f32 / total as f32) * 100.0;
        if tested == 0 {
            diag.update(
                ModuleKey::Keyboard,
                TestStatus::Untested,
                loc::t("0% Tested", "0% Teruji"),
                Some(
                    loc::t(
                        "Keys turn green when pressed + system keys locked",
                        "Tombol berubah hijau saat ditekan + tombol sistem terkunci",
                    )
                    .into(),
                ),
                Some(0.0),
            );
        } else if tested >= total {
            diag.update(
                ModuleKey::Keyboard,
                TestStatus::Passed,
                loc::t("100% Passed", "100% Lulus"),
                Some(format!(
                    "{tested}/{total} {}",
                    loc::t("keys verified", "tombol terverifikasi")
                )),
                Some(100.0),
            );
        } else {
            diag.update(
                ModuleKey::Keyboard,
                TestStatus::Testing,
                format!("{pct:.0}% ({tested}/{total})"),
                Some(format!(
                    "{tested}/{total} {} • Max NKRO: {}",
                    loc::t("keys tested", "tombol teruji"),
                    self.max_rollover
                )),
                Some(pct),
            );
        }
    }

    fn poll_all_inputs(&mut self, ui: &Ui, diag: &mut DiagnosticState) {
        let mut dirty = false;

        // 1. Drain WH_KEYBOARD_LL + WM_KEYDOWN subclass channel
        let mut hook_events = Vec::new();
        if let Some(rx) = &self.rx {
            while let Ok(msg) = rx.try_recv() {
                if let HookMessage::KeyEvent(ev) = msg {
                    hook_events.push(ev);
                }
            }
        }
        for ev in hook_events {
            if self.apply_key_event(ev, true) {
                dirty = true;
            }
        }

        // 2. Unkillable 60Hz Win32 GetAsyncKeyState kernel sweep (works even if WH_KEYBOARD_LL is blocked!)
        if is_our_process_foreground() {
            let mut seen_vks = HashSet::new();
            let vks: Vec<i32> = self
                .keys
                .iter()
                .map(|k| k.virtual_key)
                .filter(|&vk| seen_vks.insert(vk))
                .collect();

            for vk in vks {
                let (is_down, was_tapped) = poll_async_vk(vk);
                let prev_down = self.async_prev_down.insert(vk, is_down).unwrap_or(false);

                if (is_down && !prev_down) || (!is_down && was_tapped && !prev_down) {
                    let ev = KeyboardEventInfo {
                        virtual_key: vk,
                        scan_code: 0,
                        is_extended: false,
                        is_key_down: true,
                        key_name: format_vk_name(vk, false),
                    };
                    if self.apply_key_event(ev, false) {
                        dirty = true;
                    }
                    if !is_down {
                        // Ultra-fast tap already released
                        let up_ev = KeyboardEventInfo {
                            virtual_key: vk,
                            scan_code: 0,
                            is_extended: false,
                            is_key_down: false,
                            key_name: format_vk_name(vk, false),
                        };
                        self.apply_key_event(up_ev, false);
                    }
                } else if !is_down && prev_down {
                    let up_ev = KeyboardEventInfo {
                        virtual_key: vk,
                        scan_code: 0,
                        is_extended: false,
                        is_key_down: false,
                        key_name: format_vk_name(vk, false),
                    };
                    if self.apply_key_event(up_ev, false) {
                        dirty = true;
                    }
                }
            }
        }

        // 3. Direct egui Event::Key safety net
        let mut egui_events = Vec::new();
        ui.input(|i| {
            for ev in &i.events {
                if let Event::Key {
                    key,
                    physical_key,
                    pressed,
                    repeat,
                    ..
                } = ev
                {
                    if *repeat {
                        continue;
                    }
                    if let Some(vk) = egui_key_to_vk(physical_key.unwrap_or(*key)) {
                        egui_events.push(KeyboardEventInfo {
                            virtual_key: vk,
                            scan_code: 0,
                            is_extended: false,
                            is_key_down: *pressed,
                            key_name: format_vk_name(vk, false),
                        });
                    }
                }
            }
        });
        for ev in egui_events {
            if self.apply_key_event(ev, false) {
                dirty = true;
            }
        }

        if dirty {
            self.update_diag(diag);
        }
    }

    pub fn show(&mut self, ui: &mut Ui, p: &ThemePalette, diag: &mut DiagnosticState) {
        self.poll_all_inputs(ui, diag);
        // Smooth 60Hz polling while on Keyboard page for zero-lag key highlighting
        ui.ctx()
            .request_repaint_after(std::time::Duration::from_millis(16));

        let avail_w = ui.available_width();
        ui.horizontal_wrapped(|ui| {
            page_header(
                ui,
                p,
                IconKind::Keyboard,
                EMERALD,
                loc::t("Keyboard Diagnostics", "Diagnostik Keyboard"),
                loc::t(
                    "Press every key to test — keys glow blue when held and turn permanent green once verified.",
                    "Tekan setiap tombol untuk menguji — tombol menyala biru saat ditekan dan hijau permanen setelah teruji.",
                ),
            );
            ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                if ui.button(loc::t("Reset Test", "Reset Tes")).clicked() {
                    self.reset(diag);
                }
            });
        });
        ui.add_space(12.0);

        // --- Layout Selector Card ---
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new(loc::t("Keyboard Layout:", "Layout Keyboard:"))
                        .strong()
                        .color(p.text_primary),
                );
                let mut selected = self.layout;
                let combo_w = (avail_w - 300.0).clamp(220.0, 520.0);
                egui::ComboBox::from_id_salt("kbd_layout_combo")
                    .selected_text(selected.display_name())
                    .width(combo_w)
                    .show_ui(ui, |ui| {
                        for mode in KeyboardLayoutMode::ALL {
                            if ui
                                .selectable_label(selected == mode, mode.display_name())
                                .clicked()
                            {
                                selected = mode;
                            }
                        }
                    });
                if selected != self.layout {
                    self.set_layout(selected, diag);
                }

                status_pill(
                    ui,
                    loc::t("System Keys Locked", "Tombol Sistem Terkunci"),
                    EMERALD,
                    p.dark,
                );
            });
            ui.add_space(4.0);
            ui.label(
                RichText::new(keyboard_layouts::localized_description(self.layout))
                    .size(12.0)
                    .color(p.text_muted),
            );
        });

        ui.add_space(12.0);

        // --- 4-Column Uniform Equal-Height HUD KPI Strip (88px exact) ---
        let total = self.keys.len().max(1);
        let tested = self.tested_ids.len();
        let pct = (tested as f32 / total as f32) * 100.0;

        let (last_name, last_codes) = match &self.last_event {
            Some(ev) => (
                ev.key_name.clone(),
                if ev.scan_code > 0 {
                    format!("VK: 0x{:02X} • Scan: 0x{:02X}", ev.virtual_key, ev.scan_code)
                } else {
                    format!("VK: 0x{:02X}", ev.virtual_key)
                },
            ),
            None => (
                loc::t("Waiting...", "Menunggu...").into(),
                "VK: - • Scan: -".into(),
            ),
        };

        let active_list = if self.pressed_ids.is_empty() {
            loc::t("None", "Tidak ada").to_owned()
        } else {
            let mut names: Vec<&str> = self.pressed_ids.iter().copied().collect();
            names.sort_unstable();
            names.into_iter().take(4).collect::<Vec<_>>().join(" + ")
        };

        let tiles = [
            (
                loc::t("TESTED PROGRESS", "PROGRES TERUJI"),
                format!("{pct:.0}%"),
                format!(
                    "{tested} / {total} {}",
                    loc::t("keys tested", "tombol teruji")
                ),
                EMERALD,
            ),
            (
                loc::t("LAST KEY PRESSED", "TOMBOL TERAKHIR"),
                last_name,
                last_codes,
                SKY,
            ),
            (
                loc::t("ACTIVE KEYS (ROLLOVER)", "TOMBOL AKTIF (ROLLOVER)"),
                active_list,
                format!(
                    "{}: {} {}",
                    loc::t("Max simultaneous", "Maks bersamaan"),
                    self.max_rollover,
                    loc::t("keys", "tombol")
                ),
                VIOLET,
            ),
            (
                loc::t("TOTAL KEYPRESSES", "TOTAL TEKANAN"),
                format!("{}", self.total_presses),
                loc::t("Physical keystrokes detected", "Tekanan fisik terdeteksi").into(),
                GREEN,
            ),
        ];

        responsive_cards_grid(ui, &tiles, 185.0, 4, 10.0, 88.0, |ui, _, (lbl, val, sub, col), _| {
            kpi_tile(ui, p, lbl, val, sub, *col);
        });

        // --- Interactive Vector Keyboard Chassis ---
        card_frame(p)
            .fill(if p.dark {
                Color32::from_rgb(13, 19, 31)
            } else {
                p.bg_card
            })
            .show(ui, |ui| {
                ui.set_width(ui.available_width());
                ui.horizontal_wrapped(|ui| {
                    ui.label(
                        RichText::new(loc::t(
                            "REAL-TIME KEYBOARD VISUALIZATION",
                            "VISUALISASI KEYBOARD REAL-TIME",
                        ))
                        .size(11.0)
                        .strong()
                        .color(p.text_muted),
                    );
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        status_pill(ui, loc::t("Working (Green)", "Normal (Hijau)"), GREEN, p.dark);
                        status_pill(ui, loc::t("Held Down", "Sedang Ditekan"), SKY, p.dark);
                        status_pill(ui, loc::t("Untested", "Belum Diuji"), p.text_muted, p.dark);
                    });
                });

                ui.add_space(8.0);
                progress_bar(ui, p, tested as f32 / total as f32, EMERALD, 6.0);
                ui.add_space(12.0);

                let board_w = (ui.available_width() - 4.0).max(240.0);
                let unit = (board_w / self.total_w).clamp(14.0, 56.0);
                let canvas_w = unit * self.total_w;
                let canvas_h = unit * self.total_h;

                ui.horizontal(|ui| {
                    let side_pad = ((board_w - canvas_w) * 0.5).max(0.0);
                    if side_pad > 0.0 {
                        ui.add_space(side_pad);
                    }

                    let (rect, _) =
                        ui.allocate_exact_size(Vec2::new(canvas_w, canvas_h), Sense::hover());
                    let painter = ui.painter();

                    let pad = (unit * 0.075).clamp(1.5, 4.0);
                    let radius = CornerRadius::same((unit * 0.14).clamp(4.0, 8.0) as u8);

                    for key in &self.keys {
                        let is_down = self.pressed_ids.contains(key.id);
                        let is_tested = self.tested_ids.contains(key.id);

                        let krect = Rect::from_min_size(
                            Pos2::new(
                                rect.left() + key.x * unit + pad,
                                rect.top() + key.y * unit + pad,
                            ),
                            Vec2::new(
                                (key.width * unit - pad * 2.0).max(8.0),
                                (key.height * unit - pad * 2.0).max(8.0),
                            ),
                        );

                        let (fill, border, text_col) = if is_down {
                            (SKY, Color32::from_rgb(125, 211, 252), Color32::WHITE)
                        } else if is_tested {
                            (
                                Color32::from_rgb(22, 163, 74),
                                Color32::from_rgb(74, 222, 128),
                                Color32::WHITE,
                            )
                        } else if p.dark {
                            (
                                Color32::from_rgb(30, 38, 53),
                                Color32::from_rgb(56, 70, 94),
                                p.text_primary,
                            )
                        } else {
                            (
                                Color32::from_rgb(245, 248, 252),
                                Color32::from_rgb(198, 210, 226),
                                p.text_primary,
                            )
                        };

                        if !is_down {
                            let shadow = krect.translate(Vec2::new(0.0, 1.5));
                            painter.rect_filled(
                                shadow,
                                radius,
                                if p.dark {
                                    Color32::from_rgba_unmultiplied(0, 0, 0, 95)
                                } else {
                                    Color32::from_rgba_unmultiplied(15, 23, 42, 28)
                                },
                            );
                        }

                        painter.rect(
                            krect,
                            radius,
                            fill,
                            Stroke::new(1.1, border),
                            StrokeKind::Inside,
                        );

                        let font_sz = if key.label.len() > 4 {
                            (unit * 0.21).clamp(7.5, 11.5)
                        } else if key.label.len() > 1 {
                            (unit * 0.24).clamp(8.0, 12.5)
                        } else {
                            (unit * 0.30).clamp(9.5, 15.0)
                        };

                        if let Some(sub) = key.sub_label {
                            painter.text(
                                Pos2::new(krect.left() + 4.5, krect.top() + 3.0),
                                Align2::LEFT_TOP,
                                sub,
                                FontId::proportional((unit * 0.19).clamp(7.0, 10.5)),
                                with_alpha(text_col, 185),
                            );
                            painter.text(
                                Pos2::new(krect.center().x, krect.bottom() - krect.height() * 0.32),
                                Align2::CENTER_CENTER,
                                key.label,
                                FontId::proportional(font_sz),
                                text_col,
                            );
                        } else {
                            painter.text(
                                krect.center(),
                                Align2::CENTER_CENTER,
                                key.label,
                                FontId::proportional(font_sz),
                                text_col,
                            );
                        }
                    }
                });
            });
    }
}

fn egui_key_to_vk(key: Key) -> Option<i32> {
    Some(match key {
        Key::Escape => 0x1B,
        Key::Tab => 0x09,
        Key::Enter => 0x0D,
        Key::Space => 0x20,
        Key::Backspace => 0x08,
        Key::Insert => 0x2D,
        Key::Delete => 0x2E,
        Key::Home => 0x24,
        Key::End => 0x23,
        Key::PageUp => 0x21,
        Key::PageDown => 0x22,
        Key::ArrowLeft => 0x25,
        Key::ArrowUp => 0x26,
        Key::ArrowRight => 0x27,
        Key::ArrowDown => 0x28,
        Key::Num0 => 0x30,
        Key::Num1 => 0x31,
        Key::Num2 => 0x32,
        Key::Num3 => 0x33,
        Key::Num4 => 0x34,
        Key::Num5 => 0x35,
        Key::Num6 => 0x36,
        Key::Num7 => 0x37,
        Key::Num8 => 0x38,
        Key::Num9 => 0x39,
        Key::A => 0x41,
        Key::B => 0x42,
        Key::C => 0x43,
        Key::D => 0x44,
        Key::E => 0x45,
        Key::F => 0x46,
        Key::G => 0x47,
        Key::H => 0x48,
        Key::I => 0x49,
        Key::J => 0x4A,
        Key::K => 0x4B,
        Key::L => 0x4C,
        Key::M => 0x4D,
        Key::N => 0x4E,
        Key::O => 0x4F,
        Key::P => 0x50,
        Key::Q => 0x51,
        Key::R => 0x52,
        Key::S => 0x53,
        Key::T => 0x54,
        Key::U => 0x55,
        Key::V => 0x56,
        Key::W => 0x57,
        Key::X => 0x58,
        Key::Y => 0x59,
        Key::Z => 0x5A,
        Key::F1 => 0x70,
        Key::F2 => 0x71,
        Key::F3 => 0x72,
        Key::F4 => 0x73,
        Key::F5 => 0x74,
        Key::F6 => 0x75,
        Key::F7 => 0x76,
        Key::F8 => 0x77,
        Key::F9 => 0x78,
        Key::F10 => 0x79,
        Key::F11 => 0x7A,
        Key::F12 => 0x7B,
        Key::Backtick => 0xC0,
        Key::Minus => 0xBD,
        Key::Equals => 0xBB,
        Key::OpenBracket => 0xDB,
        Key::CloseBracket => 0xDD,
        Key::Backslash => 0xDC,
        Key::Semicolon => 0xBA,
        Key::Quote => 0xDE,
        Key::Comma => 0xBC,
        Key::Period => 0xBE,
        Key::Slash => 0xBF,
        _ => return None,
    })
}

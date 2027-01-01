use crate::loc::{self, AppLanguage};
use crate::models::{ModuleKey, SystemOverviewInfo};
use crate::services::{elevation, system_info, window_theme};
use crate::state::DiagnosticState;
use crate::ui::battery::BatteryView;
use crate::ui::camera::CameraView;
use crate::ui::dashboard::{DashboardAction, DashboardView};
use crate::ui::fan::FanView;
use crate::ui::icons::{paint_icon, IconKind};
use crate::ui::keyboard::KeyboardView;
use crate::ui::microphone::MicrophoneView;
use crate::ui::speaker::SpeakerView;
use crate::ui::storage::StorageView;
use crate::ui::theme::{
    self, with_alpha, ThemePalette, AMBER, CYAN, EMERALD, GREEN, PINK, SKY, TEAL, VIOLET,
};
use crate::ui::touchpad::TouchpadView;
use crate::ui::widgets::compact_badge;
use eframe::egui;
use egui::{
    Align2, Color32, ColorImage, CornerRadius, CursorIcon, FontId, Frame, Margin, Pos2, Rect,
    ResizeDirection, RichText, Sense, Stroke, StrokeKind, TextureHandle, TextureOptions, Ui, Vec2,
    ViewportCommand,
};
use raw_window_handle::{HasWindowHandle, RawWindowHandle};
use std::sync::mpsc::{self, Receiver};
use windows::Win32::System::Threading::GetCurrentProcessId;
use windows::Win32::UI::WindowsAndMessaging::{GetForegroundWindow, GetWindowThreadProcessId};

pub const APP_LOGO_PNG: &[u8] = include_bytes!("../../assets/AppLogo.png");
const SIDEBAR_AUTO_COLLAPSE_WIDTH: f32 = 940.0;
const TITLEBAR_HEIGHT: f32 = 44.0;
const WIN_BTN_W: f32 = 46.0;

pub struct WinDiagApp {
    hwnd: isize,
    dark_mode: bool,
    last_maximized: bool,
    sidebar_manual_collapsed: Option<bool>,
    last_narrow_state: bool,
    current_page: ModuleKey,

    logo_tex: Option<TextureHandle>,
    sys_info: SystemOverviewInfo,
    sys_rx: Option<Receiver<SystemOverviewInfo>>,
    battery_quick: String,
    storage_quick: String,

    diag: DiagnosticState,
    dashboard: DashboardView,
    speaker: SpeakerView,
    microphone: MicrophoneView,
    camera: CameraView,
    keyboard: KeyboardView,
    touchpad: TouchpadView,
    battery: BatteryView,
    storage: StorageView,
    fan: FanView,
}

impl WinDiagApp {
    pub fn new(cc: &eframe::CreationContext<'_>, initial_page: ModuleKey) -> Self {
        loc::init();
        theme::configure_fonts(&cc.egui_ctx);

        let dark_mode = true;
        theme::apply_visuals(&cc.egui_ctx, dark_mode);

        let hwnd = extract_win32_hwnd(cc);
        window_theme::apply_window_chrome(hwnd, dark_mode, false);

        let logo_tex = load_logo_texture(&cc.egui_ctx);

        let (stx, srx) = mpsc::channel();
        let ctx_clone = cc.egui_ctx.clone();
        std::thread::spawn(move || {
            let info = system_info::get_overview();
            let _ = stx.send(info);
            ctx_clone.request_repaint();
        });

        let mut app = Self {
            hwnd,
            dark_mode,
            last_maximized: false,
            sidebar_manual_collapsed: None,
            last_narrow_state: false,
            current_page: ModuleKey::Dashboard,
            logo_tex,
            sys_info: SystemOverviewInfo {
                is_administrator: elevation::is_administrator(),
                ..Default::default()
            },
            sys_rx: Some(srx),
            battery_quick: loc::t("Battery: Loading...", "Baterai: Memuat...").into(),
            storage_quick: loc::t("Storage: Loading...", "Storage: Memuat...").into(),
            diag: DiagnosticState::default(),
            dashboard: DashboardView::default(),
            speaker: SpeakerView::default(),
            microphone: MicrophoneView::default(),
            camera: CameraView::default(),
            keyboard: KeyboardView::default(),
            touchpad: TouchpadView::default(),
            battery: BatteryView::default(),
            storage: StorageView::default(),
            fan: FanView::default(),
        };

        app.battery.trigger_load(&cc.egui_ctx);
        app.storage.trigger_scan(&cc.egui_ctx);
        app.fan.trigger_refresh(&cc.egui_ctx);

        if initial_page != ModuleKey::Dashboard {
            app.navigate_to(initial_page, &cc.egui_ctx);
        }

        app
    }

    fn ensure_hwnd(&mut self, frame: &eframe::Frame, is_maximized: bool) {
        if self.hwnd == 0 {
            let mut found = extract_win32_hwnd(frame);
            if found == 0 {
                found = fallback_foreground_hwnd_if_ours();
            }
            if found != 0 {
                self.hwnd = found;
                self.last_maximized = is_maximized;
                window_theme::apply_window_chrome(self.hwnd, self.dark_mode, is_maximized);
                match self.current_page {
                    ModuleKey::Keyboard => self.keyboard.activate(self.hwnd),
                    ModuleKey::Touchpad => self.touchpad.activate(self.hwnd),
                    _ => {}
                }
            }
        } else if is_maximized != self.last_maximized {
            self.last_maximized = is_maximized;
            window_theme::apply_window_chrome(self.hwnd, self.dark_mode, is_maximized);
        }
    }

    fn navigate_to(&mut self, next: ModuleKey, ctx: &egui::Context) {
        if self.current_page == next {
            return;
        }
        match self.current_page {
            ModuleKey::Speaker => self.speaker.stop(),
            ModuleKey::Microphone => self.microphone.stop(),
            ModuleKey::Camera => self.camera.stop(),
            ModuleKey::Keyboard => self.keyboard.deactivate(),
            ModuleKey::Touchpad => self.touchpad.deactivate(),
            ModuleKey::Storage => self.storage.stop_benchmark(),
            ModuleKey::Fan => {
                if self.fan.is_test_running() {
                    self.fan.stop_thermal_test();
                }
            }
            _ => {}
        }

        self.current_page = next;

        match next {
            ModuleKey::Keyboard => self.keyboard.activate(self.hwnd),
            ModuleKey::Touchpad => self.touchpad.activate(self.hwnd),
            ModuleKey::Battery => {
                if self.battery.data.is_none() {
                    self.battery.trigger_load(ctx);
                }
            }
            ModuleKey::Storage => {
                if self.storage.drives.is_empty() {
                    self.storage.trigger_scan(ctx);
                }
            }
            ModuleKey::Fan => {
                if self.fan.snapshot.is_none() {
                    self.fan.trigger_refresh(ctx);
                }
            }
            _ => {}
        }
    }

    fn toggle_theme(&mut self, ctx: &egui::Context) {
        self.dark_mode = !self.dark_mode;
        theme::apply_visuals(ctx, self.dark_mode);
        window_theme::apply_window_chrome(self.hwnd, self.dark_mode, self.last_maximized);
    }

    fn toggle_language(&mut self) {
        let next = if loc::is_id() {
            AppLanguage::English
        } else {
            AppLanguage::Indonesian
        };
        loc::set_language(next);
        self.diag.refresh_localization();
    }

    fn poll_background(&mut self) {
        if let Some(rx) = &self.sys_rx {
            if let Ok(info) = rx.try_recv() {
                self.sys_info = info;
                self.sys_rx = None;
            }
        }
        if let Some(bq) = self.battery.poll(&mut self.diag) {
            self.battery_quick = bq;
        }
        if let Some(sq) = self.storage.poll(&mut self.diag) {
            self.storage_quick = sq;
        }
        self.fan.poll(&mut self.diag);

        if self.dashboard.quick_scanning {
            let mut done = 0.0f32;
            if self.sys_rx.is_none() {
                done += 25.0;
            }
            if !self.battery.loading {
                done += 25.0;
            }
            if !self.storage.loading {
                done += 25.0;
            }
            if !self.fan.loading {
                done += 25.0;
            }
            self.dashboard.quick_scan_progress = done;
            if done >= 100.0 {
                self.dashboard.quick_scanning = false;
            }
        }
    }

    /// Custom pure-Rust frameless titlebar: brand + draggable bar + EN/ID + Admin + Theme + Min/Max/Close
    fn render_custom_titlebar(&mut self, ui: &mut Ui, p: &ThemePalette, is_maximized: bool) {
        let bar_frame = Frame::NONE
            .fill(p.bg_header)
            .inner_margin(Margin::ZERO);

        egui::Panel::top("custom_titlebar")
            .exact_size(TITLEBAR_HEIGHT)
            .show_separator_line(false)
            .frame(bar_frame)
            .show(ui, |ui| {
                let full_rect = ui.max_rect();

                // Bottom divider line across titlebar
                ui.painter().line_segment(
                    [
                        Pos2::new(full_rect.left(), full_rect.bottom() - 0.5),
                        Pos2::new(full_rect.right(), full_rect.bottom() - 0.5),
                    ],
                    Stroke::new(1.0, p.border),
                );

                // Pre-measure right utility pills so widths fit EN & ID cleanly with symmetrical padding
                let pill_h = 26.0;
                let btn_font = FontId::proportional(11.5);
                let is_admin = self.sys_info.is_administrator;
                let admin_lbl = if is_admin {
                    loc::t("Admin Active", "Mode Admin Aktif")
                } else {
                    loc::t("Run as Admin", "Jalankan Admin")
                };
                let admin_col = if is_admin { GREEN } else { AMBER };
                let admin_fg = if p.dark { Color32::WHITE } else { admin_col };
                let admin_galley =
                    ui.painter()
                        .layout_no_wrap(admin_lbl.to_owned(), btn_font.clone(), admin_fg);
                let admin_w = (8.0 + 14.0 + 5.0 + admin_galley.size().x + 10.0).ceil();

                let lang_code = if loc::is_id() { "ID" } else { "EN" };
                let lang_galley = ui.painter().layout_no_wrap(
                    lang_code.to_owned(),
                    btn_font,
                    p.text_primary,
                );
                let lang_w = (8.0 + 14.0 + 5.0 + lang_galley.size().x + 9.0).ceil();

                // Drag & double-click maximize zone covers the brand & empty center bar
                // (strictly excludes the right-side utility pills & Min/Max/Close buttons)
                let right_controls_w =
                    (WIN_BTN_W * 3.0) + 17.0 + pill_h + 8.0 + admin_w + 8.0 + lang_w + 14.0;
                let drag_rect = Rect::from_min_max(
                    Pos2::new(full_rect.left() + 4.0, full_rect.top() + 3.0),
                    Pos2::new(
                        (full_rect.right() - right_controls_w).max(full_rect.left() + 140.0),
                        full_rect.bottom(),
                    ),
                );
                let drag_resp = ui.interact(
                    drag_rect,
                    ui.scope_id().with("titlebar_drag"),
                    Sense::click_and_drag(),
                );
                if drag_resp.double_clicked() {
                    ui.ctx()
                        .send_viewport_cmd(ViewportCommand::Maximized(!is_maximized));
                } else if drag_resp.drag_started_by(egui::PointerButton::Primary) {
                    ui.ctx().send_viewport_cmd(ViewportCommand::StartDrag);
                }

                // Foreground interactive strip
                ui.horizontal_centered(|ui| {
                    ui.spacing_mut().item_spacing.x = 0.0;

                    // Left Brand Area
                    ui.add_space(14.0);
                    if let Some(tex) = &self.logo_tex {
                        let (lr, _) = ui.allocate_exact_size(Vec2::splat(20.0), Sense::hover());
                        ui.painter().image(
                            tex.id(),
                            lr,
                            Rect::from_min_max(Pos2::ZERO, Pos2::new(1.0, 1.0)),
                            Color32::WHITE,
                        );
                        ui.add_space(8.0);
                    }
                    ui.label(
                        RichText::new("WinDiag Pro")
                            .size(13.5)
                            .strong()
                            .color(p.text_primary),
                    );
                    if full_rect.width() > 620.0 {
                        ui.add_space(8.0);
                        compact_badge(ui, "Rust Native", SKY, p.dark);
                    }

                    // Right Controls: Close, Max/Restore, Min | divider | Theme, Admin, EN/ID
                    ui.with_layout(egui::Layout::right_to_left(egui::Align::Center), |ui| {
                        ui.spacing_mut().item_spacing.x = 0.0;

                        // 1. Close Button (crimson red on hover)
                        let (c_rect, c_resp) = ui.allocate_exact_size(
                            Vec2::new(WIN_BTN_W, TITLEBAR_HEIGHT - 1.0),
                            Sense::click(),
                        );
                        if c_resp.hovered() {
                            ui.painter().rect_filled(
                                c_rect,
                                CornerRadius::ZERO,
                                Color32::from_rgb(232, 17, 35),
                            );
                        }
                        paint_icon(
                            ui.painter(),
                            Rect::from_center_size(c_rect.center(), Vec2::splat(16.0)),
                            IconKind::WinClose,
                            if c_resp.hovered() {
                                Color32::WHITE
                            } else {
                                p.text_secondary
                            },
                        );
                        if c_resp.clicked() {
                            ui.ctx().send_viewport_cmd(ViewportCommand::Close);
                        }

                        // 2. Maximize / Restore Button
                        let (m_rect, m_resp) = ui.allocate_exact_size(
                            Vec2::new(WIN_BTN_W, TITLEBAR_HEIGHT - 1.0),
                            Sense::click(),
                        );
                        if m_resp.hovered() {
                            ui.painter().rect_filled(m_rect, CornerRadius::ZERO, p.bg_hover);
                        }
                        paint_icon(
                            ui.painter(),
                            Rect::from_center_size(m_rect.center(), Vec2::splat(16.0)),
                            if is_maximized {
                                IconKind::WinRestore
                            } else {
                                IconKind::WinMaximize
                            },
                            if m_resp.hovered() {
                                p.text_primary
                            } else {
                                p.text_secondary
                            },
                        );
                        if m_resp.clicked() {
                            ui.ctx()
                                .send_viewport_cmd(ViewportCommand::Maximized(!is_maximized));
                        }

                        // 3. Minimize Button
                        let (n_rect, n_resp) = ui.allocate_exact_size(
                            Vec2::new(WIN_BTN_W, TITLEBAR_HEIGHT - 1.0),
                            Sense::click(),
                        );
                        if n_resp.hovered() {
                            ui.painter().rect_filled(n_rect, CornerRadius::ZERO, p.bg_hover);
                        }
                        paint_icon(
                            ui.painter(),
                            Rect::from_center_size(n_rect.center(), Vec2::splat(16.0)),
                            IconKind::WinMinimize,
                            if n_resp.hovered() {
                                p.text_primary
                            } else {
                                p.text_secondary
                            },
                        );
                        if n_resp.clicked() {
                            ui.ctx().send_viewport_cmd(ViewportCommand::Minimized(true));
                        }

                        // Subtle vertical divider between utility controls & window buttons
                        ui.add_space(6.0);
                        let (sep_r, _) =
                            ui.allocate_exact_size(Vec2::new(1.0, 18.0), Sense::hover());
                        ui.painter().rect_filled(sep_r, CornerRadius::ZERO, p.border);
                        ui.add_space(10.0);

                        // 4. Dark / Light Theme Toggle
                        let (trect, tresp) =
                            ui.allocate_exact_size(Vec2::splat(pill_h), Sense::click());
                        ui.painter().rect(
                            trect,
                            CornerRadius::same(6),
                            if tresp.hovered() { p.bg_hover } else { p.bg_input },
                            Stroke::new(1.0, p.border),
                            StrokeKind::Inside,
                        );
                        paint_icon(
                            ui.painter(),
                            trect.shrink(5.5),
                            if self.dark_mode {
                                IconKind::Sun
                            } else {
                                IconKind::Moon
                            },
                            if self.dark_mode { AMBER } else { VIOLET },
                        );
                        if tresp.hovered() {
                            ui.ctx().set_cursor_icon(CursorIcon::PointingHand);
                        }
                        if tresp.clicked() {
                            self.toggle_theme(ui.ctx());
                        }

                        ui.add_space(8.0);

                        // 5. Admin Status Pill (auto-sized to exact text width)
                        let (arect, aresp) =
                            ui.allocate_exact_size(Vec2::new(admin_w, pill_h), Sense::click());
                        ui.painter().rect(
                            arect,
                            CornerRadius::same(6),
                            with_alpha(admin_col, if p.dark { 36 } else { 26 }),
                            Stroke::new(1.0, with_alpha(admin_col, 120)),
                            StrokeKind::Inside,
                        );
                        let icon_r = Rect::from_min_size(
                            Pos2::new(arect.left() + 8.0, arect.center().y - 7.0),
                            Vec2::splat(14.0),
                        );
                        paint_icon(ui.painter(), icon_r, IconKind::ShieldCheck, admin_col);
                        ui.painter().galley(
                            Pos2::new(
                                icon_r.right() + 5.0,
                                arect.center().y - admin_galley.size().y * 0.5,
                            ),
                            admin_galley,
                            admin_fg,
                        );
                        if !is_admin && aresp.hovered() {
                            ui.ctx().set_cursor_icon(CursorIcon::PointingHand);
                        }
                        if !is_admin && aresp.clicked() {
                            if elevation::restart_as_administrator() {
                                ui.ctx().send_viewport_cmd(ViewportCommand::Close);
                            }
                        }

                        ui.add_space(8.0);

                        // 6. Language Switcher (EN / ID, auto-sized cleanly)
                        let (grect, gresp) =
                            ui.allocate_exact_size(Vec2::new(lang_w, pill_h), Sense::click());
                        ui.painter().rect(
                            grect,
                            CornerRadius::same(6),
                            if gresp.hovered() { p.bg_hover } else { p.bg_input },
                            Stroke::new(1.0, p.border),
                            StrokeKind::Inside,
                        );
                        let gi = Rect::from_min_size(
                            Pos2::new(grect.left() + 8.0, grect.center().y - 7.0),
                            Vec2::splat(14.0),
                        );
                        paint_icon(ui.painter(), gi, IconKind::Globe, TEAL);
                        ui.painter().galley(
                            Pos2::new(
                                gi.right() + 5.0,
                                grect.center().y - lang_galley.size().y * 0.5,
                            ),
                            lang_galley,
                            p.text_primary,
                        );
                        if gresp.hovered() {
                            ui.ctx().set_cursor_icon(CursorIcon::PointingHand);
                        }
                        if gresp.clicked() {
                            self.toggle_language();
                        }
                    });
                });
            });
    }

    /// Handles 8-direction edge & corner resizing + crisp 1px outer frame stroke when unmaximized.
    fn handle_frameless_resize(&self, ctx: &egui::Context, p: &ThemePalette, is_maximized: bool) {
        if is_maximized {
            return;
        }
        let rect = ctx.content_rect();

        // Crisp 1px native frame outline around the borderless window
        let fg = ctx.layer_painter(egui::LayerId::new(
            egui::Order::Foreground,
            egui::Id::NULL.with("custom_window_border"),
        ));
        fg.rect_stroke(
            rect,
            CornerRadius::ZERO,
            Stroke::new(1.0, p.border_strong),
            StrokeKind::Inside,
        );

        // Skip resize hit-testing if touchpad cursor lock is active
        if self.touchpad.cursor_locked {
            return;
        }

        let Some(pos) = ctx.input(|i| i.pointer.hover_pos()) else {
            return;
        };

        let edge = 5.0;
        let corner = 9.0;
        // Avoid interfering with top-right window control buttons (close/max/min)
        let in_win_btns =
            pos.y < TITLEBAR_HEIGHT && pos.x > rect.right() - (WIN_BTN_W * 3.0) && pos.y > 2.0;
        if in_win_btns {
            return;
        }

        let near_l = pos.x <= rect.left() + edge;
        let near_r = pos.x >= rect.right() - edge;
        let near_t = pos.y <= rect.top() + edge;
        let near_b = pos.y >= rect.bottom() - edge;

        let dir = if (pos.x <= rect.left() + corner && pos.y <= rect.top() + corner)
            && (near_l || near_t)
        {
            Some(ResizeDirection::NorthWest)
        } else if (pos.x >= rect.right() - corner && pos.y <= rect.top() + corner)
            && (near_r || near_t)
        {
            Some(ResizeDirection::NorthEast)
        } else if (pos.x <= rect.left() + corner && pos.y >= rect.bottom() - corner)
            && (near_l || near_b)
        {
            Some(ResizeDirection::SouthWest)
        } else if (pos.x >= rect.right() - corner && pos.y >= rect.bottom() - corner)
            && (near_r || near_b)
        {
            Some(ResizeDirection::SouthEast)
        } else if near_l {
            Some(ResizeDirection::West)
        } else if near_r {
            Some(ResizeDirection::East)
        } else if near_t {
            Some(ResizeDirection::North)
        } else if near_b {
            Some(ResizeDirection::South)
        } else {
            None
        };

        if let Some(d) = dir {
            let icon = match d {
                ResizeDirection::North | ResizeDirection::South => CursorIcon::ResizeVertical,
                ResizeDirection::East | ResizeDirection::West => CursorIcon::ResizeHorizontal,
                ResizeDirection::NorthWest | ResizeDirection::SouthEast => CursorIcon::ResizeNwSe,
                ResizeDirection::NorthEast | ResizeDirection::SouthWest => CursorIcon::ResizeNeSw,
            };
            ctx.set_cursor_icon(icon);
            if ctx.input(|i| i.pointer.button_pressed(egui::PointerButton::Primary)) {
                ctx.send_viewport_cmd(ViewportCommand::BeginResize(d));
            }
        }
    }

    fn render_sidebar(&mut self, ui: &mut Ui, p: &ThemePalette, collapsed: bool) {
        let side_w = if collapsed { 58.0 } else { 226.0 };
        let side_frame = Frame::NONE
            .fill(p.bg_sidebar)
            .stroke(Stroke::new(1.0, p.border))
            .inner_margin(Margin::symmetric(if collapsed { 7 } else { 10 }, 10));

        let mut target_nav = None;
        egui::Panel::left("left_sidebar")
            .exact_size(side_w)
            .resizable(false)
            .show_separator_line(false)
            .frame(side_frame)
            .show(ui, |ui| {
                // Hamburger Toggle inside top of Sidebar
                let toggle_w = ui.available_width();
                let (mrect, mresp) =
                    ui.allocate_exact_size(Vec2::new(toggle_w, 34.0), Sense::click());
                if mresp.hovered() {
                    ui.painter()
                        .rect_filled(mrect, CornerRadius::same(7), p.bg_hover);
                    ui.ctx().set_cursor_icon(CursorIcon::PointingHand);
                }
                let icon_rect = if collapsed {
                    Rect::from_center_size(mrect.center(), Vec2::splat(19.0))
                } else {
                    Rect::from_min_size(
                        Pos2::new(mrect.left() + 11.0, mrect.center().y - 9.5),
                        Vec2::splat(19.0),
                    )
                };
                paint_icon(ui.painter(), icon_rect, IconKind::Menu, p.text_secondary);
                if mresp.clicked() {
                    self.sidebar_manual_collapsed = Some(!collapsed);
                }

                ui.add_space(6.0);

                egui::ScrollArea::vertical()
                    .auto_shrink([false, false])
                    .show(ui, |ui| {
                        ui.spacing_mut().item_spacing.y = 4.0;

                        if self.nav_item(
                            ui,
                            p,
                            collapsed,
                            ModuleKey::Dashboard,
                            IconKind::Home,
                            SKY,
                            "Dashboard",
                        ) {
                            target_nav = Some(ModuleKey::Dashboard);
                        }

                        if !collapsed {
                            ui.add_space(10.0);
                            ui.label(
                                RichText::new(loc::t("INTERACTIVE TESTS", "TES INTERAKTIF"))
                                    .size(10.5)
                                    .strong()
                                    .color(p.text_muted),
                            );
                            ui.add_space(2.0);
                        } else {
                            ui.add_space(6.0);
                            ui.separator();
                            ui.add_space(4.0);
                        }

                        let interactive = [
                            (ModuleKey::Speaker, IconKind::Speaker, SKY),
                            (ModuleKey::Microphone, IconKind::Microphone, TEAL),
                            (ModuleKey::Camera, IconKind::Camera, VIOLET),
                            (ModuleKey::Keyboard, IconKind::Keyboard, EMERALD),
                            (ModuleKey::Touchpad, IconKind::Touchpad, PINK),
                        ];
                        for (key, icon, accent) in interactive {
                            if self.nav_item(
                                ui,
                                p,
                                collapsed,
                                key,
                                icon,
                                accent,
                                DiagnosticState::module_title(key),
                            ) {
                                target_nav = Some(key);
                            }
                        }

                        if !collapsed {
                            ui.add_space(10.0);
                            ui.label(
                                RichText::new(loc::t("HARDWARE HEALTH", "KESEHATAN HARDWARE"))
                                    .size(10.5)
                                    .strong()
                                    .color(p.text_muted),
                            );
                            ui.add_space(2.0);
                        } else {
                            ui.add_space(6.0);
                            ui.separator();
                            ui.add_space(4.0);
                        }

                        let health = [
                            (ModuleKey::Battery, IconKind::Battery, GREEN),
                            (ModuleKey::Storage, IconKind::Storage, AMBER),
                            (ModuleKey::Fan, IconKind::Fan, CYAN),
                        ];
                        for (key, icon, accent) in health {
                            if self.nav_item(
                                ui,
                                p,
                                collapsed,
                                key,
                                icon,
                                accent,
                                DiagnosticState::module_title(key),
                            ) {
                                target_nav = Some(key);
                            }
                        }
                    });
            });

        if let Some(next) = target_nav {
            self.navigate_to(next, ui.ctx());
        }
    }

    fn nav_item(
        &self,
        ui: &mut Ui,
        p: &ThemePalette,
        collapsed: bool,
        key: ModuleKey,
        icon: IconKind,
        accent: Color32,
        label: &str,
    ) -> bool {
        let active = self.current_page == key;
        let w = ui.available_width();
        let h = 38.0;
        let (rect, resp) = ui.allocate_exact_size(Vec2::new(w, h), Sense::click());
        let hovered = resp.hovered();

        let fill = if active {
            with_alpha(accent, if p.dark { 46 } else { 32 })
        } else if hovered {
            p.bg_hover
        } else {
            Color32::TRANSPARENT
        };

        let painter = ui.painter();
        if fill != Color32::TRANSPARENT {
            painter.rect_filled(rect, CornerRadius::same(8), fill);
        }
        if active {
            let pill = Rect::from_min_size(
                Pos2::new(rect.left() + 2.0, rect.top() + 8.0),
                Vec2::new(3.5, rect.height() - 16.0),
            );
            painter.rect_filled(pill, CornerRadius::same(2), accent);
        }

        if collapsed {
            let ir = Rect::from_center_size(rect.center(), Vec2::splat(20.0));
            paint_icon(
                painter,
                ir,
                icon,
                if active { accent } else { p.text_secondary },
            );
        } else {
            let ir = Rect::from_min_size(
                Pos2::new(rect.left() + 12.0, rect.center().y - 9.5),
                Vec2::splat(19.0),
            );
            paint_icon(
                painter,
                ir,
                icon,
                if active {
                    accent
                } else {
                    accent.gamma_multiply(0.88)
                },
            );
            painter.text(
                Pos2::new(ir.right() + 10.0, rect.center().y),
                Align2::LEFT_CENTER,
                label,
                FontId::proportional(13.5),
                if active {
                    p.text_primary
                } else {
                    p.text_secondary
                },
            );
        }

        if hovered {
            ui.ctx().set_cursor_icon(CursorIcon::PointingHand);
        }
        let resp = if collapsed {
            resp.on_hover_text(label)
        } else {
            resp
        };
        resp.clicked()
    }
}

impl eframe::App for WinDiagApp {
    fn ui(&mut self, ui: &mut egui::Ui, frame: &mut eframe::Frame) {
        let is_maximized = ui
            .ctx()
            .input(|i| i.viewport().maximized.unwrap_or(false));
        self.ensure_hwnd(frame, is_maximized);
        self.poll_background();

        let p = ThemePalette::for_mode(self.dark_mode);
        let win_w = ui.ctx().content_rect().width();
        let is_narrow = win_w < SIDEBAR_AUTO_COLLAPSE_WIDTH;
        if is_narrow != self.last_narrow_state {
            self.last_narrow_state = is_narrow;
            self.sidebar_manual_collapsed = None;
        }
        let collapsed = self.sidebar_manual_collapsed.unwrap_or(is_narrow);

        // 1. Custom Native Rust Frameless Titlebar (drag, double-click max, EN/ID, Admin, Theme, Min/Max/Close)
        self.render_custom_titlebar(ui, &p, is_maximized);

        // 2. Left Collapsible Navigation Sidebar
        self.render_sidebar(ui, &p, collapsed);

        // 3. Fluid Main Content Area
        let pad_x = if win_w < 780.0 { 14 } else { 22 };
        let content_frame = Frame::NONE
            .fill(p.bg_canvas)
            .inner_margin(Margin::symmetric(pad_x, 16));

        egui::CentralPanel::default()
            .frame(content_frame)
            .show(ui, |ui| {
                egui::ScrollArea::vertical()
                    .auto_shrink([false, false])
                    .show(ui, |ui| match self.current_page {
                        ModuleKey::Dashboard => {
                            let act = self.dashboard.show(
                                ui,
                                &p,
                                &self.sys_info,
                                &self.diag,
                                self.logo_tex.as_ref(),
                                &self.battery_quick,
                                &self.storage_quick,
                            );
                            match act {
                                DashboardAction::Navigate(k) => self.navigate_to(k, ui.ctx()),
                                DashboardAction::StartQuickScan => {
                                    self.dashboard.quick_scanning = true;
                                    self.dashboard.quick_scan_progress = 10.0;
                                    self.battery.trigger_load(ui.ctx());
                                    self.storage.trigger_scan(ui.ctx());
                                    self.fan.trigger_refresh(ui.ctx());
                                }
                                DashboardAction::None => {}
                            }
                        }
                        ModuleKey::Speaker => self.speaker.show(ui, &p, &mut self.diag),
                        ModuleKey::Microphone => self.microphone.show(ui, &p, &mut self.diag),
                        ModuleKey::Camera => self.camera.show(ui, &p, &mut self.diag),
                        ModuleKey::Keyboard => self.keyboard.show(ui, &p, &mut self.diag),
                        ModuleKey::Touchpad => self.touchpad.show(ui, &p, &mut self.diag),
                        ModuleKey::Battery => self.battery.show(ui, &p, &mut self.diag),
                        ModuleKey::Storage => self.storage.show(ui, &p, &mut self.diag),
                        ModuleKey::Fan => self.fan.show(ui, &p, &mut self.diag),
                    });
            });

        // 4. 8-Direction Custom Frameless Resize Handles + Crisp Outer Window Frame Border
        self.handle_frameless_resize(ui.ctx(), &p, is_maximized);
    }

    fn on_exit(&mut self, _gl: Option<&eframe::glow::Context>) {
        self.speaker.stop();
        self.microphone.stop();
        self.camera.stop();
        self.keyboard.deactivate();
        self.touchpad.deactivate();
        self.storage.stop_benchmark();
        self.fan.stop_thermal_test();
    }
}

fn extract_win32_hwnd(src: &impl HasWindowHandle) -> isize {
    if let Ok(wh) = src.window_handle() {
        if let RawWindowHandle::Win32(h) = wh.as_raw() {
            return h.hwnd.get();
        }
    }
    0
}

fn fallback_foreground_hwnd_if_ours() -> isize {
    unsafe {
        let fg = GetForegroundWindow();
        if fg.0.is_null() {
            return 0;
        }
        let mut pid = 0u32;
        GetWindowThreadProcessId(fg, Some(&mut pid));
        if pid == GetCurrentProcessId() {
            fg.0 as isize
        } else {
            0
        }
    }
}

fn load_logo_texture(ctx: &egui::Context) -> Option<TextureHandle> {
    let img = image::load_from_memory(APP_LOGO_PNG).ok()?.to_rgba8();
    let (w, h) = img.dimensions();
    let color_img = ColorImage::from_rgba_unmultiplied([w as usize, h as usize], img.as_raw());
    Some(ctx.load_texture("app_logo", color_img, TextureOptions::LINEAR))
}

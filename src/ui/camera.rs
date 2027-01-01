use crate::loc;
use crate::models::{CameraDeviceInfo, CameraStreamInfo, ModuleKey, TestStatus};
use crate::services::camera::{enumerate_cameras, CameraEvent, CameraService};
use crate::state::DiagnosticState;
use crate::ui::icons::IconKind;
use crate::ui::theme::{with_alpha, ThemePalette, GREEN, ROSE, SKY, VIOLET};
use crate::ui::widgets::{accent_button, card_frame, page_header, solid_button, status_pill};
use egui::{
    Align2, Color32, ColorImage, CornerRadius, FontId, Pos2, Rect, RichText, Sense, Stroke,
    StrokeKind, TextureHandle, TextureOptions, Ui, Vec2,
};
use std::sync::mpsc::{self, Receiver};

pub struct CameraView {
    pub service: CameraService,
    pub cameras: Vec<CameraDeviceInfo>,
    pub selected_idx: usize,
    pub mirror: bool,
    pub stream_info: Option<CameraStreamInfo>,
    pub live_fps: f64,
    pub texture: Option<TextureHandle>,
    pub rx: Option<Receiver<CameraEvent>>,
    pub last_snapshot: Option<String>,
    pub error_msg: Option<String>,
    pub loaded: bool,
}

impl Default for CameraView {
    fn default() -> Self {
        Self {
            service: CameraService::default(),
            cameras: Vec::new(),
            selected_idx: 0,
            mirror: true,
            stream_info: None,
            live_fps: 0.0,
            texture: None,
            rx: None,
            last_snapshot: None,
            error_msg: None,
            loaded: false,
        }
    }
}

impl CameraView {
    pub fn ensure_cameras(&mut self) {
        if !self.loaded {
            self.refresh_cameras();
        }
    }

    pub fn refresh_cameras(&mut self) {
        self.cameras = enumerate_cameras();
        self.selected_idx = 0;
        self.loaded = true;
    }

    pub fn start(&mut self, diag: &mut DiagnosticState) {
        self.error_msg = None;
        self.live_fps = 0.0;
        self.stream_info = None;
        let (tx, rx) = mpsc::channel();
        self.rx = Some(rx);
        self.service.start_preview(self.selected_idx, tx);
        diag.update(
            ModuleKey::Camera,
            TestStatus::Testing,
            loc::t("Live Preview", "Preview Aktif"),
            Some(loc::t("Camera streaming...", "Kamera sedang aktif...").into()),
            Some(50.0),
        );
    }

    pub fn stop(&mut self) {
        self.service.stop_preview();
        self.rx = None;
        self.stream_info = None;
        self.live_fps = 0.0;
    }

    fn poll_events(&mut self, ctx: &egui::Context) {
        let mut got_frame = false;
        if let Some(rx) = &self.rx {
            while let Ok(ev) = rx.try_recv() {
                match ev {
                    CameraEvent::Started(info) => {
                        self.stream_info = Some(info);
                        self.error_msg = None;
                    }
                    CameraEvent::FrameReady => {
                        got_frame = true;
                    }
                    CameraEvent::Fps(f) => {
                        self.live_fps = f;
                    }
                    CameraEvent::Error(e) => {
                        self.error_msg = Some(e);
                        self.service.is_running = false;
                    }
                }
            }
        }

        if got_frame {
            if let Ok(guard) = self.service.latest_frame.lock() {
                if let Some(frame) = guard.as_ref() {
                    let img = ColorImage::from_rgba_unmultiplied(
                        [frame.width, frame.height],
                        &frame.rgba,
                    );
                    if let Some(tex) = &mut self.texture {
                        tex.set(img, TextureOptions::LINEAR);
                    } else {
                        self.texture = Some(ctx.load_texture(
                            "camera_live_feed",
                            img,
                            TextureOptions::LINEAR,
                        ));
                    }
                }
            }
        }

        if self.service.is_running {
            ctx.request_repaint();
        }
    }

    pub fn show(&mut self, ui: &mut Ui, p: &ThemePalette, diag: &mut DiagnosticState) {
        self.ensure_cameras();
        self.poll_events(ui.ctx());
        let running = self.service.is_running;

        page_header(
            ui,
            p,
            IconKind::Camera,
            VIOLET,
            loc::t("Camera Diagnostics", "Diagnostik Kamera"),
            loc::t(
                "Zero-copy native Media Foundation live preview, resolution/FPS monitor, mirror flip, and PNG snapshot.",
                "Preview live Media Foundation native, monitor resolusi/FPS, mode cermin, dan snapshot PNG.",
            ),
        );
        ui.add_space(12.0);

        // --- Controls Card ---
        let avail_w = ui.available_width();
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new(loc::t("Camera Device:", "Perangkat Kamera:"))
                        .strong()
                        .color(p.text_primary),
                );
                let cur = self
                    .cameras
                    .get(self.selected_idx)
                    .map(|c| c.name.as_str())
                    .unwrap_or_else(|| loc::t("No Camera Found", "Kamera Tidak Ditemukan"));

                let mut new_idx = None;
                egui::ComboBox::from_id_salt("camera_dev_combo")
                    .selected_text(cur)
                    .width((avail_w - 260.0).clamp(180.0, 420.0))
                    .show_ui(ui, |ui| {
                        for (idx, cam) in self.cameras.iter().enumerate() {
                            if ui.selectable_label(idx == self.selected_idx, &cam.name).clicked() {
                                new_idx = Some(idx);
                            }
                        }
                    });
                if let Some(idx) = new_idx {
                    self.selected_idx = idx;
                    if running {
                        self.start(diag);
                    }
                }

                if ui.button(loc::t("Refresh", "Segarkan")).clicked() {
                    self.refresh_cameras();
                }
            });

            ui.add_space(10.0);
            ui.horizontal_wrapped(|ui| {
                if running {
                    if solid_button(
                        ui,
                        loc::t("Stop Camera", "Hentikan Kamera"),
                        ROSE,
                        Vec2::new(140.0, 36.0),
                    )
                    .clicked()
                    {
                        self.stop();
                    }
                    if accent_button(
                        ui,
                        loc::t("Take PNG Snapshot", "Ambil Snapshot PNG"),
                        SKY,
                        false,
                        p.dark,
                        Vec2::new(165.0, 36.0),
                    )
                    .clicked()
                    {
                        match self.service.capture_snapshot() {
                            Ok(path) => {
                                self.last_snapshot = Some(path.display().to_string());
                                self.error_msg = None;
                            }
                            Err(e) => self.error_msg = Some(e),
                        }
                    }
                } else if solid_button(
                    ui,
                    loc::t("Start Camera", "Mulai Kamera"),
                    VIOLET,
                    Vec2::new(140.0, 36.0),
                )
                .clicked()
                {
                    self.start(diag);
                }

                ui.checkbox(
                    &mut self.mirror,
                    loc::t("Mirror Mode (Horizontal Flip)", "Mode Cermin (Flip Horizontal)"),
                );
            });

            if let Some(err) = &self.error_msg {
                ui.add_space(6.0);
                ui.label(RichText::new(err).color(ROSE).size(12.0));
            }
            if let Some(snap) = &self.last_snapshot {
                ui.add_space(6.0);
                ui.label(
                    RichText::new(format!(
                        "{}: {snap}",
                        loc::t("Snapshot saved to", "Snapshot tersimpan di")
                    ))
                    .color(GREEN)
                    .size(12.0),
                );
            }
        });

        ui.add_space(12.0);

        // --- Live Preview Viewport Card ---
        card_frame(p).show(ui, |ui| {
            ui.set_width(ui.available_width());
            let avail_w = ui.available_width();
            let view_h = (avail_w * 9.0 / 16.0).clamp(240.0, 460.0);
            let (stage, _) = ui.allocate_exact_size(Vec2::new(avail_w, view_h), Sense::hover());
            let painter = ui.painter();

            painter.rect(
                stage,
                CornerRadius::same(10),
                Color32::from_rgb(10, 14, 21),
                Stroke::new(1.0, p.border),
                StrokeKind::Inside,
            );

            if running {
                if let Some(tex) = &self.texture {
                    let ts = tex.resolution_vec2();
                    if ts.x > 0.0 && ts.y > 0.0 {
                        let scale = (stage.width() / ts.x).min(stage.height() / ts.y);
                        let draw_sz = ts * scale;
                        let img_rect = Rect::from_center_size(stage.center(), draw_sz);
                        let uv = if self.mirror {
                            Rect::from_min_max(Pos2::new(1.0, 0.0), Pos2::new(0.0, 1.0))
                        } else {
                            Rect::from_min_max(Pos2::ZERO, Pos2::new(1.0, 1.0))
                        };
                        painter.image(tex.id(), img_rect, uv, Color32::WHITE);
                    }
                } else {
                    painter.text(
                        stage.center(),
                        Align2::CENTER_CENTER,
                        loc::t("Initializing camera sensor...", "Menginisialisasi sensor kamera..."),
                        FontId::proportional(14.0),
                        Color32::from_rgb(160, 174, 192),
                    );
                }

                // Floating HUD badges (LIVE + Resolution + Measured FPS)
                let live_rect = Rect::from_min_size(
                    Pos2::new(stage.left() + 12.0, stage.top() + 12.0),
                    Vec2::new(66.0, 24.0),
                );
                painter.rect_filled(live_rect, CornerRadius::same(12), with_alpha(ROSE, 220));
                painter.circle_filled(
                    Pos2::new(live_rect.left() + 13.0, live_rect.center().y),
                    4.0,
                    Color32::WHITE,
                );
                painter.text(
                    Pos2::new(live_rect.left() + 24.0, live_rect.center().y),
                    Align2::LEFT_CENTER,
                    "LIVE",
                    FontId::proportional(11.5),
                    Color32::WHITE,
                );

                if let Some(info) = &self.stream_info {
                    let res_str = format!("{}  |  {:.1} FPS", info.resolution_text(), self.live_fps);
                    let galley = painter.layout_no_wrap(
                        res_str,
                        FontId::monospace(11.5),
                        Color32::WHITE,
                    );
                    let pad = Vec2::new(10.0, 5.0);
                    let pill = Rect::from_min_size(
                        Pos2::new(stage.right() - galley.size().x - pad.x * 2.0 - 12.0, stage.top() + 12.0),
                        galley.size() + pad * 2.0,
                    );
                    painter.rect_filled(pill, CornerRadius::same(12), Color32::from_rgba_unmultiplied(12, 16, 24, 195));
                    painter.galley(pill.min + pad, galley, Color32::WHITE);
                }
            } else {
                painter.text(
                    stage.center(),
                    Align2::CENTER_CENTER,
                    loc::t(
                        "Click 'Start Camera' to preview your webcam feed",
                        "Klik 'Mulai Kamera' untuk memulai preview kamera",
                    ),
                    FontId::proportional(14.0),
                    Color32::from_rgb(148, 163, 184),
                );
            }

            ui.add_space(12.0);
            ui.horizontal_wrapped(|ui| {
                ui.label(
                    RichText::new(loc::t("Test Verdict:", "Hasil Uji:"))
                        .strong()
                        .color(p.text_primary),
                );
                if solid_button(
                    ui,
                    loc::t("Camera Passed", "Kamera Lulus"),
                    GREEN,
                    Vec2::new(140.0, 34.0),
                )
                .clicked()
                {
                    let info_txt = self
                        .stream_info
                        .as_ref()
                        .map(|s| s.resolution_text())
                        .unwrap_or_else(|| loc::t("Camera feed verified", "Tampilan kamera terverifikasi").into());
                    diag.update(
                        ModuleKey::Camera,
                        TestStatus::Passed,
                        loc::t("Passed", "Lulus"),
                        Some(info_txt),
                        Some(100.0),
                    );
                }
                if accent_button(
                    ui,
                    loc::t("Camera Issue", "Kamera Bermasalah"),
                    ROSE,
                    false,
                    p.dark,
                    Vec2::new(150.0, 34.0),
                )
                .clicked()
                {
                    diag.update(
                        ModuleKey::Camera,
                        TestStatus::Failed,
                        loc::t("Failed", "Bermasalah"),
                        Some(loc::t("Camera issue flagged by user", "Masalah kamera ditandai pengguna").into()),
                        Some(100.0),
                    );
                }
                if let Some(info) = &self.stream_info {
                    status_pill(ui, &format!("{}x{}", info.width, info.height), VIOLET, p.dark);
                }
            });
        });
    }
}

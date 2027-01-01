use crate::models::TestStatus;
use crate::ui::icons::{paint_icon, IconKind};
use crate::ui::theme::{with_alpha, ThemePalette, AMBER, GREEN, ROSE, SKY};
use egui::{
    Align, Align2, Color32, CornerRadius, FontId, Frame, Label, Layout, Margin, Pos2, Rect,
    Response, RichText, Sense, Stroke, StrokeKind, Ui, Vec2,
};

pub fn card_frame(p: &ThemePalette) -> Frame {
    Frame::NONE
        .fill(p.bg_card)
        .stroke(Stroke::new(1.0, p.border))
        .corner_radius(CornerRadius::same(12))
        .inner_margin(Margin::same(16))
}

pub fn sub_card_frame(p: &ThemePalette) -> Frame {
    Frame::NONE
        .fill(p.bg_card_alt)
        .stroke(Stroke::new(1.0, p.border))
        .corner_radius(CornerRadius::same(10))
        .inner_margin(Margin::same(12))
}

pub fn status_color(status: TestStatus, p: &ThemePalette) -> Color32 {
    match status {
        TestStatus::Passed => GREEN,
        TestStatus::Testing => SKY,
        TestStatus::Warning => AMBER,
        TestStatus::Failed => ROSE,
        TestStatus::Untested => p.text_muted,
    }
}

fn pill_colors(color: Color32, dark: bool) -> (Color32, Color32, Color32) {
    let fill = with_alpha(color, if dark { 38 } else { 26 });
    let border = with_alpha(color, if dark { 112 } else { 95 });
    let fg = if dark {
        Color32::from_rgb(
            color.r().saturating_add(40),
            color.g().saturating_add(40),
            color.b().saturating_add(40),
        )
    } else {
        Color32::from_rgb(
            (color.r() as u16 * 72 / 100) as u8,
            (color.g() as u16 * 72 / 100) as u8,
            (color.b() as u16 * 72 / 100) as u8,
        )
    };
    (fill, border, fg)
}

fn draw_pill(
    ui: &mut Ui,
    text: &str,
    color: Color32,
    dark: bool,
    font_size: f32,
    pad_x: f32,
    pad_y: f32,
    radius: u8,
) {
    let (fill, border, fg) = pill_colors(color, dark);
    let bound_w = if ui.layout().main_wrap() {
        ui.max_rect().width()
    } else {
        ui.available_width()
    };
    let max_text_w = (bound_w - pad_x * 2.0).max(24.0);
    let mut job = egui::text::LayoutJob::single_section(
        text.to_owned(),
        egui::TextFormat::simple(FontId::proportional(font_size), fg),
    );
    job.wrap = egui::text::TextWrapping {
        max_width: max_text_w,
        max_rows: 1,
        break_anywhere: true,
        overflow_character: Some('…'),
    };
    let galley = ui.painter().layout_job(job);
    let sz = Vec2::new(
        (galley.size().x + pad_x * 2.0).ceil(),
        (galley.size().y + pad_y * 2.0).round().max(18.0),
    );
    let (rect, _) = ui.allocate_exact_size(sz, Sense::hover());
    let painter = ui.painter();
    painter.rect(
        rect,
        CornerRadius::same(radius),
        fill,
        Stroke::new(1.0, border),
        StrokeKind::Inside,
    );
    let text_pos = Pos2::new(
        rect.center().x - galley.size().x * 0.5,
        rect.center().y - galley.size().y * 0.5,
    );
    painter.galley(text_pos, galley, fg);
}

/// Compact pill badge that ALWAYS keeps its exact measured height (never stretches inside
/// `horizontal_centered` containers) and cleanly truncates if squeezed horizontally.
pub fn status_pill(ui: &mut Ui, text: &str, color: Color32, dark: bool) {
    draw_pill(ui, text, color, dark, 11.0, 8.0, 3.0, 6);
}

/// Extra-sleek titlebar/header badge matching the prior compact WinUI 3 chip (~19px tall).
pub fn compact_badge(ui: &mut Ui, text: &str, color: Color32, dark: bool) {
    draw_pill(ui, text, color, dark, 10.5, 7.0, 2.5, 5);
}

pub fn icon_badge(ui: &mut Ui, kind: IconKind, accent: Color32, size: f32, dark: bool) {
    let (rect, _) = ui.allocate_exact_size(Vec2::splat(size), Sense::hover());
    let p = ui.painter();
    p.rect(
        rect,
        CornerRadius::same((size * 0.26) as u8),
        with_alpha(accent, if dark { 40 } else { 28 }),
        Stroke::new(1.0, with_alpha(accent, if dark { 85 } else { 65 })),
        StrokeKind::Inside,
    );
    paint_icon(p, rect.shrink(size * 0.22), kind, accent);
}

pub fn page_header(
    ui: &mut Ui,
    p: &ThemePalette,
    icon: IconKind,
    accent: Color32,
    title: &str,
    subtitle: &str,
) {
    ui.horizontal(|ui| {
        icon_badge(ui, icon, accent, 40.0, p.dark);
        ui.add_space(4.0);
        ui.vertical(|ui| {
            ui.spacing_mut().item_spacing.y = 2.0;
            ui.label(
                RichText::new(title)
                    .size(20.0)
                    .strong()
                    .color(p.text_primary),
            );
            ui.label(
                RichText::new(subtitle)
                    .size(12.5)
                    .color(p.text_secondary),
            );
        });
    });
}

pub fn accent_button(
    ui: &mut Ui,
    text: &str,
    accent: Color32,
    active: bool,
    dark: bool,
    min_size: Vec2,
) -> Response {
    let desired = Vec2::new(min_size.x.max(72.0), min_size.y.max(32.0));
    let (rect, resp) = ui.allocate_exact_size(desired, Sense::click());
    let hovered = resp.hovered();

    let (fill, border, fg) = if active {
        (accent, accent, Color32::WHITE)
    } else if dark {
        let base_a = if hovered { 82 } else { 44 };
        (
            with_alpha(accent, base_a),
            with_alpha(accent, if hovered { 235 } else { 165 }),
            Color32::WHITE,
        )
    } else {
        let base_a = if hovered { 50 } else { 24 };
        (
            with_alpha(accent, base_a),
            with_alpha(accent, if hovered { 215 } else { 135 }),
            Color32::from_rgb(
                (accent.r() as u16 * 7 / 10) as u8,
                (accent.g() as u16 * 7 / 10) as u8,
                (accent.b() as u16 * 7 / 10) as u8,
            ),
        )
    };

    let painter = ui.painter();
    painter.rect(
        rect,
        CornerRadius::same(8),
        fill,
        Stroke::new(if active { 1.6 } else { 1.2 }, border),
        StrokeKind::Inside,
    );
    painter.text(
        rect.center(),
        Align2::CENTER_CENTER,
        text,
        FontId::proportional(13.0),
        fg,
    );
    if hovered {
        ui.ctx().set_cursor_icon(egui::CursorIcon::PointingHand);
    }
    resp
}

pub fn solid_button(ui: &mut Ui, text: &str, bg: Color32, min_size: Vec2) -> Response {
    let (rect, resp) = ui.allocate_exact_size(min_size, Sense::click());
    let fill = if resp.hovered() {
        Color32::from_rgb(
            bg.r().saturating_add(16),
            bg.g().saturating_add(16),
            bg.b().saturating_add(16),
        )
    } else {
        bg
    };
    let painter = ui.painter();
    painter.rect_filled(rect, CornerRadius::same(8), fill);
    painter.text(
        rect.center(),
        Align2::CENTER_CENTER,
        text,
        FontId::proportional(13.0),
        Color32::WHITE,
    );
    if resp.hovered() {
        ui.ctx().set_cursor_icon(egui::CursorIcon::PointingHand);
    }
    resp
}

pub fn progress_bar(ui: &mut Ui, p: &ThemePalette, frac: f32, color: Color32, height: f32) {
    let width = ui.available_width().max(40.0);
    let (rect, _) = ui.allocate_exact_size(Vec2::new(width, height), Sense::hover());
    let painter = ui.painter();
    let rad = CornerRadius::same((height * 0.5) as u8);
    painter.rect_filled(
        rect,
        rad,
        if p.dark {
            Color32::from_rgb(42, 47, 58)
        } else {
            Color32::from_rgb(226, 232, 240)
        },
    );
    let clamped = frac.clamp(0.0, 1.0);
    if clamped > 0.005 {
        let fill_rect =
            Rect::from_min_size(rect.min, Vec2::new(rect.width() * clamped, rect.height()));
        painter.rect_filled(fill_rect, rad, color);
    }
}

/// Strictly bounded column with natural vertical height (NEVER stretches to viewport height!).
pub fn sized_col(ui: &mut Ui, width: f32, min_height: f32, add_contents: impl FnOnce(&mut Ui)) {
    let w = width.max(60.0);
    ui.allocate_ui_with_layout(
        Vec2::new(w, min_height),
        Layout::top_down(Align::Min),
        |ui| {
            ui.set_min_width(w);
            ui.set_max_width(w);
            if min_height > 0.0 {
                ui.set_min_height(min_height);
            }
            add_contents(ui);
        },
    );
}

/// Responsive multi-column grid with exact equal column widths and optional exact uniform row height.
/// Passing `uniform_h > 0.0` guarantees every single card in every row is pixel-identically tall!
pub fn responsive_cards_grid<T>(
    ui: &mut Ui,
    items: &[T],
    min_col_w: f32,
    max_cols: usize,
    gap: f32,
    uniform_h: f32,
    mut render_item: impl FnMut(&mut Ui, usize, &T, f32),
) {
    let avail = (ui.available_width() - 2.0).max(160.0);
    let cols = responsive_cols(avail, min_col_w, max_cols);
    let col_w = ((avail - gap * (cols.saturating_sub(1)) as f32) / cols as f32)
        .floor()
        .max(110.0);

    for (row_idx, chunk) in items.chunks(cols).enumerate() {
        ui.horizontal_top(|ui| {
            ui.spacing_mut().item_spacing.x = gap;
            for (c_idx, item) in chunk.iter().enumerate() {
                let idx = row_idx * cols + c_idx;
                sized_col(ui, col_w, uniform_h, |ui| {
                    render_item(ui, idx, item, col_w);
                });
            }
        });
        ui.add_space(gap);
    }
}

/// Weighted 2-column responsive split (e.g. 1.6* / 1.0*) that wraps tightly around
/// natural content height and stacks cleanly into 1 full-width column below `min_split_w`.
pub fn weighted_two_col(
    ui: &mut Ui,
    left_weight: f32,
    right_weight: f32,
    min_split_w: f32,
    gap: f32,
    left_fn: impl FnOnce(&mut Ui),
    right_fn: impl FnOnce(&mut Ui),
) {
    let avail = (ui.available_width() - 2.0).max(180.0);
    if avail >= min_split_w {
        let usable = (avail - gap).max(160.0);
        let sum = (left_weight + right_weight).max(0.01);
        let lw = (usable * (left_weight / sum)).floor();
        let rw = (usable - lw).floor();
        ui.horizontal_top(|ui| {
            ui.spacing_mut().item_spacing.x = gap;
            sized_col(ui, lw, 0.0, left_fn);
            sized_col(ui, rw, 0.0, right_fn);
        });
    } else {
        sized_col(ui, avail, 0.0, left_fn);
        ui.add_space(gap);
        sized_col(ui, avail, 0.0, right_fn);
    }
}

/// Equal-height KPI card (strictly 88px tall, truncated single-line values so sibling tiles always align).
pub fn kpi_tile(
    ui: &mut Ui,
    p: &ThemePalette,
    label: &str,
    value: &str,
    sub: &str,
    accent: Color32,
) {
    const KPI_INNER_H: f32 = 60.0; // + 28px padding = 88px exact outer height
    card_frame(p)
        .inner_margin(Margin::same(14))
        .show(ui, |ui| {
            ui.set_min_size(Vec2::new(ui.available_width(), KPI_INNER_H));
            ui.set_max_height(KPI_INNER_H);
            ui.spacing_mut().item_spacing.y = 3.0;
            ui.add(
                Label::new(RichText::new(label).size(10.5).strong().color(p.text_muted))
                    .truncate(),
            );
            ui.add(
                Label::new(RichText::new(value).size(19.0).strong().color(accent)).truncate(),
            );
            if !sub.is_empty() {
                ui.add(Label::new(RichText::new(sub).size(11.5).color(p.text_secondary)).truncate());
            }
        });
}

pub fn responsive_cols(avail_width: f32, min_card_width: f32, max_cols: usize) -> usize {
    let raw = (avail_width / min_card_width).floor() as usize;
    raw.clamp(1, max_cols.max(1))
}

pub fn format_duration_hm(dur: std::time::Duration) -> String {
    let total_mins = dur.as_secs() / 60;
    if total_mins == 0 {
        return "-".into();
    }
    let h = total_mins / 60;
    let m = total_mins % 60;
    if h > 0 {
        format!("{h}h {m:02}m")
    } else {
        format!("{m}m")
    }
}

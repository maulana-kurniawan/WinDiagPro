use egui::{Color32, CornerRadius, Painter, Pos2, Rect, Shape, Stroke, StrokeKind, Vec2};
use std::f32::consts::TAU;

#[derive(Clone, Copy, PartialEq, Eq)]
#[allow(dead_code)]
pub enum IconKind {
    Home,
    Speaker,
    Microphone,
    Camera,
    Keyboard,
    Touchpad,
    Battery,
    Storage,
    Fan,
    Menu,
    Sun,
    Moon,
    Globe,
    ShieldCheck,
    Refresh,
    Nvme,
    Hdd,
    Usb,
    WinMinimize,
    WinMaximize,
    WinRestore,
    WinClose,
}

/// Draws crisp custom vector icons directly via `egui::Painter` so there are never missing
/// glyph boxes regardless of system fonts or DPI scaling.
pub fn paint_icon(painter: &Painter, rect: Rect, kind: IconKind, color: Color32) {
    paint_icon_angled(painter, rect, kind, color, 0.0);
}

pub fn paint_icon_angled(
    painter: &Painter,
    rect: Rect,
    kind: IconKind,
    color: Color32,
    angle: f32,
) {
    let c = rect.center();
    let s = rect.width().min(rect.height());
    let w = (s * 0.095).clamp(1.3, 2.6);
    let st = Stroke::new(w, color);

    match kind {
        IconKind::Home => {
            let roof = [
                Pos2::new(c.x - s * 0.38, c.y - s * 0.02),
                Pos2::new(c.x, c.y - s * 0.36),
                Pos2::new(c.x + s * 0.38, c.y - s * 0.02),
            ];
            painter.line_segment([roof[0], roof[1]], st);
            painter.line_segment([roof[1], roof[2]], st);
            let body = Rect::from_min_max(
                Pos2::new(c.x - s * 0.26, c.y - s * 0.04),
                Pos2::new(c.x + s * 0.26, c.y + s * 0.34),
            );
            painter.rect_stroke(body, CornerRadius::same(2), st, StrokeKind::Middle);
            let door = Rect::from_min_max(
                Pos2::new(c.x - s * 0.08, c.y + s * 0.10),
                Pos2::new(c.x + s * 0.08, c.y + s * 0.34),
            );
            painter.rect_filled(door, CornerRadius::same(1), color);
        }
        IconKind::Speaker => {
            let cone = vec![
                Pos2::new(c.x - s * 0.34, c.y - s * 0.13),
                Pos2::new(c.x - s * 0.16, c.y - s * 0.13),
                Pos2::new(c.x + s * 0.04, c.y - s * 0.31),
                Pos2::new(c.x + s * 0.04, c.y + s * 0.31),
                Pos2::new(c.x - s * 0.16, c.y + s * 0.13),
                Pos2::new(c.x - s * 0.34, c.y + s * 0.13),
            ];
            painter.add(Shape::convex_polygon(cone, color, Stroke::NONE));
            paint_arc(painter, Pos2::new(c.x + s * 0.08, c.y), s * 0.16, -0.75, 0.75, st);
            paint_arc(painter, Pos2::new(c.x + s * 0.08, c.y), s * 0.28, -0.82, 0.82, st);
        }
        IconKind::Microphone => {
            let cap = Rect::from_center_size(
                Pos2::new(c.x, c.y - s * 0.12),
                Vec2::new(s * 0.26, s * 0.42),
            );
            painter.rect_stroke(cap, CornerRadius::same((s * 0.13) as u8), st, StrokeKind::Middle);
            paint_arc(
                painter,
                Pos2::new(c.x, c.y - s * 0.03),
                s * 0.25,
                0.15,
                std::f32::consts::PI - 0.15,
                st,
            );
            painter.line_segment(
                [Pos2::new(c.x, c.y + s * 0.22), Pos2::new(c.x, c.y + s * 0.36)],
                st,
            );
            painter.line_segment(
                [
                    Pos2::new(c.x - s * 0.16, c.y + s * 0.36),
                    Pos2::new(c.x + s * 0.16, c.y + s * 0.36),
                ],
                st,
            );
        }
        IconKind::Camera => {
            let body = Rect::from_center_size(
                Pos2::new(c.x, c.y + s * 0.04),
                Vec2::new(s * 0.74, s * 0.50),
            );
            painter.rect_stroke(body, CornerRadius::same((s * 0.10) as u8), st, StrokeKind::Middle);
            let top = Rect::from_center_size(
                Pos2::new(c.x, c.y - s * 0.24),
                Vec2::new(s * 0.28, s * 0.12),
            );
            painter.rect_filled(top, CornerRadius::same(2), color);
            painter.circle_stroke(Pos2::new(c.x, c.y + s * 0.05), s * 0.14, st);
        }
        IconKind::Keyboard => {
            let body = Rect::from_center_size(c, Vec2::new(s * 0.80, s * 0.52));
            painter.rect_stroke(body, CornerRadius::same((s * 0.08) as u8), st, StrokeKind::Middle);
            for row in 0..2 {
                let y = body.top() + body.height() * (0.30 + row as f32 * 0.25);
                for col in 0..4 {
                    let x = body.left() + body.width() * (0.20 + col as f32 * 0.20);
                    painter.rect_filled(
                        Rect::from_center_size(Pos2::new(x, y), Vec2::new(s * 0.09, s * 0.07)),
                        CornerRadius::same(1),
                        color,
                    );
                }
            }
            painter.line_segment(
                [
                    Pos2::new(c.x - s * 0.18, body.bottom() - body.height() * 0.20),
                    Pos2::new(c.x + s * 0.18, body.bottom() - body.height() * 0.20),
                ],
                st,
            );
        }
        IconKind::Touchpad => {
            let body = Rect::from_center_size(c, Vec2::new(s * 0.76, s * 0.60));
            painter.rect_stroke(body, CornerRadius::same((s * 0.09) as u8), st, StrokeKind::Middle);
            let split_y = body.bottom() - body.height() * 0.30;
            painter.line_segment([Pos2::new(body.left(), split_y), Pos2::new(body.right(), split_y)], st);
            painter.line_segment([Pos2::new(c.x, split_y), Pos2::new(c.x, body.bottom())], st);
            painter.circle_filled(Pos2::new(c.x, body.top() + body.height() * 0.36), s * 0.07, color);
        }
        IconKind::Battery => {
            let body = Rect::from_center_size(
                Pos2::new(c.x - s * 0.04, c.y),
                Vec2::new(s * 0.66, s * 0.42),
            );
            painter.rect_stroke(body, CornerRadius::same((s * 0.07) as u8), st, StrokeKind::Middle);
            let tip = Rect::from_center_size(
                Pos2::new(body.right() + s * 0.055, c.y),
                Vec2::new(s * 0.08, s * 0.18),
            );
            painter.rect_filled(tip, CornerRadius::same(1), color);
            let fill = body.shrink(s * 0.08);
            let bar = Rect::from_min_max(
                fill.min,
                Pos2::new(fill.left() + fill.width() * 0.72, fill.max.y),
            );
            painter.rect_filled(bar, CornerRadius::same(2), color);
        }
        IconKind::Storage | IconKind::Nvme => {
            let body = Rect::from_center_size(c, Vec2::new(s * 0.74, s * 0.48));
            painter.rect_stroke(body, CornerRadius::same((s * 0.08) as u8), st, StrokeKind::Middle);
            let line_y = c.y + s * 0.08;
            painter.line_segment(
                [Pos2::new(body.left() + s * 0.08, line_y), Pos2::new(body.right() - s * 0.08, line_y)],
                Stroke::new(w * 0.8, color),
            );
            painter.circle_filled(Pos2::new(body.right() - s * 0.14, body.top() + s * 0.14), s * 0.05, color);
            painter.rect_filled(
                Rect::from_min_size(
                    Pos2::new(body.left() + s * 0.10, body.top() + s * 0.10),
                    Vec2::new(s * 0.24, s * 0.09),
                ),
                CornerRadius::same(2),
                color,
            );
        }
        IconKind::Hdd => {
            let body = Rect::from_center_size(c, Vec2::new(s * 0.62, s * 0.74));
            painter.rect_stroke(body, CornerRadius::same((s * 0.08) as u8), st, StrokeKind::Middle);
            painter.circle_stroke(Pos2::new(c.x, c.y - s * 0.06), s * 0.19, st);
            painter.circle_filled(Pos2::new(c.x, c.y - s * 0.06), s * 0.05, color);
            painter.line_segment(
                [Pos2::new(c.x - s * 0.16, body.bottom() - s * 0.11), Pos2::new(c.x + s * 0.16, body.bottom() - s * 0.11)],
                st,
            );
        }
        IconKind::Usb => {
            let body = Rect::from_center_size(Pos2::new(c.x, c.y + s * 0.08), Vec2::new(s * 0.44, s * 0.50));
            painter.rect_stroke(body, CornerRadius::same((s * 0.08) as u8), st, StrokeKind::Middle);
            let plug = Rect::from_center_size(Pos2::new(c.x, c.y - s * 0.26), Vec2::new(s * 0.28, s * 0.20));
            painter.rect_stroke(plug, CornerRadius::same(2), st, StrokeKind::Middle);
        }
        IconKind::Fan => {
            let r = s * 0.38;
            painter.circle_stroke(c, r, Stroke::new(w * 0.75, color.gamma_multiply(0.45)));
            for i in 0..5 {
                let a = angle + (i as f32) * (TAU / 5.0);
                let tip = Pos2::new(c.x + a.cos() * r * 0.85, c.y + a.sin() * r * 0.85);
                let side1 = Pos2::new(
                    c.x + (a - 0.42).cos() * r * 0.50,
                    c.y + (a - 0.42).sin() * r * 0.50,
                );
                let side2 = Pos2::new(
                    c.x + (a + 0.18).cos() * r * 0.58,
                    c.y + (a + 0.18).sin() * r * 0.58,
                );
                painter.add(Shape::convex_polygon(
                    vec![c, side1, tip, side2],
                    color,
                    Stroke::NONE,
                ));
            }
            painter.circle_filled(c, s * 0.09, color);
        }
        IconKind::Menu => {
            for i in -1..=1 {
                let y = c.y + (i as f32) * s * 0.22;
                painter.line_segment([Pos2::new(c.x - s * 0.30, y), Pos2::new(c.x + s * 0.30, y)], st);
            }
        }
        IconKind::Sun => {
            painter.circle_filled(c, s * 0.17, color);
            for i in 0..8 {
                let a = (i as f32) * (TAU / 8.0);
                let p1 = Pos2::new(c.x + a.cos() * s * 0.26, c.y + a.sin() * s * 0.26);
                let p2 = Pos2::new(c.x + a.cos() * s * 0.38, c.y + a.sin() * s * 0.38);
                painter.line_segment([p1, p2], st);
            }
        }
        IconKind::Moon => {
            paint_arc(painter, c, s * 0.29, 0.4, TAU - 1.2, st);
            paint_arc(
                painter,
                Pos2::new(c.x + s * 0.10, c.y - s * 0.08),
                s * 0.21,
                1.0,
                4.2,
                st,
            );
        }
        IconKind::Globe => {
            let r = s * 0.34;
            painter.circle_stroke(c, r, st);
            painter.line_segment([Pos2::new(c.x - r, c.y), Pos2::new(c.x + r, c.y)], Stroke::new(w * 0.85, color));
            painter.line_segment([Pos2::new(c.x, c.y - r), Pos2::new(c.x, c.y + r)], Stroke::new(w * 0.85, color));
            paint_arc(painter, Pos2::new(c.x - r * 0.42, c.y), r * 0.85, -0.75, 0.75, Stroke::new(w * 0.75, color));
            paint_arc(painter, Pos2::new(c.x + r * 0.42, c.y), r * 0.85, std::f32::consts::PI - 0.75, std::f32::consts::PI + 0.75, Stroke::new(w * 0.75, color));
        }
        IconKind::ShieldCheck => {
            let pts = vec![
                Pos2::new(c.x, c.y - s * 0.37),
                Pos2::new(c.x + s * 0.30, c.y - s * 0.24),
                Pos2::new(c.x + s * 0.27, c.y + s * 0.10),
                Pos2::new(c.x, c.y + s * 0.38),
                Pos2::new(c.x - s * 0.27, c.y + s * 0.10),
                Pos2::new(c.x - s * 0.30, c.y - s * 0.24),
            ];
            painter.add(Shape::closed_line(pts, st));
            painter.line_segment(
                [Pos2::new(c.x - s * 0.13, c.y + s * 0.01), Pos2::new(c.x - s * 0.02, c.y + s * 0.12)],
                st,
            );
            painter.line_segment(
                [Pos2::new(c.x - s * 0.02, c.y + s * 0.12), Pos2::new(c.x + s * 0.15, c.y - s * 0.10)],
                st,
            );
        }
        IconKind::Refresh => {
            let r = s * 0.30;
            paint_arc(painter, c, r, 0.35, TAU - 0.55, st);
            let tip = Pos2::new(c.x + r * (-0.55f32).cos(), c.y + r * (-0.55f32).sin());
            painter.line_segment([tip, Pos2::new(tip.x - s * 0.14, tip.y - s * 0.02)], st);
            painter.line_segment([tip, Pos2::new(tip.x + s * 0.03, tip.y - s * 0.15)], st);
        }
        IconKind::WinMinimize => {
            let thin = Stroke::new(1.25, color);
            let hw = s * 0.36;
            painter.line_segment([Pos2::new(c.x - hw, c.y + 0.5), Pos2::new(c.x + hw, c.y + 0.5)], thin);
        }
        IconKind::WinMaximize => {
            let thin = Stroke::new(1.25, color);
            let r = Rect::from_center_size(c, Vec2::splat(s * 0.66));
            painter.rect_stroke(r, CornerRadius::same(1), thin, StrokeKind::Inside);
        }
        IconKind::WinRestore => {
            let thin = Stroke::new(1.2, color);
            let sz = s * 0.52;
            let front = Rect::from_center_size(Pos2::new(c.x - s * 0.08, c.y + s * 0.08), Vec2::splat(sz));
            painter.rect_stroke(front, CornerRadius::same(1), thin, StrokeKind::Inside);
            // Top & right edges of back overlapping square
            let back_r = front.right() + s * 0.16;
            let back_t = front.top() - s * 0.16;
            let back_l = front.left() + s * 0.16;
            let back_b = front.bottom() - s * 0.16;
            painter.line_segment([Pos2::new(back_l, front.top()), Pos2::new(back_l, back_t)], thin);
            painter.line_segment([Pos2::new(back_l, back_t), Pos2::new(back_r, back_t)], thin);
            painter.line_segment([Pos2::new(back_r, back_t), Pos2::new(back_r, back_b)], thin);
            painter.line_segment([Pos2::new(back_r, back_b), Pos2::new(front.right(), back_b)], thin);
        }
        IconKind::WinClose => {
            let thin = Stroke::new(1.35, color);
            let d = s * 0.31;
            painter.line_segment([Pos2::new(c.x - d, c.y - d), Pos2::new(c.x + d, c.y + d)], thin);
            painter.line_segment([Pos2::new(c.x + d, c.y - d), Pos2::new(c.x - d, c.y + d)], thin);
        }
    }
}

pub fn paint_arc(
    painter: &Painter,
    center: Pos2,
    radius: f32,
    start_rad: f32,
    end_rad: f32,
    stroke: Stroke,
) {
    let span = (end_rad - start_rad).abs();
    let steps = ((span * radius * 1.1).ceil() as usize).clamp(32, 180);
    let pts: Vec<Pos2> = (0..=steps)
        .map(|i| {
            let t = i as f32 / steps as f32;
            let a = start_rad + (end_rad - start_rad) * t;
            Pos2::new(center.x + a.cos() * radius, center.y + a.sin() * radius)
        })
        .collect();
    painter.add(Shape::line(pts, stroke));
}

/// Paints an ultra-smooth 144-segment circular track ring (zero polygon facets at any DPI).
pub fn paint_smooth_ring(
    painter: &Painter,
    center: Pos2,
    radius: f32,
    thickness: f32,
    color: Color32,
) {
    let steps = 144usize;
    let pts: Vec<Pos2> = (0..steps)
        .map(|i| {
            let a = (i as f32 / steps as f32) * TAU;
            Pos2::new(center.x + a.cos() * radius, center.y + a.sin() * radius)
        })
        .collect();
    painter.add(Shape::closed_line(pts, Stroke::new(thickness, color)));
}

/// Paints an ultra-smooth anti-aliased progress arc with rounded endcaps (like WinUI 3 StrokeLineCap::Round).
pub fn paint_smooth_arc(
    painter: &Painter,
    center: Pos2,
    radius: f32,
    start_rad: f32,
    end_rad: f32,
    thickness: f32,
    color: Color32,
) {
    let span = (end_rad - start_rad).abs();
    if span < 0.001 {
        return;
    }
    if span >= TAU - 0.005 {
        paint_smooth_ring(painter, center, radius, thickness, color);
        return;
    }
    let steps = ((span * radius * 1.4).ceil() as usize).clamp(64, 180);
    let pts: Vec<Pos2> = (0..=steps)
        .map(|i| {
            let t = i as f32 / steps as f32;
            let a = start_rad + (end_rad - start_rad) * t;
            Pos2::new(center.x + a.cos() * radius, center.y + a.sin() * radius)
        })
        .collect();
    let cap_r = thickness * 0.5;
    if let Some(&first) = pts.first() {
        painter.circle_filled(first, cap_r, color);
    }
    painter.add(Shape::line(pts.clone(), Stroke::new(thickness, color)));
    if let Some(&last) = pts.last() {
        painter.circle_filled(last, cap_r, color);
    }
}

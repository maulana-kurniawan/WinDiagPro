use egui::{Color32, CornerRadius, FontData, FontDefinitions, FontFamily, Stroke, Visuals};
use std::sync::Arc;

// Brand & Semantic Accents
pub const SKY: Color32 = Color32::from_rgb(14, 165, 233);
pub const TEAL: Color32 = Color32::from_rgb(20, 184, 166);
pub const VIOLET: Color32 = Color32::from_rgb(139, 92, 246);
pub const EMERALD: Color32 = Color32::from_rgb(16, 185, 129);
pub const GREEN: Color32 = Color32::from_rgb(34, 197, 94);
pub const AMBER: Color32 = Color32::from_rgb(245, 158, 11);
pub const ROSE: Color32 = Color32::from_rgb(244, 63, 94);
pub const PINK: Color32 = Color32::from_rgb(236, 72, 153);
pub const CYAN: Color32 = Color32::from_rgb(6, 182, 212);

#[derive(Clone, Copy)]
pub struct ThemePalette {
    pub dark: bool,
    pub bg_canvas: Color32,
    pub bg_sidebar: Color32,
    pub bg_header: Color32,
    pub bg_card: Color32,
    pub bg_card_alt: Color32,
    pub bg_input: Color32,
    pub bg_hover: Color32,
    pub bg_active: Color32,
    pub border: Color32,
    pub border_strong: Color32,
    pub text_primary: Color32,
    pub text_secondary: Color32,
    pub text_muted: Color32,
    pub hero_top: Color32,
    pub hero_border: Color32,
    pub accent: Color32,
}

impl ThemePalette {
    pub fn dark() -> Self {
        Self {
            dark: true,
            bg_canvas: Color32::from_rgb(20, 22, 26),
            bg_sidebar: Color32::from_rgb(24, 26, 31),
            bg_header: Color32::from_rgb(22, 24, 29),
            bg_card: Color32::from_rgb(33, 36, 43),
            bg_card_alt: Color32::from_rgb(26, 29, 36),
            bg_input: Color32::from_rgb(40, 44, 54),
            bg_hover: Color32::from_rgb(45, 50, 61),
            bg_active: Color32::from_rgb(26, 52, 76),
            border: Color32::from_rgb(48, 53, 64),
            border_strong: Color32::from_rgb(66, 73, 88),
            text_primary: Color32::from_rgb(243, 246, 250),
            text_secondary: Color32::from_rgb(168, 178, 194),
            text_muted: Color32::from_rgb(122, 133, 150),
            hero_top: Color32::from_rgb(16, 36, 62),
            hero_border: Color32::from_rgb(34, 72, 114),
            accent: SKY,
        }
    }

    pub fn light() -> Self {
        Self {
            dark: false,
            bg_canvas: Color32::from_rgb(241, 245, 249),
            bg_sidebar: Color32::from_rgb(248, 250, 252),
            bg_header: Color32::from_rgb(255, 255, 255),
            bg_card: Color32::from_rgb(255, 255, 255),
            bg_card_alt: Color32::from_rgb(244, 247, 251),
            bg_input: Color32::from_rgb(241, 245, 249),
            bg_hover: Color32::from_rgb(228, 236, 246),
            bg_active: Color32::from_rgb(224, 242, 254),
            border: Color32::from_rgb(218, 226, 237),
            border_strong: Color32::from_rgb(186, 199, 217),
            text_primary: Color32::from_rgb(15, 23, 42),
            text_secondary: Color32::from_rgb(71, 85, 105),
            text_muted: Color32::from_rgb(100, 116, 139),
            hero_top: Color32::from_rgb(224, 242, 254),
            hero_border: Color32::from_rgb(147, 197, 253),
            accent: Color32::from_rgb(2, 132, 199),
        }
    }

    pub fn for_mode(dark: bool) -> Self {
        if dark {
            Self::dark()
        } else {
            Self::light()
        }
    }
}

pub fn with_alpha(c: Color32, a: u8) -> Color32 {
    Color32::from_rgba_unmultiplied(c.r(), c.g(), c.b(), a)
}

/// Loads native Windows Segoe UI & Consolas fonts so typography looks indistinguishable
/// from a modern Windows 11 app, with graceful fallback to egui's built-in fonts.
pub fn configure_fonts(ctx: &egui::Context) {
    let mut fonts = FontDefinitions::default();

    let win_fonts = std::env::var_os("WINDIR")
        .map(std::path::PathBuf::from)
        .unwrap_or_else(|| std::path::PathBuf::from(r"C:\Windows"))
        .join("Fonts");

    let try_load = |name: &str| std::fs::read(win_fonts.join(name)).ok();

    if let Some(bytes) = try_load("segoeui.ttf") {
        fonts.font_data.insert(
            "segoe_ui".to_owned(),
            Arc::new(FontData::from_owned(bytes)),
        );
        if let Some(fam) = fonts.families.get_mut(&FontFamily::Proportional) {
            fam.insert(0, "segoe_ui".to_owned());
        }
    }

    if let Some(bytes) = try_load("seguisym.ttf") {
        fonts.font_data.insert(
            "segoe_sym".to_owned(),
            Arc::new(FontData::from_owned(bytes)),
        );
        if let Some(fam) = fonts.families.get_mut(&FontFamily::Proportional) {
            fam.push("segoe_sym".to_owned());
        }
    }

    if let Some(bytes) = try_load("consola.ttf") {
        fonts.font_data.insert(
            "consolas".to_owned(),
            Arc::new(FontData::from_owned(bytes)),
        );
        if let Some(fam) = fonts.families.get_mut(&FontFamily::Monospace) {
            fam.insert(0, "consolas".to_owned());
        }
    }

    ctx.set_fonts(fonts);
}

pub fn apply_visuals(ctx: &egui::Context, dark: bool) {
    let p = ThemePalette::for_mode(dark);
    let mut visuals = if dark {
        Visuals::dark()
    } else {
        Visuals::light()
    };

    visuals.panel_fill = p.bg_canvas;
    visuals.window_fill = p.bg_card;
    visuals.extreme_bg_color = p.bg_card_alt;
    visuals.faint_bg_color = p.bg_card_alt;
    visuals.override_text_color = Some(p.text_primary);

    visuals.widgets.noninteractive.bg_fill = p.bg_card;
    visuals.widgets.noninteractive.weak_bg_fill = p.bg_card_alt;
    visuals.widgets.noninteractive.bg_stroke = Stroke::new(1.0, p.border);
    visuals.widgets.noninteractive.fg_stroke = Stroke::new(1.0, p.text_primary);
    visuals.widgets.noninteractive.corner_radius = CornerRadius::same(8);

    visuals.widgets.inactive.bg_fill = p.bg_input;
    visuals.widgets.inactive.weak_bg_fill = p.bg_input;
    visuals.widgets.inactive.bg_stroke = Stroke::new(1.0, p.border);
    visuals.widgets.inactive.fg_stroke = Stroke::new(1.0, p.text_primary);
    visuals.widgets.inactive.corner_radius = CornerRadius::same(8);

    visuals.widgets.hovered.bg_fill = p.bg_hover;
    visuals.widgets.hovered.weak_bg_fill = p.bg_hover;
    visuals.widgets.hovered.bg_stroke = Stroke::new(1.0, p.border_strong);
    visuals.widgets.hovered.fg_stroke = Stroke::new(1.2, p.text_primary);
    visuals.widgets.hovered.corner_radius = CornerRadius::same(8);

    visuals.widgets.active.bg_fill = p.bg_active;
    visuals.widgets.active.weak_bg_fill = p.bg_active;
    visuals.widgets.active.bg_stroke = Stroke::new(1.2, p.accent);
    visuals.widgets.active.fg_stroke = Stroke::new(1.4, p.text_primary);
    visuals.widgets.active.corner_radius = CornerRadius::same(8);

    visuals.selection.bg_fill = with_alpha(p.accent, if dark { 70 } else { 55 });
    visuals.selection.stroke = Stroke::new(1.0, p.accent);

    visuals.window_corner_radius = CornerRadius::same(12);
    visuals.menu_corner_radius = CornerRadius::same(10);
    visuals.window_stroke = Stroke::new(1.0, p.border);

    ctx.set_visuals(visuals);

    ctx.all_styles_mut(|st| {
        st.spacing.item_spacing = egui::vec2(10.0, 10.0);
        st.spacing.button_padding = egui::vec2(12.0, 7.0);
        st.spacing.slider_width = 180.0;
        st.spacing.scroll.bar_width = 8.0;
        st.spacing.scroll.floating = true;
    });
}

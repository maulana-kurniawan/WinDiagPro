#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod loc;
mod models;
mod services;
mod state;
mod ui;

use crate::models::ModuleKey;
use crate::ui::app::{WinDiagApp, APP_LOGO_PNG};
use eframe::egui;
use std::sync::Arc;

fn parse_cli_page() -> ModuleKey {
    let mut args = std::env::args().skip(1);
    while let Some(arg) = args.next() {
        if let Some(val) = arg.strip_prefix("--page=") {
            if let Some(m) = ModuleKey::from_cli(val) {
                return m;
            }
        } else if arg.eq_ignore_ascii_case("--page") {
            if let Some(val) = args.next() {
                if let Some(m) = ModuleKey::from_cli(&val) {
                    return m;
                }
            }
        }
    }
    ModuleKey::Dashboard
}

fn load_window_icon() -> Option<egui::IconData> {
    let img = image::load_from_memory(APP_LOGO_PNG).ok()?.to_rgba8();
    let (width, height) = img.dimensions();
    Some(egui::IconData {
        rgba: img.into_raw(),
        width,
        height,
    })
}

fn main() -> eframe::Result {
    let initial_page = parse_cli_page();

    let mut viewport = egui::ViewportBuilder::default()
        .with_title("WinDiag Pro")
        .with_decorations(false)
        .with_resizable(true)
        .with_inner_size([1180.0, 780.0])
        .with_min_inner_size([680.0, 480.0]);

    if let Some(icon) = load_window_icon() {
        viewport = viewport.with_icon(Arc::new(icon));
    }

    let options = eframe::NativeOptions {
        viewport,
        centered: true,
        ..Default::default()
    };

    eframe::run_native(
        "WinDiag Pro",
        options,
        Box::new(move |cc| Ok(Box::new(WinDiagApp::new(cc, initial_page)))),
    )
}

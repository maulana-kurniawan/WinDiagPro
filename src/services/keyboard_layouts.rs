use crate::loc;
use crate::models::{KeyDefinition, KeyboardLayoutMode};

pub fn localized_description(mode: KeyboardLayoutMode) -> &'static str {
    match mode {
        KeyboardLayoutMode::UsLaptop78Ultrabook => loc::t(
            "Modern laptop/ultrabook layout without Numpad and without Home/End/PgUp/PgDn column",
            "Layout laptop/ultrabook modern tanpa Numpad & tanpa kolom Home/End/PgUp/PgDn",
        ),
        KeyboardLayoutMode::UsLaptop84Compact => loc::t(
            "Compact 75% laptop layout without Numpad, with right Home/PgUp/PgDn/End navigation column",
            "Layout laptop 75% tanpa Numpad dengan kolom navigasi Home/PgUp/PgDn/End",
        ),
        KeyboardLayoutMode::UsLaptop101Numpad => loc::t(
            "Full 15\"/16\" notebook layout with integrated Numpad",
            "Layout laptop 15\"/16\" penuh dengan Numpad terintegrasi",
        ),
        KeyboardLayoutMode::UsDesktop104Ansi => loc::t(
            "Standard full-size ANSI desktop PC keyboard with Numpad",
            "Layout keyboard PC desktop standar penuh ANSI dengan Numpad",
        ),
        KeyboardLayoutMode::UsDesktop87Tkl => loc::t(
            "Tenkeyless desktop PC keyboard without Numpad and separate arrow cluster",
            "Layout keyboard PC desktop tanpa Numpad dengan klaster panah terpisah",
        ),
        KeyboardLayoutMode::IsoDesktop105UkEu => loc::t(
            "European / UK ISO desktop layout with tall Enter key and extra \\| key",
            "Layout ISO Eropa/UK dengan Enter tinggi & tombol \\| tambahan",
        ),
    }
}

pub fn get_layout(mode: KeyboardLayoutMode) -> (Vec<KeyDefinition>, f32, f32) {
    match mode {
        KeyboardLayoutMode::UsLaptop78Ultrabook => build_laptop_78_ultrabook(),
        KeyboardLayoutMode::UsLaptop84Compact => build_laptop_84_compact(),
        KeyboardLayoutMode::UsLaptop101Numpad => build_laptop_101_numpad(),
        KeyboardLayoutMode::UsDesktop104Ansi => build_desktop_full(false),
        KeyboardLayoutMode::UsDesktop87Tkl => build_desktop_tkl(),
        KeyboardLayoutMode::IsoDesktop105UkEu => build_desktop_full(true),
    }
}

fn k(
    id: &'static str,
    label: &'static str,
    virtual_key: i32,
    x: f32,
    y: f32,
    width: f32,
    height: f32,
    sub_label: Option<&'static str>,
    is_extended: Option<bool>,
) -> KeyDefinition {
    KeyDefinition {
        id,
        label,
        sub_label,
        virtual_key,
        is_extended,
        x,
        y,
        width,
        height,
    }
}

fn add_main_alpha_block(
    keys: &mut Vec<KeyDefinition>,
    start_y: f32,
    compact_right_shift: bool,
    laptop_bottom_row: bool,
    ultrabook_half_height_arrows: bool,
    is_iso: bool,
) {
    // Row 1: Number row (15.0u wide)
    let mut y = start_y;
    keys.push(k("Oem3", "`", 0xC0, 0.0, y, 1.0, 1.0, Some("~"), None));
    keys.push(k("D1", "1", 0x31, 1.0, y, 1.0, 1.0, Some("!"), None));
    keys.push(k("D2", "2", 0x32, 2.0, y, 1.0, 1.0, Some("@"), None));
    keys.push(k("D3", "3", 0x33, 3.0, y, 1.0, 1.0, Some("#"), None));
    keys.push(k("D4", "4", 0x34, 4.0, y, 1.0, 1.0, Some("$"), None));
    keys.push(k("D5", "5", 0x35, 5.0, y, 1.0, 1.0, Some("%"), None));
    keys.push(k("D6", "6", 0x36, 6.0, y, 1.0, 1.0, Some("^"), None));
    keys.push(k("D7", "7", 0x37, 7.0, y, 1.0, 1.0, Some("&"), None));
    keys.push(k("D8", "8", 0x38, 8.0, y, 1.0, 1.0, Some("*"), None));
    keys.push(k("D9", "9", 0x39, 9.0, y, 1.0, 1.0, Some("("), None));
    keys.push(k("D0", "0", 0x30, 10.0, y, 1.0, 1.0, Some(")"), None));
    keys.push(k("OemMinus", "-", 0xBD, 11.0, y, 1.0, 1.0, Some("_"), None));
    keys.push(k("OemPlus", "=", 0xBB, 12.0, y, 1.0, 1.0, Some("+"), None));
    keys.push(k("Back", "Backspace", 0x08, 13.0, y, 2.0, 1.0, None, None));

    // Row 2: QWERTY row
    y = start_y + 1.0;
    keys.push(k("Tab", "Tab", 0x09, 0.0, y, 1.5, 1.0, None, None));
    for (i, ch) in ["Q", "W", "E", "R", "T", "Y", "U", "I", "O", "P"].iter().enumerate() {
        keys.push(k(ch, ch, ch.as_bytes()[0] as i32, 1.5 + i as f32, y, 1.0, 1.0, None, None));
    }
    keys.push(k("Oem4", "[", 0xDB, 11.5, y, 1.0, 1.0, Some("{"), None));
    keys.push(k("Oem6", "]", 0xDD, 12.5, y, 1.0, 1.0, Some("}"), None));
    if is_iso {
        keys.push(k("Enter", "Enter", 0x0D, 13.75, y, 1.25, 2.0, None, Some(false)));
    } else {
        keys.push(k("Oem5", "\\", 0xDC, 13.5, y, 1.5, 1.0, Some("|"), None));
    }

    // Row 3: ASDF row
    y = start_y + 2.0;
    keys.push(k("Caps", "Caps", 0x14, 0.0, y, 1.75, 1.0, None, None));
    for (i, ch) in ["A", "S", "D", "F", "G", "H", "J", "K", "L"].iter().enumerate() {
        keys.push(k(ch, ch, ch.as_bytes()[0] as i32, 1.75 + i as f32, y, 1.0, 1.0, None, None));
    }
    keys.push(k("Oem1", ";", 0xBA, 10.75, y, 1.0, 1.0, Some(":"), None));
    keys.push(k("Oem7", "'", 0xDE, 11.75, y, 1.0, 1.0, Some("\""), None));
    if is_iso {
        keys.push(k("Oem5", "#", 0xDC, 12.75, y, 1.0, 1.0, Some("~"), None));
    } else {
        keys.push(k("Enter", "Enter", 0x0D, 12.75, y, 2.25, 1.0, None, Some(false)));
    }

    // Row 4: ZXCV row
    y = start_y + 3.0;
    if is_iso {
        keys.push(k("LShift", "Shift", 0xA0, 0.0, y, 1.25, 1.0, None, None));
        keys.push(k("Oem102", "\\", 0xE2, 1.25, y, 1.0, 1.0, Some("|"), None));
    } else {
        keys.push(k("LShift", "Shift", 0xA0, 0.0, y, 2.25, 1.0, None, None));
    }
    for (i, ch) in ["Z", "X", "C", "V", "B", "N", "M"].iter().enumerate() {
        keys.push(k(ch, ch, ch.as_bytes()[0] as i32, 2.25 + i as f32, y, 1.0, 1.0, None, None));
    }
    keys.push(k("OemComma", ",", 0xBC, 9.25, y, 1.0, 1.0, Some("<"), None));
    keys.push(k("OemPeriod", ".", 0xBE, 10.25, y, 1.0, 1.0, Some(">"), None));
    keys.push(k("Oem2", "/", 0xBF, 11.25, y, 1.0, 1.0, Some("?"), None));
    if compact_right_shift {
        keys.push(k("RShift", "Shift", 0xA1, 12.25, y, 1.75, 1.0, None, None));
        keys.push(k("Up", "Up", 0x26, 14.0, y, 1.0, 1.0, None, None));
    } else {
        keys.push(k("RShift", "Shift", 0xA1, 12.25, y, 2.75, 1.0, None, None));
    }

    // Row 5: Bottom modifier row (15.0u wide)
    y = start_y + 4.0;
    if ultrabook_half_height_arrows {
        keys.push(k("LCtrl", "Ctrl", 0xA2, 0.0, y, 1.25, 1.0, None, None));
        keys.push(k("LWin", "Win", 0x5B, 1.25, y, 1.25, 1.0, None, None));
        keys.push(k("LAlt", "Alt", 0xA4, 2.5, y, 1.25, 1.0, None, None));
        keys.push(k("Space", "Space", 0x20, 3.75, y, 6.25, 1.0, None, None));
        keys.push(k("RAlt", "Alt", 0xA5, 10.0, y, 1.0, 1.0, None, None));
        keys.push(k("RCtrl", "Ctrl", 0xA3, 11.0, y, 1.0, 1.0, None, None));
        keys.push(k("Left", "◀", 0x25, 12.0, y, 1.0, 1.0, None, None));
        keys.push(k("Up", "▲", 0x26, 13.0, y, 1.0, 0.5, None, None));
        keys.push(k("Down", "▼", 0x28, 13.0, y + 0.5, 1.0, 0.5, None, None));
        keys.push(k("Right", "▶", 0x27, 14.0, y, 1.0, 1.0, None, None));
    } else if laptop_bottom_row {
        keys.push(k("LCtrl", "Ctrl", 0xA2, 0.0, y, 1.25, 1.0, None, None));
        keys.push(k("LWin", "Win", 0x5B, 1.25, y, 1.25, 1.0, None, None));
        keys.push(k("LAlt", "Alt", 0xA4, 2.5, y, 1.25, 1.0, None, None));
        keys.push(k("Space", "Space", 0x20, 3.75, y, 6.25, 1.0, None, None));
        keys.push(k("RAlt", "Alt", 0xA5, 10.0, y, 1.0, 1.0, None, None));
        keys.push(k("Menu", "Menu", 0x5D, 11.0, y, 1.0, 1.0, None, None));
        keys.push(k("RCtrl", "Ctrl", 0xA3, 12.0, y, 1.0, 1.0, None, None));
        keys.push(k("Left", "◀", 0x25, 13.0, y, 1.0, 1.0, None, None));
        keys.push(k("Down", "▼", 0x28, 14.0, y, 1.0, 1.0, None, None));
    } else {
        keys.push(k("LCtrl", "Ctrl", 0xA2, 0.0, y, 1.25, 1.0, None, None));
        keys.push(k("LWin", "Win", 0x5B, 1.25, y, 1.25, 1.0, None, None));
        keys.push(k("LAlt", "Alt", 0xA4, 2.5, y, 1.25, 1.0, None, None));
        keys.push(k("Space", "Space", 0x20, 3.75, y, 6.25, 1.0, None, None));
        keys.push(k("RAlt", if is_iso { "AltGr" } else { "Alt" }, 0xA5, 10.0, y, 1.25, 1.0, None, None));
        keys.push(k("RWin", "Win", 0x5C, 11.25, y, 1.25, 1.0, None, None));
        keys.push(k("Menu", "Menu", 0x5D, 12.5, y, 1.25, 1.0, None, None));
        keys.push(k("RCtrl", "Ctrl", 0xA3, 13.75, y, 1.25, 1.0, None, None));
    }
}

fn add_function_keys_1_to_12(keys: &mut Vec<KeyDefinition>, start_x: f32, width: f32, height: f32) {
    const NAMES: [&str; 12] = [
        "F1", "F2", "F3", "F4", "F5", "F6", "F7", "F8", "F9", "F10", "F11", "F12",
    ];
    for (i, &name) in NAMES.iter().enumerate() {
        keys.push(k(name, name, 0x70 + i as i32, start_x + (i as f32) * width, 0.0, width, height, None, None));
    }
}

fn build_laptop_78_ultrabook() -> (Vec<KeyDefinition>, f32, f32) {
    let mut keys = Vec::with_capacity(82);
    keys.push(k("Esc", "Esc", 0x1B, 0.0, 0.0, 1.0, 0.85, None, None));
    add_function_keys_1_to_12(&mut keys, 1.0, 1.0, 0.85);
    keys.push(k("PrtSc", "PrtSc", 0x2C, 13.0, 0.0, 1.0, 0.85, None, None));
    keys.push(k("Del", "Del", 0x2E, 14.0, 0.0, 1.0, 0.85, None, None));
    add_main_alpha_block(&mut keys, 1.0, false, false, true, false);
    // Keep arrow glyph consistent on compact Up
    (keys, 15.0, 6.0)
}

fn build_laptop_84_compact() -> (Vec<KeyDefinition>, f32, f32) {
    let mut keys = Vec::with_capacity(88);
    keys.push(k("Esc", "Esc", 0x1B, 0.0, 0.0, 1.0, 0.85, None, None));
    add_function_keys_1_to_12(&mut keys, 1.0, 1.0, 0.85);
    keys.push(k("PrtSc", "PrtSc", 0x2C, 13.0, 0.0, 1.0, 0.85, None, None));
    keys.push(k("Ins", "Ins", 0x2D, 14.0, 0.0, 1.0, 0.85, None, None));
    keys.push(k("Del", "Del", 0x2E, 15.0, 0.0, 1.0, 0.85, None, None));

    add_main_alpha_block(&mut keys, 1.0, true, true, false, false);
    // Patch label of Up arrow to crisp triangle
    if let Some(up) = keys.iter_mut().find(|x| x.id == "Up") {
        up.label = "▲";
    }

    keys.push(k("Home", "Home", 0x24, 15.0, 1.0, 1.0, 1.0, None, None));
    keys.push(k("PgUp", "PgUp", 0x21, 15.0, 2.0, 1.0, 1.0, None, None));
    keys.push(k("PgDn", "PgDn", 0x22, 15.0, 3.0, 1.0, 1.0, None, None));
    keys.push(k("End", "End", 0x23, 15.0, 4.0, 1.0, 1.0, None, None));
    keys.push(k("Right", "▶", 0x27, 15.0, 5.0, 1.0, 1.0, None, None));

    (keys, 16.0, 6.0)
}

fn build_laptop_101_numpad() -> (Vec<KeyDefinition>, f32, f32) {
    let mut keys = Vec::with_capacity(106);
    let fw = 15.0 / 16.0;
    keys.push(k("Esc", "Esc", 0x1B, 0.0, 0.0, fw, 0.85, None, None));
    add_function_keys_1_to_12(&mut keys, fw, fw, 0.85);
    keys.push(k("PrtSc", "PrtSc", 0x2C, 13.0 * fw, 0.0, fw, 0.85, None, None));
    keys.push(k("Ins", "Ins", 0x2D, 14.0 * fw, 0.0, fw, 0.85, None, None));
    keys.push(k("Del", "Del", 0x2E, 15.0 * fw, 0.0, fw, 0.85, None, None));

    let np_x = 16.25;
    keys.push(k("Home", "Home", 0x24, np_x, 0.0, 1.0, 0.85, None, None));
    keys.push(k("End", "End", 0x23, np_x + 1.0, 0.0, 1.0, 0.85, None, None));
    keys.push(k("PgUp", "PgUp", 0x21, np_x + 2.0, 0.0, 1.0, 0.85, None, None));
    keys.push(k("PgDn", "PgDn", 0x22, np_x + 3.0, 0.0, 1.0, 0.85, None, None));

    add_main_alpha_block(&mut keys, 1.0, true, true, false, false);
    if let Some(up) = keys.iter_mut().find(|x| x.id == "Up") {
        up.label = "▲";
    }
    keys.push(k("Right", "▶", 0x27, 15.0, 5.0, 1.0, 1.0, None, None));

    add_numpad_cluster(&mut keys, np_x, 1.0);
    (keys, 20.25, 6.0)
}

fn build_desktop_full(is_iso: bool) -> (Vec<KeyDefinition>, f32, f32) {
    let mut keys = Vec::with_capacity(108);
    add_desktop_function_and_nav_cluster(&mut keys);
    add_main_alpha_block(&mut keys, 1.3, false, false, false, is_iso);
    add_numpad_cluster(&mut keys, 18.7, 1.3);
    (keys, 22.7, 6.3)
}

fn build_desktop_tkl() -> (Vec<KeyDefinition>, f32, f32) {
    let mut keys = Vec::with_capacity(90);
    add_desktop_function_and_nav_cluster(&mut keys);
    add_main_alpha_block(&mut keys, 1.3, false, false, false, false);
    (keys, 18.35, 6.3)
}

fn add_desktop_function_and_nav_cluster(keys: &mut Vec<KeyDefinition>) {
    keys.push(k("Esc", "Esc", 0x1B, 0.0, 0.0, 1.0, 1.0, None, None));
    for (i, (id, vk)) in [("F1", 0x70), ("F2", 0x71), ("F3", 0x72), ("F4", 0x73)].iter().enumerate() {
        keys.push(k(id, id, *vk, 2.0 + i as f32, 0.0, 1.0, 1.0, None, None));
    }
    for (i, (id, vk)) in [("F5", 0x74), ("F6", 0x75), ("F7", 0x76), ("F8", 0x77)].iter().enumerate() {
        keys.push(k(id, id, *vk, 6.5 + i as f32, 0.0, 1.0, 1.0, None, None));
    }
    for (i, (id, vk)) in [("F9", 0x78), ("F10", 0x79), ("F11", 0x7A), ("F12", 0x7B)].iter().enumerate() {
        keys.push(k(id, id, *vk, 11.0 + i as f32, 0.0, 1.0, 1.0, None, None));
    }

    let nav_x = 15.35;
    let main_y = 1.3;
    keys.push(k("PrtSc", "PrtSc", 0x2C, nav_x, 0.0, 1.0, 1.0, None, None));
    keys.push(k("ScrLk", "ScrLk", 0x91, nav_x + 1.0, 0.0, 1.0, 1.0, None, None));
    keys.push(k("Pause", "Pause", 0x13, nav_x + 2.0, 0.0, 1.0, 1.0, None, None));

    keys.push(k("Ins", "Ins", 0x2D, nav_x, main_y, 1.0, 1.0, None, None));
    keys.push(k("Home", "Home", 0x24, nav_x + 1.0, main_y, 1.0, 1.0, None, None));
    keys.push(k("PgUp", "PgUp", 0x21, nav_x + 2.0, main_y, 1.0, 1.0, None, None));

    keys.push(k("Del", "Del", 0x2E, nav_x, main_y + 1.0, 1.0, 1.0, None, None));
    keys.push(k("End", "End", 0x23, nav_x + 1.0, main_y + 1.0, 1.0, 1.0, None, None));
    keys.push(k("PgDn", "PgDn", 0x22, nav_x + 2.0, main_y + 1.0, 1.0, 1.0, None, None));

    keys.push(k("Up", "▲", 0x26, nav_x + 1.0, main_y + 3.0, 1.0, 1.0, None, None));
    keys.push(k("Left", "◀", 0x25, nav_x, main_y + 4.0, 1.0, 1.0, None, None));
    keys.push(k("Down", "▼", 0x28, nav_x + 1.0, main_y + 4.0, 1.0, 1.0, None, None));
    keys.push(k("Right", "▶", 0x27, nav_x + 2.0, main_y + 4.0, 1.0, 1.0, None, None));
}

fn add_numpad_cluster(keys: &mut Vec<KeyDefinition>, np_x: f32, start_y: f32) {
    keys.push(k("NumLock", "Num", 0x90, np_x, start_y, 1.0, 1.0, None, None));
    keys.push(k("NumDiv", "/", 0x6F, np_x + 1.0, start_y, 1.0, 1.0, None, None));
    keys.push(k("NumMul", "*", 0x6A, np_x + 2.0, start_y, 1.0, 1.0, None, None));
    keys.push(k("NumSub", "-", 0x6D, np_x + 3.0, start_y, 1.0, 1.0, None, None));

    keys.push(k("Num7", "7", 0x67, np_x, start_y + 1.0, 1.0, 1.0, Some("Home"), None));
    keys.push(k("Num8", "8", 0x68, np_x + 1.0, start_y + 1.0, 1.0, 1.0, Some("▲"), None));
    keys.push(k("Num9", "9", 0x69, np_x + 2.0, start_y + 1.0, 1.0, 1.0, Some("PgUp"), None));
    keys.push(k("NumAdd", "+", 0x6B, np_x + 3.0, start_y + 1.0, 1.0, 2.0, None, None));

    keys.push(k("Num4", "4", 0x64, np_x, start_y + 2.0, 1.0, 1.0, Some("◀"), None));
    keys.push(k("Num5", "5", 0x65, np_x + 1.0, start_y + 2.0, 1.0, 1.0, None, None));
    keys.push(k("Num6", "6", 0x66, np_x + 2.0, start_y + 2.0, 1.0, 1.0, Some("▶"), None));

    keys.push(k("Num1", "1", 0x61, np_x, start_y + 3.0, 1.0, 1.0, Some("End"), None));
    keys.push(k("Num2", "2", 0x62, np_x + 1.0, start_y + 3.0, 1.0, 1.0, Some("▼"), None));
    keys.push(k("Num3", "3", 0x63, np_x + 2.0, start_y + 3.0, 1.0, 1.0, Some("PgDn"), None));
    keys.push(k("NumEnter", "Enter", 0x0D, np_x + 3.0, start_y + 3.0, 1.0, 2.0, None, Some(true)));

    keys.push(k("Num0", "0", 0x60, np_x, start_y + 4.0, 2.0, 1.0, Some("Ins"), None));
    keys.push(k("NumDot", ".", 0x6E, np_x + 2.0, start_y + 4.0, 1.0, 1.0, Some("Del"), None));
}

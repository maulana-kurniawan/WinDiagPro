use std::path::PathBuf;
use std::sync::atomic::{AtomicU8, Ordering};

#[derive(Debug, Clone, Copy, PartialEq, Eq)]
pub enum AppLanguage {
    English = 0,
    Indonesian = 1,
}

static CURRENT_LANG: AtomicU8 = AtomicU8::new(255); // 255 = uninitialized

fn pref_path() -> Option<PathBuf> {
    std::env::var_os("LOCALAPPDATA")
        .map(|base| PathBuf::from(base).join("WinDiagPro").join("language.txt"))
}

fn detect_initial_language() -> AppLanguage {
    if let Some(path) = pref_path() {
        if let Ok(raw) = std::fs::read_to_string(path) {
            match raw.trim().to_ascii_lowercase().as_str() {
                "id" => return AppLanguage::Indonesian,
                "en" => return AppLanguage::English,
                _ => {}
            }
        }
    }

    #[cfg(windows)]
    {
        // Primary language ID for Indonesian is 0x21 (LANG_INDONESIAN)
        let lang_id = unsafe { GetUserDefaultUILanguage() };
        if (lang_id & 0x03FF) == 0x21 {
            return AppLanguage::Indonesian;
        }
    }

    AppLanguage::English
}

#[cfg(windows)]
extern "system" {
    fn GetUserDefaultUILanguage() -> u16;
}

pub fn init() {
    if CURRENT_LANG.load(Ordering::Relaxed) == 255 {
        let initial = detect_initial_language();
        CURRENT_LANG.store(initial as u8, Ordering::Relaxed);
    }
}

pub fn current() -> AppLanguage {
    let v = CURRENT_LANG.load(Ordering::Relaxed);
    if v == 255 {
        init();
        return current();
    }
    if v == AppLanguage::Indonesian as u8 {
        AppLanguage::Indonesian
    } else {
        AppLanguage::English
    }
}

pub fn is_id() -> bool {
    current() == AppLanguage::Indonesian
}

pub fn set_language(lang: AppLanguage) {
    CURRENT_LANG.store(lang as u8, Ordering::Relaxed);
    if let Some(path) = pref_path() {
        if let Some(parent) = path.parent() {
            let _ = std::fs::create_dir_all(parent);
        }
        let code = if lang == AppLanguage::Indonesian { "id" } else { "en" };
        let _ = std::fs::write(path, code);
    }
}

#[allow(dead_code)]
pub fn toggle_language() -> AppLanguage {
    let next = if is_id() {
        AppLanguage::English
    } else {
        AppLanguage::Indonesian
    };
    set_language(next);
    next
}

#[inline]
pub fn t<'a>(en: &'a str, id: &'a str) -> &'a str {
    if is_id() { id } else { en }
}

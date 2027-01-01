use crate::loc;
use crate::models::{ModuleKey, ModuleSummary, TestStatus};
use std::collections::HashMap;

pub struct DiagnosticState {
    modules: HashMap<ModuleKey, ModuleSummary>,
}

impl Default for DiagnosticState {
    fn default() -> Self {
        let mut s = Self {
            modules: HashMap::new(),
        };
        s.register(ModuleKey::Speaker, [14, 165, 233]);
        s.register(ModuleKey::Microphone, [20, 184, 166]);
        s.register(ModuleKey::Camera, [139, 92, 246]);
        s.register(ModuleKey::Keyboard, [16, 185, 129]);
        s.register(ModuleKey::Battery, [34, 197, 94]);
        s.register(ModuleKey::Storage, [245, 158, 11]);
        s.register(ModuleKey::Fan, [6, 182, 212]);
        s.register(ModuleKey::Touchpad, [236, 72, 153]);
        s.refresh_localization();
        s
    }
}

impl DiagnosticState {
    fn register(&mut self, key: ModuleKey, accent_rgb: [u8; 3]) {
        self.modules.insert(
            key,
            ModuleSummary {
                key,
                accent_rgb,
                status: TestStatus::Untested,
                status_text: String::new(),
                detail_text: String::new(),
                progress: 0.0,
            },
        );
    }

    pub fn module_title(key: ModuleKey) -> &'static str {
        match key {
            ModuleKey::Dashboard => "Dashboard",
            ModuleKey::Speaker => "Speaker & Audio",
            ModuleKey::Microphone => loc::t("Microphone", "Mikrofon"),
            ModuleKey::Camera => loc::t("Camera", "Kamera"),
            ModuleKey::Keyboard => "Keyboard",
            ModuleKey::Touchpad => "Touchpad",
            ModuleKey::Battery => loc::t("Battery & Health", "Baterai & Health"),
            ModuleKey::Storage => "SSD & HDD Health",
            ModuleKey::Fan => loc::t("Cooling & Fans", "Kipas & Pendingin"),
        }
    }

    #[allow(dead_code)]
    pub fn module_subtitle(key: ModuleKey) -> &'static str {
        match key {
            ModuleKey::Speaker => loc::t(
                "Left, right & stereo channel test",
                "Tes saluran kiri, kanan & stereo",
            ),
            ModuleKey::Microphone => loc::t(
                "Live waveform, dB, record & playback",
                "Gelombang suara, dB, rekam & playback",
            ),
            ModuleKey::Camera => loc::t(
                "Live preview, resolution & snapshot",
                "Preview live, resolusi & foto",
            ),
            ModuleKey::Keyboard => loc::t(
                "6 ANSI / ISO layouts + green highlight",
                "6 layout ANSI / ISO + highlight hijau",
            ),
            ModuleKey::Battery => loc::t(
                "Capacity, wear level & history",
                "Kapasitas, wear level & riwayat",
            ),
            ModuleKey::Storage => loc::t(
                "S.M.A.R.T., temp, wear & partitions",
                "S.M.A.R.T., suhu, wear & partisi",
            ),
            ModuleKey::Fan => loc::t(
                "Fan count, speed & spin tests",
                "Jumlah kipas, RPM & tes putaran",
            ),
            ModuleKey::Touchpad => loc::t(
                "1:1 green overlay, multi-touch & clicks",
                "Overlay hijau 1:1, multi-jari & klik",
            ),
            ModuleKey::Dashboard => "",
        }
    }

    pub fn refresh_localization(&mut self) {
        let defaults = [
            (
                ModuleKey::Speaker,
                loc::t("Ready", "Siap Diuji"),
                loc::t(
                    "Test left, right, stereo output + live VU meter",
                    "Uji output kiri, kanan, keduanya + VU meter",
                ),
            ),
            (
                ModuleKey::Microphone,
                loc::t("Ready", "Siap Diuji"),
                loc::t(
                    "Live voice oscilloscope, record & replay audio",
                    "Uji input suara live, rekam & putar ulang",
                ),
            ),
            (
                ModuleKey::Camera,
                loc::t("Ready", "Siap Diuji"),
                loc::t(
                    "Live video feed, camera switch, mirror & snapshot",
                    "Preview langsung, ganti kamera, mirror & snapshot",
                ),
            ),
            (
                ModuleKey::Keyboard,
                loc::t("0% Tested", "0% Teruji"),
                loc::t(
                    "Keys turn green when pressed + system keys locked",
                    "Tombol berubah hijau saat ditekan + tombol sistem terkunci",
                ),
            ),
            (
                ModuleKey::Battery,
                loc::t("Loading...", "Memuat..."),
                loc::t(
                    "Interactive stats equivalent to powercfg batteryreport",
                    "Statistik interaktif setara powercfg batteryreport",
                ),
            ),
            (
                ModuleKey::Storage,
                loc::t("Loading...", "Memuat..."),
                loc::t(
                    "Inspect NVMe SSD, SATA SSD & HDD health",
                    "Cek kesehatan NVMe SSD, SATA SSD & HDD",
                ),
            ),
            (
                ModuleKey::Fan,
                loc::t("Loading...", "Memuat..."),
                loc::t(
                    "Detect physical fans, live temps & spin tests",
                    "Deteksi kipas, suhu & uji putaran kipas",
                ),
            ),
            (
                ModuleKey::Touchpad,
                loc::t("0% Area", "0% Area"),
                loc::t(
                    "1:1 touch coverage overlay, scroll & gesture guard",
                    "Area sentuhan hijau 1:1, scroll & proteksi gestur",
                ),
            ),
        ];

        for (key, st, det) in defaults {
            if let Some(m) = self.modules.get_mut(&key) {
                if m.status == TestStatus::Untested {
                    m.status_text = st.into();
                    m.detail_text = det.into();
                }
            }
        }
    }

    pub fn update(
        &mut self,
        key: ModuleKey,
        status: TestStatus,
        status_text: impl Into<String>,
        detail_text: Option<String>,
        progress: Option<f32>,
    ) {
        if let Some(m) = self.modules.get_mut(&key) {
            m.status = status;
            m.status_text = status_text.into();
            if let Some(d) = detail_text {
                m.detail_text = d;
            }
            if let Some(p) = progress {
                m.progress = p.clamp(0.0, 100.0);
            }
        }
    }

    pub fn get(&self, key: ModuleKey) -> Option<&ModuleSummary> {
        self.modules.get(&key)
    }

    #[allow(dead_code)]
    pub fn checked_count(&self) -> usize {
        ModuleKey::ALL_MODULES
            .iter()
            .filter(|k| self.modules.get(k).is_some_and(|m| m.status != TestStatus::Untested))
            .count()
    }
}

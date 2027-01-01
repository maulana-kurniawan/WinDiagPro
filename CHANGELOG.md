# Changelog

Semua perubahan penting pada **WinDiag Pro** dicatat pada file ini.

## [2.0.0] - 2027-01-01

### Changed
- **Full Pure-Rust Rewrite (Single Standalone EXE)**: Rewrote WinDiag Pro entirely in Rust using `eframe` / `egui` (OpenGL) and native Windows APIs (`windows`, `wmi`, `cpal`, Media Foundation, HID Raw Input, NVMe IOCTL) with statically linked CRT (`+crt-static`).
- **Zero External Dependencies**: Completely removed .NET 8, WinUI 3 / Windows App SDK, and WebView2/Electron requirements — runs directly from a single lightweight `WinDiagPro.exe`.
- **Modern Responsive Native UI**: Custom Fluent-inspired Dark/Light themes with native Windows 11 DWM titlebar sync, crisp vector icons, Segoe UI typography, live bilingual `EN / ID` switching, and fluid responsive layouts across all 9 diagnostic views.
- **Full Hardware Feature Parity**: Preserved all 9 diagnostic modules including 6 Lenovo-style keyboard layouts (default 78-Key Ultrabook), 1:1 Precision Touchpad green overlay with cursor lock (`ESC` restore) & Windows 11 `TouchpadGesturesController` COM ABI, zero-copy live Media Foundation camera preview, race-free WASAPI speaker/microphone tests, interactive Battery Capacity History chart, NVMe/SATA S.M.A.R.T. + quick read benchmark, and antivirus-safe Fan/Thermal diagnostics with 2×2 colored controls & gradual 20% → 100% Ramp-Up (86°C safety cutoff).
- **Updated Build & Release Automation**: Updated `build.bat`, `run.ps1`, `release.bat`, `release.sh`, and `.github/workflows/release.yml` to compile and publish both a standalone `WinDiagPro-vX.Y.Z-win-x64.exe` and portable ZIP with SHA-256 checksums.

## [1.0.4] - 2026-12-24

### Changes
- Maintenance release v1.0.4

## [1.0.3] - 2026-12-24

### Changes
- fix(fan): distinct 2x2 buttons, Idle/Auto status feedback, and gradual ramp-up

## [1.0.2] - 2026-12-19

### Changes
- fix(ui): make Keyboard, Touchpad, Battery, Storage, and Fan pages responsive
- fix(ui): make Dashboard, Speaker, Microphone, and Camera pages responsive
- feat(layout): add ResponsiveLayoutHelper and text-wrapping shared styles
- fix(sidebar): center collapsed sidebar icons and add DPI-aware responsive shell
- fix(audio): keep speaker Stop button active when switching channels

## [1.0.1] - 2026-12-03

### Changes
- init

## [1.0.0] - 2026-12-01

### Added
- **Dashboard Sistem**: Info perangkat real-time (Model, CPU, GPU, RAM, OS Build), scan kesehatan cepat, Mica backdrop Windows 11, tema Gelap/Terang, dan manifest `requireAdministrator` otomatis.
- **Speaker & Audio Diagnostics**: Tes saluran Kiri (L), Kanan (R), Stereo (L+R), dan Otomatis via WASAPI dengan animasi speaker & Stereo VU Meter live serta 5 nada uji.
- **Mikrofon Diagnostics**: Osiloskop suara real-time, level meter dBFS + Peak Hold, rekam & putar ulang suara uji, serta Live Monitor (Loopback).
- **Kamera Diagnostics**: Preview real-time (`MediaCapture` + `MediaFrameReader`), switcher multi-kamera, FPS meter, mode cermin, dan snapshot PNG.
- **Keyboard Diagnostics**: 3 layout interaktif (Laptop Full + Numpad, PC Full 104-Key + Numpad, Laptop Tanpa Numpad) dengan highlight tombol hijau, NKRO rollover, dan kunci tombol sistem.
- **Touchpad Diagnostics (Green Overlay)**: Grid presisi 12×8 (96 zona) dengan Precision Touchpad 1:1 HID multi-jari, kursor transparan native WinUI 3 + Kunci Kursor (`ESC`), deteksi scroll 2 jari & klik kiri/kanan, serta intersepsi gestur 3/4/5 jari resmi Windows 11 (`TouchpadGesturesController`).
- **Battery Health & Stats**: Health Ring Gauge, Design vs Full Charge Capacity, Wear Level, Cycle Count, tegangan/daya live, grafik riwayat kapasitas interaktif setara `powercfg /batteryreport`, dan ekspor HTML report.
- **SSD & HDD Health (S.M.A.R.T.)**: Deteksi NVMe SSD, SATA SSD, HDD, & USB dengan NVMe SMART Health Log (`DeviceIoControl`), SATA SMART WMI, suhu, wear level, TBW, jam pakai, partisi, dan tes baca cepat.
- **Kipas & Pendingin**: Deteksi kipas fisik akurat (Intel IPF/ACPI & driver resmi NVIDIA NVML), suhu real-time, animasi kipas, kontrol PWM langsung (GPU/OEM yang mendukung), serta 4 profil uji putaran aman (Idle / Sedang / Kencang / Ramp dengan proteksi 86°C) — 100% bebas driver kernel `WinRing0`.

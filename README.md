<div align="center">

<img src="assets/AppLogo.png" alt="WinDiag Pro Logo" width="112" height="112" />

# WinDiag Pro

**Ultra-Lightweight Pure-Rust Windows Hardware Diagnostics Suite (Single Standalone EXE)**

Comprehensive, interactive hardware testing for **Speakers**, **Microphone**, **Camera**, **Keyboard (6 Layouts)**, **1:1 Precision Touchpad (Green Overlay)**, **Battery Health Analytics**, **SSD/HDD S.M.A.R.T.**, and **Cooling & Fans** — compiled into **one standalone native executable** with **zero external runtime dependencies** (no .NET, no WinUI 3, no WebView2/Electron, no VC++ Redistributable), bilingual (**English / Indonesian**), and **100% free of third-party kernel drivers (antivirus-safe)**.

<p>
  <img src="https://img.shields.io/badge/Windows-11%20%7C%2010-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11 | 10" />
  <img src="https://img.shields.io/badge/Rust-Pure%20Native%20UI-DEA584?style=for-the-badge&logo=rust&logoColor=black" alt="Pure Rust Native" />
  <img src="https://img.shields.io/badge/Single%20EXE-Zero%20External%20Deps-0EA5E9?style=for-the-badge" alt="Single Standalone EXE" />
  <img src="https://img.shields.io/badge/Languages-EN%20%7C%20ID-14B8A6?style=for-the-badge" alt="Bilingual EN / ID" />
  <img src="https://img.shields.io/badge/Drivers-Zero%20WinRing0%20%E2%9C%93-22C55E?style=for-the-badge" alt="Antivirus Safe" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-F59E0B?style=for-the-badge" alt="MIT License" /></a>
</p>

</div>

> [!WARNING]
> **Vibe Coded App — Use at Your Own Risk**
>
> This application was developed as a **vibe-coded app** (**Assisted with Gemini 4 Neon (Extra High)**). Review the source code before running, use at your own risk, and expect occasional quirks across different laptop/PC hardware configurations and OEM firmware/EC implementations.
>
> Per the **MIT License** ([LICENSE](LICENSE)), this software is provided **"AS IS", WITHOUT WARRANTY OF ANY KIND**.

---

## ✨ Key Features

| Module | Capabilities & Highlights |
| :--- | :--- |
| 🏠 **Overview Dashboard** | Real-time device summary (Model, CPU, GPU, RAM, OS Build), one-click **Quick Scan**, module progress tracker, **Dark / Light** theme toggle (synced with native Windows 11 titlebar), live **EN / ID** language switcher, and fluid responsive cards at any window size. |
| 🔊 **Speaker & Audio** | Test **Left (L)**, **Right (R)**, **Both (Stereo)**, and **Auto Sequence (L → R → L+R)** with reactive speaker cone animations, **Stereo VU Meter**, WASAPI output selector, volume slider, race-free Stop control, and 5 synthesized tones (*Musical Chime, 440 Hz Sine, Frequency Sweep, 110 Hz Deep Bass, Pink Noise*). |
| 🎙️ **Microphone** | Real-time **voice waveform oscilloscope**, **dBFS Level Meter** with Peak Hold, automatic voice signal detection, WASAPI input switcher, **Record & Replay Voice Test** (up to 15s), and **Live Monitor (Loopback)** toggle. |
| 📷 **Camera** | Zero-copy native Windows **Media Foundation** live preview (`IMFSourceReader`), multi-camera switcher, **LIVE** badge, resolution/codec readout, **real-time FPS meter**, GPU **Mirror Mode (Horizontal Flip)**, and **PNG Snapshot** export to `Pictures\WinDiagPro`. |
| ⌨️ **Keyboard (6 Layouts)** | Lenovo Diagnostics-style layout selector with **6 accurate layouts**: `US - 78 Keys (Ultrabook Compact — No Numpad / No Home-PgUp-PgDn)`, `US - 84 Keys (75%)`, `US - 101 Keys (Notebook + Numpad)`, `US - 104 Keys (Desktop ANSI)`, `US - 87 Keys (TKL)`, and `UK / ISO - 105 Keys`. Pressed keys highlight blue and turn **permanent green** once verified, with NKRO rollover stats, VK/Scan Code HUD, and **automatic system key locking** (Win, Alt, Tab, F1–F12). |
| 🖱️ **Touchpad (1:1 Green Overlay)** | Pure **1:1 Precision Touchpad** surface (**12×8 = 96 touch zones**) + **Left & Right Click** indicators via HID Raw Input (`WM_INPUT` + `hid.dll`, tracking 1–5 simultaneous fingers). Automatically **hides and locks the cursor** during testing (press **`ESC`** anytime to restore), detects **2-Finger Scroll & Pinch/Zoom**, and intercepts OS-level **3/4/5-finger gestures** via Windows 11 `TouchpadGesturesController` COM ABI so gestures never minimize or switch windows. |
| 🔋 **Battery & Health** | Interactive analytics equivalent to `powercfg /batteryreport`: custom vector Health Ring Gauge, **Design vs. Full Charge Capacity (mWh)**, Wear Level, Cycle Count, live voltage & wattage, **interactive hoverable capacity history chart**, recent usage timeline, runtime estimates, and **HTML Report Export**. |
| 💾 **SSD & HDD Health (S.M.A.R.T.)** | Detects **NVMe SSD**, **SATA SSD**, **HDD**, and **USB Storage** with media-specific icons, partition usage bars, **Quick Read Speed Test (MB/s)**, and hardware **S.M.A.R.T.** telemetry (`DeviceIoControl` NVMe Health Log, SATA SMART WMI, Windows Storage Reliability) for temperature °C, Wear %, Power-On Hours, and Total TBW. |
| 🌀 **Cooling & Fans** | Accurate physical fan detection (`Intel IPF/DPTF Fan Participant`, deduplicated `ACPI`, and official **NVIDIA NVML**), live thermal zone sensors, animated rotating 5-blade fans, direct PWM control (when supported by GPU/OEM drivers), and 2×2 distinctly colored spin-up controls (**Idle / Auto**, **Medium 50%**, **High 100%**, and smooth **20% → 100% Gradual Ramp-Up**) with automatic **86°C thermal safety cutoff**. |

---

## ⚡ Why Pure Rust?

- **Single Standalone `.exe`**: Just download and double-click `WinDiagPro.exe` — no installer, no DLL folder required.
- **Zero External Dependencies**: Built with `egui` / `eframe` (OpenGL via built-in `opengl32.dll`) + native Win32/COM/WASAPI/Media Foundation APIs and statically linked CRT (`+crt-static`). Requires **no .NET runtime**, **no WinUI 3 / Windows App SDK**, **no WebView2 / Chromium**, and **no VC++ Redistributable**.
- **Fast & Featherweight**: Launches almost instantly with a fraction of the binary size and memory footprint of framework-heavy diagnostic suites.

---

## 📥 Download & Run

1. Download **`WinDiagPro-vX.Y.Z-win-x64.exe`** (or the portable `.zip`) from the [**Releases**](../../releases) page.
2. Run **`WinDiagPro.exe`** directly (accept the UAC prompt to enable full NVMe/SATA S.M.A.R.T. registers and active cooling policies).

> **Tip:** Switch instantly between **English (`EN`)** and **Bahasa Indonesia (`ID`)** anytime using the globe button in the top-right header — your language preference is saved automatically without resetting active tests.

---

## 🛠️ Build from Source

> Building from source requires the **[Rust Toolchain (MSVC x64)](https://rustup.rs/)** and Visual Studio C++ Build Tools (Windows 10/11 SDK).

### Option 1 — Build with `build.bat` (Recommended)

Run from Command Prompt / PowerShell, or double-click `build.bat`:

```bat
:: Compile Release x64 single standalone EXE
build.bat

:: Compile and launch immediately
build.bat --run

:: Clean target\ first, then rebuild
build.bat --clean

:: Build and copy standalone EXE to dist\WinDiagPro.exe
build.bat --publish
```

### Option 2 — Quick Run via PowerShell

```powershell
.\run.ps1                       # Launch WinDiag Pro
.\run.ps1 -Rebuild              # Rebuild Release EXE then launch
.\run.ps1 -Page Keyboard        # Jump straight to the Keyboard module
```

### Option 3 — Jump Directly to a Module (CLI)

```powershell
.\target\release\WinDiagPro.exe --page=Keyboard
.\target\release\WinDiagPro.exe --page=Touchpad
.\target\release\WinDiagPro.exe --page=Microphone
```

*(Available `--page` targets: `Dashboard`, `Speaker`, `Microphone`, `Camera`, `Keyboard`, `Touchpad`, `Battery`, `Storage`, `Fan`)*

---

## 🛡️ Security & Antivirus Compatibility

- **Zero Third-Party Kernel Drivers**: WinDiag Pro **never** bundles or drops `WinRing0.sys` or any unsigned kernel driver, keeping it completely free of Microsoft Defender `VulnerableDriver:WinNT/Winring0` alerts.
- **100% Official Windows APIs**: All diagnostics rely exclusively on built-in Windows APIs (Win32, DWM, WASAPI via `cpal`, Media Foundation `IMFSourceReader`, WMI Storage/Power/Thermal, `DeviceIoControl` NVMe SMART, HID Raw Input `hid.dll`, `TouchpadGesturesController` COM ABI, and NVIDIA's signed `nvml.dll` when installed).
- **Automatic Elevation**: Embedded `app.manifest` declares `requireAdministrator` and `PerMonitorV2` DPI awareness so low-level NVMe/SATA S.M.A.R.T. queries work out of the box.

---

## 💻 System Requirements

- **OS**: Windows 10 (Build 19041+) or **Windows 11** *(Windows 11 24H2+ recommended for full OS-level `TouchpadGesturesController` support)*
- **Architecture**: `x64` (`x86_64`)
- **End Users**: **Zero prerequisites** — single standalone `WinDiagPro.exe`
- **Developers**: [Rust](https://rustup.rs/) (`stable-x86_64-pc-windows-msvc`)

---

## 📦 Automated GitHub Releases

Pushing a `v*` Git tag triggers [`.github/workflows/release.yml`](.github/workflows/release.yml), which compiles the static-CRT **Single Standalone EXE** (`WinDiagPro-vX.Y.Z-win-x64.exe`), packages a **Portable ZIP** (`WinDiagPro-vX.Y.Z-win-x64.zip`) + `SHA-256` checksums, verifies zero `.sys` kernel drivers, extracts notes from [`CHANGELOG.md`](CHANGELOG.md), and publishes a GitHub Release automatically.

Use the auto-versioning helper [`release.bat`](release.bat) (Windows) or [`release.sh`](release.sh) (Linux/macOS/Git Bash):

```bat
:: Preview auto-detected version, changelog notes & tag without changing files
release.bat --dry-run

:: Auto-detect: tags version from Cargo.toml if newer than last tag,
:: otherwise bumps patch (+0.0.1), updates Cargo.toml/app.manifest/CHANGELOG.md, commits, tags & pushes
release.bat

:: Explicit bump modes
release.bat patch      :: 2.0.0 -> 2.0.1
release.bat minor      :: 2.0.0 -> 2.1.0
release.bat major      :: 2.0.0 -> 3.0.0
release.bat 2.1.0-rc1  :: Explicit tag (automatically marked Pre-release on GitHub)
release.bat --no-push  :: Commit & tag locally without pushing
```

---

## 📁 Project Structure

```text
diagnostics/
├── .cargo/
│   └── config.toml                # Static CRT (+crt-static) for zero-dependency single EXE
├── .github/workflows/
│   └── release.yml                # GitHub Actions: Rust MSVC build, Single EXE + ZIP + SHA-256
├── assets/
│   ├── AppLogo.png                # Embedded high-resolution app icon (256x256)
│   └── AppIcon.ico                # Embedded multi-resolution Windows ICO (16–256px)
├── src/
│   ├── main.rs                    # Entrypoint, CLI --page parsing & eframe launcher
│   ├── loc.rs                     # Bilingual EN / ID runtime localization
│   ├── models.rs                  # Hardware diagnostic models
│   ├── state.rs                   # Shared module test status tracker
│   ├── services/                  # Pure-Rust Windows API hardware services (Audio, Mic, Camera,
│   │                              # Keyboard Hook & Layouts, Touchpad HID, Win11 Gesture Guard,
│   │                              # Battery, Storage IOCTL/SMART, Fan/NVML, System Info, DWM Theme)
│   └── ui/                        # Modern responsive egui Fluent UI, custom vector icons & 9 views
├── app.manifest                   # PerMonitorV2 DPI + requireAdministrator (embedded into EXE)
├── build.rs                       # Embeds AppIcon.ico, app.manifest & PE version metadata
├── Cargo.toml                     # Rust package & release size/LTO optimization profile
├── build.bat                      # Local Windows build & single-EXE publish script
├── release.bat                    # Auto-version, changelog & tag release helper (Windows)
├── release.sh                     # Auto-version, changelog & tag release helper (Bash)
├── run.ps1                        # Quick PowerShell launcher
├── CHANGELOG.md                   # Release changelog (auto-parsed by GitHub Actions)
├── LICENSE                        # MIT License
└── README.md
```

---

## 📄 Credits & License

- **Development Disclosure:** Vibe-coded app — **Assisted with Gemini 4 Neon (Extra High)**
- **License:** [MIT License](LICENSE) — free to use, modify, and distribute with attribution.

<div align="center">

<img src="WinDiagPro/Assets/AppLogo.png" alt="WinDiag Pro Logo" width="112" height="112" />

# WinDiag Pro

**Native Windows 11 Hardware Diagnostics Suite built with WinUI 3 & .NET 8**

Comprehensive, interactive hardware testing for **Speakers**, **Microphone**, **Camera**, **Keyboard (6 Layouts)**, **1:1 Precision Touchpad (Green Overlay)**, **Battery Health Analytics**, **SSD/HDD S.M.A.R.T.**, and **Cooling & Fans** — fast, bilingual (**English / Indonesian**), portable (**no .NET runtime install required**), and **100% free of third-party kernel drivers (antivirus-safe)**.

<p>
  <img src="https://img.shields.io/badge/Windows-11%20%7C%2010-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11" />
  <img src="https://img.shields.io/badge/WinUI%203-Native%20Fluent-0EA5E9?style=for-the-badge" alt="WinUI 3" />
  <img src="https://img.shields.io/badge/Portable-Self--Contained%20x64-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt="Self-Contained x64" />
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
| 🏠 **Overview Dashboard** | Real-time device summary (Model, CPU, GPU, RAM, OS Build), one-click **Quick Scan**, module test progress tracker, **Dark / Light** theme toggle, live **EN / ID** language switcher, and native Windows 11 **Mica Backdrop**. |
| 🔊 **Speaker & Audio** | Test **Left (L)**, **Right (R)**, **Both (Stereo)**, and **Auto Sequence (L → R → L+R)** with reactive speaker cone animations, **Stereo VU Meter**, WASAPI output selector, volume slider, and 5 test tones (*Musical Chime, 440 Hz Sine, Frequency Sweep, 110 Hz Deep Bass, Pink Noise*). |
| 🎙️ **Microphone** | Real-time **voice waveform oscilloscope**, **dBFS Level Meter** with Peak Hold, automatic voice signal detection, WASAPI input switcher, **Record & Replay Voice Test** (up to 15s), and **Live Monitor (Loopback)** toggle. |
| 📷 **Camera** | Live camera stream via `MediaCapture` + `MediaFrameReader`, multi-camera switcher, **LIVE** badge, resolution/codec readout, **real-time FPS meter**, **Mirror Mode (Horizontal Flip)**, and **PNG Snapshot** export to `Pictures\WinDiagPro`. |
| ⌨️ **Keyboard (6 Layouts)** | Lenovo Diagnostics-style layout selector with **6 accurate layouts**: `US - 78 Keys (Ultrabook Compact — No Numpad / No Home-PgUp-PgDn)`, `US - 84 Keys (75%)`, `US - 101 Keys (Notebook + Numpad)`, `US - 104 Keys (Desktop ANSI)`, `US - 87 Keys (TKL)`, and `UK / ISO - 105 Keys`. Pressed keys highlight blue and turn **permanent green** once verified, with NKRO rollover stats, VK/Scan Code HUD, and **automatic system key locking** (Win, Alt, Tab, F1–F12). |
| 🖱️ **Touchpad (1:1 Green Overlay)** | Pure **1:1 Precision Touchpad** surface (**12×8 = 96 touch zones**) + **Left & Right Click** indicators via HID Raw Input (tracks up to 5 simultaneous fingers). Automatically **hides and locks the cursor** during testing (press **`ESC`** anytime to restore), detects **2-Finger Scroll & Pinch/Zoom**, and intercepts OS-level **3/4/5-finger gestures** via Windows 11 `TouchpadGesturesController` so gestures never minimize or switch windows. |
| 🔋 **Battery & Health** | Interactive analytics equivalent to `powercfg /batteryreport`: Health Ring Gauge, **Design vs. Full Charge Capacity (mWh)**, Wear Level, Cycle Count, live voltage & wattage, **interactive capacity history chart**, recent usage timeline, runtime estimates, and **HTML Report Export**. |
| 💾 **SSD & HDD Health (S.M.A.R.T.)** | Detects **NVMe SSD**, **SATA SSD**, **HDD**, and **USB Storage** with media-specific icons, partition breakdown, **Quick Read Speed Test (MB/s)**, and hardware **S.M.A.R.T.** telemetry (`DeviceIoControl` NVMe Health Log, SATA SMART WMI, Windows Storage Reliability) for temperature °C, Wear %, Power-On Hours, and Total TBW. |
| 🌀 **Cooling & Fans** | Accurate physical fan detection (`Intel IPF/DPTF Fan Participant`, `ACPI`, and official **NVIDIA NVML**), live system thermal counters, animated fan speed preview, direct PWM control (when supported by GPU/OEM drivers), and safe multi-level thermal spin-up tests (**Idle / Medium 50% / High 100% / Stepped Ramp**) with automatic **86°C thermal cutoff**. |

---

## 📥 Download & Run (No .NET 8 Required)

Pre-built **Self-Contained Portable ZIP** releases include **both the .NET 8 Runtime and Windows App SDK Runtime** — end users do **not** need to install .NET 8 or any extra dependencies.

1. Download the latest `WinDiagPro-vX.Y.Z-win-x64.zip` from the [**Releases**](../../releases) page.
2. Extract the archive to any folder.
3. Run **`WinDiagPro.exe`** (accept the UAC prompt to enable full S.M.A.R.T. & thermal hardware telemetry).

> **Tip:** Switch instantly between **English (`EN`)** and **Bahasa Indonesia (`ID`)** anytime using the globe button in the top-right titlebar — your language preference is saved automatically without resetting active tests.

---

## 🛠️ Build from Source

> Building from source requires the **[.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)** (Windows x64).

### Option 1 — Build with `build.bat` (Recommended)

Run from Command Prompt / PowerShell, or double-click `build.bat`:

```bat
:: Restore & compile Release x64
build.bat

:: Compile and launch immediately
build.bat --run

:: Clean bin/obj first, then rebuild
build.bat --clean

:: Publish a zero-dependency Self-Contained portable folder to dist\WinDiagPro-win-x64\
build.bat --publish
```

### Option 2 — Quick Run via PowerShell

```powershell
.\run.ps1          # Launch WinDiag Pro directly
.\run.ps1 -Rebuild # Rebuild then launch
```

### Option 3 — Jump Directly to a Module (CLI)

```powershell
.\WinDiagPro\bin\x64\Release\net8.0-windows10.0.26100.0\WinDiagPro.exe --page=Keyboard
.\WinDiagPro\bin\x64\Release\net8.0-windows10.0.26100.0\WinDiagPro.exe --page=Touchpad
.\WinDiagPro\bin\x64\Release\net8.0-windows10.0.26100.0\WinDiagPro.exe --page=Microphone
```

*(Available `--page` targets: `Dashboard`, `Speaker`, `Microphone`, `Camera`, `Keyboard`, `Touchpad`, `Battery`, `Storage`, `Fan`)*

---

## 🛡️ Security & Antivirus Compatibility

- **Zero Third-Party Kernel Drivers**: WinDiag Pro **never** bundles or drops `WinRing0.sys` or any unsigned kernel driver, keeping it completely clean from Microsoft Defender `VulnerableDriver:WinNT/Winring0` alerts.
- **100% Official Windows APIs**: All diagnostics rely exclusively on official Windows APIs (WinUI 3, WASAPI, MediaCapture, WMI Storage/Power/Thermal, `DeviceIoControl` NVMe SMART, HID Raw Input, `TouchpadGesturesController`, and NVIDIA's signed `nvml.dll` when installed).
- **Automatic Elevation**: `app.manifest` declares `requireAdministrator` so low-level NVMe/SATA S.M.A.R.T. registers and active cooling policies work out of the box on launch.

---

## 💻 System Requirements

- **OS**: Windows 10 (Build 19041+) or **Windows 11** *(Windows 11 24H2+ recommended for full OS-level `TouchpadGesturesController` support)*
- **Architecture**: `x64`
- **End Users (Release ZIP)**: **No prerequisites** — `.NET 8` & `Windows App SDK` are bundled inside the portable package
- **Developers (Build from Source)**: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

---

## 📦 Automated GitHub Releases (Portable ZIP)

Pushing a `v*` Git tag triggers [`.github/workflows/release.yml`](.github/workflows/release.yml), which builds a **Self-Contained Portable ZIP** (`WinDiagPro-vX.Y.Z-win-x64.zip`) + `SHA-256` checksum, verifies zero `.sys` kernel drivers, extracts notes from [`CHANGELOG.md`](CHANGELOG.md), and publishes a GitHub Release automatically.

Use the auto-versioning helper [`release.bat`](release.bat) (Windows) or [`release.sh`](release.sh) (Linux/macOS/Git Bash):

```bat
:: Preview auto-detected version, changelog notes & tag without changing files
release.bat --dry-run

:: Auto-detect: tags <Version> from .csproj if newer than last tag,
:: otherwise bumps patch (+0.0.1), updates .csproj/app.manifest/CHANGELOG.md, commits, tags & pushes
release.bat

:: Explicit bump modes
release.bat patch      :: 1.0.0 -> 1.0.1
release.bat minor      :: 1.0.0 -> 1.1.0
release.bat major      :: 1.0.0 -> 2.0.0
release.bat 1.2.0-rc1  :: Explicit tag (automatically marked Pre-release on GitHub)
release.bat --no-push  :: Commit & tag locally without pushing
```

---

## 📁 Project Structure

```text
diagnostics/
├── .github/workflows/
│   └── release.yml                # GitHub Actions: Self-Contained build, ZIP, SHA-256 & Release
├── WinDiagPro.sln                 # Visual Studio / dotnet Solution
├── build.bat                      # Local build & self-contained publish script (Windows Batch)
├── release.bat                    # Auto-version, changelog & tag release helper (Windows)
├── release.sh                     # Auto-version, changelog & tag release helper (Bash)
├── run.ps1                        # Quick PowerShell launcher
├── CHANGELOG.md                   # Release changelog (auto-parsed by GitHub Actions)
├── nuget.config                   # NuGet package source configuration
├── LICENSE                        # MIT License
├── README.md
└── WinDiagPro/
    ├── Assets/
    │   ├── AppLogo.png            # High-resolution app icon (256x256)
    │   └── AppIcon.ico            # Multi-resolution ICO (16–256px)
    ├── Models/                    # Diagnostic data models
    ├── Services/                  # Hardware & localization services (Audio, Mic, Camera, Keyboard, Touchpad, Battery, Storage, Fan, Loc)
    ├── Pages/                     # 9 interactive WinUI 3 diagnostic pages
    ├── MainWindow.xaml(.cs)       # 2-column Fluent shell, Mica TitleBar, Theme & EN/ID switcher
    ├── app.manifest               # PerMonitorV2 DPI + requireAdministrator
    └── WinDiagPro.csproj
```

---

## 📄 Credits & License

- **Development Disclosure:** Vibe-coded app — **Assisted with Gemini 4 Neon (Extra High)**
- **License:** [MIT License](LICENSE) — free to use, modify, and distribute with attribution.

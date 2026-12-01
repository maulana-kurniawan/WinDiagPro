<div align="center">

<img src="WinDiagPro/Assets/AppLogo.png" alt="WinDiag Pro Logo" width="112" height="112" />

# WinDiag Pro

**Aplikasi Diagnostik Hardware Native Windows 11 berbasis WinUI 3 & .NET 8**

Uji menyeluruh untuk Speaker, Mikrofon, Kamera, Keyboard (3 Layout), Touchpad (Green Overlay 1:1), Kesehatan Baterai Interaktif, S.M.A.R.T. SSD/HDD, serta Kipas & Termal — cepat, modern, intuitif, dan **100% bebas driver kernel pihak ketiga (aman dari antivirus)**.

<p>
  <img src="https://img.shields.io/badge/Windows-11%20%7C%2010-0078D4?style=for-the-badge&logo=windows11&logoColor=white" alt="Windows 11" />
  <img src="https://img.shields.io/badge/WinUI%203-Windows%20App%20SDK-0EA5E9?style=for-the-badge" alt="WinUI 3" />
  <img src="https://img.shields.io/badge/.NET-8.0%20x64-512BD4?style=for-the-badge&logo=dotnet&logoColor=white" alt=".NET 8" />
  <img src="https://img.shields.io/badge/Drivers-Zero%20WinRing0%20%E2%9C%93-22C55E?style=for-the-badge" alt="Antivirus Clean" />
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-F59E0B?style=for-the-badge" alt="MIT License" /></a>
</p>

</div>

---

## ✨ Fitur Utama

| Modul | Deskripsi & Kemampuan |
| :--- | :--- |
| 🏠 **Dashboard Ringkasan** | Info perangkat real-time (Model, CPU, GPU, RAM, OS Build), tombol **Scan Cepat**, status progres tiap modul, tema **Gelap / Terang**, dan **Mica Backdrop** native Windows 11. |
| 🔊 **Speaker & Audio** | Tes saluran **Kiri (L)**, **Kanan (R)**, **Keduanya (Stereo)**, dan **Otomatis (L → R → L+R)** dengan animasi speaker reaktif, **Stereo VU Meter**, pemilih perangkat WASAPI, volume slider, dan 5 nada uji (*Chime Melodi, Sine 440 Hz, Frequency Sweep, Deep Bass 110 Hz, Pink Noise*). |
| 🎙️ **Mikrofon** | Osiloskop gelombang suara live, **dBFS Level Meter** + Peak Hold, deteksi suara otomatis, pilihan mikrofon WASAPI, fitur **Rekam & Putar Ulang Suara** (hingga 15 dtk), serta toggle **Live Monitor (Loopback)**. |
| 📷 **Kamera** | Preview langsung via `MediaCapture` + `MediaFrameReader`, switcher multi-kamera, badge **LIVE**, info resolusi/codec, meter **FPS aktual**, toggle **Mode Cermin (Flip Horizontal)**, dan **Snapshot PNG** ke `Pictures\WinDiagPro`. |
| ⌨️ **Keyboard (3 Layout)** | Switcher 3 layout akurat: **Laptop Full + Numpad**, **PC Full + Numpad (104-Key ANSI)**, dan **Laptop Tanpa Numpad**. Tombol ditekan menyala biru dan **berubah hijau permanen** setelah teruji, lengkap dengan NKRO Rollover, Virtual Key / Scan Code HUD, serta **Kunci Tombol Sistem**. |
| 🖱️ **Touchpad (Green Overlay)** | Layout touchpad grid presisi **12×8 (96 zona)** + tombol **Klik Kiri & Klik Kanan**. Mendukung **Precision Touchpad 1:1 (HID Raw Input)** hingga 5 jari simultan, **kursor transparan native WinUI 3**, tombol **Kunci Kursor (`ESC` lepas)**, deteksi **Scroll 2 Jari** & **Pinch/Zoom**, serta intersepsi gestur 3/4/5 jari resmi tingkat OS Windows 11 (`TouchpadGesturesController`) agar tidak meminimize/berpindah jendela. |
| 🔋 **Baterai & Health** | Statistik interaktif setara `powercfg /batteryreport`: Health Ring Gauge, **Design vs Full Charge Capacity (mWh)**, Wear Level, Cycle Count, tegangan & daya live, **grafik interaktif riwayat kapasitas**, log penggunaan terbaru, estimasi daya tahan, dan **Ekspor HTML Report**. |
| 💾 **SSD & HDD Health (S.M.A.R.T.)** | Deteksi **NVMe SSD**, **SATA SSD**, **HDD**, dan **USB Storage** lengkap dengan ikon media, kapasitas partisi, **Tes Kecepatan Baca Cepat (MB/s)**, serta pembacaan **S.M.A.R.T.** (NVMe Health Log via `DeviceIoControl`, SATA SMART WMI, Windows Storage Reliability) untuk suhu °C, Wear %, Power-On Hours, dan Total TBW. |
| 🌀 **Kipas & Pendingin** | Deteksi jumlah kipas fisik akurat (`Intel IPF Fan Participant`, `ACPI`, dan driver resmi **NVIDIA NVML**), suhu sistem real-time, animasi kipas berputar, slider PWM langsung (bila didukung driver GPU/OEM), serta 4 profil uji aman (**Idle / Sedang 50% / Kencang 100% / Ramp Bertahap**) dengan proteksi suhu otomatis **86°C**. |

---

## 🚀 Cara Build & Menjalankan

### Opsi 1 — Build Otomatis dengan `build.bat` (Direkomendasikan)

Cukup jalankan dari Command Prompt / PowerShell, atau **klik dua kali** `build.bat`:

```bat
:: Restore & kompilasi Release x64
build.bat

:: Kompilasi lalu langsung jalankan aplikasi
build.bat --run

:: Bersihkan bin/obj terlebih dahulu lalu build ulang bersih
build.bat --clean

:: Buat folder distribusi portabel di dist\WinDiagPro-win-x64\
build.bat --publish
```

### Opsi 2 — Jalankan Cepat via PowerShell

```powershell
.\run.ps1          # Langsung buka WinDiag Pro (otomatis minta UAC Admin via manifest)
.\run.ps1 -Rebuild # Kompilasi ulang lalu buka
```

### Opsi 3 — Buka Langsung ke Halaman Tertentu (CLI)

```powershell
.\WinDiagPro\bin\x64\Release\net8.0-windows10.0.26100.0\WinDiagPro.exe --page=Keyboard
.\WinDiagPro\bin\x64\Release\net8.0-windows10.0.26100.0\WinDiagPro.exe --page=Touchpad
.\WinDiagPro\bin\x64\Release\net8.0-windows10.0.26100.0\WinDiagPro.exe --page=Microphone
```

*(Pilihan `--page`: `Dashboard`, `Speaker`, `Microphone`, `Camera`, `Keyboard`, `Touchpad`, `Battery`, `Storage`, `Fan`)*

---

## 🛡️ Keamanan & Kompatibilitas Antivirus

- **100% Tanpa Driver Kernel Pihak Ketiga**: WinDiag Pro **tidak** membundel maupun mengekstrak `WinRing0.sys` atau driver unsigned lainnya, sehingga bersih dari deteksi `VulnerableDriver:WinNT/Winring0` pada Microsoft Defender.
- **API Resmi Windows**: Seluruh telemetri menggunakan API resmi bawaan Windows (WinUI 3, WASAPI, MediaCapture, WMI Storage/Power/Thermal, `DeviceIoControl` NVMe SMART, HID Raw Input, `TouchpadGesturesController`, serta `nvml.dll` resmi NVIDIA bila terpasang).
- **Mode Administrator Otomatis**: Manifest aplikasi menyertakan `requireAdministrator` sehingga pembacaan S.M.A.R.T. NVMe/SATA level-rendah dan kebijakan pendinginan aktif langsung tersedia sejak aplikasi dibuka.

---

## 💻 Persyaratan Sistem

- **OS**: Windows 10 (19041+) atau **Windows 11** *(disarankan Windows 11 24H2+ untuk dukungan penuh `TouchpadGesturesController`)*
- **Arsitektur**: x64
- **Untuk Build dari Source**: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)

---

## 📦 Rilis Otomatis (GitHub Actions Portable ZIP)

Proyek ini menggunakan **GitHub Actions** ([`.github/workflows/release.yml`](.github/workflows/release.yml)) yang otomatis membangun, merampingkan locale, memaketkan **`WinDiagPro-vX.Y.Z-win-x64.zip`** + **`SHA-256`**, mengekstrak catatan rilis dari [`CHANGELOG.md`](CHANGELOG.md), dan menerbitkannya ke **GitHub Releases** setiap kali tag `v*` di-push.

Gunakan skrip helper [`release.bat`](release.bat) (Windows) atau [`release.sh`](release.sh) (Linux/macOS/Git Bash) dengan deteksi versi otomatis:

```bat
:: Preview versi, changelog, & tag tanpa mengubah file apa pun
release.bat --dry-run

:: Auto-bump: jika <Version> di .csproj lebih baru dari tag terakhir, langsung tag versi itu;
:: jika tidak, otomatis naikkan patch (+0.0.1), update .csproj/app.manifest/CHANGELOG.md, commit, tag & push
release.bat

:: Mode bump spesifik
release.bat patch      :: 1.0.0 -> 1.0.1
release.bat minor      :: 1.0.0 -> 1.1.0
release.bat major      :: 1.0.0 -> 2.0.0
release.bat 1.2.0-rc1  :: Versi eksplisit (otomatis ditandai Pre-release di GitHub)
release.bat --no-push  :: Buat commit & tag lokal saja tanpa push
```

---

## 📁 Struktur Proyek

```text
diagnostics/
├── .github/workflows/
│   └── release.yml                # GitHub Actions: build, zip, SHA-256 & GitHub Release
├── WinDiagPro.sln                 # Visual Studio / dotnet Solution
├── build.bat                      # Skrip build lokal (Windows Batch)
├── release.bat                    # Skrip auto-version, changelog & tag release (Windows)
├── release.sh                     # Skrip auto-version, changelog & tag release (Bash)
├── run.ps1                        # Skrip launcher cepat PowerShell
├── CHANGELOG.md                   # Catatan perubahan rilis (dibaca otomatis oleh CI)
├── nuget.config                   # Konfigurasi sumber NuGet
├── LICENSE                        # Lisensi MIT
├── README.md
└── WinDiagPro/
    ├── Assets/
    │   ├── AppLogo.png            # Ikon aplikasi resolusi tinggi (256x256)
    │   └── AppIcon.ico            # Multi-res ICO (16–256px)
    ├── Models/                    # Model data diagnostik
    ├── Services/                  # Layanan hardware (Audio, Mic, Camera, Keyboard, Touchpad, Battery, Storage, Fan)
    ├── Pages/                     # 9 halaman WinUI 3 interaktif
    ├── MainWindow.xaml(.cs)       # Shell NavigationView + Mica TitleBar
    ├── app.manifest               # PerMonitorV2 DPI + requireAdministrator
    └── WinDiagPro.csproj
```

---

## 📄 Lisensi

Proyek ini dilisensikan di bawah **[MIT License](LICENSE)** — bebas digunakan, dimodifikasi, dan didistribusikan dengan mencantumkan pemberitahuan hak cipta dan lisensi.

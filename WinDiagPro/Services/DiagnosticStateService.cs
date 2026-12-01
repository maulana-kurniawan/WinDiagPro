using WinDiagPro.Models;

namespace WinDiagPro.Services;

public sealed class DiagnosticStateService
{
    public static DiagnosticStateService Instance { get; } = new();

    private readonly Dictionary<ModuleKey, ModuleSummary> _modules = new();

    public event Action? StateChanged;

    private DiagnosticStateService()
    {
        RegisterDefaults();
        Loc.LanguageChanged += OnLanguageChanged;
    }

    private void RegisterDefaults()
    {
        Register(new ModuleSummary
        {
            Key = ModuleKey.Speaker,
            Glyph = "\uE767",
            AccentHex = "#0EA5E9",
            Status = TestStatus.Untested
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Microphone,
            Glyph = "\uE720",
            AccentHex = "#14B8A6",
            Status = TestStatus.Untested
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Camera,
            Glyph = "\uE714",
            AccentHex = "#8B5CF6",
            Status = TestStatus.Untested
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Keyboard,
            Glyph = "\uE765",
            AccentHex = "#10B981",
            Status = TestStatus.Untested
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Battery,
            Glyph = "\uE83F",
            AccentHex = "#22C55E",
            Status = TestStatus.Untested
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Storage,
            Glyph = "\uEDA2",
            AccentHex = "#F59E0B",
            Status = TestStatus.Untested
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Fan,
            Glyph = "\uE9CA",
            AccentHex = "#06B6D4",
            Status = TestStatus.Untested
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Touchpad,
            Glyph = "\uEFA5",
            AccentHex = "#EC4899",
            Status = TestStatus.Untested
        });
        ApplyLocalizedLabels();
    }

    private void OnLanguageChanged()
    {
        ApplyLocalizedLabels();
        StateChanged?.Invoke();
    }

    private void ApplyLocalizedLabels()
    {
        SetMeta(ModuleKey.Speaker,
            Loc.T("Speaker & Audio", "Speaker & Audio"),
            Loc.T("Left, right & stereo channel test", "Tes saluran kiri, kanan & stereo"),
            Loc.T("Ready", "Siap Diuji"),
            Loc.T("Test left, right, stereo output + live VU meter", "Uji output kiri, kanan, keduanya + VU meter"));

        SetMeta(ModuleKey.Microphone,
            Loc.T("Microphone", "Mikrofon"),
            Loc.T("Live waveform, dB, record & playback", "Gelombang suara, dB, rekam & playback"),
            Loc.T("Ready", "Siap Diuji"),
            Loc.T("Live voice oscilloscope, record & replay audio", "Uji input suara live, rekam & putar ulang"));

        SetMeta(ModuleKey.Camera,
            Loc.T("Camera", "Kamera"),
            Loc.T("Live preview, resolution & snapshot", "Preview live, resolusi & foto"),
            Loc.T("Ready", "Siap Diuji"),
            Loc.T("Live video feed, camera switch, mirror & snapshot", "Preview langsung, ganti kamera, mirror & snapshot"));

        SetMeta(ModuleKey.Keyboard,
            Loc.T("Keyboard", "Keyboard"),
            Loc.T("6 ANSI / ISO layouts + green highlight", "6 layout ANSI / ISO + highlight hijau"),
            Loc.T("0% Tested", "0% Teruji"),
            Loc.T("Keys turn green when pressed + system keys locked", "Tombol berubah hijau saat ditekan + tombol sistem terkunci"));

        SetMeta(ModuleKey.Battery,
            Loc.T("Battery & Health", "Baterai & Health"),
            Loc.T("Capacity, wear level & history", "Kapasitas, wear level & riwayat"),
            Loc.T("Loading...", "Memuat..."),
            Loc.T("Interactive stats equivalent to powercfg batteryreport", "Statistik interaktif setara powercfg batteryreport"));

        SetMeta(ModuleKey.Storage,
            Loc.T("SSD & HDD Health", "SSD & HDD Health"),
            Loc.T("S.M.A.R.T., temp, wear & partitions", "S.M.A.R.T., suhu, wear & partisi"),
            Loc.T("Loading...", "Memuat..."),
            Loc.T("Inspect NVMe SSD, SATA SSD & HDD health", "Cek kesehatan NVMe SSD, SATA SSD & HDD"));

        SetMeta(ModuleKey.Fan,
            Loc.T("Cooling & Fans", "Kipas & Pendingin"),
            Loc.T("Fan count, speed & spin tests", "Jumlah kipas, RPM & tes putaran"),
            Loc.T("Loading...", "Memuat..."),
            Loc.T("Detect physical fans, live temps & spin tests", "Deteksi kipas, suhu & uji putaran kipas"));

        SetMeta(ModuleKey.Touchpad,
            Loc.T("Touchpad", "Touchpad"),
            Loc.T("1:1 green overlay, multi-touch & clicks", "Overlay hijau 1:1, multi-jari & klik"),
            Loc.T("0% Area", "0% Area"),
            Loc.T("1:1 touch coverage overlay, scroll & gesture guard", "Area sentuhan hijau 1:1, scroll & proteksi gestur"));
    }

    private void SetMeta(ModuleKey key, string title, string subtitle, string defaultStatus, string defaultDetail)
    {
        if (!_modules.TryGetValue(key, out var mod)) return;
        mod.Title = title;
        mod.Subtitle = subtitle;
        if (mod.Status == TestStatus.Untested)
        {
            mod.StatusText = defaultStatus;
            mod.DetailText = defaultDetail;
        }
    }

    private void Register(ModuleSummary summary) => _modules[summary.Key] = summary;

    public IReadOnlyList<ModuleSummary> GetAllModules() => _modules.Values.ToList();

    public ModuleSummary GetModule(ModuleKey key) => _modules[key];

    public void UpdateStatus(ModuleKey key, TestStatus status, string statusText, string? detailText = null, double? progress = null)
    {
        if (!_modules.TryGetValue(key, out var mod)) return;
        mod.Status = status;
        mod.StatusText = statusText;
        if (detailText is not null) mod.DetailText = detailText;
        if (progress.HasValue) mod.Progress = Math.Clamp(progress.Value, 0, 100);
        StateChanged?.Invoke();
    }
}

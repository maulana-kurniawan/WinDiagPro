using WinDiagPro.Models;

namespace WinDiagPro.Services;

public sealed class DiagnosticStateService
{
    public static DiagnosticStateService Instance { get; } = new();

    private readonly Dictionary<ModuleKey, ModuleSummary> _modules = new();

    public event Action? StateChanged;

    private DiagnosticStateService()
    {
        Register(new ModuleSummary
        {
            Key = ModuleKey.Speaker,
            Title = "Speaker & Audio",
            Subtitle = "Tes saluran kiri, kanan & stereo",
            Glyph = "\uE767",
            AccentHex = "#0EA5E9",
            Status = TestStatus.Untested,
            StatusText = "Siap Diuji",
            DetailText = "Uji output kiri, kanan, keduanya + VU meter"
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Microphone,
            Title = "Mikrofon",
            Subtitle = "Gelombang suara, dB, rekam & playback",
            Glyph = "\uE720",
            AccentHex = "#14B8A6",
            Status = TestStatus.Untested,
            StatusText = "Siap Diuji",
            DetailText = "Uji input suara live, rekam & putar ulang"
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Camera,
            Title = "Kamera",
            Subtitle = "Preview live, resolusi & foto",
            Glyph = "\uE714",
            AccentHex = "#8B5CF6",
            Status = TestStatus.Untested,
            StatusText = "Siap Diuji",
            DetailText = "Preview langsung, ganti kamera, mirror & snapshot"
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Keyboard,
            Title = "Keyboard",
            Subtitle = "Full Numpad, PC 104 & Laptop",
            Glyph = "\uE765",
            AccentHex = "#10B981",
            Status = TestStatus.Untested,
            StatusText = "0% Teruji",
            DetailText = "Tombol berubah hijau saat ditekan + 3 layout"
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Battery,
            Title = "Baterai & Health",
            Subtitle = "Kapasitas, wear level & riwayat",
            Glyph = "\uE83F",
            AccentHex = "#22C55E",
            Status = TestStatus.Untested,
            StatusText = "Memuat...",
            DetailText = "Statistik interaktif setara powercfg batteryreport"
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Storage,
            Title = "SSD & HDD Health",
            Subtitle = "SMART, suhu, wear & partisi",
            Glyph = "\uEDA2",
            AccentHex = "#F59E0B",
            Status = TestStatus.Untested,
            StatusText = "Memuat...",
            DetailText = "Cek kesehatan NVMe SSD, SATA SSD & HDD"
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Fan,
            Title = "Kipas & Pendingin",
            Subtitle = "Jumlah kipas, RPM & tes putaran",
            Glyph = "\uE9CA",
            AccentHex = "#06B6D4",
            Status = TestStatus.Untested,
            StatusText = "Memuat...",
            DetailText = "Deteksi kipas, kecepatan RPM & uji putar masing-masing"
        });
        Register(new ModuleSummary
        {
            Key = ModuleKey.Touchpad,
            Title = "Touchpad",
            Subtitle = "Overlay hijau sentuhan & klik",
            Glyph = "\uEFA5",
            AccentHex = "#EC4899",
            Status = TestStatus.Untested,
            StatusText = "0% Area",
            DetailText = "Area sentuhan hijau, multi-jari, klik kiri/kanan"
        });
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

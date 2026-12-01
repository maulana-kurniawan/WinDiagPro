namespace WinDiagPro.Models;

public enum ModuleKey
{
    Dashboard,
    Speaker,
    Microphone,
    Camera,
    Keyboard,
    Battery,
    Storage,
    Fan,
    Touchpad
}

public enum TestStatus
{
    Untested,
    Testing,
    Passed,
    Warning,
    Failed
}

public sealed class ModuleSummary
{
    public ModuleKey Key { get; init; }
    public string Title { get; init; } = string.Empty;
    public string Subtitle { get; init; } = string.Empty;
    public string Glyph { get; init; } = "\uE9D9";
    public string AccentHex { get; init; } = "#0EA5E9";
    public TestStatus Status { get; set; } = TestStatus.Untested;
    public string StatusText { get; set; } = "Belum Diuji";
    public string DetailText { get; set; } = string.Empty;
    public double Progress { get; set; }
}

public sealed class SystemOverviewInfo
{
    public string DeviceName { get; set; } = Environment.MachineName;
    public string Manufacturer { get; set; } = "Windows PC";
    public string Model { get; set; } = "-";
    public string CpuName { get; set; } = "-";
    public string GpuName { get; set; } = "-";
    public string RamSummary { get; set; } = "-";
    public string OsVersion { get; set; } = "-";
    public bool IsAdministrator { get; set; }
}

namespace WinDiagPro.Models;

public sealed class FanInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string HardwareSource { get; set; } = string.Empty;
    public string Category { get; set; } = "System"; // CPU, GPU, System, ACPI
    public double? Rpm { get; set; }
    public double? SpeedPercent { get; set; }
    public double? MaxObservedRpm { get; set; }
    public bool CanControlSpeed { get; set; }
    public bool IsActive { get; set; }
    public string StatusText { get; set; } = "Aktif";
    public bool IsTesting { get; set; }
    public string ControlIdentifier { get; set; } = string.Empty;
}

public sealed class ThermalReading
{
    public string Name { get; set; } = string.Empty;
    public string Source { get; set; } = string.Empty;
    public double TemperatureC { get; set; }
}

public sealed class FanSnapshot
{
    public List<FanInfo> Fans { get; set; } = new();
    public List<ThermalReading> Temperatures { get; set; } = new();
    public bool HasHardwareRpmSensors { get; set; }
    public bool HasControllableFans { get; set; }
    public bool IsAdministrator { get; set; }
    public string TelemetryNote { get; set; } = string.Empty;
}

namespace WinDiagPro.Models;

public sealed class BatterySnapshot
{
    public bool HasBattery { get; set; }
    public string Name { get; set; } = "Tidak Terdeteksi";
    public string Manufacturer { get; set; } = "-";
    public string SerialNumber { get; set; } = "-";
    public string Chemistry { get; set; } = "-";
    public int ChargePercent { get; set; }
    public bool IsAcOnline { get; set; }
    public bool IsCharging { get; set; }
    public bool IsDischarging { get; set; }
    public double DesignCapacityMwh { get; set; }
    public double FullChargeCapacityMwh { get; set; }
    public double RemainingCapacityMwh { get; set; }
    public double VoltageVolts { get; set; }
    public double PowerRateWatts { get; set; } // Positive = charging, negative = discharging
    public int CycleCount { get; set; }
    public TimeSpan? EstimatedRemaining { get; set; }

    public double HealthPercent =>
        DesignCapacityMwh > 0
            ? Math.Clamp((FullChargeCapacityMwh / DesignCapacityMwh) * 100.0, 0, 100)
            : 0;

    public double WearLevelPercent =>
        DesignCapacityMwh > 0
            ? Math.Clamp(100.0 - HealthPercent, 0, 100)
            : 0;

    public string PowerStateLabel =>
        !HasBattery ? "Tanpa Baterai (AC)" :
        IsCharging ? "Mengisi Daya (Charging)" :
        IsDischarging ? "Menggunakan Baterai" :
        IsAcOnline && ChargePercent >= 99 ? "Terisi Penuh (AC)" :
        IsAcOnline ? "Tersambung AC (Standby)" : "Baterai Aktif";

    public string HealthRating =>
        !HasBattery ? "N/A" :
        HealthPercent >= 85 ? "Sangat Baik" :
        HealthPercent >= 70 ? "Baik" :
        HealthPercent >= 50 ? "Menurun" : "Perlu Diganti";
}

public sealed class BatteryUsageEntry
{
    public DateTime Timestamp { get; set; }
    public string EntryType { get; set; } = string.Empty;
    public bool IsAc { get; set; }
    public double ChargeCapacityMwh { get; set; }
    public double FullChargeCapacityMwh { get; set; }
    public double Percent => FullChargeCapacityMwh > 0
        ? Math.Clamp((ChargeCapacityMwh / FullChargeCapacityMwh) * 100.0, 0, 100)
        : 0;
}

public sealed class BatteryCapacityHistoryEntry
{
    public DateTime Date { get; set; }
    public double DesignCapacityMwh { get; set; }
    public double FullChargeCapacityMwh { get; set; }
    public int CycleCount { get; set; }
    public TimeSpan ActiveAcTime { get; set; }
    public TimeSpan ActiveDcTime { get; set; }
    public TimeSpan StandbyAcTime { get; set; }
    public TimeSpan StandbyDcTime { get; set; }
    public double HealthPercent => DesignCapacityMwh > 0
        ? Math.Clamp((FullChargeCapacityMwh / DesignCapacityMwh) * 100.0, 0, 100)
        : 0;
}

public sealed class BatteryRuntimeEstimate
{
    public TimeSpan FullChargeActive { get; set; }
    public TimeSpan FullChargeStandby { get; set; }
    public TimeSpan DesignActive { get; set; }
    public TimeSpan DesignStandby { get; set; }
}

public sealed class BatteryReportData
{
    public BatterySnapshot Live { get; set; } = new();
    public BatteryRuntimeEstimate Estimates { get; set; } = new();
    public List<BatteryUsageEntry> RecentUsage { get; set; } = new();
    public List<BatteryCapacityHistoryEntry> CapacityHistory { get; set; } = new();
    public DateTime ReportGeneratedAt { get; set; } = DateTime.Now;
    public string? ErrorMessage { get; set; }
}

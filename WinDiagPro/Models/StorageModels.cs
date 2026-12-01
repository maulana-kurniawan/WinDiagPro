namespace WinDiagPro.Models;

public enum StorageMediaKind
{
    NvmeSsd,
    SataSsd,
    Hdd,
    UsbExternal,
    Virtual,
    Unknown
}

public sealed class StoragePartitionInfo
{
    public string DriveLetter { get; set; } = string.Empty;
    public string VolumeLabel { get; set; } = string.Empty;
    public string FileSystem { get; set; } = string.Empty;
    public long TotalBytes { get; set; }
    public long FreeBytes { get; set; }
    public double UsedPercent => TotalBytes > 0 ? ((double)(TotalBytes - FreeBytes) / TotalBytes) * 100.0 : 0;
    public string SummaryText => $"{DriveLetter} ({(string.IsNullOrWhiteSpace(VolumeLabel) ? "Local Disk" : VolumeLabel)}) • {FormatSize(TotalBytes - FreeBytes)} / {FormatSize(TotalBytes)}";

    public static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "0 B";
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        int idx = 0;
        while (value >= 1024 && idx < units.Length - 1)
        {
            value /= 1024;
            idx++;
        }
        return $"{value:0.##} {units[idx]}";
    }
}

public sealed class SmartAttributeInfo
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string ValueDisplay { get; set; } = string.Empty;
    public string Status { get; set; } = "Normal";
    public bool IsWarning { get; set; }
    public bool IsCritical { get; set; }
}

public sealed class StorageDriveInfo
{
    public int DiskNumber { get; set; } = -1;
    public string FriendlyName { get; set; } = string.Empty;
    public string Model { get; set; } = string.Empty;
    public string SerialNumber { get; set; } = "-";
    public string FirmwareVersion { get; set; } = "-";
    public string BusTypeName { get; set; } = "Unknown";
    public StorageMediaKind MediaKind { get; set; } = StorageMediaKind.Unknown;
    public string MediaKindLabel => MediaKind switch
    {
        StorageMediaKind.NvmeSsd => "NVMe SSD",
        StorageMediaKind.SataSsd => "SATA SSD",
        StorageMediaKind.Hdd => "HDD (Hard Disk)",
        StorageMediaKind.UsbExternal => "USB / Eksternal",
        StorageMediaKind.Virtual => "Virtual Disk",
        _ => "Storage"
    };
    public long SizeBytes { get; set; }
    public string SizeFormatted => StoragePartitionInfo.FormatSize(SizeBytes);
    public string HealthStatus { get; set; } = "Healthy";
    public string OperationalStatus { get; set; } = "OK";
    public int? HealthPercent { get; set; }
    public int? TemperatureC { get; set; }
    public int? WearPercent { get; set; }
    public long? PowerOnHours { get; set; }
    public long? PowerCycles { get; set; }
    public double? TotalWrittenTb { get; set; }
    public double? TotalReadTb { get; set; }
    public long? ReadErrors { get; set; }
    public long? WriteErrors { get; set; }
    public int? AvailableSparePercent { get; set; }
    public bool PredictFailure { get; set; }
    public bool HasDeepSmartData { get; set; }
    public string TelemetrySource { get; set; } = "Windows Storage WMI";
    public List<StoragePartitionInfo> Partitions { get; set; } = new();
    public List<SmartAttributeInfo> SmartAttributes { get; set; } = new();
}

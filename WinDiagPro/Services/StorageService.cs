using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using WinDiagPro.Models;

namespace WinDiagPro.Services;

public sealed class StorageService
{
    private const uint GENERIC_READ = 0x80000000;
    private const uint GENERIC_WRITE = 0x40000000;
    private const uint FILE_SHARE_READ = 0x00000001;
    private const uint FILE_SHARE_WRITE = 0x00000002;
    private const uint OPEN_EXISTING = 3;
    private const uint IOCTL_STORAGE_QUERY_PROPERTY = 0x002D1400;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFile(
        string lpFileName,
        uint dwDesiredAccess,
        uint dwShareMode,
        IntPtr lpSecurityAttributes,
        uint dwCreationDisposition,
        uint dwFlagsAndAttributes,
        IntPtr hTemplateFile);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool DeviceIoControl(
        SafeFileHandle hDevice,
        uint dwIoControlCode,
        byte[] lpInBuffer,
        int nInBufferSize,
        byte[] lpOutBuffer,
        int nOutBufferSize,
        out int lpBytesReturned,
        IntPtr lpOverlapped);

    public Task<List<StorageDriveInfo>> ScanDrivesAsync()
    {
        return Task.Run(() =>
        {
            var drives = new List<StorageDriveInfo>();
            var partitionMap = BuildPartitionMap();

            try
            {
                var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
                scope.Connect();

                using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT * FROM MSFT_PhysicalDisk"));
                foreach (ManagementObject disk in searcher.Get())
                {
                    int diskNum = int.TryParse(disk["DeviceId"]?.ToString(), out var n) ? n : -1;
                    int mediaType = int.TryParse(disk["MediaType"]?.ToString(), out var mt) ? mt : 0;
                    int busType = int.TryParse(disk["BusType"]?.ToString(), out var bt) ? bt : 0;
                    int healthCode = int.TryParse(disk["HealthStatus"]?.ToString(), out var hc) ? hc : 0;
                    long sizeBytes = long.TryParse(disk["Size"]?.ToString(), out var sz) ? sz : 0;

                    var info = new StorageDriveInfo
                    {
                        DiskNumber = diskNum,
                        FriendlyName = disk["FriendlyName"]?.ToString()?.Trim() ?? $"Disk {diskNum}",
                        Model = disk["Model"]?.ToString()?.Trim() ?? disk["FriendlyName"]?.ToString()?.Trim() ?? $"Disk {diskNum}",
                        SerialNumber = CleanSerial(disk["SerialNumber"]?.ToString()),
                        FirmwareVersion = disk["FirmwareVersion"]?.ToString()?.Trim() ?? "-",
                        BusTypeName = MapBusType(busType),
                        MediaKind = ClassifyMedia(mediaType, busType, disk["FriendlyName"]?.ToString() ?? ""),
                        SizeBytes = sizeBytes,
                        HealthStatus = MapHealthStatus(healthCode),
                        OperationalStatus = MapOperationalStatus(disk["OperationalStatus"]),
                        TelemetrySource = "Windows Storage WMI"
                    };

                    if (diskNum >= 0 && partitionMap.TryGetValue(diskNum, out var parts))
                    {
                        info.Partitions = parts;
                    }

                    // 1. Try MSFT_StorageReliabilityCounter (associators)
                    TryReadReliabilityCounter(scope, disk, info);

                    // 2. Try direct NVMe / Storage IOCTL queries
                    if (diskNum >= 0 && info.MediaKind != StorageMediaKind.Virtual)
                    {
                        TryReadStorageTemperatureIoctl(diskNum, info);
                        if (busType == 17 || info.MediaKind == StorageMediaKind.NvmeSsd)
                        {
                            TryReadNvmeSmartLogIoctl(diskNum, info);
                        }
                    }

                    drives.Add(info);
                }
            }
            catch
            {
                // Fallback to Win32_DiskDrive if root\Microsoft\Windows\Storage fails
                FallbackWin32Disks(drives, partitionMap);
            }

            // 3. Supplement with WMI SATA SMART failure predict data
            TryReadWmiSataSmart(drives);

            // Compute clean HealthPercent where available
            foreach (var d in drives)
            {
                if (!d.HealthPercent.HasValue)
                {
                    if (d.WearPercent.HasValue)
                    {
                        d.HealthPercent = Math.Clamp(100 - d.WearPercent.Value, 0, 100);
                    }
                    else if (d.PredictFailure || d.HealthStatus == "Unhealthy")
                    {
                        d.HealthPercent = 25;
                    }
                    else if (d.HealthStatus == "Warning")
                    {
                        d.HealthPercent = 65;
                    }
                    else
                    {
                        d.HealthPercent = 100;
                    }
                }
            }

            return drives.OrderBy(d => d.MediaKind == StorageMediaKind.Virtual ? 1 : 0).ThenBy(d => d.DiskNumber).ToList();
        });
    }

    public Task<double> MeasureQuickReadSpeedMbpsAsync(string driveLetter, CancellationToken ct)
    {
        return Task.Run(() =>
        {
            string root = driveLetter.EndsWith('\\') ? driveLetter : driveLetter + "\\";
            string testDir = Path.Combine(Path.GetTempPath(), "WinDiagPro_Bench");
            // Try benchmarking on target drive if writable, else scan an existing large file read-only
            try
            {
                long bytesReadTotal = 0;
                var sw = Stopwatch.StartNew();
                byte[] buffer = new byte[1024 * 1024]; // 1 MB chunk

                // Pick a safe non-destructive temp file on target drive if accessible, or fall back to scanning readable files
                string probeFile = Path.Combine(root, $".windiag_speed_{Guid.NewGuid():N}.tmp");
                bool createdProbe = false;
                try
                {
                    using (var fs = new FileStream(probeFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, buffer.Length, FileOptions.WriteThrough))
                    {
                        new Random(42).NextBytes(buffer);
                        for (int i = 0; i < 64; i++) // 64 MB probe
                        {
                            ct.ThrowIfCancellationRequested();
                            fs.Write(buffer, 0, buffer.Length);
                        }
                    }
                    createdProbe = true;
                }
                catch { }

                if (createdProbe)
                {
                    try
                    {
                        sw.Restart();
                        using (var fs = new FileStream(probeFile, FileMode.Open, FileAccess.Read, FileShare.Read, buffer.Length, FileOptions.SequentialScan))
                        {
                            int r;
                            while ((r = fs.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                ct.ThrowIfCancellationRequested();
                                bytesReadTotal += r;
                            }
                        }
                        sw.Stop();
                    }
                    finally
                    {
                        try { File.Delete(probeFile); } catch { }
                    }
                }
                else
                {
                    // Read-only fallback: read existing files on the drive up to 64 MB
                    sw.Restart();
                    foreach (var file in SafeEnumerateFiles(root))
                    {
                        ct.ThrowIfCancellationRequested();
                        try
                        {
                            using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 262144, FileOptions.SequentialScan);
                            int r;
                            while ((r = fs.Read(buffer, 0, buffer.Length)) > 0)
                            {
                                bytesReadTotal += r;
                                if (bytesReadTotal >= 64L * 1024 * 1024 || sw.Elapsed.TotalSeconds > 3.0) break;
                            }
                        }
                        catch { }

                        if (bytesReadTotal >= 64L * 1024 * 1024 || sw.Elapsed.TotalSeconds > 3.0) break;
                    }
                    sw.Stop();
                }

                if (bytesReadTotal <= 0 || sw.Elapsed.TotalSeconds <= 0.001) return 0;
                return (bytesReadTotal / (1024.0 * 1024.0)) / sw.Elapsed.TotalSeconds;
            }
            catch
            {
                return 0;
            }
        }, ct);
    }

    private static IEnumerable<string> SafeEnumerateFiles(string root)
    {
        var dirs = new Queue<string>();
        dirs.Enqueue(root);
        int visited = 0;
        while (dirs.Count > 0 && visited < 40)
        {
            string dir = dirs.Dequeue();
            visited++;
            string[] files = [];
            try { files = Directory.GetFiles(dir); } catch { }
            foreach (var f in files)
            {
                long len = 0;
                try { len = new FileInfo(f).Length; } catch { }
                if (len >= 512 * 1024) yield return f;
            }

            string[] subDirs = [];
            try { subDirs = Directory.GetDirectories(dir); } catch { }
            foreach (var sd in subDirs.Take(8))
            {
                dirs.Enqueue(sd);
            }
        }
    }

    private static Dictionary<int, List<StoragePartitionInfo>> BuildPartitionMap()
    {
        var map = new Dictionary<int, List<StoragePartitionInfo>>();
        try
        {
            var driveInfos = DriveInfo.GetDrives()
                .Where(d => d.IsReady)
                .ToDictionary(d => char.ToUpperInvariant(d.Name[0]), d => d);

            var scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            scope.Connect();
            using var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DiskNumber, DriveLetter, Size FROM MSFT_Partition"));
            foreach (ManagementObject p in q.Get())
            {
                if (!int.TryParse(p["DiskNumber"]?.ToString(), out int diskNum)) continue;
                var dlRaw = p["DriveLetter"]?.ToString();
                if (string.IsNullOrWhiteSpace(dlRaw)) continue;
                char letter = char.ToUpperInvariant(dlRaw[0]);
                if (letter < 'A' || letter > 'Z') continue;

                var pInfo = new StoragePartitionInfo { DriveLetter = $"{letter}:" };
                if (driveInfos.TryGetValue(letter, out var di))
                {
                    pInfo.VolumeLabel = di.VolumeLabel;
                    pInfo.FileSystem = di.DriveFormat;
                    pInfo.TotalBytes = di.TotalSize;
                    pInfo.FreeBytes = di.AvailableFreeSpace;
                }
                else if (long.TryParse(p["Size"]?.ToString(), out long sz))
                {
                    pInfo.TotalBytes = sz;
                }

                if (!map.TryGetValue(diskNum, out var list))
                {
                    list = new List<StoragePartitionInfo>();
                    map[diskNum] = list;
                }
                list.Add(pInfo);
            }
        }
        catch { }
        return map;
    }

    private static void TryReadReliabilityCounter(ManagementScope scope, ManagementObject physicalDisk, StorageDriveInfo info)
    {
        try
        {
            var objectId = physicalDisk["ObjectId"]?.ToString();
            if (string.IsNullOrEmpty(objectId)) return;

            var rels = physicalDisk.GetRelated("MSFT_StorageReliabilityCounter");
            foreach (ManagementObject rel in rels)
            {
                bool foundAny = false;
                if (TryGetInt(rel, "Temperature", out int temp) && temp is > 0 and < 150)
                {
                    info.TemperatureC = temp;
                    foundAny = true;
                }
                if (TryGetInt(rel, "Wear", out int wear) && wear is >= 0 and <= 100)
                {
                    info.WearPercent = wear;
                    foundAny = true;
                }
                if (TryGetLong(rel, "PowerOnHours", out long poh) && poh > 0)
                {
                    info.PowerOnHours = poh;
                    foundAny = true;
                }
                if (TryGetLong(rel, "ReadErrorsTotal", out long re))
                {
                    info.ReadErrors = re;
                    foundAny = true;
                }
                if (TryGetLong(rel, "WriteErrorsTotal", out long we))
                {
                    info.WriteErrors = we;
                    foundAny = true;
                }

                if (foundAny)
                {
                    info.HasDeepSmartData = true;
                    info.TelemetrySource = "Windows Storage Reliability SMART";
                }
                break;
            }
        }
        catch { }
    }

    private static void TryReadStorageTemperatureIoctl(int diskNumber, StorageDriveInfo info)
    {
        try
        {
            using var handle = CreateFile(
                $@"\\.\PhysicalDrive{diskNumber}",
                0, // Zero access often suffices for basic storage property queries even without Admin!
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);

            if (handle.IsInvalid) return;

            // STORAGE_PROPERTY_QUERY { PropertyId = StorageDeviceTemperatureProperty (14), QueryType = PropertyStandardQuery (0) }
            byte[] query = new byte[12];
            BitConverter.GetBytes(14).CopyTo(query, 0); // StorageDeviceTemperatureProperty
            BitConverter.GetBytes(0).CopyTo(query, 4);  // PropertyStandardQuery

            byte[] output = new byte[512];
            if (DeviceIoControl(handle, IOCTL_STORAGE_QUERY_PROPERTY, query, query.Length, output, output.Length, out int returned, IntPtr.Zero) && returned >= 40)
            {
                // STORAGE_TEMPERATURE_DATA_DESCRIPTOR:
                // offset 0: Version (4), 4: Size (4), 8: CriticalTemp (2), 10: WarningTemp (2), 12: InfoCount (2), 14: Reserved (2), 16..31: Reserved (16)
                // offset 32: STORAGE_TEMPERATURE_INFO[0] -> Index (2), Temperature (int16 at offset 34)
                short infoCount = BitConverter.ToInt16(output, 12);
                if (infoCount > 0)
                {
                    short tempC = BitConverter.ToInt16(output, 34);
                    if (tempC is > 0 and < 120)
                    {
                        info.TemperatureC ??= tempC;
                        info.HasDeepSmartData = true;
                    }
                }
            }
        }
        catch { }
    }

    private static void TryReadNvmeSmartLogIoctl(int diskNumber, StorageDriveInfo info)
    {
        try
        {
            using var handle = CreateFile(
                $@"\\.\PhysicalDrive{diskNumber}",
                GENERIC_READ | GENERIC_WRITE,
                FILE_SHARE_READ | FILE_SHARE_WRITE,
                IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);

            if (handle.IsInvalid) return;

            // STORAGE_PROPERTY_QUERY (8 bytes) + STORAGE_PROTOCOL_SPECIFIC_DATA (40 bytes) + 512 byte NVMe Health Log
            const int headerSize = 8;
            const int protoSize = 40;
            const int logSize = 512;
            byte[] buffer = new byte[headerSize + protoSize + logSize];

            BitConverter.GetBytes(50).CopyTo(buffer, 0); // StorageDeviceProtocolSpecificProperty = 50 (or 49 Adapter)
            BitConverter.GetBytes(0).CopyTo(buffer, 4);  // PropertyStandardQuery

            // STORAGE_PROTOCOL_SPECIFIC_DATA at offset 8:
            BitConverter.GetBytes(3).CopyTo(buffer, 8);          // ProtocolType = ProtocolTypeNvme (3)
            BitConverter.GetBytes(2).CopyTo(buffer, 12);         // DataType = NVMeDataTypeLogPage (2)
            BitConverter.GetBytes(0x02).CopyTo(buffer, 16);      // ProtocolDataRequestValue = NVME_LOG_PAGE_HEALTH_INFO (0x02)
            BitConverter.GetBytes(0).CopyTo(buffer, 20);         // ProtocolDataRequestSubValue = 0
            BitConverter.GetBytes(protoSize).CopyTo(buffer, 24); // ProtocolDataOffset
            BitConverter.GetBytes(logSize).CopyTo(buffer, 28);   // ProtocolDataLength

            if (!DeviceIoControl(handle, IOCTL_STORAGE_QUERY_PROPERTY, buffer, buffer.Length, buffer, buffer.Length, out int returned, IntPtr.Zero))
            {
                // Retry with StorageAdapterProtocolSpecificProperty = 49
                BitConverter.GetBytes(49).CopyTo(buffer, 0);
                if (!DeviceIoControl(handle, IOCTL_STORAGE_QUERY_PROPERTY, buffer, buffer.Length, buffer, buffer.Length, out returned, IntPtr.Zero))
                    return;
            }

            if (returned < headerSize + protoSize + 192) return;

            int logOffset = headerSize + protoSize;
            byte criticalWarning = buffer[logOffset + 0];
            ushort tempKelvin = BitConverter.ToUInt16(buffer, logOffset + 1);
            int tempC = tempKelvin - 273;
            byte availSpare = buffer[logOffset + 3];
            byte spareThreshold = buffer[logOffset + 4];
            byte percentUsed = buffer[logOffset + 5];

            // Data Units Read (offset 32, 16 bytes little-endian, each unit = 512,000 bytes)
            ulong dataUnitsReadLo = BitConverter.ToUInt64(buffer, logOffset + 32);
            ulong dataUnitsWrittenLo = BitConverter.ToUInt64(buffer, logOffset + 48);
            ulong powerCycles = BitConverter.ToUInt64(buffer, logOffset + 112);
            ulong powerOnHours = BitConverter.ToUInt64(buffer, logOffset + 128);
            ulong unsafeShutdowns = BitConverter.ToUInt64(buffer, logOffset + 144);
            ulong mediaErrors = BitConverter.ToUInt64(buffer, logOffset + 160);

            if (tempC is > 0 and < 125) info.TemperatureC = tempC;
            info.AvailableSparePercent = availSpare;
            info.WearPercent = Math.Clamp((int)percentUsed, 0, 100);
            info.HealthPercent = Math.Clamp(100 - percentUsed, 0, 100);
            info.PowerCycles = (long)Math.Min(powerCycles, long.MaxValue);
            info.PowerOnHours = (long)Math.Min(powerOnHours, long.MaxValue);
            info.TotalReadTb = (dataUnitsReadLo * 512000.0) / 1_000_000_000_000.0;
            info.TotalWrittenTb = (dataUnitsWrittenLo * 512000.0) / 1_000_000_000_000.0;
            info.ReadErrors = (long)Math.Min(mediaErrors, long.MaxValue);
            info.PredictFailure = criticalWarning != 0;
            info.HasDeepSmartData = true;
            info.TelemetrySource = "NVMe SMART Health Log (IOCTL)";

            info.SmartAttributes.Clear();
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x00", Name = "Critical Warning", ValueDisplay = $"0x{criticalWarning:X2}", Status = criticalWarning == 0 ? "Normal" : "Peringatan", IsCritical = criticalWarning != 0 });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x01", Name = "Suhu Komposit", ValueDisplay = $"{tempC} °C", Status = tempC >= 70 ? "Panas" : "Normal", IsWarning = tempC >= 65, IsCritical = tempC >= 75 });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x03", Name = "Available Spare", ValueDisplay = $"{availSpare}% (Min {spareThreshold}%)", Status = availSpare <= spareThreshold ? "Kritis" : "Normal", IsCritical = availSpare <= spareThreshold });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x05", Name = "Percentage Used (Wear)", ValueDisplay = $"{percentUsed}%", Status = percentUsed >= 90 ? "Tinggi" : "Normal", IsWarning = percentUsed >= 80 });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x20", Name = "Total Data Dibaca", ValueDisplay = $"{info.TotalReadTb:0.00} TB", Status = "Normal" });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x30", Name = "Total Data Ditulis (TBW)", ValueDisplay = $"{info.TotalWrittenTb:0.00} TB", Status = "Normal" });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x70", Name = "Power Cycles", ValueDisplay = $"{powerCycles:N0}x", Status = "Normal" });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x80", Name = "Power-On Hours", ValueDisplay = $"{powerOnHours:N0} jam", Status = "Normal" });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0x90", Name = "Unsafe Shutdowns", ValueDisplay = $"{unsafeShutdowns:N0}x", Status = unsafeShutdowns > 50 ? "Perhatikan" : "Normal", IsWarning = unsafeShutdowns > 50 });
            info.SmartAttributes.Add(new SmartAttributeInfo { Id = "0xA0", Name = "Media & Data Integrity Errors", ValueDisplay = $"{mediaErrors:N0}", Status = mediaErrors == 0 ? "Normal" : "Error", IsCritical = mediaErrors > 0 });
        }
        catch { }
    }

    private static void TryReadWmiSataSmart(List<StorageDriveInfo> drives)
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Connect();

            using var statusSearcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceName, PredictFailure FROM MSStorageDriver_FailurePredictStatus"));
            var predictMap = new List<(string Instance, bool Predict)>();
            foreach (ManagementObject obj in statusSearcher.Get())
            {
                string inst = obj["InstanceName"]?.ToString() ?? "";
                bool pf = obj["PredictFailure"] is bool b && b;
                predictMap.Add((inst, pf));
            }

            using var dataSearcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceName, VendorSpecific FROM MSStorageDriver_FailurePredictData"));
            int idx = 0;
            foreach (ManagementObject obj in dataSearcher.Get())
            {
                if (obj["VendorSpecific"] is not byte[] raw || raw.Length < 14) continue;
                string inst = obj["InstanceName"]?.ToString() ?? "";

                // Match by model substring or index fallback
                var target = drives.FirstOrDefault(d =>
                    d.MediaKind != StorageMediaKind.Virtual &&
                    !d.HasDeepSmartData &&
                    !string.IsNullOrWhiteSpace(d.Model) &&
                    inst.Contains(d.Model.Split(' ')[0], StringComparison.OrdinalIgnoreCase))
                    ?? drives.Where(d => d.MediaKind != StorageMediaKind.Virtual && !d.HasDeepSmartData).ElementAtOrDefault(idx);

                idx++;
                if (target is null) continue;

                var pfMatch = predictMap.FirstOrDefault(p => p.Instance == inst);
                if (pfMatch.Predict) target.PredictFailure = true;

                // Parse 12-byte SMART attribute entries starting at offset 2
                for (int off = 2; off + 11 < raw.Length; off += 12)
                {
                    byte attrId = raw[off];
                    if (attrId == 0) continue;
                    byte currentVal = raw[off + 3];
                    long rawVal = 0;
                    for (int b = 0; b < 6; b++)
                    {
                        rawVal |= ((long)raw[off + 5 + b]) << (b * 8);
                    }

                    string name = MapSmartAttributeName(attrId);
                    if (name == string.Empty) continue;

                    bool warn = false;
                    bool crit = false;
                    string display = rawVal.ToString("N0");

                    switch (attrId)
                    {
                        case 0xC2: // Temperature
                        case 0xBE:
                            int tc = (int)(rawVal & 0xFF);
                            if (tc is > 0 and < 110)
                            {
                                target.TemperatureC ??= tc;
                                display = $"{tc} °C";
                                warn = tc >= 55;
                                crit = tc >= 65;
                            }
                            break;
                        case 0x09: // Power-On Hours
                            target.PowerOnHours ??= rawVal & 0xFFFFFF;
                            display = $"{(rawVal & 0xFFFFFF):N0} jam";
                            break;
                        case 0x0C: // Power Cycle Count
                            target.PowerCycles ??= rawVal & 0xFFFFFF;
                            display = $"{(rawVal & 0xFFFFFF):N0}x";
                            break;
                        case 0x05: // Reallocated Sectors
                        case 0xC5: // Current Pending Sectors
                        case 0xC6: // Uncorrectable Sectors
                            warn = rawVal > 0;
                            crit = rawVal > 10;
                            if (attrId == 0x05 && rawVal > 0) target.ReadErrors = (target.ReadErrors ?? 0) + rawVal;
                            break;
                        case 0xE7: // SSD Life Left
                        case 0xCA:
                            if (currentVal is >= 0 and <= 100)
                            {
                                target.HealthPercent = currentVal;
                                target.WearPercent = 100 - currentVal;
                                display = $"{currentVal}% sisa";
                            }
                            break;
                    }

                    target.SmartAttributes.Add(new SmartAttributeInfo
                    {
                        Id = $"0x{attrId:X2}",
                        Name = name,
                        ValueDisplay = display,
                        Status = crit ? "Kritis" : warn ? "Perhatikan" : "Normal",
                        IsWarning = warn,
                        IsCritical = crit
                    });
                    target.HasDeepSmartData = true;
                    target.TelemetrySource = "SATA / ATA SMART (WMI)";
                }
            }
        }
        catch { }
    }

    private static void FallbackWin32Disks(List<StorageDriveInfo> drives, Dictionary<int, List<StoragePartitionInfo>> partitionMap)
    {
        try
        {
            using var s = new ManagementObjectSearcher("SELECT Index, Model, SerialNumber, InterfaceType, Size, Status FROM Win32_DiskDrive");
            foreach (ManagementObject obj in s.Get())
            {
                int idx = int.TryParse(obj["Index"]?.ToString(), out var i) ? i : -1;
                string iface = obj["InterfaceType"]?.ToString() ?? "Storage";
                string model = obj["Model"]?.ToString()?.Trim() ?? $"Disk {idx}";
                var d = new StorageDriveInfo
                {
                    DiskNumber = idx,
                    FriendlyName = model,
                    Model = model,
                    SerialNumber = CleanSerial(obj["SerialNumber"]?.ToString()),
                    BusTypeName = iface,
                    MediaKind = model.Contains("SSD", StringComparison.OrdinalIgnoreCase) || model.Contains("NVMe", StringComparison.OrdinalIgnoreCase)
                        ? StorageMediaKind.NvmeSsd : StorageMediaKind.Hdd,
                    SizeBytes = long.TryParse(obj["Size"]?.ToString(), out var sz) ? sz : 0,
                    HealthStatus = (obj["Status"]?.ToString() ?? "OK") == "OK" ? "Healthy" : "Warning",
                    OperationalStatus = obj["Status"]?.ToString() ?? "OK"
                };
                if (idx >= 0 && partitionMap.TryGetValue(idx, out var parts)) d.Partitions = parts;
                drives.Add(d);
            }
        }
        catch { }
    }

    private static string CleanSerial(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "-";
        string cleaned = s.Trim();
        return cleaned.Length <= 1 ? "-" : cleaned;
    }

    private static string MapBusType(int busType) => busType switch
    {
        3 => "ATA",
        7 => "USB",
        8 => "RAID",
        10 => "SAS",
        11 => "SATA",
        12 => "SD",
        14 => "Virtual",
        15 => "File-Backed Virtual",
        17 => "NVMe (PCIe)",
        _ => $"Bus #{busType}"
    };

    private static StorageMediaKind ClassifyMedia(int mediaType, int busType, string name)
    {
        if (busType is 14 or 15 || name.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
            return StorageMediaKind.Virtual;
        if (busType == 17)
            return StorageMediaKind.NvmeSsd;
        if (busType == 7)
            return mediaType == 4 ? StorageMediaKind.SataSsd : StorageMediaKind.UsbExternal;
        if (mediaType == 4)
            return StorageMediaKind.SataSsd;
        if (mediaType == 3)
            return StorageMediaKind.Hdd;
        if (name.Contains("SSD", StringComparison.OrdinalIgnoreCase) || name.Contains("NVMe", StringComparison.OrdinalIgnoreCase))
            return StorageMediaKind.NvmeSsd;
        return StorageMediaKind.Unknown;
    }

    private static string MapHealthStatus(int code) => code switch
    {
        0 => "Healthy",
        1 => "Warning",
        2 => "Unhealthy",
        _ => "Unknown"
    };

    private static string MapOperationalStatus(object? raw)
    {
        if (raw is ushort[] arr && arr.Length > 0)
        {
            return arr[0] switch
            {
                2 => "OK (Normal)",
                3 => "Degraded",
                6 => "Error",
                10 => "Stopped",
                _ => $"Status {arr[0]}"
            };
        }
        return "OK";
    }

    private static string MapSmartAttributeName(byte id) => id switch
    {
        0x01 => "Read Error Rate",
        0x05 => "Reallocated Sectors Count",
        0x09 => "Power-On Hours",
        0x0C => "Power Cycle Count",
        0xAB => "SSD Program Fail Count",
        0xAC => "SSD Erase Fail Count",
        0xAD => "SSD Wear Leveling Count",
        0xAE => "Unexpected Power Loss",
        0xBE => "Airflow Temperature",
        0xC2 => "Drive Temperature",
        0xC4 => "Reallocation Event Count",
        0xC5 => "Current Pending Sector Count",
        0xC6 => "Offline Uncorrectable Sectors",
        0xC7 => "UltraDMA CRC Error Count",
        0xCA => "Percent Lifetime Remaining",
        0xE7 => "SSD Life Left",
        0xF1 => "Total LBAs Written",
        0xF2 => "Total LBAs Read",
        _ => string.Empty
    };

    private static bool TryGetInt(ManagementObject obj, string prop, out int value)
    {
        value = 0;
        try { return int.TryParse(obj[prop]?.ToString(), out value); }
        catch { return false; }
    }

    private static bool TryGetLong(ManagementObject obj, string prop, out long value)
    {
        value = 0;
        try { return long.TryParse(obj[prop]?.ToString(), out value); }
        catch { return false; }
    }
}

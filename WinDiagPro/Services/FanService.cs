using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;
using WinDiagPro.Models;

namespace WinDiagPro.Services;

/// <summary>
/// 100% antivirus-safe, zero-driver fan & thermal telemetry service.
/// Accurately counts physical fans (NVIDIA NVML + Intel IPF/DPTF Fan Participants TFN1/TFN2 + deduplicated ACPI fans),
/// reads live Windows thermal counters without requiring Admin,
/// supports direct PWM speed control where official driver APIs exist (e.g., NVIDIA NVML),
/// and provides safe multi-level thermal spin-up profiles (Medium / Max / Auto-Ramp) + Windows Active Cooling Policy
/// for laptops whose BIOS/Embedded Controller locks direct software PWM overrides.
/// </summary>
public sealed class FanService : IDisposable
{
    private readonly Dictionary<string, (IntPtr DeviceHandle, uint FanIndex)> _nvmlFanControls = new();
    private readonly Dictionary<string, double> _maxObservedRpm = new();
    private readonly object _sync = new();
    private bool _nvmlLoaded;
    private bool _nvmlInitialized;
    private bool _initAttempted;

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlInitDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlShutdownDelegate();
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetCountDelegate(out uint deviceCount);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetHandleByIndexDelegate(uint index, out IntPtr device);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetNameDelegate(IntPtr device, [Out] byte[] name, uint length);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetNumFansDelegate(IntPtr device, out uint numFans);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetFanSpeedV2Delegate(IntPtr device, uint fan, out uint speedPercent);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceSetFanSpeedV2Delegate(IntPtr device, uint fan, uint speedPercent);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceSetDefaultFanSpeedV2Delegate(IntPtr device, uint fan);
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate int NvmlDeviceGetTemperatureDelegate(IntPtr device, uint sensorType, out uint tempC);

    private IntPtr _nvmlHandle = IntPtr.Zero;
    private NvmlShutdownDelegate? _nvmlShutdown;
    private NvmlDeviceGetCountDelegate? _nvmlGetCount;
    private NvmlDeviceGetHandleByIndexDelegate? _nvmlGetHandle;
    private NvmlDeviceGetNameDelegate? _nvmlGetName;
    private NvmlDeviceGetNumFansDelegate? _nvmlGetNumFans;
    private NvmlDeviceGetFanSpeedV2Delegate? _nvmlGetFanSpeedV2;
    private NvmlDeviceSetFanSpeedV2Delegate? _nvmlSetFanSpeedV2;
    private NvmlDeviceSetDefaultFanSpeedV2Delegate? _nvmlSetDefaultFanSpeedV2;
    private NvmlDeviceGetTemperatureDelegate? _nvmlGetTemp;

    public void Initialize()
    {
        lock (_sync)
        {
            if (_initAttempted) return;
            _initAttempted = true;
            TryInitializeNvml();
        }
    }

    private void TryInitializeNvml()
    {
        try
        {
            string sysNvml = Path.Combine(Environment.SystemDirectory, "nvml.dll");
            string progNvml = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NVIDIA Corporation", "NVSMI", "nvml.dll");
            string? candidate = File.Exists(sysNvml) ? sysNvml : (File.Exists(progNvml) ? progNvml : null);
            if (candidate is null) return;

            if (!NativeLibrary.TryLoad(candidate, out _nvmlHandle)) return;
            _nvmlLoaded = true;

            var init = GetExport<NvmlInitDelegate>("nvmlInit_v2") ?? GetExport<NvmlInitDelegate>("nvmlInit");
            _nvmlShutdown = GetExport<NvmlShutdownDelegate>("nvmlShutdown");
            _nvmlGetCount = GetExport<NvmlDeviceGetCountDelegate>("nvmlDeviceGetCount_v2");
            _nvmlGetHandle = GetExport<NvmlDeviceGetHandleByIndexDelegate>("nvmlDeviceGetHandleByIndex_v2");
            _nvmlGetName = GetExport<NvmlDeviceGetNameDelegate>("nvmlDeviceGetName");
            _nvmlGetNumFans = GetExport<NvmlDeviceGetNumFansDelegate>("nvmlDeviceGetNumFans");
            _nvmlGetFanSpeedV2 = GetExport<NvmlDeviceGetFanSpeedV2Delegate>("nvmlDeviceGetFanSpeed_v2");
            _nvmlSetFanSpeedV2 = GetExport<NvmlDeviceSetFanSpeedV2Delegate>("nvmlDeviceSetFanSpeed_v2");
            _nvmlSetDefaultFanSpeedV2 = GetExport<NvmlDeviceSetDefaultFanSpeedV2Delegate>("nvmlDeviceSetDefaultFanSpeed_v2");
            _nvmlGetTemp = GetExport<NvmlDeviceGetTemperatureDelegate>("nvmlDeviceGetTemperature");

            if (init is not null && init() == 0)
            {
                _nvmlInitialized = true;
            }
        }
        catch
        {
            _nvmlInitialized = false;
        }
    }

    private T? GetExport<T>(string name) where T : Delegate
    {
        if (_nvmlHandle == IntPtr.Zero) return null;
        return NativeLibrary.TryGetExport(_nvmlHandle, name, out IntPtr addr)
            ? Marshal.GetDelegateForFunctionPointer<T>(addr)
            : null;
    }

    public Task<FanSnapshot> ReadSnapshotAsync()
    {
        return Task.Run(() =>
        {
            Initialize();
            var snap = new FanSnapshot
            {
                IsAdministrator = ElevationHelper.IsAdministrator()
            };

            lock (_sync)
            {
                _nvmlFanControls.Clear();
                if (_nvmlInitialized)
                {
                    ReadNvmlGpuFans(snap);
                }
            }

            // Read external WMI bridge if user runs an external hardware monitor (read-only, drops zero drivers)
            int beforeExternal = snap.Fans.Count;
            TryReadExternalWmiBridge(snap, @"\\.\root\LibreHardwareMonitor");
            TryReadExternalWmiBridge(snap, @"\\.\root\OpenHardwareMonitor");
            bool hasExternalSystemFans = snap.Fans.Count > beforeExternal;

            // Read live Windows Thermal Counters (works WITHOUT Admin!)
            ReadThermalPerfCounters(snap);
            if (snap.Temperatures.Count == 0)
            {
                ReadWmiAcpiThermalZones(snap);
            }

            // Read TRUE physical system/chassis fans via PnP (avoids Win32_Fan triple-counting ACPI thermal trip states!)
            if (!hasExternalSystemFans)
            {
                ReadPhysicalSystemFans(snap);
            }

            snap.HasHardwareRpmSensors = snap.Fans.Any(f => f.Rpm.HasValue || f.SpeedPercent.HasValue);
            snap.HasControllableFans = snap.Fans.Any(f => f.CanControlSpeed);

            if (snap.Fans.Count == 0)
            {
                snap.TelemetryNote = Loc.T(
                    "No active cooling fans exposed in ACPI/drivers (device may be fanless or firmware EC is closed).",
                    "Tidak ada kipas aktif terdeteksi di ACPI/driver (perangkat mungkin fanless atau EC tertutup).");
            }
            else if (snap.HasControllableFans)
            {
                snap.TelemetryNote = Loc.T(
                    $"Detected {snap.Fans.Count} physical fan(s) with official PWM speed control enabled.",
                    $"Terdeteksi {snap.Fans.Count} kipas fisik dengan kontrol kecepatan PWM resmi aktif.");
            }
            else
            {
                snap.TelemetryNote = Loc.T(
                    $"Detected {snap.Fans.Count} physical fan(s) managed automatically by BIOS/EC firmware. Windows does not provide an API to force manual RPM on locked laptop ECs without vendor drivers — use the safe load-level buttons (Medium / High / Ramp) on the fan card to trigger and verify fan spin-up.",
                    $"Terdeteksi {snap.Fans.Count} kipas fisik (dikontrol otomatis oleh Firmware BIOS/EC). Windows tidak menyediakan API untuk memaksa RPM langsung pada EC laptop terkunci tanpa driver vendor — gunakan tombol level Beban Uji (Sedang / Kencang / Ramp) pada kartu kipas untuk memicu dan menguji perubahan kecepatan putarannya secara aman.");
            }

            return snap;
        });
    }

    private void ReadNvmlGpuFans(FanSnapshot snap)
    {
        if (_nvmlGetCount is null || _nvmlGetHandle is null) return;
        try
        {
            if (_nvmlGetCount(out uint count) != 0 || count == 0) return;

            for (uint d = 0; d < count; d++)
            {
                if (_nvmlGetHandle(d, out IntPtr dev) != 0) continue;

                string gpuName = $"NVIDIA GPU #{d + 1}";
                if (_nvmlGetName is not null)
                {
                    byte[] buf = new byte[96];
                    if (_nvmlGetName(dev, buf, (uint)buf.Length) == 0)
                    {
                        int zero = Array.IndexOf(buf, (byte)0);
                        gpuName = System.Text.Encoding.ASCII.GetString(buf, 0, zero >= 0 ? zero : buf.Length).Trim();
                    }
                }

                if (_nvmlGetTemp is not null && _nvmlGetTemp(dev, 0, out uint tempC) == 0 && tempC is > 0 and < 130)
                {
                    snap.Temperatures.Add(new ThermalReading
                    {
                        Name = "GPU Core",
                        Source = gpuName,
                        TemperatureC = tempC
                    });
                }

                uint numFans = 0;
                if (_nvmlGetNumFans is not null && _nvmlGetNumFans(dev, out numFans) == 0 && numFans > 0)
                {
                    for (uint f = 0; f < numFans; f++)
                    {
                        double? pct = null;
                        if (_nvmlGetFanSpeedV2 is not null && _nvmlGetFanSpeedV2(dev, f, out uint sp) == 0)
                        {
                            pct = Math.Clamp(sp, 0u, 100u);
                        }

                        string id = $"NVML_{d}_FAN_{f}";
                        bool canCtrl = _nvmlSetFanSpeedV2 is not null && snap.IsAdministrator;
                        if (canCtrl)
                        {
                            _nvmlFanControls[id] = (dev, f);
                        }

                        snap.Fans.Add(new FanInfo
                        {
                            Id = id,
                            Name = $"{gpuName} Fan #{f + 1}",
                            HardwareSource = "NVIDIA Official Driver (NVML)",
                            Category = "GPU",
                            SpeedPercent = pct,
                            CanControlSpeed = canCtrl,
                            IsActive = (pct ?? 0) > 0,
                            StatusText = pct.HasValue
                                ? (pct.Value > 0 ? Loc.T($"Spinning ({pct:0}%)", $"Berputar ({pct:0}%)") : "Zero-RPM Mode (0%)")
                                : Loc.T("GPU Sensor Active", "Sensor GPU Aktif")
                        });
                    }
                }
            }
        }
        catch { }
    }

    private void ReadPhysicalSystemFans(FanSnapshot snap)
    {
        // Step 1: Check Intel IPF / DPTF Fan Participants (INTC1048, INTC1063, INTC10A2, INT3404)
        // Each TFN1, TFN2, ... instance represents 1 TRUE physical laptop cooling fan!
        var ipfFans = new List<(string DeviceId, string Name, string Status)>();
        var acpiPnpFans = new List<(string DeviceId, string Name, string Status)>();

        try
        {
            using var pnp = new ManagementObjectSearcher("SELECT Name, DeviceID, HardwareID, Status FROM Win32_PnPEntity WHERE Status='OK'");
            foreach (ManagementObject obj in pnp.Get())
            {
                string name = obj["Name"]?.ToString()?.Trim() ?? "";
                string devId = obj["DeviceID"]?.ToString()?.Trim() ?? "";
                string status = obj["Status"]?.ToString()?.Trim() ?? "OK";
                var hwIds = obj["HardwareID"] as string[] ?? [];
                string hwJoined = string.Join(" ", hwIds);

                bool isIpfFan = hwJoined.Contains("INTC1048", StringComparison.OrdinalIgnoreCase)
                             || hwJoined.Contains("INTC1063", StringComparison.OrdinalIgnoreCase)
                             || hwJoined.Contains("INTC10A2", StringComparison.OrdinalIgnoreCase)
                             || hwJoined.Contains("INT3404", StringComparison.OrdinalIgnoreCase)
                             || name.Contains("Fan Participant", StringComparison.OrdinalIgnoreCase);

                if (isIpfFan)
                {
                    ipfFans.Add((devId, name, status));
                }
                else if (hwJoined.Contains("PNP0C0B", StringComparison.OrdinalIgnoreCase))
                {
                    acpiPnpFans.Add((devId, name, status));
                }
            }
        }
        catch { }

        // Check if Win32_Fan reports any actual DesiredSpeed / trip level count for metadata
        int win32TripCount = 0;
        double? win32DesiredRpm = null;
        try
        {
            using var wf = new ManagementObjectSearcher("SELECT DesiredSpeed FROM Win32_Fan");
            foreach (ManagementObject obj in wf.Get())
            {
                win32TripCount++;
                if (double.TryParse(obj["DesiredSpeed"]?.ToString(), out var ds) && ds > 0)
                {
                    win32DesiredRpm ??= ds;
                }
            }
        }
        catch { }

        if (ipfFans.Count > 0)
        {
            for (int i = 0; i < ipfFans.Count; i++)
            {
                var f = ipfFans[i];
                string shortTag = f.DeviceId.Contains('\\') ? f.DeviceId.Split('\\').Last() : $"FAN{i + 1}";
                string tripNote = win32TripCount > 1
                    ? Loc.T($" • {win32TripCount} ACPI speed stages", $" • {win32TripCount} tingkat kecepatan ACPI")
                    : "";

                snap.Fans.Add(new FanInfo
                {
                    Id = f.DeviceId,
                    Name = ipfFans.Count == 1
                        ? Loc.T($"System / CPU Fan ({shortTag})", $"Kipas Sistem / CPU ({shortTag})")
                        : Loc.T($"Fan #{i + 1} ({shortTag})", $"Kipas #{i + 1} ({shortTag})"),
                    HardwareSource = $"{f.Name} (BIOS/EC){tripNote}",
                    Category = i == 0 ? Loc.T("CPU / Primary", "CPU / Utama") : Loc.T("GPU / Secondary", "GPU / Tambahan"),
                    Rpm = win32DesiredRpm,
                    CanControlSpeed = false,
                    IsActive = f.Status.Equals("OK", StringComparison.OrdinalIgnoreCase),
                    StatusText = win32DesiredRpm.HasValue
                        ? Loc.T($"Active ({win32DesiredRpm.Value:0} RPM)", $"Aktif ({win32DesiredRpm.Value:0} RPM)")
                        : Loc.T("Active — Speed managed automatically by EC Firmware", "Aktif — Kecepatan dikontrol otomatis oleh Firmware EC")
                });
            }
            return;
        }

        if (acpiPnpFans.Count > 0)
        {
            bool allGenericStages = acpiPnpFans.Count > 1 && acpiPnpFans.All(a => a.Name.Equals("ACPI Fan", StringComparison.OrdinalIgnoreCase));
            if (allGenericStages)
            {
                snap.Fans.Add(new FanInfo
                {
                    Id = acpiPnpFans[0].DeviceId,
                    Name = Loc.T("System / CPU Fan (ACPI)", "Kipas Sistem / CPU (ACPI)"),
                    HardwareSource = Loc.T($"ACPI Fan Controller ({acpiPnpFans.Count} ACPI speed stages)", $"ACPI Fan Controller ({acpiPnpFans.Count} tingkat kecepatan ACPI)"),
                    Category = Loc.T("CPU / Primary", "CPU / Utama"),
                    Rpm = win32DesiredRpm,
                    CanControlSpeed = false,
                    IsActive = true,
                    StatusText = Loc.T("Active — Speed managed automatically by BIOS/EC", "Aktif — Kecepatan dikontrol otomatis oleh Firmware BIOS/EC")
                });
            }
            else
            {
                for (int i = 0; i < acpiPnpFans.Count; i++)
                {
                    var f = acpiPnpFans[i];
                    snap.Fans.Add(new FanInfo
                    {
                        Id = f.DeviceId,
                        Name = acpiPnpFans.Count == 1 ? Loc.T("System / CPU Fan (ACPI)", "Kipas Sistem / CPU (ACPI)") : $"{f.Name} #{i + 1}",
                        HardwareSource = $"ACPI Controller ({f.DeviceId})",
                        Category = i == 0 ? Loc.T("CPU / Primary", "CPU / Utama") : "System",
                        Rpm = win32DesiredRpm,
                        CanControlSpeed = false,
                        IsActive = f.Status.Equals("OK", StringComparison.OrdinalIgnoreCase),
                        StatusText = Loc.T("Active — BIOS/EC Auto Control", "Aktif — Kontrol Otomatis BIOS/EC")
                    });
                }
            }
            return;
        }

        if (win32TripCount > 0)
        {
            snap.Fans.Add(new FanInfo
            {
                Id = "ACPI_COOLING_PRIMARY",
                Name = Loc.T("System / CPU Fan", "Kipas Sistem / CPU"),
                HardwareSource = Loc.T($"Windows ACPI Cooling ({win32TripCount} active levels)", $"Windows ACPI Cooling ({win32TripCount} level aktif)"),
                Category = Loc.T("CPU / Primary", "CPU / Utama"),
                Rpm = win32DesiredRpm,
                CanControlSpeed = false,
                IsActive = true,
                StatusText = win32DesiredRpm.HasValue
                    ? Loc.T($"Active ({win32DesiredRpm.Value:0} RPM)", $"Aktif ({win32DesiredRpm.Value:0} RPM)")
                    : Loc.T("Active — EC Auto Control", "Aktif — Kontrol Otomatis EC")
            });
        }
    }

    private void TryReadExternalWmiBridge(FanSnapshot snap, string wmiNamespace)
    {
        try
        {
            var scope = new ManagementScope(wmiNamespace);
            scope.Connect();

            using var fanQ = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT Identifier, Name, Value, SensorType FROM Sensor WHERE SensorType='Fan' OR SensorType='Temperature'"));
            foreach (ManagementObject obj in fanQ.Get())
            {
                string type = obj["SensorType"]?.ToString() ?? "";
                string name = obj["Name"]?.ToString() ?? "Sensor";
                string id = obj["Identifier"]?.ToString() ?? Guid.NewGuid().ToString("N");
                if (!double.TryParse(obj["Value"]?.ToString(), out double val)) continue;

                if (type == "Fan")
                {
                    if (!_maxObservedRpm.TryGetValue(id, out var prev) || val > prev)
                        _maxObservedRpm[id] = val;

                    snap.Fans.Add(new FanInfo
                    {
                        Id = id,
                        Name = name,
                        HardwareSource = "Hardware Monitor WMI Bridge",
                        Category = "System",
                        Rpm = Math.Round(val, 0),
                        SpeedPercent = Math.Clamp((val / 4500.0) * 100.0, 0, 100),
                        MaxObservedRpm = _maxObservedRpm[id],
                        CanControlSpeed = false,
                        IsActive = val > 0,
                        StatusText = val > 0 ? $"Berputar ({val:0} RPM)" : "0 RPM (Idle)"
                    });
                }
                else if (type == "Temperature" && val is > 5 and < 125 && snap.Temperatures.Count < 8)
                {
                    snap.Temperatures.Add(new ThermalReading
                    {
                        Name = name,
                        Source = "Hardware Monitor",
                        TemperatureC = Math.Round(val, 1)
                    });
                }
            }
        }
        catch { }
    }

    private static void ReadThermalPerfCounters(FanSnapshot snap)
    {
        try
        {
            using var searcher = new ManagementObjectSearcher("SELECT Name, Temperature, HighPrecisionTemperature FROM Win32_PerfFormattedData_Counters_ThermalZoneInformation");
            int idx = 1;
            foreach (ManagementObject obj in searcher.Get())
            {
                string rawName = obj["Name"]?.ToString()?.Trim() ?? $"Zone #{idx}";
                double celsius = 0;

                if (double.TryParse(obj["HighPrecisionTemperature"]?.ToString(), out double hp) && hp > 2732)
                {
                    celsius = (hp / 10.0) - 273.15;
                }
                else if (double.TryParse(obj["Temperature"]?.ToString(), out double k) && k > 273)
                {
                    celsius = k - 273.15;
                }

                if (celsius is > 5 and < 120)
                {
                    string friendly = rawName.Contains("TZ00", StringComparison.OrdinalIgnoreCase)
                        ? $"System Thermal Zone #{idx} ({rawName})"
                        : rawName;

                    snap.Temperatures.Add(new ThermalReading
                    {
                        Name = friendly,
                        Source = "Windows ACPI Thermal Counter",
                        TemperatureC = Math.Round(celsius, 1)
                    });
                    idx++;
                }
            }
        }
        catch { }
    }

    private static void ReadWmiAcpiThermalZones(FanSnapshot snap)
    {
        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Connect();
            using var searcher = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT InstanceName, CurrentTemperature FROM MSAcpi_ThermalZoneTemperature"));
            int idx = 1;
            foreach (ManagementObject obj in searcher.Get())
            {
                if (double.TryParse(obj["CurrentTemperature"]?.ToString(), out var tenthsKelvin) && tenthsKelvin > 2732)
                {
                    double celsius = (tenthsKelvin / 10.0) - 273.15;
                    if (celsius is > 5 and < 120)
                    {
                        snap.Temperatures.Add(new ThermalReading
                        {
                            Name = $"ACPI Thermal Zone #{idx}",
                            Source = "Windows ACPI WMI",
                            TemperatureC = Math.Round(celsius, 1)
                        });
                        idx++;
                    }
                }
            }
        }
        catch { }
    }

    public bool TrySetFanSpeed(string fanId, float percent)
    {
        lock (_sync)
        {
            if (_nvmlSetFanSpeedV2 is null || !_nvmlFanControls.TryGetValue(fanId, out var target))
                return false;

            try
            {
                uint pct = (uint)Math.Clamp(Math.Round(percent), 0, 100);
                return _nvmlSetFanSpeedV2(target.DeviceHandle, target.FanIndex, pct) == 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public bool TryResetFanToAuto(string fanId)
    {
        lock (_sync)
        {
            if (_nvmlSetDefaultFanSpeedV2 is null || !_nvmlFanControls.TryGetValue(fanId, out var target))
                return false;

            try
            {
                return _nvmlSetDefaultFanSpeedV2(target.DeviceHandle, target.FanIndex) == 0;
            }
            catch
            {
                return false;
            }
        }
    }

    public void ResetAllFansToAuto()
    {
        lock (_sync)
        {
            if (_nvmlSetDefaultFanSpeedV2 is null) return;
            foreach (var target in _nvmlFanControls.Values)
            {
                try { _nvmlSetDefaultFanSpeedV2(target.DeviceHandle, target.FanIndex); } catch { }
            }
        }
    }

    /// <summary>
    /// Sets official Windows System Cooling Policy (Active = 1 spins fan up aggressively before throttling CPU; Passive = 0 keeps fan quiet).
    /// </summary>
    public Task<bool> SetWindowsCoolingPolicyAsync(bool activeCooling)
    {
        return Task.Run(() =>
        {
            try
            {
                int val = activeCooling ? 1 : 0;
                RunPowerCfg($"/setacvalueindex SCHEME_CURRENT SUB_PROCESSOR SYSCOOLPOL {val}");
                RunPowerCfg($"/setdcvalueindex SCHEME_CURRENT SUB_PROCESSOR SYSCOOLPOL {val}");
                RunPowerCfg("/setactive SCHEME_CURRENT");
                return true;
            }
            catch
            {
                return false;
            }
        });
    }

    private static void RunPowerCfg(string args)
    {
        var psi = new ProcessStartInfo
        {
            FileName = "powercfg",
            Arguments = args,
            CreateNoWindow = true,
            UseShellExecute = false
        };
        using var p = Process.Start(psi);
        p?.WaitForExit(3000);
    }

    /// <summary>
    /// Runs a controlled, safe multi-level CPU thermal spin-up (intensity 0.5 = Medium, 1.0 = Max)
    /// with automatic 86°C thermal protection cutoff so users can test fan speed escalation on BIOS/EC-locked laptops.
    /// </summary>
    public async Task RunSafeThermalSpinUpAsync(int durationSeconds, double intensity, Action<int, double> onProgress, CancellationToken ct)
    {
        durationSeconds = Math.Clamp(durationSeconds, 5, 30);
        intensity = Math.Clamp(intensity, 0.25, 1.0);
        int threads = Math.Max(1, (int)Math.Round(Environment.ProcessorCount * intensity));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);

        var workers = new List<Task>();
        for (int i = 0; i < threads; i++)
        {
            workers.Add(Task.Run(() =>
            {
                double acc = 1.0001;
                while (!linked.Token.IsCancellationRequested)
                {
                    for (int k = 0; k < 45_000; k++)
                    {
                        acc = Math.Sqrt(acc * acc + 1.234567) % 10000.0 + 1.0;
                    }
                    if (intensity < 0.85)
                    {
                        Thread.Sleep(3);
                    }
                }
                GC.KeepAlive(acc);
            }, linked.Token));
        }

        try
        {
            for (int sec = 1; sec <= durationSeconds; sec++)
            {
                ct.ThrowIfCancellationRequested();
                await Task.Delay(1000, ct);
                var snap = await ReadSnapshotAsync();
                double maxTemp = snap.Temperatures.Count > 0 ? snap.Temperatures.Max(t => t.TemperatureC) : 0;
                onProgress(sec, maxTemp);

                if (maxTemp >= 86.0)
                {
                    break;
                }
            }
        }
        finally
        {
            linked.Cancel();
            try { await Task.WhenAll(workers); } catch { }
        }
    }

    /// <summary>
    /// Runs a smooth, gradual CPU thermal ramp-up from <paramref name="startIntensity"/> to <paramref name="endIntensity"/>
    /// using real-time duty-cycle modulation across CPU cores with an automatic 86°C thermal safety cutoff.
    /// Returns true if the test stopped early due to reaching the 86°C safety limit.
    /// </summary>
    public async Task<bool> RunSafeThermalRampAsync(
        int durationSeconds,
        double startIntensity,
        double endIntensity,
        Action<int, double, double> onProgress,
        CancellationToken ct)
    {
        durationSeconds = Math.Clamp(durationSeconds, 6, 30);
        startIntensity = Math.Clamp(startIntensity, 0.15, 1.0);
        endIntensity = Math.Clamp(endIntensity, startIntensity, 1.0);

        double currentIntensity = startIntensity;
        int threads = Math.Max(1, Environment.ProcessorCount);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        long windowTicks = Math.Max(1, Stopwatch.Frequency / 50); // 20 ms PWM duty window

        var workers = new List<Task>(threads);
        for (int i = 0; i < threads; i++)
        {
            workers.Add(Task.Run(() =>
            {
                double acc = 1.0001;
                while (!linked.Token.IsCancellationRequested)
                {
                    double duty = Volatile.Read(ref currentIntensity);
                    if (duty >= 0.98)
                    {
                        for (int k = 0; k < 45_000; k++)
                        {
                            acc = Math.Sqrt(acc * acc + 1.234567) % 10000.0 + 1.0;
                        }
                        continue;
                    }

                    long startTick = Stopwatch.GetTimestamp();
                    long busyTicks = (long)(windowTicks * Math.Clamp(duty, 0.15, 0.98));

                    while (!linked.Token.IsCancellationRequested && (Stopwatch.GetTimestamp() - startTick) < busyTicks)
                    {
                        for (int k = 0; k < 6_000; k++)
                        {
                            acc = Math.Sqrt(acc * acc + 1.234567) % 10000.0 + 1.0;
                        }
                    }

                    long elapsed = Stopwatch.GetTimestamp() - startTick;
                    int sleepMs = (int)(((windowTicks - elapsed) * 1000.0) / Stopwatch.Frequency);
                    if (sleepMs >= 1 && !linked.Token.IsCancellationRequested)
                    {
                        Thread.Sleep(sleepMs);
                    }
                }
                GC.KeepAlive(acc);
            }, linked.Token));
        }

        bool reachedThermalLimit = false;
        try
        {
            onProgress(0, startIntensity, 0);
            for (int sec = 1; sec <= durationSeconds; sec++)
            {
                ct.ThrowIfCancellationRequested();
                double progress = durationSeconds <= 1 ? 1.0 : (double)(sec - 1) / (durationSeconds - 1);
                double intensity = startIntensity + (endIntensity - startIntensity) * progress;
                Volatile.Write(ref currentIntensity, intensity);

                await Task.Delay(1000, ct);
                var snap = await ReadSnapshotAsync();
                double maxTemp = snap.Temperatures.Count > 0 ? snap.Temperatures.Max(t => t.TemperatureC) : 0;
                onProgress(sec, intensity, maxTemp);

                if (maxTemp >= 86.0)
                {
                    reachedThermalLimit = true;
                    break;
                }
            }
        }
        finally
        {
            linked.Cancel();
            try { await Task.WhenAll(workers); } catch { }
        }

        return reachedThermalLimit;
    }

    public void Dispose()
    {
        ResetAllFansToAuto();
        lock (_sync)
        {
            if (_nvmlInitialized)
            {
                try { _nvmlShutdown?.Invoke(); } catch { }
                _nvmlInitialized = false;
            }
            if (_nvmlLoaded && _nvmlHandle != IntPtr.Zero)
            {
                try { NativeLibrary.Free(_nvmlHandle); } catch { }
                _nvmlHandle = IntPtr.Zero;
                _nvmlLoaded = false;
            }
        }
    }
}

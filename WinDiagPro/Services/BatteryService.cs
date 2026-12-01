using System.Diagnostics;
using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using System.Xml;
using System.Xml.Linq;
using WinDiagPro.Models;

namespace WinDiagPro.Services;

public sealed class BatteryService
{
    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [DllImport("kernel32.dll")]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    public Task<BatteryReportData> LoadFullReportAsync()
    {
        return Task.Run(() =>
        {
            var data = new BatteryReportData
            {
                Live = GetLiveSnapshot(),
                ReportGeneratedAt = DateTime.Now
            };

            try
            {
                string tempXml = Path.Combine(Path.GetTempPath(), $"WinDiagPro_Bat_{Guid.NewGuid():N}.xml");
                var psi = new ProcessStartInfo
                {
                    FileName = "powercfg",
                    Arguments = $"/batteryreport /xml /output \"{tempXml}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true
                };

                using var proc = Process.Start(psi);
                proc?.WaitForExit(10000);

                if (File.Exists(tempXml))
                {
                    ParseBatteryReportXml(tempXml, data);
                    try { File.Delete(tempXml); } catch { }
                }
            }
            catch (Exception ex)
            {
                data.ErrorMessage = ex.Message;
            }

            return data;
        });
    }

    public Task<string?> ExportHtmlReportAsync()
    {
        return Task.Run<string?>(() =>
        {
            try
            {
                string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "WinDiagPro");
                Directory.CreateDirectory(folder);
                string htmlPath = Path.Combine(folder, $"BatteryReport_{DateTime.Now:yyyyMMdd_HHmmss}.html");

                var psi = new ProcessStartInfo
                {
                    FileName = "powercfg",
                    Arguments = $"/batteryreport /output \"{htmlPath}\"",
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var proc = Process.Start(psi);
                proc?.WaitForExit(10000);

                return File.Exists(htmlPath) ? htmlPath : null;
            }
            catch
            {
                return null;
            }
        });
    }

    public BatterySnapshot GetLiveSnapshot()
    {
        var snap = new BatterySnapshot();

        if (GetSystemPowerStatus(out var sps))
        {
            snap.IsAcOnline = sps.ACLineStatus == 1;
            snap.HasBattery = (sps.BatteryFlag & 128) == 0 && sps.BatteryFlag != 255;
            snap.ChargePercent = sps.BatteryLifePercent <= 100 ? sps.BatteryLifePercent : 0;
            snap.IsCharging = (sps.BatteryFlag & 8) != 0;
            if (sps.BatteryLifeTime > 0 && sps.BatteryLifeTime < 86400 * 5)
            {
                snap.EstimatedRemaining = TimeSpan.FromSeconds(sps.BatteryLifeTime);
            }
        }

        try
        {
            using var s = new ManagementObjectSearcher("SELECT Name, EstimatedChargeRemaining, BatteryStatus, DesignVoltage, EstimatedRunTime FROM Win32_Battery");
            foreach (ManagementObject obj in s.Get())
            {
                snap.HasBattery = true;
                snap.Name = obj["Name"]?.ToString()?.Trim() ?? snap.Name;
                if (int.TryParse(obj["EstimatedChargeRemaining"]?.ToString(), out var pct))
                    snap.ChargePercent = Math.Clamp(pct, 0, 100);
                if (double.TryParse(obj["DesignVoltage"]?.ToString(), out var dv) && dv > 0 && snap.VoltageVolts <= 0)
                    snap.VoltageVolts = dv / 1000.0;
                break;
            }
        }
        catch { }

        try
        {
            var scope = new ManagementScope(@"\\.\root\WMI");
            scope.Connect();

            using (var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT RemainingCapacity, Voltage, ChargeRate, DischargeRate, Charging, Discharging, PowerOnline FROM BatteryStatus")))
            {
                foreach (ManagementObject obj in q.Get())
                {
                    snap.HasBattery = true;
                    if (double.TryParse(obj["RemainingCapacity"]?.ToString(), out var rem) && rem > 0)
                        snap.RemainingCapacityMwh = rem;
                    if (double.TryParse(obj["Voltage"]?.ToString(), out var volt) && volt > 0)
                        snap.VoltageVolts = volt / 1000.0;

                    bool chg = obj["Charging"] is bool b1 && b1;
                    bool dis = obj["Discharging"] is bool b2 && b2;
                    bool ac = obj["PowerOnline"] is bool b3 && b3;
                    snap.IsCharging = chg;
                    snap.IsDischarging = dis;
                    snap.IsAcOnline = ac;

                    double chargeRate = double.TryParse(obj["ChargeRate"]?.ToString(), out var cr) ? cr : 0;
                    double dischargeRate = double.TryParse(obj["DischargeRate"]?.ToString(), out var dr) ? dr : 0;

                    if (chg && chargeRate > 0 && chargeRate < 500000)
                        snap.PowerRateWatts = chargeRate / 1000.0;
                    else if (dis && dischargeRate > 0 && dischargeRate < 500000)
                        snap.PowerRateWatts = -(dischargeRate / 1000.0);
                    break;
                }
            }

            using (var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT FullChargedCapacity FROM BatteryFullChargedCapacity")))
            {
                foreach (ManagementObject obj in q.Get())
                {
                    if (double.TryParse(obj["FullChargedCapacity"]?.ToString(), out var full) && full > 0)
                        snap.FullChargeCapacityMwh = full;
                    break;
                }
            }

            using (var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT CycleCount FROM BatteryCycleCount")))
            {
                foreach (ManagementObject obj in q.Get())
                {
                    if (int.TryParse(obj["CycleCount"]?.ToString(), out var cc))
                        snap.CycleCount = cc;
                    break;
                }
            }

            using (var q = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT DeviceName, ManufactureName, SerialNumber, DesignedCapacity FROM BatteryStaticData")))
            {
                foreach (ManagementObject obj in q.Get())
                {
                    if (double.TryParse(obj["DesignedCapacity"]?.ToString(), out var des) && des > 0)
                        snap.DesignCapacityMwh = des;
                    var dn = obj["DeviceName"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(dn)) snap.Name = dn;
                    var mf = obj["ManufactureName"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(mf)) snap.Manufacturer = mf;
                    var sn = obj["SerialNumber"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(sn)) snap.SerialNumber = sn;
                    break;
                }
            }
        }
        catch { }

        return snap;
    }

    private static void ParseBatteryReportXml(string path, BatteryReportData data)
    {
        XNamespace ns = "http://schemas.microsoft.com/battery/2012";
        var doc = XDocument.Load(path);
        var root = doc.Root;
        if (root is null) return;

        // Batteries info
        var batEl = root.Element(ns + "Batteries")?.Element(ns + "Battery");
        if (batEl is not null)
        {
            data.Live.HasBattery = true;
            var id = batEl.Element(ns + "Id")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(id)) data.Live.Name = id;

            var mfg = batEl.Element(ns + "Manufacturer")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(mfg)) data.Live.Manufacturer = mfg;

            var sn = batEl.Element(ns + "SerialNumber")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(sn)) data.Live.SerialNumber = sn;

            var chem = batEl.Element(ns + "Chemistry")?.Value?.Trim();
            if (!string.IsNullOrWhiteSpace(chem)) data.Live.Chemistry = chem;

            if (double.TryParse(batEl.Element(ns + "DesignCapacity")?.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var dc) && dc > 0)
                data.Live.DesignCapacityMwh = dc;

            if (double.TryParse(batEl.Element(ns + "FullChargeCapacity")?.Value, NumberStyles.Any, CultureInfo.InvariantCulture, out var fcc) && fcc > 0)
                data.Live.FullChargeCapacityMwh = fcc;

            if (int.TryParse(batEl.Element(ns + "CycleCount")?.Value, out var cc) && cc >= 0)
                data.Live.CycleCount = cc;
        }

        // Runtime Estimates
        var estEl = root.Element(ns + "RuntimeEstimates");
        if (estEl is not null)
        {
            var fullEl = estEl.Element(ns + "FullChargeCapacity");
            if (fullEl is not null)
            {
                data.Estimates.FullChargeActive = ParseIsoDuration(fullEl.Element(ns + "ActiveRuntime")?.Value);
                data.Estimates.FullChargeStandby = ParseIsoDuration(fullEl.Element(ns + "ConnectedStandbyRuntime")?.Value);
            }

            var desEl = estEl.Element(ns + "DesignCapacity");
            if (desEl is not null)
            {
                data.Estimates.DesignActive = ParseIsoDuration(desEl.Element(ns + "ActiveRuntime")?.Value);
                data.Estimates.DesignStandby = ParseIsoDuration(desEl.Element(ns + "ConnectedStandbyRuntime")?.Value);
            }
        }

        // Recent Usage
        var recent = root.Element(ns + "RecentUsage")?.Elements(ns + "UsageEntry");
        if (recent is not null)
        {
            foreach (var u in recent)
            {
                var tsStr = u.Attribute("LocalTimestamp")?.Value ?? u.Attribute("Timestamp")?.Value;
                if (!DateTime.TryParse(tsStr, CultureInfo.InvariantCulture, DateTimeStyles.None, out var ts)) continue;

                double chgCap = ParseDouble(u.Attribute("ChargeCapacity")?.Value);
                double fullCap = ParseDouble(u.Attribute("FullChargeCapacity")?.Value);
                if (fullCap <= 0) fullCap = data.Live.FullChargeCapacityMwh;

                data.RecentUsage.Add(new BatteryUsageEntry
                {
                    Timestamp = ts,
                    EntryType = u.Attribute("EntryType")?.Value ?? "Active",
                    IsAc = u.Attribute("Ac")?.Value == "1",
                    ChargeCapacityMwh = chgCap,
                    FullChargeCapacityMwh = fullCap
                });
            }
        }

        // Capacity History
        var hist = root.Element(ns + "History")?.Elements(ns + "HistoryEntry");
        if (hist is not null)
        {
            foreach (var h in hist)
            {
                var dtStr = h.Attribute("LocalStartDate")?.Value ?? h.Attribute("StartDate")?.Value;
                if (!DateTime.TryParse(dtStr, CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt)) continue;

                double desCap = ParseDouble(h.Attribute("DesignCapacity")?.Value);
                double fullCap = ParseDouble(h.Attribute("FullChargeCapacity")?.Value);
                if (desCap <= 0 && fullCap <= 0) continue;

                data.CapacityHistory.Add(new BatteryCapacityHistoryEntry
                {
                    Date = dt,
                    DesignCapacityMwh = desCap > 0 ? desCap : data.Live.DesignCapacityMwh,
                    FullChargeCapacityMwh = fullCap > 0 ? fullCap : data.Live.FullChargeCapacityMwh,
                    CycleCount = int.TryParse(h.Attribute("CycleCount")?.Value, out var c) ? c : 0,
                    ActiveAcTime = ParseIsoDuration(h.Attribute("ActiveAcTime")?.Value),
                    ActiveDcTime = ParseIsoDuration(h.Attribute("ActiveDcTime")?.Value),
                    StandbyAcTime = ParseIsoDuration(h.Attribute("CsAcTime")?.Value),
                    StandbyDcTime = ParseIsoDuration(h.Attribute("CsDcTime")?.Value)
                });
            }
        }
    }

    private static double ParseDouble(string? s) =>
        double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out var v) ? v : 0;

    private static TimeSpan ParseIsoDuration(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return TimeSpan.Zero;
        try { return XmlConvert.ToTimeSpan(s); }
        catch { return TimeSpan.Zero; }
    }
}

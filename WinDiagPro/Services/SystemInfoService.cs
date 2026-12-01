using System.Management;
using WinDiagPro.Models;

namespace WinDiagPro.Services;

public static class SystemInfoService
{
    public static Task<SystemOverviewInfo> GetOverviewAsync()
    {
        return Task.Run(() =>
        {
            var info = new SystemOverviewInfo
            {
                DeviceName = Environment.MachineName,
                IsAdministrator = ElevationHelper.IsAdministrator(),
                OsVersion = $"Windows {Environment.OSVersion.Version.Major} (Build {Environment.OSVersion.Version.Build})"
            };

            try
            {
                using var cs = new ManagementObjectSearcher("SELECT Manufacturer, Model, TotalPhysicalMemory FROM Win32_ComputerSystem");
                foreach (ManagementObject obj in cs.Get())
                {
                    info.Manufacturer = obj["Manufacturer"]?.ToString()?.Trim() ?? "Windows PC";
                    info.Model = obj["Model"]?.ToString()?.Trim() ?? "-";
                    if (ulong.TryParse(obj["TotalPhysicalMemory"]?.ToString(), out var ramBytes) && ramBytes > 0)
                    {
                        double gb = ramBytes / (1024.0 * 1024.0 * 1024.0);
                        info.RamSummary = $"{Math.Round(gb, 1):0.#} GB RAM";
                    }
                    break;
                }
            }
            catch { }

            try
            {
                using var cpu = new ManagementObjectSearcher("SELECT Name FROM Win32_Processor");
                foreach (ManagementObject obj in cpu.Get())
                {
                    info.CpuName = obj["Name"]?.ToString()?.Trim() ?? "-";
                    break;
                }
            }
            catch { }

            try
            {
                using var gpu = new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController");
                var gpus = new List<string>();
                foreach (ManagementObject obj in gpu.Get())
                {
                    var name = obj["Name"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(name)) gpus.Add(name);
                }
                if (gpus.Count > 0) info.GpuName = string.Join(" • ", gpus.Take(2));
            }
            catch { }

            try
            {
                using var os = new ManagementObjectSearcher("SELECT Caption, BuildNumber FROM Win32_OperatingSystem");
                foreach (ManagementObject obj in os.Get())
                {
                    var cap = obj["Caption"]?.ToString()?.Trim();
                    var build = obj["BuildNumber"]?.ToString()?.Trim();
                    if (!string.IsNullOrWhiteSpace(cap))
                    {
                        info.OsVersion = string.IsNullOrWhiteSpace(build) ? cap : $"{cap} (Build {build})";
                    }
                    break;
                }
            }
            catch { }

            return info;
        });
    }
}

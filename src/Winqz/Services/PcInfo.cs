using Microsoft.Win32;

namespace Winqz.Services;

/// <summary>This PC's hardware, read once from the registry and memory APIs.</summary>
public sealed class PcInfo
{
    public int Cores { get; } = Environment.ProcessorCount;
    public double RamGb { get; }
    public string CpuName { get; }
    public string GpuName { get; }

    public PcInfo()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        RamGb = Native.GlobalMemoryStatusEx(ref m) ? m.ullTotalPhys / 1024d / 1024 / 1024 : 8;
        CpuName = ReadString(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0", "ProcessorNameString") ?? "Unknown CPU";
        GpuName = FindGpu() ?? "Unknown GPU";
    }

    public string Summary => $"{Cores} threads · {RamGb:0.#} GB RAM · {CpuName} · {GpuName}";

    /// <summary>
    /// Rough number of Roblox windows this PC can hold with a given per-window cost.
    /// Keeps ~4 GB of RAM and 2 threads free for Windows and everything else.
    /// </summary>
    public int Room(double gbPerWindow, double threadsPerWindow)
    {
        var byRam = (RamGb - 4) / gbPerWindow;
        var byCpu = (Cores - 2) / threadsPerWindow;
        return Math.Max(1, (int)Math.Floor(Math.Min(byRam, byCpu)));
    }

    private static string? ReadString(string key, string value)
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(key);
            return (k?.GetValue(value) as string)?.Trim();
        }
        catch { return null; }
    }

    private static string? FindGpu()
    {
        try
        {
            using var cls = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}");
            if (cls == null) return null;
            string? fallback = null;
            foreach (var sub in cls.GetSubKeyNames().Where(n => n.All(char.IsDigit)))
            {
                using var k = cls.OpenSubKey(sub);
                var name = (k?.GetValue("DriverDesc") as string)?.Trim();
                if (string.IsNullOrEmpty(name)) continue;
                // Prefer a dedicated card over integrated / virtual adapters.
                if (name.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || name.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || name.Contains("Arc", StringComparison.OrdinalIgnoreCase))
                    return name;
                if (!name.Contains("Basic", StringComparison.OrdinalIgnoreCase) && !name.Contains("Virtual", StringComparison.OrdinalIgnoreCase))
                    fallback ??= name;
            }
            return fallback;
        }
        catch { return null; }
    }
}

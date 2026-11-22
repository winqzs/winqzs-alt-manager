using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;

namespace Winqz.Services;

/// <summary>Whole-PC usage, sampled once a second on a background thread.</summary>
public sealed partial class SystemMonitor : ObservableObject, IDisposable
{
    [ObservableProperty] private double _cpuPercent;
    [ObservableProperty] private double _ramUsedGb;
    [ObservableProperty] private double _ramTotalGb;
    [ObservableProperty] private double _ramPercent;
    [ObservableProperty] private double _gpuPercent;
    [ObservableProperty] private bool _gpuAvailable = true;
    [ObservableProperty] private double _netDownMBps;
    [ObservableProperty] private double _netUpMBps;

    private readonly CancellationTokenSource _cts = new();
    private long _lastIdle, _lastKernel, _lastUser;
    private long _lastRx, _lastTx;
    private DateTime _lastNetSample;
    private List<PerformanceCounter> _gpuCounters = new();
    private DateTime _gpuRefreshedAt = DateTime.MinValue;

    public void Start() => Task.Run(() => LoopAsync(_cts.Token));

    private async Task LoopAsync(CancellationToken ct)
    {
        SampleCpu(); // prime
        SampleNet();
        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(1000, ct).ConfigureAwait(false);
            var cpu = SampleCpu();
            var (used, total) = SampleRam();
            var (down, up) = SampleNet();
            var gpu = SampleGpu();

            Application.Current?.Dispatcher.BeginInvoke(() =>
            {
                CpuPercent = cpu;
                RamUsedGb = used;
                RamTotalGb = total;
                RamPercent = total > 0 ? used / total * 100 : 0;
                NetDownMBps = down;
                NetUpMBps = up;
                if (gpu is { } g) GpuPercent = g; else GpuAvailable = false;
            });
        }
    }

    private double SampleCpu()
    {
        if (!Native.GetSystemTimes(out var idle, out var kernel, out var user)) return 0;
        var dIdle = idle - _lastIdle;
        var dTotal = (kernel - _lastKernel) + (user - _lastUser);
        (_lastIdle, _lastKernel, _lastUser) = (idle, kernel, user);
        return dTotal <= 0 ? 0 : Math.Clamp((1 - (double)dIdle / dTotal) * 100, 0, 100);
    }

    private static (double usedGb, double totalGb) SampleRam()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        if (!Native.GlobalMemoryStatusEx(ref m)) return (0, 0);
        const double gb = 1024d * 1024 * 1024;
        return ((m.ullTotalPhys - m.ullAvailPhys) / gb, m.ullTotalPhys / gb);
    }

    private (double down, double up) SampleNet()
    {
        long rx = 0, tx = 0;
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var s = nic.GetIPStatistics();
                rx += s.BytesReceived;
                tx += s.BytesSent;
            }
        }
        catch { return (0, 0); }

        var now = DateTime.UtcNow;
        var secs = (now - _lastNetSample).TotalSeconds;
        var result = secs > 0 && _lastNetSample != default
            ? (Math.Max(0, rx - _lastRx) / secs / 1_048_576, Math.Max(0, tx - _lastTx) / secs / 1_048_576)
            : (0, 0);
        (_lastRx, _lastTx, _lastNetSample) = (rx, tx, now);
        return result;
    }

    /// <summary>Sum of 3D engine utilisation across processes (what Task Manager shows as GPU).</summary>
    private double? SampleGpu()
    {
        try
        {
            if ((DateTime.UtcNow - _gpuRefreshedAt).TotalSeconds > 10)
            {
                foreach (var c in _gpuCounters) c.Dispose();
                var cat = new PerformanceCounterCategory("GPU Engine");
                _gpuCounters = cat.GetInstanceNames()
                    .Where(n => n.EndsWith("engtype_3D", StringComparison.OrdinalIgnoreCase))
                    .Select(n => new PerformanceCounter("GPU Engine", "Utilization Percentage", n, readOnly: true))
                    .ToList();
                foreach (var c in _gpuCounters) c.NextValue(); // first read is always 0
                _gpuRefreshedAt = DateTime.UtcNow;
                return GpuPercent;
            }

            double sum = 0;
            foreach (var c in _gpuCounters)
            {
                try { sum += c.NextValue(); } catch { /* process exited */ }
            }
            return Math.Clamp(sum, 0, 100);
        }
        catch
        {
            return null;
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        foreach (var c in _gpuCounters) c.Dispose();
    }
}

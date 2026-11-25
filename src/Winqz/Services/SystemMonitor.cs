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

    // Sparkline shapes in a 100 x 30 box (line, and the same line closed to the bottom for a filled area).
    [ObservableProperty] private System.Windows.Media.PointCollection _cpuLine = new();
    [ObservableProperty] private System.Windows.Media.PointCollection _cpuArea = new();
    [ObservableProperty] private System.Windows.Media.PointCollection _gpuLine = new();
    [ObservableProperty] private System.Windows.Media.PointCollection _gpuArea = new();
    [ObservableProperty] private System.Windows.Media.PointCollection _netLine = new();
    [ObservableProperty] private System.Windows.Media.PointCollection _netArea = new();
    [ObservableProperty] private System.Windows.Media.PointCollection _ramLine = new();
    [ObservableProperty] private System.Windows.Media.PointCollection _ramArea = new();

    private const int HistoryLength = 60;
    private readonly Queue<double> _cpuHist = new(), _gpuHist = new(), _netHist = new(), _ramHist = new();

    private static void Push(Queue<double> q, double v)
    {
        // Start with a flat line at the first reading so graphs look complete straight away.
        if (q.Count == 0)
            for (var i = 0; i < HistoryLength - 1; i++) q.Enqueue(v);
        q.Enqueue(v);
        while (q.Count > HistoryLength) q.Dequeue();
    }

    private static (System.Windows.Media.PointCollection Line, System.Windows.Media.PointCollection Area) Shape(Queue<double> q, double max)
    {
        var line = new System.Windows.Media.PointCollection();
        var values = q.ToArray();
        var offset = HistoryLength - values.Length;
        for (var i = 0; i < values.Length; i++)
        {
            var x = (offset + i) * 100.0 / (HistoryLength - 1);
            var y = 30 - Math.Clamp(values[i] / max, 0, 1) * 28 - 1;
            line.Add(new System.Windows.Point(x, y));
        }
        var area = new System.Windows.Media.PointCollection(line);
        if (line.Count > 0)
        {
            area.Add(new System.Windows.Point(100, 30));
            area.Add(new System.Windows.Point(line[0].X, 30));
        }
        line.Freeze();
        area.Freeze();
        return (line, area);
    }

    private void UpdateSparklines()
    {
        (CpuLine, CpuArea) = Shape(_cpuHist, 100);
        (GpuLine, GpuArea) = Shape(_gpuHist, 100);
        (RamLine, RamArea) = Shape(_ramHist, 100);
        var netMax = Math.Max(1, _netHist.DefaultIfEmpty(0).Max() * 1.15);
        (NetLine, NetArea) = Shape(_netHist, netMax);
    }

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

                Push(_cpuHist, cpu);
                Push(_gpuHist, GpuPercent);
                Push(_ramHist, RamPercent);
                Push(_netHist, down);
                UpdateSparklines();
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

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Windows.Media;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Winqz.Models;
using Winqz.ViewModels;

namespace Winqz.Services;

/// <summary>One running Roblox window.</summary>
public sealed partial class RobloxInstance : ObservableObject
{
    public RobloxInstance(Process process, AccountItem? account, PlaceTarget? target, int rejoinAttempts)
    {
        Process = process;
        Pid = process.Id;
        Account = account;
        Target = target;
        RejoinAttempts = rejoinAttempts;
        _placeName = target?.Label ?? "Unknown game";
        try { _ = process.Handle; } catch { /* lets us read the exit code later when possible */ }
    }

    public Process Process { get; }
    public int Pid { get; }
    public AccountItem? Account { get; }
    public PlaceTarget? Target { get; }
    public int RejoinAttempts { get; }
    public DateTime StartedAt { get; } = DateTime.Now;
    public bool ClosedByUser { get; set; }
    public bool RestartedForRam { get; set; }
    public bool WindowPrepared { get; set; }

    public string Name => Account?.Username ?? $"Roblox · pid {Pid}";
    public bool IsManaged => Account != null;

    [ObservableProperty] private IntPtr _hwnd;
    [ObservableProperty] private string _placeName;
    [ObservableProperty] private string _uptime = "0m";
    [ObservableProperty] private string _cpuText = "0%";
    [ObservableProperty] private string _ramText = "0 MB";
    [ObservableProperty] private ImageSource? _preview;

    public double RamMb { get; private set; }

    private TimeSpan _lastCpuTime;
    private DateTime _lastSampleAt;

    public void Sample()
    {
        try
        {
            Process.Refresh();
            var now = DateTime.UtcNow;
            var cpu = Process.TotalProcessorTime;
            if (_lastSampleAt != default)
            {
                var pct = (cpu - _lastCpuTime).TotalMilliseconds / (now - _lastSampleAt).TotalMilliseconds / Environment.ProcessorCount * 100;
                CpuText = $"{Math.Clamp(pct, 0, 100):0}%";
            }
            (_lastCpuTime, _lastSampleAt) = (cpu, now);
            RamMb = Process.WorkingSet64 / 1_048_576d;
            RamText = $"{RamMb:0} MB";
            if (Hwnd == IntPtr.Zero && Process.MainWindowHandle != IntPtr.Zero) Hwnd = Process.MainWindowHandle;
        }
        catch { /* exiting */ }

        var up = DateTime.Now - StartedAt;
        Uptime = up.TotalHours >= 1 ? $"{(int)up.TotalHours}h {up.Minutes:00}m" : $"{Math.Max(0, (int)up.TotalMinutes)}m";
    }
}

/// <summary>An instance that has closed, shown under "Recently closed".</summary>
public sealed partial class ClosedSession : ObservableObject
{
    public required string Name { get; init; }
    public required string Reason { get; init; }
    public bool IsProblem { get; init; }
    public AccountItem? Account { get; init; }
    public PlaceTarget? Target { get; init; }
    public DateTime ClosedAt { get; } = DateTime.Now;

    [ObservableProperty] private string _ago = "now";
    public bool CanRelaunch => Account != null && Target != null;

    public void Refresh() => Ago = AccountItem.Ago(ClosedAt);
}

/// <summary>Finds the Roblox windows we launch, keeps their stats fresh and notices when they close.</summary>
public sealed class InstanceTracker
{
    private sealed record Pending(AccountItem Account, PlaceTarget Target, HashSet<int> KnownPids, DateTime Since, int RejoinAttempts);

    private readonly AppState _app;
    private readonly List<Pending> _pending = new();
    private readonly DispatcherTimer _timer;
    private int _tick;

    public ObservableCollection<RobloxInstance> Running { get; } = new();
    public ObservableCollection<ClosedSession> Recent { get; } = new();

    public event Action<RobloxInstance, ClosedSession>? Closed;
    public event Action? Changed;

    public int PendingCount => _pending.Count;
    public bool IsPending(AccountItem a) => _pending.Any(p => p.Account == a);

    public InstanceTracker(AppState app)
    {
        _app = app;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _timer.Tick += (_, _) => Tick();
    }

    public void Start()
    {
        Tick();
        _timer.Start();
    }

    public static HashSet<int> CurrentRobloxPids()
    {
        var procs = Process.GetProcessesByName("RobloxPlayerBeta");
        var ids = procs.Select(p => p.Id).ToHashSet();
        foreach (var p in procs) p.Dispose();
        return ids;
    }

    public void ExpectLaunch(AccountItem account, PlaceTarget target, HashSet<int> knownPids, int rejoinAttempts)
    {
        _pending.Add(new Pending(account, target, knownPids, DateTime.Now, rejoinAttempts));
        Changed?.Invoke();
    }

    public void Close(RobloxInstance instance)
    {
        instance.ClosedByUser = true;
        try { instance.Process.Kill(); } catch { /* already gone */ }
    }

    public void CloseAll()
    {
        foreach (var i in Running.ToList()) Close(i);
    }

    private void Tick()
    {
        _tick++;
        var procs = Process.GetProcessesByName("RobloxPlayerBeta");
        var tracked = Running.Select(r => r.Pid).ToHashSet();
        var changed = false;

        // 1. Match newly opened Roblox processes to the launches we are waiting on (oldest first).
        foreach (var pending in _pending.ToList())
        {
            // Prefer a new process that already has a window; Roblox can also start windowless helpers.
            var fresh = procs.Where(p => !pending.KnownPids.Contains(p.Id) && !tracked.Contains(p.Id)).ToList();
            var proc = fresh.FirstOrDefault(HasWindow)
                       ?? ((DateTime.Now - pending.Since).TotalSeconds > 25 ? fresh.FirstOrDefault() : null);
            if (proc != null)
            {
                _pending.Remove(pending);
                Running.Add(new RobloxInstance(proc, pending.Account, pending.Target, pending.RejoinAttempts));
                tracked.Add(proc.Id);
                _app.Log($"{pending.Account.Username} opened");
                changed = true;
            }
            else if ((DateTime.Now - pending.Since).TotalSeconds > 90)
            {
                _pending.Remove(pending);
                _app.Log($"{pending.Account.Username}: Roblox did not open within 90 s", problem: true);
                changed = true;
            }
        }

        // 2. Roblox windows opened outside the app still count toward usage
        //    (only real windows — Roblox also runs windowless background processes).
        if (_pending.Count == 0)
        {
            foreach (var p in procs.Where(p => !tracked.Contains(p.Id) && HasWindow(p)))
            {
                Running.Add(new RobloxInstance(p, null, null, 0));
                tracked.Add(p.Id);
                changed = true;
            }
        }

        // Dispose the process objects we fetched but did not hand to an instance.
        foreach (var p in procs.Where(p => !Running.Any(r => ReferenceEquals(r.Process, p)))) p.Dispose();

        // 3. Update stats and handle exits.
        foreach (var inst in Running.ToList())
        {
            bool exited;
            try { exited = inst.Process.HasExited; } catch { exited = true; }

            if (exited)
            {
                Running.Remove(inst);
                var session = BuildClosedSession(inst);
                Recent.Insert(0, session);
                while (Recent.Count > 30) Recent.RemoveAt(Recent.Count - 1);
                _app.Log($"{inst.Name}: {session.Reason.ToLowerInvariant()}", session.IsProblem);
                inst.Process.Dispose();
                Closed?.Invoke(inst, session);
                changed = true;
                continue;
            }

            inst.Sample();
            if (!inst.WindowPrepared && inst.Hwnd != IntPtr.Zero) PrepareWindow(inst);

            var s = _app.Settings;
            if (s.RestartOnHighRam && inst.IsManaged && inst.RamMb > s.RamLimitGb * 1024)
            {
                _app.Log($"{inst.Name} went over {s.RamLimitGb:0.#} GB RAM — restarting");
                inst.RestartedForRam = true;
                try { inst.Process.Kill(); } catch { }
            }
        }

        if (_tick % 15 == 0)
            foreach (var r in Recent) r.Refresh();

        if (changed) Changed?.Invoke();
    }

    private static bool HasWindow(Process p)
    {
        try { return p.MainWindowHandle != IntPtr.Zero; } catch { return false; }
    }

    private void PrepareWindow(RobloxInstance inst)
    {
        inst.WindowPrepared = true;
        if (!inst.IsManaged) return;
        var s = _app.Settings;
        try
        {
            if (s.LowerPriority) inst.Process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch { }
        if (s.RenameWindows) Native.SetWindowText(inst.Hwnd, $"Roblox · {inst.Name}");
        if (s.HideWindows) WindowCapture.HideOffscreen(inst.Hwnd);
    }

    private static ClosedSession BuildClosedSession(RobloxInstance inst)
    {
        int? code = null;
        try { code = inst.Process.ExitCode; } catch { }

        var (reason, problem) = inst switch
        {
            { ClosedByUser: true } => ("Closed by you", false),
            { RestartedForRam: true } => ("Restarted (RAM limit)", true),
            _ when code is not null and not 0 => ($"Closed unexpectedly (code {code})", true),
            _ => ("Closed", false),
        };

        return new ClosedSession { Name = inst.Name, Reason = reason, IsProblem = problem, Account = inst.Account, Target = inst.Target };
    }
}

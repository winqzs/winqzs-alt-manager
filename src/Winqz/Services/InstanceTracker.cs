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
        _placeName = target?.Label ?? "Finding game…";
        try { _ = process.Handle; } catch { /* lets us read the exit code later when possible */ }
        try { ProcessStart = process.StartTime; } catch { ProcessStart = DateTime.Now; }
        StartedAt = ProcessStart;
    }

    public Process Process { get; }
    public int Pid { get; }
    public PlaceTarget? Target { get; set; }
    public int RejoinAttempts { get; }
    public DateTime StartedAt { get; }
    public DateTime ProcessStart { get; }
    public bool ClosedByUser { get; set; }
    public bool RestartedForRam { get; set; }
    public bool DisconnectHandled { get; set; }

    /// <summary>A disconnect seen in the log, acted on only if the client has not rejoined shortly after.</summary>
    public (string Reason, DateTime At)? PendingDisconnect { get; set; }
    public bool WindowPrepared { get; set; }

    /// <summary>Roblox processes that already existed when this window was launched (to re-wait if we claimed the wrong one).</summary>
    public HashSet<int>? LaunchKnownPids { get; set; }

    // Filled in from Roblox's own log file.
    public string? LogPath { get; set; }
    public long LogOffset;
    public long? UserId { get; set; }
    public long? PlaceId { get; set; }
    [ObservableProperty] private string? _jobId;
    [ObservableProperty] private string? _detectedName;
    [ObservableProperty] private string? _disconnectReason;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Name), nameof(IsManaged))]
    private AccountItem? _account;

    [ObservableProperty] private string? _detectedAvatarUrl;

    partial void OnDetectedNameChanged(string? value) => OnPropertyChanged(nameof(Name));
    partial void OnDetectedAvatarUrlChanged(string? value) => OnPropertyChanged(nameof(AvatarUrl));
    partial void OnAccountChanged(AccountItem? value)
    {
        WindowPrepared = false; // the window options apply once we know whose window it is
        OnPropertyChanged(nameof(AvatarUrl));
    }

    /// <summary>Saved account's avatar, or the avatar of whoever the log says is signed in.</summary>
    public string? AvatarUrl => Account?.AvatarUrl ?? DetectedAvatarUrl;

    public string Name => Account?.Username ?? DetectedName ?? $"Roblox · pid {Pid}";
    public bool IsManaged => Account != null;
    public bool IsDisconnected => DisconnectReason != null;
    partial void OnDisconnectReasonChanged(string? value) => OnPropertyChanged(nameof(IsDisconnected));

    [ObservableProperty] private IntPtr _hwnd;
    [ObservableProperty] private string _placeName;
    [ObservableProperty] private string _uptime = "0m";
    [ObservableProperty] private string _cpuText = "0%";
    [ObservableProperty] private string _ramText = "0 MB";
    [ObservableProperty] private ImageSource? _preview;

    public double RamMb { get; private set; }
    public double CpuPercent { get; private set; }
    /// <summary>Share of the PC's RAM, so the bar means the same thing as in Task Manager.</summary>
    public double RamPercent => Math.Clamp(RamMb / TotalRamMb * 100, 0, 100);

    private static readonly double TotalRamMb = ReadTotalRamMb();
    private static double ReadTotalRamMb()
    {
        var m = new Native.MEMORYSTATUSEX { dwLength = (uint)System.Runtime.InteropServices.Marshal.SizeOf<Native.MEMORYSTATUSEX>() };
        return Native.GlobalMemoryStatusEx(ref m) && m.ullTotalPhys > 0 ? m.ullTotalPhys / 1_048_576d : 16384;
    }

    public static string FormatMb(double mb) => mb >= 1024 ? $"{mb / 1024:0.0} GB" : $"{mb:0} MB";

    [ObservableProperty] private bool _isLowPriority;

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
                CpuPercent = Math.Clamp(pct, 0, 100);
                CpuText = $"{CpuPercent:0.#}%";
                OnPropertyChanged(nameof(CpuPercent));
            }
            (_lastCpuTime, _lastSampleAt) = (cpu, now);
            RamMb = (Native.PrivateWorkingSet(Pid) ?? Process.WorkingSet64) / 1_048_576d;
            RamText = FormatMb(RamMb);
            OnPropertyChanged(nameof(RamMb));
            OnPropertyChanged(nameof(RamPercent));
            // Roblox can replace its start-up window; follow it and apply the window options again.
            if ((Hwnd == IntPtr.Zero || !Native.IsWindow(Hwnd)) && Process.MainWindowHandle != IntPtr.Zero)
            {
                Hwnd = Process.MainWindowHandle;
                WindowPrepared = false;
            }
        }
        catch { /* exiting */ }

        var up = DateTime.Now - ProcessStart;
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
    public int? ExitCode { get; init; }
    public string? AvatarUrl { get; init; }
    public DateTime ClosedAt { get; } = DateTime.Now;
    public string ClosedAtText => ClosedAt.ToString("HH:mm:ss");

    [ObservableProperty] private string _ago = "now";
    public bool CanRelaunch => Account != null && Target != null;

    public void Refresh() => Ago = AccountItem.Ago(ClosedAt);
}

/// <summary>Finds the Roblox windows we launch, keeps their stats fresh and notices when they close.</summary>
public sealed class InstanceTracker
{
    private sealed record Pending(AccountItem Account, PlaceTarget Target, HashSet<int> KnownPids, DateTime Since, int RejoinAttempts, int? Pid = null);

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

    public void ExpectLaunch(AccountItem account, PlaceTarget target, HashSet<int> knownPids, int rejoinAttempts, int? pid = null)
    {
        _pending.Add(new Pending(account, target, knownPids, DateTime.Now, rejoinAttempts, pid));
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
            // Started directly: we know exactly which process it is. Only guess if that one is gone.
            var own = pending.Pid is { } id ? fresh.FirstOrDefault(p => p.Id == id) : null;
            var candidates = own != null ? [own] : fresh.Where(p => _pending.All(o => o.Pid != p.Id)).ToList();
            var proc = candidates.FirstOrDefault(HasWindow)
                       ?? ((DateTime.Now - pending.Since).TotalSeconds > 25 ? candidates.FirstOrDefault() : null);
            if (proc != null)
            {
                _pending.Remove(pending);
                Running.Add(new RobloxInstance(proc, pending.Account, pending.Target, pending.RejoinAttempts) { LaunchKnownPids = pending.KnownPids });
                tracked.Add(proc.Id);
                _app.Log($"{pending.Account.Username} opened (pid {proc.Id})");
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

                // A window that vanished seconds after opening, before Roblox even said who is signed in, is usually
                // the launcher handing over to the real game window: keep waiting for that one instead.
                if (inst.IsManaged && !inst.ClosedByUser && inst.UserId == null && inst.LaunchKnownPids != null
                    && (DateTime.Now - inst.ProcessStart).TotalSeconds < 40 && inst.Target != null)
                {
                    _app.Log($"{inst.Name}: first Roblox process handed over, waiting for the game window");
                    _pending.Add(new Pending(inst.Account!, inst.Target, inst.LaunchKnownPids, DateTime.Now, inst.RejoinAttempts));
                    inst.Process.Dispose();
                    changed = true;
                    continue;
                }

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

        if (_tick % 2 == 0) ScanLogs();

        if (changed) Changed?.Invoke();
    }

    /// <summary>Reads each window's Roblox log: who is signed in, which game/server, and lost connections.</summary>
    private void ScanLogs()
    {
        var claimed = Running.Where(r => r.LogPath != null).Select(r => r.LogPath!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var inst in Running.ToList())
        {
            if (inst.LogPath == null)
            {
                inst.LogPath = RobloxLogReader.FindLog(inst.ProcessStart, claimed);
                if (inst.LogPath == null) continue;
                claimed.Add(inst.LogPath);
            }

            var facts = RobloxLogReader.ReadNew(inst.LogPath, ref inst.LogOffset);
            if (facts.JobId != null)
            {
                inst.JobId = facts.JobId;
                inst.PendingDisconnect = null; // joined a server again
                inst.DisconnectReason = null;
            }

            if (facts.PlaceId is { } placeId && inst.PlaceId != placeId)
            {
                inst.PlaceId = placeId;
                _ = NamePlaceAsync(inst, placeId);
            }

            if (facts.UserId is { } userId && inst.UserId != userId)
            {
                inst.UserId = userId;
                var saved = _app.Accounts.FirstOrDefault(a => a.UserId == userId);

                // We guessed which launch this window belongs to; the log says otherwise, so fix it.
                if (inst.Account != null && inst.Account.UserId != userId)
                {
                    FixWrongClaim(inst, userId, saved);
                    continue;
                }

                if (saved != null && inst.Account == null && Running.All(r => r.Account != saved))
                {
                    inst.Account = saved; // a window opened elsewhere (e.g. another alt manager) for a saved account
                    Changed?.Invoke();
                }
                else if (inst.Account == null)
                {
                    _ = NameUserAsync(inst, userId);
                }
            }

            if (facts.DisconnectReason != null && inst.DisconnectReason == null)
                inst.PendingDisconnect ??= (facts.DisconnectReason, DateTime.Now);
            if (inst.PendingDisconnect is { } lost && DateTime.Now - lost.At > TimeSpan.FromSeconds(20))
            {
                inst.PendingDisconnect = null;
                OnDisconnected(inst, lost.Reason);
            }
        }
    }

    private void FixWrongClaim(RobloxInstance inst, long userId, AccountItem? saved)
    {
        var claimedFor = inst.Account!;
        var wasTarget = inst.Target;
        var match = _pending.FirstOrDefault(p => p.Account.UserId == userId);
        if (match != null)
        {
            _pending.Remove(match);
            inst.Account = match.Account;
            inst.Target = match.Target;
        }
        else
        {
            inst.Account = saved != null && Running.All(r => r.Account != saved) ? saved : null;
            inst.Target = null;
            if (inst.Account == null) _ = NameUserAsync(inst, userId);
        }

        _app.Log($"Window pid {inst.Pid} is {inst.Name}, not {claimedFor.Username}. Fixed, still waiting for {claimedFor.Username}'s window.");

        // Two windows swapped: the other one may already be claimedFor's real window.
        var realWindow = Running.FirstOrDefault(r => r != inst && r.Account == null && r.UserId == claimedFor.UserId);
        if (realWindow != null)
        {
            realWindow.Account = claimedFor;
            realWindow.Target ??= wasTarget;
        }
        // Otherwise the launch we thought this was is still on its way.
        else if (wasTarget != null && Running.All(r => r.Account != claimedFor))
            _pending.Add(new Pending(claimedFor, wasTarget, inst.LaunchKnownPids ?? new HashSet<int>(), DateTime.Now, 0));
        inst.LaunchKnownPids = null;
        if (inst.PlaceId is { } pid) _ = NamePlaceAsync(inst, pid);
        _app.RefreshStatuses();
        Changed?.Invoke();
    }

    private async Task NameUserAsync(RobloxInstance inst, long userId)
    {
        var user = await _app.Api.GetUserAsync(userId);
        inst.DetectedName = user?.Name ?? $"User {userId}";
        try
        {
            var heads = await _app.Api.GetHeadshotsAsync([userId]);
            if (heads.TryGetValue(userId, out var url)) inst.DetectedAvatarUrl = url;
        }
        catch { }
    }

    private async Task NamePlaceAsync(RobloxInstance inst, long placeId)
    {
        var name = await _app.Api.GetPlaceNameAsync(placeId);
        inst.PlaceName = name;
        // Lets auto-rejoin and "Play again" work for windows launched outside Winqz (public server of that place).
        inst.Target ??= new PlaceTarget(placeId, null, name);
        if (inst.Account != null) _app.RefreshStatuses();
    }

    private void OnDisconnected(RobloxInstance inst, string reason)
    {
        inst.DisconnectReason = string.IsNullOrWhiteSpace(reason) ? "Lost connection" : reason;
        _app.Log($"{inst.Name} disconnected: {inst.DisconnectReason}", problem: true);
        if (inst.IsManaged && inst.Target != null && _app.Settings.AutoRejoin && !inst.DisconnectHandled)
        {
            // Close the stuck window; the close handler puts the account back in the queue.
            inst.DisconnectHandled = true;
            try { inst.Process.Kill(); } catch { }
        }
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
            if (s.LowerPriority)
            {
                inst.Process.PriorityClass = ProcessPriorityClass.BelowNormal;
                inst.IsLowPriority = true;
            }
        }
        catch { }
        if (s.RenameWindows) Native.SetWindowText(inst.Hwnd, $"Roblox · {inst.Name}");
        if (s.HideWindows) WindowCapture.HideOffscreen(inst.Hwnd);
        else if (s.WindowLayout == "Tiny") WindowCapture.Resize(inst.Hwnd, 560, 340);
        else if (s.WindowLayout == "Fit") ArrangeWindows();
    }

    /// <summary>Tiles every Winqz-launched window across the main screen.</summary>
    public void ArrangeWindows()
    {
        var windows = Running.Where(r => r.IsManaged && r.Hwnd != IntPtr.Zero).Select(r => r.Hwnd).ToList();
        WindowCapture.Tile(windows);
    }

    private static ClosedSession BuildClosedSession(RobloxInstance inst)
    {
        int? code = null;
        try { code = inst.Process.ExitCode; } catch { }

        var (reason, problem) = inst switch
        {
            { ClosedByUser: true } => ("Closed by you", false),
            { RestartedForRam: true } => ("Restarted (RAM limit)", true),
            { DisconnectReason: { } why } => ($"Disconnected: {why}", true),
            _ when code is not null and not 0 => ($"Closed unexpectedly (code {code})", true),
            _ => ("Closed", false),
        };

        return new ClosedSession { Name = inst.Name, Reason = reason, IsProblem = problem, Account = inst.Account, Target = inst.Target, ExitCode = code, AvatarUrl = inst.AvatarUrl };
    }
}

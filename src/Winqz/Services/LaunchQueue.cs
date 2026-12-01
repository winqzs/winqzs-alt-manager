using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Winqz.Models;
using Winqz.ViewModels;

namespace Winqz.Services;

/// <summary>Accounts launched together into one server: the leader joins first, the rest follow into its server.</summary>
public sealed class SameServerGroup
{
    public required AccountItem Leader { get; init; }
}

public sealed class QueuedLaunch
{
    public required AccountItem Account { get; init; }
    public required PlaceTarget Target { get; set; }
    public int RejoinAttempts { get; init; }
    public int? FpsOverride { get; init; }
    public SameServerGroup? Group { get; init; }
    public string Name => Account.Username;
    public string Label => Target.Label;
}

/// <summary>
/// Opens queued accounts one at a time: waits for a free slot and low enough CPU,
/// then waits the configured delay since the previous launch.
/// Runs on the UI thread with async waits, so it can touch observable collections directly.
/// </summary>
public sealed partial class LaunchQueue : ObservableObject
{
    private readonly AppState _app;
    private bool _running;
    private bool _skip;
    private DateTime? _lastLaunch;

    public ObservableCollection<QueuedLaunch> Items { get; } = new();

    [ObservableProperty] private bool _isPaused;
    [ObservableProperty] private QueuedLaunch? _next;
    [ObservableProperty] private string _statusText = "Nothing queued";
    [ObservableProperty] private string _countdownText = "";
    [ObservableProperty] private double _countdownProgress;

    // Progress of the current batch (resets when the queue empties), shown as "1/3" in the top bar.
    [ObservableProperty] private int _batchDone;
    [ObservableProperty] private int _batchTotal;
    [ObservableProperty] private bool _isActive;
    public string BatchText => $"{BatchDone}/{BatchTotal}";
    public string PillText => Next is { } n ? $"{n.Name} · {(CountdownText.Length > 0 ? "in " + CountdownText : StatusShort)}" : "";
    private string StatusShort => IsPaused ? "paused" : StatusText.StartsWith("Opening") ? "opening" : StatusText.StartsWith("Waiting") ? "waiting" : "queued";

    partial void OnBatchDoneChanged(int value) => OnPropertyChanged(nameof(BatchText));
    partial void OnBatchTotalChanged(int value) => OnPropertyChanged(nameof(BatchText));
    partial void OnNextChanged(QueuedLaunch? value) => OnPropertyChanged(nameof(PillText));
    partial void OnCountdownTextChanged(string value) => OnPropertyChanged(nameof(PillText));
    partial void OnStatusTextChanged(string value) => OnPropertyChanged(nameof(PillText));
    partial void OnIsPausedChanged(bool value) => OnPropertyChanged(nameof(PillText));

    public LaunchQueue(AppState app) => _app = app;

    public void Enqueue(AccountItem account, PlaceTarget target, int rejoinAttempts = 0, bool front = false,
        int? fpsOverride = null, SameServerGroup? group = null)
    {
        if (Items.Any(i => i.Account == account)) return;
        var item = new QueuedLaunch { Account = account, Target = target, RejoinAttempts = rejoinAttempts, FpsOverride = fpsOverride, Group = group };
        if (front) Items.Insert(0, item); else Items.Add(item);
        if (!IsActive) { BatchDone = 0; BatchTotal = 0; IsActive = true; }
        BatchTotal++;
        _app.RefreshStatuses();
        _ = RunAsync();
    }

    public void Remove(QueuedLaunch item)
    {
        Items.Remove(item);
        _app.RefreshStatuses();
    }

    public void Clear()
    {
        Items.Clear();
        _app.RefreshStatuses();
    }

    public void SkipWait() => _skip = true;

    private async Task RunAsync()
    {
        if (_running) return;
        _running = true;
        try
        {
            while (Items.Count > 0)
            {
                var item = Items[0];
                Next = item;

                if (!await WaitForRoomAsync(item)) continue;
                if (!await WaitForDelayAsync(item)) continue;
                if (!await WaitForLeaderServerAsync(item)) continue;
                if (!await WaitForPreviousWindowAsync(item)) continue;

                Items.Remove(item);
                StatusText = $"Opening {item.Name}…";
                CountdownText = "";
                CountdownProgress = 0;
                try
                {
                    await _app.LaunchAsync(item);
                    _lastLaunch = DateTime.Now;
                }
                catch (Exception ex)
                {
                    _app.LogError($"{item.Name} couldn't launch: {ex.Message}", ex);
                }
                BatchDone++;
                _app.RefreshStatuses();
            }
        }
        finally
        {
            _running = false;
            Next = null;
            StatusText = "Nothing queued";
            CountdownText = "";
            CountdownProgress = 0;
            _ = HidePillSoonAsync();
        }
    }

    /// <summary>Leave the finished "3/3" visible for a moment before the pill disappears.</summary>
    private async Task HidePillSoonAsync()
    {
        await Task.Delay(4000);
        if (Items.Count == 0 && !_running) IsActive = false;
    }

    /// <summary>
    /// "Same server": followers wait until the leader's window has joined (its server ID shows up in Roblox's log),
    /// then join that exact server. Gives up after 2 minutes and joins any server instead.
    /// </summary>
    private async Task<bool> WaitForLeaderServerAsync(QueuedLaunch item)
    {
        if (item.Group is not { } g || g.Leader == item.Account || item.Target.LinkCode != null) return Items.Contains(item);
        var until = DateTime.Now.AddMinutes(2);
        while (DateTime.Now < until)
        {
            if (!Items.Contains(item)) return false;
            var leaderWindow = _app.Tracker.Running.FirstOrDefault(r => r.Account == g.Leader);
            if (leaderWindow?.JobId is { } job && leaderWindow.PlaceId == item.Target.PlaceId)
            {
                item.Target = item.Target with { JobId = job };
                return true;
            }
            StatusText = $"Waiting for {g.Leader.Username} to join a server";
            CountdownText = "";
            await Task.Delay(1000);
        }
        _app.Log($"{item.Name}: couldn't find {g.Leader.Username}'s server, joining any server", problem: true);
        return Items.Contains(item);
    }

    /// <summary>One window at a time: two starting together can read each other's settings. Gives up after 40 s.</summary>
    private async Task<bool> WaitForPreviousWindowAsync(QueuedLaunch item)
    {
        var until = DateTime.Now.AddSeconds(40);
        while (Items.Contains(item) && (IsPaused || (_app.Tracker.PendingCount > 0 && DateTime.Now < until)))
        {
            StatusText = IsPaused ? "Paused" : "Waiting for the previous window to open";
            CountdownText = "";
            await Task.Delay(500);
        }
        return Items.Contains(item);
    }

    /// <returns>false if the item was removed while waiting.</returns>
    private async Task<bool> WaitForRoomAsync(QueuedLaunch item)
    {
        while (Items.Contains(item))
        {
            var s = _app.Settings;
            var busy = _app.Tracker.Running.Count(r => r.IsManaged) + _app.Tracker.PendingCount;
            if (IsPaused) StatusText = "Paused";
            else if (s.MaxRunning > 0 && busy >= s.MaxRunning) StatusText = $"Waiting for a free slot ({s.MaxRunning} max)";
            else if (s.PauseOnHighCpu && _app.Monitor.CpuPercent > s.CpuPauseThreshold) StatusText = $"Waiting for CPU to drop below {s.CpuPauseThreshold}%";
            else return true;
            CountdownText = "";
            await Task.Delay(500);
        }
        return false;
    }

    private async Task<bool> WaitForDelayAsync(QueuedLaunch item)
    {
        if (_lastLaunch is not { } last) return Items.Contains(item);

        var s = _app.Settings;
        var spread = Math.Min(10, (int)(s.LaunchDelaySeconds / 2)); // short waits must not drop to nothing
        var seconds = s.LaunchDelaySeconds + (s.RandomizeDelay ? Random.Shared.Next(-spread, spread + 1) : 0);
        var total = TimeSpan.FromSeconds(Math.Max(1, seconds));
        var until = last + total;
        _skip = false;

        while (DateTime.Now < until && !_skip)
        {
            if (!Items.Contains(item)) return false;
            if (IsPaused)
            {
                until += TimeSpan.FromMilliseconds(250); // hold the countdown while paused
                StatusText = "Paused";
            }
            else
            {
                StatusText = $"Next: {item.Name}";
            }
            var left = until - DateTime.Now;
            CountdownText = $"{(int)left.TotalMinutes}:{left.Seconds:00}";
            CountdownProgress = Math.Clamp(1 - left.TotalSeconds / total.TotalSeconds, 0, 1) * 100;
            await Task.Delay(250);
        }
        _skip = false;
        return Items.Contains(item);
    }
}

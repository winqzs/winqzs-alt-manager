using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Winqz.Models;
using Winqz.ViewModels;

namespace Winqz.Services;

public sealed class QueuedLaunch
{
    public required AccountItem Account { get; init; }
    public required PlaceTarget Target { get; init; }
    public int RejoinAttempts { get; init; }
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

    public LaunchQueue(AppState app) => _app = app;

    public void Enqueue(AccountItem account, PlaceTarget target, int rejoinAttempts = 0, bool front = false)
    {
        if (Items.Any(i => i.Account == account)) return;
        var item = new QueuedLaunch { Account = account, Target = target, RejoinAttempts = rejoinAttempts };
        if (front) Items.Insert(0, item); else Items.Add(item);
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
                    _app.Log($"{item.Name}: {ex.Message}", problem: true);
                }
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
        }
    }

    /// <returns>false if the item was removed while waiting.</returns>
    private async Task<bool> WaitForRoomAsync(QueuedLaunch item)
    {
        while (Items.Contains(item))
        {
            var s = _app.Settings;
            var busy = _app.Tracker.Running.Count(r => r.IsManaged) + _app.Tracker.PendingCount;
            if (IsPaused) StatusText = "Paused";
            else if (busy >= s.MaxRunning) StatusText = $"Waiting for a free slot ({s.MaxRunning} max)";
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
        var seconds = s.LaunchDelaySeconds + (s.RandomizeDelay ? Random.Shared.Next(-10, 11) : 0);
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

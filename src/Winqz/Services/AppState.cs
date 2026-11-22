using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Winqz.Models;
using Winqz.ViewModels;

namespace Winqz.Services;

public sealed record LogEntry(DateTime Time, string Text, bool IsProblem)
{
    public string TimeText => Time.ToString("HH:mm");
}

/// <summary>The one place that owns accounts, settings and the running services.</summary>
public sealed partial class AppState : ObservableObject, IDisposable
{
    public static AppState Current { get; private set; } = null!;

    public Storage Storage { get; } = new();
    public RobloxApi Api { get; } = new();
    public MultiRoblox Multi { get; } = new();
    public SystemMonitor Monitor { get; } = new();
    public AppSettings Settings { get; }
    public InstanceTracker Tracker { get; }
    public LaunchQueue Queue { get; }

    public ObservableCollection<AccountItem> Accounts { get; } = new();
    public ObservableCollection<LogEntry> Activity { get; } = new();

    [ObservableProperty] private string _multiStatus = "Off";

    private readonly DispatcherTimer _saveSettingsTimer;

    public AppState()
    {
        Current = this;
        Settings = Storage.LoadSettings();
        foreach (var a in Storage.LoadAccounts()) Accounts.Add(new AccountItem(a));
        Tracker = new InstanceTracker(this);
        Queue = new LaunchQueue(this);

        _saveSettingsTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _saveSettingsTimer.Tick += (_, _) => { _saveSettingsTimer.Stop(); Storage.SaveSettings(Settings); };
        Settings.PropertyChanged += OnSettingChanged;

        Tracker.Changed += RefreshStatuses;
        Tracker.Closed += OnInstanceClosed;
    }

    public void Start()
    {
        if (Settings.MultiRoblox) EnableMulti();
        Monitor.Start();
        Tracker.Start();
        _ = RefreshAvatarsAsync();
    }

    public void SaveSettingsNow() => Storage.SaveSettings(Settings);

    private void OnSettingChanged(object? sender, PropertyChangedEventArgs e)
    {
        _saveSettingsTimer.Stop();
        _saveSettingsTimer.Start();
        if (e.PropertyName == nameof(AppSettings.MultiRoblox))
        {
            if (Settings.MultiRoblox) EnableMulti();
            else { Multi.Disable(); MultiStatus = Multi.Status; }
        }
    }

    private void EnableMulti()
    {
        if (!Multi.Enable()) Log("Multi-Roblox: " + Multi.Status, problem: true);
        MultiStatus = Multi.Status;
    }

    public void Log(string text, bool problem = false)
    {
        Activity.Insert(0, new LogEntry(DateTime.Now, text, problem));
        while (Activity.Count > 200) Activity.RemoveAt(Activity.Count - 1);
    }

    // ---------- Accounts ----------

    public void SaveAccounts() => Storage.SaveAccounts(Accounts.Select(a => a.Model));

    /// <returns>An error message, or null when the account was added.</returns>
    public async Task<string?> AddAccountAsync(string cookie)
    {
        cookie = cookie.Trim();
        const string prefix = ".ROBLOSECURITY=";
        if (cookie.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) cookie = cookie[prefix.Length..];
        cookie = cookie.Trim().Trim(';');
        if (cookie.Length < 100) return "That doesn't look like a full .ROBLOSECURITY cookie.";

        RobloxUser? user;
        try { user = await Api.GetAuthenticatedUserAsync(cookie); }
        catch (Exception ex) { return "Couldn't reach Roblox: " + ex.Message; }
        if (user == null) return "Roblox says this login is not valid (it may have expired).";

        var existing = Accounts.FirstOrDefault(a => a.UserId == user.Id);
        if (existing != null)
        {
            existing.Model.ProtectedCookie = Storage.Protect(cookie);
            existing.Model.LoginValid = true;
            existing.Model.LastChecked = DateTimeOffset.Now;
            SaveAccounts();
            RefreshStatuses();
            Log($"Updated login for {user.Name}");
            return null;
        }

        var account = new Account
        {
            UserId = user.Id,
            Username = user.Name,
            DisplayName = user.DisplayName,
            ProtectedCookie = Storage.Protect(cookie),
            LastChecked = DateTimeOffset.Now,
        };
        Accounts.Add(new AccountItem(account));
        SaveAccounts();
        Log($"Added {user.Name}");
        _ = RefreshAvatarsAsync();
        return null;
    }

    public void RemoveAccount(AccountItem account)
    {
        foreach (var q in Queue.Items.Where(q => q.Account == account).ToList()) Queue.Remove(q);
        Accounts.Remove(account);
        SaveAccounts();
        Log($"Removed {account.Username}");
    }

    public async Task CheckLoginAsync(AccountItem account)
    {
        try
        {
            var user = await Api.GetAuthenticatedUserAsync(Storage.Unprotect(account.Model.ProtectedCookie));
            account.Model.LoginValid = user != null;
        }
        catch (Exception ex)
        {
            Log($"{account.Username}: couldn't check login ({ex.Message})", problem: true);
            return;
        }
        account.Model.LastChecked = DateTimeOffset.Now;
        SaveAccounts();
        RefreshStatuses();
    }

    public async Task CheckAllLoginsAsync()
    {
        foreach (var a in Accounts.ToList()) await CheckLoginAsync(a);
        var bad = Accounts.Count(a => !a.Model.LoginValid);
        Log(bad == 0 ? "All logins are valid" : $"{bad} account(s) need a new login", bad > 0);
    }

    private async Task RefreshAvatarsAsync()
    {
        if (Accounts.Count == 0) return;
        try
        {
            var urls = await Api.GetHeadshotsAsync(Accounts.Select(a => a.UserId));
            foreach (var a in Accounts)
                if (urls.TryGetValue(a.UserId, out var url)) a.AvatarUrl = url;
        }
        catch { /* avatars are optional */ }
    }

    /// <summary>Recomputes each account's status from the queue and running windows.</summary>
    public void RefreshStatuses()
    {
        foreach (var a in Accounts)
        {
            var running = Tracker.Running.FirstOrDefault(r => r.Account == a);
            if (running != null) { a.Status = AccountStatus.Playing; a.StatusDetail = "In game · " + running.PlaceName; }
            else if (Tracker.IsPending(a)) { a.Status = AccountStatus.Starting; a.StatusDetail = "Opening Roblox…"; }
            else if (Queue.Items.Any(q => q.Account == a)) { a.Status = AccountStatus.Queued; a.StatusDetail = "In launch queue"; }
            else if (!a.Model.LoginValid) { a.Status = AccountStatus.LoginNeeded; a.StatusDetail = "Login expired"; }
            else { a.Status = AccountStatus.Idle; a.StatusDetail = "Last played " + a.LastLaunchedText; }
        }
    }

    // ---------- Launching ----------

    public async Task<PlaceTarget?> ResolveTargetAsync(string input)
    {
        var parsed = RobloxApi.ParseDestination(input);
        if (parsed is not { } p) return null;
        var name = await Api.GetPlaceNameAsync(p.PlaceId);
        return new PlaceTarget(p.PlaceId, p.LinkCode, p.LinkCode != null ? name + " (private)" : name);
    }

    public async Task LaunchAsync(QueuedLaunch item)
    {
        var account = item.Account;
        string ticket;
        try
        {
            ticket = await Api.GetAuthTicketAsync(Storage.Unprotect(account.Model.ProtectedCookie));
        }
        catch (InvalidOperationException ex) when (ex.Message.StartsWith("Login expired"))
        {
            account.Model.LoginValid = false;
            SaveAccounts();
            throw;
        }

        if (!Multi.IsActive && Tracker.Running.Count > 0)
            Log("Multi-Roblox is off — Roblox may close your other window", problem: true);

        RobloxClientSettings.Apply(Settings.FpsCap, Settings.LowGraphics, m => Log(m, problem: true));

        var known = InstanceTracker.CurrentRobloxPids();
        Process.Start(new ProcessStartInfo(RobloxApi.BuildLaunchUri(ticket, item.Target)) { UseShellExecute = true });
        Tracker.ExpectLaunch(account, item.Target, known, item.RejoinAttempts);

        account.Model.LastLaunched = DateTimeOffset.Now;
        account.RefreshLastLaunched();
        SaveAccounts();
        Log($"Launching {account.Username} → {item.Target.Label}");
    }

    public void Relaunch(ClosedSession session)
    {
        if (session.Account is { } a && session.Target is { } t) Queue.Enqueue(a, t);
    }

    private void OnInstanceClosed(RobloxInstance inst, ClosedSession session)
    {
        if (inst.Account is not { } account || inst.Target is not { } target || inst.ClosedByUser) return;

        if (inst.RestartedForRam)
        {
            Queue.Enqueue(account, target, inst.RejoinAttempts, front: true);
            return;
        }

        if (session.IsProblem && Settings.AutoRejoin)
        {
            if (inst.RejoinAttempts < Settings.MaxRejoinAttempts)
            {
                Log($"Auto-rejoin {account.Username} (try {inst.RejoinAttempts + 1} of {Settings.MaxRejoinAttempts})");
                Queue.Enqueue(account, target, inst.RejoinAttempts + 1, front: true);
            }
            else
            {
                Log($"{account.Username}: gave up rejoining after {Settings.MaxRejoinAttempts} tries", problem: true);
            }
        }
    }

    public void Dispose()
    {
        SaveSettingsNow();
        if (Settings.CloseRobloxOnExit) Tracker.CloseAll();
        Monitor.Dispose();
        Multi.Dispose();
    }
}

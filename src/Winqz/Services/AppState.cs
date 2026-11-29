using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Winqz.Models;
using Winqz.ViewModels;

namespace Winqz.Services;

public sealed record LogEntry(DateTime Time, string Text, LogLevel Level, string? Details = null)
{
    public bool IsProblem => Level != LogLevel.Info;
    public bool IsError => Level == LogLevel.Error;
    public bool HasDetails => !string.IsNullOrEmpty(Details);
    public string TimeText => Time.ToString("HH:mm");
    public string FullTimeText => Time.ToString("HH:mm:ss");
    public string LevelText => Level switch { LogLevel.Error => "ERROR", LogLevel.Warning => "WARN", _ => "INFO" };
}

public enum ToastKind { Info, Success, Problem }

public sealed record Toast(string Title, string Text, ToastKind Kind)
{
    public bool IsProblem => Kind == ToastKind.Problem;
    public bool IsSuccess => Kind == ToastKind.Success;
}

/// <summary>The one place that owns accounts, settings and the running services.</summary>
public sealed partial class AppState : ObservableObject, IDisposable
{
    public static AppState Current { get; private set; } = null!;

    public Storage Storage { get; }
    public Vault Vault { get; }
    public RobloxApi Api { get; } = new();
    public MultiRoblox Multi { get; } = new();
    public SystemMonitor Monitor { get; } = new();
    public AppSettings Settings { get; }
    public InstanceTracker Tracker { get; }
    public LaunchQueue Queue { get; }
    public WindowActions Windows { get; }
    public Updater Updates { get; }

    public ObservableCollection<AccountItem> Accounts { get; } = new();
    public ObservableCollection<LogEntry> Activity { get; } = new();
    public ObservableCollection<Toast> Toasts { get; } = new();

    [ObservableProperty] private string _multiStatus = "Off";
    [ObservableProperty] private bool _isPasswordLocked;

    private readonly DispatcherTimer _saveSettingsTimer;

    public AppState(Storage storage, Vault vault, IEnumerable<Account> accounts)
    {
        Current = this;
        Storage = storage;
        AppLog.Init(storage.Dir);
        AppLog.Write(LogLevel.Info, $"Winqz started (v{typeof(AppState).Assembly.GetName().Version})");
        Vault = vault;
        IsPasswordLocked = vault.IsPasswordProtected;
        Settings = Storage.LoadSettings();
        foreach (var a in accounts) Accounts.Add(new AccountItem(a));
        Tracker = new InstanceTracker(this);
        Queue = new LaunchQueue(this);
        Windows = new WindowActions(this);
        Updates = new Updater(this);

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
        Updates.Start();
        RefreshStatuses();
        _ = RefreshAvatarsAsync();

        var presenceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(60) };
        presenceTimer.Tick += async (_, _) => await RefreshPresenceAsync();
        presenceTimer.Start();
        _ = RefreshPresenceAsync();
    }

    private bool _presenceBusy;

    /// <summary>Asks Roblox where each account is (signed in as that account, so the server ID is visible).</summary>
    public async Task RefreshPresenceAsync()
    {
        if (_presenceBusy) return;
        _presenceBusy = true;
        try
        {
            foreach (var a in Accounts.ToList())
            {
                if (!a.Model.LoginValid) { a.SetPresence(null); continue; }
                try
                {
                    var p = await Api.GetOwnPresenceAsync(Storage.Unprotect(a.Model.ProtectedCookie), a.UserId);
                    a.SetPresence(p);
                }
                catch (Exception ex)
                {
                    AppLog.Write(LogLevel.Warning, $"Presence check failed for {a.Username}", ex);
                }
                await Task.Delay(250);
            }
        }
        finally { _presenceBusy = false; }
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
        if (!Multi.Enable()) Log("Multi-Roblox: " + Multi.Status, problem: true, toast: false);
        MultiStatus = Multi.Status;
    }

    public void Log(string text, bool problem = false, bool toast = true) =>
        Add(new LogEntry(DateTime.Now, text, problem ? LogLevel.Warning : LogLevel.Info), toast && problem);

    /// <summary>An error with full details, shown on the Debug tab and written to the log file.</summary>
    public void LogError(string text, Exception? ex = null, bool toast = true) =>
        Add(new LogEntry(DateTime.Now, text, LogLevel.Error, ex?.ToString()), toast, ex);

    private void Add(LogEntry entry, bool toast, Exception? ex = null)
    {
        AppLog.Write(entry.Level, entry.Text, ex);
        void Insert()
        {
            Activity.Insert(0, entry);
            while (Activity.Count > 500) Activity.RemoveAt(Activity.Count - 1);
            if (toast) Notify(entry.IsError ? "Something went wrong" : "Heads up", entry.Text, ToastKind.Problem);
        }
        var d = System.Windows.Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) Insert(); else d.BeginInvoke(Insert);
    }

    /// <summary>Small message in the bottom-right corner that disappears by itself.</summary>
    public void Notify(string title, string text, ToastKind kind = ToastKind.Info)
    {
        var toast = new Toast(title, text, kind);
        Toasts.Add(toast);
        while (Toasts.Count > 4) Toasts.RemoveAt(0);
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(kind == ToastKind.Problem ? 7 : 4.5) };
        timer.Tick += (_, _) => { timer.Stop(); Toasts.Remove(toast); };
        timer.Start();
    }

    // ---------- Accounts ----------

    public void SaveAccounts()
    {
        try { Vault.Save(Accounts.Select(a => a.Model)); }
        catch (Exception ex) { Log("Couldn't save accounts: " + ex.Message, problem: true); }
    }

    public void SetVaultPassword(string? password)
    {
        Vault.SetPassword(password, Accounts.Select(a => a.Model));
        IsPasswordLocked = Vault.IsPasswordProtected;
        Notify(password == null ? "Password removed" : "Password set",
            password == null ? "Accounts stay encrypted for your Windows user." : "Winqz will ask for it every time it opens.",
            ToastKind.Success);
    }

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
            Notify("Login updated", user.Name, ToastKind.Success);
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
        RefreshStatuses();
        Log($"Added {user.Name}");
        Notify("Account added", $"{user.Name} is ready to play", ToastKind.Success);
        _ = RefreshAvatarsAsync();
        return null;
    }

    /// <summary>Adds accounts from a backup; ones already here get their login and details updated.</summary>
    public (int Added, int Updated) ImportAccounts(IEnumerable<Account> incoming)
    {
        int added = 0, updated = 0;
        foreach (var acc in incoming)
        {
            var existing = Accounts.FirstOrDefault(a => a.UserId == acc.UserId);
            if (existing == null)
            {
                Accounts.Add(new AccountItem(acc));
                added++;
                continue;
            }
            existing.Model.ProtectedCookie = acc.ProtectedCookie;
            existing.Model.LoginValid = true;
            if (string.IsNullOrEmpty(existing.Group)) existing.Group = acc.Group;
            if (string.IsNullOrEmpty(existing.Note)) existing.Note = acc.Note;
            existing.Color ??= acc.Color;
            updated++;
        }
        SaveAccounts();
        RefreshStatuses();
        _ = RefreshAvatarsAsync();
        Log($"Imported backup: {added} added, {updated} updated");
        return (added, updated);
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
        if (bad == 0)
        {
            Log("All logins are valid");
            Notify("All good", "Every login is still valid", ToastKind.Success);
        }
        else
        {
            Log($"{bad} account(s) need a new login", problem: true);
        }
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
            else { a.Status = AccountStatus.Idle; a.StatusDetail = "Ready"; }
        }
    }

    // ---------- Launching ----------

    public async Task<PlaceTarget?> ResolveTargetAsync(string input)
    {
        var parsed = RobloxApi.ParseDestination(input);
        if (parsed is not { } p) return null;
        var nameTask = Api.GetPlaceNameAsync(p.PlaceId);
        var iconTask = Api.GetPlaceIconAsync(p.PlaceId);
        var name = await nameTask;
        var icon = await iconTask;
        return new PlaceTarget(p.PlaceId, p.LinkCode, p.LinkCode != null ? name + " (private)" : name, icon);
    }

    public event Action? PlacesChanged;

    public void RememberRecent(string input, PlaceTarget target, IEnumerable<long> userIds)
    {
        var ids = userIds.ToList();
        var list = Settings.RecentPlaces;
        list.RemoveAll(p => p.Input == input);
        list.Insert(0, new SavedPlace { Name = target.Label, Input = input, IconUrl = target.IconUrl, PlayedWith = ids });
        while (list.Count > 6) list.RemoveAt(list.Count - 1);
        foreach (var fav in Settings.SavedPlaces.Where(p => p.Input == input))
        {
            fav.PlayedWith = ids;
            fav.IconUrl ??= target.IconUrl;
        }
        SaveSettingsNow();
        PlacesChanged?.Invoke();
    }

    public void NotifyPlacesChanged() => PlacesChanged?.Invoke();

    public async Task LaunchAsync(QueuedLaunch item)
    {
        var account = item.Account;

        // Starting a window while Roblox is installing can make the installer close the others.
        for (var i = 0; i < 180 && RobloxInstall.InstallerRunning(); i++)
        {
            if (i == 0) Log("Roblox is installing an update; waiting for it to finish");
            await Task.Delay(1000);
        }
        var player = await RobloxInstall.FindPlayerAsync();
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

        RobloxClientSettings.Apply(item.FpsOverride ?? Settings.FpsCap, Settings.LowGraphics, Settings, m => Log(m, problem: true));
        SaveSettingsNow();

        var known = InstanceTracker.CurrentRobloxPids();
        var uri = RobloxApi.BuildLaunchUri(ticket, item.Target);
        int? pid = null;
        if (player != null)
        {
            var start = new ProcessStartInfo(player) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(player)! };
            start.ArgumentList.Add(uri);
            using var started = Process.Start(start);
            pid = started?.Id;
        }
        else
        {
            Log("Opening Roblox through its link; it may update first");
            using var started = Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
        }
        Tracker.ExpectLaunch(account, item.Target, known, item.RejoinAttempts, pid);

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

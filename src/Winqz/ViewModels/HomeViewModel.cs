using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Models;
using Winqz.Services;

namespace Winqz.ViewModels;

/// <summary>A favourite (or recent) game on Home with the accounts that last played it.</summary>
public sealed record QuickPlayItem(SavedPlace Place, IReadOnlyList<AccountItem> Accounts, bool IsFavourite)
{
    public string Name => Place.Name;
    public string? IconUrl => Place.IconUrl;
    public IEnumerable<AccountItem> Faces => Accounts.Take(5);
    public string WhoText => Accounts.Count switch
    {
        0 => "Pick accounts",
        1 => Accounts[0].Username,
        _ => $"{Accounts[0].Username} +{Accounts.Count - 1}",
    };
    public string ButtonText => Accounts.Count == 0 ? "Choose…" : "Play now";
}

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly Action<string> _navigate;
    public AppState App { get; }
    public ObservableCollection<QuickPlayItem> QuickPlay { get; } = new();

    [ObservableProperty] private string _headline = "Nothing running";
    [ObservableProperty] private string _roomText = "";
    [ObservableProperty] private bool _roomIsTight;
    [ObservableProperty] private string _view = "Tiles";

    public HomeViewModel(AppState app, Action<string> navigate)
    {
        App = app;
        _navigate = navigate;
        app.Tracker.Changed += Update;
        app.Settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(AppSettings.MaxRunning)) Update(); };
        app.PlacesChanged += RefreshQuickPlay;
        app.Accounts.CollectionChanged += (_, _) => RefreshQuickPlay();
        Update();
        RefreshQuickPlay();
    }

    private void Update()
    {
        var managed = App.Tracker.Running.Count(r => r.IsManaged);
        var other = App.Tracker.Running.Count - managed;
        Headline = (managed, other) switch
        {
            (0, 0) => "Nothing running",
            (0, 1) => "1 Roblox window open",
            (0, _) => $"{other} Roblox windows open",
            (1, 0) => "1 account playing",
            (_, 0) => $"{managed} accounts playing",
            _ => $"{managed + other} windows playing",
        };
        var room = App.Settings.MaxRunning > 0 ? App.Settings.MaxRunning - managed : int.MaxValue;
        RoomIsTight = room <= 0;
        RoomText = room > 0 ? $"Room for {room} more" : "At max windows";
    }

    /// <summary>Favourites first; if there are none, the last few games played.</summary>
    public void RefreshQuickPlay()
    {
        QuickPlay.Clear();
        var favourites = App.Settings.SavedPlaces;
        var source = favourites.Count > 0 ? favourites.Select(p => (p, true)) : App.Settings.RecentPlaces.Take(3).Select(p => (p, false));
        foreach (var (place, fav) in source)
        {
            var accounts = place.PlayedWith
                .Select(id => App.Accounts.FirstOrDefault(a => a.UserId == id))
                .Where(a => a != null)
                .Cast<AccountItem>()
                .ToList();
            QuickPlay.Add(new QuickPlayItem(place, accounts, fav));
        }
        _ = FillMissingIconsAsync();
    }

    private bool _fillingIcons;

    /// <summary>Older favourites may have no game icon saved; look them up once.</summary>
    private async Task FillMissingIconsAsync()
    {
        if (_fillingIcons) return;
        var missing = App.Settings.SavedPlaces.Concat(App.Settings.RecentPlaces).Where(p => p.IconUrl == null).ToList();
        if (missing.Count == 0) return;
        _fillingIcons = true;
        var changed = false;
        try
        {
            foreach (var place in missing)
            {
                if (RobloxApi.ParseDestination(place.Input) is not { } d) continue;
                var icon = await App.Api.GetPlaceIconAsync(d.PlaceId);
                if (icon == null) continue;
                place.IconUrl = icon;
                changed = true;
            }
        }
        finally { _fillingIcons = false; }
        if (!changed) return;
        App.SaveSettingsNow();
        RefreshQuickPlay();
    }

    [RelayCommand]
    private async Task PlayNow(QuickPlayItem item)
    {
        var ready = item.Accounts.Where(a => a.CanLaunch).ToList();
        var main = System.Windows.Application.Current.MainWindow?.DataContext as MainViewModel;
        if (ready.Count == 0)
        {
            // Nobody to send (or all already playing): open the Play tab with the game filled in.
            if (main != null) main.Launch.Destination = item.Place.Input;
            _navigate(Pages.Launch);
            if (item.Accounts.Count > 0) App.Notify("Already playing", "Everyone from last time is already in or queued.");
            return;
        }

        var target = await App.ResolveTargetAsync(item.Place.Input);
        if (target == null)
        {
            App.Log($"Couldn't open {item.Name} — check the saved link", problem: true);
            return;
        }
        foreach (var a in ready) App.Queue.Enqueue(a, target);
        App.RememberRecent(item.Place.Input, target, item.Accounts.Select(a => a.UserId));
        App.Notify(ready.Count == 1 ? "Launching 1 account" : $"Launching {ready.Count} accounts", target.Label, ToastKind.Success);
    }

    [RelayCommand] private void CloseInstance(RobloxInstance inst) => App.Tracker.Close(inst);
    [RelayCommand] private void ShowWindow(RobloxInstance inst) => WindowCapture.BringToFront(inst.Hwnd);
    [RelayCommand] private void HideWindow(RobloxInstance inst) => WindowCapture.HideOffscreen(inst.Hwnd);
    [RelayCommand] private void TurnOnRejoin() => App.Settings.AutoRejoin = true;
    [RelayCommand] private void Relaunch(ClosedSession s) => App.Relaunch(s);
    [RelayCommand] private void RelaunchAll()
    {
        foreach (var s in App.Tracker.Recent.Where(r => r.CanRelaunch).GroupBy(r => r.Account).Select(g => g.First()).ToList())
            App.Relaunch(s);
    }
    [RelayCommand] private void ClearRecent() => App.Tracker.Recent.Clear();
    [RelayCommand] private void TogglePause() => App.Queue.IsPaused = !App.Queue.IsPaused;
    [RelayCommand] private void SkipWait() => App.Queue.SkipWait();
    [RelayCommand] private void ClearQueue() => App.Queue.Clear();
    [RelayCommand] private void GoLaunch() => _navigate(Pages.Launch);
    /// <summary>Minimizes every Roblox window. Minimized windows stop drawing, so their previews pause.</summary>
    [RelayCommand]
    private void MinimizeAll()
    {
        var count = 0;
        foreach (var inst in App.Tracker.Running.Where(r => r.Hwnd != IntPtr.Zero))
            if (Native.ShowWindow(inst.Hwnd, Native.SW_SHOWMINNOACTIVE)) count++;
        if (count == 0) App.Notify("Nothing to minimize", "No Roblox windows are open.");
    }

    [RelayCommand] private void StopAll()
    {
        App.Queue.Clear();
        App.Tracker.CloseAll();
    }
}

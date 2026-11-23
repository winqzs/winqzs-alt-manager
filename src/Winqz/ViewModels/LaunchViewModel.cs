using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Models;
using Winqz.Services;

namespace Winqz.ViewModels;

public sealed record TimelineRow(string Name, string At);

/// <summary>The Play tab: who's playing, where to, ready.</summary>
public sealed partial class LaunchViewModel : ObservableObject
{
    private readonly Action<string> _navigate;
    public AppState App { get; }
    public ListCollectionView AccountsView { get; }
    public ObservableCollection<string> Groups { get; } = new();
    public ObservableCollection<SavedPlace> SavedPlaces { get; }
    public ObservableCollection<SavedPlace> RecentPlaces { get; }
    public ObservableCollection<TimelineRow> Timeline { get; } = new();

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private string _destination = "";
    [ObservableProperty] private string _destinationInfo = "";
    [ObservableProperty] private string? _destinationIcon;
    [ObservableProperty] private string? _destinationName;
    [ObservableProperty] private bool _destinationOk;
    [ObservableProperty] private bool _destinationBad;
    [ObservableProperty] private bool _isResolving;
    [ObservableProperty] private int _pickedCount;
    [ObservableProperty] private string _pickedText = "";
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private string _launchText = "Pick who's playing";
    [ObservableProperty] private bool _showMore;

    // "This launch" options (reset after each launch).
    [ObservableProperty] private bool _overrideFps;
    [ObservableProperty] private int _overrideFpsValue = 30;
    [ObservableProperty] private bool _sameServer;

    private PlaceTarget? _target;
    private CancellationTokenSource? _resolveCts;

    public LaunchViewModel(AppState app, Action<string> navigate)
    {
        App = app;
        _navigate = navigate;
        AccountsView = new ListCollectionView(app.Accounts) { Filter = FilterAccount };
        SavedPlaces = new ObservableCollection<SavedPlace>(app.Settings.SavedPlaces);
        RecentPlaces = new ObservableCollection<SavedPlace>(app.Settings.RecentPlaces);

        foreach (var a in app.Accounts) a.PropertyChanged += OnAccountChanged;
        app.Accounts.CollectionChanged += (_, e) =>
        {
            if (e.NewItems != null) foreach (AccountItem a in e.NewItems) a.PropertyChanged += OnAccountChanged;
            Recalculate();
        };
        app.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(AppSettings.LaunchDelaySeconds) or nameof(AppSettings.RandomizeDelay)) Recalculate();
        };
        var first = RecentPlaces.FirstOrDefault() ?? SavedPlaces.FirstOrDefault();
        if (first != null) Destination = first.Input;
        Recalculate();
    }

    public void OnShown()
    {
        Groups.Clear();
        foreach (var g in App.Accounts.Select(a => a.Group).Where(g => !string.IsNullOrWhiteSpace(g)).Distinct().OrderBy(g => g))
            Groups.Add(g);
        AccountsView.Refresh();
        Recalculate();
    }

    private bool FilterAccount(object o) =>
        o is AccountItem a && (string.IsNullOrWhiteSpace(Filter)
            || a.Username.Contains(Filter, StringComparison.OrdinalIgnoreCase)
            || a.DisplayName.Contains(Filter, StringComparison.OrdinalIgnoreCase)
            || a.UserId.ToString().Contains(Filter)
            || a.Group.Contains(Filter, StringComparison.OrdinalIgnoreCase)
            || a.Note.Contains(Filter, StringComparison.OrdinalIgnoreCase));

    partial void OnFilterChanged(string value) => AccountsView.Refresh();

    private void OnAccountChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(AccountItem.IsPicked) or nameof(AccountItem.Status)) Recalculate();
    }

    private List<AccountItem> Picked() => App.Accounts.Where(a => a.IsPicked && a.CanLaunch).ToList();

    private void Recalculate()
    {
        var picked = Picked();
        PickedCount = picked.Count;
        PickedText = $"{picked.Count} of {App.Accounts.Count} picked";

        Timeline.Clear();
        var delay = App.Settings.LaunchDelaySeconds;
        for (var i = 0; i < picked.Count; i++)
        {
            var s = i * delay;
            Timeline.Add(new TimelineRow(picked[i].Username, $"+{s / 60}:{s % 60:00}"));
        }
        var total = Math.Max(0, picked.Count - 1) * delay;
        Summary = picked.Count == 0
            ? "Nobody picked yet"
            : $"About {picked.Count * 0.55:0.#} GB more RAM · all in within {total / 60}m {total % 60:00}s" +
              (App.Settings.RandomizeDelay ? " (±10 s each)" : "");

        LaunchText = picked.Count == 0 ? "Pick who's playing"
            : _target == null ? "Choose where to play"
            : picked.Count == 1 ? "Play 1 account"
            : $"Play {picked.Count} accounts";
        LaunchCommand.NotifyCanExecuteChanged();
    }

    partial void OnDestinationChanged(string value) => _ = ResolveAsync(value);

    private async Task ResolveAsync(string input)
    {
        _resolveCts?.Cancel();
        var cts = _resolveCts = new CancellationTokenSource();
        _target = null;
        DestinationOk = false;
        DestinationBad = false;
        DestinationIcon = null;
        DestinationName = null;
        Recalculate();

        if (string.IsNullOrWhiteSpace(input)) { DestinationInfo = ""; return; }
        if (RobloxApi.ParseDestination(input) is null)
        {
            DestinationBad = true;
            DestinationInfo = "Use a roblox.com/games/… link, a private server link (privateServerLinkCode=…) or a place ID";
            return;
        }

        IsResolving = true;
        DestinationInfo = "Looking up game…";
        try { await Task.Delay(300, cts.Token); } catch (TaskCanceledException) { return; }
        var target = await App.ResolveTargetAsync(input);
        if (cts.IsCancellationRequested) return;
        IsResolving = false;
        _target = target;
        DestinationOk = target != null;
        DestinationBad = target == null;
        DestinationIcon = target?.IconUrl;
        DestinationName = target?.Label;
        DestinationInfo = target != null ? $"Place {target.PlaceId}" + (target.LinkCode != null ? " · private server" : "") : "Couldn't read that destination";
        Recalculate();
    }

    [RelayCommand] private void UsePlace(SavedPlace place) => Destination = place.Input;
    [RelayCommand] private void ClearDestination() => Destination = "";
    [RelayCommand] private void ToggleMore() => ShowMore = !ShowMore;

    [RelayCommand]
    private void SavePlace()
    {
        if (_target == null || SavedPlaces.Any(p => p.Input == Destination.Trim())) return;
        var place = new SavedPlace { Name = _target.Label, Input = Destination.Trim(), IconUrl = _target.IconUrl };
        place.PlayedWith = App.Settings.RecentPlaces.FirstOrDefault(r => r.Input == place.Input)?.PlayedWith.ToList() ?? new();
        SavedPlaces.Add(place);
        App.Settings.SavedPlaces.Add(place);
        App.SaveSettingsNow();
        App.NotifyPlacesChanged();
        App.Notify("Saved to favourites", _target.Label, ToastKind.Success);
    }

    [RelayCommand]
    private void RemovePlace(SavedPlace place)
    {
        SavedPlaces.Remove(place);
        App.Settings.SavedPlaces.Remove(place);
        App.SaveSettingsNow();
        App.NotifyPlacesChanged();
    }

    [RelayCommand]
    private void PickGroup(string group)
    {
        foreach (var a in App.Accounts) a.IsPicked = a.CanLaunch && a.Group == group;
    }

    [RelayCommand]
    private void SelectAll()
    {
        // Main accounts are left out on purpose; tick them by hand.
        var launchable = App.Accounts.Where(a => a.CanLaunch && !a.IsMain && FilterAccount(a)).ToList();
        var allPicked = launchable.Count > 0 && launchable.All(a => a.IsPicked);
        foreach (var a in launchable) a.IsPicked = !allPicked;
    }

    [RelayCommand]
    private void Toggle(AccountItem a)
    {
        if (a.CanLaunch) a.IsPicked = !a.IsPicked;
    }

    [RelayCommand] private void AddAccount() => _navigate(Pages.Accounts);

    private bool CanLaunch() => PickedCount > 0 && _target != null;

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private void Launch()
    {
        if (_target == null) return;
        var picked = Picked();
        var group = SameServer && picked.Count > 1 && _target.LinkCode == null ? new SameServerGroup { Leader = picked[0] } : null;
        int? fps = OverrideFps ? OverrideFpsValue : null;
        foreach (var a in picked)
        {
            App.Queue.Enqueue(a, _target, fpsOverride: fps, group: group);
            a.IsPicked = false;
        }
        OverrideFps = false;
        SameServer = false;

        App.RememberRecent(Destination.Trim(), _target, picked.Select(a => a.UserId));
        RecentPlaces.Clear();
        foreach (var p in App.Settings.RecentPlaces) RecentPlaces.Add(p);

        App.Notify(picked.Count == 1 ? "Launching 1 account" : $"Launching {picked.Count} accounts",
            $"{_target.Label} · {App.Settings.LaunchDelaySeconds}s apart", ToastKind.Success);
        _navigate(Pages.Home);
    }
}

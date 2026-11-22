using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Models;
using Winqz.Services;

namespace Winqz.ViewModels;

public sealed record TimelineRow(string Name, string At);

public sealed partial class LaunchViewModel : ObservableObject
{
    private readonly Action<string> _navigate;
    public AppState App { get; }
    public ListCollectionView AccountsView { get; }
    public ObservableCollection<string> Groups { get; } = new();
    public ObservableCollection<SavedPlace> SavedPlaces { get; }
    public ObservableCollection<TimelineRow> Timeline { get; } = new();

    [ObservableProperty] private string _filter = "";
    [ObservableProperty] private string _destination = "";
    [ObservableProperty] private string _destinationInfo = "Paste a game link or place ID";
    [ObservableProperty] private bool _destinationOk;
    [ObservableProperty] private int _pickedCount;
    [ObservableProperty] private string _summary = "";
    [ObservableProperty] private bool _isBusy;

    private PlaceTarget? _target;
    private CancellationTokenSource? _resolveCts;

    public LaunchViewModel(AppState app, Action<string> navigate)
    {
        App = app;
        _navigate = navigate;
        AccountsView = new ListCollectionView(app.Accounts) { Filter = FilterAccount };
        SavedPlaces = new ObservableCollection<SavedPlace>(app.Settings.SavedPlaces);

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
        if (SavedPlaces.Count > 0) Destination = SavedPlaces[0].Input;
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
        Timeline.Clear();
        var delay = App.Settings.LaunchDelaySeconds;
        for (var i = 0; i < picked.Count; i++)
        {
            var s = i * delay;
            Timeline.Add(new TimelineRow(picked[i].Username, $"+{s / 60}:{s % 60:00}"));
        }
        var total = Math.Max(0, picked.Count - 1) * delay;
        Summary = picked.Count == 0
            ? "Pick at least one account"
            : $"About {picked.Count * 0.55:0.#} GB more RAM · all open within {total / 60}m {total % 60:00}s" +
              (App.Settings.RandomizeDelay ? " (±10 s each)" : "");
        LaunchCommand.NotifyCanExecuteChanged();
    }

    partial void OnDestinationChanged(string value) => _ = ResolveAsync(value);

    private async Task ResolveAsync(string input)
    {
        _resolveCts?.Cancel();
        var cts = _resolveCts = new CancellationTokenSource();
        _target = null;
        DestinationOk = false;
        LaunchCommand.NotifyCanExecuteChanged();

        if (string.IsNullOrWhiteSpace(input)) { DestinationInfo = "Paste a game link or place ID"; return; }
        if (RobloxApi.ParseDestination(input) is null)
        {
            DestinationInfo = "Use a roblox.com/games/… link, a private server link with privateServerLinkCode, or a place ID";
            return;
        }

        DestinationInfo = "Looking up game…";
        try { await Task.Delay(300, cts.Token); } catch (TaskCanceledException) { return; }
        var target = await App.ResolveTargetAsync(input);
        if (cts.IsCancellationRequested) return;
        _target = target;
        DestinationOk = target != null;
        DestinationInfo = target != null ? $"{target.Label} · place {target.PlaceId}" : "Couldn't read that destination";
        LaunchCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand] private void UsePlace(SavedPlace place) => Destination = place.Input;

    [RelayCommand]
    private void SavePlace()
    {
        if (_target == null || SavedPlaces.Any(p => p.Input == Destination)) return;
        var place = new SavedPlace { Name = _target.Label, Input = Destination.Trim() };
        SavedPlaces.Add(place);
        App.Settings.SavedPlaces.Add(place);
        App.SaveSettingsNow();
    }

    [RelayCommand]
    private void RemovePlace(SavedPlace place)
    {
        SavedPlaces.Remove(place);
        App.Settings.SavedPlaces.Remove(place);
        App.SaveSettingsNow();
    }

    [RelayCommand]
    private void PickGroup(string group)
    {
        foreach (var a in App.Accounts) a.IsPicked = a.CanLaunch && a.Group == group;
    }

    [RelayCommand]
    private void PickAllIdle()
    {
        foreach (var a in App.Accounts) a.IsPicked = a.CanLaunch;
    }

    [RelayCommand]
    private void ClearPicks()
    {
        foreach (var a in App.Accounts) a.IsPicked = false;
    }

    private bool CanLaunch() => PickedCount > 0 && _target != null && !IsBusy;

    [RelayCommand(CanExecute = nameof(CanLaunch))]
    private void Launch()
    {
        if (_target == null) return;
        foreach (var a in Picked())
        {
            App.Queue.Enqueue(a, _target);
            a.IsPicked = false;
        }
        _navigate(Pages.Home);
    }
}

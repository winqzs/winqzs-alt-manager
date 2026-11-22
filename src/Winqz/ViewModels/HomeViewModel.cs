using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Services;

namespace Winqz.ViewModels;

public sealed partial class HomeViewModel : ObservableObject
{
    private readonly Action<string> _navigate;
    public AppState App { get; }

    [ObservableProperty] private string _headline = "Nothing running";
    [ObservableProperty] private string _roomText = "";
    [ObservableProperty] private bool _roomIsTight;
    [ObservableProperty] private string _view = "Tiles";

    public HomeViewModel(AppState app, Action<string> navigate)
    {
        App = app;
        _navigate = navigate;
        app.Tracker.Changed += Update;
        app.Settings.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Models.AppSettings.MaxRunning)) Update(); };
        Update();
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
            (1, _) => "1 account playing",
            _ => $"{managed} accounts playing",
        };
        var room = App.Settings.MaxRunning - managed;
        RoomIsTight = room <= 0;
        RoomText = room > 0 ? $"Room for {room} more" : "At max windows";
    }

    [RelayCommand] private void CloseInstance(RobloxInstance inst) => App.Tracker.Close(inst);
    [RelayCommand] private void Watch(RobloxInstance inst) => (System.Windows.Application.Current.MainWindow?.DataContext as MainViewModel)?.OpenInLive(inst);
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
    [RelayCommand] private void StopAll()
    {
        App.Queue.Clear();
        App.Tracker.CloseAll();
    }
}

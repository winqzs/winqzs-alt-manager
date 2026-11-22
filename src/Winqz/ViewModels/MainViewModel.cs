using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Winqz.Services;

namespace Winqz.ViewModels;

public static class Pages
{
    public const string Home = "Home", Launch = "Launch", Live = "Live", Accounts = "Accounts", Settings = "Settings";
}

public sealed partial class MainViewModel : ObservableObject
{
    public AppState App { get; }
    public HomeViewModel Home { get; }
    public LaunchViewModel Launch { get; }
    public LiveViewModel Live { get; }
    public AccountsViewModel Accounts { get; }
    public SettingsViewModel SettingsPage { get; }

    [ObservableProperty] private string _page = Pages.Home;
    [ObservableProperty] private object _currentView;

    public bool IsMinimized { get; set; }

    private readonly DispatcherTimer _captureTimer = new();
    private bool _capturing;

    public MainViewModel(AppState app)
    {
        App = app;
        Home = new HomeViewModel(app, Navigate);
        Launch = new LaunchViewModel(app, Navigate);
        Live = new LiveViewModel(app);
        Accounts = new AccountsViewModel(app, Navigate);
        SettingsPage = new SettingsViewModel(app);
        _currentView = Home;

        _captureTimer.Tick += async (_, _) => await CaptureAsync();
        UpdateCaptureInterval();
        app.Settings.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(Models.AppSettings.CaptureFps)) UpdateCaptureInterval();
        };
        _captureTimer.Start();
    }

    public void Navigate(string page) => Page = page;

    partial void OnPageChanged(string value)
    {
        CurrentView = value switch
        {
            Pages.Launch => Launch,
            Pages.Live => Live,
            Pages.Accounts => Accounts,
            Pages.Settings => SettingsPage,
            _ => Home,
        };
        if (value == Pages.Launch) Launch.OnShown();
        _ = CaptureAsync();
    }

    public void OpenInLive(RobloxInstance instance)
    {
        Live.Focused = instance;
        Navigate(Pages.Live);
    }

    private void UpdateCaptureInterval() =>
        _captureTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(App.Settings.CaptureFps, 1, 10));

    /// <summary>Grabs fresh previews for the windows visible on the current page, off the UI thread.</summary>
    private async Task CaptureAsync()
    {
        if (_capturing || IsMinimized) return;
        if (Page is not (Pages.Home or Pages.Live)) return;

        var jobs = new List<(RobloxInstance Inst, IntPtr Hwnd, int Width)>();
        foreach (var inst in App.Tracker.Running)
        {
            if (inst.Hwnd == IntPtr.Zero) continue;
            var width = Page == Pages.Live && Live.Layout == "Focus" && inst == Live.Focused ? 1280
                : Page == Pages.Live ? 480 : 360;
            jobs.Add((inst, inst.Hwnd, width));
        }
        if (jobs.Count == 0) return;

        _capturing = true;
        try
        {
            var frames = await Task.Run(() => jobs.Select(j => (j.Inst, Frame: WindowCapture.Capture(j.Hwnd, j.Width))).ToList());
            foreach (var (inst, frame) in frames)
                if (frame != null) inst.Preview = frame;
        }
        finally
        {
            _capturing = false;
        }
    }
}

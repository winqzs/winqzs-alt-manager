using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using Winqz.Services;

namespace Winqz.ViewModels;

public static class Pages
{
    public const string Home = "Home", Launch = "Launch", Browse = "Browse", Accounts = "Accounts",
        Monitor = "Monitor", Debug = "Debug", Settings = "Settings";

    /// <summary>Tab order, used for Ctrl+1…Ctrl+7.</summary>
    public static readonly string[] Order = [Home, Launch, Browse, Accounts, Monitor, Debug, Settings];
}

public sealed partial class MainViewModel : ObservableObject
{
    public AppState App { get; }
    public HomeViewModel Home { get; }
    public LaunchViewModel Launch { get; }
    public BrowseViewModel Browse { get; }
    public AccountsViewModel Accounts { get; }
    public SettingsViewModel SettingsPage { get; }
    public MonitorViewModel MonitorPage { get; }
    public DebugViewModel DebugPage { get; }

    [ObservableProperty] private string _page = Pages.Home;
    [ObservableProperty] private object _currentView;

    public bool IsMinimized { get; set; }

    private readonly DispatcherTimer _captureTimer = new(DispatcherPriority.Background);
    private bool _capturing;

    public MainViewModel(AppState app)
    {
        App = app;
        Home = new HomeViewModel(app, Navigate);
        Launch = new LaunchViewModel(app, Navigate);
        Browse = new BrowseViewModel(app);
        Accounts = new AccountsViewModel(app, Navigate);
        SettingsPage = new SettingsViewModel(app);
        MonitorPage = new MonitorViewModel(app);
        DebugPage = new DebugViewModel(app);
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

    /// <summary>Opens the Browse tab signed in as this account.</summary>
    public void BrowseAs(AccountItem account, string? url = null)
    {
        Browse.Open(account, url);
        Navigate(Pages.Browse);
    }

    partial void OnPageChanged(string value)
    {
        CurrentView = value switch
        {
            Pages.Launch => Launch,
            Pages.Browse => Browse,
            Pages.Accounts => Accounts,
            Pages.Settings => SettingsPage,
            Pages.Monitor => MonitorPage,
            Pages.Debug => DebugPage,
            _ => Home,
        };
        if (value == Pages.Launch) Launch.OnShown();
        _ = CaptureAsync();
    }

    private void UpdateCaptureInterval() =>
        _captureTimer.Interval = TimeSpan.FromMilliseconds(1000.0 / Math.Clamp(App.Settings.CaptureFps, 1, 30));

    /// <summary>Grabs fresh previews for the Home tiles, off the UI thread.</summary>
    private async Task CaptureAsync()
    {
        if (_capturing || IsMinimized || Page != Pages.Home) return;

        var jobs = App.Tracker.Running.Where(i => i.Hwnd != IntPtr.Zero).Select(i => (Inst: i, i.Hwnd)).ToList();
        if (jobs.Count == 0) return;

        _capturing = true;
        try
        {
            var frames = await Task.Run(() => jobs.Select(j => (j.Inst, Frame: WindowCapture.Capture(j.Hwnd, 400))).ToList());
            foreach (var (inst, frame) in frames)
                if (frame != null) inst.Preview = frame;
        }
        finally
        {
            _capturing = false;
        }
    }
}

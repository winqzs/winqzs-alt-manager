using System.Windows;
using System.Windows.Threading;
using Winqz.Models;
using Winqz.Services;
using Winqz.ViewModels;
using Winqz.Views;

namespace Winqz;

public partial class App : Application
{
    private AppState? _state;
    private bool _restartAfterExit;

    /// <summary>Windows is shutting down or signing out, so don't hold it up with questions.</summary>
    public static bool SessionIsEnding { get; private set; }

    protected override void OnSessionEnding(SessionEndingCancelEventArgs e)
    {
        SessionIsEnding = true;
        base.OnSessionEnding(e);
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += (_, ev) => { OnBackgroundError(ev.Exception, "task"); ev.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, ev) =>
        {
            if (ev.ExceptionObject is Exception ex) AppLog.Write(LogLevel.Error, "Fatal crash", ex);
        };

        CleanBrowserProfiles(includeCurrent: false);
        var splash = new SplashWindow();
        splash.Show();
        var minimumSplash = Task.Delay(1400); // long enough to read, short enough not to annoy

        var storage = new Storage();
        var vault = new Vault(storage.Dir);
        List<Account> accounts;
        try
        {
            if (vault.NeedsPassword)
            {
                accounts = await splash.AskPasswordAsync(vault);
            }
            else
            {
                splash.SetStatus("Decrypting accounts…");
                accounts = await Task.Run(() => vault.Unlock(null));
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(splash, "Winqz couldn't open your saved accounts:\n\n" + ex.Message, "Winqz", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown();
            return;
        }

        splash.SetStatus($"Loading {accounts.Count} account{(accounts.Count == 1 ? "" : "s")}…");
        _state = new AppState(storage, vault, accounts);
        var vm = new MainViewModel(_state);

        // Optional: --page Launch|Live|Accounts|Settings opens on that tab.
        var pageArg = Array.IndexOf(e.Args, "--page");
        if (pageArg >= 0 && pageArg + 1 < e.Args.Length) vm.Navigate(e.Args[pageArg + 1]);
        var catArg = Array.IndexOf(e.Args, "--category");
        if (catArg >= 0 && catArg + 1 < e.Args.Length) vm.SettingsPage.Category = e.Args[catArg + 1];

        splash.SetStatus("Starting multi-Roblox and monitors…");
        _state.Start();
        await minimumSplash;

        var main = new MainWindow { DataContext = vm };
        MainWindow = main;
        main.Closed += (_, _) => Shutdown();
        _state.Updates.RestartRequested += () =>
        {
            _restartAfterExit = true;
            main.Close(); // asks first if Roblox windows would close
            if (main.IsVisible) _restartAfterExit = false; // they chose to keep Winqz open
        };
        main.Show();
        await splash.FadeOutAsync();
        splash.Close();

        // Optional: --signin opens the Roblox sign-in window straight away.
        if (e.Args.Contains("--signin")) vm.Accounts.AddCommand.Execute(null);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _state?.Dispose();
        if (_restartAfterExit) Updater.LaunchNewVersion();
        CleanBrowserProfiles(includeCurrent: true);
        base.OnExit(e);
    }

    /// <summary>The Browse tab's private profile holds a login while Winqz runs; remove it (and leftovers from earlier runs).</summary>
    private static void CleanBrowserProfiles(bool includeCurrent)
    {
        try
        {
            var root = Path.GetDirectoryName(BrowseView.ProfileDir)!;
            if (!Directory.Exists(root)) return;
            foreach (var dir in Directory.GetDirectories(root))
            {
                if (!includeCurrent && dir == BrowseView.ProfileDir) continue;
                try { Directory.Delete(dir, recursive: true); } catch { /* browser still closing */ }
            }
        }
        catch { }
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        if (_state != null) _state.LogError("Unexpected error: " + e.Exception.Message, e.Exception);
        else AppLog.Write(LogLevel.Error, "Unexpected error before startup finished", e.Exception);
        e.Handled = true;
    }

    private void OnBackgroundError(Exception ex, string where)
    {
        if (_state != null) _state.LogError($"Background error ({where}): {ex.Message}", ex, toast: false);
        else AppLog.Write(LogLevel.Error, $"Background error ({where})", ex);
    }
}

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

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        ShutdownMode = ShutdownMode.OnExplicitShutdown;
        DispatcherUnhandledException += OnUnhandled;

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
        main.Show();
        await splash.FadeOutAsync();
        splash.Close();

        // Optional: --signin opens the Roblox sign-in window straight away.
        if (e.Args.Contains("--signin")) vm.Accounts.AddCommand.Execute(null);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _state?.Dispose();
        base.OnExit(e);
    }

    private void OnUnhandled(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        _state?.Log("Unexpected error: " + e.Exception.Message, problem: true);
        e.Handled = true;
    }
}

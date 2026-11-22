using System.Windows;
using System.Windows.Threading;
using Winqz.Services;
using Winqz.ViewModels;

namespace Winqz;

public partial class App : Application
{
    private AppState? _state;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += OnUnhandled;

        _state = new AppState();
        var vm = new MainViewModel(_state);
        // Optional: --page Launch|Live|Accounts|Settings opens on that tab.
        var pageArg = Array.IndexOf(e.Args, "--page");
        if (pageArg >= 0 && pageArg + 1 < e.Args.Length) vm.Navigate(e.Args[pageArg + 1]);
        var main = new MainWindow { DataContext = vm };
        MainWindow = main;
        main.Show();
        _state.Start();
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

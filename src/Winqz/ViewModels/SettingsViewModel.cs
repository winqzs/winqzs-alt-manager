using System.Diagnostics;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Models;
using Winqz.Services;

namespace Winqz.ViewModels;

public sealed partial class SettingsViewModel : ObservableObject
{
    public AppState App { get; }
    public AppSettings S => App.Settings;

    [ObservableProperty] private string _category = "Launching";

    public SettingsViewModel(AppState app)
    {
        App = app;
        app.Settings.PropertyChanged += (_, _) => OnPropertyChanged(nameof(LaunchSpan));
    }

    public string LaunchSpan
    {
        get
        {
            var n = Math.Max(1, S.MaxRunning);
            var secs = (n - 1) * S.LaunchDelaySeconds;
            return $"With these settings, {n} accounts take about {secs / 60}m {secs % 60:00}s to all open and use roughly {n * 0.55:0.#} GB of RAM.";
        }
    }

    [RelayCommand]
    private void OpenDataFolder() => Process.Start(new ProcessStartInfo(App.Storage.Dir) { UseShellExecute = true });

    [RelayCommand]
    private void ResetDefaults()
    {
        var d = new AppSettings();
        S.LaunchDelaySeconds = d.LaunchDelaySeconds;
        S.RandomizeDelay = d.RandomizeDelay;
        S.MaxRunning = d.MaxRunning;
        S.AutoRejoin = d.AutoRejoin;
        S.MaxRejoinAttempts = d.MaxRejoinAttempts;
        S.CloseRobloxOnExit = d.CloseRobloxOnExit;
        S.RenameWindows = d.RenameWindows;
        S.FpsCap = d.FpsCap;
        S.LowGraphics = d.LowGraphics;
        S.LowerPriority = d.LowerPriority;
        S.PauseOnHighCpu = d.PauseOnHighCpu;
        S.CpuPauseThreshold = d.CpuPauseThreshold;
        S.RestartOnHighRam = d.RestartOnHighRam;
        S.RamLimitGb = d.RamLimitGb;
        S.HideWindows = d.HideWindows;
        S.CaptureFps = d.CaptureFps;
    }
}

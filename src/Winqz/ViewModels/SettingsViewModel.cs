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

    public PcInfo Pc { get; } = new();

    // Rough per-window cost (GB of RAM, CPU threads) for each preset.
    public int MaxRoom => Pc.Room(0.45, 0.5);
    public int BalancedRoom => Pc.Room(0.6, 0.9);
    public int DefaultRoom => Pc.Room(1.1, 1.6);

    /// <summary>Which preset the current settings match: "max", "balanced", "defaults" or "custom".</summary>
    public string ActivePreset =>
        S is { FpsCap: 15, LowGraphics: true, LowerPriority: true, HideWindows: true } ? "max"
        : S is { FpsCap: 30, LowGraphics: true, LowerPriority: true, HideWindows: false } ? "balanced"
        : S is { FpsCap: 0, LowGraphics: false, LowerPriority: false, HideWindows: false } ? "defaults"
        : "custom";

    public SettingsViewModel(AppState app)
    {
        App = app;
        app.Settings.PropertyChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(LaunchSpan));
            OnPropertyChanged(nameof(ActivePreset));
        };
    }

    [RelayCommand]
    private void ApplyPreset(string preset)
    {
        switch (preset)
        {
            case "max":
                S.FpsCap = 15; S.LowGraphics = true; S.LowerPriority = true; S.HideWindows = true;
                S.MaxRunning = MaxRoom; S.PauseOnHighCpu = true;
                break;
            case "balanced":
                S.FpsCap = 30; S.LowGraphics = true; S.LowerPriority = true; S.HideWindows = false;
                S.MaxRunning = BalancedRoom; S.PauseOnHighCpu = true;
                break;
            default:
                S.FpsCap = 0; S.LowGraphics = false; S.LowerPriority = false; S.HideWindows = false;
                S.MaxRunning = DefaultRoom;
                break;
        }
        App.Notify("Preset applied", preset switch
        {
            "max" => $"Max accounts — room for about {MaxRoom}",
            "balanced" => $"Balanced — room for about {BalancedRoom}",
            _ => $"Roblox defaults — room for about {DefaultRoom}",
        }, ToastKind.Success);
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
    private void SetPassword()
    {
        var dlg = new Views.PasswordWindow { Owner = System.Windows.Application.Current.MainWindow };
        dlg.ShowDialog();
    }

    [RelayCommand]
    private void RemovePassword()
    {
        var ok = System.Windows.MessageBox.Show(System.Windows.Application.Current.MainWindow!,
            "Remove the password lock? Your accounts stay encrypted, locked to your Windows user instead.",
            "Remove password", System.Windows.MessageBoxButton.OKCancel, System.Windows.MessageBoxImage.Question);
        if (ok == System.Windows.MessageBoxResult.OK) App.SetVaultPassword(null);
    }

    [ObservableProperty] private bool _isBackupBusy;

    [RelayCommand]
    private async Task ExportBackup()
    {
        if (App.Accounts.Count == 0) { App.Notify("Nothing to back up", "Add an account first."); return; }
        var owner = System.Windows.Application.Current.MainWindow!;
        var save = new Microsoft.Win32.SaveFileDialog
        {
            Title = "Save Winqz backup",
            Filter = "Winqz backup (*.winqz)|*.winqz",
            FileName = $"winqz-backup-{DateTime.Now:yyyy-MM-dd}.winqz",
        };
        if (save.ShowDialog(owner) != true) return;

        var prompt = new Views.PromptPasswordWindow("Protect the backup",
            "This file holds every account's login, so it gets its own password. It works on any PC — keep the password somewhere safe.",
            "Encrypt and save", confirm: true) { Owner = owner };
        if (prompt.ShowDialog() != true) return;

        IsBackupBusy = true;
        try
        {
            var accounts = App.Accounts.Select(a => a.Model).ToList();
            var pw = prompt.Password;
            var count = await Task.Run(() => Backup.Export(save.FileName, pw, accounts));
            App.Notify("Backup saved", $"{count} account{(count == 1 ? "" : "s")} in {Path.GetFileName(save.FileName)}", ToastKind.Success);
        }
        catch (Exception ex)
        {
            App.Log("Backup failed: " + ex.Message, problem: true);
        }
        finally { IsBackupBusy = false; }
    }

    [RelayCommand]
    private async Task ImportBackup()
    {
        var owner = System.Windows.Application.Current.MainWindow!;
        var open = new Microsoft.Win32.OpenFileDialog { Title = "Open Winqz backup", Filter = "Winqz backup (*.winqz)|*.winqz" };
        if (open.ShowDialog(owner) != true) return;

        while (true)
        {
            var prompt = new Views.PromptPasswordWindow("Unlock the backup", "Enter the password you chose when you saved this backup.", "Import", confirm: false) { Owner = owner };
            if (prompt.ShowDialog() != true) return;

            IsBackupBusy = true;
            try
            {
                var pw = prompt.Password;
                var accounts = await Task.Run(() => Backup.Import(open.FileName, pw));
                var (added, updated) = App.ImportAccounts(accounts);
                App.Notify("Backup imported", $"{added} added, {updated} updated", ToastKind.Success);
                return;
            }
            catch (System.Security.Cryptography.CryptographicException)
            {
                App.Notify("Wrong password", "That password doesn't open this backup. Try again.", ToastKind.Problem);
            }
            catch (Exception ex)
            {
                App.Log("Import failed: " + ex.Message, problem: true);
                return;
            }
            finally { IsBackupBusy = false; }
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

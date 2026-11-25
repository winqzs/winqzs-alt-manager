using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Services;

namespace Winqz.ViewModels;

/// <summary>Monitor tab: totals for all Roblox windows plus one row per window.</summary>
public sealed partial class MonitorViewModel : ObservableObject
{
    public AppState App { get; }

    [ObservableProperty] private int _clients;
    [ObservableProperty] private string _totalCpu = "0%";
    [ObservableProperty] private string _totalRam = "0 MB";
    [ObservableProperty] private string _averageRam = "—";
    [ObservableProperty] private string _longestUp = "—";
    [ObservableProperty] private int _restarts;

    public MonitorViewModel(AppState app)
    {
        App = app;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        timer.Tick += (_, _) => Update();
        timer.Start();
        Update();
    }

    private void Update()
    {
        var running = App.Tracker.Running.ToList();
        Clients = running.Count;
        TotalCpu = $"{running.Sum(r => r.CpuPercent):0.#}%";
        var ram = running.Sum(r => r.RamMb);
        TotalRam = ram >= 1024 ? $"{ram / 1024:0.0} GB" : $"{ram:0} MB";
        AverageRam = running.Count > 0 ? RobloxInstance.FormatMb(ram / running.Count) : "—";
        LongestUp = running.Count > 0 ? running.OrderBy(r => r.StartedAt).First().Uptime : "—";
        Restarts = running.Sum(r => r.RejoinAttempts);
    }

    [RelayCommand] private void Show(RobloxInstance inst) => WindowCapture.BringToFront(inst.Hwnd);
    [RelayCommand] private void Hide(RobloxInstance inst) => WindowCapture.HideOffscreen(inst.Hwnd);
    [RelayCommand] private void Close(RobloxInstance inst) => App.Tracker.Close(inst);
}

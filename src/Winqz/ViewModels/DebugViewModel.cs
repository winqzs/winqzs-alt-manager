using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Services;

namespace Winqz.ViewModels;

/// <summary>Debug tab: everything Winqz logged, errors with full details, Roblox crashes and system info.</summary>
public sealed partial class DebugViewModel : ObservableObject
{
    public AppState App { get; }
    public ListCollectionView Entries { get; }
    public ListCollectionView Crashes { get; }

    [ObservableProperty] private string _level = "All";
    [ObservableProperty] private string _search = "";
    [ObservableProperty] private LogEntry? _selected;
    [ObservableProperty] private int _errorCount;
    [ObservableProperty] private int _warningCount;

    public string SystemInfo { get; }

    public DebugViewModel(AppState app)
    {
        App = app;
        Entries = new ListCollectionView(app.Activity) { Filter = Matches };
        Crashes = new ListCollectionView(app.Tracker.Recent) { Filter = o => o is ClosedSession { IsProblem: true } };
        app.Activity.CollectionChanged += (_, _) => Count();
        app.Tracker.Recent.CollectionChanged += (_, _) => Crashes.Refresh();
        Count();

        var pc = new PcInfo();
        SystemInfo = string.Join(Environment.NewLine,
            $"Winqz {typeof(Winqz.App).Assembly.GetName().Version}",
            $".NET {Environment.Version} · {RuntimeInformation.OSDescription}",
            pc.Summary,
            $"Data folder: {app.Storage.Dir}");
    }

    private void Count()
    {
        ErrorCount = App.Activity.Count(e => e.Level == LogLevel.Error);
        WarningCount = App.Activity.Count(e => e.Level == LogLevel.Warning);
    }

    private bool Matches(object o)
    {
        if (o is not LogEntry e) return false;
        if (Level == "Errors" && e.Level != LogLevel.Error) return false;
        if (Level == "Warnings" && e.Level != LogLevel.Warning) return false;
        if (Level == "Info" && e.Level != LogLevel.Info) return false;
        return string.IsNullOrWhiteSpace(Search) || e.Text.Contains(Search, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnLevelChanged(string value) => Entries.Refresh();
    partial void OnSearchChanged(string value) => Entries.Refresh();

    [RelayCommand] private void Select(LogEntry e) => Selected = Selected == e ? null : e;

    [RelayCommand]
    private void CopyAll()
    {
        var sb = new StringBuilder().AppendLine(SystemInfo).AppendLine();
        foreach (var e in App.Activity.Reverse())
        {
            sb.Append(e.FullTimeText).Append(' ').Append(e.LevelText.PadRight(5)).Append(' ').AppendLine(e.Text);
            if (e.HasDetails) sb.AppendLine(e.Details);
        }
        Clipboard.SetText(sb.ToString());
        App.Notify("Copied", "The log is on your clipboard.", ToastKind.Success);
    }

    [RelayCommand]
    private void CopySelected()
    {
        if (Selected == null) return;
        Clipboard.SetText($"{Selected.FullTimeText} {Selected.LevelText} {Selected.Text}\n{Selected.Details}");
        App.Notify("Copied", "Error details are on your clipboard.", ToastKind.Success);
    }

    [RelayCommand] private void Clear() { App.Activity.Clear(); Selected = null; }

    [RelayCommand] private void OpenLogFile() => Open(File.Exists(AppLog.TodayFile) ? AppLog.TodayFile : AppLog.Dir);
    [RelayCommand] private void OpenLogFolder() => Open(AppLog.Dir);
    [RelayCommand] private void OpenRobloxLogs() => Open(RobloxLogReader.LogDir);

    private void Open(string path)
    {
        try { Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) { App.LogError("Couldn't open " + path, ex); }
    }
}

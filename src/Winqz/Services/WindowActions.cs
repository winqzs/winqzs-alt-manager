using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.Input;

namespace Winqz.Services;

/// <summary>Everything the "…" menu on a Roblox window can do. Shared by Home and Monitor.</summary>
public sealed partial class WindowActions
{
    private readonly AppState _app;
    public WindowActions(AppState app) => _app = app;

    [RelayCommand] private void Show(RobloxInstance i) => WindowCapture.BringToFront(i.Hwnd);
    [RelayCommand] private void Hide(RobloxInstance i) => WindowCapture.HideOffscreen(i.Hwnd);

    [RelayCommand]
    private void MakeTiny(RobloxInstance i)
    {
        WindowCapture.Resize(i.Hwnd, 560, 340);
        _app.Notify("Made tiny", $"{i.Name} is now 560 × 340");
    }

    [RelayCommand]
    private void FitAll()
    {
        var all = _app.Tracker.Running.Where(r => r.Hwnd != IntPtr.Zero).Select(r => r.Hwnd).ToList();
        WindowCapture.Tile(all);
        _app.Notify("Windows arranged", $"{all.Count} windows tiled across your screen");
    }

    [RelayCommand]
    private void TrimMemory(RobloxInstance i)
    {
        var before = i.RamMb;
        if (!Native.TrimMemory(i.Pid))
        {
            _app.Log($"{i.Name}: couldn't free memory (Windows refused)", problem: true, toast: true);
            return;
        }
        i.Sample();
        _app.Notify("Memory freed", $"{i.Name}: {RobloxInstance.FormatMb(before)} → {RobloxInstance.FormatMb(i.RamMb)}", ToastKind.Success);
    }

    [RelayCommand]
    private void ToggleLowPriority(RobloxInstance i)
    {
        try
        {
            i.Process.PriorityClass = i.IsLowPriority ? ProcessPriorityClass.Normal : ProcessPriorityClass.BelowNormal;
            i.IsLowPriority = !i.IsLowPriority;
            _app.Log($"{i.Name}: {(i.IsLowPriority ? "low" : "normal")} priority");
        }
        catch (Exception ex) { _app.LogError($"{i.Name}: couldn't change priority", ex, toast: true); }
    }

    [RelayCommand]
    private void CopyJoinLink(RobloxInstance i)
    {
        if (i.PlaceId is not { } place) { _app.Notify("Not in a game yet", "Wait until the window has joined a server."); return; }
        var link = i.JobId != null
            ? $"roblox://experiences/start?placeId={place}&gameInstanceId={i.JobId}"
            : $"https://www.roblox.com/games/{place}";
        CopyText(link, "Join link copied", i.JobId != null ? "Opens this exact server" : "Server not known yet, copied the game link");
    }

    [RelayCommand]
    private void CopyJobId(RobloxInstance i)
    {
        if (i.JobId == null) { _app.Notify("No server yet", "Roblox hasn't joined a server in this window yet."); return; }
        CopyText(i.JobId, "Job ID copied", i.JobId);
    }

    [RelayCommand]
    private void OpenGamePage(RobloxInstance i)
    {
        if (i.PlaceId is not { } place) return;
        Process.Start(new ProcessStartInfo($"https://www.roblox.com/games/{place}") { UseShellExecute = true });
    }

    /// <summary>Asks Roblox to close normally, like pressing the window's X.</summary>
    [RelayCommand]
    private void Close(RobloxInstance i)
    {
        i.ClosedByUser = true;
        if (i.Hwnd == IntPtr.Zero || !Native.PostMessage(i.Hwnd, Native.WM_CLOSE, IntPtr.Zero, IntPtr.Zero))
            _app.Tracker.Close(i);
        _app.Log($"Closing {i.Name}");
    }

    [RelayCommand]
    private void ForceClose(RobloxInstance i)
    {
        _app.Tracker.Close(i);
        _app.Log($"Force closed {i.Name}");
    }

    private void CopyText(string text, string title, string detail)
    {
        try { Clipboard.SetText(text); _app.Notify(title, detail, ToastKind.Success); }
        catch (Exception ex) { _app.LogError("Couldn't copy to the clipboard", ex, toast: true); }
    }
}

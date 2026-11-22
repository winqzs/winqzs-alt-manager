using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Winqz.Services;

namespace Winqz.ViewModels;

public sealed partial class LiveViewModel : ObservableObject
{
    public AppState App { get; }
    public ObservableCollection<RobloxInstance> Others { get; } = new();

    [ObservableProperty] private RobloxInstance? _focused;
    [ObservableProperty] private string _layout = "Focus";
    [ObservableProperty] private string _message = "";

    public LiveViewModel(AppState app)
    {
        App = app;
        app.Tracker.Changed += Sync;
        app.Tracker.Running.CollectionChanged += (_, _) => Sync();
        Sync();
    }

    private void Sync()
    {
        var running = App.Tracker.Running;
        if (Focused == null || !running.Contains(Focused)) Focused = running.FirstOrDefault();
        Others.Clear();
        foreach (var r in running.Where(r => r != Focused)) Others.Add(r);
    }

    public bool HasFocused => Focused != null;

    partial void OnFocusedChanged(RobloxInstance? value)
    {
        OnPropertyChanged(nameof(HasFocused));
        Sync();
    }

    [RelayCommand]
    private void Focus(RobloxInstance inst)
    {
        Focused = inst;
        Layout = "Focus";
    }

    [RelayCommand] private void ShowWindow(RobloxInstance? inst) { if (inst != null) WindowCapture.BringToFront(inst.Hwnd); }
    [RelayCommand] private void HideWindow(RobloxInstance? inst) { if (inst != null) WindowCapture.HideOffscreen(inst.Hwnd); }
    [RelayCommand] private void Close(RobloxInstance? inst) { if (inst != null) App.Tracker.Close(inst); }

    [RelayCommand]
    private void Rejoin(RobloxInstance? inst)
    {
        if (inst?.Account is not { } a || inst.Target is not { } t) return;
        App.Tracker.Close(inst);
        App.Queue.Enqueue(a, t, front: true);
    }

    [RelayCommand]
    private void Screenshot(RobloxInstance? inst)
    {
        if (inst == null) return;
        var frame = WindowCapture.Capture(inst.Hwnd, 3840);
        if (frame == null) { Message = "Couldn't capture that window"; return; }
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Winqz");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, $"{inst.Name}-{DateTime.Now:yyyyMMdd-HHmmss}.png");
        using (var fs = File.Create(path))
        {
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(frame));
            enc.Save(fs);
        }
        Message = "Saved " + Path.GetFileName(path);
        App.Log($"Screenshot saved to {path}");
    }

    [RelayCommand]
    private void OpenScreenshots()
    {
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Winqz");
        Directory.CreateDirectory(dir);
        Process.Start(new ProcessStartInfo(dir) { UseShellExecute = true });
    }
}

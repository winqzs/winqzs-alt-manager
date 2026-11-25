using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Winqz.ViewModels;

namespace Winqz;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        StateChanged += (_, _) =>
        {
            // A borderless window overhangs the screen by the resize border when maximized.
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            if (DataContext is MainViewModel vm) vm.IsMinimized = WindowState == WindowState.Minimized;
        };
        DataContextChanged += (_, e) =>
        {
            if (e.OldValue is MainViewModel old) old.PropertyChanged -= OnVmChanged;
            if (e.NewValue is MainViewModel vm) vm.PropertyChanged += OnVmChanged;
        };
        Loaded += (_, _) =>
        {
            StartLivePulse();
            AnimatePageIn();
        };
        PreviewKeyDown += OnPreviewKeyDown;
    }

    private void OnVmChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.CurrentView)) AnimatePageIn();
    }

    /// <summary>New page fades in and rises slightly.</summary>
    private void AnimatePageIn()
    {
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        PageHost.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(220)));
        PageMove.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(300)) { EasingFunction = ease });
    }

    private void StartLivePulse()
    {
        var grow = new DoubleAnimation(0.6, 1.6, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever };
        var fade = new DoubleAnimation(0.5, 0, TimeSpan.FromSeconds(1.4)) { RepeatBehavior = RepeatBehavior.Forever };
        LivePulseScale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        LivePulseScale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        LivePulse.BeginAnimation(OpacityProperty, fade);
        QueueSpinRotate.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.2)) { RepeatBehavior = RepeatBehavior.Forever });
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (DataContext is not MainViewModel vm || Keyboard.Modifiers != ModifierKeys.Control) return;
        var index = e.Key switch
        {
            >= Key.D1 and <= Key.D7 => e.Key - Key.D1,
            >= Key.NumPad1 and <= Key.NumPad7 => e.Key - Key.NumPad1,
            _ => -1,
        };
        var page = index >= 0 ? Pages.Order[index] : null;
        if (page != null)
        {
            vm.Navigate(page);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter && vm.Page == Pages.Launch && vm.Launch.LaunchCommand.CanExecute(null))
        {
            vm.Launch.LaunchCommand.Execute(null);
            e.Handled = true;
        }
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void Maximize_Click(object sender, RoutedEventArgs e) =>
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    /// <summary>Runs for the X, Alt+F4 and the taskbar: closing Winqz takes the Roblox windows with it, so ask first.</summary>
    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel || App.SessionIsEnding || DataContext is not MainViewModel vm) return;

        var app = vm.Home.App;
        if (!app.Settings.MultiRoblox && !app.Settings.CloseRobloxOnExit) return;
        var windows = app.Tracker.Running.Count;
        if (windows == 0 && app.Tracker.PendingCount == 0 && app.Queue.Items.Count == 0) return;

        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        var warning = new Views.CloseWarningWindow(windows) { Owner = this };
        if (warning.ShowDialog() == true) return;

        e.Cancel = true;
        if (warning.MinimizeInstead) WindowState = WindowState.Minimized;
    }
}

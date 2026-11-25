using System.Security.Cryptography;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Winqz.Models;
using Winqz.Services;

namespace Winqz.Views;

/// <summary>Animated loading screen; also where a password-locked vault is unlocked.</summary>
public partial class SplashWindow : Window
{
    private TaskCompletionSource<List<Account>>? _unlock;
    private Vault? _vault;
    private bool _finished;

    public SplashWindow()
    {
        InitializeComponent();
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
        Loaded += (_, _) => StartAnimations();
    }

    private void StartAnimations()
    {
        var spin = new DoubleAnimation(0, 360, TimeSpan.FromSeconds(1.1)) { RepeatBehavior = RepeatBehavior.Forever };
        RingRotate.BeginAnimation(RotateTransform.AngleProperty, spin);

        var pulse = new DoubleAnimation(0.94, 1.04, TimeSpan.FromSeconds(0.9))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        LogoScale.BeginAnimation(ScaleTransform.ScaleXProperty, pulse);
        LogoScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);

        var shimmer = new DoubleAnimation(-90, 220, TimeSpan.FromSeconds(1.2))
        {
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        ShimmerMove.BeginAnimation(TranslateTransform.XProperty, shimmer);

        Opacity = 0;
        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(260)));
    }

    public void SetStatus(string text) => StatusText.Text = text;

    /// <summary>Shows the password box and completes once the vault opens (or is reset).</summary>
    public Task<List<Account>> AskPasswordAsync(Vault vault)
    {
        _vault = vault;
        _unlock = new TaskCompletionSource<List<Account>>();
        LoadingPanel.Visibility = Visibility.Collapsed;
        PasswordPanel.Visibility = Visibility.Visible;
        PasswordInput.Focus();
        return _unlock.Task;
    }

    private void PasswordInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Unlock_Click(sender, e);
    }

    private async void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if (_vault == null || _unlock == null) return;
        var password = PasswordInput.Password;
        UnlockButton.IsEnabled = false;
        PasswordMessage.Text = "Unlocking…";
        PasswordMessage.Foreground = (Brush)FindResource("Muted");
        try
        {
            var accounts = await Task.Run(() => _vault.Unlock(password));
            PasswordInput.Clear();
            PasswordPanel.Visibility = Visibility.Collapsed;
            LoadingPanel.Visibility = Visibility.Visible;
            _unlock.TrySetResult(accounts);
        }
        catch (CryptographicException)
        {
            PasswordMessage.Text = "Wrong password — try again.";
            PasswordMessage.Foreground = (Brush)FindResource("Amber");
            PasswordInput.SelectAll();
            PasswordInput.Focus();
            Shake();
        }
        finally
        {
            UnlockButton.IsEnabled = true;
        }
    }

    private void Shake()
    {
        var anim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(360) };
        double[] xs = [0, -10, 9, -7, 5, -3, 0];
        for (var i = 0; i < xs.Length; i++)
            anim.KeyFrames.Add(new EasingDoubleKeyFrame(xs[i], KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(i * 60))));
        ShakeMove.BeginAnimation(TranslateTransform.XProperty, anim);
    }

    private void Forgot_Click(object sender, RoutedEventArgs e)
    {
        if (_vault == null || _unlock == null) return;
        var answer = MessageBox.Show(this,
            "Without the password the saved accounts can't be decrypted. Reset deletes them so you can start fresh. Your settings are kept.\n\nDelete all saved accounts?",
            "Reset Winqz accounts", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        _vault.Reset();
        PasswordPanel.Visibility = Visibility.Collapsed;
        LoadingPanel.Visibility = Visibility.Visible;
        _unlock.TrySetResult(_vault.Unlock(null));
    }

    public Task FadeOutAsync()
    {
        _finished = true;
        var tcs = new TaskCompletionSource();
        var anim = new DoubleAnimation(0, TimeSpan.FromMilliseconds(220));
        anim.Completed += (_, _) => tcs.TrySetResult();
        BeginAnimation(OpacityProperty, anim);
        return tcs.Task;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    protected override void OnClosed(EventArgs e)
    {
        base.OnClosed(e);
        if (!_finished) Application.Current.Shutdown();
    }
}

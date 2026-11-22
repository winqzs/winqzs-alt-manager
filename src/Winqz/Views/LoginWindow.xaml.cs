using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Microsoft.Web.WebView2.Core;
using Winqz.Services;

namespace Winqz.Views;

/// <summary>
/// Opens the real roblox.com login page in a private, throw-away browser profile.
/// When Roblox sets its login cookie, the account is checked and saved, then the profile is deleted.
/// </summary>
public partial class LoginWindow : Window
{
    private readonly string _profileDir = Path.Combine(Path.GetTempPath(), "WinqzLogin", Guid.NewGuid().ToString("N"));
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromMilliseconds(800) };
    private bool _saving;

    /// <summary>True when the user chose to paste a cookie instead.</summary>
    public bool WantsCookie { get; private set; }

    public LoginWindow()
    {
        InitializeComponent();
        SpinRotate.BeginAnimation(RotateTransform.AngleProperty,
            new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
        Loaded += async (_, _) => await StartAsync();
        _poll.Tick += async (_, _) => await CheckForLoginAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var env = await CoreWebView2Environment.CreateAsync(null, _profileDir);
            await Web.EnsureCoreWebView2Async(env);
            var s = Web.CoreWebView2.Settings;
            s.AreDevToolsEnabled = false;
            s.IsPasswordAutosaveEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            Web.CoreWebView2.NavigationCompleted += (_, _) => Overlay.Visibility = Visibility.Collapsed;
            // Keep everything inside this window.
            Web.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; Web.CoreWebView2.Navigate(e.Uri); };
            Web.CoreWebView2.Navigate("https://www.roblox.com/login");
            _poll.Start();
        }
        catch (Exception ex)
        {
            OverlayText.Text = "The built-in browser couldn't start (" + ex.Message + "). Use \"Use a cookie instead\" below, or install Microsoft Edge WebView2.";
        }
    }

    private async Task CheckForLoginAsync()
    {
        if (_saving || Web.CoreWebView2 == null) return;
        List<CoreWebView2Cookie> cookies;
        try { cookies = await Web.CoreWebView2.CookieManager.GetCookiesAsync("https://www.roblox.com"); }
        catch { return; }

        var login = cookies.FirstOrDefault(c => c.Name == ".ROBLOSECURITY" && c.Value.Length > 100);
        if (login == null) return;

        _saving = true;
        _poll.Stop();
        Overlay.Visibility = Visibility.Visible;
        OverlayText.Text = "Signed in — checking and saving the account…";

        var error = await AppState.Current.AddAccountAsync(login.Value);
        if (error == null)
        {
            DialogResult = true;
            return;
        }

        OverlayText.Text = error;
        FooterText.Text = "Something went wrong saving this login. You can close this window and try again.";
        FooterText.Foreground = (Brush)FindResource("Amber");
    }

    private void UseCookie_Click(object sender, RoutedEventArgs e)
    {
        WantsCookie = true;
        DialogResult = false;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    protected override void OnClosed(EventArgs e)
    {
        _poll.Stop();
        base.OnClosed(e);
        try { Web.Dispose(); } catch { }

        // Delete the throw-away browser profile once its processes have exited.
        var dir = _profileDir;
        _ = Task.Run(async () =>
        {
            for (var i = 0; i < 10; i++)
            {
                await Task.Delay(1000);
                try { if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true); return; }
                catch { /* still in use */ }
            }
        });
    }
}

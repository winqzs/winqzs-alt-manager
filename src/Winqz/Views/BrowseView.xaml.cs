using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Microsoft.Web.WebView2.Core;
using Winqz.Services;
using Winqz.ViewModels;

namespace Winqz.Views;

/// <summary>
/// roblox.com in a private browser profile that only lives while Winqz runs. Switching accounts clears the
/// browser's cookies and loads that account's saved login, so each account sees its own Roblox.
/// </summary>
public partial class BrowseView : UserControl
{
    private static CoreWebView2Environment? _env;
    public static string ProfileDir { get; } = Path.Combine(Path.GetTempPath(), "WinqzBrowse", Environment.ProcessId.ToString());

    private BrowseViewModel? _vm;
    private long? _signedInAs;

    public BrowseView()
    {
        InitializeComponent();
        SpinRotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(0, 360, TimeSpan.FromSeconds(0.9)) { RepeatBehavior = RepeatBehavior.Forever });
        Loaded += async (_, _) => await StartAsync();
        Unloaded += (_, _) => Detach();
    }

    private async Task StartAsync()
    {
        _vm = DataContext as BrowseViewModel;
        if (_vm == null) return;
        _vm.NavigateRequested += Navigate;
        _vm.BackRequested += Back;
        _vm.ForwardRequested += Forward;
        _vm.ReloadRequested += Reload;
        _vm.AccountChanged += SwitchAccount;

        if (_vm.Selected == null)
        {
            OverlayText.Text = "Add an account on the Accounts tab to browse Roblox as it.";
            return;
        }

        try
        {
            _env ??= await CoreWebView2Environment.CreateAsync(null, ProfileDir);
            await Web.EnsureCoreWebView2Async(_env);
            var s = Web.CoreWebView2.Settings;
            s.IsPasswordAutosaveEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            Web.CoreWebView2.NewWindowRequested += (_, e) => { e.Handled = true; Web.CoreWebView2.Navigate(e.Uri); };
            Web.CoreWebView2.NavigationCompleted += (_, _) =>
            {
                Overlay.Visibility = Visibility.Collapsed;
                if (_vm != null) _vm.CurrentUrl = Web.Source?.ToString() ?? _vm.CurrentUrl;
            };
            SignIn(_vm.Selected);
            Web.CoreWebView2.Navigate(_vm.CurrentUrl);
        }
        catch (Exception ex)
        {
            OverlayText.Text = "The built-in browser couldn't start: " + ex.Message;
            AppState.Current.LogError("Browse tab: browser couldn't start", ex, toast: false);
        }
    }

    /// <summary>Replaces the browser's Roblox login with this account's.</summary>
    private void SignIn(AccountItem account)
    {
        if (Web.CoreWebView2 == null || _vm == null) return;
        var cookies = Web.CoreWebView2.CookieManager;
        cookies.DeleteAllCookies();
        var value = _vm.CookieFor(account);
        if (value == null)
        {
            AppState.Current.Log($"Browse: couldn't read the saved login for {account.Username}", problem: true);
            return;
        }
        var c = cookies.CreateCookie(".ROBLOSECURITY", value, ".roblox.com", "/");
        c.IsSecure = true;
        c.IsHttpOnly = true;
        cookies.AddOrUpdateCookie(c);
        _signedInAs = account.UserId;
    }

    private void SwitchAccount(AccountItem account)
    {
        if (Web.CoreWebView2 == null || _signedInAs == account.UserId) return;
        Overlay.Visibility = Visibility.Visible;
        OverlayText.Text = $"Signing in as {account.Username}…";
        SignIn(account);
        Web.CoreWebView2.Navigate("https://www.roblox.com/home");
    }

    private void Navigate(string url)
    {
        if (Web.CoreWebView2 != null) Web.CoreWebView2.Navigate(url);
    }

    private void Back() { if (Web.CanGoBack) Web.GoBack(); }
    private void Forward() { if (Web.CanGoForward) Web.GoForward(); }
    private void Reload() => Web.Reload();

    private void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) _vm?.SearchCommand.Execute(null);
    }

    private void Detach()
    {
        if (_vm == null) return;
        _vm.NavigateRequested -= Navigate;
        _vm.BackRequested -= Back;
        _vm.ForwardRequested -= Forward;
        _vm.ReloadRequested -= Reload;
        _vm.AccountChanged -= SwitchAccount;
        _vm = null;
        try { Web.Dispose(); } catch { }
    }
}

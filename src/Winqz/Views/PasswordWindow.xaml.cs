using System.Windows;
using Winqz.Services;

namespace Winqz.Views;

public partial class PasswordWindow : Window
{
    public PasswordWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => First.Focus();
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        var pw = First.Password;
        string? error = null;
        if (pw.Length < 6) error = "Use at least 6 characters.";
        else if (pw != Second.Password) error = "The two passwords don't match.";
        if (error != null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }

        SaveButton.IsEnabled = false;
        SaveButton.Content = "Encrypting…";
        try
        {
            // Key derivation is deliberately slow; keep the window responsive.
            var state = AppState.Current;
            var accounts = state.Accounts.Select(a => a.Model).ToList();
            await Task.Run(() => state.Vault.SetPassword(pw, accounts));
            state.IsPasswordLocked = true;
            state.Notify("Password set", "Winqz will ask for it every time it opens.", ToastKind.Success);
            DialogResult = true;
        }
        catch (Exception ex)
        {
            ErrorText.Text = "Couldn't encrypt: " + ex.Message;
            ErrorText.Visibility = Visibility.Visible;
            SaveButton.IsEnabled = true;
            SaveButton.Content = "Lock with password";
        }
        finally
        {
            First.Clear();
            Second.Clear();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

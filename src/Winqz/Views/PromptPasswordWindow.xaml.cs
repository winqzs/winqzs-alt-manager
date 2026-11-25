using System.Windows;

namespace Winqz.Views;

/// <summary>Asks for a password (optionally twice). Read <see cref="Password"/> after ShowDialog returns true.</summary>
public partial class PromptPasswordWindow : Window
{
    private readonly bool _confirm;

    public string Password { get; private set; } = "";

    public PromptPasswordWindow(string heading, string message, string okText, bool confirm)
    {
        InitializeComponent();
        _confirm = confirm;
        Heading.Text = heading;
        Message.Text = message;
        OkButton.Content = okText;
        ConfirmPanel.Visibility = confirm ? Visibility.Visible : Visibility.Collapsed;
        Loaded += (_, _) => First.Focus();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        string? error = null;
        if (First.Password.Length < 6) error = "Use at least 6 characters.";
        else if (_confirm && First.Password != Second.Password) error = "The two passwords don't match.";
        if (error != null)
        {
            ErrorText.Text = error;
            ErrorText.Visibility = Visibility.Visible;
            return;
        }
        Password = First.Password;
        First.Clear();
        Second.Clear();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

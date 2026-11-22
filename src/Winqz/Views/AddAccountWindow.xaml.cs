using System.Windows;
using Winqz.Services;

namespace Winqz.Views;

public partial class AddAccountWindow : Window
{
    public AddAccountWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => CookieBox.Focus();
    }

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        AddButton.IsEnabled = false;
        AddButton.Content = "Checking…";
        ErrorText.Visibility = Visibility.Collapsed;

        var error = await AppState.Current.AddAccountAsync(CookieBox.Password);

        if (error == null)
        {
            CookieBox.Clear();
            DialogResult = true;
            return;
        }

        ErrorText.Text = error;
        ErrorText.Visibility = Visibility.Visible;
        AddButton.IsEnabled = true;
        AddButton.Content = "Check and add";
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => DialogResult = false;
}

using System.Windows;

namespace Winqz.Views;

/// <summary>Warns that closing Winqz also closes every Roblox window. ShowDialog returns true to close anyway.</summary>
public partial class CloseWarningWindow : Window
{
    public bool MinimizeInstead { get; private set; }

    public CloseWarningWindow(int windows)
    {
        InitializeComponent();
        Message.Text = windows switch
        {
            0 => "Closing Winqz will also close the Roblox windows that are starting, and cancel the launch queue.",
            1 => "Closing Winqz will also close your open Roblox window. Anything unsaved in that game may be lost.",
            _ => $"Closing Winqz will also close all {windows} of your open Roblox windows. Anything unsaved in those games may be lost.",
        };
        Loaded += (_, _) => KeepButton.Focus();
    }

    private void Close_Click(object sender, RoutedEventArgs e) => DialogResult = true;

    private void Minimize_Click(object sender, RoutedEventArgs e)
    {
        MinimizeInstead = true;
        DialogResult = false;
    }
}

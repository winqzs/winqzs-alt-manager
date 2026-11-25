using System.Windows;
using System.Windows.Controls;

namespace Winqz.Views;

public partial class MonitorView : UserControl
{
    public MonitorView() => InitializeComponent();

    /// <summary>Opens the button's "…" menu under it on a normal click.</summary>
    private void MoreButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { ContextMenu: { } menu } button) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.DataContext = button.DataContext;
        menu.IsOpen = true;
    }
}
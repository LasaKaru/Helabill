using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Helabill.App.ViewModels;

namespace Helabill.App.Views;

public partial class ClientListView : UserControl
{
    public ClientListView() => InitializeComponent();

    private ClientListViewModel? Vm => DataContext as ClientListViewModel;

    private static ClientRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as ClientRow;

    private static ClientRow? RowAt(MouseEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (source?.FindAncestor<ButtonBase>() is not null) return null;
        return source?.FindAncestor<ListBoxItem>()?.DataContext as ClientRow;
    }

    private void Rows_Click(object sender, MouseButtonEventArgs e)
    {
        if (RowAt(e) is { } row) Vm?.OpenCommand.Execute(row);
    }

    private void Rows_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: ClientRow row }) return;
        if (e.Key == Key.Enter) { Vm?.OpenCommand.Execute(row); e.Handled = true; }
        else if (e.Key == Key.Delete) { Vm?.DeleteCommand.Execute(row); e.Handled = true; }
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        var host = ((FrameworkElement)sender).FindAncestor<Grid>();
        if (host?.ContextMenu is not { } menu) return;
        menu.PlacementTarget = (UIElement)sender;
        menu.Placement = PlacementMode.Bottom;
        menu.DataContext = host.DataContext;
        menu.IsOpen = true;
    }

    private void Menu_Open(object sender, RoutedEventArgs e) => Vm?.OpenCommand.Execute(RowOf(sender));
    private void Menu_Edit(object sender, RoutedEventArgs e) => Vm?.EditCommand.Execute(RowOf(sender));
    private void Menu_NewInvoice(object sender, RoutedEventArgs e) => Vm?.NewInvoiceCommand.Execute(RowOf(sender));
    private void Menu_Delete(object sender, RoutedEventArgs e) => Vm?.DeleteCommand.Execute(RowOf(sender));

    /// <summary>Clicking the selected tag chip again clears the filter.</summary>
    private void Chip_PreviewMouseDown(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<ListBoxItem>() is { IsSelected: true } && Vm is not null)
        {
            Vm.SelectedTag = "";
            e.Handled = true;
        }
    }
}

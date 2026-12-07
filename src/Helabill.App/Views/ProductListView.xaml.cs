using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Helabill.App.ViewModels;

namespace Helabill.App.Views;

public partial class ProductListView : UserControl
{
    public ProductListView() => InitializeComponent();

    private ProductListViewModel? Vm => DataContext as ProductListViewModel;

    private static ProductRow? RowOf(object sender) => (sender as FrameworkElement)?.DataContext as ProductRow;

    private void Rows_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        var source = e.OriginalSource as DependencyObject;
        if (source?.FindAncestor<ButtonBase>() is not null) return;
        if (source?.FindAncestor<ListBoxItem>() is { DataContext: ProductRow row }) Vm?.EditCommand.Execute(row);
    }

    private void Rows_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: ProductRow row }) return;
        if (e.Key == Key.Enter) { Vm?.EditCommand.Execute(row); e.Handled = true; }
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

    private void Menu_Edit(object sender, RoutedEventArgs e) => Vm?.EditCommand.Execute(RowOf(sender));
    private void Menu_Duplicate(object sender, RoutedEventArgs e) => Vm?.DuplicateCommand.Execute(RowOf(sender));
    private void Menu_Archive(object sender, RoutedEventArgs e) => Vm?.ToggleArchiveCommand.Execute(RowOf(sender));
    private void Menu_Delete(object sender, RoutedEventArgs e) => Vm?.DeleteCommand.Execute(RowOf(sender));
}

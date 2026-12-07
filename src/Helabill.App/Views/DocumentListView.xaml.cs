using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Helabill.App.ViewModels;

namespace Helabill.App.Views;

public partial class DocumentListView : UserControl
{
    public DocumentListView() => InitializeComponent();

    private DocumentListViewModel? Vm => DataContext as DocumentListViewModel;

    private static bool IsInsideButton(MouseEventArgs e) =>
        (e.OriginalSource as DependencyObject)?.FindAncestor<ButtonBase>() is not null;

    private void Rows_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideButton(e)) return;
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<ListBoxItem>() is { DataContext: DocumentRow row })
            Vm?.OpenCommand.Execute(row);
    }

    private void Rows_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is not ListBox { SelectedItem: DocumentRow row }) return;
        switch (e.Key)
        {
            case Key.Enter:
                Vm?.OpenCommand.Execute(row);
                e.Handled = true;
                break;
            case Key.Delete:
                Vm?.DeleteCommand.Execute(row);
                e.Handled = true;
                break;
            case Key.Space:
                row.IsChecked = !row.IsChecked;
                e.Handled = true;
                break;
        }
    }

    private void Card_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: DocumentRow row }) Vm?.OpenCommand.Execute(row);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement button) return;
        var host = button.FindAncestor<Grid>();
        if (host?.ContextMenu is not { } menu) return;
        menu.PlacementTarget = host;
        menu.Placement = PlacementMode.Bottom;
        menu.HorizontalOffset = host.ActualWidth - 200;
        menu.IsOpen = true;
    }
}

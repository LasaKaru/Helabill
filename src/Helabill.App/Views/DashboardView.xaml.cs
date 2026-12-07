using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Helabill.App.ViewModels;
using Helabill.Core.Models;

namespace Helabill.App.Views;

public partial class DashboardView : UserControl
{
    public DashboardView() => InitializeComponent();

    private DashboardViewModel? Vm => DataContext as DashboardViewModel;

    private void Revenue_Click(object sender, MouseButtonEventArgs e) => Vm?.ViewReportsCommand.Execute(null);
    private void Outstanding_Click(object sender, MouseButtonEventArgs e) => Vm?.ViewOutstandingCommand.Execute(null);
    private void Overdue_Click(object sender, MouseButtonEventArgs e) => Vm?.ViewOverdueCommand.Execute(null);
    private void Year_Click(object sender, MouseButtonEventArgs e) => Vm?.ViewReportsCommand.Execute(null);

    private void Overdue_Item_Click(object sender, MouseButtonEventArgs e)
    {
        // Ignore clicks that land on the "Remind" button.
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<Button>() is not null) return;
        if (sender is FrameworkElement { DataContext: Document doc }) Vm?.OpenDocumentCommand.Execute(doc);
    }

    private void Activity_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: ActivityItem item }) Vm?.OpenActivityCommand.Execute(item);
    }
}

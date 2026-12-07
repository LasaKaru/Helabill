using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Helabill.App.ViewModels;

namespace Helabill.App.Views;

public partial class ClientDetailView : UserControl
{
    public ClientDetailView() => InitializeComponent();

    private void Doc_Click(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<ListBoxItem>() is { DataContext: DocumentRow row }
            && DataContext is ClientDetailViewModel vm)
            vm.OpenDocumentCommand.Execute(row);
    }
}

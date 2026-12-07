using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Helabill.App.Views.Dialogs;

public partial class PickDocumentDialog : UserControl
{
    public PickDocumentDialog() => InitializeComponent();

    private void List_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (DataContext is Helabill.App.ViewModels.Dialogs.PickDocumentDialogViewModel vm && List.SelectedItem is Helabill.Core.Models.Document doc)
            vm.ChooseCommand.Execute(doc);
    }
}

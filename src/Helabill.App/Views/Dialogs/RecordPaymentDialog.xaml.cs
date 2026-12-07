using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Helabill.App.Views.Dialogs;

public partial class RecordPaymentDialog : UserControl
{
    public RecordPaymentDialog() => InitializeComponent();

    /// <summary>Pushes a pending numeric edit (committed on focus loss) before the command runs.</summary>
    private void Commit_Click(object sender, RoutedEventArgs e)
    {
        if (Keyboard.FocusedElement is TextBox tb) tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }
}

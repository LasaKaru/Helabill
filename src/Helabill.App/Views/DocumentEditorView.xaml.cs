using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Helabill.App.ViewModels;
using Helabill.Core.Models;

namespace Helabill.App.Views;

public partial class DocumentEditorView : UserControl
{
    public DocumentEditorView()
    {
        InitializeComponent();
        PreviewKeyDown += OnPreviewKeyDown;
        SizeChanged += OnSizeChanged;
    }

    private const double NarrowWidth = 1200;
    private bool? _narrow;

    /// <summary>
    /// On narrow windows the live preview floats over the editor instead of squeezing the line items;
    /// it starts hidden there and the preview button brings it up.
    /// </summary>
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var narrow = ActualWidth < NarrowWidth;
        if (narrow == _narrow) return;
        var first = _narrow is null;
        _narrow = narrow;

        if (narrow)
        {
            Grid.SetColumn(PreviewPane, 0);
            Grid.SetColumnSpan(PreviewPane, 2);
            PreviewPane.HorizontalAlignment = HorizontalAlignment.Right;
            PreviewPane.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                BlurRadius = 30, ShadowDepth = 6, Direction = 270, Opacity = 0.25, Color = System.Windows.Media.Colors.Black,
            };
            if (Vm is { } vm && (first || vm.ShowPreview)) vm.ShowPreview = false;
        }
        else
        {
            Grid.SetColumn(PreviewPane, 1);
            Grid.SetColumnSpan(PreviewPane, 1);
            PreviewPane.Effect = null;
            if (Vm is { } vm && !first) vm.ShowPreview = true;
        }
    }

    private DocumentEditorViewModel? Vm => DataContext as DocumentEditorViewModel;

    /// <summary>Pushes the focused text box's pending edit into the view model (numeric fields commit on focus loss).</summary>
    private static void CommitFocusedField()
    {
        if (Keyboard.FocusedElement is TextBox tb)
            tb.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Vm is null || Keyboard.Modifiers != ModifierKeys.Control) return;
        switch (e.Key)
        {
            case Key.S:
                CommitFocusedField();
                Vm.SaveCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.P when !Vm.IsNew:
                CommitFocusedField();
                Vm.PrintCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.D when !Vm.IsNew:
                CommitFocusedField();
                Vm.DownloadPdfCommand.Execute(null);
                e.Handled = true;
                break;
            case Key.Enter when Vm.IsEditable:
                CommitFocusedField();
                Vm.AddLineCommand.Execute(null);
                FocusLastLine();
                e.Handled = true;
                break;
        }
    }

    private void FocusLastLine()
    {
        Dispatcher.BeginInvoke(() =>
        {
            var items = LinesList;
            if (items.Items.Count == 0) return;
            if (items.ItemContainerGenerator.ContainerFromIndex(items.Items.Count - 1) is DependencyObject container
                && container.FindDescendant<TextBox>() is { } box)
                box.Focus();
        }, System.Windows.Threading.DispatcherPriority.Loaded);
    }

    private void More_Click(object sender, RoutedEventArgs e) => OpenMenu((FrameworkElement)sender);

    private void LineMenu_Click(object sender, RoutedEventArgs e) => OpenMenu((FrameworkElement)sender);

    private static void OpenMenu(FrameworkElement button)
    {
        if (button.ContextMenu is not { } menu) return;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.DataContext = button.DataContext;
        menu.IsOpen = true;
    }

    private static LineItemViewModel? LineOf(object sender) => (sender as FrameworkElement)?.DataContext as LineItemViewModel;

    private void LineDetails_Click(object sender, RoutedEventArgs e) => Vm?.ToggleLineDetailsCommand.Execute(LineOf(sender));
    private void LineDuplicate_Click(object sender, RoutedEventArgs e) => Vm?.DuplicateLineCommand.Execute(LineOf(sender));
    private void LineUp_Click(object sender, RoutedEventArgs e) => Vm?.MoveLineUpCommand.Execute(LineOf(sender));
    private void LineDown_Click(object sender, RoutedEventArgs e) => Vm?.MoveLineDownCommand.Execute(LineOf(sender));
    private void LineRemove_Click(object sender, RoutedEventArgs e) => Vm?.RemoveLineCommand.Execute(LineOf(sender));

    // ---- product picker ------------------------------------------------------------------------------------

    private void ProductPopup_Opened(object? sender, EventArgs e) =>
        Dispatcher.BeginInvoke(() => { ProductSearch.Focus(); ProductSearch.SelectAll(); }, System.Windows.Threading.DispatcherPriority.Input);

    private void ProductSearch_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Down when ProductList.Items.Count > 0:
                ProductList.SelectedIndex = 0;
                (ProductList.ItemContainerGenerator.ContainerFromIndex(0) as ListBoxItem)?.Focus();
                e.Handled = true;
                break;
            case Key.Enter when ProductList.Items.Count > 0:
                Vm?.AddProductCommand.Execute(ProductList.Items[0]);
                e.Handled = true;
                break;
            case Key.Escape:
                if (Vm is not null) Vm.IsProductPickerOpen = false;
                e.Handled = true;
                break;
        }
    }

    private void ProductList_Click(object sender, MouseButtonEventArgs e)
    {
        if ((e.OriginalSource as DependencyObject)?.FindAncestor<ListBoxItem>() is { DataContext: Product product })
            Vm?.AddProductCommand.Execute(product);
    }

    private void ProductList_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && ProductList.SelectedItem is Product product)
        {
            Vm?.AddProductCommand.Execute(product);
            e.Handled = true;
        }
    }
}

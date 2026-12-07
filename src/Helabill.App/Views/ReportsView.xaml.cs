using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using Helabill.App.ViewModels;

namespace Helabill.App.Views;

/// <summary>Reports have dynamic columns, so the DataGrid columns are rebuilt from the result each time it changes.</summary>
public partial class ReportsView : UserControl
{
    private ReportsViewModel? _vm;
    private string[]? _totalsRow;

    public ReportsView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        Loaded += (_, _) => Attach(DataContext as ReportsViewModel);
        Unloaded += (_, _) => Attach(null);
    }

    private void OnDataContextChanged(object sender, DependencyPropertyChangedEventArgs e) => Attach(e.NewValue as ReportsViewModel);

    private void Attach(ReportsViewModel? vm)
    {
        if (_vm is not null) _vm.ResultChanged -= OnResultChanged;
        _vm = vm;
        if (_vm is not null)
        {
            _vm.ResultChanged += OnResultChanged;
            Rebuild();
        }
    }

    private void OnResultChanged(object? sender, EventArgs e) => Rebuild();

    private void Rebuild()
    {
        ReportGrid.Columns.Clear();
        ReportGrid.ItemsSource = null;
        var result = _vm?.Result;
        if (result is null) return;

        for (int i = 0; i < result.Columns.Count; i++)
        {
            var column = result.Columns[i];
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty, TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(TextBlock.VerticalAlignmentProperty, VerticalAlignment.Center));
            if (column.Numeric) style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));

            var headerStyle = new Style(typeof(System.Windows.Controls.Primitives.DataGridColumnHeader), (Style)FindResource("Hb.DataGridColumnHeader"));
            if (column.Numeric) headerStyle.Setters.Add(new Setter(HorizontalContentAlignmentProperty, HorizontalAlignment.Right));

            ReportGrid.Columns.Add(new DataGridTextColumn
            {
                Header = column.Header,
                Binding = new Binding($"[{i}]"),
                ElementStyle = style,
                HeaderStyle = headerStyle,
                Width = i == 0 || (!column.Numeric && i == 1) ? new DataGridLength(1, DataGridLengthUnitType.Star) : DataGridLength.Auto,
                MinWidth = column.Numeric ? 110 : 90,
            });
        }

        var items = new List<string[]>(result.Rows);
        _totalsRow = result.Totals;
        if (_totalsRow is not null) items.Add(_totalsRow);
        ReportGrid.ItemsSource = items;
    }

    private void Grid_LoadingRow(object? sender, DataGridRowEventArgs e)
    {
        var isTotal = ReferenceEquals(e.Row.Item, _totalsRow);
        e.Row.FontWeight = isTotal ? FontWeights.Bold : FontWeights.Normal;
        if (isTotal) e.Row.SetResourceReference(BackgroundProperty, "Hb.SurfaceAlt");
        else e.Row.ClearValue(BackgroundProperty);
    }
}

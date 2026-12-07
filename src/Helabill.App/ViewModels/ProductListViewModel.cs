using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Data;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Helabill.App.ViewModels.Dialogs;
using Helabill.Core.Data;
using Helabill.Core.Models;

namespace Helabill.App.ViewModels;

public sealed record ProductRow(Product Product, string PriceText, string TaxText);

public sealed partial class ProductListViewModel : PageViewModel
{
    private readonly PageContext _ctx;
    private readonly ProductRepository _products;
    private readonly TaxRateRepository _taxRates;
    private readonly ObservableCollection<ProductRow> _rows = new();
    private List<TaxRate> _taxes = new();

    public ProductListViewModel(PageContext ctx, ProductRepository products, TaxRateRepository taxRates)
    {
        _ctx = ctx;
        _products = products;
        _taxRates = taxRates;
        RowsView = CollectionViewSource.GetDefaultView(_rows);
        RowsView.Filter = o => o is ProductRow r && Matches(r);
    }

    public override string Title => "Products & services";
    public override NavSection Section => NavSection.Products;

    public ICollectionView RowsView { get; }
    public ObservableCollection<string> Categories { get; } = new();

    [ObservableProperty] private string _searchText = "";
    [ObservableProperty] private string? _selectedCategory;
    [ObservableProperty] private bool _showArchived;
    [ObservableProperty] private bool _hasAny;
    [ObservableProperty] private bool _hasVisible = true;
    [ObservableProperty] private int _activeCount;
    [ObservableProperty] private int _archivedCount;

    partial void OnSearchTextChanged(string value) => Refresh();
    partial void OnSelectedCategoryChanged(string? value) => Refresh();
    partial void OnShowArchivedChanged(bool value) => Refresh();

    private bool Matches(ProductRow r)
    {
        var p = r.Product;
        if (p.IsArchived != ShowArchived) return false;
        if (!string.IsNullOrEmpty(SelectedCategory) && !string.Equals(p.Category, SelectedCategory, StringComparison.OrdinalIgnoreCase)) return false;
        var q = SearchText.Trim();
        return q.Length == 0
               || p.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
               || (p.Description?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false)
               || (p.Category?.Contains(q, StringComparison.OrdinalIgnoreCase) ?? false);
    }

    private void Refresh()
    {
        RowsView.Refresh();
        HasVisible = !RowsView.IsEmpty;
    }

    public override async Task OnNavigatedToAsync(object? parameter)
    {
        _ctx.State.DataChanged += OnDataChanged;
        await LoadAsync();
    }

    public override void OnNavigatedFrom() => _ctx.State.DataChanged -= OnDataChanged;

    private async void OnDataChanged(object? sender, EventArgs e) => await LoadAsync();

    private async Task LoadAsync()
    {
        var businessId = _ctx.State.BusinessId;
        var currency = _ctx.State.Business.DefaultCurrency;
        var (products, taxes) = await Task.Run(() => (_products.GetAll(businessId), _taxRates.GetAll(businessId)));
        _taxes = taxes;

        _rows.Clear();
        foreach (var p in products)
        {
            var tax = taxes.FirstOrDefault(t => t.Id == p.TaxRateId);
            _rows.Add(new ProductRow(p, Currencies.FormatMoney(p.UnitPrice, currency) + (string.IsNullOrWhiteSpace(p.Unit) ? "" : $" / {p.Unit}"),
                tax?.Display ?? "No tax"));
        }

        var selected = SelectedCategory;
        Categories.Clear();
        Categories.Add("");
        foreach (var c in products.Select(p => p.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c))
            Categories.Add(c!);
        SelectedCategory = selected is not null && Categories.Contains(selected) ? selected : "";

        HasAny = _rows.Count > 0;
        ActiveCount = products.Count(p => !p.IsArchived);
        ArchivedCount = products.Count(p => p.IsArchived);
        Refresh();
    }

    private ProductEditorDialogViewModel Editor(Product p) =>
        new(p, _taxes, _rows.Select(r => r.Product.Category ?? ""), _ctx.State.Business.DefaultCurrency);

    [RelayCommand]
    private async Task Add()
    {
        var dialog = Editor(new Product { BusinessId = _ctx.State.BusinessId, TaxRateId = _taxes.FirstOrDefault(t => t.IsDefault)?.Id });
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return;
        if (_ctx.Try(() => _products.Save(dialog.Result)))
        {
            _ctx.Toasts.Success($"{dialog.Result.Name} added to your library");
            _ctx.State.NotifyDataChanged();
        }
    }

    [RelayCommand]
    private async Task Edit(ProductRow? row)
    {
        if (row is null) return;
        var dialog = Editor(row.Product);
        if (!await _ctx.Dialogs.ShowAsync(dialog)) return;
        if (_ctx.Try(() => _products.Save(dialog.Result)))
        {
            _ctx.Toasts.Success("Item updated");
            _ctx.State.NotifyDataChanged();
        }
    }

    [RelayCommand]
    private void Duplicate(ProductRow? row)
    {
        if (row is null) return;
        var copy = row.Product.Clone();
        copy.Id = 0;
        copy.Name += " (copy)";
        copy.CreatedAt = DateTime.UtcNow;
        if (_ctx.Try(() => _products.Save(copy)))
        {
            _ctx.Toasts.Success($"Created {copy.Name}");
            _ctx.State.NotifyDataChanged();
        }
    }

    [RelayCommand]
    private void ToggleArchive(ProductRow? row)
    {
        if (row is null) return;
        var archive = !row.Product.IsArchived;
        if (!_ctx.Try(() => _products.SetArchived(row.Product.Id, archive))) return;
        _ctx.State.NotifyDataChanged();
        _ctx.Toasts.WithUndo(archive ? $"Archived {row.Product.Name}" : $"Restored {row.Product.Name}", () =>
        {
            _products.SetArchived(row.Product.Id, !archive);
            _ctx.State.NotifyDataChanged();
        });
    }

    [RelayCommand]
    private async Task Delete(ProductRow? row)
    {
        if (row is null) return;
        if (!await _ctx.Dialogs.ConfirmAsync($"Delete {row.Product.Name}?",
                "Existing invoices keep their line items. You can undo this right after.", "Delete", destructive: true)) return;
        if (!_ctx.Try(() => _products.SetDeleted(row.Product.Id, true))) return;
        _ctx.State.NotifyDataChanged();
        _ctx.Toasts.WithUndo($"Deleted {row.Product.Name}", () =>
        {
            _products.SetDeleted(row.Product.Id, false);
            _ctx.State.NotifyDataChanged();
        });
    }
}

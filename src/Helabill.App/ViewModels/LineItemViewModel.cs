using CommunityToolkit.Mvvm.ComponentModel;
using Helabill.App.ViewModels.Dialogs;
using Helabill.Core.Models;
using Helabill.Core.Services;

namespace Helabill.App.ViewModels;

/// <summary>Editable line in the invoice/estimate editor.</summary>
public sealed partial class LineItemViewModel : ObservableObject
{
    private readonly Action _changed;
    private readonly Func<(bool inclusive, string currency)> _context;

    public LineItemViewModel(LineItem line, IReadOnlyList<TaxOption> taxOptions, Action changed, Func<(bool, string)> context)
    {
        _changed = changed;
        _context = context;
        TaxOptions = taxOptions;
        ProductId = line.ProductId;
        _description = line.Description;
        _details = line.Details ?? "";
        _quantity = line.Quantity;
        _unit = line.Unit ?? "";
        _unitPrice = line.UnitPrice;
        _discountPercent = line.DiscountPercent;
        _tax = taxOptions.FirstOrDefault(t => t.Rate == line.TaxRate && string.Equals(t.Name, line.TaxName, StringComparison.OrdinalIgnoreCase))
               ?? (line.TaxRate == 0 ? TaxOption.None : new TaxOption($"{line.TaxName} ({line.TaxRate:0.##}%)", line.TaxName, line.TaxRate, null));
        _showDetails = !string.IsNullOrWhiteSpace(line.Details);
    }

    public IReadOnlyList<TaxOption> TaxOptions { get; }
    public long? ProductId { get; }

    [ObservableProperty] private string _description;
    [ObservableProperty] private string _details;
    [ObservableProperty] private decimal _quantity;
    [ObservableProperty] private string _unit;
    [ObservableProperty] private decimal _unitPrice;
    [ObservableProperty] private decimal _discountPercent;
    [ObservableProperty] private TaxOption _tax;
    [ObservableProperty] private bool _showDetails;
    [ObservableProperty] private int _index;

    public string AmountText
    {
        get
        {
            var (inclusive, currency) = _context();
            return Currencies.FormatMoney(DocumentCalculator.CalculateLine(ToModel(), inclusive, currency).Net, currency);
        }
    }

    partial void OnDescriptionChanged(string value) => _changed();
    partial void OnDetailsChanged(string value) => _changed();
    partial void OnUnitChanged(string value) => _changed();
    partial void OnQuantityChanged(decimal value) => Changed();
    partial void OnUnitPriceChanged(decimal value) => Changed();
    partial void OnDiscountPercentChanged(decimal value) => Changed();
    partial void OnTaxChanged(TaxOption value) => Changed();

    private void Changed()
    {
        OnPropertyChanged(nameof(AmountText));
        _changed();
    }

    public void RefreshAmount() => OnPropertyChanged(nameof(AmountText));

    public LineItem ToModel() => new()
    {
        ProductId = ProductId,
        Description = Description?.Trim() ?? "",
        Details = string.IsNullOrWhiteSpace(Details) ? null : Details.Trim(),
        Quantity = Quantity,
        Unit = string.IsNullOrWhiteSpace(Unit) ? null : Unit.Trim(),
        UnitPrice = UnitPrice,
        DiscountPercent = Math.Clamp(DiscountPercent, 0, 100),
        TaxName = Tax.Name,
        TaxRate = Tax.Rate,
    };
}

using Helabill.Core.Models;
using Helabill.Core.Services;

namespace Helabill.Core.Tests;

public class CalculatorTests
{
    private static LineItem Line(decimal qty, decimal price, decimal tax = 0, decimal disc = 0, string taxName = "VAT") =>
        new() { Description = "x", Quantity = qty, UnitPrice = price, TaxRate = tax, TaxName = tax == 0 ? null : taxName, DiscountPercent = disc };

    [Fact]
    public void Exclusive_tax_is_added_on_top()
    {
        var t = DocumentCalculator.Calculate(new[] { Line(2, 100, 18) }, DiscountType.Percent, 0, false, "LKR");
        Assert.Equal(200m, t.Subtotal);
        Assert.Equal(36m, t.Tax);
        Assert.Equal(236m, t.Total);
    }

    [Fact]
    public void Inclusive_tax_is_extracted_from_price()
    {
        var t = DocumentCalculator.Calculate(new[] { Line(1, 118, 18) }, DiscountType.Percent, 0, true, "LKR");
        Assert.Equal(118m, t.Total);
        Assert.Equal(18m, t.Tax);
        Assert.Equal(100m, t.TaxableAmount);
    }

    [Fact]
    public void Line_discount_then_document_percent_discount()
    {
        // 10 × 50 = 500, -10% line = 450, -20% doc = 360, +10% tax = 396
        var t = DocumentCalculator.Calculate(new[] { Line(10, 50, 10, 10) }, DiscountType.Percent, 20, false, "USD");
        Assert.Equal(450m, t.Subtotal);
        Assert.Equal(90m, t.Discount);
        Assert.Equal(36m, t.Tax);
        Assert.Equal(396m, t.Total);
    }

    [Fact]
    public void Fixed_discount_is_spread_and_parts_add_up()
    {
        var lines = new[] { Line(1, 33.33m, 18), Line(1, 33.33m, 0), Line(1, 33.34m, 8, taxName: "Other") };
        var t = DocumentCalculator.Calculate(lines, DiscountType.Fixed, 10, false, "USD");
        Assert.Equal(100m, t.Subtotal);
        Assert.Equal(10m, t.Discount);
        Assert.Equal(t.TaxableAmount + t.Tax, t.Total);
        Assert.Equal(90m, t.TaxableAmount);
        Assert.Equal(2, t.Taxes.Count);
    }

    [Fact]
    public void Fixed_discount_is_capped_at_subtotal()
    {
        var t = DocumentCalculator.Calculate(new[] { Line(1, 40) }, DiscountType.Fixed, 100, false, "USD");
        Assert.Equal(40m, t.Discount);
        Assert.Equal(0m, t.Total);
    }

    [Fact]
    public void Zero_decimal_currency_rounds_to_whole_units()
    {
        var t = DocumentCalculator.Calculate(new[] { Line(3, 333.5m, 10) }, DiscountType.Percent, 0, false, "JPY");
        Assert.Equal(1001m, t.Subtotal); // 1000.5 rounds away from zero
        Assert.Equal(100m, t.Tax);
    }

    [Fact]
    public void Balance_due_never_negative()
    {
        var t = DocumentCalculator.Calculate(new[] { Line(1, 100) }, DiscountType.Percent, 0, false, "USD", paid: 150);
        Assert.Equal(0m, t.BalanceDue);
    }

    [Theory]
    [InlineData(1234.5, "USD", "$1,234.50")]
    [InlineData(1234.5, "LKR", "Rs 1,234.50")]
    [InlineData(-20, "EUR", "-€20.00")]
    [InlineData(1500, "JPY", "¥1,500")]
    public void Money_formatting(decimal amount, string currency, string expected) =>
        Assert.Equal(expected, Currencies.FormatMoney(amount, currency));

    [Fact]
    public void Compact_formatting() => Assert.Equal("Rs 1.3M", Currencies.FormatCompact(1_250_000m, "LKR"));
}

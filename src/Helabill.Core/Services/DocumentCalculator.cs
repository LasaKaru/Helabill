using Helabill.Core.Models;

namespace Helabill.Core.Services;

public sealed record LineTotals(decimal Gross, decimal LineDiscount, decimal Net, decimal Tax, decimal Total);

public sealed record TaxBreakdown(string Name, decimal Rate, decimal TaxableAmount, decimal TaxAmount)
{
    public string Label => $"{Name} ({Rate:0.##}%)";
}

public sealed record DocumentTotals(
    decimal Subtotal,
    decimal Discount,
    decimal TaxableAmount,
    decimal Tax,
    decimal Total,
    decimal Paid,
    IReadOnlyList<TaxBreakdown> Taxes)
{
    public decimal BalanceDue => Math.Max(0, Total - Paid);
    public static DocumentTotals Empty { get; } = new(0, 0, 0, 0, 0, 0, Array.Empty<TaxBreakdown>());
}

/// <summary>
/// All money math lives here so the editor preview, the PDF and the database always agree.
///
/// Order of operations:
///   1. line gross = qty × unit price
///   2. line discount (percent of gross)
///   3. document discount (percent, or a fixed amount spread across lines pro-rata)
///   4. tax per line on the discounted net — exclusive (added on top) or inclusive (extracted from the price)
/// </summary>
public static class DocumentCalculator
{
    public static LineTotals CalculateLine(LineItem line, bool taxInclusive, string currency)
    {
        var gross = Currencies.Round(line.Quantity * line.UnitPrice, currency);
        var discountPct = Math.Clamp(line.DiscountPercent, 0, 100);
        var lineDiscount = Currencies.Round(gross * discountPct / 100m, currency);
        var net = gross - lineDiscount;
        var (tax, total) = ApplyTax(net, line.TaxRate, taxInclusive, currency);
        return new LineTotals(gross, lineDiscount, net, tax, total);
    }

    public static DocumentTotals Calculate(Document doc) =>
        Calculate(doc.Lines, doc.DiscountType, doc.DiscountValue, doc.TaxInclusive, doc.Currency,
            doc.Payments.Count > 0 ? doc.Payments.Sum(p => p.Amount) : doc.AmountPaid);

    public static DocumentTotals Calculate(
        IReadOnlyList<LineItem> lines,
        DiscountType discountType,
        decimal discountValue,
        bool taxInclusive,
        string currency,
        decimal paid = 0)
    {
        if (lines.Count == 0)
            return DocumentTotals.Empty with { Paid = paid };

        var nets = lines.Select(l => CalculateLine(l, false, currency).Net).ToArray();
        var subtotal = nets.Sum();

        // Document level discount, capped to the subtotal.
        decimal discount = discountType == DiscountType.Percent
            ? Currencies.Round(subtotal * Math.Clamp(discountValue, 0, 100) / 100m, currency)
            : Math.Min(Math.Max(discountValue, 0), Math.Max(subtotal, 0));
        discount = Currencies.Round(discount, currency);

        // Spread the discount pro-rata; the last line absorbs rounding so the parts add up exactly.
        var allocated = new decimal[lines.Count];
        if (discount != 0 && subtotal != 0)
        {
            decimal running = 0;
            int lastNonZero = Array.FindLastIndex(nets, n => n != 0);
            for (int i = 0; i < nets.Length; i++)
            {
                if (i == lastNonZero)
                {
                    allocated[i] = discount - running;
                    break;
                }
                allocated[i] = Currencies.Round(discount * nets[i] / subtotal, currency);
                running += allocated[i];
            }
        }

        var taxes = new Dictionary<(string, decimal), (decimal taxable, decimal tax)>();
        decimal taxTotal = 0, grand = 0, taxableTotal = 0;

        for (int i = 0; i < lines.Count; i++)
        {
            var net = nets[i] - allocated[i];
            var line = lines[i];
            var (tax, total) = ApplyTax(net, line.TaxRate, taxInclusive, currency);
            taxTotal += tax;
            grand += total;
            var taxable = taxInclusive ? net - tax : net;
            taxableTotal += taxable;

            if (line.TaxRate != 0)
            {
                var key = (string.IsNullOrWhiteSpace(line.TaxName) ? "Tax" : line.TaxName!.Trim(), line.TaxRate);
                taxes.TryGetValue(key, out var acc);
                taxes[key] = (acc.taxable + taxable, acc.tax + tax);
            }
        }

        var breakdown = taxes
            .Select(kv => new TaxBreakdown(kv.Key.Item1, kv.Key.Item2, kv.Value.taxable, kv.Value.tax))
            .OrderBy(t => t.Name).ThenBy(t => t.Rate)
            .ToList();

        return new DocumentTotals(subtotal, discount, taxableTotal, taxTotal, grand, paid, breakdown);
    }

    private static (decimal tax, decimal total) ApplyTax(decimal net, decimal ratePercent, bool inclusive, string currency)
    {
        if (ratePercent == 0) return (0, net);
        var rate = ratePercent / 100m;
        if (inclusive)
        {
            var tax = Currencies.Round(net - net / (1 + rate), currency);
            return (tax, net);
        }
        else
        {
            var tax = Currencies.Round(net * rate, currency);
            return (tax, net + tax);
        }
    }

    /// <summary>Applies cached totals onto the document so it can be stored and listed cheaply.</summary>
    public static DocumentTotals ApplyTotals(Document doc)
    {
        var totals = Calculate(doc);
        doc.Subtotal = totals.Subtotal;
        doc.TaxTotal = totals.Tax;
        doc.Total = totals.Total;
        doc.AmountPaid = totals.Paid;
        return totals;
    }
}

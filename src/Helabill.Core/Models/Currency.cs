using System.Globalization;

namespace Helabill.Core.Models;

public sealed record CurrencyInfo(string Code, string Symbol, string Name, int Decimals = 2)
{
    public string Display => $"{Code} — {Name}";
    public override string ToString() => Display;
}

public static class Currencies
{
    private static readonly NumberFormatInfo Format = new()
    {
        NumberDecimalSeparator = ".",
        NumberGroupSeparator = ",",
        NegativeSign = "-",
    };

    public static IReadOnlyList<CurrencyInfo> All { get; } = new[]
    {
        new CurrencyInfo("LKR", "Rs", "Sri Lankan Rupee"),
        new CurrencyInfo("USD", "$", "US Dollar"),
        new CurrencyInfo("EUR", "€", "Euro"),
        new CurrencyInfo("GBP", "£", "British Pound"),
        new CurrencyInfo("INR", "₹", "Indian Rupee"),
        new CurrencyInfo("AUD", "A$", "Australian Dollar"),
        new CurrencyInfo("CAD", "C$", "Canadian Dollar"),
        new CurrencyInfo("NZD", "NZ$", "New Zealand Dollar"),
        new CurrencyInfo("SGD", "S$", "Singapore Dollar"),
        new CurrencyInfo("AED", "AED", "UAE Dirham"),
        new CurrencyInfo("SAR", "SAR", "Saudi Riyal"),
        new CurrencyInfo("QAR", "QAR", "Qatari Riyal"),
        new CurrencyInfo("MYR", "RM", "Malaysian Ringgit"),
        new CurrencyInfo("THB", "฿", "Thai Baht"),
        new CurrencyInfo("JPY", "¥", "Japanese Yen", 0),
        new CurrencyInfo("CNY", "CN¥", "Chinese Yuan"),
        new CurrencyInfo("CHF", "CHF", "Swiss Franc"),
        new CurrencyInfo("SEK", "kr", "Swedish Krona"),
        new CurrencyInfo("ZAR", "R", "South African Rand"),
        new CurrencyInfo("MVR", "Rf", "Maldivian Rufiyaa"),
        new CurrencyInfo("PKR", "Rs", "Pakistani Rupee"),
        new CurrencyInfo("BDT", "৳", "Bangladeshi Taka"),
    };

    public static CurrencyInfo Get(string? code) =>
        All.FirstOrDefault(c => string.Equals(c.Code, code, StringComparison.OrdinalIgnoreCase))
        ?? new CurrencyInfo(string.IsNullOrWhiteSpace(code) ? "USD" : code.ToUpperInvariant(), code ?? "$", code ?? "Currency");

    public static decimal Round(decimal amount, string? code) =>
        Math.Round(amount, Get(code).Decimals, MidpointRounding.AwayFromZero);

    /// <summary>Formats an amount as e.g. "Rs 12,500.00" or "$1,200.00".</summary>
    public static string FormatMoney(decimal amount, string? code)
    {
        var c = Get(code);
        var number = Math.Abs(amount).ToString("N" + c.Decimals, Format);
        var sign = amount < 0 ? "-" : "";
        var separator = c.Symbol.Length > 1 && char.IsLetter(c.Symbol[^1]) ? " " : "";
        return $"{sign}{c.Symbol}{separator}{number}";
    }

    /// <summary>Compact format for dashboards: "Rs 1.2M", "$45.3K".</summary>
    public static string FormatCompact(decimal amount, string? code)
    {
        var c = Get(code);
        var abs = Math.Abs(amount);
        string number = abs switch
        {
            >= 1_000_000_000m => (abs / 1_000_000_000m).ToString("0.#", Format) + "B",
            >= 1_000_000m => (abs / 1_000_000m).ToString("0.#", Format) + "M",
            >= 10_000m => (abs / 1_000m).ToString("0.#", Format) + "K",
            _ => abs.ToString("N" + c.Decimals, Format),
        };
        var separator = c.Symbol.Length > 1 && char.IsLetter(c.Symbol[^1]) ? " " : "";
        return $"{(amount < 0 ? "-" : "")}{c.Symbol}{separator}{number}";
    }
}

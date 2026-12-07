using System.Collections;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Helabill.Core.Models;

namespace Helabill.App.Converters;

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public bool UseHidden { get; set; }

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var flag = value switch
        {
            bool b => b,
            int i => i != 0,
            long l => l != 0,
            string s => !string.IsNullOrWhiteSpace(s),
            ICollection c => c.Count > 0,
            null => false,
            _ => true,
        };
        if (Invert) flag = !flag;
        return flag ? Visibility.Visible : UseHidden ? Visibility.Hidden : Visibility.Collapsed;
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is Visibility v && (v == Visibility.Visible) != Invert;
}

public sealed class InverseBoolConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not true;
}

/// <summary>Equality → bool (for radio-style toggles bound to enums). ConvertBack returns the parameter when checked.</summary>
public sealed class EqualsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is null || parameter is null) return false;
        if (value.GetType().IsEnum && parameter is string s)
            return string.Equals(value.ToString(), s, StringComparison.OrdinalIgnoreCase);
        return Equals(value.ToString(), parameter.ToString());
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is true && parameter is string s && targetType.IsEnum) return Enum.Parse(targetType, s);
        if (value is true && parameter is string s2 && Nullable.GetUnderlyingType(targetType) is { IsEnum: true } t) return Enum.Parse(t, s2);
        return Binding.DoNothing;
    }
}

public sealed class EqualsToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var eq = value is not null && parameter is not null && string.Equals(value.ToString(), parameter.ToString(), StringComparison.OrdinalIgnoreCase);
        return eq != Invert ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>DateOnly ⇄ DateTime for DatePicker.</summary>
public sealed class DateOnlyConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        DateOnly d => d.ToDateTime(TimeOnly.MinValue),
        _ => null,
    };

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        DateTime dt => DateOnly.FromDateTime(dt),
        _ => Nullable.GetUnderlyingType(targetType) is not null ? null : DateOnly.FromDateTime(DateTime.Today),
    };
}

public sealed class DateTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var format = parameter as string ?? "dd MMM yyyy";
        return value switch
        {
            DateOnly d => d.ToString(format, CultureInfo.InvariantCulture),
            DateTime dt => dt.ToLocalTime().ToString(format, CultureInfo.InvariantCulture),
            _ => "—",
        };
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>"2 hours ago" style timestamps for activity feeds.</summary>
public sealed class RelativeTimeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not DateTime dt) return "";
        var span = DateTime.UtcNow - dt.ToUniversalTime();
        return span.TotalSeconds switch
        {
            < 60 => "just now",
            < 3600 => $"{(int)span.TotalMinutes} min ago",
            < 86400 => $"{(int)span.TotalHours} h ago",
            < 172800 => "yesterday",
            < 604800 => $"{(int)span.TotalDays} days ago",
            _ => dt.ToLocalTime().ToString("dd MMM yyyy", CultureInfo.InvariantCulture),
        };
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>MultiBinding: [amount, currency] → formatted money.</summary>
public sealed class MoneyConverter : IMultiValueConverter, IValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not decimal amount) return "";
        var currency = values[1] as string;
        return parameter as string == "compact" ? Currencies.FormatCompact(amount, currency) : Currencies.FormatMoney(amount, currency);
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is decimal d ? Currencies.FormatMoney(d, parameter as string) : "";

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Decimal ⇄ text that tolerates partial input ("12.", "", "1,200") without fighting the user's typing.</summary>
public sealed class DecimalTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        decimal d => d.ToString(parameter as string ?? "0.##", CultureInfo.InvariantCulture),
        _ => "",
    };

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var s = (value as string ?? "").Replace(",", "").Trim();
        if (s.Length == 0) return 0m;
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var d)
            ? d
            : DependencyProperty.UnsetValue; // keeps the validation error visible
    }
}

public sealed class StatusToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is DocumentStatus s ? s.ToDisplay() : value?.ToString() ?? "";
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class PaymentMethodTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is PaymentMethod m ? m.ToDisplay() : value?.ToString() ?? "";
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class BytesToImageConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not byte[] { Length: > 0 } bytes) return null;
        try { return Services.PrintService.LoadImage(bytes); }
        catch { return null; }
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is Color c) return new SolidColorBrush(c);
        var color = Services.ThemeService.TryParseColor(value as string) ?? Colors.Gray;
        return new SolidColorBrush(color);
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Initials for avatar circles: "Nimal Perera" → "NP".</summary>
public sealed class InitialsConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var parts = (value as string ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(p => char.IsLetterOrDigit(p[0])).ToArray();
        return parts.Length switch
        {
            0 => "?",
            1 => parts[0][..1].ToUpperInvariant(),
            _ => (parts[0][..1] + parts[^1][..1]).ToUpperInvariant(),
        };
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Deterministic pleasant color for avatars based on a name.</summary>
public sealed class NameToColorConverter : IValueConverter
{
    private static readonly string[] Palette = { "#4F46E5", "#0891B2", "#059669", "#D97706", "#DB2777", "#7C3AED", "#2563EB", "#DC2626", "#65A30D", "#0D9488" };

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var name = value as string ?? "";
        var hash = 17;
        foreach (var ch in name) hash = unchecked(hash * 31 + ch);
        var color = (Color)ColorConverter.ConvertFromString(Palette[Math.Abs(hash % Palette.Length)]);
        return new SolidColorBrush(color);
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>double ratio (0..1) → star GridLength, for simple bar charts.</summary>
public sealed class RatioToStarConverter : IValueConverter
{
    public bool Remaining { get; set; }
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var r = value is double d ? Math.Clamp(d, 0, 1) : 0;
        return new GridLength(Remaining ? 1 - r : r, GridUnitType.Star);
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

public sealed class FileSizeConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var size = value is long l ? l : 0;
        return size switch
        {
            < 1024 => $"{size} B",
            < 1024 * 1024 => $"{size / 1024.0:0.#} KB",
            _ => $"{size / 1024.0 / 1024.0:0.#} MB",
        };
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>MultiBinding: true when all values are equal (compared as strings, case-insensitive).</summary>
public sealed class MultiEqualsConverter : IMultiValueConverter
{
    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values.Length < 2) return false;
        var first = values[0]?.ToString();
        var eq = values.Skip(1).All(v => string.Equals(v?.ToString(), first, StringComparison.OrdinalIgnoreCase));
        return targetType == typeof(Visibility) ? (eq ? Visibility.Visible : Visibility.Collapsed) : eq;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>True when the value is not null (e.g. enable "Continue" once something is selected).</summary>
public sealed class NotNullConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is not null;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

/// <summary>Negates a Thickness. TextBoxBase already applies its Padding inside PART_ContentHost, so templates
/// that also wrap the host in a padded panel use this to cancel the second application.</summary>
public sealed class NegateThicknessConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is Thickness t ? new Thickness(-t.Left, -t.Top, -t.Right, -t.Bottom) : new Thickness();
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => Binding.DoNothing;
}

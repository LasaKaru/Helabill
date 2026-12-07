using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Animation;
using Helabill.Core.Models;

namespace Helabill.App.Controls;

public enum CountUpFormat
{
    Money,
    MoneyCompact,
    Integer,
    Percent,
}

/// <summary>A TextBlock that counts up to its value with an ease-out curve (dashboard numbers).</summary>
public sealed class CountUpText : TextBlock
{
    public static readonly DependencyProperty ValueProperty = DependencyProperty.Register(
        nameof(Value), typeof(decimal), typeof(CountUpText),
        new PropertyMetadata(0m, (d, e) => ((CountUpText)d).Animate((decimal)e.OldValue, (decimal)e.NewValue)));

    public decimal Value
    {
        get => (decimal)GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public static readonly DependencyProperty CurrencyProperty = DependencyProperty.Register(
        nameof(Currency), typeof(string), typeof(CountUpText), new PropertyMetadata("LKR", (d, _) => ((CountUpText)d).Render()));

    public string Currency
    {
        get => (string)GetValue(CurrencyProperty);
        set => SetValue(CurrencyProperty, value);
    }

    public static readonly DependencyProperty FormatProperty = DependencyProperty.Register(
        nameof(Format), typeof(CountUpFormat), typeof(CountUpText), new PropertyMetadata(CountUpFormat.Money, (d, _) => ((CountUpText)d).Render()));

    public CountUpFormat Format
    {
        get => (CountUpFormat)GetValue(FormatProperty);
        set => SetValue(FormatProperty, value);
    }

    private static readonly DependencyProperty ProgressProperty = DependencyProperty.Register(
        "Progress", typeof(double), typeof(CountUpText), new PropertyMetadata(1.0, (d, _) => ((CountUpText)d).Render()));

    private decimal _from;
    private decimal _to;

    public CountUpText() => Render();

    private void Animate(decimal from, decimal to)
    {
        _from = IsLoaded ? from : 0;
        _to = to;
        var duration = TimeSpan.FromMilliseconds(Math.Clamp(500 + (double)Math.Log10((double)Math.Abs(to - _from) + 1) * 90, 500, 1100));
        BeginAnimation(ProgressProperty, new DoubleAnimation(0, 1, duration)
        {
            EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut },
        });
    }

    private void Render()
    {
        var p = (decimal)(double)GetValue(ProgressProperty);
        var value = p >= 1 ? _to : _from + (_to - _from) * p;
        Text = Format switch
        {
            CountUpFormat.Money => Currencies.FormatMoney(Currencies.Round(value, Currency), Currency),
            CountUpFormat.MoneyCompact => Currencies.FormatCompact(value, Currency),
            CountUpFormat.Integer => Math.Round(value).ToString("N0", CultureInfo.InvariantCulture),
            CountUpFormat.Percent => value.ToString("0.#", CultureInfo.InvariantCulture) + "%",
            _ => value.ToString(CultureInfo.InvariantCulture),
        };
    }
}

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Helabill.Core.Data;
using Helabill.Core.Models;
using Microsoft.Win32;

namespace Helabill.App.Services;

public enum AppTheme
{
    System,
    Light,
    Dark,
}

/// <summary>
/// Owns every themed brush. Brushes are created once and their colors are animated on theme or accent change,
/// so switching theme is a smooth cross-fade instead of a hard repaint. All XAML uses DynamicResource "Hb.*" keys.
/// </summary>
public sealed class ThemeService
{
    public const string ThemeKey = "Theme";
    public const string AccentKey = "AccentColor";
    public static readonly string[] AccentPresets =
    {
        "#4F46E5", "#2563EB", "#0891B2", "#059669", "#65A30D", "#D97706", "#DC2626", "#DB2777", "#9333EA", "#475569",
    };

    private readonly SettingsRepository _settings;
    private readonly Dictionary<string, SolidColorBrush> _brushes = new();
    private static readonly Duration TransitionDuration = new(TimeSpan.FromMilliseconds(320));

    public ThemeService(SettingsRepository settings) => _settings = settings;

    public AppTheme Theme { get; private set; } = AppTheme.System;
    public Color Accent { get; private set; } = (Color)ColorConverter.ConvertFromString("#4F46E5");
    public bool IsDark { get; private set; }

    public event EventHandler? ThemeChanged;

    public void Initialize()
    {
        Theme = Enum.TryParse<AppTheme>(_settings.Get(ThemeKey), out var t) ? t : AppTheme.System;
        Accent = TryParseColor(_settings.Get(AccentKey)) ?? Accent;
        Apply(animate: false);
        SystemEvents.UserPreferenceChanged += (_, e) =>
        {
            if (e.Category == UserPreferenceCategory.General && Theme == AppTheme.System)
                Application.Current?.Dispatcher.BeginInvoke(() => Apply(animate: true));
        };
    }

    public void SetTheme(AppTheme theme)
    {
        Theme = theme;
        _settings.Set(ThemeKey, theme.ToString());
        Apply(animate: true);
    }

    public void SetAccent(Color accent)
    {
        Accent = accent;
        _settings.Set(AccentKey, $"#{accent.R:X2}{accent.G:X2}{accent.B:X2}");
        Apply(animate: true);
    }

    public static Color? TryParseColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return null;
        try { return (Color)ColorConverter.ConvertFromString(hex.StartsWith('#') ? hex : "#" + hex); }
        catch (FormatException) { return null; }
    }

    private static bool SystemUsesDarkTheme()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("AppsUseLightTheme") is int v && v == 0;
        }
        catch
        {
            return false;
        }
    }

    public void Apply(bool animate)
    {
        IsDark = Theme == AppTheme.Dark || (Theme == AppTheme.System && SystemUsesDarkTheme());
        var palette = BuildPalette(IsDark, Accent);
        var resources = Application.Current.Resources;

        foreach (var (key, color) in palette)
        {
            if (!_brushes.TryGetValue(key, out var brush) || brush.IsFrozen)
            {
                brush = new SolidColorBrush(color);
                _brushes[key] = brush;
                resources[key] = brush;
                continue;
            }

            if (animate)
            {
                var anim = new ColorAnimation(color, TransitionDuration)
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                    FillBehavior = FillBehavior.HoldEnd,
                };
                brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
            }
            else
            {
                brush.BeginAnimation(SolidColorBrush.ColorProperty, null);
                brush.Color = color;
            }
        }

        // Plain colors for effects (shadows) — not animatable, simply replaced.
        resources["Hb.ShadowColor"] = IsDark ? Color.FromRgb(0, 0, 0) : Color.FromRgb(15, 23, 42);
        resources["Hb.ShadowOpacity"] = IsDark ? 0.45 : 0.10;
        resources["Hb.AccentColor"] = Accent;

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Status colors used by pills, chart legends and badges.</summary>
    public (Color Foreground, Color Background) StatusColors(DocumentStatus status)
    {
        var baseColor = status switch
        {
            DocumentStatus.Draft => C("#6B7280"),
            DocumentStatus.Sent => C("#2563EB"),
            DocumentStatus.Viewed => C("#7C3AED"),
            DocumentStatus.Partial => C("#EA580C"),
            DocumentStatus.Paid => C("#16A34A"),
            DocumentStatus.Overdue => C("#DC2626"),
            DocumentStatus.Void => C("#6B7280"),
            DocumentStatus.Accepted => C("#16A34A"),
            DocumentStatus.Declined => C("#DC2626"),
            DocumentStatus.Converted => C("#0891B2"),
            DocumentStatus.Expired => C("#A16207"),
            _ => C("#6B7280"),
        };
        if (IsDark)
        {
            var fg = Mix(baseColor, Colors.White, 0.35);
            var bg = Color.FromArgb(0x33, baseColor.R, baseColor.G, baseColor.B);
            return (fg, bg);
        }
        return (Mix(baseColor, Colors.Black, 0.12), Color.FromArgb(0x1F, baseColor.R, baseColor.G, baseColor.B));
    }

    private static Dictionary<string, Color> BuildPalette(bool dark, Color accent)
    {
        var p = new Dictionary<string, Color>();
        if (dark)
        {
            p["Hb.Bg"] = C("#0F1115");
            p["Hb.Sidebar"] = C("#14171C");
            p["Hb.Surface"] = C("#1A1D23");
            p["Hb.SurfaceAlt"] = C("#21252C");
            p["Hb.SurfaceRaised"] = C("#252A32");
            p["Hb.Hover"] = Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF);
            p["Hb.Pressed"] = Color.FromArgb(0x22, 0xFF, 0xFF, 0xFF);
            p["Hb.Border"] = C("#2B3039");
            p["Hb.BorderStrong"] = C("#3A404B");
            p["Hb.Divider"] = C("#242830");
            p["Hb.Text"] = C("#F3F4F6");
            p["Hb.TextSecondary"] = C("#A1A8B3");
            p["Hb.TextTertiary"] = C("#6B7380");
            p["Hb.Input"] = C("#15181D");
            p["Hb.Overlay"] = Color.FromArgb(0xA6, 0x05, 0x06, 0x08);
            p["Hb.Skeleton"] = C("#262A31");
            p["Hb.Accent"] = Mix(accent, Colors.White, 0.12);
            p["Hb.AccentHover"] = Mix(accent, Colors.White, 0.24);
            p["Hb.AccentPressed"] = accent;
            p["Hb.AccentSoft"] = Color.FromArgb(0x2E, accent.R, accent.G, accent.B);
            p["Hb.AccentText"] = Mix(accent, Colors.White, 0.45);
        }
        else
        {
            p["Hb.Bg"] = C("#F5F6F8");
            p["Hb.Sidebar"] = C("#FBFBFC");
            p["Hb.Surface"] = C("#FFFFFF");
            p["Hb.SurfaceAlt"] = C("#F8F9FB");
            p["Hb.SurfaceRaised"] = C("#FFFFFF");
            p["Hb.Hover"] = Color.FromArgb(0x0C, 0x0F, 0x17, 0x2A);
            p["Hb.Pressed"] = Color.FromArgb(0x16, 0x0F, 0x17, 0x2A);
            p["Hb.Border"] = C("#E4E7EC");
            p["Hb.BorderStrong"] = C("#CDD2DA");
            p["Hb.Divider"] = C("#EEF0F3");
            p["Hb.Text"] = C("#111827");
            p["Hb.TextSecondary"] = C("#5B6472");
            p["Hb.TextTertiary"] = C("#949BA7");
            p["Hb.Input"] = C("#FFFFFF");
            p["Hb.Overlay"] = Color.FromArgb(0x66, 0x0F, 0x17, 0x2A);
            p["Hb.Skeleton"] = C("#ECEEF2");
            p["Hb.Accent"] = accent;
            p["Hb.AccentHover"] = Mix(accent, Colors.Black, 0.12);
            p["Hb.AccentPressed"] = Mix(accent, Colors.Black, 0.22);
            p["Hb.AccentSoft"] = Color.FromArgb(0x1C, accent.R, accent.G, accent.B);
            p["Hb.AccentText"] = Mix(accent, Colors.Black, 0.10);
        }

        p["Hb.OnAccent"] = Colors.White;
        p["Hb.Success"] = dark ? C("#4ADE80") : C("#16A34A");
        p["Hb.SuccessSoft"] = Color.FromArgb(dark ? (byte)0x30 : (byte)0x1C, 0x16, 0xA3, 0x4A);
        p["Hb.Warning"] = dark ? C("#FB923C") : C("#EA580C");
        p["Hb.WarningSoft"] = Color.FromArgb(dark ? (byte)0x30 : (byte)0x1C, 0xEA, 0x58, 0x0C);
        p["Hb.Danger"] = dark ? C("#F87171") : C("#DC2626");
        p["Hb.DangerSoft"] = Color.FromArgb(dark ? (byte)0x30 : (byte)0x1A, 0xDC, 0x26, 0x26);
        p["Hb.Info"] = dark ? C("#60A5FA") : C("#2563EB");
        p["Hb.InfoSoft"] = Color.FromArgb(dark ? (byte)0x30 : (byte)0x1A, 0x25, 0x63, 0xEB);
        p["Hb.Chart1"] = p["Hb.Accent"];
        // Invoiced series: a quieter tint of the accent that still reads clearly against the surface.
        p["Hb.Chart2"] = dark ? Mix(accent, Color.FromRgb(0x6B, 0x72, 0x80), 0.5) : Color.FromArgb(0x55, accent.R, accent.G, accent.B);
        return p;
    }

    private static Color C(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    public static Color Mix(Color a, Color b, double amount) => Color.FromArgb(
        a.A,
        (byte)Math.Round(a.R + (b.R - a.R) * amount),
        (byte)Math.Round(a.G + (b.G - a.G) * amount),
        (byte)Math.Round(a.B + (b.B - a.B) * amount));
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using Helabill.App.Services;
using Helabill.Core.Models;

namespace Helabill.App.Controls;

/// <summary>
/// A colored status pill. Status changes morph the colors smoothly; switching to Paid/Accepted plays a
/// checkmark-draw animation with a soft scale pop.
/// </summary>
public sealed class StatusPill : Control
{
    static StatusPill()
    {
        DefaultStyleKeyProperty.OverrideMetadata(typeof(StatusPill), new FrameworkPropertyMetadata(typeof(StatusPill)));
    }

    public static readonly DependencyProperty StatusProperty = DependencyProperty.Register(
        nameof(Status), typeof(DocumentStatus), typeof(StatusPill),
        new FrameworkPropertyMetadata(DocumentStatus.Draft, (d, e) => ((StatusPill)d).OnStatusChanged((DocumentStatus)e.OldValue, (DocumentStatus)e.NewValue)));

    public DocumentStatus Status
    {
        get => (DocumentStatus)GetValue(StatusProperty);
        set => SetValue(StatusProperty, value);
    }

    private static readonly DependencyPropertyKey LabelPropertyKey = DependencyProperty.RegisterReadOnly(
        nameof(Label), typeof(string), typeof(StatusPill), new PropertyMetadata("Draft"));
    public static readonly DependencyProperty LabelProperty = LabelPropertyKey.DependencyProperty;
    public string Label => (string)GetValue(LabelProperty);

    public static readonly DependencyProperty IsLargeProperty = DependencyProperty.Register(
        nameof(IsLarge), typeof(bool), typeof(StatusPill), new PropertyMetadata(false));
    public bool IsLarge
    {
        get => (bool)GetValue(IsLargeProperty);
        set => SetValue(IsLargeProperty, value);
    }

    private readonly SolidColorBrush _fg = new(Colors.Gray);
    private readonly SolidColorBrush _bg = new(Colors.LightGray);
    private Path? _check;
    private bool _loaded;

    public StatusPill()
    {
        Foreground = _fg;
        Background = _bg;
        Loaded += (_, _) =>
        {
            _loaded = true;
            ApplyColors(Status, animate: false);
            if (App.Services?.GetService(typeof(ThemeService)) is ThemeService theme)
                theme.ThemeChanged += OnThemeChanged;
        };
        Unloaded += (_, _) =>
        {
            _loaded = false;
            if (App.Services?.GetService(typeof(ThemeService)) is ThemeService theme)
                theme.ThemeChanged -= OnThemeChanged;
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyColors(Status, animate: true);

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _check = GetTemplateChild("PART_Check") as Path;
        UpdateCheckVisibility(Status, animate: false);
    }

    private void OnStatusChanged(DocumentStatus oldValue, DocumentStatus newValue)
    {
        SetValue(LabelPropertyKey, newValue.ToDisplay());
        if (!_loaded) return;
        ApplyColors(newValue, animate: true);
        UpdateCheckVisibility(newValue, animate: oldValue != newValue);
    }

    private void ApplyColors(DocumentStatus status, bool animate)
    {
        SetValue(LabelPropertyKey, status.ToDisplay());
        if (App.Services?.GetService(typeof(ThemeService)) is not ThemeService theme) return;
        var (fg, bg) = theme.StatusColors(status);
        if (animate)
        {
            var d = new Duration(TimeSpan.FromMilliseconds(360));
            _fg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(fg, d));
            _bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(bg, d));
        }
        else
        {
            _fg.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _bg.BeginAnimation(SolidColorBrush.ColorProperty, null);
            _fg.Color = fg;
            _bg.Color = bg;
        }
    }

    private void UpdateCheckVisibility(DocumentStatus status, bool animate)
    {
        if (_check is null) return;
        var show = status is DocumentStatus.Paid or DocumentStatus.Accepted;
        _check.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show || !animate) return;

        // Draw the checkmark stroke, then pop the pill.
        _check.StrokeDashArray = new DoubleCollection { 12, 12 };
        _check.BeginAnimation(Shape.StrokeDashOffsetProperty,
            new DoubleAnimation(12, 0, TimeSpan.FromMilliseconds(380)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }, BeginTime = TimeSpan.FromMilliseconds(120) });

        var scale = new ScaleTransform(1, 1);
        RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = scale;
        var pop = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(420) };
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1.12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(160)), new CubicEase { EasingMode = EasingMode.EaseOut }));
        pop.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(420)), new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.4 }));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, pop);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, pop);
    }
}

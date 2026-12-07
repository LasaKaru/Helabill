using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;

namespace Helabill.App.Controls;

/// <summary>Friendly empty state: illustration, title, message and a call to action.</summary>
public sealed class EmptyState : Control
{
    public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(nameof(Glyph), typeof(string), typeof(EmptyState), new PropertyMetadata(""));
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(EmptyState), new PropertyMetadata(""));
    public static readonly DependencyProperty MessageProperty = DependencyProperty.Register(nameof(Message), typeof(string), typeof(EmptyState), new PropertyMetadata(""));
    public static readonly DependencyProperty ActionTextProperty = DependencyProperty.Register(nameof(ActionText), typeof(string), typeof(EmptyState), new PropertyMetadata(null));
    public static readonly DependencyProperty ActionCommandProperty = DependencyProperty.Register(nameof(ActionCommand), typeof(ICommand), typeof(EmptyState), new PropertyMetadata(null));
    public static readonly DependencyProperty SecondaryTextProperty = DependencyProperty.Register(nameof(SecondaryText), typeof(string), typeof(EmptyState), new PropertyMetadata(null));
    public static readonly DependencyProperty SecondaryCommandProperty = DependencyProperty.Register(nameof(SecondaryCommand), typeof(ICommand), typeof(EmptyState), new PropertyMetadata(null));

    public string Glyph { get => (string)GetValue(GlyphProperty); set => SetValue(GlyphProperty, value); }
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Message { get => (string)GetValue(MessageProperty); set => SetValue(MessageProperty, value); }
    public string? ActionText { get => (string?)GetValue(ActionTextProperty); set => SetValue(ActionTextProperty, value); }
    public ICommand? ActionCommand { get => (ICommand?)GetValue(ActionCommandProperty); set => SetValue(ActionCommandProperty, value); }
    public string? SecondaryText { get => (string?)GetValue(SecondaryTextProperty); set => SetValue(SecondaryTextProperty, value); }
    public ICommand? SecondaryCommand { get => (ICommand?)GetValue(SecondaryCommandProperty); set => SetValue(SecondaryCommandProperty, value); }

    public EmptyState()
    {
        Loaded += (_, _) => Motion.Play(this, TimeSpan.FromMilliseconds(60), 16);
    }
}

/// <summary>Indeterminate spinner (Fluent style arc).</summary>
public sealed class ProgressRing : Control
{
    public static readonly DependencyProperty IsActiveProperty = DependencyProperty.Register(
        nameof(IsActive), typeof(bool), typeof(ProgressRing), new PropertyMetadata(true, (d, _) => ((ProgressRing)d).UpdateAnimation()));

    public bool IsActive { get => (bool)GetValue(IsActiveProperty); set => SetValue(IsActiveProperty, value); }

    private readonly RotateTransform _rotate = new();
    private Path? _arc;

    public ProgressRing()
    {
        IsVisibleChanged += (_, _) => UpdateAnimation();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        _arc = GetTemplateChild("PART_Arc") as Path;
        if (_arc is not null)
        {
            _arc.RenderTransformOrigin = new Point(0.5, 0.5);
            _arc.RenderTransform = _rotate;
        }
        UpdateAnimation();
    }

    private void UpdateAnimation()
    {
        if (IsActive && IsVisible)
        {
            _rotate.BeginAnimation(RotateTransform.AngleProperty,
                new DoubleAnimation(0, 360, TimeSpan.FromMilliseconds(900)) { RepeatBehavior = RepeatBehavior.Forever });
        }
        else
        {
            _rotate.BeginAnimation(RotateTransform.AngleProperty, null);
        }
    }
}

/// <summary>Shimmering placeholder block used while data loads.</summary>
public sealed class Skeleton : Border
{
    public Skeleton()
    {
        CornerRadius = new CornerRadius(6);
        SetResourceReference(BackgroundProperty, "Hb.Skeleton");
        Loaded += (_, _) =>
        {
            if (!Motion.AnimationsEnabled) return;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0.55, 1, TimeSpan.FromMilliseconds(750))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            });
        };
        Unloaded += (_, _) => BeginAnimation(OpacityProperty, null);
    }
}

/// <summary>Animated success checkmark: circle scales in, then the tick draws itself.</summary>
public sealed class SuccessCheck : Grid
{
    private readonly Ellipse _circle;
    private readonly Path _tick;

    public SuccessCheck()
    {
        Width = Height = 22;
        _circle = new Ellipse();
        _circle.SetResourceReference(Shape.FillProperty, "Hb.Success");
        _tick = new Path
        {
            Data = Geometry.Parse("M 6.5,11.5 L 10,15 L 16,8"),
            Stroke = Brushes.White,
            StrokeThickness = 2.2,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeDashArray = new DoubleCollection { 8, 8 },
            StrokeDashOffset = 8,
        };
        Children.Add(_circle);
        Children.Add(_tick);
        Loaded += (_, _) => Play();
    }

    public void Play()
    {
        var scale = new ScaleTransform(0.4, 0.4);
        _circle.RenderTransformOrigin = new Point(0.5, 0.5);
        _circle.RenderTransform = scale;
        var grow = new DoubleAnimation(0.4, 1, TimeSpan.FromMilliseconds(320)) { EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.5 } };
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, grow);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, grow);
        _tick.BeginAnimation(Shape.StrokeDashOffsetProperty,
            new DoubleAnimation(8, 0, TimeSpan.FromMilliseconds(300)) { BeginTime = TimeSpan.FromMilliseconds(180), EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
    }
}

/// <summary>Static converters used directly from XAML via x:Static.</summary>
public static class Layout
{
    /// <summary>Available height minus a comfortable margin (for dialogs that must fit on small screens).</summary>
    public static System.Windows.Data.IValueConverter MinusMargin { get; } = new MinusConverter(64);

    private sealed class MinusConverter : System.Windows.Data.IValueConverter
    {
        private readonly double _amount;
        public MinusConverter(double amount) => _amount = amount;

        public object Convert(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            value is double d ? Math.Max(200, d - _amount) : double.PositiveInfinity;

        public object ConvertBack(object value, Type targetType, object parameter, System.Globalization.CultureInfo culture) =>
            System.Windows.Data.Binding.DoNothing;
    }
}

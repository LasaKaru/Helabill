using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Helabill.App.Controls;

/// <summary>Attached helpers for inputs: placeholder text, leading icon, select-all on focus.</summary>
public static class Field
{
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.RegisterAttached(
        "Placeholder", typeof(string), typeof(Field), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static string? GetPlaceholder(DependencyObject d) => (string?)d.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject d, string? value) => d.SetValue(PlaceholderProperty, value);

    public static readonly DependencyProperty IconProperty = DependencyProperty.RegisterAttached(
        "Icon", typeof(string), typeof(Field), new PropertyMetadata(null));
    public static string? GetIcon(DependencyObject d) => (string?)d.GetValue(IconProperty);
    public static void SetIcon(DependencyObject d, string? value) => d.SetValue(IconProperty, value);

    public static readonly DependencyProperty SelectAllOnFocusProperty = DependencyProperty.RegisterAttached(
        "SelectAllOnFocus", typeof(bool), typeof(Field), new PropertyMetadata(false, OnSelectAllChanged));
    public static bool GetSelectAllOnFocus(DependencyObject d) => (bool)d.GetValue(SelectAllOnFocusProperty);
    public static void SetSelectAllOnFocus(DependencyObject d, bool value) => d.SetValue(SelectAllOnFocusProperty, value);

    private static void OnSelectAllChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not TextBox tb) return;
        if ((bool)e.NewValue)
        {
            tb.GotKeyboardFocus += SelectAll;
            tb.PreviewMouseLeftButtonDown += IgnoreMouse;
        }
        else
        {
            tb.GotKeyboardFocus -= SelectAll;
            tb.PreviewMouseLeftButtonDown -= IgnoreMouse;
        }
    }

    private static void SelectAll(object sender, KeyboardFocusChangedEventArgs e) => ((TextBox)sender).SelectAll();

    private static void IgnoreMouse(object sender, MouseButtonEventArgs e)
    {
        var tb = (TextBox)sender;
        if (tb.IsKeyboardFocusWithin) return;
        e.Handled = true;
        tb.Focus();
    }

    /// <summary>Commits the binding when Enter is pressed (for UpdateSourceTrigger=LostFocus fields).</summary>
    public static readonly DependencyProperty CommitOnEnterProperty = DependencyProperty.RegisterAttached(
        "CommitOnEnter", typeof(bool), typeof(Field), new PropertyMetadata(false, (d, e) =>
        {
            if (d is TextBox tb && (bool)e.NewValue)
                tb.KeyDown += (s, args) =>
                {
                    if (args.Key == Key.Enter)
                        ((TextBox)s).GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
                };
        }));
    public static bool GetCommitOnEnter(DependencyObject d) => (bool)d.GetValue(CommitOnEnterProperty);
    public static void SetCommitOnEnter(DependencyObject d, bool value) => d.SetValue(CommitOnEnterProperty, value);
}

/// <summary>Card hover: subtle lift and deeper shadow, per element (never shared between cards).</summary>
public static class Hover
{
    public static readonly DependencyProperty LiftProperty = DependencyProperty.RegisterAttached(
        "Lift", typeof(bool), typeof(Hover), new PropertyMetadata(false, OnLiftChanged));
    public static bool GetLift(DependencyObject d) => (bool)d.GetValue(LiftProperty);
    public static void SetLift(DependencyObject d, bool value) => d.SetValue(LiftProperty, value);

    private static readonly Duration Fast = new(TimeSpan.FromMilliseconds(180));
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    private static void OnLiftChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || !(bool)e.NewValue) return;
        fe.MouseEnter += (_, _) => Animate(fe, true);
        fe.MouseLeave += (_, _) => Animate(fe, false);
    }

    private static (TranslateTransform, DropShadowEffect) Ensure(FrameworkElement fe)
    {
        if (fe.RenderTransform is not TranslateTransform t || t.IsFrozen)
        {
            t = new TranslateTransform();
            fe.RenderTransform = t;
        }
        if (fe.Effect is not DropShadowEffect s || s.IsFrozen)
        {
            var color = Application.Current.TryFindResource("Hb.ShadowColor") is Color c ? c : Colors.Black;
            s = new DropShadowEffect { Color = color, Direction = 270, ShadowDepth = 1, BlurRadius = 10, Opacity = BaseOpacity };
            fe.Effect = s;
        }
        return (t, s);
    }

    private static double BaseOpacity => Application.Current.TryFindResource("Hb.ShadowOpacity") is double o ? o * 0.6 : 0.06;

    private static void Animate(FrameworkElement fe, bool on)
    {
        if (!Motion.AnimationsEnabled) return;
        var (t, s) = Ensure(fe);
        if (Application.Current.TryFindResource("Hb.ShadowColor") is Color c) s.Color = c;
        t.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(on ? -2 : 0, Fast) { EasingFunction = Ease });
        s.BeginAnimation(DropShadowEffect.BlurRadiusProperty, new DoubleAnimation(on ? 24 : 10, Fast) { EasingFunction = Ease });
        s.BeginAnimation(DropShadowEffect.ShadowDepthProperty, new DoubleAnimation(on ? 6 : 1, Fast) { EasingFunction = Ease });
        s.BeginAnimation(DropShadowEffect.OpacityProperty, new DoubleAnimation(on ? BaseOpacity * 2.2 : BaseOpacity, Fast) { EasingFunction = Ease });
    }
}

/// <summary>
/// Lets a nested list that never scrolls itself (it sits inside a page ScrollViewer) pass mouse-wheel input to the page,
/// so hovering a list does not "trap" scrolling.
/// </summary>
public static class Wheel
{
    public static readonly DependencyProperty BubbleProperty = DependencyProperty.RegisterAttached(
        "Bubble", typeof(bool), typeof(Wheel), new PropertyMetadata(false, (d, e) =>
        {
            if (d is UIElement ui && (bool)e.NewValue) ui.PreviewMouseWheel += OnPreviewMouseWheel;
        }));

    public static bool GetBubble(DependencyObject d) => (bool)d.GetValue(BubbleProperty);
    public static void SetBubble(DependencyObject d, bool value) => d.SetValue(BubbleProperty, value);

    private static void OnPreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (e.Handled || sender is not UIElement element) return;
        e.Handled = true;
        var parent = System.Windows.Media.VisualTreeHelper.GetParent(element) as UIElement;
        parent?.RaiseEvent(new MouseWheelEventArgs(e.MouseDevice, e.Timestamp, e.Delta) { RoutedEvent = UIElement.MouseWheelEvent, Source = sender });
    }
}

using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace Helabill.App.Controls;

/// <summary>
/// Attached animation behaviors:
///  • Motion.Stagger — list items fade/slide in one after another when a list loads.
///  • Motion.FadeIn  — an element fades/slides in when loaded (with optional Motion.Delay in ms).
/// Animations are short (≤ 300 ms) and skip when the system disables client-area animation.
/// </summary>
public static class Motion
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    private sealed class Burst
    {
        public DateTime Start;
        public int Count;
    }

    private static readonly ConditionalWeakTable<ItemsControl, Burst> Bursts = new();

    public static bool AnimationsEnabled => SystemParameters.ClientAreaAnimation;

    // ---- Stagger ---------------------------------------------------------------------------------------------

    public static readonly DependencyProperty StaggerProperty = DependencyProperty.RegisterAttached(
        "Stagger", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnStaggerChanged));

    public static bool GetStagger(DependencyObject d) => (bool)d.GetValue(StaggerProperty);
    public static void SetStagger(DependencyObject d, bool value) => d.SetValue(StaggerProperty, value);

    private static void OnStaggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        if ((bool)e.NewValue) fe.Loaded += OnStaggerLoaded;
        else fe.Loaded -= OnStaggerLoaded;
    }

    private static void OnStaggerLoaded(object sender, RoutedEventArgs e)
    {
        var fe = (FrameworkElement)sender;
        if (!AnimationsEnabled) return;

        var owner = FindOwner(fe);
        var delayIndex = 0;
        if (owner is not null)
        {
            var burst = Bursts.GetOrCreateValue(owner);
            var now = DateTime.UtcNow;
            if ((now - burst.Start).TotalMilliseconds > 450)
            {
                burst.Start = now;
                burst.Count = 0;
            }
            delayIndex = Math.Min(burst.Count++, 12);
        }

        Play(fe, TimeSpan.FromMilliseconds(delayIndex * 32), 10);
    }

    private static ItemsControl? FindOwner(DependencyObject element)
    {
        DependencyObject? current = element;
        while (current is not null)
        {
            if (ItemsControl.ItemsControlFromItemContainer(current) is { } owner) return owner;
            current = VisualTreeHelper.GetParent(current);
        }
        return null;
    }

    // ---- FadeIn ----------------------------------------------------------------------------------------------

    public static readonly DependencyProperty FadeInProperty = DependencyProperty.RegisterAttached(
        "FadeIn", typeof(bool), typeof(Motion), new PropertyMetadata(false, OnFadeInChanged));

    public static bool GetFadeIn(DependencyObject d) => (bool)d.GetValue(FadeInProperty);
    public static void SetFadeIn(DependencyObject d, bool value) => d.SetValue(FadeInProperty, value);

    public static readonly DependencyProperty DelayProperty = DependencyProperty.RegisterAttached(
        "Delay", typeof(int), typeof(Motion), new PropertyMetadata(0));

    public static int GetDelay(DependencyObject d) => (int)d.GetValue(DelayProperty);
    public static void SetDelay(DependencyObject d, int value) => d.SetValue(DelayProperty, value);

    private static void OnFadeInChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        if ((bool)e.NewValue) fe.Loaded += OnFadeInLoaded;
        else fe.Loaded -= OnFadeInLoaded;
    }

    private static void OnFadeInLoaded(object sender, RoutedEventArgs e)
    {
        if (!AnimationsEnabled) return;
        var fe = (FrameworkElement)sender;
        Play(fe, TimeSpan.FromMilliseconds(GetDelay(fe)), 12);
    }

    // ---- GrowY (chart bars) -----------------------------------------------------------------------------------

    public static readonly DependencyProperty GrowYProperty = DependencyProperty.RegisterAttached(
        "GrowY", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, e) =>
        {
            if (d is FrameworkElement fe && (bool)e.NewValue) fe.Loaded += OnGrowLoaded;
        }));

    public static bool GetGrowY(DependencyObject d) => (bool)d.GetValue(GrowYProperty);
    public static void SetGrowY(DependencyObject d, bool value) => d.SetValue(GrowYProperty, value);

    private static void OnGrowLoaded(object sender, RoutedEventArgs e)
    {
        var fe = (FrameworkElement)sender;
        if (!AnimationsEnabled) return;
        var scale = new ScaleTransform(1, 0);
        fe.RenderTransformOrigin = new Point(0.5, 1);
        fe.RenderTransform = scale;
        var delay = TimeSpan.FromMilliseconds(Math.Min(GetDelay(fe), 600));
        scale.BeginAnimation(ScaleTransform.ScaleYProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(520)) { BeginTime = delay, EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
    }

    // ---- GrowX (horizontal bars) -----------------------------------------------------------------------------

    public static readonly DependencyProperty GrowXProperty = DependencyProperty.RegisterAttached(
        "GrowX", typeof(bool), typeof(Motion), new PropertyMetadata(false, (d, e) =>
        {
            if (d is FrameworkElement fe && (bool)e.NewValue) fe.Loaded += OnGrowXLoaded;
        }));

    public static bool GetGrowX(DependencyObject d) => (bool)d.GetValue(GrowXProperty);
    public static void SetGrowX(DependencyObject d, bool value) => d.SetValue(GrowXProperty, value);

    private static void OnGrowXLoaded(object sender, RoutedEventArgs e)
    {
        var fe = (FrameworkElement)sender;
        if (!AnimationsEnabled) return;
        var scale = new ScaleTransform(0, 1);
        fe.RenderTransformOrigin = new Point(0, 0.5);
        fe.RenderTransform = scale;
        scale.BeginAnimation(ScaleTransform.ScaleXProperty,
            new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(600)) { BeginTime = TimeSpan.FromMilliseconds(GetDelay(fe)), EasingFunction = new QuarticEase { EasingMode = EasingMode.EaseOut } });
    }

    // ---- shared ----------------------------------------------------------------------------------------------

    public static void Play(FrameworkElement fe, TimeSpan delay, double offset)
    {
        var translate = fe.RenderTransform as TranslateTransform;
        if (translate is null || translate.IsFrozen)
        {
            translate = new TranslateTransform();
            fe.RenderTransform = translate;
        }

        var duration = TimeSpan.FromMilliseconds(260);
        fe.Opacity = 0;
        var fade = new DoubleAnimation(0, 1, duration) { BeginTime = delay, EasingFunction = Ease };
        fade.Completed += (_, _) =>
        {
            fe.BeginAnimation(UIElement.OpacityProperty, null);
            fe.Opacity = 1;
        };
        fe.BeginAnimation(UIElement.OpacityProperty, fade);
        translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(offset, 0, duration) { BeginTime = delay, EasingFunction = Ease });
    }

    /// <summary>Soft "success" pop: a quick scale up and settle.</summary>
    public static void Pop(FrameworkElement fe)
    {
        if (!AnimationsEnabled) return;
        var scale = new ScaleTransform(1, 1);
        fe.RenderTransformOrigin = new Point(0.5, 0.5);
        fe.RenderTransform = scale;
        var anim = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(380) };
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1.06, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(140)), Ease));
        anim.KeyFrames.Add(new EasingDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(380)), new BackEase { Amplitude = 0.3, EasingMode = EasingMode.EaseOut }));
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, anim);
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, anim);
    }
}

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Helabill.App.ViewModels;

namespace Helabill.App.Controls;

/// <summary>
/// ContentControl that animates every content change: a subtle fade + slide for normal pages and a
/// gentle scale "expand" for editors (when the content is a <see cref="PageViewModel"/> asking for it).
/// </summary>
public sealed class TransitionContentControl : ContentControl
{
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    public TransitionContentControl()
    {
        RenderTransformOrigin = new Point(0.5, 0.35);
        RenderTransform = new TransformGroup
        {
            Children = { new ScaleTransform(1, 1), new TranslateTransform(0, 0) },
        };
    }

    protected override void OnContentChanged(object oldContent, object newContent)
    {
        base.OnContentChanged(oldContent, newContent);
        if (newContent is null) return;

        var expand = newContent is PageViewModel { Transition: PageTransition.Expand };
        var group = (TransformGroup)RenderTransform;
        var scale = (ScaleTransform)group.Children[0];
        var translate = (TranslateTransform)group.Children[1];

        var duration = TimeSpan.FromMilliseconds(expand ? 280 : 240);

        BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = Ease });
        if (expand)
        {
            translate.BeginAnimation(TranslateTransform.YProperty, null);
            translate.Y = 0;
            var s = new DoubleAnimation(0.965, 1, duration) { EasingFunction = Ease };
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, s);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, s);
        }
        else
        {
            scale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            scale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            translate.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(14, 0, duration) { EasingFunction = Ease });
        }
    }
}

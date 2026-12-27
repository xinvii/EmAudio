using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;

/// <summary>Animations with the timing and easing of Windows 11's own panels.</summary>
static class Motion
{
    public const int Fast = 83, Normal = 167, Slow = 250;

    /// <summary>For things that appear or move: starts fast and settles gently.</summary>
    public static readonly KeySpline Settle = Freeze(new KeySpline(0, 0, 0, 1));
    /// <summary>For things that follow a series of small steps, where a faster start would show every step as a jerk.</summary>
    public static readonly KeySpline Follow = Freeze(new KeySpline(0.2, 0.5, 0.4, 1));
    /// <summary>For things that leave: starts gently and speeds up.</summary>
    public static readonly KeySpline Leave = Freeze(new KeySpline(1, 0, 1, 1));

    /// <summary>Follows "Animation effects" in the Windows accessibility settings.</summary>
    public static bool Enabled => SystemParameters.ClientAreaAnimation;

    /// <summary>Animates a property from one value to another, after which it holds the value it had been set to.</summary>
    public static void Run(IAnimatable target, DependencyProperty property, double from, double to, int milliseconds, KeySpline easing, Action done = null)
    {
        if (!Enabled)
        {
            target.BeginAnimation(property, null);
            done?.Invoke();
            return;
        }
        var animation = new DoubleAnimationUsingKeyFrames { FillBehavior = FillBehavior.Stop };
        animation.KeyFrames.Add(new DiscreteDoubleKeyFrame(from, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        animation.KeyFrames.Add(new SplineDoubleKeyFrame(to, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(milliseconds)), easing));
        if (done != null) animation.Completed += (s, e) => done();
        target.BeginAnimation(property, animation);
    }

    /// <summary>Lets an element that is already in its place slide there from an offset.</summary>
    public static void SlideFrom(UIElement element, Vector offset, int milliseconds)
    {
        var shift = new TranslateTransform();
        element.RenderTransform = shift;
        if (offset.X != 0) Run(shift, TranslateTransform.XProperty, offset.X, 0, milliseconds, Settle);
        if (offset.Y != 0) Run(shift, TranslateTransform.YProperty, offset.Y, 0, milliseconds, Settle);
    }

    public static void FadeIn(UIElement element, int milliseconds) =>
        Run(element, UIElement.OpacityProperty, 0, element.Opacity, milliseconds, Settle);

    static KeySpline Freeze(KeySpline spline)
    {
        spline.Freeze();
        return spline;
    }
}

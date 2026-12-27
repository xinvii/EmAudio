using System;
using System.Windows;
using System.Windows.Media;

/// <summary>
/// Shows how loud something is at this moment: along the filled part of a slider, where the loudest sound possible
/// reaches the thumb, or upright beside a device.
/// </summary>
sealed class PeakBar : FrameworkElement
{
    static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x37, 0xFF, 0x3A));

    static PeakBar() => Green.Freeze();

    public static readonly DependencyProperty PeakProperty = DependencyProperty.Register(
        nameof(Peak), typeof(double), typeof(PeakBar), new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>From 0 to 1.</summary>
    public double Peak
    {
        get => (double)GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    /// <summary>Grows upwards instead of to the right. Set before it is first drawn.</summary>
    public bool Upright;

    /// <summary>The next step from what is shown towards how loud it is: up at once, and down more slowly, or it would flicker.</summary>
    public static double Step(double shown, float peak, double secondsPassed)
    {
        const double rise = 0.03, fall = 0.15;
        double target = Math.Max(0, Math.Min(1, peak));
        shown += (target - shown) * (1 - Math.Exp(-secondsPassed / (target > shown ? rise : fall)));
        return Math.Abs(target - shown) < 0.002 ? target : shown; // less than half a pixel
    }

    protected override void OnRender(DrawingContext drawing)
    {
        double width = ActualWidth, height = ActualHeight;
        if (Upright)
        {
            const double unheard = 0.01;
            if (Peak < unheard) return;
            double filled = Math.Max(width, height * Peak); // at least a dot, so that quiet sound shows too
            drawing.DrawRoundedRectangle(Green, null, new Rect(0, height - filled, width, filled), width / 2, width / 2);
            return;
        }
        if (width * Peak <= 0) return;
        // Rounded on the left like the bar below it, and cut off straight on the right.
        drawing.PushClip(new RectangleGeometry(new Rect(0, 0, width * Peak, height)));
        drawing.DrawRoundedRectangle(Green, null, new Rect(0, 0, width, height), height / 2, height / 2);
        drawing.Pop();
    }
}

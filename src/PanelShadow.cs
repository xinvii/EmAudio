using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;

/// <summary>
/// The rounded back of a panel with its shadow. The blur is worked out once and kept as a picture, whose edges are
/// stretched to the panel's size. An effect would be worked out again for every picture while the panel moves.
/// </summary>
sealed class PanelShadow : FrameworkElement
{
    /// <summary>How far the shadow reaches: the blur and the way that it is moved down.</summary>
    public const double Reach = Blur + Depth;
    const double Blur = 24, Depth = 8, Radius = 8;
    /// <summary>From here on inwards, the shadow of an edge no longer depends on the corner.</summary>
    const double Corner = 40, Least = 2 * Corner + 16;

    static readonly Dictionary<(Color, double, int, int), BitmapSource[]> kept = new Dictionary<(Color, double, int, int), BitmapSource[]>();

    readonly Color colour;

    public PanelShadow(Brush background)
    {
        colour = ((SolidColorBrush)background).Color;
        IsHitTestVisible = false;
        RenderOptions.SetBitmapScalingMode(this, BitmapScalingMode.NearestNeighbor); // only the even edges are stretched
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo change)
    {
        base.OnRenderSizeChanged(change);
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (ActualWidth <= 0 || ActualHeight <= 0) return;
        double scale = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // All in the screen's pixels, so that the pieces meet without a seam.
        int reach = (int)Math.Ceiling(Reach * scale), corner = reach + (int)Math.Ceiling(Corner * scale), least = (int)Math.Ceiling(Least * scale);
        int wide = (int)Math.Round(ActualWidth * scale), high = (int)Math.Round(ActualHeight * scale);
        int drawnWide = Math.Min(wide, least), drawnHigh = Math.Min(high, least); // what is smaller than that gets a picture of its own
        var key = (colour, scale, drawnWide, drawnHigh);
        if (!kept.TryGetValue(key, out var pieces))
        {
            if (kept.Count > 20) kept.Clear();
            kept[key] = pieces = Draw(colour, scale, reach, corner, drawnWide, drawnHigh);
        }
        int[] x = Lines(wide, drawnWide, reach, corner), y = Lines(high, drawnHigh, reach, corner);
        for (int i = 0; i < 9; i++)
        {
            int column = i % 3, row = i / 3;
            if (pieces[i] == null) continue;
            drawing.DrawImage(pieces[i], new Rect(
                new Point((x[column] - reach) / scale, (y[row] - reach) / scale),
                new Point((x[column + 1] - reach) / scale, (y[row + 1] - reach) / scale)));
        }
    }

    /// <summary>Where the pieces start and end in one direction. What isn't stretched is all in the first.</summary>
    static int[] Lines(int size, int drawn, int reach, int corner)
    {
        int whole = size + 2 * reach, picture = drawn + 2 * reach;
        return picture <= 2 * corner ? new[] { 0, whole, whole, whole } : new[] { 0, corner, whole - corner, whole };
    }

    static BitmapSource[] Draw(Color colour, double scale, int reach, int corner, int wide, int high)
    {
        var brush = new SolidColorBrush(colour);
        brush.Freeze();
        var visual = new DrawingVisual { Effect = new DropShadowEffect { BlurRadius = Blur, ShadowDepth = Depth, Direction = 270, Opacity = 0.28 } };
        using (var drawing = visual.RenderOpen())
            drawing.DrawRoundedRectangle(brush, null, new Rect(reach / scale, reach / scale, wide / scale, high / scale), Radius, Radius);
        var picture = new RenderTargetBitmap(wide + 2 * reach, high + 2 * reach, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        picture.Render(visual);
        picture.Freeze();
        int[] x = Lines(wide, wide, reach, corner), y = Lines(high, high, reach, corner);
        var pieces = new BitmapSource[9];
        for (int i = 0; i < 9; i++)
        {
            int left = x[i % 3], top = y[i / 3], width = x[i % 3 + 1] - left, height = y[i / 3 + 1] - top;
            if (width <= 0 || height <= 0) continue;
            // A copy of its own, so that stretching a piece can't mix in what is beside it.
            var part = new WriteableBitmap(new CroppedBitmap(picture, new Int32Rect(left, top, width, height)));
            part.Freeze();
            pieces[i] = part;
        }
        return pieces;
    }
}

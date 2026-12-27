using System.Windows;
using System.Windows.Media;

/// <summary>The drawing of a radio button. The button around it does the choosing.</summary>
sealed class RadioMark : FrameworkElement
{
    const double Across = 16;

    readonly Theme theme;
    readonly bool on;

    public RadioMark(Theme theme, bool on)
    {
        this.theme = theme;
        this.on = on;
        Width = Height = Across;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        var centre = new Point(Across / 2, Across / 2);
        if (on)
        {
            drawing.DrawEllipse(theme.Accent, null, centre, Across / 2, Across / 2);
            drawing.DrawEllipse(theme.Background, null, centre, 4, 4);
        }
        else drawing.DrawEllipse(null, new Pen(theme.Track, 1), centre, Across / 2 - 0.5, Across / 2 - 0.5);
    }
}

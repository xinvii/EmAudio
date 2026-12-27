using System.Windows;
using System.Windows.Media;

/// <summary>The drawing of a switch. The button around it does the switching.</summary>
sealed class SwitchMark : FrameworkElement
{
    const double Wide = 32, High = 16;

    readonly Theme theme;
    readonly bool on;

    public SwitchMark(Theme theme, bool on)
    {
        this.theme = theme;
        this.on = on;
        Width = Wide;
        Height = High;
        VerticalAlignment = VerticalAlignment.Center;
    }

    protected override void OnRender(DrawingContext drawing)
    {
        if (on)
        {
            drawing.DrawRoundedRectangle(theme.Accent, null, new Rect(0, 0, Wide, High), High / 2, High / 2);
            drawing.DrawEllipse(theme.Background, null, new Point(Wide - 8, High / 2), 6, 6);
        }
        else
        {
            drawing.DrawRoundedRectangle(null, new Pen(theme.Track, 1), new Rect(0.5, 0.5, Wide - 1, High - 1), High / 2 - 0.5, High / 2 - 0.5);
            drawing.DrawEllipse(theme.Track, null, new Point(9, High / 2), 5, 5);
        }
    }
}

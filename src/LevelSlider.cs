using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

/// <summary>A 0 to 100 volume slider that tells the user's changes apart from refreshed values.</summary>
sealed class LevelSlider : Slider
{
    bool showing;

    /// <summary>Raised with a level from 0 to 1 when the user moves the slider.</summary>
    public event Action<float> LevelChosen;

    public LevelSlider()
    {
        Maximum = 100;
        SmallChange = 2;
        LargeChange = 10;
        IsMoveToPointEnabled = true;
        FocusVisualStyle = null;
        Margin = new Thickness(4, 0, 4, 0);

        var holder = new FrameworkElementFactory(typeof(Grid));
        holder.SetValue(Panel.BackgroundProperty, System.Windows.Media.Brushes.Transparent);
        holder.SetValue(HeightProperty, SliderTrack.ThumbSize);
        holder.AppendChild(new FrameworkElementFactory(typeof(SliderTrack), "PART_Track"));
        Template = new ControlTemplate(typeof(Slider)) { VisualTree = holder };
    }

    public void ShowLevel(int percent)
    {
        // Leave the thumb alone while it is dragged, and when Windows only rounded the level.
        if (IsMouseCaptureWithin || Math.Abs(Value - percent) < 1) return;
        showing = true;
        try { Value = percent; }
        finally { showing = false; }
    }

    /// <summary>A press beside the thumb brings it to the mouse, and then holds it like a press on the thumb itself.</summary>
    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        var thumb = (GetTemplateChild("PART_Track") as Track)?.Thumb;
        bool beside = thumb != null && !thumb.IsMouseOver;
        base.OnPreviewMouseLeftButtonDown(e);
        if (!beside) return;
        UpdateLayout(); // the thumb remembers where on it the mouse took hold, so it has to be in place first
        thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, e.ChangedButton) { RoutedEvent = MouseLeftButtonDownEvent, Source = thumb });
        e.Handled = true;
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        if (!showing) LevelChosen?.Invoke((float)(newValue / 100));
    }
}

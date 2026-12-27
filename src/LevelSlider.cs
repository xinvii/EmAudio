using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

/// <summary>A 0 to 100 volume slider that tells the user's changes apart from refreshed values.</summary>
sealed class LevelSlider : Slider
{
    bool showing, pressing, gliding;
    int glides;

    /// <summary>Raised with a level from 0 to 1 when the user moves the slider.</summary>
    public event Action<float> LevelChosen;

    public static readonly DependencyProperty PeakProperty = DependencyProperty.Register(nameof(Peak), typeof(double), typeof(LevelSlider));

    /// <summary>How loud the sound is at this moment, from 0 to 1. Stays 0 where it isn't shown.</summary>
    public double Peak
    {
        get => (double)GetValue(PeakProperty);
        set => SetValue(PeakProperty, value);
    }

    public LevelSlider()
    {
        Maximum = 100;
        SmallChange = 2;
        LargeChange = 10;
        IsMoveToPointEnabled = true;
        FocusVisualStyle = null;
        InputMethod.SetIsInputMethodSuspended(this, true); // see PopupWindow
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
        pressing = true; // the thumb has to be under the mouse at once
        StopGliding();
        try { base.OnPreviewMouseLeftButtonDown(e); }
        finally { pressing = false; }
        if (!beside) return;
        UpdateLayout(); // the thumb remembers where on it the mouse took hold, so it has to be in place first
        thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, e.ChangedButton) { RoutedEvent = MouseLeftButtonDownEvent, Source = thumb });
        e.Handled = true;
    }

    protected override void OnValueChanged(double oldValue, double newValue)
    {
        base.OnValueChanged(oldValue, newValue);
        if (!pressing && !IsMouseCaptureWithin) GlideFrom(oldValue);
        if (!showing) LevelChosen?.Invoke((float)(newValue / 100));
    }

    /// <summary>
    /// Lets the thumb glide to a value set by the wheel, the keyboard or another program. Only the track is animated,
    /// so the slider has its new value at once, and the next step of the wheel counts from there.
    /// </summary>
    void GlideFrom(double oldValue)
    {
        if (!(GetTemplateChild("PART_Track") is Track track) || !IsVisible) return;
        double from = gliding ? track.Value : oldValue; // goes on from where the thumb is now
        gliding = true;
        int glide = ++glides;
        Motion.Run(track, Track.ValueProperty, from, Value, Motion.Normal, Motion.Follow, () => { if (glide == glides) gliding = false; });
    }

    void StopGliding()
    {
        if (!gliding) return;
        gliding = false;
        (GetTemplateChild("PART_Track") as Track)?.BeginAnimation(Track.ValueProperty, null);
        UpdateLayout();
    }
}

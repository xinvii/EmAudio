using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Animation;

/// <summary>A slider track drawn like the Windows 11 one: accent bar, grey rest, round thumb.</summary>
sealed class SliderTrack : Track
{
    public const string AccentKey = "SliderAccent", RestKey = "SliderRest", RingKey = "SliderRing";
    public const double ThumbSize = 20;

    public SliderTrack()
    {
        // Each bar reaches half a thumb further, so the two meet under the thumb's centre and
        // no gap shows beside it. The thumb is added last, which draws it on top.
        const double reach = ThumbSize / 2;
        DecreaseRepeatButton = Bar(AccentKey, Slider.DecreaseLarge, new Thickness(0, 0, -reach, 0), true);
        IncreaseRepeatButton = Bar(RestKey, Slider.IncreaseLarge, new Thickness(-reach, 0, 0, 0), false);

        var grid = new FrameworkElementFactory(typeof(Grid));
        grid.AppendChild(Circle(ThumbSize, RingKey));
        var dot = Circle(12, AccentKey);
        dot.Name = "dot";
        dot.SetValue(RenderTransformOriginProperty, new Point(0.5, 0.5));
        dot.SetValue(RenderTransformProperty, new ScaleTransform(1, 1));
        grid.AppendChild(dot);

        // As in Windows 11, the dot grows under the mouse and shrinks while it is held.
        const double grown = 1.17, held = 0.85;
        var template = new ControlTemplate(typeof(Thumb)) { VisualTree = grid };
        var over = new Trigger { Property = IsMouseOverProperty, Value = true };
        over.EnterActions.Add(Scale(grown));
        over.ExitActions.Add(Scale(1));
        var dragging = new Trigger { Property = Thumb.IsDraggingProperty, Value = true };
        dragging.EnterActions.Add(Scale(held));
        dragging.ExitActions.Add(Scale(grown));
        template.Triggers.Add(over);
        template.Triggers.Add(dragging);
        Thumb = new Thumb { Template = template };
    }

    static BeginStoryboard Scale(double size)
    {
        var story = new Storyboard();
        foreach (var axis in new[] { "ScaleX", "ScaleY" })
        {
            var animation = new DoubleAnimation(size, TimeSpan.FromMilliseconds(Motion.Enabled ? Motion.Normal : 0)) { EasingFunction = new CubicEase() };
            Storyboard.SetTargetName(animation, "dot");
            Storyboard.SetTargetProperty(animation, new PropertyPath("(UIElement.RenderTransform).(ScaleTransform." + axis + ")"));
            story.Children.Add(animation);
        }
        return new BeginStoryboard { Storyboard = story };
    }

    static RepeatButton Bar(string brushKey, System.Windows.Input.ICommand command, Thickness margin, bool showsPeak)
    {
        var area = new FrameworkElementFactory(typeof(Grid));
        area.SetValue(Panel.BackgroundProperty, Brushes.Transparent); // clickable beyond the thin bar
        var bar = new FrameworkElementFactory(typeof(Border));
        bar.SetValue(HeightProperty, 4.0);
        bar.SetValue(MarginProperty, margin);
        bar.SetValue(Border.CornerRadiusProperty, new CornerRadius(2));
        bar.SetResourceReference(Border.BackgroundProperty, brushKey);
        area.AppendChild(bar);
        if (showsPeak)
        {
            var peak = new FrameworkElementFactory(typeof(PeakBar));
            peak.SetValue(HeightProperty, 4.0);
            peak.SetValue(MarginProperty, margin);
            peak.SetBinding(PeakBar.PeakProperty, new Binding(nameof(LevelSlider.Peak)) { RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(LevelSlider), 1) });
            area.AppendChild(peak);
        }
        return new RepeatButton
        {
            Command = command,
            Focusable = false,
            Template = new ControlTemplate(typeof(RepeatButton)) { VisualTree = area },
        };
    }

    static FrameworkElementFactory Circle(double size, string brushKey)
    {
        var circle = new FrameworkElementFactory(typeof(Border));
        circle.SetValue(WidthProperty, size);
        circle.SetValue(HeightProperty, size);
        circle.SetValue(Border.CornerRadiusProperty, new CornerRadius(size / 2));
        circle.SetResourceReference(Border.BackgroundProperty, brushKey);
        return circle;
    }
}

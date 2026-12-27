using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

/// <summary>One program in the mixer. Clicking its icon mutes it, which greys the slider.</summary>
sealed class MixerRow
{
    static readonly Brush Ring = new SolidColorBrush(Color.FromRgb(0x4C, 0xC2, 0xFF));

    readonly Theme theme;
    readonly TextBlock name, number;
    readonly UIElement muteMark;
    readonly Button mute;
    readonly LevelSlider slider = new LevelSlider();
    bool muted;

    public string Id { get; }
    public FrameworkElement Element { get; }
    public event Action<float> LevelChosen;
    public event Action<bool> MuteChosen;

    public MixerRow(AppVolume app, Theme theme)
    {
        this.theme = theme;
        Id = app.Id;

        var row = new Grid { Height = 56, Background = Brushes.Transparent }; // the wheel works anywhere on the row
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
        row.ColumnDefinitions.Add(new ColumnDefinition());
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(48) });
        row.MouseWheel += (s, e) =>
        {
            // With many programs the wheel scrolls the list, so it changes the volume only over the slider.
            if (!slider.IsMouseOver) return;
            slider.Value += e.Delta > 0 ? 2 : -2;
            e.Handled = true;
        };

        mute = PopupWindow.FlatButton(theme, AppIcon(app), false, new CornerRadius(4));
        mute.Height = 44;
        mute.ToolTip = UiLanguage.Text("静音或取消静音", "Mute or unmute");
        mute.Click += (s, e) => MuteChosen?.Invoke(!muted);
        row.Children.Add(mute);

        name = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(4, 0, 4, 2) };
        slider.LevelChosen += level => LevelChosen?.Invoke(level);
        var middle = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        middle.Children.Add(name);
        middle.Children.Add(slider);
        Grid.SetColumn(middle, 1);
        row.Children.Add(middle);

        number = new TextBlock { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        muteMark = PopupWindow.Glyph(new Path { Data = Icons.Muted, Fill = theme.Text });
        foreach (var mark in new[] { number, muteMark })
        {
            Grid.SetColumn(mark, 2);
            row.Children.Add(mark);
        }

        Element = row;
        Show(app);
    }

    public void Show(AppVolume app)
    {
        name.Text = app.Name;
        AutomationProperties.SetName(mute, app.Name + UiLanguage.Text("，静音", ", mute"));
        AutomationProperties.SetName(slider, app.Name + UiLanguage.Text("，音量", ", volume"));
        muted = app.Muted;
        int percent = (int)Math.Round(app.Level * 100);
        slider.ShowLevel(percent);
        slider.Resources[SliderTrack.AccentKey] = muted ? theme.Track : theme.Accent;
        name.Foreground = muted ? theme.SubtleText : theme.Text;
        number.Text = percent.ToString();
        number.Visibility = muted ? Visibility.Collapsed : Visibility.Visible;
        muteMark.Visibility = muted ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>Moves the green bar towards how loud the program is.</summary>
    public void ShowPeak(float peak, double secondsPassed) => slider.Peak = PeakBar.Step(slider.Peak, muted ? 0 : peak, secondsPassed);

    UIElement AppIcon(AppVolume app)
    {
        if (app.IsSystem) return PopupWindow.Glyph(new Path { Data = Icons.SystemSounds, Fill = theme.Text });
        return AppIcon(AppIcons.Find(app), theme);
    }

    /// <summary>A program's icon as an element, or the one for programs without any.</summary>
    internal static FrameworkElement AppIcon(ImageSource image, Theme theme)
    {
        if (image == null)
        {
            var icon = new Grid();
            icon.Children.Add(PopupWindow.Glyph(new Path { Data = Icons.AppTiles, Fill = theme.Text }));
            icon.Children.Add(PopupWindow.Glyph(new Path { Data = Icons.AppRing, Fill = Ring }));
            return icon;
        }
        var element = new Image { Source = image, Width = 16, Height = 16 };
        RenderOptions.SetBitmapScalingMode(element, BitmapScalingMode.HighQuality);
        return element;
    }
}

using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

/// <summary>A panel of its own that stands above the quick settings, with buttons as those of Windows' notification centre.</summary>
abstract class PanelCard : Grid
{
    protected const double Side = 16, ButtonSize = 28;

    protected Theme theme;
    protected FontFamily smallFont;

    protected void Take(Theme theme, FontFamily smallFont)
    {
        this.theme = theme;
        this.smallFont = smallFont;
    }

    /// <summary>Puts the content into a new frame with a shadow.</summary>
    protected void Fill(UIElement content)
    {
        Children.Clear();
        Children.Add(new Border { CornerRadius = new CornerRadius(8), Background = theme.Background, Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 8, Direction = 270, Opacity = 0.28 } });
        Children.Add(new Border { CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), BorderBrush = theme.Border, Background = theme.Background, Child = content });
    }

    protected TextBlock Text(string text, bool small = false, bool subtle = false)
    {
        var block = new TextBlock { Text = text, Foreground = subtle ? theme.SubtleText : theme.Text, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (small)
        {
            block.FontFamily = smallFont;
            block.FontSize = Theme.SmallFontSize;
        }
        return block;
    }

    /// <summary>A button with an icon, a text or both.</summary>
    protected Button Button(QuickArt art, string text, string name, Action pressed, bool isOn = false)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (text != null) content.Margin = new Thickness(12, 0, 12, 0);
        if (art != null) content.Children.Add(art.Element(isOn ? Brushes.White : theme.Text));
        if (text != null)
        {
            var label = Text(text, true);
            if (art != null) label.Margin = new Thickness(6, 0, 0, 0);
            content.Children.Add(label);
        }
        var button = PopupWindow.FlatButton(theme, content, false, new CornerRadius(4), isOn ? theme.Accent : theme.Hover, isOn ? theme.Accent : theme.Tile);
        button.Height = ButtonSize;
        if (text == null)
        {
            button.Width = ButtonSize;
            button.ToolTip = name;
        }
        AutomationProperties.SetName(button, name);
        button.Click += (s, e) => pressed();
        return button;
    }

    protected static void Enable(Button button, bool can)
    {
        button.IsEnabled = can;
        button.Opacity = can ? 1 : 0.4;
    }

    protected static T At<T>(Dock side, T element) where T : UIElement
    {
        DockPanel.SetDock(element, side);
        return element;
    }
}

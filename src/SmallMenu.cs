using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Media.Effects;

/// <summary>A small menu of plain texts in the panel's style. The tray icon's menu is a TrayMenu instead.</summary>
static class SmallMenu
{
    /// <summary>The transparent margin around the menu, in which its shadow is drawn.</summary>
    public const double ShadowSpace = 32;

    /// <summary>Creates a menu without items, for a window or for an icon next to the clock (null). Right-click menus have small texts. The caller sets its place, less the shadow margin, and opens it.</summary>
    public static ContextMenu Create(Window owner, Brush background, Brush border, Thickness padding, double radius = 4, bool small = true)
    {
        var shadow = new FrameworkElementFactory(typeof(Border));
        shadow.SetValue(Border.BackgroundProperty, background);
        shadow.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        shadow.SetValue(UIElement.EffectProperty, new DropShadowEffect { BlurRadius = 24, ShadowDepth = 8, Direction = 270, Opacity = 0.28 });
        var frame = new FrameworkElementFactory(typeof(Border));
        frame.SetValue(Border.BackgroundProperty, background);
        frame.SetValue(Border.BorderBrushProperty, border);
        frame.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        frame.SetValue(Border.PaddingProperty, padding);
        frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        frame.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        var body = new FrameworkElementFactory(typeof(Grid));
        body.SetValue(FrameworkElement.MarginProperty, new Thickness(ShadowSpace));
        body.AppendChild(shadow);
        body.AppendChild(frame);
        return new ContextMenu
        {
            FontFamily = owner?.FontFamily ?? (small ? Theme.SmallFont : Theme.Font),
            FontSize = small ? Theme.SmallFontSize : Theme.FontSize,
            UseLayoutRounding = true,
            Template = new ControlTemplate(typeof(ContextMenu)) { VisualTree = body },
            PlacementTarget = owner,
        };
    }

    /// <summary>An item with an icon before its text.</summary>
    public static MenuItem Item(QuickArt icon, string text, Theme theme, Action chosen)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new Border { Width = 32, Child = icon.Element(theme.Text) });
        content.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
        return Item(content, theme, 32, 4, 0, chosen);
    }

    public static MenuItem Item(object content, Theme theme, double height, double radius, double padding, Action chosen)
    {
        var label = new FrameworkElementFactory(typeof(ContentPresenter));
        label.SetValue(ContentPresenter.ContentSourceProperty, "Header");
        label.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        var row = new FrameworkElementFactory(typeof(Border), "row");
        row.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        row.SetValue(FrameworkElement.HeightProperty, height);
        row.SetValue(Border.PaddingProperty, new Thickness(padding, 0, padding, 0));
        row.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        row.AppendChild(label);
        var template = new ControlTemplate(typeof(MenuItem)) { VisualTree = row };
        var highlighted = new Trigger { Property = MenuItem.IsHighlightedProperty, Value = true };
        highlighted.Setters.Add(new Setter(Border.BackgroundProperty, theme.Hover, "row"));
        template.Triggers.Add(highlighted);
        var item = new MenuItem { Header = content, Foreground = theme.Text, Template = template };
        item.Click += (s, e) => chosen();
        return item;
    }
}

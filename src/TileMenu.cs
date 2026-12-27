using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

/// <summary>The menu of the quick settings' empty space, in which tiles are ticked to be there or not, and which says how many go in a row.</summary>
sealed class TileMenu : StyledMenu
{
    /// <summary>
    /// Opens the menu at the mouse, over the given window. The panel keeps the focus, as it closes without.
    /// The menu stays open so that several tiles can be ticked.
    /// </summary>
    public ContextMenu Open(Window owner, Theme theme, FontFamily font, Func<Tile, string> nameOf, Func<Tile, bool> isThere, Action<Tile, bool> set, Func<int> perRow, Action<int> setPerRow)
    {
        var menu = Create(theme);
        menu.FontFamily = font;
        var names = new Dictionary<Tile, TextBlock>();
        var submenus = new List<MenuItem>();
        foreach (TileGroup group in Enum.GetValues(typeof(TileGroup)))
        {
            var submenu = Item(QuickTiles.NameOf(group));
            foreach (var tile in QuickTiles.Of(group))
            {
                var item = Switch(nameOf(tile), () => isThere(tile), on => set(tile, on));
                TickOnLeft(item);
                submenu.Items.Add(item);
                names[tile] = (TextBlock)item.Header;
            }
            FitWidth(submenu, font: font);
            submenus.Add(submenu);
            menu.Items.Add(submenu);
        }
        menu.Items.Add(Line());
        var rows = Item(UiLanguage.Text("每行数量", "Tiles per row"));
        foreach (int count in new[] { 4, 5 })
        {
            var item = Switch(UiLanguage.Text(count + " 个", count + " tiles"), () => perRow() == count, on => setPerRow(count));
            TickOnLeft(item);
            // The tick moves from the other number, and the tiles can have other names now.
            item.Click += (s, e) =>
            {
                foreach (MenuItem other in rows.Items) other.IsChecked = other == item;
                foreach (var pair in names) pair.Value.Text = nameOf(pair.Key);
                foreach (var submenu in submenus) FitWidth(submenu, font: font);
            };
            rows.Items.Add(item);
        }
        FitWidth(rows, font: font);
        menu.Items.Add(rows);
        menu.PlacementTarget = owner;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
        return menu;
    }
}

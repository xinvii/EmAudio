using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>The panel's tabs, in the order they have until the user moves one.</summary>
enum Tab { Brightness, Output, Input, Mixer, Spatial }

static class Tabs
{
    static readonly Tab[] All = (Tab[])Enum.GetValues(typeof(Tab));

    /// <summary>Reads a saved order. Tabs it doesn't name, such as those of a newer version, go where they are by default.</summary>
    public static List<Tab> Parse(string saved)
    {
        var order = (saved ?? "").Split(',')
            .Where(name => Enum.IsDefined(typeof(Tab), name))
            .Select(name => (Tab)Enum.Parse(typeof(Tab), name))
            .Distinct().ToList();
        foreach (var tab in All)
            if (!order.Contains(tab)) order.Insert(Math.Min((int)tab, order.Count), tab);
        return order;
    }

    public static string Format(IEnumerable<Tab> order) => string.Join(",", order);

    /// <summary>Gives the shown tabs a new order. The others keep their place in the whole order.</summary>
    public static List<Tab> Reorder(List<Tab> order, List<Tab> shown)
    {
        var next = new Queue<Tab>(shown);
        return order.Select(tab => shown.Contains(tab) ? next.Dequeue() : tab).ToList();
    }
}

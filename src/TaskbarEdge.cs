using System;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

enum Edge { Left, Top, Right, Bottom }

/// <summary>Tells at which side of the screen the taskbar is. Windows 11 has it at the same side on every screen.</summary>
static class TaskbarEdge
{
    /// <summary>Asked anew each time a panel or menu opens, as the user can move the taskbar at any time.</summary>
    public static Edge Find()
    {
        var screen = Forms.Screen.PrimaryScreen;
        var whole = screen.Bounds;
        var free = screen.WorkingArea;
        var bar = new BarData { Size = Marshal.SizeOf(typeof(BarData)) };
        Edge? told = SHAppBarMessage(GetTaskbarPlace, ref bar) != IntPtr.Zero && bar.Edge >= 0 && bar.Edge <= 3 ? (Edge)bar.Edge : (Edge?)null;

        // A taskbar that is always there takes its side from the area for windows. What Windows tells decides where other
        // bars take a side too, and where nothing is taken, as with a taskbar that hides itself.
        int Taken(Edge edge)
        {
            switch (edge)
            {
                case Edge.Left: return free.Left - whole.Left;
                case Edge.Top: return free.Top - whole.Top;
                case Edge.Right: return whole.Right - free.Right;
                default: return whole.Bottom - free.Bottom;
            }
        }
        if (told != null && Taken(told.Value) > 0) return told.Value;
        foreach (var edge in new[] { Edge.Bottom, Edge.Left, Edge.Right, Edge.Top })
            if (Taken(edge) > 0) return edge;
        return told ?? Edge.Bottom;
    }

    const int GetTaskbarPlace = 5;

    [StructLayout(LayoutKind.Sequential)]
    struct BarData
    {
        public int Size;
        public IntPtr Window;
        public int Message, Edge, Left, Top, Right, Bottom;
        public IntPtr More;
    }

    [DllImport("shell32.dll")] static extern IntPtr SHAppBarMessage(int message, ref BarData data);
}

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

static class Program
{
    [STAThread]
    static void Main()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        using (var window = new TestWindow()) Application.Run(window);
    }
}

/// <summary>Shows what is taken over and what Windows still did, and writes the same into a file next to the program.</summary>
sealed class TestWindow : Form
{
    static readonly string[] Steps = { "左键点网络图标", "左键点声音图标", "右键点网络图标", "右键点声音图标", "按 Win+A" };

    readonly Label found = new Label(), last = new Label(), steps = new Label(), missed = new Label();
    readonly CheckBox takeOver = new CheckBox { Text = "接管（取消勾选或关闭窗口，立即恢复原样）", Checked = true };
    readonly TextBox log = new TextBox { Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical };
    readonly HashSet<string> done = new HashSet<string>();
    readonly string file;
    readonly WindowCall windowCall;
    readonly System.Windows.Forms.Timer second = new System.Windows.Forms.Timer { Interval = 1000 };
    IntPtr windowHook;
    InputTakeOver input;
    List<IconArea> areas = new List<IconArea>();
    string description, slowNoted = "";
    DateTime takenAt;
    int misses;
    volatile bool closing;

    public TestWindow()
    {
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9);
        Text = "EmAudio 接管测试";
        ClientSize = new Size(560, 520);
        MinimumSize = new Size(480, 480);
        TopMost = true;
        StartPosition = FormStartPosition.CenterScreen;

        var rows = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1 };
        last.Font = new Font(Font.FontFamily, 14, FontStyle.Bold);
        last.Text = "还没有拦截到动作";
        found.Text = "正在找系统图标的位置…";
        foreach (Control row in new Control[] { takeOver, found, last, steps, missed, log })
        {
            row.Margin = new Padding(0, 0, 0, 10);
            if (row == log) row.Dock = DockStyle.Fill;
            else row.AutoSize = true;
            rows.RowStyles.Add(row == log ? new RowStyle(SizeType.Percent, 100) : new RowStyle(SizeType.AutoSize));
            rows.Controls.Add(row);
        }
        Controls.Add(rows);

        file = OpenFile();
        ShowSteps();
        ShowMisses();
        takeOver.CheckedChanged += (s, e) => Switch();
        windowCall = OnWindow;
        second.Tick += (s, e) => NoteSlowness();
    }

    protected override void OnShown(EventArgs e)
    {
        base.OnShown(e);
        Write("系统：" + WindowsVersion());
        Write("屏幕：" + string.Join("；", Screen.AllScreens.Select(s => s.Bounds + (s.Primary ? " 主" : ""))));
        windowHook = SetWinEventHook(3, 3, IntPtr.Zero, windowCall, 0, 0, 0); // a window came to the front
        Switch();
        second.Start();
        var reader = new Thread(ReadAgainAndAgain) { IsBackground = true };
        reader.SetApartmentState(ApartmentState.MTA); // as Windows asks of programs that read others' windows
        reader.Start();
    }

    void Switch()
    {
        input?.Dispose();
        input = null;
        if (takeOver.Checked)
        {
            input = new InputTakeOver();
            input.Clicked += (target, button) => Later(() => Taken((button == MouseButtons.Left ? "左键" : "右键") + "点" + (target == Target.Network ? "网络" : "声音") + "图标"));
            input.WinA += () => Later(() => Taken("按 Win+A"));
            input.SetAreas(areas.ToArray());
            if (input.Problem != null) Write("没能开始拦截，错误代码：" + input.Problem);
        }
        Write(takeOver.Checked ? "接管已打开" : "接管已关闭");
    }

    void Taken(string what)
    {
        takenAt = DateTime.UtcNow;
        last.Text = "已拦截：" + what;
        Write("已拦截：" + what);
        done.Add(what);
        ShowSteps();
    }

    void ShowSteps() => steps.Text = "请依次试一下：\n" + string.Join("\n", Steps.Select(s => (done.Contains(s) ? "✓ " : "○ ") + s));

    void ShowMisses()
    {
        missed.Text = misses == 0 ? "接管时系统面板没有出现过" : $"接管时系统面板仍然出现了 {misses} 次";
        missed.ForeColor = misses == 0 ? SystemColors.ControlText : Color.Firebrick;
    }

    void ReadAgainAndAgain()
    {
        while (!closing)
        {
            List<TaskbarItem> items = null;
            string problem = null;
            var watch = Stopwatch.StartNew();
            try { items = SystemIcons.Read(); }
            catch (Exception e) { problem = e.GetType().Name + "：" + e.Message; }
            long took = watch.ElapsedMilliseconds;
            Later(() => Use(items, problem, took));
            Thread.Sleep(2000);
        }
    }

    void Use(List<TaskbarItem> items, string problem, long took)
    {
        if (items != null)
        {
            areas = SystemIcons.Find(items);
            input?.SetAreas(areas.ToArray());
        }
        // What the taskbar looks like is written again only when something moved.
        string next = problem ?? string.Join("；", areas.Select(a => (a.Target == Target.Network ? "网络 " : "声音 ") + a.Area + (a.Exact ? " 准确" : " 平分")));
        if (next == description) return;
        description = next;
        if (problem != null)
        {
            found.Text = "读取任务栏失败，请看下面的记录";
            Write("读取任务栏失败：" + problem);
            return;
        }
        found.Text = areas.Count == 0 ? "没有找到系统的网络和声音图标，请看下面的记录"
            : areas.All(a => a.Exact) ? "找到了图标，网络和声音各自的位置是准确的"
            : "找到了图标，但网络和声音在同一个按钮里，位置是平分估计的";
        Write($"图标位置（读取用了 {took} 毫秒）：{(areas.Count == 0 ? "没有找到" : next)}");
        foreach (var item in items.Where(SystemIcons.IsWindowsOwn)) Write("  " + item);
        if (areas.Count == 0)
            // Without the names, which are those of the user's programs.
            foreach (var kind in items.GroupBy(i => i.Kind + " " + i.Id)) Write($"  其他：{kind.Key} × {kind.Count()}");
    }

    /// <summary>Notes Windows' panel, and whatever else opens right after something was taken over.</summary>
    void OnWindow(IntPtr hook, int what, IntPtr window, int part, int child, int thread, int time)
    {
        if (input == null) return;
        var text = new StringBuilder(128);
        GetClassName(window, text, text.Capacity);
        string kind = text.ToString();
        bool justTaken = DateTime.UtcNow - takenAt < TimeSpan.FromSeconds(1.5);
        if (kind == "ControlCenterWindow")
        {
            misses++;
            ShowMisses();
            Write(justTaken ? "拦截后系统面板仍然出现了" : "系统面板出现了（不是拦截到的动作打开的）");
        }
        else if (justTaken && window != Handle)
        {
            GetWindowThreadProcessId(window, out int id);
            string program = "?";
            try { using (var process = Process.GetProcessById(id)) program = process.ProcessName; }
            catch (Exception) { } // it can be gone already
            Write($"拦截后出现了别的窗口：{program}（{kind}）");
        }
    }

    void NoteSlowness()
    {
        if (input == null) return;
        string next = input.Slowest.ToString("0");
        if (input.Slowest < 50 || next == slowNoted) return;
        slowNoted = next;
        Write($"拦截最慢的一次用了 {next} 毫秒");
    }

    void Later(Action action)
    {
        if (closing) return;
        try { BeginInvoke(action); }
        catch (InvalidOperationException) { } // the window has just been closed
    }

    void Write(string line)
    {
        line = DateTime.Now.ToString("HH:mm:ss.fff ") + line + "\r\n";
        log.AppendText(line);
        try { File.AppendAllText(file, line, Encoding.UTF8); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    /// <summary>The file next to the program, or in the temporary folder if that one can't be written to.</summary>
    static string OpenFile()
    {
        string name = "takeover-result.txt", path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, name);
        try { File.WriteAllText(path, "", Encoding.UTF8); }
        catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { path = Path.Combine(Path.GetTempPath(), name); }
        return path;
    }

    static string WindowsVersion()
    {
        using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            return $"{key?.GetValue("DisplayVersion")} {key?.GetValue("CurrentBuild")}.{key?.GetValue("UBR")}";
    }

    protected override void OnFormClosed(FormClosedEventArgs e)
    {
        if (input != null) Write($"拦截最慢的一次用了 {input.Slowest:0.0} 毫秒");
        closing = true;
        second.Dispose();
        if (windowHook != IntPtr.Zero) UnhookWinEvent(windowHook);
        input?.Dispose();
        base.OnFormClosed(e);
    }

    delegate void WindowCall(IntPtr hook, int what, IntPtr window, int part, int child, int thread, int time);

    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(int first, int final, IntPtr module, WindowCall call, int process, int thread, int flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll")] static extern int GetWindowThreadProcessId(IntPtr window, out int process);
}

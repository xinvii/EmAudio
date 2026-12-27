using System;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using Microsoft.Win32;

/// <summary>Those switches of Windows' settings page "Advanced" that need no administrator.</summary>
static class AdvancedOptions
{
    const string Explorer = @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Explorer";

    sealed class Option
    {
        public string Key, Name;
        /// <summary>The values for on and off.</summary>
        public int On, Off;
        /// <summary>The option's number in the function that Windows has for some of them, or 0.</summary>
        public int Flag;

        /// <summary>Without a value, all of these are off.</summary>
        public bool Read() => Registry.GetValue(Key, Name, null) is int value && value == On;
        public void Write(bool on) => Registry.SetValue(Key, Name, on ? On : Off, RegistryValueKind.DWord);
    }

    static readonly Dictionary<string, Option> options = new Dictionary<string, Option>
    {
        ["endtask"] = new Option { Key = Explorer + @"\Advanced\TaskbarDeveloperSettings", Name = "TaskbarEndTask", On = 1, Off = 0 },
        ["extensions"] = new Option { Key = Explorer + @"\Advanced", Name = "HideFileExt", On = 0, Off = 1, Flag = 2 },
        ["hidden"] = new Option { Key = Explorer + @"\Advanced", Name = "Hidden", On = 1, Off = 2, Flag = 1 },
        ["path"] = new Option { Key = Explorer + @"\CabinetState", Name = "FullPath", On = 1, Off = 0 },
        ["drives"] = new Option { Key = Explorer + @"\Advanced", Name = "HideDrivesWithNoMedia", On = 0, Off = 1 },
    };

    public static List<QuickRow> List()
    {
        string taskbar = UiLanguage.Text("任务栏", "Taskbar"), files = UiLanguage.Text("文件资源管理器", "File Explorer");
        QuickRow Row(string group, string id, QuickArt icon, string name) => new QuickRow { Group = group, Id = id, Icon = icon, Name = name, On = options[id].Read(), Action = RowAction.Switch };
        return new List<QuickRow>
        {
            Row(taskbar, "endtask", QuickArt.EndTask, UiLanguage.Text("结束任务", "End task")),
            Row(files, "extensions", QuickArt.Document, UiLanguage.Text("显示文件扩展名", "Show file extensions")),
            Row(files, "hidden", QuickArt.Hidden, UiLanguage.Text("显示隐藏文件", "Show hidden files")),
            Row(files, "path", QuickArt.OpenFolder, UiLanguage.Text("标题栏显示完整路径", "Full path in title bar")),
            Row(files, "drives", QuickArt.Drive, UiLanguage.Text("显示空驱动器", "Show empty drives")),
        };
    }

    public static void Set(string id, bool on)
    {
        var option = options[id];
        if (option.Flag != 0) SetInShell(option.Flag, on);
        if (option.Read() != on) option.Write(on);
        SettingChange.Tell("ShellState");
        if (id == "endtask") return; // the taskbar reads it when its menu opens
        RefreshExplorer();
    }

    /// <summary>Sets an option the way Windows' own folder options do, so that Explorer knows of it at once.</summary>
    static void SetInShell(int flag, bool on)
    {
        // The first bits of the record are the options in the order of their flags. The rest stays zero, as only what the flag names is taken.
        var record = Marshal.AllocHGlobal(64);
        try
        {
            for (int i = 0; i < 64; i += 4) Marshal.WriteInt32(record, i, 0);
            if (on) Marshal.WriteInt32(record, flag);
            SHGetSetSettings(record, flag, true);
        }
        finally { Marshal.FreeHGlobal(record); }
    }

    /// <summary>Has the open Explorer windows show their folders anew. If that fails, they do so at the next opening.</summary>
    static void RefreshExplorer()
    {
        const int AssociationsChanged = 0x8000000;
        SHChangeNotify(AssociationsChanged, 0, IntPtr.Zero, IntPtr.Zero); // draws the icons and names on the desktop anew
        try
        {
            object Call(object target, string name, BindingFlags kind, params object[] arguments) => target.GetType().InvokeMember(name, kind, null, target, arguments);
            var shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));
            var windows = Call(shell, "Windows", BindingFlags.InvokeMethod);
            int count = (int)Call(windows, "Count", BindingFlags.GetProperty);
            for (int i = 0; i < count; i++)
            {
                var window = Call(windows, "Item", BindingFlags.InvokeMethod, i);
                if (window != null) Call(window, "Refresh", BindingFlags.InvokeMethod);
            }
        }
        catch (Exception) { }
    }

    [DllImport("shell32.dll")] static extern void SHGetSetSettings(IntPtr record, int which, [MarshalAs(UnmanagedType.Bool)] bool set);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(int what, int flags, IntPtr first, IntPtr second);
}

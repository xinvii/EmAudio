using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

/// <summary>Finds the program file of a process, also of one that runs as administrator or as another user.</summary>
static class ProcessPath
{
    public const int QueryLimitedInformation = 0x1000;

    public static string Read(uint processId) => ReadByHandle(processId) ?? ReadWithoutHandle(processId);

    // Process.MainModule fails for elevated and protected programs; this needs fewer rights.
    public static string ReadByHandle(uint processId)
    {
        IntPtr process = OpenProcess(QueryLimitedInformation, false, processId);
        if (process == IntPtr.Zero) return null;
        try
        {
            var path = new StringBuilder(32768);
            int length = path.Capacity;
            return QueryFullProcessImageName(process, 0, path, ref length) ? path.ToString() : null;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>
    /// Asks Windows by process number alone, for processes that may not be opened. This query is
    /// undocumented, so any failure just means that the path stays unknown.
    /// </summary>
    public static string ReadWithoutHandle(uint processId)
    {
        const int SystemProcessIdInformation = 88;
        const ushort Bytes = 65534;
        var request = new ProcessIdInformation { ProcessId = (IntPtr)(long)processId, MaximumLength = Bytes, Buffer = Marshal.AllocHGlobal(Bytes) };
        try
        {
            if (NtQuerySystemInformation(SystemProcessIdInformation, ref request, Marshal.SizeOf(request), IntPtr.Zero) < 0) return null;
            return ToDrivePath(Marshal.PtrToStringUni(request.Buffer, request.Length / 2));
        }
        finally { Marshal.FreeHGlobal(request.Buffer); }
    }

    /// <summary>Turns "\Device\HarddiskVolume3\App.exe" into "C:\App.exe".</summary>
    static string ToDrivePath(string path)
    {
        foreach (string root in Environment.GetLogicalDrives())
        {
            string drive = root.TrimEnd('\\');
            var device = new StringBuilder(1024);
            if (QueryDosDevice(drive, device, device.Capacity) == 0) continue;
            if (path.StartsWith(device + "\\", StringComparison.OrdinalIgnoreCase)) return drive + path.Substring(device.Length);
        }
        return null;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct ProcessIdInformation
    {
        public IntPtr ProcessId;
        public ushort Length, MaximumLength; // these three are a UNICODE_STRING; lengths are in bytes
        public IntPtr Buffer;
    }

    [DllImport("ntdll.dll")]
    static extern int NtQuerySystemInformation(int kind, ref ProcessIdInformation information, int size, IntPtr returned);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern int QueryDosDevice(string drive, StringBuilder device, int length);

    [DllImport("kernel32.dll")]
    public static extern IntPtr OpenProcess(int access, bool inherit, uint processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll")]
    public static extern bool CloseHandle(IntPtr handle);
}

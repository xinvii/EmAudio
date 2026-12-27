using System;
using System.Runtime.InteropServices;

/// <summary>
/// Airplane mode. Windows has no public interface for it; this is the one that its own quick settings use, which isn't
/// documented. Where it is missing, the tile opens the Windows settings instead.
/// </summary>
static class AirplaneMode
{
    public static bool IsOn
    {
        get
        {
            var manager = Open();
            try
            {
                Marshal.ThrowExceptionForHR(manager.GetSystemRadioState(out int radiosOn, out _, out _));
                return radiosOn == 0;
            }
            finally { Marshal.ReleaseComObject(manager); }
        }
    }

    public static void Set(bool on)
    {
        var manager = Open();
        try { Marshal.ThrowExceptionForHR(manager.SetSystemRadioState(on ? 0 : 1)); }
        finally { Marshal.ReleaseComObject(manager); }
    }

    static IRadioManager Open() => (IRadioManager)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("581333F6-28DB-41BE-BC7A-FF201F12F3F6"), true));

    [ComImport, Guid("DB3AFBFB-08E6-46C6-AA70-BF9A34C30AB7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IRadioManager
    {
        [PreserveSig] int IsRMSupported(out uint state);
        [PreserveSig] int GetUIRadioInstances(out IntPtr radios);
        [PreserveSig] int GetSystemRadioState(out int enabled, out int unknown, out int reason);
        [PreserveSig] int SetSystemRadioState(int enabled);
    }
}

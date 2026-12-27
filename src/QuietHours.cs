using System;
using System.Runtime.InteropServices;

/// <summary>"Do not disturb" of Windows. Microsoft documents no way to switch it; this is the one that Windows' own settings use.</summary>
static class QuietHours
{
    const string Off = "Microsoft.QuietHoursProfile.Unrestricted", On = "Microsoft.QuietHoursProfile.PriorityOnly";

    /// <summary>Whether it is on, or null if this Windows doesn't say.</summary>
    public static bool? IsOn
    {
        get
        {
            try
            {
                string profile = Use(settings => settings.GetProfile());
                return string.IsNullOrEmpty(profile) ? (bool?)null : profile != Off;
            }
            catch (Exception) { return null; }
        }
    }

    public static void Set(bool on) => Use(settings =>
    {
        settings.SetProfile(on ? On : Off);
        return "";
    });

    static string Use(Func<IQuietHoursSettings, string> action)
    {
        object settings = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("F53321FA-34F8-4B7F-B9A3-361877CB94CF"), true));
        try { return action((IQuietHoursSettings)settings); }
        finally { Marshal.ReleaseComObject(settings); }
    }

    /// <summary>Only the first two of its functions.</summary>
    [ComImport, Guid("6BFF4732-81EC-4FFB-AE67-B6C1BC29631F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IQuietHoursSettings
    {
        [return: MarshalAs(UnmanagedType.LPWStr)]
        string GetProfile();
        void SetProfile([MarshalAs(UnmanagedType.LPWStr)] string profile);
    }
}

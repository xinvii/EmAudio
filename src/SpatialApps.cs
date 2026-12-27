using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Microsoft.Win32;

/// <summary>Finds the place where a spatial sound format has its settings.</summary>
static class SpatialApps
{
    const string AllSound = "ms-settings:sound";
    /// <summary>The page of the default output device, where Windows keeps the spatial sound choice.</summary>
    const string OutputDevice = "ms-settings:sound-defaultoutputproperties";
    const string DolbyAccess = "DolbyLaboratories.DolbyAccess_rz1tebttyb220!App";

    /// <summary>The app that comes with a format, or a page of the Windows settings when it has none.</summary>
    public static ProcessStartInfo SettingsOf(SpatialFormat format)
    {
        if (format.Id == Guid.Empty) return Page(AllSound);
        string app = null;
        if (format.Name.StartsWith("Dolby")) app = FindApp("DolbyLaboratories.DolbyAccess_") ?? FindApp("DolbyLaboratories.") ?? DolbyAccess;
        else if (format.Name.StartsWith("DTS")) app = FindApp("DTSInc.DTSSoundUnbound_") ?? FindApp("DTSInc.");
        return app == null ? SettingsOfDevice() : new ProcessStartInfo("explorer.exe", @"shell:AppsFolder\" + app);
    }

    public static ProcessStartInfo SettingsOfDevice() => Page(OutputDevice);

    static ProcessStartInfo Page(string address) => new ProcessStartInfo(address) { UseShellExecute = true };

    /// <summary>The id that starts an installed Store app whose package name begins as given, or null.</summary>
    static string FindApp(string packageName)
    {
        try
        {
            const string packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";
            using (var all = Registry.CurrentUser.OpenSubKey(packages))
            {
                if (all == null) return null;
                foreach (string name in all.GetSubKeyNames().Where(n => n.StartsWith(packageName, StringComparison.OrdinalIgnoreCase)))
                    using (var package = all.OpenSubKey(name))
                    {
                        if (!(package?.GetValue("PackageRootFolder") is string folder)) continue;
                        string manifest = Path.Combine(folder, "AppxManifest.xml");
                        if (!File.Exists(manifest)) continue;
                        string id = AppId(name, File.ReadAllText(manifest));
                        if (id != null) return id;
                    }
            }
        }
        catch (Exception) { } // the caller has another place to go
        return null;
    }

    /// <summary>Builds the id from the package's full name, "name_version_processor_resource_publisher", and its manifest.</summary>
    internal static string AppId(string fullName, string manifest)
    {
        var parts = fullName.Split('_');
        string app = XDocument.Parse(manifest).Descendants().FirstOrDefault(e => e.Name.LocalName == "Application")?.Attribute("Id")?.Value;
        return parts.Length != 5 || app == null ? null : parts[0] + "_" + parts[4] + "!" + app;
    }
}

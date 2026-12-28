using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;

/// Finds out how to start an app on this computer, and whether it is here at all.
static class Installed
{
    const string AppPaths = @"\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\";

    public static bool Has(App app) => app.Id == "" || Start(app) is not null;

    /// What to hand to Explorer to start the app, or null if it is not installed.
    public static string? Start(App app)
    {
        string? path = null;
        if (app.Id.StartsWith("HKEY_"))
        {
            int cut = app.Id.LastIndexOf('\\');
            path = Registry.GetValue(app.Id[..cut], app.Id[(cut + 1)..], null) as string;
        }
        else if (app.Id.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !app.Id.Contains('\\'))
            path = Registry.GetValue("HKEY_CURRENT_USER" + AppPaths + app.Id, "", null) as string
                ?? Registry.GetValue("HKEY_LOCAL_MACHINE" + AppPaths + app.Id, "", null) as string;
        else
        {
            string item = @"shell:AppsFolder\" + app.Id;
            var kind = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");      // IShellItem
            if (Native.SHCreateItemFromParsingName(item, 0, ref kind, out nint found) != 0) return null;
            Marshal.Release(found);
            return item;
        }
        path = path?.Trim('"').Replace('/', '\\');
        return File.Exists(path) ? $"\"{path}\"" : null;
    }
}

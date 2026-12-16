using System.Diagnostics;
using System.IO;
using System.Management;

namespace Crashlens;

/// <summary>Who made a driver file and which device uses it, so "nvlddmkm.sys" becomes something a person recognizes.</summary>
public sealed record DriverInfo(string File, string? Company, string? Service, IReadOnlyList<string> Devices)
{
    static readonly Dictionary<string, DriverInfo> Cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads version info and WMI; slow (WMI), so call it off the UI thread. Never throws.</summary>
    public static DriverInfo Find(string file)
    {
        lock (Cache) if (Cache.TryGetValue(file, out var hit)) return hit;

        string? company = null, service = null;
        var devices = new List<string>();
        // Most drivers live in System32\drivers; graphics and many others run straight from the DriverStore,
        // so the path WMI reports wins when there is one.
        string path = Path.Combine(Environment.SystemDirectory, "drivers", file);
        try
        {
            string like = file.Replace("'", "''").Replace("_", "[_]");
            using (var q = new ManagementObjectSearcher($"SELECT Name, PathName FROM Win32_SystemDriver WHERE PathName LIKE '%\\\\{like}'"))
                foreach (ManagementObject o in q.Get())
                    using (o)
                    {
                        service ??= o["Name"] as string;
                        if (o["PathName"] is string p && p.Length > 0) path = FullPath(p);
                    }
            if (service is not null)
                using (var q = new ManagementObjectSearcher($"SELECT Name FROM Win32_PnPEntity WHERE Service = '{service.Replace("'", "''")}'"))
                    foreach (ManagementObject o in q.Get())
                        using (o) if (o["Name"] is string n && !devices.Contains(n)) devices.Add(n);
        }
        catch (Exception e) when (e is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            Log.Write($"Driver lookup for {file} failed: {e.Message}");
        }
        try
        {
            if (System.IO.File.Exists(path) && FileVersionInfo.GetVersionInfo(path).CompanyName?.Trim() is { Length: > 0 } c) company = c;
        }
        catch (IOException) { }

        var info = new DriverInfo(file, company, service, devices);
        lock (Cache) Cache[file] = info;
        return info;
    }

    /// <summary>"\SystemRoot\...", "System32\..." and "\??\C:\..." as a normal path.</summary>
    static string FullPath(string p)
    {
        p = p.Trim('"').Replace(@"\??\", "");
        string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        if (p.StartsWith(@"\SystemRoot\", StringComparison.OrdinalIgnoreCase)) return Path.Combine(win, p[@"\SystemRoot\".Length..]);
        if (p.StartsWith(@"System32\", StringComparison.OrdinalIgnoreCase)) return Path.Combine(win, p);
        return Environment.ExpandEnvironmentVariables(p);
    }
}

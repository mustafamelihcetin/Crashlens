using System.Diagnostics.Eventing.Reader;
using System.IO;
using Crashlens.Core;

namespace Crashlens;

/// <summary>Reads crash-related events from the Windows System log, and the crash dumps Windows kept.</summary>
public static class EventSource
{
    public const int Days = 180;
    private const long MaxDumpBytes = 64L * 1024 * 1024; // small dumps only; a full MEMORY.DMP is not read

    /// <summary>Where locked dumps are copied, once, with the user's consent (see <see cref="CopyLockedDumps"/>).</summary>
    public static string CacheFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Crashlens", "Dumps");

    /// <summary>Dumps found on the last read that Windows keeps locked to administrators and that have no copy yet.</summary>
    public static int LockedDumps { get; private set; }

    /// <summary>Runs elevated: copies the dumps Windows locked to administrators where this app can read them.</summary>
    public static void CopyLockedDumps()
    {
        Directory.CreateDirectory(CacheFolder);
        foreach (var folder in DumpFolders())
            try
            {
                foreach (var f in Directory.GetFiles(folder, "*.dmp"))
                {
                    var to = Path.Combine(CacheFolder, Path.GetFileName(f));
                    if (!File.Exists(to) && new FileInfo(f).Length <= MaxDumpBytes) File.Copy(f, to);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>The default dump folder, plus the one set in the registry if it was changed.</summary>
    public static IEnumerable<string> DumpFolders()
    {
        var folders = new List<string> { Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Minidump") };
        try
        {
            using var key = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\CrashControl");
            if (key?.GetValue("MinidumpDir") is string dir && dir.Length > 0)
                folders.Add(Environment.ExpandEnvironmentVariables(dir));
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
        return folders.Select(f => Path.GetFullPath(f).TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase);
    }

    public static List<CrashEvent> Read(int days = Days)
    {
        var found = new List<CrashEvent>();
        foreach (var xml in Query(EventParser.Sources, days))
            try { if (EventParser.Parse(xml) is { } e) found.Add(e); } catch (System.Xml.XmlException) { }
        found.AddRange(LiveGraphicsReports(days));
        return AttachDumps(EventParser.Merge(found), days);
    }

    public static List<MemoryTest> ReadMemoryTests(int days = Days)
    {
        var found = new List<MemoryTest>();
        foreach (var xml in Query(EventParser.MemoryTestSources, days))
            try { if (EventParser.ParseMemoryTest(xml) is { } t) found.Add(t); } catch (System.Xml.XmlException) { }
        return found;
    }

    /// <summary>
    /// Graphics hangs Windows recovered from without a blue screen leave a live kernel dump in
    /// LiveKernelReports\WATCHDOG. Only the file's name and time are used; the folder is often locked, then nothing is found.
    /// </summary>
    private static IEnumerable<CrashEvent> LiveGraphicsReports(int days)
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "LiveKernelReports", "WATCHDOG");
        var since = DateTime.Now.AddDays(-days);
        string[] files;
        try { files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.dmp") : []; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { yield break; }
        foreach (var f in files)
        {
            DateTime t;
            try { t = File.GetLastWriteTime(f); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
            if (t >= since) yield return new CrashEvent(t, CrashKind.GpuReset, Detail: Path.GetFileName(f));
        }
    }

    public static List<ChangeEvent> ReadChanges(int days = Days)
    {
        var found = new List<ChangeEvent>();
        foreach (var xml in Query(EventParser.ChangeSources, days))
            try { if (EventParser.ParseChange(xml) is { } c) found.Add(c); } catch (System.Xml.XmlException) { }
        return EventParser.FirstInstalls(found);
    }

    /// <summary>
    /// Where the history really starts: the System log is a fixed-size ring, so on a busy PC it may hold
    /// far less than <see cref="Days"/>. Before this point "no crashes" only means "no record".
    /// </summary>
    public static DateTime HistoryStart(int days = Days)
    {
        var start = DateTime.Now.AddDays(-days);
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName));
            using var first = reader.ReadEvent();
            if (first?.TimeCreated is { } t && t > start) start = t;
        }
        catch (EventLogException) { }
        catch (UnauthorizedAccessException) { }
        return start;
    }

    /// <summary>Gives each blue screen what its dump says; dumps whose log entry is gone become events of their own.</summary>
    private static List<CrashEvent> AttachDumps(List<CrashEvent> events, int days)
    {
        foreach (var (path, report) in ReadDumps(days))
        {
            var local = report.TimeUtc.ToLocalTime();
            int at = events.FindIndex(e => e.Kind == CrashKind.BlueScreen && (
                string.Equals(e.DumpPath, path, StringComparison.OrdinalIgnoreCase) ||
                (e.BugCheckCode == report.BugCheckCode && Math.Abs((e.Time - local).TotalMinutes) < 15)));
            if (at >= 0)
                events[at] = events[at] with { DumpPath = path, Dump = report };
            else
                events.Add(new CrashEvent(local, CrashKind.BlueScreen, report.BugCheckCode,
                    report.Parameters.Select(p => $"0x{p:x}").ToList(), path, Dump: report));
        }
        return events.OrderBy(e => e.Time).ToList();
    }

    private static List<(string Path, DumpReport Report)> ReadDumps(int days)
    {
        // Originals first, then the copies; a dump is read once, from wherever it can be read.
        var files = new List<string>();
        foreach (var folder in DumpFolders().Append(CacheFolder))
            try { files.AddRange(Directory.GetFiles(folder, "*.dmp")); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }

        var since = DateTime.Now.AddDays(-days);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var found = new List<(string, DumpReport)>();
        foreach (var f in files)
        {
            string name = Path.GetFileName(f);
            if (done.Contains(name)) continue;
            try
            {
                var info = new FileInfo(f);
                if (info.Length > MaxDumpBytes || info.LastWriteTime < since) continue;
                var r = Minidump.Read(File.ReadAllBytes(f));
                done.Add(name);
                if (r is not null && r.TimeUtc != DateTime.MinValue) found.Add((f, r));
            }
            catch (UnauthorizedAccessException) { locked.Add(name); }
            catch (IOException) { }
        }
        LockedDumps = locked.Count(n => !done.Contains(n));
        return found;
    }

    /// <summary>The XPath filter for these providers and event ids within the last <paramref name="days"/>.</summary>
    public static string Filter((string Provider, int[] Ids)[] sources, int? days)
    {
        string which = string.Join(" or ", sources.Select(s =>
            $"(Provider[@Name='{s.Provider}'] and ({string.Join(" or ", s.Ids.Select(i => $"EventID={i}"))}))"));
        string time = days is { } d ? $" and TimeCreated[timediff(@SystemTime) <= {(long)TimeSpan.FromDays(d).TotalMilliseconds}]" : "";
        return $"*[System[({which}){time}]]";
    }

    private static List<string> Query((string Provider, int[] Ids)[] sources, int days)
    {
        string xpath = Filter(sources, days);

        var found = new List<string>();
        try
        {
            using var reader = new EventLogReader(new EventLogQuery("System", PathType.LogName, xpath));
            for (var rec = reader.ReadEvent(); rec is not null; rec = reader.ReadEvent())
                using (rec) found.Add(rec.ToXml());
        }
        catch (EventLogException e) { Log.Write("System log query failed: " + e.Message); }
        catch (UnauthorizedAccessException e) { Log.Write("System log not readable: " + e.Message); }
        return found;
    }

    /// <summary>
    /// Tells when a new crash-related record is written while Crashlens runs: hardware errors, graphics resets
    /// and disk errors do not restart the PC, so they would otherwise wait for the next start.
    /// </summary>
    public static EventLogWatcher? Watch(Action changed)
    {
        try
        {
            var w = new EventLogWatcher(new EventLogQuery("System", PathType.LogName, Filter(EventParser.Sources, null)));
            w.EventRecordWritten += (_, e) => { e.EventRecord?.Dispose(); changed(); };
            w.Enabled = true;
            return w;
        }
        catch (Exception e) when (e is EventLogException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Write("Live watch unavailable: " + e.Message);
            return null;
        }
    }
}

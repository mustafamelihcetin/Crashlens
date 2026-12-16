using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Crashlens.Core;

/// <summary>Turns the XML of a System-log event into a <see cref="CrashEvent"/>.</summary>
public static partial class EventParser
{
    public const string BugCheckProvider = "Microsoft-Windows-WER-SystemErrorReporting";
    public const string KernelPowerProvider = "Microsoft-Windows-Kernel-Power";
    public const string WheaProvider = "Microsoft-Windows-WHEA-Logger";

    public const string DisplayProvider = "Display";
    public const string DiskProvider = "disk";
    public const string NtfsProvider = "Microsoft-Windows-Ntfs";
    public const string NvmeProvider = "stornvme";
    public const string EventLogProvider = "EventLog";
    public const string MemoryTestProvider = "Microsoft-Windows-MemoryDiagnostics-Results";

    /// <summary>
    /// What is worth reading, per provider: bug checks (1001), kernel power (41), unexpected shutdown (6008),
    /// WHEA hardware errors, graphics resets (4101), and disk trouble (bad block 7, paging error 51,
    /// retried I/O 153, NTFS damage 55, NVMe controller error 11).
    /// </summary>
    public static readonly (string Provider, int[] Ids)[] Sources =
    [
        (BugCheckProvider, [1001]),
        (KernelPowerProvider, [41]),
        (EventLogProvider, [6008]),
        (WheaProvider, [17, 18, 19, 20, 47]),
        (DisplayProvider, [4101]),
        (DiskProvider, [7, 51, 153]),
        (NtfsProvider, [55]),
        (NvmeProvider, [11]),
    ];

    /// <summary>Windows Memory Diagnostic: 1101/1201 found no errors, 1102/1202 found errors.</summary>
    public static readonly (string Provider, int[] Ids)[] MemoryTestSources = [(MemoryTestProvider, [1101, 1102, 1201, 1202])];

    private static readonly XNamespace Ns = "http://schemas.microsoft.com/win/2004/08/events/event";

    /// <summary>Returns null for events that are not a crash (other providers, clean records).</summary>
    public static CrashEvent? Parse(string xml)
    {
        var doc = XDocument.Parse(xml);
        var sys = doc.Root?.Element(Ns + "System");
        if (sys is null) return null;

        string provider = sys.Element(Ns + "Provider")?.Attribute("Name")?.Value ?? "";
        int id = int.TryParse(sys.Element(Ns + "EventID")?.Value, out var i) ? i : 0;
        var timeText = sys.Element(Ns + "TimeCreated")?.Attribute("SystemTime")?.Value;
        if (timeText is null || !DateTime.TryParse(timeText, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
            return null;
        var time = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();

        var data = doc.Root!.Element(Ns + "EventData")?.Elements(Ns + "Data").ToList() ?? [];
        string? Named(string name) => data.FirstOrDefault(d => (string?)d.Attribute("Name") == name)?.Value;

        if (provider == BugCheckProvider && id == 1001)
        {
            // param1: "0x0000000a (0x..., 0x..., 0x..., 0x...)", param2: dump path.
            var text = data.ElementAtOrDefault(0)?.Value ?? "";
            var (code, ps) = ParseBugCheckText(text);
            if (code is null) return null;
            return new CrashEvent(time, CrashKind.BlueScreen, code, ps, NullIfEmpty(data.ElementAtOrDefault(1)?.Value));
        }

        if (provider == KernelPowerProvider && id == 41)
        {
            uint bc = ParseUInt(Named("BugcheckCode"));
            bool button = ParseUInt(Named("PowerButtonTimestamp")) != 0 ||
                          string.Equals(Named("LongPowerButtonPressDetected"), "true", StringComparison.OrdinalIgnoreCase);
            if (bc != 0)
            {
                // The matching 1001 event carries the same bug check with its dump; this is the fallback.
                var ps = new[] { "BugcheckParameter1", "BugcheckParameter2", "BugcheckParameter3", "BugcheckParameter4" }
                    .Select(n => Named(n) ?? "").ToList();
                return new CrashEvent(time, CrashKind.BlueScreen, bc, ps);
            }
            return new CrashEvent(time, button ? CrashKind.PowerButton : CrashKind.SuddenReset);
        }

        if (provider == WheaProvider)
        {
            var detail = Named("ErrorSource") ?? Named("ErrorType") ?? Named("Component");
            return new CrashEvent(time, CrashKind.HardwareError, Detail: detail, Whea: ParseWhea(id, Named));
        }

        if (provider == EventLogProvider && id == 6008)
            return new CrashEvent(time, CrashKind.SuddenReset, Detail: UnexpectedShutdown);

        if (provider == DisplayProvider && id == 4101)
            return new CrashEvent(time, CrashKind.GpuReset, Detail: NullIfEmpty(data.ElementAtOrDefault(0)?.Value));

        if ((provider == DiskProvider && id is 7 or 51 or 153) || (provider == NtfsProvider && id == 55) || (provider == NvmeProvider && id == 11))
        {
            string what = id switch
            {
                7 => Loc.T("bad block", "bozuk blok"), 51 => Loc.T("paging error", "sayfalama hatası"),
                153 => Loc.T("read/write retried", "okuma/yazma yeniden denendi"), 55 => Loc.T("file system damage", "dosya sistemi hasarı"),
                _ => Loc.T("controller error", "denetleyici hatası"),
            };
            string device = NullIfEmpty(Named("DriveName") ?? data.ElementAtOrDefault(0)?.Value) ?? provider;
            return new CrashEvent(time, CrashKind.DiskError, Detail: $"{device} · {what} ({provider} {id})");
        }

        return null;
    }

    /// <summary>Detail of a reset known only from event 6008; dropped when a richer record of the same stop exists.</summary>
    public const string UnexpectedShutdown = "EventLog 6008";

    /// <summary>
    /// Which part a WHEA record names: 17 is a corrected PCIe error, 19 a corrected machine check (CPU),
    /// 47 a corrected memory error, 18 a fatal machine check, 20 a fatal error of another source.
    /// The CPU core is the APIC id; a PCIe device is named by its hardware id or bus address.
    /// </summary>
    private static WheaInfo ParseWhea(int id, Func<string, string?> named)
    {
        int? core = int.TryParse(named("ApicId"), NumberStyles.Integer, CultureInfo.InvariantCulture, out var a) ? a : null;
        string? device = NullIfEmpty(named("PrimaryDeviceName"));
        if (device is null && named("Bus") is { } bus)
        {
            string vendor = VendorName(named("VendorID"));
            device = $"PCIe {bus}:{named("Device")}.{named("Function")}" + (vendor.Length > 0 ? $" ({vendor})" : "");
        }
        return id switch
        {
            17 => new WheaInfo(HardwarePart.Pcie, false, Device: device),
            19 => new WheaInfo(HardwarePart.Cpu, false, core),
            47 => new WheaInfo(HardwarePart.Memory, false),
            18 => new WheaInfo(core is null ? HardwarePart.Unknown : HardwarePart.Cpu, true, core),
            _ => new WheaInfo(device is null ? HardwarePart.Unknown : HardwarePart.Pcie, true, core, device),
        };
    }

    /// <summary>The makers whose PCIe vendor ids people meet most; empty when unknown.</summary>
    public static string VendorName(string? id)
    {
        uint v = ParseUInt(id);
        return v switch
        {
            0x10DE => "NVIDIA", 0x1002 => "AMD", 0x1022 => "AMD", 0x8086 => "Intel", 0x144D => "Samsung",
            0x15B7 => "WD / SanDisk", 0x1987 => "Phison", 0x10EC => "Realtek", 0x1B21 => "ASMedia",
            0x126F => "Silicon Motion", 0x1C5C => "SK hynix", 0x1E0F => "Kioxia", 0x2646 => "Kingston", 0x1CC1 => "ADATA",
            0x14E4 => "Broadcom", 0x168C => "Qualcomm Atheros", 0x17CB => "Qualcomm", 0x1179 => "Toshiba", 0xC0A9 => "Crucial / Micron",
            _ => v == 0 ? "" : $"0x{v:X4}",
        };
    }

    /// <summary>A Windows Memory Diagnostic result, or null for any other event.</summary>
    public static MemoryTest? ParseMemoryTest(string xml)
    {
        var doc = XDocument.Parse(xml);
        var sys = doc.Root?.Element(Ns + "System");
        if (sys is null || sys.Element(Ns + "Provider")?.Attribute("Name")?.Value != MemoryTestProvider) return null;
        int id = int.TryParse(sys.Element(Ns + "EventID")?.Value, out var i) ? i : 0;
        var timeText = sys.Element(Ns + "TimeCreated")?.Attribute("SystemTime")?.Value;
        if (id is not (1101 or 1102 or 1201 or 1202) || timeText is null || !DateTime.TryParse(timeText, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
            return null;
        return new MemoryTest(DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime(), id is 1101 or 1201);
    }

    public const string ServiceManagerProvider = "Service Control Manager";
    public const string WindowsUpdateProvider = "Microsoft-Windows-WindowsUpdateClient";

    /// <summary>System changes: 7045 (service installed), 19 (update installed).</summary>
    public static readonly (string Provider, int[] Ids)[] ChangeSources = [(ServiceManagerProvider, [7045]), (WindowsUpdateProvider, [19])];

    /// <summary>Routine updates that change no driver or kernel code: Store apps, Defender, MSRT, security platform.</summary>
    [GeneratedRegex(@"^[0-9A-Z]{12}-|KB2267602|KB4052623|KB890830|KB5007651")]
    private static partial Regex RoutineUpdateRegex();

    /// <summary>A new kernel driver or a meaningful Windows update; null for anything else.</summary>
    public static ChangeEvent? ParseChange(string xml)
    {
        var doc = XDocument.Parse(xml);
        var sys = doc.Root?.Element(Ns + "System");
        if (sys is null) return null;
        string provider = sys.Element(Ns + "Provider")?.Attribute("Name")?.Value ?? "";
        int id = int.TryParse(sys.Element(Ns + "EventID")?.Value, out var i) ? i : 0;
        var timeText = sys.Element(Ns + "TimeCreated")?.Attribute("SystemTime")?.Value;
        if (timeText is null || !DateTime.TryParse(timeText, CultureInfo.InvariantCulture,
                DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc))
            return null;
        var time = DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToLocalTime();
        var data = doc.Root!.Element(Ns + "EventData")?.Elements(Ns + "Data").ToList() ?? [];
        string? Named(string name) => data.FirstOrDefault(d => (string?)d.Attribute("Name") == name)?.Value;

        if (provider == ServiceManagerProvider && id == 7045)
        {
            // The service type text is localized; a kernel driver is recognized by its .sys image instead.
            var image = Named("ImagePath")?.Trim().Trim('"') ?? "";
            if (!image.EndsWith(".sys", StringComparison.OrdinalIgnoreCase)) return null;
            return new ChangeEvent(time, ChangeKind.Driver, Path.GetFileName(image));
        }
        if (provider == WindowsUpdateProvider && id == 19)
        {
            var title = Named("updateTitle")?.Trim();
            if (string.IsNullOrEmpty(title) || RoutineUpdateRegex().IsMatch(title)) return null;
            return new ChangeEvent(time, ChangeKind.Update, title);
        }
        return null;
    }

    /// <summary>Some drivers re-install themselves at every boot; only the first install is a change.</summary>
    public static List<ChangeEvent> FirstInstalls(IEnumerable<ChangeEvent> changes) =>
        changes.OrderBy(c => c.Time)
               .GroupBy(c => (c.Kind, Name: c.Name.ToLowerInvariant()))
               .Select(g => g.First())
               .OrderBy(c => c.Time)
               .ToList();

    /// <summary>Parses "0x0000000a (0x1, 0x2, 0x0, 0xfffff806)" into a code and its four parameters.</summary>
    public static (uint? Code, IReadOnlyList<string> Parameters) ParseBugCheckText(string text)
    {
        var m = BugCheckRegex().Match(text);
        if (!m.Success) return (null, []);
        uint code = uint.Parse(m.Groups[1].Value, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        var ps = m.Groups[2].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return (code, ps);
    }

    /// <summary>Drops a kernel-power record that only repeats a bug check already reported by event 1001.</summary>
    public static List<CrashEvent> Merge(IEnumerable<CrashEvent> events)
    {
        var list = events.OrderBy(e => e.Time).ToList();
        var result = new List<CrashEvent>();
        foreach (var e in list)
        {
            bool dup = e.Kind == CrashKind.BlueScreen && result.Any(r =>
                r.Kind == CrashKind.BlueScreen && r.BugCheckCode == e.BugCheckCode &&
                Math.Abs((r.Time - e.Time).TotalMinutes) < 10);
            if (dup)
            {
                // Keep the record that knows the dump path.
                int at = result.FindLastIndex(r => r.Kind == CrashKind.BlueScreen && r.BugCheckCode == e.BugCheckCode);
                if (result[at].DumpPath is null && e.DumpPath is not null) result[at] = e;
                continue;
            }
            result.Add(e);
        }
        // A sudden reset logged around a blue screen is the same incident.
        result.RemoveAll(e => e.Kind == CrashKind.SuddenReset && result.Any(r =>
            r.Kind == CrashKind.BlueScreen && Math.Abs((e.Time - r.Time).TotalMinutes) < 10));
        // Event 6008 is written at the next boot, next to kernel-power 41 or the bug check: keep it only when it stands alone.
        result.RemoveAll(e => e.Detail == UnexpectedShutdown && result.Any(r =>
            r != e && r.Kind is CrashKind.BlueScreen or CrashKind.SuddenReset or CrashKind.PowerButton &&
            r.Detail != UnexpectedShutdown && Math.Abs((e.Time - r.Time).TotalMinutes) < 10));
        // A failing or unplugged disk logs the same error dozens of times a second: one burst is one event.
        var disk = result.Where(e => e.Kind == CrashKind.DiskError).OrderBy(e => e.Time).ToList();
        result.RemoveAll(e => e.Kind == CrashKind.DiskError);
        foreach (var g in disk.GroupBy(e => e.Detail))
        {
            CrashEvent? head = null;
            int n = 0;
            foreach (var e in g)
            {
                if (head is not null && (e.Time - head.Time).TotalMinutes < 30) { n++; continue; }
                if (head is not null) result.Add(Burst(head, n));
                head = e;
                n = 1;
            }
            if (head is not null) result.Add(Burst(head, n));
        }
        result = result.OrderBy(e => e.Time).ToList();
        // A graphics reset is logged twice (event 4101 and a live dump): count it once.
        var gpu = result.Where(e => e.Kind == CrashKind.GpuReset).ToList();
        for (int i = 1; i < gpu.Count; i++)
            if ((gpu[i].Time - gpu[i - 1].Time).TotalMinutes < 2) result.Remove(gpu[i]);
        return result;
    }

    private static CrashEvent Burst(CrashEvent first, int count) => count > 1 ? first with { Detail = $"{first.Detail} ×{count}" } : first;

    private static uint ParseUInt(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return 0;
        s = s.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return ulong.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var h) ? (uint)Math.Min(h, uint.MaxValue) : 0;
        return ulong.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var d) ? (uint)Math.Min(d, uint.MaxValue) : 0;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    [GeneratedRegex(@"0x([0-9a-fA-F]{1,8})\s*\(([^)]*)\)")]
    private static partial Regex BugCheckRegex();
}

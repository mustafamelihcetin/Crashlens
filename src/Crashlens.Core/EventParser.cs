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

    /// <summary>The event ids worth reading: 1001 (bug check), 41 (kernel power), WHEA 17/18/19/20/47.</summary>
    public static readonly int[] EventIds = [1001, 41, 17, 18, 19, 20, 47];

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
            return new CrashEvent(time, CrashKind.HardwareError, Detail: detail);
        }

        return null;
    }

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
        return result;
    }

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

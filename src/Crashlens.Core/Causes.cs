namespace Crashlens.Core;

public enum CauseKind { Hardware, Driver, Power, Graphics, Disk }

/// <summary>One possible cause and its share of the evidence (0–1). The shares add up to 1.</summary>
public sealed record CauseShare(CauseKind Kind, double Share, int Signals);

/// <summary>
/// How the evidence of the last 30 days splits between the usual causes. Not a probability: a weighting
/// of what was recorded, so a person can see at a glance which way the records lean and how lopsided it is.
/// Weights follow the strength of each signal: a fault address inside a driver or a failed memory test
/// counts far more than one sudden reset.
/// </summary>
public static class Causes
{
    public static IReadOnlyList<CauseShare> Split(IReadOnlyList<CrashEvent> events, DateTime now, IReadOnlyList<MemoryTest>? memoryTests = null)
    {
        var recent = events.Where(e => e.Time >= now.AddDays(-Summary.RecentDays) && e.Time <= now).ToList();
        var stops = recent.Where(e => e.IsStop).ToList();
        var score = new Dictionary<CauseKind, (double W, int N)>();
        void Add(CauseKind k, double w) { var (a, n) = score.GetValueOrDefault(k); score[k] = (a + w, n + 1); }

        foreach (var e in stops)
        {
            if (e.Dump?.Prime is { } p)
                Add(p.Module.Name.StartsWith("nvlddmkm", StringComparison.OrdinalIgnoreCase) || p.Module.Name.StartsWith("amdkmdag", StringComparison.OrdinalIgnoreCase) || p.Module.Name.StartsWith("igdkmd", StringComparison.OrdinalIgnoreCase)
                    ? CauseKind.Graphics : CauseKind.Driver,
                    p.Source switch { EvidenceSource.BugCheckAddress => 3, EvidenceSource.Stack => 2, _ => 1 });
            else if (e.Dump?.KernelOnly == true) Add(CauseKind.Hardware, 2);
            else if (e.BugCheckCode is 0x116 or 0x117 or 0x119 or 0x141) Add(CauseKind.Graphics, 2);
            else if (e.BugCheckCode is 0x124 or 0x101 or 0x1A or 0x7F or 0x109) Add(CauseKind.Hardware, 2);
            else if (e.BugCheckCode is 0x7A or 0x77 or 0x154 or 0xF4) Add(CauseKind.Disk, 2);
            else if (e.Kind == CrashKind.BlueScreen) Add(CauseKind.Driver, 0.5);

            if (e.Kind == CrashKind.SuddenReset) Add(CauseKind.Power, 1);
            if (e.Kind == CrashKind.PowerButton) Add(CauseKind.Power, 0.5);
            if (e.Kind == CrashKind.HardwareError) Add(CauseKind.Hardware, 4);
        }

        int codes = stops.Where(e => e.BugCheckCode is not null).Select(e => e.BugCheckCode!.Value).Distinct().Count();
        if (codes >= 2 && stops.Count(e => e.Kind == CrashKind.BlueScreen) >= Summary.MixedCodesMinimum) Add(CauseKind.Hardware, 2 * (codes - 1));

        foreach (var e in recent.Where(e => !e.IsStop))
        {
            if (e.Kind == CrashKind.HardwareError) Add(CauseKind.Hardware, e.Whea?.Part == HardwarePart.Pcie ? 0.3 : 1.5);
            if (e.Kind == CrashKind.GpuReset) Add(CauseKind.Graphics, 1);
            if (e.Kind == CrashKind.DiskError) Add(CauseKind.Disk, 0.25);
        }
        if (memoryTests?.Any(t => !t.Passed && t.Time >= now.AddDays(-90)) == true) Add(CauseKind.Hardware, 10);

        double total = score.Values.Sum(v => v.W);
        if (total <= 0) return [];
        return score.Select(kv => new CauseShare(kv.Key, kv.Value.W / total, kv.Value.N))
                    .OrderByDescending(c => c.Share).ToList();
    }

    public static string Name(CauseKind k) => k switch
    {
        CauseKind.Hardware => Loc.T("RAM or CPU", "RAM ya da işlemci"),
        CauseKind.Driver => Loc.T("A driver", "Bir sürücü"),
        CauseKind.Power => Loc.T("Power or freezes", "Güç ya da donma"),
        CauseKind.Graphics => Loc.T("Graphics card", "Ekran kartı"),
        _ => Loc.T("Disk", "Disk"),
    };
}

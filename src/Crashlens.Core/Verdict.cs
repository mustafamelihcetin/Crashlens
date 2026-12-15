namespace Crashlens.Core;

public enum VerdictLevel { Calm, Warning, Serious }

/// <summary>The one answer the screen leads with: the most likely cause and the first thing to do.</summary>
public sealed record Verdict(VerdictLevel Level, string Headline, string FirstStep);

/// <summary>One week of the timeline.</summary>
public sealed record WeekBucket(DateTime Start, int BlueScreens, int Resets, int Other)
{
    public int Total => BlueScreens + Resets + Other;
}

public static class Summary
{
    /// <summary>Picks the strongest conclusion, in the same order of evidence the notes use.</summary>
    public static Verdict Decide(IReadOnlyList<CrashEvent> events, DateTime now)
    {
        var recent = events.Where(e => e.Time >= now.AddDays(-30)).ToList();
        if (recent.Count == 0)
            return new Verdict(VerdictLevel.Calm,
                Loc.T("No crashes in the last 30 days", "Son 30 günde çökme yok"),
                Loc.T("Nothing to do. Crashlens keeps watching.", "Yapılacak bir şey yok. Crashlens izlemeye devam ediyor."));

        var level = recent.Count >= 5 ? VerdictLevel.Serious : VerdictLevel.Warning;

        var repeat = events.Where(e => e.Dump?.Prime is not null)
                           .GroupBy(e => e.Dump!.Prime!.Module.Name, StringComparer.OrdinalIgnoreCase)
                           .OrderByDescending(g => g.Count()).FirstOrDefault();
        if (repeat is { } r && r.Count() >= 2)
            return new Verdict(level,
                Loc.T($"Most likely a driver: {r.Key}", $"Büyük olasılıkla bir sürücü: {r.Key}"),
                Loc.T($"Update, roll back or remove the software that installed {r.Key}.", $"{r.Key} sürücüsünü kuran yazılımı güncelle, geri al ya da kaldır."));

        var codes = recent.Where(e => e.BugCheckCode is not null).Select(e => e.BugCheckCode!.Value).Distinct().Count();
        bool whea = recent.Any(e => e.Kind == CrashKind.HardwareError);
        var dumps = events.Where(e => e.Dump is { Suspects.Count: > 0 }).ToList();
        bool kernelOnly = dumps.Count > 0 && dumps.All(e => e.Dump!.KernelOnly);
        if (whea || codes >= 2 || kernelOnly)
            return new Verdict(level,
                Loc.T("Most likely hardware instability (RAM or CPU)", "Büyük olasılıkla donanım kararsızlığı (RAM ya da işlemci)"),
                Loc.T("Test the RAM with MemTest86 or TestMem5; reset BIOS overclocks (XMP/EXPO, PBO) to defaults while testing.",
                      "RAM'i MemTest86 ya da TestMem5 ile test et; test sırasında BIOS hız aşırtmalarını (XMP/EXPO, PBO) varsayılana al."));

        if (codes == 1 && recent.Count(e => e.Kind == CrashKind.BlueScreen) >= 2)
            return new Verdict(level,
                Loc.T("Most likely one driver or device", "Büyük olasılıkla tek bir sürücü ya da cihaz"),
                Loc.T("Update or roll back the drivers that changed most recently (GPU, chipset, network).",
                      "En son değişen sürücüleri güncelle ya da geri al (ekran kartı, yonga seti, ağ)."));

        if (recent.Count(e => e.Kind == CrashKind.SuddenReset) >= 3)
            return new Verdict(level,
                Loc.T("Hard freezes or power loss", "Tam donma ya da güç kaybı"),
                Loc.T("Check the PSU and power cable; watch temperatures under load.", "PSU'yu ve güç kablosunu kontrol et; yük altında sıcaklıkları izle."));

        return new Verdict(VerdictLevel.Warning,
            Loc.T("Isolated crashes, no clear pattern yet", "Tek tük çökmeler, henüz net bir örüntü yok"),
            Loc.T("Keep Crashlens running; a pattern shows after a few more events.", "Crashlens açık kalsın; birkaç olay daha olunca örüntü belirir."));
    }

    /// <summary>Crashes per week from <paramref name="start"/> to <paramref name="now"/>, weeks starting on Monday.</summary>
    public static List<WeekBucket> Weekly(IReadOnlyList<CrashEvent> events, DateTime start, DateTime now)
    {
        var first = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7));
        var weeks = new List<WeekBucket>();
        for (var w = first; w <= now; w = w.AddDays(7))
        {
            var inWeek = events.Where(e => e.Time >= w && e.Time < w.AddDays(7)).ToList();
            weeks.Add(new WeekBucket(w,
                inWeek.Count(e => e.Kind == CrashKind.BlueScreen),
                inWeek.Count(e => e.Kind == CrashKind.SuddenReset),
                inWeek.Count(e => e.Kind is CrashKind.PowerButton or CrashKind.HardwareError)));
        }
        return weeks;
    }
}

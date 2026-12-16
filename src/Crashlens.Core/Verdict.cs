namespace Crashlens.Core;

public enum VerdictLevel { Calm, Warning, Serious }

/// <summary>How much the evidence supports the verdict, shown next to it so a guess never reads like a fact.</summary>
public enum Confidence { Weak, Moderate, Strong }

/// <summary>The one answer the screen leads with: the most likely cause, how sure that is, and the first thing to do.</summary>
public sealed record Verdict(VerdictLevel Level, string Headline, string FirstStep, Confidence? Confidence = null);

/// <summary>One week of the timeline.</summary>
public sealed record WeekBucket(DateTime Start, int BlueScreens, int Resets, int Other)
{
    public int Total => BlueScreens + Resets + Other;
}

public static class Summary
{
    /// <summary>The window the verdict looks at. Older history still shows in the list and the timeline.</summary>
    public const int RecentDays = 30;

    /// <summary>Different stop codes say "hardware" only once there are enough of them to be a pattern.</summary>
    public const int MixedCodesMinimum = 3;

    /// <summary>Picks the strongest conclusion, in the same order of evidence the notes use.</summary>
    public static Verdict Decide(IReadOnlyList<CrashEvent> events, DateTime now, IReadOnlyList<MemoryTest>? memoryTests = null)
    {
        var recent = events.Where(e => e.Time >= now.AddDays(-RecentDays) && e.Time <= now).ToList();
        var stops = recent.Where(e => e.IsStop).ToList();
        var failedTest = memoryTests?.Where(t => !t.Passed && t.Time >= now.AddDays(-90)).OrderByDescending(t => t.Time).FirstOrDefault();

        if (failedTest is not null)
            return new Verdict(VerdictLevel.Serious,
                Loc.T("Windows Memory Diagnostic found RAM errors", "Windows Bellek Tanılama RAM hatası buldu"),
                Loc.T("Turn off EXPO/XMP and test each RAM stick on its own; replace the one that fails.",
                      "EXPO/XMP'yi kapat ve RAM'leri tek tek test et; hata veren modülü değiştir."),
                Confidence.Strong);

        if (stops.Count == 0) return Quiet(recent);

        var level = stops.Count >= 5 ? VerdictLevel.Serious : VerdictLevel.Warning;

        // Only crashes of the last 30 days vote: a driver from months ago does not explain this month.
        var dumps = stops.Where(e => e.Dump is not null).Select(e => e.Dump!).ToList();
        var repeat = dumps.Where(d => d.Prime is not null)
                          .GroupBy(d => d.Prime!.Module.Name, StringComparer.OrdinalIgnoreCase)
                          .OrderByDescending(g => g.Count()).FirstOrDefault();
        if (repeat is { } r && r.Count() >= 2)
            return new Verdict(level,
                Loc.T($"Most likely a driver: {r.Key}", $"Büyük olasılıkla bir sürücü: {r.Key}"),
                Loc.T($"Update, roll back or remove the software that installed {r.Key}.", $"{r.Key} sürücüsünü kuran yazılımı güncelle, geri al ya da kaldır."),
                r.Any(d => d.Prime!.Source == EvidenceSource.BugCheckAddress) ? Confidence.Strong : Confidence.Moderate);

        var whea = recent.Where(e => e.Kind == CrashKind.HardwareError).ToList();
        bool wheaSerious = whea.Any(e => e.Whea is null || e.Whea.Fatal || e.Whea.Part is HardwarePart.Cpu or HardwarePart.Memory);
        if (wheaSerious)
        {
            var cores = whea.Where(e => e.Whea?.Core is not null).Select(e => e.Whea!.Core!.Value).Distinct().ToList();
            if (cores.Count == 1 && whea.Count(e => e.Whea?.Core is not null) >= 2)
                return new Verdict(level,
                    Loc.T($"Most likely the CPU: errors keep coming from core {cores[0]}", $"Büyük olasılıkla işlemci: hatalar hep {cores[0]} numaralı çekirdekten geliyor"),
                    Loc.T("Remove CPU overclocks and PBO/Curve Optimizer offsets, update the BIOS. If it continues at stock settings, the CPU may need a warranty claim.",
                          "İşlemci hız aşırtmasını ve PBO/Curve Optimizer ayarlarını kaldır, BIOS'u güncelle. Varsayılan ayarlarda sürerse işlemci için garantiye başvurmak gerekebilir."),
                    Confidence.Strong);
            return new Verdict(level,
                Loc.T("Most likely hardware: the hardware itself reported errors", "Büyük olasılıkla donanım: donanımın kendisi hata bildirdi"),
                Loc.T("Reset BIOS overclocks (XMP/EXPO, PBO) to defaults, then test the RAM with MemTest86 or TestMem5.",
                      "BIOS hız aşırtmalarını (XMP/EXPO, PBO) varsayılana al, ardından RAM'i MemTest86 ya da TestMem5 ile test et."),
                Confidence.Strong);
        }

        int blue = stops.Count(e => e.Kind == CrashKind.BlueScreen);
        int codes = stops.Where(e => e.BugCheckCode is not null).Select(e => e.BugCheckCode!.Value).Distinct().Count();
        var withSuspects = dumps.Where(d => d.Suspects.Count > 0).ToList();
        bool kernelOnly = withSuspects.Count >= 2 && withSuspects.All(d => d.KernelOnly);
        if (kernelOnly || (codes >= 2 && blue >= MixedCodesMinimum))
            return new Verdict(level,
                Loc.T("Most likely hardware instability (RAM or CPU)", "Büyük olasılıkla donanım kararsızlığı (RAM ya da işlemci)"),
                Loc.T("Test the RAM with MemTest86 or TestMem5; reset BIOS overclocks (XMP/EXPO, PBO) to defaults while testing.",
                      "RAM'i MemTest86 ya da TestMem5 ile test et; test sırasında BIOS hız aşırtmalarını (XMP/EXPO, PBO) varsayılana al."),
                kernelOnly && codes >= 2 ? Confidence.Strong : Confidence.Moderate);

        int gpu = recent.Count(e => e.Kind == CrashKind.GpuReset);
        bool gpuCodes = stops.Any(e => e.BugCheckCode is 0x116 or 0x117 or 0x119 or 0x141);
        if (gpu >= 2 || (gpu >= 1 && gpuCodes))
            return new Verdict(level,
                Loc.T("Most likely the graphics driver or card", "Büyük olasılıkla ekran kartı ya da sürücüsü"),
                Loc.T("Reinstall the graphics driver cleanly (DDU, then the latest or the previous stable version); remove any GPU overclock.",
                      "Ekran kartı sürücüsünü temiz kur (DDU, ardından en son ya da bir önceki kararlı sürüm); ekran kartı hız aşırtmasını kaldır."),
                Confidence.Moderate);

        if (codes == 1 && blue >= 2)
            return new Verdict(level,
                Loc.T("Most likely one driver or device", "Büyük olasılıkla tek bir sürücü ya da cihaz"),
                Loc.T("Update or roll back the drivers that changed most recently (GPU, chipset, network).",
                      "En son değişen sürücüleri güncelle ya da geri al (ekran kartı, yonga seti, ağ)."),
                Confidence.Moderate);

        if (recent.Any(e => e.Kind == CrashKind.DiskError))
            return new Verdict(level,
                Loc.T("Possibly the disk: it reported errors around the crashes", "Disk olabilir: çökmelerin çevresinde hata bildirdi"),
                Loc.T("Back up now, then check the disk's health with its maker's tool or CrystalDiskInfo.",
                      "Önce yedek al, sonra diskin sağlığını üreticisinin aracıyla ya da CrystalDiskInfo ile kontrol et."),
                Confidence.Moderate);

        if (stops.Count(e => e.Kind == CrashKind.SuddenReset) >= 3)
            return new Verdict(level,
                Loc.T("Hard freezes or power loss", "Tam donma ya da güç kaybı"),
                Loc.T("Check the power supply (PSU) and power cable; watch temperatures under load.", "Güç kaynağını (PSU) ve güç kablosunu kontrol et; yük altında sıcaklıkları izle."),
                Confidence.Weak);

        return new Verdict(VerdictLevel.Warning,
            Loc.T("Isolated crashes, no clear pattern yet", "Tek tük çökmeler, henüz net bir örüntü yok"),
            Loc.T("Keep Crashlens running; a pattern shows after a few more events.", "Crashlens açık kalsın; birkaç olay daha olunca örüntü belirir."),
            Confidence.Weak);
    }

    /// <summary>No stops this month: calm, unless the PC is showing warning signs that come before crashes.</summary>
    private static Verdict Quiet(List<CrashEvent> recent)
    {
        if (recent.Any(e => e.Kind == CrashKind.HardwareError && e.Whea?.Part is HardwarePart.Cpu or HardwarePart.Memory))
            return new Verdict(VerdictLevel.Warning,
                Loc.T("No crashes, but the CPU or RAM corrected errors", "Çökme yok ama işlemci ya da RAM hata düzeltti"),
                Loc.T("Corrected errors often come before crashes. Reset BIOS overclocks (XMP/EXPO, PBO) to defaults.",
                      "Düzeltilen hatalar çoğu zaman çökmelerden önce gelir. BIOS hız aşırtmalarını (XMP/EXPO, PBO) varsayılana al."),
                Confidence.Moderate);
        if (recent.Any(e => e.Kind == CrashKind.DiskError))
            return new Verdict(VerdictLevel.Warning,
                Loc.T("No crashes, but a disk reported errors", "Çökme yok ama bir disk hata bildirdi"),
                Loc.T("Back up what matters on that disk, then check its health with its maker's tool or CrystalDiskInfo.",
                      "O diskteki önemli dosyaları yedekle, sonra sağlığını üreticisinin aracıyla ya da CrystalDiskInfo ile kontrol et."),
                Confidence.Moderate);
        int gpu = recent.Count(e => e.Kind == CrashKind.GpuReset);
        if (gpu >= 2)
            return new Verdict(VerdictLevel.Warning,
                Loc.T($"No crashes, but the graphics driver reset {gpu} times", $"Çökme yok ama ekran kartı sürücüsü {gpu} kez sıfırlandı"),
                Loc.T("Update or cleanly reinstall the graphics driver; remove any GPU overclock.",
                      "Ekran kartı sürücüsünü güncelle ya da temiz kur; ekran kartı hız aşırtmasını kaldır."),
                Confidence.Moderate);
        if (recent.Any(e => e.Kind == CrashKind.HardwareError))
            return new Verdict(VerdictLevel.Calm,
                Loc.T("No crashes; a PCIe device corrected some errors", "Çökme yok; bir PCIe cihazı bazı hataları düzeltti"),
                Loc.T("Usually harmless. If it keeps growing, reseat that device and update its firmware and the BIOS.",
                      "Genelde zararsızdır. Artmaya devam ederse cihazı yuvasına yeniden tak; donanım yazılımını (firmware) ve BIOS'u güncelle."),
                Confidence.Weak);
        return new Verdict(VerdictLevel.Calm,
            Loc.T("No crashes in the last 30 days", "Son 30 günde çökme yok"),
            Loc.T("Nothing to do. Crashlens keeps watching.", "Yapılacak bir şey yok. Crashlens izlemeye devam ediyor."));
    }

    public static string ConfidenceName(Confidence c) => c switch
    {
        Confidence.Strong => Loc.T("Strong evidence", "Güçlü kanıt"),
        Confidence.Moderate => Loc.T("Moderate evidence", "Orta düzey kanıt"),
        _ => Loc.T("Weak evidence", "Zayıf kanıt"),
    };

    /// <summary>Stops per week from <paramref name="start"/> to <paramref name="now"/>, weeks starting on Monday.</summary>
    public static List<WeekBucket> Weekly(IReadOnlyList<CrashEvent> events, DateTime start, DateTime now)
    {
        var first = start.Date.AddDays(-(((int)start.DayOfWeek + 6) % 7));
        var stops = events.Where(e => e.IsStop).ToList();
        var weeks = new List<WeekBucket>();
        for (var w = first; w <= now; w = w.AddDays(7))
        {
            var inWeek = stops.Where(e => e.Time >= w && e.Time < w.AddDays(7)).ToList();
            weeks.Add(new WeekBucket(w,
                inWeek.Count(e => e.Kind == CrashKind.BlueScreen),
                inWeek.Count(e => e.Kind == CrashKind.SuddenReset),
                inWeek.Count(e => e.Kind is CrashKind.PowerButton or CrashKind.HardwareError)));
        }
        return weeks;
    }
}

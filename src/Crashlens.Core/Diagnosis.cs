namespace Crashlens.Core;

/// <summary>Reads a crash history and says, in plain words, what the pattern points to.</summary>
public static class Diagnosis
{
    public static IReadOnlyList<string> Explain(IReadOnlyList<CrashEvent> events, DateTime now, IReadOnlyList<MemoryTest>? memoryTests = null)
    {
        var recent = events.Where(e => e.Time >= now.AddDays(-Summary.RecentDays) && e.Time <= now).ToList();
        var stops = recent.Where(e => e.IsStop).ToList();
        var notes = new List<string>();
        if (recent.Count == 0)
        {
            notes.Add(Loc.T("No crashes in the last 30 days.", "Son 30 günde çökme yok."));
            notes.AddRange(MemoryNotes(memoryTests, now));
            return notes;
        }

        int blue = stops.Count(e => e.Kind == CrashKind.BlueScreen);
        int resets = stops.Count(e => e.Kind == CrashKind.SuddenReset);
        int buttons = stops.Count(e => e.Kind == CrashKind.PowerButton);
        int whea = recent.Count(e => e.Kind == CrashKind.HardwareError);
        var codes = stops.Where(e => e.BugCheckCode is not null).Select(e => e.BugCheckCode!.Value).Distinct().ToList();

        notes.Add(Loc.T(
            $"Last 30 days: {blue} blue screen(s), {resets} sudden reset(s), {buttons} forced power-off(s), {whea} hardware error(s).",
            $"Son 30 gün: {blue} mavi ekran, {resets} ani kapanma, {buttons} güç tuşuyla kapatma, {whea} donanım hatası."));

        notes.AddRange(HardwareNotes(recent));

        if (codes.Count >= 2 && blue >= Summary.MixedCodesMinimum)
            notes.Add(Loc.T(
                "Different stop codes each time is the classic sign of unstable RAM or CPU, rather than one bad driver. Test the RAM first.",
                "Her seferinde farklı durdurma kodu, tek bir bozuk sürücüden çok kararsız RAM ya da işlemcinin tipik işaretidir. Önce RAM'i test et."));
        else if (codes.Count >= 2)
            notes.Add(Loc.T(
                $"{codes.Count} different stop codes so far. If more crashes keep changing the code, suspect RAM or CPU; two are not a pattern yet.",
                $"Şimdiye kadar {codes.Count} farklı durdurma kodu var. Sonraki çökmelerde de kod değişirse RAM ya da işlemciden şüphelen; ikisi henüz bir örüntü değil."));
        else if (codes.Count == 1 && blue >= 2)
            notes.Add(Loc.T(
                $"The same stop code ({BugCheckCatalog.NameOf(codes[0])}) keeps returning — usually one specific driver or device.",
                $"Aynı durdurma kodu ({BugCheckCatalog.NameOf(codes[0])}) tekrar ediyor — genelde belirli bir sürücü ya da cihaz."));

        if (resets >= 3)
            notes.Add(Loc.T(
                "Several resets with no blue screen: the PC froze hard or lost power. Check the power supply (PSU) and power cable, and whether you pressed the reset button yourself after a freeze.",
                "Mavi ekransız birden çok kapanma: bilgisayar tamamen dondu ya da elektrik kesildi. Güç kaynağını (PSU) ve güç kablosunu kontrol et; donmadan sonra yeniden başlatma tuşuna kendin basıp basmadığını düşün."));

        notes.AddRange(DumpNotes(stops));

        int gpu = recent.Count(e => e.Kind == CrashKind.GpuReset);
        if (gpu > 0)
            notes.Add(Loc.T(
                $"The graphics driver stopped responding and was reset {gpu} time(s). Repeated resets point at the graphics driver, a GPU overclock, or the card's power.",
                $"Ekran kartı sürücüsü yanıt vermeyi kesti ve {gpu} kez sıfırlandı. Tekrarlayan sıfırlamalar ekran kartı sürücüsünü, hız aşırtmasını ya da kartın güç beslemesini gösterir."));

        var disks = recent.Where(e => e.Kind == CrashKind.DiskError).ToList();
        if (disks.Count > 0)
        {
            var names = disks.Select(e => DiskOf(e.Detail)).Distinct().OrderBy(n => n).ToList();
            // \Device\HarddiskN\DRm: m grows each time a drive is attached, so many different m mean a drive that comes and goes.
            bool comesAndGoes = disks.Select(e => DeviceOf(e.Detail)).Distinct().Count() >= 3;
            notes.Add(comesAndGoes
                ? Loc.T($"{disks.Count} disk error(s) ({string.Join(", ", names)}), from a drive that keeps being attached again — typical of a USB drive, card reader or a loose cable. Check that drive's cable and port; it rarely crashes Windows by itself.",
                        $"{disks.Count} kez disk hatası ({string.Join(", ", names)}); hata veren disk sürekli çıkıp yeniden bağlanıyor — USB disk, kart okuyucu ya da gevşek kablo için tipik. O diskin kablosunu ve portunu kontrol et; tek başına Windows'u nadiren çökertir.")
                : Loc.T($"{disks.Count} disk error(s) ({string.Join(", ", names)}). If Windows or the page file lives there, it can freeze or crash the PC: back it up and check its health.",
                        $"{disks.Count} kez disk hatası ({string.Join(", ", names)}). Windows ya da sayfa dosyası oradaysa bilgisayarı dondurabilir ya da çökertebilir: yedek al ve sağlığını kontrol et."));
        }

        if (buttons > 0)
            notes.Add(Loc.T(
                "Some stops were forced with the power button — those are not crashes by themselves, but they usually follow a freeze.",
                "Bazı kapanmalar güç tuşuyla yapılmış — bunlar tek başına çökme değil ama genelde bir donmanın ardından gelir."));

        notes.AddRange(MemoryNotes(memoryTests, now));
        return notes;
    }

    /// <summary>
    /// What the WHEA records name. Errors that keep coming from one CPU core point at that core: large fleets
    /// found single "mercurial" cores that fail while the rest of the chip is fine (Hochschild et al., HotOS 2021).
    /// </summary>
    public static IEnumerable<string> HardwareNotes(IReadOnlyList<CrashEvent> recent)
    {
        var whea = recent.Where(e => e.Kind == CrashKind.HardwareError).ToList();
        if (whea.Count == 0) yield break;

        int fatal = whea.Count(e => e.Whea?.Fatal ?? true);
        yield return fatal > 0
            ? Loc.T($"The hardware reported {fatal} fatal error(s) — this points to hardware or an overclock (CPU, RAM, PCIe), not software.",
                    $"Donanım {fatal} ölümcül hata bildirdi — bu yazılımı değil donanımı ya da hız aşırtmayı gösterir (CPU, RAM, PCIe).")
            : Loc.T($"The hardware corrected {whea.Count} error(s) by itself. Windows kept running, but corrected errors often come before crashes.",
                    $"Donanım {whea.Count} hatayı kendisi düzeltti. Windows çalışmaya devam etti ama düzeltilen hatalar çoğu zaman çökmelerden önce gelir.");

        var byCore = whea.Where(e => e.Whea?.Core is not null).GroupBy(e => e.Whea!.Core!.Value).OrderByDescending(g => g.Count()).ToList();
        if (byCore.Count == 1 && byCore[0].Count() >= 2)
            yield return Loc.T(
                $"Every CPU error came from the same core (APIC id {byCore[0].Key}). One core failing on its own is a known pattern: remove CPU overclocks and Curve Optimizer offsets first.",
                $"İşlemci hatalarının hepsi aynı çekirdekten geldi (APIC kimliği {byCore[0].Key}). Tek bir çekirdeğin bozulması bilinen bir örüntüdür: önce işlemci hız aşırtmasını ve Curve Optimizer ayarlarını kaldır.");
        else if (byCore.Count > 1)
            yield return Loc.T(
                $"CPU errors came from {byCore.Count} different cores — more like an unstable overclock, voltage or memory controller than one bad core.",
                $"İşlemci hataları {byCore.Count} farklı çekirdekten geldi — tek bir bozuk çekirdekten çok kararsız hız aşırtma, voltaj ya da bellek denetleyicisine benziyor.");

        if (whea.Count(e => e.Whea?.Part == HardwarePart.Memory) is var mem and > 0)
            yield return Loc.T($"{mem} memory error(s) were corrected. Test the RAM, and run it without EXPO/XMP while testing.",
                               $"{mem} bellek hatası düzeltildi. RAM'i test et; test sırasında EXPO/XMP'yi kapat.");

        foreach (var g in whea.Where(e => e.Whea?.Device is not null).GroupBy(e => e.Whea!.Device!).OrderByDescending(g => g.Count()).Take(2))
            yield return Loc.T(
                $"{g.Key} reported {g.Count()} PCIe error(s). Reseat the card or drive in its slot, and update its firmware and the BIOS.",
                $"{g.Key} {g.Count()} PCIe hatası bildirdi. Kartı ya da diski yuvasına yeniden tak; donanım yazılımını (firmware) ve BIOS'u güncelle.");

        if (fatal > 0)
            yield return Loc.T(
                "In a study of a million Windows PCs, a machine that crashed once from a hardware fault had about a 1 in 3 chance of crashing again the same way, and overclocked machines failed more often (Nightingale et al., EuroSys 2011).",
                "Bir milyon Windows bilgisayarı üzerindeki bir çalışmada, donanım arızasıyla bir kez çöken makinenin aynı şekilde yeniden çökme olasılığı yaklaşık 3'te 1'di; hız aşırtılmış makineler daha sık arıza verdi (Nightingale ve ark., EuroSys 2011).");
    }

    /// <summary>What the Windows Memory Diagnostic said last, if it ran in the last 6 months.</summary>
    public static IEnumerable<string> MemoryNotes(IReadOnlyList<MemoryTest>? tests, DateTime now)
    {
        var last = tests?.Where(t => t.Time >= now.AddDays(-180)).OrderByDescending(t => t.Time).FirstOrDefault();
        if (last is null) yield break;
        yield return last.Passed
            ? Loc.T($"Windows Memory Diagnostic found no errors on {last.Time:d MMM}. It misses some faults that show only when warm or overclocked; MemTest86 or TestMem5 test harder.",
                    $"Windows Bellek Tanılama {last.Time:d MMM} tarihinde hata bulmadı. Yalnız ısınınca ya da hız aşırtılmışken ortaya çıkan bazı hataları kaçırır; MemTest86 ya da TestMem5 daha zorlu test eder.")
            : Loc.T($"Windows Memory Diagnostic found RAM errors on {last.Time:d MMM}. That is strong evidence the RAM (or its overclock) is at fault.",
                    $"Windows Bellek Tanılama {last.Time:d MMM} tarihinde RAM hatası buldu. Bu, suçun RAM'de (ya da hız aşırtmasında) olduğuna dair güçlü bir kanıt.");
    }

    /// <summary>What the crash dumps agree on: one driver again and again, or no driver at all.</summary>
    public static IEnumerable<string> DumpNotes(IReadOnlyList<CrashEvent> events)
    {
        var dumps = events.Where(e => e.Dump is { Suspects.Count: > 0 }).Select(e => e.Dump!).ToList();
        if (dumps.Count == 0) yield break;

        var repeat = dumps.Where(d => d.Prime is not null)
                          .GroupBy(d => d.Prime!.Module.Name, StringComparer.OrdinalIgnoreCase)
                          .OrderByDescending(g => g.Count()).FirstOrDefault();
        if (repeat is { } r && r.Count() >= 2)
            yield return Loc.T(
                $"{r.Key} is implicated in {r.Count()} of {dumps.Count} crash dumps — the strongest lead. Update, roll back or remove what installed it.",
                $"{r.Key}, {dumps.Count} döküm dosyasının {r.Count()} tanesinde suçlanıyor — en güçlü ipucu bu. Onu kuran yazılımı güncelle, geri al ya da kaldır.");
        else if (dumps.All(d => d.KernelOnly))
            yield return Loc.T(
                $"The crash dump{(dumps.Count > 1 ? "s" : "")} point{(dumps.Count > 1 ? "" : "s")} at Windows itself, not at any driver. That usually means hardware instability (RAM, CPU, power), not a bad driver.",
                $"Döküm dosyaları hiçbir sürücüyü değil, Windows'un kendisini gösteriyor. Bu genelde kötü bir sürücüden çok donanım kararsızlığı demektir (RAM, işlemci, güç).");
    }

    /// <summary>Changes after which crashes became significantly more frequent.</summary>
    public static IEnumerable<string> ChangeNotes(IReadOnlyList<ChangeSuspect> suspects)
    {
        foreach (var s in suspects.Take(2))
        {
            string what = string.Join(", ", s.Changes.Take(3).Select(c => c.Name)) + (s.Changes.Count > 3 ? " …" : "");
            yield return Loc.T(
                $"Crashes became {s.RateRatio:0.#}× more frequent after {s.Day:d MMM}: {what} ({s.Before} in the 2 weeks before, {s.After} after; adjusted p = {s.P:0.###}). A link worth checking, not proof.",
                $"{s.Day:d MMM} sonrasında çökmeler {s.RateRatio:0.#} kat sıklaştı: {what} (öncesindeki 2 haftada {s.Before}, sonrasında {s.After}; düzeltilmiş p = {s.P:0.###}). Kontrol etmeye değer bir bağlantı, kanıt değil.");
        }
    }

    /// <summary>A rise in the crash rate that no single change explains.</summary>
    public static IEnumerable<string> ShiftNotes(RateShift? shift)
    {
        if (shift is null) yield break;
        yield return Loc.T(
            $"Crashes became {shift.RateRatio:0.#}× more frequent from about {shift.Since:d MMM} ({shift.Before} before, {shift.After} since; p = {shift.P:0.###}). Think about what changed around then: hardware, BIOS settings, heat, new software.",
            $"Çökmeler yaklaşık {shift.Since:d MMM} tarihinden beri {shift.RateRatio:0.#} kat sıklaştı (öncesinde {shift.Before}, o günden beri {shift.After}; p = {shift.P:0.###}). O sıralarda ne değiştiğini düşün: donanım, BIOS ayarları, sıcaklık, yeni yazılım.");
    }

    /// <summary>The device part of a disk warning's detail ("\Device\Harddisk6\DR9 · paging error (disk 51)").</summary>
    private static string DeviceOf(string? detail) => detail?.Split(" · ")[0] ?? Loc.T("A disk", "Bir disk");

    /// <summary>"\Device\Harddisk6\DR9" → "Harddisk6".</summary>
    private static string DiskOf(string? detail)
    {
        var parts = DeviceOf(detail).Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return parts.FirstOrDefault(p => p.StartsWith("Harddisk", StringComparison.OrdinalIgnoreCase)) ?? parts.LastOrDefault() ?? "disk";
    }
}

namespace Crashlens.Core;

/// <summary>Reads a crash history and says, in plain words, what the pattern points to.</summary>
public static class Diagnosis
{
    public static IReadOnlyList<string> Explain(IReadOnlyList<CrashEvent> events, DateTime now)
    {
        var recent = events.Where(e => e.Time >= now.AddDays(-30)).ToList();
        var notes = new List<string>();
        if (recent.Count == 0)
        {
            notes.Add(Loc.T("No crashes in the last 30 days.", "Son 30 günde çökme yok."));
            return notes;
        }

        int blue = recent.Count(e => e.Kind == CrashKind.BlueScreen);
        int resets = recent.Count(e => e.Kind == CrashKind.SuddenReset);
        int buttons = recent.Count(e => e.Kind == CrashKind.PowerButton);
        int whea = recent.Count(e => e.Kind == CrashKind.HardwareError);
        var codes = recent.Where(e => e.BugCheckCode is not null).Select(e => e.BugCheckCode!.Value).Distinct().ToList();

        notes.Add(Loc.T(
            $"Last 30 days: {blue} blue screen(s), {resets} sudden reset(s), {buttons} forced power-off(s), {whea} hardware error(s).",
            $"Son 30 gün: {blue} mavi ekran, {resets} ani kapanma, {buttons} güç tuşuyla kapatma, {whea} donanım hatası."));

        if (whea > 0)
            notes.Add(Loc.T(
                "Hardware errors were logged — this points to hardware or an overclock (CPU, RAM, PCIe), not software.",
                "Donanım hatası kaydedilmiş — bu yazılımı değil donanımı ya da hız aşırtmayı gösterir (CPU, RAM, PCIe)."));

        if (codes.Count >= 2)
            notes.Add(Loc.T(
                "Different stop codes each time is the classic sign of unstable RAM or CPU, rather than one bad driver. Test the RAM first.",
                "Her seferinde farklı durdurma kodu, tek bir bozuk sürücüden çok kararsız RAM ya da işlemcinin tipik işaretidir. Önce RAM'i test et."));
        else if (codes.Count == 1 && blue >= 2)
            notes.Add(Loc.T(
                $"The same stop code ({BugCheckCatalog.NameOf(codes[0])}) keeps returning — usually one specific driver or device.",
                $"Aynı durdurma kodu ({BugCheckCatalog.NameOf(codes[0])}) tekrar ediyor — genelde belirli bir sürücü ya da cihaz."));

        if (resets >= 3)
            notes.Add(Loc.T(
                "Several resets with no blue screen: the PC froze hard or lost power. Check the PSU and power cable, and whether you pressed reset yourself after a freeze.",
                "Mavi ekransız birden çok kapanma: bilgisayar tamamen dondu ya da elektrik kesildi. PSU'yu ve güç kablosunu kontrol et; donmadan sonra reset'e kendin basıp basmadığını düşün."));

        notes.AddRange(DumpNotes(events));

        if (buttons > 0)
            notes.Add(Loc.T(
                "Some stops were forced with the power button — those are not crashes by themselves, but they usually follow a freeze.",
                "Bazı kapanmalar güç tuşuyla yapılmış — bunlar tek başına çökme değil ama genelde bir donmanın ardından gelir."));

        return notes;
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
                $"Crashes became {s.RateRatio:0.#}× more frequent after {s.Day:d MMM}: {what} ({s.Before} in the 2 weeks before, {s.After} after; p = {s.P:0.###}). A link worth checking, not proof.",
                $"{s.Day:d MMM} sonrasında çökmeler {s.RateRatio:0.#} kat sıklaştı: {what} (öncesindeki 2 haftada {s.Before}, sonrasında {s.After}; p = {s.P:0.###}). Kontrol etmeye değer bir bağlantı, kanıt değil.");
        }
    }
}

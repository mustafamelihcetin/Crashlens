using System.Text;

namespace Crashlens.Core;

/// <summary>
/// A plain-text report to paste into a forum post or send to a repair shop. It carries what helps a helper
/// (stop codes, drivers, dates, the reasoning) and nothing that identifies the person: the user name, the
/// computer name and the profile folder are replaced before the text leaves this class.
/// </summary>
public static class Report
{
    public sealed record Input(
        IReadOnlyList<CrashEvent> Events,
        IReadOnlyList<string> Notes,
        Verdict Verdict,
        DateTime HistoryStart,
        DateTime Now,
        string AppVersion,
        string WindowsVersion);

    public static string Build(Input x, string userProfile, string userName, string machineName)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Crashlens {x.AppVersion} — {Loc.T("crash report", "çökme raporu")}");
        sb.AppendLine($"{Loc.T("Created", "Oluşturuldu")}: {x.Now:yyyy-MM-dd HH:mm} · Windows {x.WindowsVersion}");
        sb.AppendLine($"{Loc.T("Records since", "Kayıtların başladığı tarih")}: {x.HistoryStart:yyyy-MM-dd}");
        sb.AppendLine();
        sb.AppendLine($"{Loc.T("Verdict", "Sonuç")}: {x.Verdict.Headline}" +
                      (x.Verdict.Confidence is { } c ? $" ({Summary.ConfidenceName(c)})" : ""));
        sb.AppendLine($"{Loc.T("First step", "İlk adım")}: {x.Verdict.FirstStep}");
        sb.AppendLine();
        sb.AppendLine(Loc.T("Why", "Neden"));
        foreach (var n in x.Notes) sb.AppendLine($"  - {n}");
        sb.AppendLine();
        sb.AppendLine(Loc.T("Events (newest first)", "Olaylar (en yeni önce)"));
        foreach (var e in x.Events.OrderByDescending(e => e.Time))
        {
            var line = new StringBuilder($"  {e.Time:yyyy-MM-dd HH:mm}  {Loc.KindName(e.Kind)}");
            if (e.BugCheckCode is { } code)
            {
                line.Append($"  {e.CodeText} {BugCheckCatalog.NameOf(code)}");
                if (e.Parameters is { Count: > 0 } ps) line.Append($"  ({string.Join(", ", ps)})");
            }
            if (e.Dump?.Prime is { } p) line.Append($"  → {p.Module.Name} [{SourceName(p.Source)}]");
            else if (e.Dump?.KernelOnly == true) line.Append($"  → {Loc.T("no driver (Windows itself)", "sürücü yok (Windows'un kendisi)")}");
            if (e.Whea is { } w) line.Append($"  [{WheaText(w)}]");
            if (e.Detail is { } d && e.Whea is null) line.Append($"  [{d}]");
            sb.AppendLine(line.ToString());
        }
        return Scrub(sb.ToString(), userProfile, userName, machineName);
    }

    /// <summary>Replaces the profile folder, the user name and the computer name wherever they appear.</summary>
    public static string Scrub(string text, string userProfile, string userName, string machineName)
    {
        if (userProfile.Length > 3) text = text.Replace(userProfile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
        if (userName.Length >= 3) text = text.Replace(userName, "<user>", StringComparison.OrdinalIgnoreCase);
        if (machineName.Length >= 3) text = text.Replace(machineName, "<pc>", StringComparison.OrdinalIgnoreCase);
        return text;
    }

    public static string SourceName(EvidenceSource s) => s switch
    {
        EvidenceSource.BugCheckAddress => Loc.T("fault address, strong", "hata adresi, güçlü"),
        EvidenceSource.Stack => Loc.T("on the crashing stack, moderate", "çöken yığında, orta"),
        _ => Loc.T("instruction pointer, weak", "komut işaretçisi, zayıf"),
    };

    public static string WheaText(WheaInfo w)
    {
        string part = w.Part switch
        {
            HardwarePart.Cpu => Loc.T("CPU", "İşlemci"),
            HardwarePart.Memory => Loc.T("Memory", "Bellek"),
            HardwarePart.Pcie => "PCIe",
            _ => Loc.T("Unknown part", "Bilinmeyen parça"),
        };
        string text = $"{part}, {(w.Fatal ? Loc.T("fatal", "ölümcül") : Loc.T("corrected", "düzeltildi"))}";
        if (w.Core is { } core) text += $", {Loc.T("core", "çekirdek")} {core}";
        if (w.Device is { } dev) text += $", {dev}";
        return text;
    }
}

/// <summary>
/// A made-up history that shows every part of the screen, for a PC that has never crashed (and for reviewers
/// testing the app on a clean machine). The driver belongs to Contoso, Microsoft's fictional company.
/// </summary>
public static class DemoData
{
    public const string Driver = "contosonet.sys";

    public static (List<CrashEvent> Events, List<ChangeEvent> Changes, DateTime HistoryStart, List<MemoryTest> Tests) Build(DateTime now)
    {
        var start = now.Date.AddDays(-90);
        var install = now.Date.AddDays(-12).AddHours(14);
        var module = new DumpModule(Driver, 0xfffff800_20000000, 0x80000, 0);
        CrashEvent Blue(double daysAgo) => new(now.AddDays(-daysAgo), CrashKind.BlueScreen, 0xD1,
            ["0x10", "0x2", "0x0", "0xfffff80020001234"], Dump: new DumpReport(now.AddDays(-daysAgo).ToUniversalTime(), 0xD1,
                [0x10, 2, 0, 0xfffff800_20001234], [module], true, [new Suspect(module, EvidenceSource.BugCheckAddress)]));
        var events = new List<CrashEvent>
        {
            new(now.AddDays(-61), CrashKind.SuddenReset),
            new(now.AddDays(-34), CrashKind.PowerButton),
            Blue(11.2), Blue(9.1), Blue(7.3), Blue(5.4), Blue(3.0), Blue(1.9),
            new(now.AddDays(-9.5), CrashKind.GpuReset, Detail: "contosogpu"),
            new(now.AddDays(-4.2), CrashKind.HardwareError, Detail: "4", Whea: new WheaInfo(HardwarePart.Pcie, false, Device: "PCIe 1:0.0 (Contoso)")),
        };
        var changes = new List<ChangeEvent>
        {
            new(now.Date.AddDays(-50).AddHours(10), ChangeKind.Update, "2026-10 Cumulative Update (KB0000001)"),
            new(install, ChangeKind.Driver, Driver),
        };
        return (events.OrderBy(e => e.Time).ToList(), changes, start, [new MemoryTest(now.AddDays(-30), true)]);
    }
}

using Crashlens.Core;

namespace Crashlens.Tests;

public class DiagnosisTests
{
    private static readonly DateTime Now = new(2026, 12, 11, 12, 0, 0);

    public DiagnosisTests() => Loc.IsTurkish = false;

    [Fact]
    public void Quiet_month_says_so() =>
        Assert.Contains("No crashes", Diagnosis.Explain([], Now)[0]);

    [Fact]
    public void Mixed_stop_codes_point_at_ram_or_cpu()
    {
        var notes = Diagnosis.Explain(
        [
            new CrashEvent(Now.AddDays(-12), CrashKind.BlueScreen, 0x1CA),
            new CrashEvent(Now.AddDays(-8), CrashKind.BlueScreen, 0x133),
            new CrashEvent(Now.AddDays(-5), CrashKind.BlueScreen, 0x0A),
        ], Now);
        Assert.Contains(notes, n => n.Contains("unstable RAM"));
    }

    [Fact]
    public void Repeated_code_points_at_a_driver()
    {
        var notes = Diagnosis.Explain(
        [
            new CrashEvent(Now.AddDays(-3), CrashKind.BlueScreen, 0x116),
            new CrashEvent(Now.AddDays(-1), CrashKind.BlueScreen, 0x116),
        ], Now);
        Assert.Contains(notes, n => n.Contains("VIDEO_TDR_FAILURE"));
    }

    [Fact]
    public void Many_silent_resets_point_at_power_or_freeze()
    {
        var events = Enumerable.Range(1, 4).Select(d => new CrashEvent(Now.AddDays(-d), CrashKind.SuddenReset)).ToList();
        Assert.Contains(Diagnosis.Explain(events, Now), n => n.Contains("PSU"));
    }

    [Fact]
    public void Old_events_are_left_out()
    {
        var notes = Diagnosis.Explain([new CrashEvent(Now.AddDays(-60), CrashKind.BlueScreen, 0x0A)], Now);
        Assert.Contains("No crashes", notes[0]);
    }

    [Fact]
    public void Catalog_knows_the_common_codes()
    {
        Assert.Equal("IRQL_NOT_LESS_OR_EQUAL", BugCheckCatalog.NameOf(0x0A));
        Assert.Equal("SYNTHETIC_WATCHDOG_TIMEOUT", BugCheckCatalog.NameOf(0x1CA));
        Assert.Equal("0xDEAD", BugCheckCatalog.NameOf(0xDEAD));
    }
}

public class DumpDiagnosisTests
{
    public DumpDiagnosisTests() => Loc.IsTurkish = false;

    private static CrashEvent WithDump(string module, bool kernel = false)
    {
        var m = new DumpModule(kernel ? "ntoskrnl.exe" : module, 0x1000, 0x1000, 0);
        var d = new DumpReport(DateTime.UtcNow, 0xD1, [0, 0, 0, 0], [m], false, [new Suspect(m, EvidenceSource.BugCheckAddress)]);
        return new CrashEvent(DateTime.Now, CrashKind.BlueScreen, 0xD1, Dump: d);
    }

    [Fact]
    public void Same_driver_in_several_dumps_is_the_lead() =>
        Assert.Contains(Diagnosis.DumpNotes([WithDump("nvlddmkm.sys"), WithDump("nvlddmkm.sys"), WithDump("x", kernel: true)]),
                        n => n.StartsWith("nvlddmkm.sys is implicated in 2 of 3"));

    [Fact]
    public void Dumps_that_blame_only_windows_point_at_hardware() =>
        Assert.Contains(Diagnosis.DumpNotes([WithDump("x", kernel: true)]), n => n.Contains("hardware instability"));
}

public class SummaryTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0);
    public SummaryTests() => Loc.IsTurkish = false;

    [Fact]
    public void Quiet_month_is_calm() => Assert.Equal(VerdictLevel.Calm, Summary.Decide([], Now).Level);

    [Fact]
    public void Mixed_codes_lead_to_hardware()
    {
        var v = Summary.Decide([new CrashEvent(Now.AddDays(-3), CrashKind.BlueScreen, 0x1CA), new CrashEvent(Now.AddDays(-2), CrashKind.BlueScreen, 0x0A), new CrashEvent(Now.AddDays(-1), CrashKind.BlueScreen, 0x133)], Now);
        Assert.Contains("hardware", v.Headline);
        Assert.Equal(Confidence.Moderate, v.Confidence);
    }

    [Fact]
    public void Repeated_resets_lead_to_freezes_or_power()
    {
        var v = Summary.Decide(Enumerable.Range(1, 3).Select(i => new CrashEvent(Now.AddDays(-i), CrashKind.SuddenReset)).ToList(), Now);
        Assert.Contains("freezes", v.Headline);
    }

    [Fact]
    public void Weekly_buckets_start_on_monday_and_count_by_kind()
    {
        var weeks = Summary.Weekly(
        [
            new CrashEvent(new DateTime(2026, 12, 6, 10, 0, 0), CrashKind.BlueScreen, 0xA),   // Sunday → week of 30 Nov
            new CrashEvent(new DateTime(2026, 12, 7, 10, 0, 0), CrashKind.SuddenReset),      // Monday → week of 7 Dec
            new CrashEvent(new DateTime(2026, 12, 9, 10, 0, 0), CrashKind.HardwareError),
        ], new DateTime(2026, 12, 2), Now);
        Assert.Equal(new DateTime(2026, 11, 30), weeks[0].Start);
        Assert.Equal(1, weeks[0].BlueScreens);
        Assert.Equal((0, 1, 1), (weeks[1].BlueScreens, weeks[1].Resets, weeks[1].Other));
        Assert.Equal(3, weeks.Sum(w => w.Total));
    }
}

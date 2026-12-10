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

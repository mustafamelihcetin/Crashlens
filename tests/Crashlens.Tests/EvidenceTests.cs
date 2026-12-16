using Crashlens.Core;

namespace Crashlens.Tests;

/// <summary>Verdict rules, new event sources, statistics and the report added in 1.2.</summary>
public class EvidenceTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0), Start = new(2026, 9, 1);

    public EvidenceTests() => Loc.IsTurkish = false;

    private static string Xml(string provider, int id, string data) =>
        "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>" +
        $"<Provider Name='{provider}'/><EventID>{id}</EventID><TimeCreated SystemTime='2026-11-10T10:00:00Z'/>" +
        $"</System><EventData>{data}</EventData></Event>";

    private static CrashEvent DriverCrash(DateTime t)
    {
        var m = new DumpModule("bad.sys", 0x1000, 0x1000, 0);
        return new CrashEvent(t, CrashKind.BlueScreen, 0xD1,
            Dump: new DumpReport(t, 0xD1, [0, 0, 0, 0], [m], true, [new Suspect(m, EvidenceSource.BugCheckAddress)]));
    }

    // ---- verdict ----

    [Fact]
    public void Two_different_codes_are_not_a_pattern_yet()
    {
        var events = new List<CrashEvent>
        {
            new(Now.AddDays(-12), CrashKind.BlueScreen, 0x1CA),
            new(Now.AddDays(-5), CrashKind.BlueScreen, 0x0A),
        };
        Assert.DoesNotContain(Diagnosis.Explain(events, Now), n => n.Contains("classic sign"));
        Assert.DoesNotContain("hardware", Summary.Decide(events, Now).Headline);
    }

    [Fact]
    public void A_driver_blamed_months_ago_does_not_lead_this_month()
    {
        var v = Summary.Decide([DriverCrash(Now.AddDays(-120)), DriverCrash(Now.AddDays(-110)), new CrashEvent(Now.AddDays(-2), CrashKind.SuddenReset)], Now);
        Assert.DoesNotContain("bad.sys", v.Headline);
    }

    [Fact]
    public void A_driver_at_the_fault_address_twice_is_strong()
    {
        var v = Summary.Decide([DriverCrash(Now.AddDays(-5)), DriverCrash(Now.AddDays(-2))], Now);
        Assert.Contains("bad.sys", v.Headline);
        Assert.Equal(Confidence.Strong, v.Confidence);
    }

    [Fact]
    public void Errors_from_one_cpu_core_name_the_cpu()
    {
        var w = new WheaInfo(HardwarePart.Cpu, false, Core: 6);
        var v = Summary.Decide(
        [
            new CrashEvent(Now.AddDays(-4), CrashKind.HardwareError, Whea: w),
            new CrashEvent(Now.AddDays(-3), CrashKind.HardwareError, Whea: w),
            new CrashEvent(Now.AddDays(-1), CrashKind.SuddenReset),
        ], Now);
        Assert.Contains("core 6", v.Headline);
    }

    [Fact]
    public void Corrected_errors_alone_are_a_warning_not_a_crash()
    {
        var events = new List<CrashEvent> { new(Now.AddDays(-2), CrashKind.HardwareError, Whea: new WheaInfo(HardwarePart.Memory, false)) };
        Assert.False(events[0].IsStop);
        var v = Summary.Decide(events, Now);
        Assert.Equal(VerdictLevel.Warning, v.Level);
        Assert.Contains("corrected", v.Headline);
    }

    [Fact]
    public void Corrected_pcie_noise_stays_calm() =>
        Assert.Equal(VerdictLevel.Calm, Summary.Decide([new CrashEvent(Now.AddDays(-2), CrashKind.HardwareError, Whea: new WheaInfo(HardwarePart.Pcie, false, Device: "x"))], Now).Level);

    [Fact]
    public void A_failed_memory_test_is_the_verdict()
    {
        var v = Summary.Decide([new CrashEvent(Now.AddDays(-1), CrashKind.BlueScreen, 0x0A)], Now, [new MemoryTest(Now.AddDays(-3), false)]);
        Assert.Equal(VerdictLevel.Serious, v.Level);
        Assert.Equal(Confidence.Strong, v.Confidence);
    }

    [Fact]
    public void Disk_errors_without_crashes_warn() =>
        Assert.Contains("disk", Summary.Decide([new CrashEvent(Now.AddDays(-1), CrashKind.DiskError, Detail: "Harddisk6 · paging error")], Now).Headline);

    [Fact]
    public void Demo_data_shows_a_strong_driver_verdict_and_a_linked_change()
    {
        var (events, changes, start, tests) = DemoData.Build(Now);
        var v = Summary.Decide(events, Now, tests);
        Assert.Contains(DemoData.Driver, v.Headline);
        Assert.Equal(Confidence.Strong, v.Confidence);
        Assert.Contains(ChangeCorrelation.Find(events, changes, start, Now), s => s.Changes.Any(c => c.Name == DemoData.Driver));
    }

    // ---- statistics ----

    [Fact]
    public void Benjamini_hochberg_matches_a_worked_example()
    {
        // p = 0.01, 0.04, 0.03, 0.20 → 0.04, 0.0533, 0.0533, 0.20
        var adj = ChangeCorrelation.BenjaminiHochberg([0.01, 0.04, 0.03, 0.20]);
        Assert.Equal(0.04, adj[0], 9);
        Assert.Equal(0.04 * 4 / 3, adj[1], 9);
        Assert.Equal(0.04 * 4 / 3, adj[2], 9);
        Assert.Equal(0.20, adj[3], 9);
    }

    [Fact]
    public void A_rise_in_crashes_is_found_without_a_change()
    {
        var crashes = new List<CrashEvent> { new(Start.AddDays(10), CrashKind.SuddenReset) };
        crashes.AddRange(Enumerable.Range(0, 8).Select(i => new CrashEvent(Now.AddDays(-14 + i * 1.5), CrashKind.BlueScreen, 0xA)));
        var shift = RateShiftDetector.Find(crashes, Start, Now)!;
        Assert.Equal(8, shift.After);
        Assert.True(shift.P < 0.05);
        Assert.Equal(Now.AddDays(-14).Date, shift.Since);
    }

    [Fact]
    public void An_even_crash_rate_has_no_shift() =>
        Assert.Null(RateShiftDetector.Find(Enumerable.Range(0, 12).Select(i => new CrashEvent(Start.AddDays(3 + i * 7.5), CrashKind.SuddenReset)).ToList(), Start, Now));

    [Fact]
    public void An_attempt_is_judged_against_the_same_time_before()
    {
        var crashes = Enumerable.Range(11, 4).Select(d => new CrashEvent(Now.AddDays(-d), CrashKind.BlueScreen, 0xA)).ToList();
        var r = AttemptResult.Of(new Attempt(Now.AddDays(-10), "EXPO off"), crashes, Start, Now);
        Assert.Equal((4, 0), (r.Before, r.After));
        Assert.False(r.TooEarly);
        Assert.Contains("worked", r.Text);
    }

    // ---- new sources ----

    [Fact]
    public void Corrected_cpu_error_names_its_core()
    {
        var e = EventParser.Parse(Xml(EventParser.WheaProvider, 19, "<Data Name='ErrorSource'>1</Data><Data Name='ApicId'>12</Data>"))!;
        Assert.Equal(new WheaInfo(HardwarePart.Cpu, false, 12), e.Whea);
        Assert.False(e.IsStop);
    }

    [Fact]
    public void Pcie_error_names_the_device_and_vendor() =>
        Assert.Equal("PCIe 1:0.0 (NVIDIA)", EventParser.Parse(Xml(EventParser.WheaProvider, 17,
            "<Data Name='Bus'>1</Data><Data Name='Device'>0</Data><Data Name='Function'>0</Data><Data Name='VendorID'>0x10DE</Data>"))!.Whea!.Device);

    [Fact]
    public void Fatal_machine_check_is_a_stop() =>
        Assert.True(EventParser.Parse(Xml(EventParser.WheaProvider, 18, "<Data Name='ApicId'>0</Data>"))!.IsStop);

    [Fact]
    public void Disk_paging_error_keeps_the_device()
    {
        var e = EventParser.Parse(Xml(EventParser.DiskProvider, 51, @"<Data>\Device\Harddisk6\DR9</Data>"))!;
        Assert.Equal(CrashKind.DiskError, e.Kind);
        Assert.StartsWith(@"\Device\Harddisk6\DR9 · paging error", e.Detail);
    }

    [Fact]
    public void Graphics_reset_is_read() =>
        Assert.Equal(CrashKind.GpuReset, EventParser.Parse(Xml(EventParser.DisplayProvider, 4101, "<Data>nvlddmkm</Data><Data></Data>"))!.Kind);

    [Fact]
    public void Event_6008_counts_only_when_nothing_else_recorded_the_stop()
    {
        var alone = EventParser.Parse(Xml(EventParser.EventLogProvider, 6008, "<Data>11:30</Data>"))!;
        Assert.Single(EventParser.Merge([alone]));
        var merged = EventParser.Merge([alone, new CrashEvent(alone.Time.AddMinutes(1), CrashKind.SuddenReset)]);
        Assert.Null(Assert.Single(merged).Detail);
    }

    [Theory]
    [InlineData(1101, true)]
    [InlineData(1201, true)]
    [InlineData(1102, false)]
    [InlineData(1202, false)]
    public void Memory_diagnostic_results_are_read(int id, bool passed) =>
        Assert.Equal(passed, EventParser.ParseMemoryTest(Xml(EventParser.MemoryTestProvider, id, ""))!.Passed);

    // ---- report ----

    [Fact]
    public void Report_hides_who_and_which_pc()
    {
        var (events, _, start, _) = DemoData.Build(Now);
        events.Add(new CrashEvent(Now.AddDays(-1), CrashKind.BlueScreen, 0xA, DumpPath: @"C:\Users\someone\AppData\x.dmp", Detail: "DESKTOP-ABC"));
        var text = Report.Build(new Report.Input(events, ["someone on DESKTOP-ABC"], new Verdict(VerdictLevel.Warning, "h", "f", Confidence.Weak),
            start, Now, "1.2.0", "10.0.26300"), @"C:\Users\someone", "someone", "DESKTOP-ABC");
        Assert.DoesNotContain("someone", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("DESKTOP-ABC", text);
        Assert.Contains(DemoData.Driver, text);
    }
}

public class DiskBurstTests
{
    [Fact]
    public void A_burst_of_identical_disk_errors_is_one_event()
    {
        var t = new DateTime(2026, 12, 16, 0, 11, 0);
        var burst = Enumerable.Range(0, 40).Select(i => new CrashEvent(t.AddSeconds(i), CrashKind.DiskError, Detail: "DR9 · paging"))
            .Append(new CrashEvent(t.AddHours(5), CrashKind.DiskError, Detail: "DR9 · paging")).ToList();
        var merged = EventParser.Merge(burst);
        Assert.Equal(2, merged.Count);
        Assert.Equal("DR9 · paging ×40", merged[0].Detail);
        Assert.Equal("DR9 · paging", merged[1].Detail);
    }
}

public class CauseTests
{
    private static readonly DateTime Now = new(2026, 12, 13, 12, 0, 0);

    [Fact]
    public void Shares_add_up_and_lean_the_right_way()
    {
        var (events, _, _, tests) = DemoData.Build(Now);
        var split = Causes.Split(events, Now, tests);
        Assert.Equal(1.0, split.Sum(c => c.Share), 9);
        Assert.Equal(CauseKind.Driver, split[0].Kind);
    }

    [Fact]
    public void Nothing_recorded_means_no_split() => Assert.Empty(Causes.Split([], Now));
}

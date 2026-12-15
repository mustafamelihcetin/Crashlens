using Crashlens.Core;

namespace Crashlens.Tests;

public class ChangeTests
{
    private static readonly DateTime Start = new(2026, 9, 1), Now = new(2026, 12, 1);

    private static string Xml(string provider, int id, string data) =>
        "<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>" +
        $"<Provider Name='{provider}'/><EventID>{id}</EventID><TimeCreated SystemTime='2026-11-10T10:00:00Z'/>" +
        $"</System><EventData>{data}</EventData></Event>";

    [Fact]
    public void Binomial_tail_matches_known_values()
    {
        Assert.Equal(0.5, ChangeCorrelation.BinomialUpperTail(1, 1, 0.5), 9);
        Assert.Equal(1.0 / 1024, ChangeCorrelation.BinomialUpperTail(10, 10, 0.5), 12);
        Assert.Equal(0.171875, ChangeCorrelation.BinomialUpperTail(10, 7, 0.5), 9); // (120+45+10+1)/1024
    }

    [Fact]
    public void Crashes_starting_after_a_driver_install_are_flagged()
    {
        var change = new ChangeEvent(new DateTime(2026, 11, 1, 12, 0, 0), ChangeKind.Driver, "bad.sys");
        var crashes = Enumerable.Range(1, 8).Select(i => new CrashEvent(change.Time.AddDays(i), CrashKind.BlueScreen, 0xD1)).ToList();
        var found = ChangeCorrelation.Find(crashes, [change], Start, Now);
        var s = Assert.Single(found);
        Assert.Equal(0, s.Before);
        Assert.Equal(8, s.After);
        Assert.True(s.P < 0.05);
    }

    [Fact]
    public void A_steady_crash_rate_is_not_blamed_on_a_change()
    {
        var change = new ChangeEvent(new DateTime(2026, 11, 1, 12, 0, 0), ChangeKind.Update, "KB1");
        var crashes = Enumerable.Range(-13, 27).Where(i => i != 0)
            .Select(i => new CrashEvent(change.Time.AddDays(i), CrashKind.SuddenReset)).ToList();
        Assert.Empty(ChangeCorrelation.Find(crashes, [change], Start, Now));
    }

    [Fact]
    public void Many_tested_days_raise_the_bar()
    {
        // 0 before, 3 after is p = 0.125 for one day; nowhere near significant, alone or corrected.
        var change = new ChangeEvent(new DateTime(2026, 11, 1, 12, 0, 0), ChangeKind.Driver, "x.sys");
        var crashes = Enumerable.Range(1, 3).Select(i => new CrashEvent(change.Time.AddDays(i), CrashKind.BlueScreen, 0xA)).ToList();
        Assert.Empty(ChangeCorrelation.Find(crashes, [change], Start, Now));
    }

    [Fact]
    public void Kernel_driver_installs_are_changes_but_other_services_are_not()
    {
        var d = EventParser.ParseChange(Xml(EventParser.ServiceManagerProvider, 7045,
            "<Data Name='ServiceName'>ExpressVPN</Data><Data Name='ImagePath'>\\SystemRoot\\system32\\DRIVERS\\expressvpn-pkf.sys</Data>"))!;
        Assert.Equal(ChangeKind.Driver, d.Kind);
        Assert.Equal("expressvpn-pkf.sys", d.Name);
        Assert.Null(EventParser.ParseChange(Xml(EventParser.ServiceManagerProvider, 7045,
            "<Data Name='ServiceName'>Svc</Data><Data Name='ImagePath'>\"C:\\x\\svc.exe\" -k</Data>")));
    }

    [Theory]
    [InlineData("Microsoft Defender Antivirus - KB2267602 (Sürüm 1.465.72.0)", false)]
    [InlineData("9NRZT3Q9R3DL-Microsoft.WindowsAppRuntime.2", false)]
    [InlineData("2026-11 Önizleme Güncellemesi (KB5132057) (26300.10075)", true)]
    [InlineData("Apple, Inc. - USBDevice - 538.0.0.0", true)]
    public void Routine_updates_are_ignored(string title, bool kept) =>
        Assert.Equal(kept, EventParser.ParseChange(Xml(EventParser.WindowsUpdateProvider, 19,
            $"<Data Name='updateTitle'>{title}</Data>")) is not null);

    [Fact]
    public void A_driver_reinstalled_every_boot_counts_once()
    {
        var t = new DateTime(2026, 10, 1);
        var list = EventParser.FirstInstalls(Enumerable.Range(0, 5)
            .Select(i => new ChangeEvent(t.AddDays(i), ChangeKind.Driver, "FrameViewKM_x64.sys")));
        Assert.Equal(t, Assert.Single(list).Time);
    }
}

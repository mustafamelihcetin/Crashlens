using Crashlens.Core;

namespace Crashlens.Tests;

public class EventParserTests
{
    private static string Xml(string provider, int id, string time, string data) =>
        $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System>" +
        $"<Provider Name='{provider}'/><EventID>{id}</EventID><TimeCreated SystemTime='{time}'/>" +
        $"<Computer>PC</Computer></System><EventData>{data}</EventData></Event>";

    private static string KernelPower(string time, string code = "0", string button = "0", string longPress = "false") =>
        Xml(EventParser.KernelPowerProvider, 41, time,
            $"<Data Name='BugcheckCode'>{code}</Data><Data Name='BugcheckParameter1'>0x1</Data>" +
            $"<Data Name='BugcheckParameter2'>0x2</Data><Data Name='BugcheckParameter3'>0x0</Data>" +
            $"<Data Name='BugcheckParameter4'>0x0</Data><Data Name='PowerButtonTimestamp'>{button}</Data>" +
            $"<Data Name='LongPowerButtonPressDetected'>{longPress}</Data>");

    [Fact]
    public void Reads_a_blue_screen_with_its_dump()
    {
        var e = EventParser.Parse(Xml(EventParser.BugCheckProvider, 1001, "2026-12-06T11:19:28.2Z",
            "<Data Name='param1'>0x0000000a (0x00000000000083d8, 0x0000000000000002, 0x0000000000000000, 0xfffff8069cca582f)</Data>" +
            "<Data Name='param2'>C:\\WINDOWS\\Minidump\\a.dmp</Data>"))!;

        Assert.Equal(CrashKind.BlueScreen, e.Kind);
        Assert.Equal(0x0Au, e.BugCheckCode);
        Assert.Equal("0x0000000A", e.CodeText);
        Assert.Equal(4, e.Parameters!.Count);
        Assert.Equal(@"C:\WINDOWS\Minidump\a.dmp", e.DumpPath);
    }

    [Fact]
    public void Kernel_power_without_bugcheck_is_a_sudden_reset()
    {
        var e = EventParser.Parse(KernelPower("2026-12-06T12:08:36Z"))!;
        Assert.Equal(CrashKind.SuddenReset, e.Kind);
        Assert.Null(e.BugCheckCode);
    }

    [Theory]
    [InlineData("133500000000000000", "false")]
    [InlineData("0", "true")]
    public void Kernel_power_with_button_press_is_a_forced_power_off(string stamp, string longPress)
    {
        var e = EventParser.Parse(KernelPower("2026-12-06T12:08:36Z", button: stamp, longPress: longPress))!;
        Assert.Equal(CrashKind.PowerButton, e.Kind);
    }

    [Fact]
    public void Kernel_power_with_bugcheck_is_a_blue_screen()
    {
        var e = EventParser.Parse(KernelPower("2026-12-06T12:08:36Z", code: "458"))!; // 0x1CA
        Assert.Equal(CrashKind.BlueScreen, e.Kind);
        Assert.Equal(0x1CAu, e.BugCheckCode);
    }

    [Fact]
    public void Whea_is_a_hardware_error()
    {
        var e = EventParser.Parse(Xml(EventParser.WheaProvider, 19, "2026-12-06T12:08:36Z",
            "<Data Name='ErrorSource'>Machine Check</Data>"))!;
        Assert.Equal(CrashKind.HardwareError, e.Kind);
        Assert.Equal("Machine Check", e.Detail);
    }

    [Fact]
    public void Ignores_other_providers() =>
        Assert.Null(EventParser.Parse(Xml("Something-Else", 41, "2026-12-06T12:08:36Z", "")));

    [Fact]
    public void Merge_keeps_one_record_per_incident()
    {
        var t = new DateTime(2026, 12, 6, 14, 19, 0);
        var merged = EventParser.Merge(
        [
            new CrashEvent(t.AddSeconds(-30), CrashKind.BlueScreen, 0x0A),                   // kernel-power copy
            new CrashEvent(t, CrashKind.BlueScreen, 0x0A, DumpPath: @"C:\d.dmp"),             // 1001 with dump
            new CrashEvent(t.AddSeconds(-31), CrashKind.SuddenReset),                          // same boot
            new CrashEvent(t.AddHours(1), CrashKind.SuddenReset),                              // separate incident
        ]);

        Assert.Equal(2, merged.Count);
        Assert.Equal(@"C:\d.dmp", merged[0].DumpPath);
        Assert.Equal(CrashKind.SuddenReset, merged[1].Kind);
    }
}

namespace Crashlens.Core;

/// <summary>What kind of unplanned stop Windows recorded.</summary>
public enum CrashKind
{
    /// <summary>A blue screen (bug check) — Windows stopped itself on purpose.</summary>
    BlueScreen,
    /// <summary>The power button was held down until the PC turned off.</summary>
    PowerButton,
    /// <summary>The PC lost power or reset with no blue screen (freeze, PSU, power cut).</summary>
    SuddenReset,
    /// <summary>The hardware itself reported an error (WHEA): CPU, RAM, PCIe.</summary>
    HardwareError,
}

/// <summary>One unplanned stop, as read from the Windows System log.</summary>
public sealed record CrashEvent(
    DateTime Time,
    CrashKind Kind,
    uint? BugCheckCode = null,
    IReadOnlyList<string>? Parameters = null,
    string? DumpPath = null,
    string? Detail = null,
    DumpReport? Dump = null)
{
    /// <summary>Stable identity, so the same event is never reported twice.</summary>
    public string Key => $"{Time.ToUniversalTime():O}|{Kind}|{BugCheckCode}";

    public string CodeText => BugCheckCode is { } c ? $"0x{c:X8}" : "";
}

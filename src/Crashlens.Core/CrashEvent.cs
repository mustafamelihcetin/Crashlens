namespace Crashlens.Core;

/// <summary>What kind of unplanned stop or warning Windows recorded.</summary>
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
    /// <summary>The graphics driver stopped responding and Windows reset it (TDR); the PC kept running.</summary>
    GpuReset,
    /// <summary>A disk reported a bad block, a failed read, or file system damage.</summary>
    DiskError,
}

/// <summary>The part of the PC a hardware (WHEA) error came from.</summary>
public enum HardwarePart { Unknown, Cpu, Memory, Pcie }

/// <summary>What a WHEA record says: which part, whether Windows could correct it, and where exactly.</summary>
public sealed record WheaInfo(HardwarePart Part, bool Fatal, int? Core = null, string? Device = null);

/// <summary>One unplanned stop or warning, as read from the Windows System log.</summary>
public sealed record CrashEvent(
    DateTime Time,
    CrashKind Kind,
    uint? BugCheckCode = null,
    IReadOnlyList<string>? Parameters = null,
    string? DumpPath = null,
    string? Detail = null,
    DumpReport? Dump = null,
    WheaInfo? Whea = null)
{
    /// <summary>Stable identity, so the same event is never reported twice.</summary>
    public string Key => $"{Time.ToUniversalTime():O}|{Kind}|{BugCheckCode}";

    public string CodeText => BugCheckCode is { } c ? $"0x{c:X8}" : "";

    /// <summary>
    /// The PC actually stopped: a blue screen, a reset, a forced power-off, or a fatal hardware error.
    /// Corrected hardware errors, graphics resets and disk warnings are signs, not stops.
    /// </summary>
    public bool IsStop => Kind switch
    {
        CrashKind.BlueScreen or CrashKind.SuddenReset or CrashKind.PowerButton => true,
        CrashKind.HardwareError => Whea?.Fatal ?? true,
        _ => false,
    };
}

/// <summary>A Windows Memory Diagnostic result.</summary>
public sealed record MemoryTest(DateTime Time, bool Passed);

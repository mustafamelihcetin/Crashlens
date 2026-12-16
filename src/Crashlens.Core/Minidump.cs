using System.Buffers.Binary;
using System.Text;

namespace Crashlens.Core;

/// <summary>A driver or kernel image that was loaded when the PC crashed.</summary>
public sealed record DumpModule(string Name, ulong Base, uint Size, uint TimeStamp)
{
    public bool Contains(ulong address) => address >= Base && address - Base < Size;

    /// <summary>The kernel and HAL themselves: blamed for nearly every crash, so they explain nothing alone.</summary>
    public bool IsKernel => KernelNames.Contains(Name);

    private static readonly HashSet<string> KernelNames = new(StringComparer.OrdinalIgnoreCase)
        { "ntoskrnl.exe", "ntkrnlmp.exe", "ntkrnlpa.exe", "ntkrpamp.exe", "hal.dll" };
}

/// <summary>Where the evidence against a module came from. Ordered from strongest to weakest.</summary>
public enum EvidenceSource
{
    /// <summary>The bug check itself names a code address, and it lies inside this module.</summary>
    BugCheckAddress,
    /// <summary>An address inside this module sits on the live part of the crashing thread's stack.</summary>
    Stack,
    /// <summary>The processor was executing this module when the dump was written; used only when nothing better exists.</summary>
    InstructionPointer,
}

public sealed record Suspect(DumpModule Module, EvidenceSource Source);

/// <summary>What a small memory dump says about one crash.</summary>
public sealed record DumpReport(
    DateTime TimeUtc,
    uint BugCheckCode,
    IReadOnlyList<ulong> Parameters,
    IReadOnlyList<DumpModule> Modules,
    bool StackUsable,
    IReadOnlyList<Suspect> Suspects)
{
    /// <summary>
    /// The module most likely at fault, or null when the dump points at no driver. Only the strongest kind
    /// of evidence present decides: a fault address inside the kernel is not overruled by a driver that
    /// merely appears on the stack (that driver is a <see cref="Leads">lead</see>, nothing more).
    /// </summary>
    public Suspect? Prime => Suspects.Count == 0 ? null
        : Suspects.FirstOrDefault(s => s.Source == Suspects.Min(x => x.Source) && !s.Module.IsKernel);

    /// <summary>Other drivers seen in the dump, weaker than <see cref="Prime"/>.</summary>
    public IEnumerable<Suspect> Leads => Suspects.Where(s => !s.Module.IsKernel && s != Prime);

    /// <summary>True when the strongest evidence lands in the kernel itself — typical of hardware faults and hangs.</summary>
    public bool KernelOnly => Suspects.Count > 0 && Prime is null;
}

/// <summary>
/// Reads Windows x64 small memory dumps (the files in C:\Windows\Minidump) without a debugger or symbols.
/// Layout: DUMP_HEADER64 ("PAGEDU64") followed by TRIAGE_DUMP64 at 0x2000.
/// </summary>
public static class Minidump
{
    private const int TriageAt = 0x2000;
    private const int MachineAt = 0x30;
    private const uint MachineAmd64 = 0x8664;
    private const int DumpTypeAt = 0xF98;
    private const int SystemTimeAt = 0xFA8;
    private const uint TriageDumpType = 4;
    private const int DriverEntrySize = 0x90;     // DUMP_DRIVER_ENTRY64: name offset + KLDR_DATA_TABLE_ENTRY64
    private const int ContextRsp = 0x98, ContextRip = 0xF8;

    /// <summary>
    /// Bug checks whose parameters hold a code address, per the Microsoft bug check reference.
    /// Value: zero-based parameter index.
    /// </summary>
    private static readonly Dictionary<uint, int> AddressParameter = new()
    {
        [0x0A] = 3,        // IRQL_NOT_LESS_OR_EQUAL: address that referenced memory
        [0xD1] = 3,        // DRIVER_IRQL_NOT_LESS_OR_EQUAL: address that referenced memory
        [0xC5] = 3,        // DRIVER_CORRUPTED_EXPOOL: address that referenced memory
        [0x50] = 2,        // PAGE_FAULT_IN_NONPAGED_AREA: instruction that referenced the address
        [0xD5] = 2, [0xD6] = 2, // DRIVER_PAGE_FAULT_*: instruction that referenced the address
        [0x1E] = 1,        // KMODE_EXCEPTION_NOT_HANDLED: where the exception occurred
        [0x3B] = 1,        // SYSTEM_SERVICE_EXCEPTION: instruction that caused the exception
        [0x7E] = 1, [0x1000007E] = 1, // SYSTEM_THREAD_EXCEPTION_NOT_HANDLED: exception address
        [0x8E] = 1, [0x1000008E] = 1, // KERNEL_MODE_EXCEPTION_NOT_HANDLED: exception address
        [0x116] = 1, [0x117] = 1,     // VIDEO_TDR_*: pointer into the responsible driver
    };

    /// <summary>Kernel frameworks that sit under many drivers; a hit there is weaker than one in the driver above it.</summary>
    private static readonly HashSet<string> Frameworks = new(StringComparer.OrdinalIgnoreCase)
        { "Wdf01000.sys", "WppRecorder.sys", "ndis.sys", "fltmgr.sys", "storport.sys", "ks.sys", "portcls.sys", "CLASSPNP.SYS", "tcpip.sys", "netio.sys" };

    /// <summary>Returns null when the bytes are not an x64 small memory dump this reader understands.</summary>
    public static DumpReport? Read(byte[] b)
    {
        if (b.Length < TriageAt + 0x50 || Encoding.ASCII.GetString(b, 0, 8) != "PAGEDU64") return null;

        uint code = U32(b, 0x38);
        var ps = Enumerable.Range(0, 4).Select(i => U64(b, 0x40 + i * 8)).ToList();
        long ft = (long)U64(b, SystemTimeAt);
        var time = ft > 0 && ft < DateTime.MaxValue.ToFileTimeUtc() ? DateTime.FromFileTimeUtc(ft) : DateTime.MinValue;

        // The context and stack offsets below are those of x64. An ARM64 dump has the same "PAGEDU64" header
        // but another context layout: reading it as x64 would blame a random driver. Code and time are still valid.
        if (U32(b, DumpTypeAt) != TriageDumpType || U32(b, MachineAt) != MachineAmd64)
            return new DumpReport(time, code, ps, [], false, []);

        var t = new uint[16];
        for (int i = 0; i < t.Length; i++) t[i] = U32(b, TriageAt + i * 4);
        uint contextAt = t[3], stackAt = t[10], stackSize = t[11], driversAt = t[12], driverCount = t[13];
        ulong stackTop = U64(b, TriageAt + 0x48);

        var modules = ReadModules(b, driversAt, driverCount);
        var suspects = new List<Suspect>();

        if (AddressParameter.TryGetValue(code, out int pi) && Find(modules, ps[pi]) is { } byParam)
            suspects.Add(new Suspect(byParam, EvidenceSource.BugCheckAddress));

        // Only the stack above the saved stack pointer is live. Below it lie stale return addresses of
        // calls that already finished; scanning those is how naive tools blame innocent drivers.
        ulong rsp = InRange(b, contextAt, 0x100) ? U64(b, (int)contextAt + ContextRsp) : 0;
        bool stackUsable = InRange(b, stackAt, stackSize) && rsp >= stackTop && rsp < stackTop + stackSize;
        if (stackUsable)
        {
            var onStack = new List<DumpModule>();
            ulong rip = U64(b, (int)contextAt + ContextRip);
            if (Find(modules, rip) is { } atRip) onStack.Add(atRip);
            for (ulong off = (rsp - stackTop) & ~7UL; off + 8 <= stackSize; off += 8)
                if (Find(modules, U64(b, (int)(stackAt + off))) is { } m && !onStack.Contains(m))
                    onStack.Add(m);
            // Keep stack order (nearest to the crash first), but let real drivers outrank shared frameworks.
            foreach (var m in onStack.OrderBy(m => Frameworks.Contains(m.Name) ? 1 : 0))
                if (!suspects.Any(s => s.Module == m))
                    suspects.Add(new Suspect(m, EvidenceSource.Stack));
        }

        // Without a usable stack, the saved instruction pointer is the only remaining clue (WinDbg's frame 0).
        if (suspects.Count == 0 && InRange(b, contextAt, 0x100) && Find(modules, U64(b, (int)contextAt + ContextRip)) is { } ip)
            suspects.Add(new Suspect(ip, EvidenceSource.InstructionPointer));

        return new DumpReport(time, code, ps, modules, stackUsable, suspects);
    }

    private static List<DumpModule> ReadModules(byte[] b, uint at, uint count)
    {
        var list = new List<DumpModule>();
        if (count > 4096 || !InRange(b, at, count * DriverEntrySize)) return list;
        for (int i = 0; i < count; i++)
        {
            int e = (int)at + i * DriverEntrySize;
            uint nameAt = U32(b, e);
            if (!InRange(b, nameAt, 4)) continue;
            uint chars = U32(b, (int)nameAt);
            if (chars == 0 || chars > 260 || !InRange(b, nameAt + 4, chars * 2)) continue;
            string name = Encoding.Unicode.GetString(b, (int)nameAt + 4, (int)chars * 2);
            list.Add(new DumpModule(name, U64(b, e + 0x38), U32(b, e + 0x48), U32(b, e + 0x88)));
        }
        return list;
    }

    private static DumpModule? Find(List<DumpModule> modules, ulong address) =>
        address == 0 ? null : modules.FirstOrDefault(m => m.Contains(address));

    private static bool InRange(byte[] b, uint at, uint size) => at > 0 && (ulong)at + size <= (ulong)b.Length;
    private static uint U32(byte[] b, int at) => BinaryPrimitives.ReadUInt32LittleEndian(b.AsSpan(at));
    private static ulong U64(byte[] b, int at) => BinaryPrimitives.ReadUInt64LittleEndian(b.AsSpan(at));
}

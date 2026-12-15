using System.Buffers.Binary;
using System.Text;
using Crashlens.Core;

namespace Crashlens.Tests;

public class MinidumpTests
{
    private const ulong Nt = 0xfffff800_7fa00000, Gpu = 0xfffff800_20000000, Wdf = 0xfffff800_30000000;
    private const ulong StackTop = 0xfffff800_116c4000;
    private const int StackAt = 0x4000, StackSize = 0x1000, ContextAt = 0x3000;

    /// <summary>Builds a triage dump with the same layout as a real Windows 11 minidump.</summary>
    private static byte[] Dump(uint code, ulong[] ps, ulong rsp, params (int Offset, ulong Value)[] stack)
    {
        var b = new byte[0x8000];
        Encoding.ASCII.GetBytes("PAGEDU64").CopyTo(b, 0);
        W32(b, 0x38, code);
        for (int i = 0; i < 4; i++) W64(b, 0x40 + i * 8, ps[i]);
        W32(b, 0xF98, 4);
        W64(b, 0xFA8, (ulong)new DateTime(2026, 11, 29, 11, 49, 37, DateTimeKind.Utc).ToFileTimeUtc());

        var mods = new (string Name, ulong Base, uint Size)[] { ("ntoskrnl.exe", Nt, 0x1450000), ("nvlddmkm.sys", Gpu, 0x100000), ("Wdf01000.sys", Wdf, 0x100000) };
        const int drivers = 0x5000, pool = 0x6000;
        W32(b, 0x2000 + 3 * 4, ContextAt);
        W32(b, 0x2000 + 10 * 4, StackAt);
        W32(b, 0x2000 + 11 * 4, StackSize);
        W32(b, 0x2000 + 12 * 4, drivers);
        W32(b, 0x2000 + 13 * 4, (uint)mods.Length);
        W64(b, 0x2048, StackTop);
        int s = pool;
        for (int i = 0; i < mods.Length; i++)
        {
            int e = drivers + i * 0x90;
            W32(b, e, (uint)s);
            W64(b, e + 0x38, mods[i].Base);
            W32(b, e + 0x48, mods[i].Size);
            W32(b, s, (uint)mods[i].Name.Length);
            Encoding.Unicode.GetBytes(mods[i].Name).CopyTo(b, s + 4);
            s += 4 + mods[i].Name.Length * 2 + 2;
        }
        W64(b, ContextAt + 0x98, rsp);
        W64(b, ContextAt + 0xF8, Nt + 0x500);
        foreach (var (off, v) in stack) W64(b, StackAt + off, v);
        return b;
    }

    private static void W32(byte[] b, int at, uint v) => BinaryPrimitives.WriteUInt32LittleEndian(b.AsSpan(at), v);
    private static void W64(byte[] b, int at, ulong v) => BinaryPrimitives.WriteUInt64LittleEndian(b.AsSpan(at), v);

    [Fact]
    public void Reads_code_parameters_time_and_drivers()
    {
        var r = Minidump.Read(Dump(0x1CA, [0x263f5079, 2, 3, 1], 0))!;
        Assert.Equal(0x1CAu, r.BugCheckCode);
        Assert.Equal(0x263f5079UL, r.Parameters[0]);
        Assert.Equal(new DateTime(2026, 11, 29, 11, 49, 37), r.TimeUtc);
        Assert.Equal(["ntoskrnl.exe", "nvlddmkm.sys", "Wdf01000.sys"], r.Modules.Select(m => m.Name));
    }

    [Fact]
    public void Not_a_dump_is_rejected() => Assert.Null(Minidump.Read(new byte[0x3000]));

    [Fact]
    public void Faulting_address_in_the_bug_check_names_the_driver()
    {
        // 0xD1: parameter 4 is the address of the code that touched bad memory.
        var r = Minidump.Read(Dump(0xD1, [0x10, 2, 0, Gpu + 0x1234], 0))!;
        Assert.Equal("nvlddmkm.sys", r.Prime!.Module.Name);
        Assert.Equal(EvidenceSource.BugCheckAddress, r.Prime.Source);
    }

    [Fact]
    public void Stale_stack_below_the_stack_pointer_is_not_evidence()
    {
        // The real 0x1CA dump: RSP is on another (NMI) stack, so everything captured is stale.
        var r = Minidump.Read(Dump(0x1CA, [1, 2, 3, 1], 0xfffff800_116f2c78, (0x100, Gpu + 0x10)))!;
        Assert.False(r.StackUsable);
        Assert.Null(r.Prime);
        // What remains is the instruction pointer, inside the kernel — as WinDbg reports for this dump.
        Assert.Equal(EvidenceSource.InstructionPointer, Assert.Single(r.Suspects).Source);
        Assert.True(r.KernelOnly);
    }

    [Fact]
    public void Only_the_live_stack_counts_and_drivers_outrank_frameworks()
    {
        var r = Minidump.Read(Dump(0x133, [0, 0, 0, 0], StackTop + 0x800,
            (0x100, Gpu + 0x10),        // below RSP: stale, ignored
            (0x808, Wdf + 0x20),        // live, but only the shared framework
            (0x900, Gpu + 0x30)))!;     // live, the driver above it
        Assert.True(r.StackUsable);
        Assert.Equal("nvlddmkm.sys", r.Prime!.Module.Name);
        Assert.Equal(EvidenceSource.Stack, r.Prime.Source);
    }

    [Fact]
    public void A_driver_on_the_stack_does_not_overrule_a_fault_address_in_the_kernel()
    {
        // The real 6 Dec dump: 0x0A faulting inside nt, an anti-cheat driver further up the stack.
        var r = Minidump.Read(Dump(0x0A, [0x83d8, 2, 0, Nt + 0x99], StackTop + 0x800, (0x900, Gpu + 0x30)))!;
        Assert.Null(r.Prime);
        Assert.True(r.KernelOnly);
        Assert.Equal("nvlddmkm.sys", Assert.Single(r.Leads).Module.Name);
    }

    [Fact]
    public void Crash_inside_the_kernel_only_is_reported_as_such()
    {
        var r = Minidump.Read(Dump(0x0A, [0, 2, 0, Nt + 0x99], 0))!;
        Assert.True(r.KernelOnly);
        Assert.Null(r.Prime);
    }
}

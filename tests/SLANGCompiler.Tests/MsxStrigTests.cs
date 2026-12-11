using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// runtime/libmsx_grp.asm の STRIG (msx2・msxlsx・msxrom)。BIOS の GTTRIG (00D8H) を msxbios (CALSLT 越し) で呼び、
/// 押されていれば 1、いなければ 0 を返す (PC-8001 の env の STRIG と同じ値)。n が 0〜4 の外なら BIOS を呼ばない
/// </summary>
public class MsxStrigTests
{
    private readonly string _repo = TestTools.RepoRoot();

    private (int Hl, List<(int Ix, int A)> Calls) Run(int n, int biosA)
    {
        var calls = new List<(int, int)>();
        var cpu = new MiniZ80(new byte[0x10000])
        {
            HL = n & 0xFFFF,
            OnCall = (target, c) =>
            {
                if (target != "msxlib.msxbios") return false;
                calls.Add((c.IX, c.A));
                c.A = biosA;
                return true;
            },
        };
        Assert.Null(cpu.Run(MiniZ80.Routine(_repo, "libmsx_grp.asm", "STRIG")));
        return (cpu.HL, calls);
    }

    [Theory]
    [InlineData(0, 0xFF, 1)]
    [InlineData(0, 0x00, 0)]
    [InlineData(1, 0xFF, 1)]
    [InlineData(2, 0x00, 0)]
    [InlineData(3, 0xFF, 1)]
    [InlineData(4, 0xFF, 1)]
    [InlineData(4, 0x01, 1)]     // FFH でなくても 0 でなければ押されている
    public void Strig_CallsGttrig(int n, int biosA, int expect)
    {
        var (hl, calls) = Run(n, biosA);
        Assert.Equal(expect, hl);
        Assert.Equal(new[] { (0x00D8, n) }, calls);
    }

    [Theory]
    [InlineData(5)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(0xFFFF)]
    public void Strig_OutOfRange_IsZeroWithoutBios(int n)
    {
        var (hl, calls) = Run(n, 0xFF);
        Assert.Equal(0, hl);
        Assert.Empty(calls);
    }
}

using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// ランタイムの MEMSET・MEMCPY (runtime.asm と、その写しの core.asm)。長さ 0・1 などの短い長さで、
/// 決めた範囲だけを書き、ほかのメモリーを書き換えないことを確かめる
/// (LDIR は BC = 0 を 65536 と見るので、長さの扱いを誤ると 64K を書く)。
/// ルーチンの ASM を、使う命令だけを持つ小さな Z80 (<see cref="MiniZ80"/>) で 64K のメモリーの上で動かす
/// </summary>
public class MemsetMemcpyLengthTests
{
    private readonly string _repo = TestTools.RepoRoot();

    private const int Dst = 0x8000;
    private const int Src = 0x4000;
    // SP は 0 から始める。PUSH は $FFFE・$FFFF の側に積むので、そこは比べない
    private const int StackLow = 0xFFF0;

    public static IEnumerable<object[]> Cases()
    {
        foreach (var file in new[] { "runtime.asm", "core.asm" })
            foreach (var len in new[] { 0, 1, 2, 3, 256 })
                yield return new object[] { file, len };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Memset_WritesOnlyTheGivenLength(string file, int len)
    {
        var body = MiniZ80.Routine(_repo, file, "MEMSET");
        var mem = Pattern();
        var before = (byte[])mem.Clone();
        const int value = 0xA5;

        var cpu = new MiniZ80(mem) { HL = Dst, DE = value, BC = len };
        cpu.Run(body);

        for (var i = 0; i < 0x10000; i++)
        {
            if (i >= StackLow) continue;
            var expect = i >= Dst && i < Dst + len ? (byte)value : before[i];
            Assert.True(mem[i] == expect,
                $"{file} MEMSET(${Dst:X4}, ${value:X2}, {len}): ${i:X4} が ${mem[i]:X2} (期待 ${expect:X2})");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Memcpy_CopiesOnlyTheGivenLength(string file, int len)
    {
        var body = MiniZ80.Routine(_repo, file, "MEMCPY");
        var mem = Pattern();
        var before = (byte[])mem.Clone();

        var cpu = new MiniZ80(mem) { HL = Dst, DE = Src, BC = len };
        cpu.Run(body);

        for (var i = 0; i < 0x10000; i++)
        {
            if (i >= StackLow) continue;
            var expect = i >= Dst && i < Dst + len ? before[Src + (i - Dst)] : before[i];
            Assert.True(mem[i] == expect,
                $"{file} MEMCPY(${Dst:X4}, ${Src:X4}, {len}): ${i:X4} が ${mem[i]:X2} (期待 ${expect:X2})");
        }
    }

    /// <summary>番地ごとに違う値で埋めたメモリー (MEMSET の値 $A5 とも、写す元とも見分けられるように)</summary>
    private static byte[] Pattern()
    {
        var mem = new byte[0x10000];
        for (var i = 0; i < mem.Length; i++)
            mem[i] = (byte)((i * 7 + (i >> 8) + 1) & 0xFF);
        return mem;
    }
}

using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// zxn の DMA_COPY・DMA_FILL (libzxn_base.asm)。ルーチンの ASM を小さな Z80 (<see cref="MiniZ80"/>) で動かし、
/// zxnDMA に渡す番地・長さ・番地の動き (WR1・WR2) を取り出して、DMA の 1 バイトずつの転送をまねて 64K のメモリーに当てる。
/// DMA_COPY は範囲が重なっていても memmove と同じ結果になること (向きを誤ると前から写して壊れる)、
/// DMA_FILL は決めた範囲だけを埋めること、長さ 0 と FFFFH を越える範囲では何もしないことを見る。
/// DMA に送るバイト列そのもの (WR0〜WR6 の並び) は、この試験では見ない
/// </summary>
public class ZxnDmaTests
{
    private readonly string _repo = TestTools.RepoRoot();
    private const string RuntimeFile = "libzxn_base.asm";

    // 本体の中のデータのラベル (.value・.wr1 など) とスタックの置き場。試すメモリーの範囲と重ねず、比べない
    private const int WorkLow = 0x0100;
    private const int WorkHigh = 0x0400;

    public static IEnumerable<object[]> CopyCases() => new[]
    {
        new object[] { 0x8000, 0x9000, 0 },
        new object[] { 0x8000, 0x9000, 1 },
        new object[] { 0x8000, 0x9000, 300 },
        new object[] { 0x8002, 0x8000, 10 },     // 重なって後ろへ
        new object[] { 0x8000, 0x8003, 10 },     // 重なって前へ
        new object[] { 0x8000, 0x8000, 16 },     // 同じ所
        new object[] { 0x800F, 0x8000, 16 },     // 1 バイトだけ重なる (後ろへ)
        new object[] { 0x8010, 0x8000, 16 },     // くっついている (重ならない)
        new object[] { 0x8000, 0x8010, 16 },
        new object[] { 0x8001, 0x8000, 0x4000 }, // 大きく重なって後ろへ
        new object[] { 0xFFF8, 0x8000, 8 },      // 先がちょうど FFFFH で終わる
        new object[] { 0xFFF8, 0x8000, 9 },      // 先が FFFFH を越える (何もしない)
        new object[] { 0x8000, 0xFFF8, 8 },      // 元がちょうど FFFFH で終わる
        new object[] { 0x8000, 0xFFF8, 9 },      // 元が FFFFH を越える (何もしない)
        new object[] { 0x8000, 0x9000, 0xFFFF }, // 越える (何もしない)
    };

    public static IEnumerable<object[]> FillCases() => new[]
    {
        new object[] { 0x8000, 0 },
        new object[] { 0x8000, 1 },
        new object[] { 0x8000, 2 },
        new object[] { 0x8000, 100 },
        new object[] { 0xFFF0, 16 },             // ちょうど FFFFH で終わる
        new object[] { 0xFFF0, 17 },             // FFFFH を越える (何もしない)
    };

    [Theory]
    [MemberData(nameof(CopyCases))]
    public void DmaCopy_ActsLikeMemmove(int dst, int src, int len)
    {
        var mem = Pattern();
        var before = (byte[])mem.Clone();

        Transfer(mem, "DMA_COPY", hl: dst, de: src, bc: len);

        var fits = len > 0 && dst + len - 1 <= 0xFFFF && src + len - 1 <= 0xFFFF;
        var expect = (byte[])before.Clone();
        if (fits) Array.Copy(before, src, expect, dst, len); // 重なっていても元の中身を写す (memmove)
        Compare(mem, expect, $"DMA_COPY(${dst:X4}, ${src:X4}, {len})");
    }

    [Theory]
    [MemberData(nameof(FillCases))]
    public void DmaFill_FillsOnlyTheGivenRange(int addr, int len)
    {
        var mem = Pattern();
        var before = (byte[])mem.Clone();
        const int value = 0xA5;

        // 値は E。D に別の値を入れて、下位 8 ビットだけを使うことも見る
        Transfer(mem, "DMA_FILL", hl: addr, de: 0x1200 | value, bc: len);

        var fits = len > 0 && addr + len - 1 <= 0xFFFF;
        var expect = (byte[])before.Clone();
        if (fits) Array.Fill(expect, (byte)value, addr, len);
        Compare(mem, expect, $"DMA_FILL(${addr:X4}, ${value:X2}, {len})");
    }

    /// <summary>
    /// name を動かし、ZXN_DMAGO へ来たら ZXN_DMAGO も OTIR まで動かして、送る値で DMA の転送をまねる。
    /// RET で戻ったら何もしない
    /// </summary>
    private void Transfer(byte[] mem, string name, int hl, int de, int bc)
    {
        var cpu = new MiniZ80(mem) { HL = hl, DE = de, BC = bc, SP = WorkHigh, LabelBase = WorkLow };
        var to = cpu.Run(MiniZ80.Routine(_repo, RuntimeFile, name));
        if (to == null) return;
        Assert.Equal("zxn_dmago", to);

        // ZXN_DMAGO: HL = A (元) の番地、DE = B (先) の番地、BC = 長さ、A = WR1
        int srcA = cpu.HL, dstB = cpu.DE, len = cpu.BC, wr1 = cpu.A;
        Assert.True(len >= 1, $"{name}: ZXN_DMAGO に長さ 0 を渡した");
        var go = new MiniZ80(mem) { HL = srcA, DE = dstB, BC = len, A = wr1, SP = WorkHigh, LabelBase = WorkLow + 0x80 };
        Assert.Equal("(otir)", go.Run(MiniZ80.Routine(_repo, RuntimeFile, "ZXN_DMAGO")));
        var wr1Sent = mem[go.LabelAddress(".wr1")];
        var wr2Sent = mem[go.LabelAddress(".wr2")];
        Assert.Equal(wr1, wr1Sent);
        Assert.Equal(srcA, mem[go.LabelAddress(".source")] | (mem[go.LabelAddress(".source") + 1] << 8));
        Assert.Equal(dstB, mem[go.LabelAddress(".dest")] | (mem[go.LabelAddress(".dest") + 1] << 8));
        Assert.Equal(len, mem[go.LabelAddress(".length")] | (mem[go.LabelAddress(".length") + 1] << 8));

        // WR1 = 0 D6 D5 D4 D3 1 0 0 (D3 = 0 でメモリー)、WR2 = 0 D6 D5 D4 D3 0 0 0
        Assert.True((wr1 & 0x8F) == 0x04, $"{name}: WR1 が ${wr1:X2}");
        Assert.True((wr2Sent & 0x8F) == 0x00, $"{name}: WR2 が ${wr2Sent:X2}");
        int stepA = Step(wr1), stepB = Step(wr2Sent);

        // 連続の転送: 1 バイトずつ、A から読んで B に書き、それぞれの番地を動かす
        for (var i = 0; i < len; i++)
        {
            mem[dstB] = mem[srcA];
            srcA = (srcA + stepA) & 0xFFFF;
            dstB = (dstB + stepB) & 0xFFFF;
        }
    }

    /// <summary>WR1・WR2 の D5 D4: 00 = 減る、01 = 増える、1x = 固定</summary>
    private static int Step(int wr) => ((wr >> 4) & 3) switch { 0 => -1, 1 => 1, _ => 0 };

    private static void Compare(byte[] mem, byte[] expect, string what)
    {
        for (var i = 0; i < 0x10000; i++)
        {
            if (i >= WorkLow && i < WorkHigh) continue;
            Assert.True(mem[i] == expect[i], $"{what}: ${i:X4} が ${mem[i]:X2} (期待 ${expect[i]:X2})");
        }
    }

    /// <summary>番地ごとに違う値で埋めたメモリー</summary>
    private static byte[] Pattern()
    {
        var mem = new byte[0x10000];
        for (var i = 0; i < mem.Length; i++)
            mem[i] = (byte)((i * 7 + (i >> 8) + 1) & 0xFF);
        return mem;
    }
}

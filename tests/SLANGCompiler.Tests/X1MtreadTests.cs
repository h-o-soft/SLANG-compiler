using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// runtime/libx1native_tape.asm の MTREAD・MTREADJP (x1native)。テープのビット列を 8255 のポート ($1A01) の読み値として流し、
/// 情報ブロックのデータのサイズだけ load_addr に読み込むことを確かめる。成功したとき、MTREAD は読んだサイズを返し、MTREADJP は jp_addr に
/// ジャンプする。失敗したときは、どちらも $FFFF を返す
/// </summary>
public class X1MtreadTests
{
    private readonly string _repo = TestTools.RepoRoot();

    private const int InfoBuf = 0xE000;
    private const int LoadAddr = 0x4000;

    /// <summary>
    /// テープの 1 ビット。ポートの読み値の bit 0 はテープが読める状態 (0 なら読み込みのエラー)、bit 1 がデータの線。
    /// 線を下げて上げ (立ち上がり)、少し後に読む値がビットの値になる
    /// </summary>
    private static void Bit(Queue<int> q, bool one)
    {
        q.Enqueue(0x01);
        q.Enqueue(0x03);
        q.Enqueue(one ? 0x03 : 0x01);
    }

    private static void Bits(Queue<int> q, bool one, int count)
    {
        for (var i = 0; i < count; i++) Bit(q, one);
    }

    /// <summary>1 バイト (スタートビットの 1 と、MSB から順に並ぶ 8 ビットのデータ)</summary>
    private static void Byte(Queue<int> q, int v)
    {
        Bit(q, true);
        for (var i = 7; i >= 0; i--) Bit(q, ((v >> i) & 1) != 0);
    }

    /// <summary>ブロック 1 つ (リーダの 1 の並び、0 と 1 の同期信号、データ、チェックサムの 2 バイト)</summary>
    private static void Block(Queue<int> q, int leader, int zeros, int ones, byte[] data)
    {
        Bits(q, true, leader);
        Bits(q, false, zeros);
        Bits(q, true, ones);
        foreach (var b in data) Byte(q, b);
        Byte(q, 0);
        Byte(q, 0);
    }

    /// <summary>情報ブロック (32 バイト)。0x12〜0x13 にデータのサイズ、0x14〜0x15 にロードアドレス (MTREAD は使わない)</summary>
    private static byte[] InfoBlock(int size)
    {
        var info = new byte[32];
        info[0] = 0x01;
        for (var i = 0; i < 5; i++) info[1 + i] = (byte)"STAGE"[i];
        info[0x12] = (byte)size;
        info[0x13] = (byte)(size >> 8);
        info[0x14] = 0x00;
        info[0x15] = 0x90;
        return info;
    }

    private static byte[] Data(int size) =>
        Enumerable.Range(0, size).Select(i => (byte)(i * 7 + 3)).ToArray();

    /// <summary>情報ブロックとデータブロックを続けたテープ。dataBits を渡すと、データブロックをその数のビットで切る</summary>
    private static Queue<int> Tape(byte[] data, int? dataBits = null)
    {
        var q = new Queue<int>();
        Block(q, 300, 40, 41, InfoBlock(data.Length));
        var d = new Queue<int>();
        Block(d, 300, 20, 21, data);
        var n = dataBits is int bits ? bits * 3 : d.Count;
        foreach (var v in d.Take(n)) q.Enqueue(v);
        return q;
    }

    private sealed record Result(string? Exit, int Hl, int De, bool Iff, List<string> Calls, byte[] Mem, int Left);

    private Result Run(Queue<int> tape, string name, int de = 0)
    {
        var mem = new byte[0x10000];
        var calls = new List<string>();
        var cpu = new MiniZ80(mem)
        {
            SP = 0xFF00,
            HL = LoadAddr,
            DE = de,
            Iff = true,
            MaxSteps = 2_000_000,
            // 読み終えたテープは、読めない状態 (bit 0 が 0) に見せる
            OnIn = port =>
            {
                Assert.Equal(0x1A01, port);
                return tape.Count > 0 ? tape.Dequeue() : 0x00;
            },
            OnCall = (target, _) =>
            {
                if (target is not ("mt_ctrl_play" or "mt_ctrl_stop")) return false;
                calls.Add(target);
                return true;
            },
        };
        cpu.PlaceLabel("mt_infobuf", InfoBuf);
        var body = name == "MTREAD"
            ? MiniZ80.Fragments(_repo, "libx1native_tape.asm", "MTREAD")
            : MiniZ80.Fragments(_repo, "libx1native_tape.asm", "MTREADJP", "MTREAD");
        var exit = cpu.Run(body, name.ToLowerInvariant());
        return new Result(exit, cpu.HL, cpu.DE, cpu.Iff, calls, mem, tape.Count);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(36)]
    [InlineData(300)]      // 256 バイトを越える (サイズの上位バイトが 0 でない)
    public void Mtread_ReturnsDataSize(int size)
    {
        var data = Data(size);
        var r = Run(Tape(data), "MTREAD");
        Assert.Null(r.Exit);
        Assert.Equal(size, r.Hl);
        Assert.Equal(data, r.Mem.AsSpan(LoadAddr, size).ToArray());
        Assert.Equal(0, r.Mem[LoadAddr + size]);                   // サイズの後ろには書かない
        Assert.Equal(new[] { "mt_ctrl_play", "mt_ctrl_stop" }, r.Calls);
        Assert.True(r.Iff);                                         // 入口の割り込みの許可を戻す
        Assert.Equal(2 * 9 * 3, r.Left);                            // データブロックのチェックサムの 2 バイトは読まない
    }

    [Fact]
    public void Mtread_NoTape_ReturnsFFFF()
    {
        var r = Run(new Queue<int>(), "MTREAD");
        Assert.Null(r.Exit);
        Assert.Equal(0xFFFF, r.Hl);
        Assert.Equal(new[] { "mt_ctrl_play", "mt_ctrl_stop" }, r.Calls);
        Assert.True(r.Iff);
    }

    [Fact]
    public void Mtread_DataBlockCut_ReturnsFFFF()
    {
        // データブロックの途中 (リーダ・同期信号と 2 バイト半) でテープが切れる
        var r = Run(Tape(Data(10), dataBits: 300 + 20 + 21 + 9 * 2 + 4), "MTREAD");
        Assert.Null(r.Exit);
        Assert.Equal(0xFFFF, r.Hl);
        Assert.Equal(new[] { "mt_ctrl_play", "mt_ctrl_stop" }, r.Calls);
        Assert.True(r.Iff);
    }

    [Fact]
    public void Mtreadjp_Success_JumpsToAddress()
    {
        var data = Data(36);
        var r = Run(Tape(data), "MTREADJP", de: 0x4010);
        Assert.Equal("(hl)", r.Exit);                               // JP (HL)
        Assert.Equal(0x4010, r.Hl);
        Assert.Equal(data, r.Mem.AsSpan(LoadAddr, data.Length).ToArray());
    }

    [Fact]
    public void Mtreadjp_Failure_ReturnsFFFF()
    {
        var r = Run(new Queue<int>(), "MTREADJP", de: 0x4010);
        Assert.Null(r.Exit);
        Assert.Equal(0xFFFF, r.Hl);
    }
}

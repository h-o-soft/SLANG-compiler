using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// msxrom のキー入力 (runtime/libmsxrom_input.asm) と、SCREEN(x,y) の下回り sSCRN (runtime/libmsx_grp.asm)。
/// BIOS (CHSNS・CHGET・CHPUT・BEEP・RDVRM) はまねる
/// </summary>
public class MsxRomInputTests
{
    private readonly string _repo = TestTools.RepoRoot();

    private sealed class Bios
    {
        public readonly Queue<int> Keys = new();
        public readonly List<int> Printed = new();
        public int Beeps;
        public int Chget;
        public bool Waiting => Keys.Count > 0;

        public bool Call(string target, MiniZ80 c)
        {
            switch (target)
            {
                case "$009c":   // CHSNS: Z = 押されていない
                    c.A = Waiting ? 0xFF : 0;
                    c.Z = !Waiting;
                    return true;
                case "$009f":   // CHGET
                    Assert.True(Waiting, "キーが無いのに CHGET を呼んだ (待ち続ける)");
                    Chget++;
                    c.A = Keys.Dequeue();
                    return true;
                case "$00a2":   // CHPUT
                    Printed.Add(c.A);
                    return true;
                case "$00c0":   // BEEP (AF・BC・DE・HL を壊す)
                    Beeps++;
                    c.A = 0x55; c.BC = 0xDEAD; c.DE = 0xBEEF; c.HL = 0xCAFE;
                    return true;
            }
            return false;
        }
    }

    [Theory]
    [InlineData(0, new int[0], 0, 0)]          // 押されていない: 待たずに 0
    [InlineData(0, new[] { 0x41 }, 0x41, 1)]
    [InlineData(1, new[] { 0x42 }, 0x42, 1)]     // 1 以上: 待って読む
    [InlineData(5, new[] { 0x1C }, 0x1C, 1)]
    public void Inkey(int n, int[] keys, int expect, int chget)
    {
        var bios = new Bios();
        foreach (var k in keys) bios.Keys.Enqueue(k);
        var cpu = new MiniZ80(new byte[0x10000]) { SP = 0xF000, LabelBase = 0xE000, OnCall = bios.Call };
        cpu.HL = n;
        Assert.Null(cpu.Run(MiniZ80.Routine(_repo, "libmsxrom_input.asm", "INKEY")));
        Assert.Equal(expect, cpu.HL);
        Assert.Equal(chget, bios.Chget);
    }

    private const int Buf = 0x9000;

    /// <summary>1 行入力 (MSXRGETL) に keys を打つ。入れ物の 81 バイトの後ろは前もって 5AH で埋めておき、変わらないことを見る</summary>
    private (byte[] Mem, Bios Bios) Line(IEnumerable<int> keys)
    {
        var bios = new Bios();
        foreach (var k in keys) bios.Keys.Enqueue(k);
        var mem = new byte[0x10000];
        for (var a = Buf; a < Buf + 128; a++) mem[a] = 0x5A;
        var cpu = new MiniZ80(mem) { SP = 0xF000, LabelBase = 0xE000, OnCall = bios.Call, MaxSteps = 1_000_000 };
        cpu.DE = Buf; cpu.HL = 0x1234; cpu.BC = 0x5678;
        Assert.Null(cpu.Run(MiniZ80.Routine(_repo, "libmsxrom_input.asm", "MSXRGETL")));
        Assert.Equal((Buf, 0x1234, 0x5678), (cpu.DE, cpu.HL, cpu.BC));
        Assert.Empty(bios.Keys);
        for (var a = Buf + 81; a < Buf + 128; a++) Assert.True(mem[a] == 0x5A, $"入れ物の後ろ {a - Buf} を書いた");
        return (mem, bios);
    }

    private static string Text(byte[] mem)
    {
        var n = 0;
        while (mem[Buf + n] != 0) n++;
        return new string(mem[Buf..(Buf + n)].Select(b => (char)b).ToArray());
    }

    private static IEnumerable<int> Chars(int n, char from = 'A') => Enumerable.Range(0, n).Select(i => (int)(char)(from + i % 26));

    [Fact]
    public void Line_TypedText()
    {
        var (mem, bios) = Line("AB".Select(c => (int)c).Append(0x08).Append('C').Append(0x0D));
        Assert.Equal("AC", Text(mem));
        Assert.Equal(new[] { 'A', 'B', 8, ' ', 8, 'C', 0x0D, 0x0A }, bios.Printed);
    }

    [Fact]
    public void Line_BsWhenEmpty_DoesNothing()
    {
        var (mem, bios) = Line(new[] { 0x08, 0x7F, 'X', 0x0D });
        Assert.Equal("X", Text(mem));
        Assert.Equal(new[] { 'X', 0x0D, 0x0A }, bios.Printed);   // カーソルも動かさない
    }

    [Theory]
    [InlineData(79)]
    [InlineData(80)]
    public void Line_UpTo80(int n)
    {
        var (mem, bios) = Line(Chars(n).Append(0x0D));
        Assert.Equal(new string(Chars(n).Select(c => (char)c).ToArray()), Text(mem));
        Assert.Equal(0, bios.Beeps);
    }

    [Theory]
    [InlineData(81)]
    [InlineData(90)]
    public void Line_MoreThan80_IsRefusedWithBeep(int n)
    {
        var (mem, bios) = Line(Chars(n).Append(0x0D));
        Assert.Equal(new string(Chars(80).Select(c => (char)c).ToArray()), Text(mem));
        Assert.Equal(n - 80, bios.Beeps);
        Assert.Equal(80 + 2, bios.Printed.Count);   // 81 字目からは画面にも出さない
    }

    [Fact]
    public void Line_FullThenBs_AcceptsOneMore()
    {
        var (mem, _) = Line(Chars(80).Append('!').Append(0x08).Append('#').Append(0x0D));
        var t = Text(mem);
        Assert.Equal(80, t.Length);
        Assert.Equal('#', t[^1]);
    }

    [Fact]
    public void Line_FullThenEsc_IsEsc()
    {
        var (mem, _) = Line(Chars(80).Append('!').Append(0x1B));
        Assert.Equal(new byte[] { 0x1B, 0 }, mem[Buf..(Buf + 2)]);
    }

    [Fact]
    public void Line_ControlCharsAreIgnored()
    {
        var (mem, _) = Line(new[] { 'A', 0x01, 0x1C, 'B', 0x0D });
        Assert.Equal("AB", Text(mem));
    }

    /// <summary>LOCATE(x, y) は 0 から数える (ほかの env と同じ)。BIOS の POSIT には 1 から数えた桁 (H)・行 (L) を渡す</summary>
    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 10)]
    [InlineData(39, 23)]
    public void Locate_IsZeroBased(int x, int y)
    {
        int? pos = null;
        var cpu = new MiniZ80(new byte[0x10000])
        {
            SP = 0xF000,
            LabelBase = 0xE000,
            OnCall = (t, c) => { if (t != "posit") return false; pos = c.HL; return true; },
        };
        cpu.HL = x; cpu.DE = y;
        Assert.Null(cpu.Run(MiniZ80.Routine(_repo, "libmsxrom_print.asm", "LOCATE")));
        Assert.Equal((x + 1) << 8 | (y + 1), pos);
    }

    /// <summary>sSCRN: 画面のモードと字の並びの幅 (LINLEN) から VRAM の番地を求めて RDVRM で読む</summary>
    [Theory]
    [InlineData(0, 40, 39, 4, 5, 0x0000 + 5 * 40 + 4 + 1)]    // 40 桁の画面に 39 桁: 左に 1 桁の空き
    [InlineData(0, 40, 37, 0, 0, 0x0000 + 2)]                // 37 桁: 左に 2 桁
    [InlineData(0, 80, 80, 79, 23, 0x0000 + 23 * 80 + 79)]   // 80 桁
    [InlineData(1, 40, 32, 3, 2, 0x1800 + 2 * 32 + 3)]       // SCREEN 1 (32 桁)
    [InlineData(1, 40, 29, 0, 1, 0x1800 + 1 * 32 + 2)]       // 29 桁: (33 - 29) / 2 = 2
    public void Sscrn_ReadsTheRightVramAddress(int mode, int linl40, int linlen, int x, int y, int addr)
    {
        var mem = new byte[0x10000];
        int? read = null;
        var cpu = new MiniZ80(mem)
        {
            SP = 0xF000,
            LabelBase = 0xE000,
            OnCall = (t, c) =>
            {
                if (t != "msxlib.msxbios") return false;
                Assert.Equal(0x004A, c.IX);
                read = c.HL;
                c.A = 0x41;
                return true;
            },
        };
        mem[0xFCAF] = (byte)mode;
        mem[0xF3B3] = 0x00; mem[0xF3B4] = 0x00;   // TXTNAM
        mem[0xF3BD] = 0x00; mem[0xF3BE] = 0x18;   // T32NAM
        mem[0xF3AE] = (byte)linl40;
        mem[0xF3B0] = (byte)linlen;
        cpu.HL = y << 8 | x;
        Assert.Null(cpu.Run(MiniZ80.Routine(_repo, "libmsx_grp.asm", "sSCRN")));
        Assert.Equal(addr, read);
        Assert.Equal(0x41, cpu.A);
        Assert.Equal(y << 8 | x, cpu.HL);
    }

    [Fact]
    public void Sscrn_OtherModes_Return0WithoutReading()
    {
        var mem = new byte[0x10000];
        var cpu = new MiniZ80(mem) { SP = 0xF000, LabelBase = 0xE000, OnCall = (_, _) => false };
        mem[0xFCAF] = 2;
        cpu.A = 0x77;
        Assert.Null(cpu.Run(MiniZ80.Routine(_repo, "libmsx_grp.asm", "sSCRN")));
        Assert.Equal(0, cpu.A);
    }
}

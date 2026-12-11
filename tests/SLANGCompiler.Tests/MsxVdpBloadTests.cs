using System.Text;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// runtime/libmsx2_file.asm の VDP_BLOAD (BSAVE ,S のファイルを VRAM のページへ読む)。断片を AILZ80ASM で組み、
/// <see cref="Z80Bytes"/> で動かす。FOPEN・FREAD・FCLOSE はまね (メモリーの中のファイル。本物と同じく、DOS (M2BDOS) が
/// 割り込みを許して戻る)。VDP は、R#14 + 99H で
/// 書く番地を決め、98H で書く所のまね。番地は 16KB の中だけで進める (境で決め直さないと、違う所に書いて落ちる)
/// </summary>
public class MsxVdpBloadTests
{
    private static readonly Lazy<Dictionary<string, int>> Sym = new(() => Msx2TrampolineTests.Assemble("libmsx2_file.asm", out Bin, Source));
    private static byte[] Bin = Array.Empty<byte>();

    private static string Source() =>
        " ORG $0100\n"
        + string.Concat(new[] { "VDPWORK", "VDPBASE", "VDPRESTORE" }.Select(n => Msx2TrampolineTests.Fragment("libmsx_vdp.asm", n)))
        + Msx2TrampolineTests.Fragment("libmsx2_file.asm", "VDP_BLOAD")
        + "FOPEN:\n RET\nFREAD:\n RET\nFCLOSE:\n RET\n"
        + "VDPEXITHOOK:\n LD (M2EXITVDP),HL\n RET\nM2EXITVDP: DW 0\n"
        + "VDPVER: DB 0\nVDPLOP: DB 0\nVDPIFF: DB 0\nVDPR8: DB 0\nVDPCMDB: DS 15\nVDPYMAX: DW 0\nVDPARG: DS 8\n"
        + "VDPBLF: DW 0\nVDPBLNAME: DW 0\nVDPBLHDR: DS 8\nVDPBLBUF: DS 128\nVDPBLCUR: DW 0\nVDPBLEND: DW 0\nVDPBLPEND: DW 0\n"
        + "VDPBLBASE: DW 0\nVDPBLHI: DB 0\nVDPBLN: DW 0\nVDPBLGOT: DW 0\nVDPBLRET: DW 0\nVDPBLW: DB 0\nVDPBLIFF: DB 0\n";

    private const int NameAt = 0xE000;

    private sealed class Rig
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly byte[] Vram = new byte[0x20000];
        public readonly Dictionary<string, int> S = Sym.Value;
        public readonly Z80Bytes Cpu;
        public readonly List<string> Bad = new();
        public readonly List<string> Calls = new();
        public byte[]? File;
        public int Pos;
        public int FailReadAt = -1;   // この回の FREAD で FFFFH を返す
        public bool FailClose;        // FCLOSE が閉じられない (本物と同じく、開いたままで 0 でない値を返す)
        public bool IsOpen;
        private int _reads;
        private int? _latch;
        private int _addr;

        public Rig(int ver, int scr)
        {
            Bin.CopyTo(Mem, 0x0100);
            Mem[0xFCAF] = (byte)scr;
            Mem[0xFCC1] = 0x80;
            Z80Bytes? cpu = null;
            cpu = new Z80Bytes
            {
                Read = a => Mem[a & 0xFFFF],
                Write = (a, v) => Mem[a & 0xFFFF] = (byte)v,
                In = p => { if (p == 0x99) { _latch = null; } return 0; },   // S#2: CE = 0 (コマンドは動いていない)
                Out = (p, v) =>
                {
                    switch (p)
                    {
                        case 0x99:
                            if (cpu!.Iff) Bad.Add("99H に割り込みを許したまま書いた");
                            if (_latch == null) { _latch = v; return; }
                            if ((v & 0x80) != 0) { if ((v & 0x3F) == 14) _r14 = _latch.Value & 7; }
                            else if ((v & 0x40) != 0) _addr = _r14 << 14 | (v & 0x3F) << 8 | _latch.Value;
                            else Bad.Add("読む番地を決めた");
                            _latch = null;
                            return;
                        case 0x98:
                            Vram[_addr] = (byte)v;
                            _addr = _addr & ~0x3FFF | (_addr + 1 & 0x3FFF);   // 16KB の中だけで進む
                            return;
                    }
                    Bad.Add($"知らないポート {p:X2}");
                },
                OnCall = (to, c) =>
                {
                    if (to == 0x000C) { c.A = ver; c.Iff = false; return true; }
                    if (to == S["FOPEN"])
                    {
                        var sb = new StringBuilder();
                        for (var a = c.DE; Mem[a] != 0; a++) sb.Append((char)Mem[a]);
                        Calls.Add($"open {c.HL} {sb} {c.BC}");
                        c.HL = File != null && sb.ToString() == "PIC.SC5" ? 0 : 255;
                        IsOpen = c.HL == 0;
                        Pos = 0;
                        c.Iff = true;   // M2BDOS は EI して戻る
                        return true;
                    }
                    if (to == S["FREAD"])
                    {
                        Calls.Add($"read {c.HL} {c.BC}");
                        c.Iff = true;
                        if (_reads++ == FailReadAt) { c.HL = 0xFFFF; return true; }
                        var n = Math.Min(c.BC, File!.Length - Pos);
                        for (var i = 0; i < n; i++) Mem[c.DE + i & 0xFFFF] = File[Pos + i];
                        Pos += n;
                        c.HL = n;
                        return true;
                    }
                    if (to == S["FCLOSE"])
                    {
                        Calls.Add($"close {c.HL}");
                        c.Iff = true;
                        if (FailClose) { c.HL = 255; return true; }
                        IsOpen = false;
                        c.HL = 0;
                        return true;
                    }
                    return false;
                },
                SP = 0xF000,
            };
            Cpu = cpu;
            Cpu.Iff = true;
            Assert.Null(Cpu.Call(S["VDPWORK"]));
            Encoding.ASCII.GetBytes("PIC.SC5\0").CopyTo(Mem, NameAt);
        }

        private int _r14;

        public int Run(int f, int p, bool iff = true)
        {
            Cpu.HL = f; Cpu.DE = NameAt; Cpu.BC = p & 0xFFFF;
            Cpu.Iff = iff;
            Cpu.LongestDi = 0;
            Assert.Null(Cpu.Call(S["VDP_BLOAD"]));
            Assert.Empty(Bad);
            Assert.Equal(iff, Cpu.Iff);   // ファイルを読む間は DOS が許すが、戻るときは呼んだときの許しに戻す
            return Cpu.HL;
        }
    }

    private static byte[] Bsave(int start, int end, byte[] data) =>
        new byte[] { 0xFE, (byte)start, (byte)(start >> 8), (byte)end, (byte)(end >> 8), 0, 0 }.Concat(data).ToArray();

    private static byte[] Pattern(int n, int k) => Enumerable.Range(0, n).Select(i => (byte)(i * k + (i >> 8) * 7 + k)).ToArray();

    private static void AssertOnly(byte[] vram, int at, byte[] data)
    {
        for (var a = 0; a < vram.Length; a++)
        {
            var e = a >= at && a < at + data.Length ? data[a - at] : 0;
            if (vram[a] != e) Assert.Fail($"VRAM {a:X5} が {vram[a]:X2} (期待 {e:X2})");
        }
    }

    [SkippableTheory]
    [InlineData(5, 0, 0x0000, 0x7FFF, 0x00000)]
    [InlineData(5, 1, 0x0000, 0x69FF, 0x08000)]
    [InlineData(5, 3, 0x1234, 0x1FFF, 0x19234)]     // 始めが半端
    [InlineData(5, 0, 0x3FD3, 0x4100, 0x03FD3)]     // 128 バイトの読み込みの途中で 16KB の境 (4000H) を越える
    [InlineData(8, 1, 0xBFF1, 0xC0F0, 0x1BFF1)]     // 同じ (1BFFFH → 1C000H)
    [InlineData(8, 0, 0x0000, 0xD3FF, 0x00000)]
    [InlineData(8, 1, 0x0000, 0xFFFF, 0x10000)]     // 65536 バイト
    [InlineData(5, 0, 0x7FFF, 0x7FFF, 0x07FFF)]     // 1 バイト
    public void Loads_TheFileIntoThePage(int scr, int p, int start, int end, int at)
    {
        var r = new Rig(1, scr);
        var data = Pattern(end - start + 1, 3);
        r.File = Bsave(start, end, data);
        Assert.Equal(0, r.Run(2, p));
        AssertOnly(r.Vram, at, data);
        Assert.Equal("open 2 PIC.SC5 1", r.Calls[0]);
        Assert.Equal("close 2", r.Calls[^1]);
        Assert.Single(r.Calls, c => c.StartsWith("close"));
        Assert.True(r.Cpu.LongestDi < 1500, $"割り込みを止めたまま {r.Cpu.LongestDi} 命令");
    }

    [SkippableFact]
    public void Screen8_FullPage_OneByteShort_Returns3()
    {
        var r = new Rig(1, 8);
        var data = Pattern(0x10000, 5);
        r.File = Bsave(0, 0xFFFF, data[..^1]);
        Assert.Equal(3, r.Run(0, 1));
        AssertOnly(r.Vram, 0x10000, data[..^1]);
        Assert.Equal("close 0", r.Calls[^1]);
    }

    /// <summary>
    /// ページの終わりより先のバイトは読み捨てる。読み込みの途中で終わりに来る形 (7FF0H〜8010H) と、
    /// 読み込みが丸ごと終わりより先になる形 (7F00H〜80FFH。8000H からの 2 回は書かない)
    /// </summary>
    [SkippableTheory]
    [InlineData(0x7FF0, 0x8010)]
    [InlineData(0x7F00, 0x80FF)]
    public void PastThePageEnd_IsDiscarded(int start, int end)
    {
        var r = new Rig(1, 5);
        var data = Pattern(end - start + 1, 7);
        r.File = Bsave(start, end, data);
        Assert.Equal(0, r.Run(0, 0));
        AssertOnly(r.Vram, start, data[..(0x8000 - start)]);
        Assert.Equal(r.File.Length, r.Pos);   // 残りも読んだ
    }

    [SkippableTheory]
    [InlineData("none", 1)]
    [InlineData("short header", 2)]
    [InlineData("bad mark", 2)]
    [InlineData("end before start", 2)]
    [InlineData("read error", 3)]
    [InlineData("short data", 3)]
    public void Errors(string kind, int expect)
    {
        var r = new Rig(1, 5);
        r.File = kind switch
        {
            "none" => null,
            "short header" => new byte[] { 0xFE, 0, 0 },
            "bad mark" => Bsave(0, 0x10, Pattern(0x11, 1)).Select((b, i) => i == 0 ? (byte)0xFD : b).ToArray(),
            "end before start" => Bsave(0x100, 0xFF, Array.Empty<byte>()),
            _ => Bsave(0, 0x3FF, Pattern(kind == "short data" ? 0x200 : 0x400, 1)),
        };
        if (kind == "read error") r.FailReadAt = 3;
        Assert.Equal(expect, r.Run(0, 0));
        if (expect == 1) Assert.DoesNotContain(r.Calls, c => c.StartsWith("close"));
        else Assert.Equal("close 0", r.Calls[^1]);
    }

    /// <summary>閉じられなければ、読めたかどうかを問わず 5 (f は開いたまま。FCLOSE(f) で閉じ直せる)。閉じられれば開いていない</summary>
    [SkippableTheory]
    [InlineData(false, false, 0)]
    [InlineData(true, false, 5)]
    [InlineData(true, true, 5)]     // 途中で読めなくても、閉じられないことを先に知らせる
    public void CloseFailure_Returns5_AndLeavesTheFileOpen(bool failClose, bool failRead, int expect)
    {
        var r = new Rig(1, 5);
        r.File = Bsave(0, 0x3FF, Pattern(0x400, 3));
        r.FailClose = failClose;
        if (failRead) r.FailReadAt = 2;
        Assert.Equal(expect, r.Run(0, 0));
        Assert.Equal(failClose, r.IsOpen);
        Assert.Equal("close 0", r.Calls[^1]);
    }

    [SkippableTheory]
    [InlineData(0, 5, 0)]     // MSX1
    [InlineData(1, 0, 0)]     // SCREEN 0
    [InlineData(1, 5, 4)]     // SCREEN 5 のページは 0〜3
    [InlineData(1, 8, 2)]     // SCREEN 8 のページは 0〜1
    [InlineData(1, 5, -1)]
    public void CannotDraw_Returns4_WithoutOpening(int ver, int scr, int p)
    {
        var r = new Rig(ver, scr);
        r.File = Bsave(0, 0x10, Pattern(0x11, 1));
        Assert.Equal(4, r.Run(0, p));
        Assert.Empty(r.Calls);
    }

    /// <summary>割り込みを止めて呼べば、どの終わり方でも止めて戻る (間の DOS が許しても)</summary>
    [SkippableTheory]
    [InlineData("ok", 0)]
    [InlineData("none", 1)]
    [InlineData("bad", 2)]
    [InlineData("read error", 3)]
    [InlineData("screen 0", 4)]
    public void KeepsTheInterruptState_WhenCalledWithInterruptsOff(string kind, int expect)
    {
        var r = new Rig(1, kind == "screen 0" ? 0 : 5);
        var data = Pattern(0x1000, 9);
        r.File = kind switch
        {
            "none" => null,
            "bad" => new byte[] { 0, 1, 2 },
            _ => Bsave(0, 0xFFF, data),
        };
        if (kind == "read error") r.FailReadAt = 2;
        Assert.Equal(expect, r.Run(0, 0, iff: false));
        if (kind == "ok") AssertOnly(r.Vram, 0, data);
    }
}

using SLANGCompiler.Compilation;
using SLANGCompiler.Runtime;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// runtime/libmsx_vdp.asm (MSX2 の VDP)。断片を AILZ80ASM で組み、<see cref="Z80Bytes"/> で動かす。VDP は
/// ポート 98H〜9BH のまね (<see cref="Vdp"/>): 99H の 2 バイトの書き込み・R#17 の間接の書き込み・パレット・状態レジスタ。
/// 99H の 2 バイトの間と R#15 ≠ 0 の間に割り込みが許されていたら落とす。関数から戻るときは R#15 = 0 で、
/// 割り込みの許しが呼ぶ前と同じ (止めて呼んだら一度も EI しない)
/// </summary>
public class MsxVdpTests
{
    private static readonly string[] Pieces =
    {
        "VDPWORK", "VDPBASE", "VDPRESTORE", "VDP_LOGOP", "VDP_WAIT", "VDP_PALETTE", "VDP_PALINIT", "VDP_DISPPAGE",
        "VDP_VSCROLL", "VDP_HSCROLL", "VDP_CLS", "VDP_PSET", "VDP_POINT", "VDP_BFILL",
        "VDPDRAW2", "VDP_LINE", "VDP_BOX", "VDP_COPY", "VDP_PUT", "VDP_CIRCLE",
    };

    private static readonly Lazy<Dictionary<string, int>> Sym = new(() => Msx2TrampolineTests.Assemble("libmsx_vdp.asm", out Bin, Source));
    private static byte[] Bin = Array.Empty<byte>();

    private static string Source() =>
        " ORG $0100\n"
        + string.Concat(Pieces.Select(n => Msx2TrampolineTests.Fragment("libmsx_vdp.asm", n)))
        + "VDPEXITHOOK:\n LD (M2EXITVDP),HL\n RET\nM2EXITVDP: DW 0\n"
        + "VDPVER: DB 0\nVDPLOP: DB 0\nVDPIFF: DB 0\nVDPR8: DB 0\nVDPCMDB: DS 15\nVDPYMAX: DW 0\nVDPARG: DS 8\n"
        + "VDPARG2: DS 12\nVDPI0: DW 0\nVDPI1: DW 0\nVDPLIM: DW 0\n"
        + "VDPLNX: DW 0\nVDPLNY: DW 0\nVDPLARG: DB 0\nVDPLX: DW 0\nVDPLY: DW 0\nVDPLE: DW 0\nVDPLN: DW 0\n"
        + "VDPBOX: DS 8\nVDPPTR: DW 0\nVDPROWS: DW 0\nVDPRB: DW 0\nVDPSTRIDE: DW 0\nVDPXSKIP: DW 0\n"
        + "VDPCPX: DW 0\nVDPCPY: DW 0\nVDPCD: DW 0\nVDPCC: DB 0\nVDPCA: DW 0\nVDPCB: DW 0\n";

    private const int SubSlot = 0x87;   // EXBRSA (FAF8H) のまね

    /// <summary>VDP のポートのまね</summary>
    private sealed class Vdp
    {
        public readonly int[] R = new int[64];
        public readonly List<(int Reg, int Value)> Writes = new();
        public readonly List<int[]> Commands = new();
        public readonly List<(int N, int B1, int B2)> Palette = new();
        public readonly List<string> Bad = new();
        public int Busy;            // 次の S#2 で CE = 1 を返す回数
        public int BusyPerCommand;  // コマンドを出すたびに Busy をこの値にする
        public int Polls;           // S#2 を読んだ数
        public int S7;
        public int PortBytes;
        public int Ppb = 1;          // HMMC の 1 バイトのドット (SCREEN 5 は 2)
        public int TrDelay;          // HMMC の次のバイトの前に、TR = 0 を返す回数
        public readonly List<int> Stream = new();   // HMMC で R#44 に送られたバイト (初めのバイトは除く)
        private int _hmmcLeft;
        private bool _trReady;
        private int? _latch;
        private int? _palFirst;
        public required Func<bool> Iff { get; init; }

        public bool LatchOpen => _latch != null;
        public int HmmcLeft => _hmmcLeft;

        public void Out(int port, int v)
        {
            PortBytes++;
            switch (port)
            {
                case 0x99:
                    if (Iff()) Bad.Add($"99H に {v:X2} を割り込みを許したまま書いた");
                    if (_latch == null) { _latch = v; return; }
                    if ((v & 0x80) == 0) Bad.Add($"VRAM の番地を決めた ({_latch:X2} {v:X2})");
                    Reg(v & 0x3F, _latch.Value);
                    _latch = null;
                    return;
                case 0x9A:
                    if (_palFirst == null) { _palFirst = v; return; }
                    Palette.Add((R[16] & 15, _palFirst.Value, v));
                    R[16] = R[16] + 1 & 15;
                    _palFirst = null;
                    return;
                case 0x9B:
                    Reg(R[17] & 0x3F, v);
                    if ((R[17] & 0x80) == 0) R[17] = R[17] & 0x80 | (R[17] + 1 & 0x3F);
                    return;
            }
            Bad.Add($"知らないポート {port:X2}");
        }

        private void Reg(int n, int v)
        {
            R[n] = v;
            Writes.Add((n, v));
            if (n == 16) _palFirst = null;
            if (n == 44 && _hmmcLeft > 0)
            {
                if (!_trReady) Bad.Add("TR を見ずに R#44 に書いた");
                _trReady = false;
                Stream.Add(v);
                _hmmcLeft--;
            }
            if (n == 46)
            {
                Commands.Add(R[32..47].ToArray());
                if (v >> 4 == 0xF)
                {
                    var nx = R[40] | R[41] << 8;
                    var ny = R[42] | R[43] << 8;
                    _hmmcLeft = nx / Ppb * ny - 1;
                    _trReady = false;
                }
                else if (v >> 4 != 0) Busy = BusyPerCommand;
            }
        }

        public int In(int port)
        {
            if (port != 0x99) { Bad.Add($"知らないポート {port:X2} を読んだ"); return 0; }
            if (_latch != null) Bad.Add("99H の 2 バイトの間に読んだ");
            var s = R[15] & 15;
            if (s != 0 && Iff()) Bad.Add($"R#15 = {s} のまま割り込みを許した");
            switch (s)
            {
                case 2:
                    Polls++;
                    if (_hmmcLeft > 0)
                    {
                        if (TrDelay > 0) { TrDelay--; return 0x01; }
                        _trReady = true;
                        return 0x81;
                    }
                    if (Busy > 0) { Busy--; return 0x01; }
                    return 0x00;
                case 7:
                    return S7;
            }
            return 0;
        }
    }

    private sealed class Rig
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly Vdp V;
        public readonly Z80Bytes Cpu;
        public readonly Dictionary<string, int> S = Sym.Value;
        public readonly List<(int Ix, int Iy)> Calslt = new();
        public int Rdslt;   // RDSLT を呼んだ数
        public int Misses;  // LD A,I の P/V を 0 にする回数

        public Rig(int ver, int scr, bool init = true, int rg8sav = 0x08)
        {
            Bin.CopyTo(Mem, 0x0100);
            Mem[0xFCAF] = (byte)scr;
            Mem[0xFFE7] = (byte)rg8sav;     // RG8SAV (R#8 の控え)
            Mem[0xFCC1] = 0x80;
            Mem[0xFAF8] = SubSlot;
            Z80Bytes? cpu = null;
            V = new Vdp { Iff = () => cpu!.Iff };
            cpu = new Z80Bytes
            {
                Read = a => Mem[a & 0xFFFF],
                Write = (a, v) => Mem[a & 0xFFFF] = (byte)v,
                In = V.In,
                Out = V.Out,
                LdAiMisses = () => Misses-- > 0,
                OnCall = (to, c) =>
                {
                    switch (to)
                    {
                        case 0x000C:            // RDSLT (割り込みを止めて戻る)
                            Assert.Equal(0x80, c.A);
                            Assert.Equal(0x002D, c.HL);
                            Rdslt++;
                            c.A = ver;
                            c.Iff = false;
                            return true;
                        case 0x001C:            // CALSLT
                            Calslt.Add((c.IX, c.IY));
                            c.Iff = false;
                            return true;
                    }
                    return false;
                },
                SP = 0xF000,
            };
            Cpu = cpu;
            if (!init) return;
            Cpu.Iff = true;
            Assert.Null(Cpu.Call(S["VDPWORK"]));
            Reset();
        }

        public void Reset()
        {
            V.Writes.Clear(); V.Commands.Clear(); V.Palette.Clear(); V.Polls = 0; V.PortBytes = 0; Calslt.Clear();
        }

        public int Byte(string name) => Mem[S[name]];
        public int Word(string name) => Mem[S[name]] | Mem[S[name] + 1] << 8;

        /// <summary>
        /// 関数を呼ぶ。引数 3 つまでは HL・DE・BC、4 つからは全部を順に積む (呼ぶ側が後で外す)。
        /// 割り込みの許し・R#15・99H の 2 バイトの約束を確かめて、HL を返す
        /// </summary>
        public int Run(string name, bool iff, params int[] args)
        {
            var sp0 = Cpu.SP;
            if (args.Length > 3)
                foreach (var a in args) Cpu.Push(a & 0xFFFF);
            else
            {
                if (args.Length > 0) Cpu.HL = args[0] & 0xFFFF;
                if (args.Length > 1) Cpu.DE = args[1] & 0xFFFF;
                if (args.Length > 2) Cpu.BC = args[2] & 0xFFFF;
            }
            Cpu.Iff = iff;
            var ei0 = Cpu.EiCount;
            Assert.Null(Cpu.Call(S[name]));
            Cpu.SP = sp0;
            Assert.Empty(V.Bad);
            Assert.Equal(iff, Cpu.Iff);
            if (!iff) Assert.Equal(ei0, Cpu.EiCount);
            Assert.Equal(0, V.R[15]);
            Assert.False(V.LatchOpen);
            return Cpu.HL;
        }
    }

    // --- 始まり ---

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void Init_ReadsVersion_AndHooksRestore(int ver)
    {
        var r = new Rig(ver, 0);
        Assert.Equal(0x80 | ver, r.Byte("VDPVER"));
        Assert.Equal(1, r.Rdslt);
        Assert.Equal(0, r.Byte("VDPLOP"));
        Assert.Equal(r.S["VDPRESTORE"], r.Word("M2EXITVDP"));
        Assert.Equal(0, r.V.PortBytes);
    }

    /// <summary>始まりの処理で、RG8SAV (R#8 の控え) を覚える (終わるときに戻すため)</summary>
    [SkippableFact]
    public void Init_RemembersRg8sav()
    {
        var r = new Rig(1, 0, rg8sav: 0x5A);
        Assert.Equal(0x5A, r.Byte("VDPR8"));
    }

    // --- #MODULE の中だけで使うとき (始まりの処理が走らない) ---

    /// <summary>始まりの処理が走らなくても、初めに使うときに版を読む。戻しはつながない。割り込みの許しも保つ</summary>
    [SkippableTheory]
    [InlineData(1, true, 0)]
    [InlineData(1, false, 0)]
    [InlineData(3, true, 1)]
    public void WithoutInit_ReadsVersionOnFirstUse_AndDoesNotHookRestore(int ver, bool iff, int misses)
    {
        var r = new Rig(ver, 5, init: false);
        r.Misses = misses;
        r.Run("VDP_PSET", iff, 1, 2, 3);
        Assert.Equal(1, r.Rdslt);
        Assert.Equal(0x80 | ver, r.Byte("VDPVER"));
        Assert.Single(r.V.Commands);
        r.Run("VDP_VSCROLL", iff, 8);
        Assert.Equal(1, r.Rdslt);                    // 2 回目からは読まない
        Assert.Contains((23, 8), r.V.Writes);
        Assert.Equal(0, r.Word("M2EXITVDP"));
    }

    [SkippableFact]
    public void WithoutInit_Msx1_ReadsOnce_AndDoesNothing()
    {
        var r = new Rig(0, 5, init: false);
        r.Run("VDP_PSET", true, 1, 2, 3);
        r.Run("VDP_VSCROLL", true, 1);
        Assert.Equal(0, r.Run("VDP_POINT", true, 1, 2));
        Assert.Equal(1, r.Rdslt);
        Assert.Equal(0x80, r.Byte("VDPVER"));
        Assert.Equal(0, r.V.PortBytes);
    }

    /// <summary>
    /// 本体が VDP の関数を呼ばず、#MODULE だけが呼ぶプログラム: 始まりの処理 (版を読んで戻しをつなぐ) は本体に無く、
    /// モジュールの写しは初めに使うときに版を読む。VDPVER などの WORK は本体の WORK にある (モジュールと同じ物を見る)
    /// </summary>
    [Fact]
    public void ModuleOnly_MainHasNoVdpInit_AndModuleReadsVersionLazily()
    {
        var repo = TestTools.RepoRoot();
        var dir = Path.Combine(Path.GetTempPath(), "slang_vdpmod_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var path = Path.Combine(dir, "VMOD.SL");
            File.WriteAllText(path, "MAIN()\n{\n    MSX_SCREEN(5);\n    DRAW();\n}\n\n#MODULE $8000\n\nDRAW()\n{\n    VDP_PSET(1, 2, 3);\n}\n\n#END\n");
            var paths = new PathResolver(new List<string>(), new List<string> { repo });
            using var log = new StringWriter();
            var env = SlangCompilation.ResolveEnvironment("msx2", paths, log);
            Assert.True(env != null, log.ToString());
            var res = SlangCompilation.CompileFile(path, env.Value.Config, paths, new DiagnosticBag(), log);
            Assert.True(res.Ok, log.ToString());

            var main = res.MainAsm!;
            Assert.DoesNotContain("VDPRESTORE", main);
            Assert.DoesNotContain("VDPGETVER", main);
            Assert.Matches(@"(?m)^VDPVER EQU \(__WORK__ \+ \d+\)", main);
            var mod = Assert.Single(res.Overlays).Asm;
            Assert.Contains("VDPGETVER:", mod);
            Assert.Contains("CALL VDPGETVER", mod);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // --- 何もしない時 ---

    private static readonly (string Name, int[] Args)[] Drawing =
    {
        ("VDP_CLS", new[] { 0, 1 }),
        ("VDP_PSET", new[] { 1, 2, 3 }),
        ("VDP_BFILL", new[] { 1, 2, 30, 40, 5 }),
        ("VDP_DISPPAGE", new[] { 1 }),
    };

    [SkippableFact]
    public void Msx1_DoesNothing()
    {
        var r = new Rig(0, 5);
        foreach (var (name, args) in Drawing) r.Run(name, true, args);
        Assert.Equal(0, r.Run("VDP_POINT", true, 1, 2));
        r.Run("VDP_PALETTE", true, 1, 2, 3, 4);
        r.Run("VDP_PALINIT", true);
        r.Run("VDP_VSCROLL", true, 5);
        r.Run("VDP_HSCROLL", true, 5);
        r.Run("VDP_WAIT", true);
        r.Cpu.A = 0; r.Run("VDPRESTORE", true);
        r.Cpu.A = 1; r.Run("VDPRESTORE", true);
        Assert.Equal(0, r.V.PortBytes);
        Assert.Empty(r.Calslt);
    }

    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(4)]
    [InlineData(6)]
    [InlineData(7)]
    public void NotScreen5Or8_DrawingDoesNothing_ButPaletteAndScrollWork(int scr)
    {
        var r = new Rig(2, scr);
        foreach (var (name, args) in Drawing) r.Run(name, true, args);
        Assert.Equal(0, r.Run("VDP_POINT", true, 1, 2));
        Assert.Equal(0, r.V.PortBytes);
        r.Run("VDP_VSCROLL", true, 5);
        r.Run("VDP_PALETTE", true, 1, 2, 3, 4);
        Assert.Contains((23, 5), r.V.Writes);
        Assert.Single(r.V.Palette);
    }

    // --- レジスタ ---

    [SkippableFact]
    public void Vscroll_WritesR23_AndBiosCopy()
    {
        var r = new Rig(1, 0);
        r.Run("VDP_VSCROLL", true, 0x1234);
        Assert.Equal(new[] { (23, 0x34) }, r.V.Writes);
        Assert.Equal(0x34, r.Mem[0xFFF6]);
    }

    [SkippableTheory]
    [InlineData(1, 13, -1, -1)]     // MSX2 は何もしない
    [InlineData(2, 0, 0, 0)]
    [InlineData(2, 1, 1, 7)]
    [InlineData(2, 8, 1, 0)]
    [InlineData(3, 13, 2, 3)]
    [InlineData(2, 100, 13, 4)]
    [InlineData(2, 255, 32, 1)]
    [InlineData(2, 0x1FF, 32, 1)]   // 下の 8 ビット
    public void Hscroll(int ver, int x, int r26, int r27)
    {
        var r = new Rig(ver, 0);
        r.Run("VDP_HSCROLL", true, x);
        if (r26 < 0) { Assert.Equal(0, r.V.PortBytes); return; }
        Assert.Equal(new[] { (26, r26), (27, r27) }, r.V.Writes);
        Assert.Equal(r26, r.Mem[0xFFFB]);
        Assert.Equal(r27, r.Mem[0xFFFC]);
        Assert.Equal(8 * r26 - r27, x & 0xFF);   // 左へ x ドット
    }

    [SkippableTheory]
    [InlineData(15, 7, 1, 2, 15, 0x72, 0x01)]
    [InlineData(17, 9, 10, 11, 1, 0x13, 0x02)]   // 下のビットだけ
    public void Palette(int n, int red, int green, int blue, int pn, int b1, int b2)
    {
        var r = new Rig(1, 0);
        r.Run("VDP_PALETTE", true, n, red, green, blue);
        Assert.Equal(new[] { (16, pn) }, r.V.Writes);
        Assert.Equal(new[] { (pn, b1, b2) }, r.V.Palette);
    }

    [SkippableFact]
    public void PalInit_CallsSubRomIniplt()
    {
        var r = new Rig(1, 5);
        r.Run("VDP_PALINIT", true);
        r.Run("VDP_PALINIT", false);
        Assert.Equal(new[] { (0x0141, SubSlot << 8), (0x0141, SubSlot << 8) }, r.Calslt.Select(c => (c.Ix, c.Iy & 0xFF00)));
    }

    [SkippableTheory]
    [InlineData(5, 0, 0x1F)]
    [InlineData(5, 1, 0x3F)]
    [InlineData(5, 3, 0x7F)]
    [InlineData(5, 4, -1)]
    [InlineData(5, -1, -1)]
    [InlineData(8, 1, 0x3F)]
    [InlineData(8, 2, -1)]
    public void DispPage(int scr, int p, int r2)
    {
        var r = new Rig(1, scr);
        r.Mem[0xF3E1] = 0x55;
        r.Run("VDP_DISPPAGE", true, p);
        if (r2 < 0) { Assert.Equal(0, r.V.PortBytes); Assert.Equal(0x55, r.Mem[0xF3E1]); return; }
        Assert.Equal(new[] { (2, r2) }, r.V.Writes);
        Assert.Equal(r2, r.Mem[0xF3E1]);
    }

    [SkippableFact]
    public void LogOp_UsesLow4Bits()
    {
        var r = new Rig(1, 5);
        r.Run("VDP_LOGOP", true, 0x1B);
        Assert.Equal(0x0B, r.Byte("VDPLOP"));
    }

    // --- コマンド ---

    /// <summary>R#32〜R#46 の 15 バイトのうち、名前の物 (SX・SY・DX・DY・NX・NY は 2 バイト)</summary>
    private static Dictionary<string, int> Fields(int[] c) => new()
    {
        ["SX"] = c[0] | c[1] << 8, ["SY"] = c[2] | c[3] << 8, ["DX"] = c[4] | c[5] << 8, ["DY"] = c[6] | c[7] << 8,
        ["NX"] = c[8] | c[9] << 8, ["NY"] = c[10] | c[11] << 8, ["CLR"] = c[12], ["ARG"] = c[13], ["CMD"] = c[14],
    };

    private static void AssertCmd(int[] cmd, params (string Field, int Value)[] expect)
    {
        var f = Fields(cmd);
        foreach (var (k, v) in expect) Assert.True(f[k] == v, $"{k} が {f[k]} (期待 {v})");
    }

    [SkippableTheory]
    [InlineData(5, 1, 9, 0x99)]
    [InlineData(5, 3, 0x1F, 0xFF)]
    [InlineData(8, 1, 200, 200)]
    [InlineData(5, 4, 1, -1)]
    [InlineData(8, 2, 1, -1)]
    [InlineData(5, -1, 1, -1)]
    public void Cls(int scr, int p, int c, int clr)
    {
        var r = new Rig(1, scr);
        r.Run("VDP_CLS", true, p, c);
        if (clr < 0) { Assert.Equal(0, r.V.PortBytes); return; }
        var cmd = Assert.Single(r.V.Commands);
        AssertCmd(cmd, ("DX", 0), ("DY", p * 256), ("NX", 256), ("NY", 212), ("CLR", clr), ("ARG", 0), ("CMD", 0xC0));
        var w = r.V.Writes.Where(x => x.Reg != 15).ToList();   // (R#15 は待ちの読み取り)
        Assert.Equal((17, 32), w[0]);                            // R#17 = 32 (番号が進む) の後に R#32〜R#46
        Assert.Equal(Enumerable.Range(32, 15), w.Skip(1).Select(x => x.Reg));
    }

    [SkippableTheory]
    [InlineData(5, 10, 20, 0x1F, 0, true, 0x0F)]
    [InlineData(5, 255, 1023, 3, 3, true, 3)]
    [InlineData(8, 0, 511, 0xC8, 8, true, 0xC8)]
    [InlineData(5, 256, 0, 1, 0, false, 0)]
    [InlineData(5, -1, 0, 1, 0, false, 0)]
    [InlineData(5, 0, 1024, 1, 0, false, 0)]
    [InlineData(5, 0, -1, 1, 0, false, 0)]
    [InlineData(8, 0, 512, 1, 0, false, 0)]
    public void Pset(int scr, int x, int y, int c, int lop, bool draws, int clr)
    {
        var r = new Rig(1, scr);
        r.Run("VDP_LOGOP", true, lop);
        r.Run("VDP_PSET", true, x, y, c);
        if (!draws) { Assert.Equal(0, r.V.PortBytes); return; }
        var cmd = Assert.Single(r.V.Commands);
        AssertCmd(cmd, ("DX", x), ("DY", y), ("CLR", clr), ("ARG", 0), ("CMD", 0x50 | lop));
    }

    [SkippableTheory]
    [InlineData(5, 0xAB, 0x0B)]
    [InlineData(8, 0xAB, 0xAB)]
    public void Point_WaitsAndReadsS7(int scr, int s7, int expect)
    {
        var r = new Rig(1, scr);
        r.V.S7 = s7;
        r.V.BusyPerCommand = 3;
        Assert.Equal(expect, r.Run("VDP_POINT", true, 7, 300));
        var cmd = Assert.Single(r.V.Commands);
        AssertCmd(cmd, ("SX", 7), ("SY", 300), ("CMD", 0x40));
        Assert.Equal(1 + 4, r.V.Polls);   // 出す前に 1 回、出した後に 3 回 CE = 1 と 1 回 0
    }

    [SkippableTheory]
    [InlineData(5, 256, 0)]
    [InlineData(5, 0, 1024)]
    [InlineData(8, 0, 512)]
    [InlineData(5, -1, 5)]
    public void Point_OutOfRange_IsZero(int scr, int x, int y)
    {
        var r = new Rig(1, scr);
        r.V.S7 = 9;
        Assert.Equal(0, r.Run("VDP_POINT", true, x, y));
        Assert.Equal(0, r.V.PortBytes);
    }

    // --- 塗った四角と切り詰め ---

    [SkippableTheory]
    [InlineData(5, 10, 10, 60, 40, 10, 10, 51, 31)]
    [InlineData(5, 60, 40, 10, 10, 10, 10, 51, 31)]            // どちらの順でも
    [InlineData(5, 7, 9, 7, 9, 7, 9, 1, 1)]                     // 1 点
    [InlineData(5, -20, 100, 30, 300, 0, 100, 31, 201)]         // 左にはみ出す (ページをまたぐ)
    [InlineData(5, 200, -5, 300, 5, 200, 0, 56, 6)]             // 右と上
    [InlineData(5, 0, 1000, 0, 2000, 0, 1000, 1, 24)]           // 下 (SCREEN 5 は 1023 まで)
    [InlineData(8, 0, 500, 10, 600, 0, 500, 11, 12)]            // 下 (SCREEN 8 は 511 まで)
    [InlineData(5, -32768, -32768, 32767, 32767, 0, 0, 256, 1024)]
    [InlineData(5, 255, 1023, 255, 1023, 255, 1023, 1, 1)]
    [InlineData(5, -5, -5, -1, 10, -1, 0, 0, 0)]                // 全部が左の外
    [InlineData(5, 256, 0, 300, 10, -1, 0, 0, 0)]               // 全部が右の外
    [InlineData(5, 0, -10, 10, -1, -1, 0, 0, 0)]                // 全部が上の外
    [InlineData(5, 0, 1024, 10, 1100, -1, 0, 0, 0)]             // 全部が下の外
    [InlineData(8, 0, 512, 10, 600, -1, 0, 0, 0)]
    [InlineData(5, 300, 0, -1, 10, 0, 0, 256, 11)]              // 逆の順で両側にはみ出す
    public void Bfill_ClipsToTheScreen(int scr, int x1, int y1, int x2, int y2, int dx, int dy, int nx, int ny)
    {
        var r = new Rig(1, scr);
        r.Run("VDP_LOGOP", true, 3);
        r.Run("VDP_BFILL", true, x1, y1, x2, y2, 0x1E);
        if (dx < 0) { Assert.Equal(0, r.V.PortBytes); return; }
        var cmd = Assert.Single(r.V.Commands);
        AssertCmd(cmd, ("DX", dx), ("DY", dy), ("NX", nx), ("NY", ny), ("CLR", scr == 8 ? 0x1E : 0x0E), ("ARG", 0), ("CMD", 0x83));
    }

    // --- 線 (9-2) ---

    [SkippableTheory]
    [InlineData(10, 10, 20, 13, 10, 3, 0)]
    [InlineData(20, 13, 10, 10, 10, 3, 12)]     // 左上へ
    [InlineData(10, 10, 13, 30, 20, 3, 1)]      // y が長い
    [InlineData(10, 30, 13, 10, 20, 3, 9)]
    [InlineData(10, 10, 10, 10, 0, 0, 0)]       // 1 点
    [InlineData(5, 5, 5, 50, 45, 0, 1)]         // 縦
    [InlineData(50, 5, 5, 5, 45, 0, 4)]         // 横 (左へ)
    [InlineData(0, 0, 7, 7, 7, 7, 0)]           // 同じ長さは x が長い扱い
    [InlineData(255, 1023, 0, 0, 1023, 255, 13)]
    public void Line_InRange_UsesLineCommand(int x1, int y1, int x2, int y2, int nx, int ny, int arg)
    {
        var r = new Rig(1, 5);
        r.Run("VDP_LOGOP", true, 2);
        r.Run("VDP_LINE", true, x1, y1, x2, y2, 0x17);
        var cmd = Assert.Single(r.V.Commands);
        AssertCmd(cmd, ("DX", x1), ("DY", y1), ("NX", nx), ("NY", ny), ("CLR", 7), ("ARG", arg), ("CMD", 0x72));
    }

    /// <summary>はみ出す線は、VDP の LINE と同じ歩み方でたどり、範囲の中の点だけを PSET で描く</summary>
    [SkippableTheory]
    [InlineData(-5, 0, 5, 0)]
    [InlineData(-3, -7, 20, 9)]
    [InlineData(250, 1000, 262, 1030)]
    [InlineData(10, 20, -30, -5)]
    [InlineData(-100, -100, 400, 1200)]
    public void Line_Clipped_PlotsTheSamePointsAsTheVdp(int x1, int y1, int x2, int y2)
    {
        var r = new Rig(1, 5);
        r.Run("VDP_LINE", true, x1, y1, x2, y2, 3);
        var expect = VdpLinePoints(x1, y1, x2, y2).Where(p => p.X is >= 0 and <= 255 && p.Y is >= 0 and <= 1023).ToList();
        Assert.All(r.V.Commands, c => Assert.Equal(0x50, Fields(c)["CMD"]));
        Assert.Equal(expect, r.V.Commands.Select(c => (Fields(c)["DX"], Fields(c)["DY"])).ToList());
    }

    /// <summary>VDP の LINE の点 (openMSX で確かめた歩み方: 誤差の初めは (長い方 − 1) / 2、負になったら短い軸を進める)</summary>
    private static List<(int X, int Y)> VdpLinePoints(int x1, int y1, int x2, int y2)
    {
        int dx = x2 - x1, dy = y2 - y1, sx = dx < 0 ? -1 : 1, sy = dy < 0 ? -1 : 1;
        int ax = Math.Abs(dx), ay = Math.Abs(dy);
        var ymaj = ay > ax;
        var (nx, ny) = ymaj ? (ay, ax) : (ax, ay);
        var a = (nx - 1) >> 1;
        int x = x1, y = y1;
        var pts = new List<(int, int)>();
        for (var k = 0; k <= nx; k++)
        {
            pts.Add((x, y));
            if (ymaj) y += sy; else x += sx;
            a -= ny;
            if (a < 0) { a += nx; if (ymaj) x += sx; else y += sy; }
        }
        return pts;
    }

    [SkippableTheory]
    [InlineData(5, -10, 5, -1, 100)]         // 全部が左
    [InlineData(5, 300, 5, 400, 100)]        // 全部が右
    [InlineData(5, 5, -10, 100, -1)]         // 全部が上
    [InlineData(5, 5, 1100, 6, 1200)]        // 全部が下 (SCREEN 5)
    [InlineData(8, 5, 512, 6, 600)]          // 全部が下 (SCREEN 8)
    [InlineData(5, 5000, 0, 0, 0)]           // −4096〜4095 の外
    [InlineData(5, 0, 0, 0, -4097)]
    public void Line_NothingToDraw(int scr, int x1, int y1, int x2, int y2)
    {
        var r = new Rig(1, scr);
        r.Run("VDP_LINE", true, x1, y1, x2, y2, 3);
        Assert.Equal(0, r.V.PortBytes);
    }

    // --- 枠 (9-2) ---

    public static IEnumerable<object[]> BoxCases() => new[]
    {
        new object[] { 20, 20, 60, 50, new[] { (20, 20, 41, 1), (20, 21, 1, 29), (60, 21, 1, 29), (20, 50, 41, 1) } },
        new object[] { 60, 50, 20, 20, new[] { (20, 20, 41, 1), (20, 21, 1, 29), (60, 21, 1, 29), (20, 50, 41, 1) } },
        new object[] { 70, 20, 90, 20, new[] { (70, 20, 21, 1) } },                                   // 1 行
        new object[] { 100, 20, 100, 40, new[] { (100, 20, 1, 1), (100, 21, 1, 19), (100, 40, 1, 1) } },  // 1 列
        new object[] { 110, 20, 110, 20, new[] { (110, 20, 1, 1) } },                                 // 1 点
        new object[] { 120, 20, 140, 21, new[] { (120, 20, 21, 1), (120, 21, 21, 1) } },              // 2 行
        new object[] { -10, 60, 30, 80, new[] { (0, 60, 31, 1), (30, 61, 1, 19), (0, 80, 31, 1) } },  // 左がはみ出す
    };

    /// <summary>重ならない四角 (上・左・右・下) を LMMV で塗る。外に出た辺は描かない</summary>
    [SkippableTheory]
    [MemberData(nameof(BoxCases))]
    public void Box_FillsNonOverlappingEdges(int x1, int y1, int x2, int y2, (int Dx, int Dy, int Nx, int Ny)[] rects)
    {
        var r = new Rig(1, 5);
        r.Run("VDP_LOGOP", true, 3);
        r.Run("VDP_BOX", true, x1, y1, x2, y2, 15);
        Assert.All(r.V.Commands, c => { Assert.Equal(0x83, Fields(c)["CMD"]); Assert.Equal(15, Fields(c)["CLR"]); });
        Assert.Equal(rects, r.V.Commands.Select(c => { var f = Fields(c); return (f["DX"], f["DY"], f["NX"], f["NY"]); }));
    }

    // --- 写す (9-2) ---

    [SkippableTheory]
    [InlineData(5, 0, 256, 64, 48, 10, 100, 63, 256, 73, 100, 64, 48, 4)]       // 先が右: 右の端から (重ならなくても)
    [InlineData(5, 10, 100, 40, 30, 13, 102, 49, 129, 52, 131, 40, 30, 12)]      // 先が右下: 右下の端から
    [InlineData(5, 60, 120, 40, 30, 55, 115, 60, 120, 55, 115, 40, 30, 0)]       // 先が左上
    [InlineData(5, -20, -10, 60, 40, 230, 190, 5, 29, 255, 229, 6, 30, 12)]      // 元と先がはみ出す
    [InlineData(5, 200, 300, 80, 20, -30, 5, 230, 300, 0, 5, 26, 20, 0)]         // 先が左にはみ出す
    [InlineData(8, 0, 500, 10, 20, 0, 0, 0, 500, 0, 0, 10, 12, 0)]               // 元が下にはみ出す (SCREEN 8 は 511 まで)
    public void Copy_ClipsAndPicksTheDirection(int scr, int sx, int sy, int w, int h, int dx, int dy,
                                               int esx, int esy, int edx, int edy, int enx, int eny, int arg)
    {
        var r = new Rig(1, scr);
        r.Run("VDP_LOGOP", true, 8);
        r.Run("VDP_COPY", true, sx, sy, w, h, dx, dy);
        var cmd = Assert.Single(r.V.Commands);
        AssertCmd(cmd, ("SX", esx), ("SY", esy), ("DX", edx), ("DY", edy), ("NX", enx), ("NY", eny), ("ARG", arg), ("CMD", 0x98));
    }

    [SkippableTheory]
    [InlineData(0, 0, 0, 10, 5, 5)]          // w = 0
    [InlineData(0, 0, 10, -1, 5, 5)]         // h < 0
    [InlineData(300, 0, 10, 10, 5, 5)]       // 元が右の外
    [InlineData(0, 0, 50, 10, -100, 5)]      // 先が全部左
    [InlineData(0, 1020, 10, 10, 0, 0)]      // 元の行が 1023 までの 4 行だけ……
    public void Copy_NothingOrPartial(int sx, int sy, int w, int h, int dx, int dy)
    {
        var r = new Rig(1, 5);
        r.Run("VDP_COPY", true, sx, sy, w, h, dx, dy);
        if (sy == 1020)
        {
            AssertCmd(Assert.Single(r.V.Commands), ("SY", 1020), ("NY", 4));
            return;
        }
        Assert.Equal(0, r.V.PortBytes);
    }

    // --- 送る (9-2) ---

    private static byte[] Image(int n) => Enumerable.Range(0, n).Select(i => (byte)(i * 37 + 11)).ToArray();

    /// <summary>
    /// HMMC: 初めのバイトはコマンドの前に R#44 へ、残りは TR = 1 を見てから R#44 へ (R#17 = 44、番号を進めない)。
    /// 左・上にはみ出した列・行のバイトは飛ばす。SCREEN 5 は x・w を偶数に切り捨てる
    /// </summary>
    [SkippableTheory]
    [InlineData(5, 100, 150, 16, 8, 100, 150, 16, 8, 0, 0)]
    [InlineData(5, -3, 180, 16, 8, 0, 180, 12, 8, 2, 0)]      // x = −3 → −4、4 ドット (2 バイト) 飛ばす
    [InlineData(5, 31, 160, 15, 8, 30, 160, 14, 8, 0, 0)]     // x・w を偶数に (1 行 7 バイト)
    [InlineData(5, 250, 1020, 16, 8, 250, 1020, 6, 4, 0, 0)]  // 右と下がはみ出す
    [InlineData(5, 30, -4, 16, 8, 30, 0, 16, 4, 0, 4)]        // 上に 4 行はみ出す
    [InlineData(8, -3, 505, 8, 8, 0, 505, 5, 7, 3, 0)]
    public void Put_StreamsTheVisibleBytes(int scr, int x, int y, int w, int h, int dx, int dy, int nx, int ny, int skipBytes, int skipRows)
    {
        var r = new Rig(1, scr);
        r.V.Ppb = scr == 5 ? 2 : 1;
        r.V.TrDelay = 3;
        var img = Image(64);
        const int src = 0x2000;
        img.CopyTo(r.Mem, src);
        r.Run("VDP_PUT", true, x, y, w, h, src);
        var cmd = Assert.Single(r.V.Commands);
        AssertCmd(cmd, ("DX", dx), ("DY", dy), ("NX", nx), ("NY", ny), ("ARG", 0), ("CMD", 0xF0));
        var ppb = scr == 5 ? 2 : 1;
        var stride = (scr == 5 ? w & ~1 : w) / ppb;
        var rowBytes = nx / ppb;
        var expect = new List<int>();
        for (var j = 0; j < ny; j++)
            for (var i = 0; i < rowBytes; i++)
                expect.Add(img[(j + skipRows) * stride + skipBytes + i]);
        Assert.Equal(expect[0], Fields(cmd)["CLR"]);
        Assert.Equal(expect.Skip(1), r.V.Stream);
        Assert.Equal(0, r.V.HmmcLeft);
        Assert.Contains((17, 44 | 0x80), r.V.Writes);
    }

    [SkippableTheory]
    [InlineData(5, 300, 0, 8, 8)]
    [InlineData(5, 0, 0, 1, 8)]      // SCREEN 5 で w = 1 → 0
    [InlineData(5, 0, -8, 8, 8)]
    [InlineData(8, 0, 512, 8, 8)]
    public void Put_NothingToSend(int scr, int x, int y, int w, int h)
    {
        var r = new Rig(1, scr);
        r.Run("VDP_PUT", true, x, y, w, h, 0x2000);
        Assert.Equal(0, r.V.PortBytes);
    }

    /// <summary>
    /// TR がいつもすぐ 1 でも、送る間に割り込みを通す (長い絵を送る間に、BIOS の割り込み・PSG が止まらない)。
    /// はみ出す線を 1 点ずつ描く間も同じ
    /// </summary>
    [SkippableFact]
    public void LongTransfers_OpenInterruptWindows()
    {
        var r = new Rig(1, 8);
        r.Run("VDP_PUT", true, 0, 0, 64, 64, 0x2000);       // 4096 バイト、TR はいつもすぐ 1
        Assert.Equal(4095, r.V.Stream.Count);
        var ei0 = r.Cpu.EiCount;
        r.Run("VDP_PUT", true, 0, 0, 64, 64, 0x2000);
        Assert.True(r.Cpu.EiCount - ei0 >= 4095, $"送る間に割り込みを通したのは {r.Cpu.EiCount - ei0} 回");
        ei0 = r.Cpu.EiCount;
        r.Run("VDP_LINE", true, -100, 0, 255, 100, 1);    // はみ出す線 (256 点)
        Assert.True(r.Cpu.EiCount - ei0 >= 256, $"線を描く間に割り込みを通したのは {r.Cpu.EiCount - ei0} 回");
        ei0 = r.Cpu.EiCount;
        r.Run("VDP_PUT", false, 0, 0, 64, 64, 0x2000);      // 止めて呼べば通さない
        Assert.Equal(ei0, r.Cpu.EiCount);
    }

    /// <summary>
    /// 割り込みを止めたまま続けて動かす命令の数に上限がある (画面の外の点が長く続く線・長い PUT・多くの点の線)。
    /// 上限は、1 点・1 バイト・1 コマンドの間の命令の数 (数十) に余裕を見た値
    /// </summary>
    [SkippableTheory]
    [InlineData("VDP_LINE", new[] { -4096, 0, 0, 0, 1 })]          // 4096 点が画面の外
    [InlineData("VDP_LINE", new[] { -4096, -4000, 4095, 4000, 1 })]
    [InlineData("VDP_LINE", new[] { 0, 0, 255, 511, 1 })]           // LINE コマンド (SCREEN 8 の範囲の中)
    [InlineData("VDP_PUT", new[] { 0, 0, 64, 64, 0x2000 })]
    [InlineData("VDP_BOX", new[] { -10, -10, 300, 1100, 1 })]
    [InlineData("VDP_COPY", new[] { -20, -10, 60, 40, 230, 190 })]
    public void InterruptsAreNeverOffForLong(string name, int[] args)
    {
        var r = new Rig(1, 8);
        r.V.BusyPerCommand = 3;
        r.Cpu.LongestDi = 0;
        r.Run(name, true, args);
        Assert.True(r.Cpu.LongestDi < 400, $"{name}: 割り込みを止めたまま {r.Cpu.LongestDi} 命令");
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Put_KeepsTheInterruptState(bool iff)
    {
        var r = new Rig(1, 5);
        r.V.Ppb = 2;
        r.V.TrDelay = 2;
        r.Run("VDP_PUT", iff, 0, 0, 8, 2, 0x2000);
        Assert.Equal(7, r.V.Stream.Count);
    }

    // --- 円 ---

    /// <summary>中点の円 (縦横の比 1) の点。同じ点は 1 つにまとめる</summary>
    private static HashSet<(int X, int Y)> CirclePoints(int cx, int cy, int r)
    {
        var pts = new HashSet<(int, int)>();
        if (r == 0) { pts.Add((cx, cy)); return pts; }
        int px = 0, py = r, d = 1 - r;
        while (px <= py)
        {
            foreach (var (a, b) in new[] { (px, py), (-px, py), (px, -py), (-px, -py), (py, px), (-py, px), (py, -px), (-py, -px) })
                pts.Add((cx + a, cy + b));
            px++;
            if (d < 0) d += 2 * px + 1;
            else { py--; d += 2 * (px - py) + 1; }
        }
        return pts;
    }

    [SkippableTheory]
    [InlineData(5, 128, 100, 0)]
    [InlineData(5, 128, 100, 1)]
    [InlineData(5, 128, 100, 2)]
    [InlineData(5, 128, 100, 3)]
    [InlineData(5, 128, 100, 5)]
    [InlineData(5, 128, 100, 10)]
    [InlineData(5, 128, 100, 50)]
    [InlineData(5, 128, 300, 100)]       // ページ 0 と 1 にまたがる
    [InlineData(5, 0, 0, 30)]            // 左上の角 (4 分の 1 だけ見える)
    [InlineData(5, 250, 1020, 20)]       // 右下の端 (SCREEN 5 は 1023 まで)
    [InlineData(8, 100, 505, 20)]        // SCREEN 8 は 511 まで
    [InlineData(5, -100, 100, 120)]      // 中心が画面の外
    public void Circle_PlotsEachPointOnce(int scr, int x, int y, int r)
    {
        var v = new Rig(1, scr);
        v.Run("VDP_LOGOP", true, 3);
        v.Run("VDP_CIRCLE", true, x, y, r, 0x1F);
        var ymax = scr == 5 ? 1023 : 511;
        var expect = CirclePoints(x, y, r).Where(p => p.X is >= 0 and <= 255 && p.Y >= 0 && p.Y <= ymax).ToHashSet();
        var got = v.V.Commands.Select(c => (Fields(c)["DX"], Fields(c)["DY"])).ToList();
        Assert.Equal(got.Count, got.Distinct().Count());           // 同じ点を 2 回描かない
        Assert.True(expect.SetEquals(got), $"点が違う: 余り {string.Join(" ", got.Except(expect).Take(5))} 足りない {string.Join(" ", expect.Except(got).Take(5))}");
        Assert.All(v.V.Commands, c => { Assert.Equal(0x53, Fields(c)["CMD"]); Assert.Equal(scr == 5 ? 0x0F : 0x1F, Fields(c)["CLR"]); });
        if (r > 0 && x == 128 && y == 100)
            foreach (var p in new[] { (x, y + r), (x, y - r), (x + r, y), (x - r, y) }) Assert.Contains(p, got);
    }

    [SkippableTheory]
    [InlineData(10, 10, -1)]
    [InlineData(10, 10, 4096)]
    [InlineData(4096, 10, 5)]
    [InlineData(10, -4097, 5)]
    [InlineData(-50, 100, 40)]           // 全部が左の外
    [InlineData(400, 100, 100)]          // 全部が右の外
    [InlineData(100, -60, 50)]           // 全部が上の外
    [InlineData(100, 1100, 50)]          // 全部が下の外
    public void Circle_NothingToDraw(int x, int y, int r)
    {
        var v = new Rig(1, 5);
        v.Run("VDP_CIRCLE", true, x, y, r, 1);
        Assert.Equal(0, v.V.PortBytes);
    }

    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Circle_KeepsTheInterruptState_AndNeverStopsThemForLong(bool iff)
    {
        var v = new Rig(1, 5);
        v.Cpu.LongestDi = 0;
        v.Run("VDP_CIRCLE", iff, 128, 100, 90, 1);
        v.Run("VDP_CIRCLE", iff, 4095, 100, 4000, 1);     // ほとんどが外の大きい円
        if (iff) Assert.True(v.Cpu.LongestDi < 400, $"割り込みを止めたまま {v.Cpu.LongestDi} 命令");
    }

    // --- 待ちと割り込み ---

    [SkippableTheory]
    [InlineData(true, 0)]
    [InlineData(false, 0)]
    [InlineData(true, 1)]   // 1 回目の LD A,I が P/V = 0 に読めても、許されていたとする
    public void Wait_PollsUntilDone_OpeningInterruptsOnlyIfAllowed(bool iff, int misses)
    {
        var r = new Rig(1, 5);
        r.V.Busy = 3;
        r.Misses = misses;
        var ei0 = r.Cpu.EiCount;
        r.Run("VDP_WAIT", iff);
        Assert.Equal(4, r.V.Polls);
        Assert.Equal(iff ? 4 + 1 : 0, r.Cpu.EiCount - ei0);   // 読む前に毎回 (4 回)、戻るときに 1 回
    }

    [SkippableFact]
    public void Command_WaitsForThePreviousOne()
    {
        var r = new Rig(1, 5);
        r.V.BusyPerCommand = 2;
        r.Run("VDP_BFILL", true, 0, 0, 10, 10, 1);
        Assert.Equal(1, r.V.Polls);
        Assert.Equal(2, r.V.Busy);                           // 出して待たずに戻る
        r.Run("VDP_PSET", true, 1, 1, 1);
        Assert.Equal(1 + 3, r.V.Polls);
        Assert.Equal(2, r.V.Commands.Count);
    }

    /// <summary>どの関数も、割り込みを止めて呼べば止めたまま戻り、許して呼べば許して戻る (Run が確かめる)</summary>
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void EveryFunction_KeepsTheInterruptState(bool iff)
    {
        var r = new Rig(2, 5);
        r.V.BusyPerCommand = 2;
        r.Run("VDP_LOGOP", iff, 0);
        r.Run("VDP_CLS", iff, 0, 1);
        r.Run("VDP_PSET", iff, 1, 2, 3);
        r.Run("VDP_POINT", iff, 1, 2);
        r.Run("VDP_BFILL", iff, 1, 2, 3, 4, 5);
        r.Run("VDP_PALETTE", iff, 1, 2, 3, 4);
        r.Run("VDP_PALINIT", iff);
        r.Run("VDP_DISPPAGE", iff, 1);
        r.Run("VDP_VSCROLL", iff, 1);
        r.Run("VDP_HSCROLL", iff, 1);
        r.Run("VDP_WAIT", iff);
        r.Run("VDP_LINE", iff, 1, 2, 30, 40, 5);
        r.Run("VDP_LINE", iff, -1, 2, 30, 40, 5);
        r.Run("VDP_BOX", iff, 1, 2, 30, 40, 5);
        r.Run("VDP_COPY", iff, 1, 2, 30, 40, 5, 6);
    }

    // --- 終わるときの戻し ---

    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void Restore_BeforeMode_StopsCommandAndScroll(int ver)
    {
        var r = new Rig(ver, 5);
        r.Mem[0xFFF6] = r.Mem[0xFFFB] = r.Mem[0xFFFC] = 0x55;
        r.Cpu.A = 0;
        r.Run("VDPRESTORE", true);
        var expect = new List<(int, int)> { (8, 0x08), (46, 0), (23, 0) };
        if (ver >= 2) expect.AddRange(new[] { (26, 0), (27, 0) });
        Assert.Equal(expect, r.V.Writes);
        Assert.Equal(0, r.Mem[0xFFF6]);
        Assert.Equal(ver >= 2 ? 0 : 0x55, r.Mem[0xFFFB]);
        Assert.Equal(ver >= 2 ? 0 : 0x55, r.Mem[0xFFFC]);
        Assert.Empty(r.Calslt);
    }

    /// <summary>
    /// R#8 は始まりの値に戻す (SET_VDP_REG(8, …) でスプライトを消した (SPD) まま終わっても、次のプログラムに残さない)。
    /// RG8SAV も戻すので、この後の CHGMOD が RG8SAV から R#8 を作っても始まりの値になる
    /// </summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(3)]
    public void Restore_BeforeMode_PutsBackR8(int ver)
    {
        var r = new Rig(ver, 5, rg8sav: 0x08);
        r.Mem[0xFFE7] = 0x0A;               // プログラムが SPD を立てた
        r.Cpu.A = 0;
        r.Run("VDPRESTORE", true);
        Assert.Equal((8, 0x08), r.V.Writes[0]);
        Assert.Equal(0x08, r.Mem[0xFFE7]);
    }

    [SkippableFact]
    public void Restore_AfterMode_InitsPalette()
    {
        var r = new Rig(1, 0);
        r.Cpu.A = 1;
        r.Run("VDPRESTORE", true);
        Assert.Equal(0, r.V.PortBytes);
        var c = Assert.Single(r.Calslt);
        Assert.Equal(0x0141, c.Ix);
        Assert.Equal(SubSlot, c.Iy >> 8);
    }

    // --- msx2 の MSX2RESTORE から戻しを呼ぶ ---

    private static readonly Lazy<Dictionary<string, int>> BaseSym = new(() => Msx2TrampolineTests.Assemble("libmsx2_base.asm", out BaseBin, BaseSource));
    private static byte[] BaseBin = Array.Empty<byte>();

    private static string BaseSource() =>
        " ORG $0100\n"
        + Msx2TrampolineTests.Fragment("libmsx2_base.asm", "MSX2RESTORE")
        + Msx2TrampolineTests.Fragment("libmsx2_base.asm", "VDPEXITHOOK")
        + "HTIMIBK: DS 5\nSCRMODBK: DB 0\nM2EXITVDP: DW 0\n"
        + "HOOK:\n LD (HOOKA),A\n RET\nHOOKA: DB 0\n";

    [SkippableTheory]
    [InlineData(true, 5, 0)]
    [InlineData(true, 0, 0)]    // モードが同じで CHGMOD を呼ばないときも、後の戻しを呼ぶ
    [InlineData(false, 5, 0)]
    [InlineData(false, 0, 0)]
    public void Msx2Restore_CallsTheHookAroundChgmod(bool hooked, int scr, int saved)
    {
        var sym = BaseSym.Value;
        var mem = new byte[0x10000];
        BaseBin.CopyTo(mem, 0x0100);
        mem[0xFCAF] = (byte)scr;
        mem[sym["SCRMODBK"]] = (byte)saved;
        var events = new List<string>();
        var cpu = new Z80Bytes
        {
            Read = a => mem[a & 0xFFFF],
            Write = (a, v) =>
            {
                mem[a & 0xFFFF] = (byte)v;
                if (a == sym["HOOKA"]) events.Add($"hook{v}");
            },
            Out = (_, _) => { },
            OnCall = (to, c) =>
            {
                if (to != 0x001C) return false;
                events.Add($"calslt{c.IX:X4}");
                return true;
            },
            SP = 0xF000,
        };
        if (hooked)
        {
            cpu.HL = sym["HOOK"];
            Assert.Null(cpu.Call(sym["VDPEXITHOOK"]));
        }
        Assert.Null(cpu.Call(sym["MSX2RESTORE"]));
        var expect = new List<string>();
        if (hooked) expect.Add("hook0");
        if (scr != saved) expect.Add("calslt005F");
        if (hooked) expect.Add("hook1");
        Assert.Equal(expect, events);
        Assert.True(cpu.Iff);
    }
}

using System.Diagnostics;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// zxn の Layer 2 に描く関数 (libzxn_base.asm の L2_CLS・L2_PSET・L2_POINT・L2_LINE・L2_BOX・L2_BFILL・L2_DRAWBANK)。
/// 断片の ASM を小さな Z80 (<see cref="MiniZ80"/>) でまとめて動かす。Next の部分は、NextReg (ポート 243BH・253BH と
/// NEXTREG)、MMU2 (4000H〜5FFFH に 8K のページを写す)、DMA_FILL (呼ばれたら、その範囲を埋める) だけをまねる。
/// 描いた結果は、Layer 2 の並び (256x192 は行ごと、320x256・640x256 は列ごと、640x256 は偶数の x が上位 4 ビット) で
/// 同じことをする C# の写し (<see cref="Layer2"/>) と、用意したページ (30〜55) の全バイトで比べる
/// (Layer 2 の外のページ・MMU2 に写っていたページに 1 バイトでも書けば落ちる)。
/// どの呼び出しでも、次のことも見る:
/// - MMU2 のページと割り込みの状態が、呼ぶ前のとおりに戻る
/// - Layer 2 のページに書く・NEXTREG を書く・引数を写す (L2_ARGS) ときは、割り込みが止まっている
/// - 用意したページ・データの置き場・スタックの外を書かない
/// </summary>
public class ZxnLayer2DrawTests
{
    private readonly string _repo = TestTools.RepoRoot();
    private const string RuntimeFile = "libzxn_base.asm";

    private static readonly string[] Names =
    {
        "L2_BEGIN", "L2_END", "L2_ADDR", "L2_PUT", "L2_ARGS", "L2_RECT",
        "L2_CLS", "L2_PSET", "L2_POINT", "L2_BFILL", "L2_BOX", "L2_LINE", "L2_DRAWBANK",
    };

    private const int Bank = 16;      // ページ 32〜37 (256x192) か 32〜41
    private const int Mmu2Page = 50;  // 呼ぶ前の MMU2。戻り、書かれない
    private static readonly (int W, int H)[] Sizes = { (256, 192), (320, 256), (640, 256) };

    private static int Fill(int page) => (page * 3) & 0xFF;

    // ---- 写し ----

    /// <summary>用意したページと、ランタイムと同じ描き方</summary>
    private sealed class Layer2
    {
        public readonly int Mode, Bank, W, H;
        public readonly Dictionary<int, byte[]> Pages;

        public Layer2(int mode, int bank, Dictionary<int, byte[]> pages)
        {
            Mode = mode; Bank = bank; Pages = pages; // mode 3 は何も描かない (描けないときの写し)
            (W, H) = mode < 3 ? Sizes[mode] : (0, 0);
        }

        private (int Page, int Off, int Mask)? Place(int x, int y)
        {
            if (Mode == 3 || x < 0 || x >= W || y < 0 || y >= H) return null;
            if (Mode == 0) return (Bank * 2 + y / 32, (y % 32) * 256 + x, 0xFF);
            var col = Mode == 2 ? x / 2 : x;
            var mask = Mode == 1 ? 0xFF : (x % 2 == 0 ? 0xF0 : 0x0F);
            return (Bank * 2 + col / 32, (col % 32) * 256 + y, mask);
        }

        public int Colour(int c) => Mode == 2 ? (c & 15) * 0x11 : c & 0xFF;

        public void Pset(int x, int y, int c)
        {
            if (Place(x, y) is not { } at) return;
            var (page, off, mask) = at;
            var old = Pages[page][off];
            Pages[page][off] = (byte)(old ^ ((Colour(c) ^ old) & mask));
        }

        public int Point(int x, int y)
        {
            if (Place(x, y) is not { } at) return 0;
            var (page, off, mask) = at;
            var v = Pages[page][off] & mask;
            return mask == 0xF0 ? v >> 4 : v;
        }

        public void Bfill(int x1, int y1, int x2, int y2, int c)
        {
            if (x1 > x2) (x1, x2) = (x2, x1);
            if (y1 > y2) (y1, y2) = (y2, y1);
            for (var x = Math.Max(x1, 0); x <= Math.Min(x2, W - 1); x++)
                for (var y = Math.Max(y1, 0); y <= Math.Min(y2, H - 1); y++)
                    Pset(x, y, c);
        }

        public void Box(int x1, int y1, int x2, int y2, int c)
        {
            Bfill(x1, y2, x2, y2, c);
            Bfill(x1, y1, x2, y1, c);
            Bfill(x1, y1, x1, y2, c);
            Bfill(x2, y1, x2, y2, c);
        }

        public void Line(int x1, int y1, int x2, int y2, int c)
        {
            if (new[] { x1, y1, x2, y2 }.Any(v => v < -4096 || v > 4095)) return;
            foreach (var (x, y) in Bresenham(x1, y1, x2, y2)) Pset(x, y, c);
        }

        public void Cls(int c)
        {
            if (Mode == 3) return;
            for (var p = Bank * 2; p < Bank * 2 + (Mode == 0 ? 6 : 10); p++)
                Array.Fill(Pages[p], (byte)Colour(c));
        }
    }

    /// <summary>線の全体をたどる (画面の外の点も返す)</summary>
    private static IEnumerable<(int, int)> Bresenham(int x1, int y1, int x2, int y2)
    {
        int dx = Math.Abs(x2 - x1), sx = x2 >= x1 ? 1 : -1;
        int dy = -Math.Abs(y2 - y1), sy = y2 >= y1 ? 1 : -1;
        var err = dx + dy;
        while (true)
        {
            yield return (x1, y1);
            if (x1 == x2 && y1 == y2) yield break;
            var e2 = 2 * err;
            if (e2 >= dy) { err += dy; x1 += sx; }
            if (e2 <= dx) { err += dx; y1 += sy; }
        }
    }

    // ---- Next のまね ----

    private const int DataLow = 0x9000, DataHigh = 0x9400; // 断片の中のデータと WORK
    private const int StackLow = 0xDF00, StackTop = 0xE000;

    private sealed class Next
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly Dictionary<int, byte[]> Pages = new();
        public readonly int[] Reg = new int[256];
        public readonly List<string> Faults = new();
        public int DmaFills;
        public readonly MiniZ80 Cpu;
        private readonly List<string> _body;
        private int _sel;

        public Next(List<string> body, int mode, IEnumerable<int> pages, Func<bool>? ldAiMisses = null)
        {
            _body = body;
            foreach (var p in pages) Pages[p] = Enumerable.Repeat((byte)Fill(p), 0x2000).ToArray();
            Reg[0x52] = Mmu2Page;
            Reg[0x70] = mode << 4;
            Reg[0x12] = Bank;
            Cpu = new MiniZ80(Mem)
            {
                LabelBase = DataLow,
                MaxSteps = 3_000_000,
                Map = MapAddress,
                OnNextReg = (reg, a) =>
                {
                    if (Cpu!.Iff) Faults.Add($"割り込みを許したまま NEXTREG ${reg:X2} を書いた");
                    Reg[reg] = a;
                },
                OnOut = (port, a) =>
                {
                    if (port == 0x243B) _sel = a;
                    else Faults.Add($"OUT (${port:X4})");
                },
                OnIn = port =>
                {
                    if (port == 0x253B) return Reg[_sel];
                    Faults.Add($"IN (${port:X4})");
                    return 0;
                },
                OnLabel = name =>
                {
                    if (name is "l2_args" or "l2_addr" or "l2_put" or "l2_rect" && Cpu!.Iff)
                        Faults.Add($"割り込みを許したまま {name.ToUpperInvariant()} に来た");
                },
                OnCall = (name, cpu) =>
                {
                    if (name != "dma_fill") return false;
                    if (cpu.Iff) Faults.Add("割り込みを許したまま DMA_FILL を呼んだ");
                    for (var i = 0; i < cpu.BC; i++) cpu.Write(cpu.HL + i, cpu.E);
                    DmaFills++;
                    return true;
                },
                LdAiMissesIff = ldAiMisses,
            };
        }

        private (byte[], int) MapAddress(int a, bool write)
        {
            if (a >= 0x4000 && a < 0x6000)
            {
                var page = Reg[0x52];
                if (!Pages.TryGetValue(page, out var mem))
                {
                    Faults.Add($"用意していないページ {page} を {(write ? "書いた" : "読んだ")}");
                    return (new byte[0x2000], a - 0x4000);
                }
                if (write && Cpu.Iff) Faults.Add($"割り込みを許したまま ページ {page} を書いた");
                return (mem, a - 0x4000);
            }
            if (write && !(a >= DataLow && a < DataHigh) && !(a >= StackLow && a < StackTop))
                Faults.Add($"${a:X4} を書いた");
            return (Mem, a);
        }

        /// <summary>関数を呼ぶ。引数 3 つまでは HL・DE・BC、5 つはスタック (呼ぶ側が戻す)。戻り値は HL</summary>
        public int Call(string name, params int[] args)
        {
            var iff = Cpu.Iff;
            var mmu2 = Reg[0x52];
            Cpu.SP = StackTop;
            Cpu.HL = 0x1111; Cpu.DE = 0x2222; Cpu.BC = 0x3333;
            if (args.Length == 5)
            {
                foreach (var a in args) Cpu.Push(a);
                Cpu.Push(0xBEEF); // 戻り先
            }
            else
            {
                Assert.True(args.Length <= 3);
                if (args.Length > 0) Cpu.HL = args[0] & 0xFFFF;
                if (args.Length > 1) Cpu.DE = args[1] & 0xFFFF;
                if (args.Length > 2) Cpu.BC = args[2] & 0xFFFF;
            }
            var what = $"{name}({string.Join(", ", args)})";
            Assert.Null(Cpu.Run(_body, name.ToLowerInvariant()));
            Assert.True(Faults.Count == 0, $"{what}: {string.Join(" / ", Faults)}");
            Assert.True(Reg[0x52] == mmu2, $"{what}: MMU2 が {Reg[0x52]} (呼ぶ前は {mmu2})");
            Assert.True(Cpu.Iff == iff, $"{what}: 割り込みが {(Cpu.Iff ? "許されて" : "止まって")} 戻った");
            return Cpu.HL;
        }
    }

    /// <summary>はじめは割り込みを許した状態 (プログラムがふだん動いている状態)</summary>
    private Next Machine(int mode, Func<bool>? ldAiMisses = null, IEnumerable<int>? pages = null)
    {
        var nx = new Next(MiniZ80.Fragments(_repo, RuntimeFile, Names), mode, pages ?? Enumerable.Range(30, 26), ldAiMisses);
        nx.Cpu.Iff = true;
        return nx;
    }

    /// <summary>機械と写しに同じ呼び出しをして、ページを比べる</summary>
    private static void Draw(Next nx, Layer2 model, params (string Name, int[] Args)[] calls)
    {
        foreach (var (name, a) in calls)
        {
            nx.Call(name, a);
            switch (name)
            {
                case "L2_PSET": model.Pset(a[0], a[1], a[2]); break;
                case "L2_LINE": model.Line(a[0], a[1], a[2], a[3], a[4]); break;
                case "L2_BFILL": model.Bfill(a[0], a[1], a[2], a[3], a[4]); break;
                case "L2_BOX": model.Box(a[0], a[1], a[2], a[3], a[4]); break;
                case "L2_CLS": model.Cls(a[0]); break;
                default: throw new ArgumentException(name);
            }
        }
        foreach (var (page, want) in model.Pages)
        {
            var got = nx.Pages[page];
            var at = Enumerable.Range(0, want.Length).FirstOrDefault(i => got[i] != want[i], -1);
            Assert.True(at < 0, at < 0 ? "" : $"ページ {page} の {at:X4}H が {got[at]:X2}H (期待 {want[at]:X2}H)");
        }
    }

    private static Layer2 Model(int mode, int bank = Bank, IEnumerable<int>? pages = null) =>
        new(mode, bank, (pages ?? Enumerable.Range(30, 26)).ToDictionary(p => p, p => Enumerable.Repeat((byte)Fill(p), 0x2000).ToArray()));

    private static (string, int[]) C(string name, params int[] a) => (name, a);

    public static IEnumerable<object[]> Modes() => new[] { new object[] { 0 }, new object[] { 1 }, new object[] { 2 } };

    // ---- 試験 ----

    [Theory]
    [MemberData(nameof(Modes))]
    public void Pset_WritesOnlyTheDotsOnTheScreen(int mode)
    {
        var (w, h) = Sizes[mode];
        var calls = new List<(string, int[])>();
        var dots = new[] { (0, 0), (w - 1, 0), (0, h - 1), (w - 1, h - 1), (w / 2, h / 2), (31, 31), (32, 32), (63, 5), (64, 6), (1, 1) };
        for (var i = 0; i < dots.Length; i++) calls.Add(C("L2_PSET", dots[i].Item1, dots[i].Item2, 0x40 + i));
        foreach (var (x, y) in new[] { (-1, 0), (0, -1), (-32768, 5), (5, -32768), (32767, 5), (5, 32767), (w, 0), (0, h), (w, h) })
            calls.Add(C("L2_PSET", x, y, 0x99));
        Draw(Machine(mode), Model(mode), calls.ToArray());
    }

    [Fact]
    public void Pset_256x192_NeverWritesBelowTheScreen()
    {
        // y = 192〜255 は 4 つ目のバンク (ページ 38・39) に当たる。書かない
        Draw(Machine(0), Model(0), new[] { 191, 192, 200, 255, 256 }.Select(y => C("L2_PSET", 10, y, 7)).ToArray());
    }

    [Fact]
    public void Pset_640x256_WritesTheNibble()
    {
        var calls = Enumerable.Range(0, 6).Select(x => C("L2_PSET", x, 3, 0xA5 + x)).Append(C("L2_PSET", 2, 3, 0x1F));
        Draw(Machine(2), Model(2), calls.ToArray());
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void Point_ReadsTheColour(int mode)
    {
        var (w, h) = Sizes[mode];
        var nx = Machine(mode);
        var model = Model(mode);
        Draw(nx, model, C("L2_PSET", 33, 7, 0x5C), C("L2_PSET", 34, 7, 0x3B));
        foreach (var (x, y) in new[] { (0, 0), (w - 1, h - 1), (33, 7), (34, 7), (-1, 0), (w, 0), (0, h), (0, -32768) })
            Assert.Equal(model.Point(x, y), nx.Call("L2_POINT", x, y));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void Line_MatchesBresenhamOnTheScreen(int mode)
    {
        var (w, h) = Sizes[mode];
        Draw(Machine(mode), Model(mode),
            C("L2_LINE", 0, 0, w - 1, h - 1, 1), C("L2_LINE", w - 1, 0, 0, h - 1, 2),
            C("L2_LINE", 5, 30, 200, 34, 3), C("L2_LINE", 200, 40, 5, 33, 4),
            C("L2_LINE", 30, 0, 33, h - 1, 5), C("L2_LINE", 40, h - 1, 37, 0, 6),
            C("L2_LINE", 10, 10, 10, 50, 7), C("L2_LINE", 60, 20, 2, 20, 8),
            C("L2_LINE", 100, 100, 100, 100, 9), C("L2_LINE", -20, -10, w + 20, h + 30, 10),
            // 端の範囲 (-4096〜4095) の両端と、その外 (何も描かない)
            C("L2_LINE", -4096, -4096, 4095, 4095, 11), C("L2_LINE", 4095, -4096, -4096, 4095, 12),
            C("L2_LINE", -4096, 50, 4095, 52, 13), C("L2_LINE", 50, 4095, 52, -4096, 14),
            C("L2_LINE", -4097, 0, 10, 10, 15), C("L2_LINE", 0, 0, 4096, 10, 16),
            C("L2_LINE", 10, -4097, 10, 10, 17), C("L2_LINE", 0, 0, 10, 4096, 18));
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void BfillAndBox_AreClippedToTheScreen(int mode)
    {
        var (w, h) = Sizes[mode];
        Draw(Machine(mode), Model(mode),
            C("L2_BFILL", 10, 20, 50, 60, 0x21), C("L2_BFILL", 90, 80, 60, 40, 0x32),
            C("L2_BFILL", -50, -50, 3, 4, 0x43), C("L2_BFILL", w - 3, h - 4, w + 50, h + 50, 0x54),
            C("L2_BFILL", w, 0, w + 5, 5, 0x65), C("L2_BFILL", 0, h, 5, h + 5, 0x76),
            C("L2_BFILL", -32768, -32768, 32767, -1, 0x87), C("L2_BFILL", 25, 5, 38, 6, 0x98),
            C("L2_BOX", 100, 10, 150, 70, 0xA9), C("L2_BOX", 160, 70, 155, 5, 0xBA),
            C("L2_BOX", -10, -10, w + 10, h + 10, 0xCB), C("L2_BOX", 30, 30, 30, 30, 0xDC));
    }

    [Fact]
    public void Bfill_640x256_OddEdges()
    {
        Draw(Machine(2), Model(2),
            C("L2_BFILL", 1, 1, 1, 9, 0x0A), C("L2_BFILL", 3, 2, 6, 9, 0x0B),
            C("L2_BFILL", 8, 2, 11, 9, 0x0C), C("L2_BOX", 21, 0, 30, 5, 0x0D));
    }

    [Theory]
    [InlineData(0, 6)]
    [InlineData(1, 10)]
    [InlineData(2, 10)]
    public void Cls_FillsOnlyTheLayer2Pages(int mode, int pages)
    {
        var nx = Machine(mode);
        Draw(nx, Model(mode), C("L2_CLS", 0x6D));
        Assert.Equal(pages, nx.DmaFills);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryFunction_GivesBackMmu2AndTheInterruptState(bool iff)
    {
        // Call が、MMU2 と割り込みの状態が呼ぶ前のとおりか、描く間に割り込みが止まっているかを見る
        var nx = Machine(0);
        nx.Cpu.Iff = iff;
        nx.Call("L2_CLS", 1);
        nx.Call("L2_PSET", 1, 1, 2);
        nx.Call("L2_POINT", 1, 1);
        nx.Call("L2_POINT", -1, 1);
        nx.Call("L2_LINE", 0, 0, 9, 9, 3);
        nx.Call("L2_LINE", 0, 0, 9, 4096, 3);
        nx.Call("L2_BOX", 1, 1, 5, 5, 4);
        nx.Call("L2_BFILL", 2, 2, 3, 3, 5);
        nx.Call("L2_DRAWBANK", 20);
        nx.Call("L2_PSET", 1, 1, 2);
    }

    [Fact]
    public void LdAiMisread_StillGivesBackTheInterrupts()
    {
        // NMOS の Z80 は、LD A,I の間に割り込みを受けると、許していても P/V を 0 と読む。1 回目だけ読み違えても、
        // 割り込みを許したまま戻る (止めたまま戻ると、その後の割り込みを待つ所で止まる)
        var first = true;
        var nx = Machine(0, ldAiMisses: () => { var miss = first; first = false; return miss; });
        nx.Call("L2_PSET", 1, 1, 2);
    }

    [Fact]
    public void UndefinedMode_DrawsNothing()
    {
        // NextReg 70H のビット 5〜4 = %11: 何も書かず、L2_POINT は 0
        var nx = Machine(3);
        Draw(nx, Model(3),
            C("L2_CLS", 1), C("L2_PSET", 1, 1, 2), C("L2_LINE", 0, 0, 9, 9, 3),
            C("L2_BOX", 1, 1, 5, 5, 4), C("L2_BFILL", 2, 2, 3, 3, 5));
        Assert.Equal(0, nx.Call("L2_POINT", 1, 1));
        Assert.Equal(0, nx.DmaFills);
    }

    [Theory]
    [InlineData(0, 109)]
    [InlineData(1, 107)]
    [InlineData(2, 107)]
    public void DrawBank_UpToTheLastBank(int mode, int last)
    {
        var pages = Enumerable.Range(last * 2 - 2, 26).Where(p => p < 224).ToList();
        var nx = Machine(mode, pages: pages);
        var model = Model(mode, last, pages);
        nx.Call("L2_DRAWBANK", last);
        Draw(nx, model, C("L2_CLS", 0x11), C("L2_PSET", 0, 1, 0x5A), C("L2_BFILL", 3, 3, 9, 9, 0x22));

        // 上限 + 1 のバンクには何もしない
        nx.Call("L2_DRAWBANK", last + 1);
        Draw(nx, new Layer2(3, last + 1, model.Pages), C("L2_CLS", 0x33), C("L2_PSET", 0, 0, 0x44), C("L2_LINE", 0, 0, 9, 9, 0x55));
        Assert.Equal(0, nx.Call("L2_POINT", 0, 1));
    }

    [Fact]
    public void DrawBank_DrawsToAnotherBankAndBackToTheShownOne()
    {
        // バンク 20 (ページ 40〜45) に描く間、表示している 16 (32〜37) は変わらない。0 に戻すと 16 に描く
        var nx = Machine(0);
        var model = Model(0);
        var other = new Layer2(0, 20, model.Pages);
        nx.Call("L2_DRAWBANK", 20);
        nx.Call("L2_BFILL", 0, 0, 40, 40, 9); other.Bfill(0, 0, 40, 40, 9);
        nx.Call("L2_PSET", 100, 100, 10); other.Pset(100, 100, 10);
        nx.Call("L2_DRAWBANK", 0);
        Draw(nx, model, C("L2_PSET", 5, 5, 11));
    }

    // ---- 組み込まれる断片 ----

    private static string Compile(string repo, string name, string source)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"slang_l2_{Environment.ProcessId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var sl = Path.Combine(dir, name + ".SL");
            var asmPath = Path.ChangeExtension(sl, ".ASM");
            File.WriteAllText(sl, source);
            var psi = new ProcessStartInfo(TestTools.SlangcPath)
            {
                WorkingDirectory = repo,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
            };
            foreach (var a in new[] { "-E", "zxn", sl, "-o", asmPath }) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi)!;
            var so = proc.StandardOutput.ReadToEndAsync();
            var se = proc.StandardError.ReadToEndAsync();
            Assert.True(proc.WaitForExit(180_000), "slangc timed out");
            Assert.True(proc.ExitCode == 0, so.Result + "\n" + se.Result);
            return File.ReadAllText(asmPath);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static readonly string[] AllFragments =
        { "L2_BEGIN", "L2_END", "L2_ADDR", "L2_PUT", "L2_ARGS", "L2_RECT", "L2_CLS", "L2_PSET", "L2_POINT", "L2_BFILL", "L2_BOX", "L2_LINE", "L2_DRAWBANK" };

    [Fact]
    public void OnlyTheUsedFragmentsAreLinked()
    {
        var plain = Compile(_repo, "PLAIN", "MAIN() BEGIN PRINT(\"A\"); END;\n");
        Assert.DoesNotContain(AllFragments, f => plain.Contains(f + ":"));
        Assert.DoesNotContain("L2W_BANK", plain);

        var pset = Compile(_repo, "PSET", "MAIN() BEGIN L2_PSET(0, 0, 1); END;\n");
        var linked = AllFragments.Where(f => pset.Contains(f + ":")).ToArray();
        Assert.Equal(new[] { "L2_BEGIN", "L2_END", "L2_ADDR", "L2_PUT", "L2_PSET" }, linked);

        var all = Compile(_repo, "ALL", "VAR V;\nMAIN() BEGIN L2_DRAWBANK(0); L2_CLS(0); L2_PSET(0, 0, 1); V = L2_POINT(0, 0); " +
            "L2_LINE(0, 0, 9, 9, 1); L2_BOX(0, 0, 9, 9, 1); L2_BFILL(0, 0, 9, 9, 1); END;\n");
        Assert.All(AllFragments, f => Assert.Contains(f + ":", all));
    }
}

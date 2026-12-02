using System.Diagnostics;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// zxn の FREADPAGE (libzxn_file.asm)。断片の ASM を小さな Z80 (<see cref="MiniZ80"/>) で動かし、FREAD は呼ばれたら
/// ファイル (バイトの並びと読む位置) から読んだことにする (失敗・途中まで読めてから失敗・短く返る、も起こせる)。
/// Next の部分は NextReg (ポート 243BH・253BH と NEXTREG) と MMU2 (4000H〜5FFFH に 8K のページを写す) だけをまねる。
/// 置いた結果は、用意したページ (10 と 30〜55) の全バイトで期待と比べる (読んだ所の外・n の先・失敗した回の分に
/// 1 バイトでも書けば落ちる)。どの呼び出しでも、次のことも見る:
/// - 値 (置いた数)・Fc・A (失敗のときのエラーの番号)
/// - FREAD を呼ぶときは MMU2 がページ 10 で、割り込みの状態は呼んだときのまま
/// - ページに書く・NEXTREG を書くときは、割り込みが止まっている
/// - 戻ったとき、MMU2 と割り込みの状態が呼ぶ前のとおり
/// - 用意したページ・データの置き場・FRP_BUF・スタックの外を書かない
/// </summary>
public class ZxnFreadPageTests
{
    private readonly string _repo = TestTools.RepoRoot();

    private const int Handle = 5;
    private const int ErrorNo = 6;
    private const int DataLow = 0x9000, DataHigh = 0x9100;
    private const int BufLow = 0xD000, BufHigh = 0xD200; // FRP_BUF (512)
    private const int StackLow = 0xDF00, StackTop = 0xE000;
    private static readonly int[] PageList = new[] { 10 }.Concat(Enumerable.Range(30, 26)).ToArray();

    private static int Fill(int page) => (page * 3) & 0xFF;

    /// <summary>位置ごとに違う値 (256 バイトのまとまりごとにもずれる)</summary>
    private static byte[] FileData(int size) =>
        Enumerable.Range(0, size).Select(i => (byte)((i * 7 + (i >> 8) * 13 + 1) & 0xFF)).ToArray();

    private enum Read { Normal, Fail, HalfThenFail, Short }

    private sealed class Next
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly Dictionary<int, byte[]> Pages = new();
        public readonly int[] Reg = new int[256];
        public readonly List<string> Faults = new();
        public readonly MiniZ80 Cpu;
        public byte[] File = Array.Empty<byte>();
        public int Pos;
        public int Reads;
        public Func<int, Read> Plan = _ => Read.Normal; // 何回目の FREAD (1 から) をどうするか
        private readonly List<string> _body;
        private bool _iffAtCall;
        private int _sel;

        public Next(List<string> body, Func<bool>? ldAiMisses = null)
        {
            _body = body;
            foreach (var p in PageList) Pages[p] = Enumerable.Repeat((byte)Fill(p), 0x2000).ToArray();
            Reg[0x52] = 10;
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
                OnCall = (name, cpu) => name == "fread" && FRead(cpu),
                LdAiMissesIff = ldAiMisses,
            };
            Cpu.PlaceLabel("frp_buf", BufLow);
            Cpu.Iff = true;
        }

        private bool FRead(MiniZ80 cpu)
        {
            Reads++;
            if (Reg[0x52] != 10) Faults.Add($"MMU2 がページ {Reg[0x52]} のまま FREAD を呼んだ");
            if (cpu.Iff != _iffAtCall) Faults.Add("FREAD を呼ぶときに割り込みの状態が変わっていた");
            if (cpu.HL != Handle) Faults.Add($"FREAD のハンドルが {cpu.HL}");
            int addr = cpu.DE, len = cpu.BC;
            if (addr != BufLow) Faults.Add($"FREAD の読み先が ${addr:X4}");
            if (len < 1 || len > 512) Faults.Add($"FREAD の長さが {len}");
            var plan = Plan(Reads);
            var n = plan switch
            {
                Read.Fail => 0,
                Read.HalfThenFail or Read.Short => Math.Min(len / 2, File.Length - Pos),
                _ => Math.Min(len, File.Length - Pos),
            };
            for (var i = 0; i < n; i++) cpu.Write(addr + i, File[Pos + i]);
            Pos += n;
            cpu.HL = n;
            cpu.BC = n;
            cpu.DE = 0xDEAD;
            cpu.Cy = plan is Read.Fail or Read.HalfThenFail;
            cpu.A = cpu.Cy ? ErrorNo : 0;
            return true;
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
            if (write && !(a >= DataLow && a < DataHigh) && !(a >= BufLow && a < BufHigh) && !(a >= StackLow && a < StackTop))
                Faults.Add($"${a:X4} を書いた");
            return (Mem, a);
        }

        /// <summary>FREADPAGE(Handle, page, n)。値・Fc・A を返す</summary>
        public (int Value, bool Cy, int A) Call(int page, int n)
        {
            var iff = Cpu.Iff;
            _iffAtCall = iff;
            Cpu.SP = StackTop;
            Cpu.HL = Handle; Cpu.DE = page; Cpu.BC = n;
            Cpu.A = 0x55; Cpu.Cy = true;
            var what = $"FREADPAGE({Handle}, {page}, {n})";
            Assert.Null(Cpu.Run(_body, "freadpage"));
            Assert.True(Faults.Count == 0, $"{what}: {string.Join(" / ", Faults)}");
            Assert.True(Reg[0x52] == 10, $"{what}: MMU2 が {Reg[0x52]} (呼ぶ前は 10)");
            Assert.True(Cpu.Iff == iff, $"{what}: 割り込みが {(Cpu.Iff ? "許されて" : "止まって")} 戻った");
            return (Cpu.HL, Cpu.Cy, Cpu.A);
        }
    }

    private Next Machine(byte[] file, Func<bool>? ldAiMisses = null) =>
        new(MiniZ80.Fragments(_repo, "libzxn_file.asm", "FREADPAGE"), ldAiMisses) { File = file };

    /// <summary>用意したページに、ファイルの from から count バイトを page の頭から置いた期待</summary>
    private static Dictionary<int, byte[]> Expect(byte[] file, int from, int page, int count, Dictionary<int, byte[]>? start = null)
    {
        var pages = start ?? PageList.ToDictionary(p => p, p => Enumerable.Repeat((byte)Fill(p), 0x2000).ToArray());
        for (var i = 0; i < count; i++) pages[page + i / 0x2000][i % 0x2000] = file[from + i];
        return pages;
    }

    private static void Compare(Next nx, Dictionary<int, byte[]> want)
    {
        foreach (var (page, w) in want)
        {
            var got = nx.Pages[page];
            var at = Enumerable.Range(0, w.Length).FirstOrDefault(i => got[i] != w[i], -1);
            Assert.True(at < 0, at < 0 ? "" : $"ページ {page} の {at:X4}H が {got[at]:X2}H (期待 {w[at]:X2}H)");
        }
    }

    private static int Chunks(int n) => (n + 511) / 512;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(255)]
    [InlineData(256)]
    [InlineData(257)]
    [InlineData(511)]
    [InlineData(512)]
    [InlineData(513)]
    [InlineData(8191)]
    [InlineData(8192)]
    [InlineData(8193)]
    [InlineData(49152)]
    public void ReadsTheWholeFile(int size)
    {
        var file = FileData(size);
        var nx = Machine(file);
        Assert.Equal((size, false), (nx.Call(32, size).Value, nx.Cpu.Cy));
        Compare(nx, Expect(file, 0, 32, size));
        Assert.Equal(Chunks(size), nx.Reads); // n に届いたら、もう読まない
    }

    [Fact]
    public void StopsAtN_ShorterThanTheFile()
    {
        // 512 の倍数でない n: ページの残りは元のまま
        var file = FileData(20000);
        var nx = Machine(file);
        Assert.Equal((5000, false), (nx.Call(40, 5000).Value, nx.Cpu.Cy));
        Compare(nx, Expect(file, 0, 40, 5000));
        Assert.Equal(10, nx.Reads);
    }

    [Fact]
    public void StopsAtTheEndOfTheFile_LongerN()
    {
        // ファイルの終わりで短く返ったら、そこで終わる (もう読まない)
        var file = FileData(1000);
        var nx = Machine(file);
        Assert.Equal((1000, false), (nx.Call(40, 5000).Value, nx.Cpu.Cy));
        Compare(nx, Expect(file, 0, 40, 1000));
        Assert.Equal(2, nx.Reads);
    }

    [Fact]
    public void FileLengthAMultipleOf512_ReadsOnceMoreAndGetsZero()
    {
        var file = FileData(1024);
        var nx = Machine(file);
        Assert.Equal(1024, nx.Call(30, 4096).Value);
        Compare(nx, Expect(file, 0, 30, 1024));
        Assert.Equal(3, nx.Reads);
    }

    [Fact]
    public void ZeroN_ReadsNothing()
    {
        var nx = Machine(FileData(100));
        Assert.Equal((0, false), (nx.Call(30, 0).Value, nx.Cpu.Cy));
        Assert.Equal(0, nx.Reads);
        Compare(nx, Expect(nx.File, 0, 30, 0));
    }

    [Fact]
    public void N65535_SpansEightPages_ThenContinues()
    {
        var file = FileData(70000);
        var nx = Machine(file);
        Assert.Equal(65535, nx.Call(30, 65535).Value);
        Assert.Equal(128, nx.Reads);
        var want = Expect(file, 0, 30, 65535);
        Compare(nx, want);

        // 続けて呼ぶと、ファイルの続きを次のページの頭から置く
        Assert.Equal(70000 - 65535, nx.Call(40, 8192).Value);
        Compare(nx, Expect(file, 65535, 40, 70000 - 65535, want));
    }

    [Fact]
    public void FromTheMiddleOfTheFile()
    {
        // FSEEK の後: 読む位置から
        var file = FileData(3000);
        var nx = Machine(file);
        nx.Pos = 777;
        Assert.Equal(1500, nx.Call(33, 1500).Value);
        Compare(nx, Expect(file, 777, 33, 1500));
    }

    [Fact]
    public void Failure_KeepsWhatWasPlacedBefore()
    {
        // 3 回目の FREAD が失敗 (1 バイトも読まない): 値 1024、Fc = 1、A = エラーの番号
        var file = FileData(8192);
        var nx = Machine(file);
        nx.Plan = k => k == 3 ? Read.Fail : Read.Normal;
        Assert.Equal((1024, true, ErrorNo), nx.Call(30, 8192));
        Compare(nx, Expect(file, 0, 30, 1024));
        Assert.Equal(3, nx.Reads);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(2, 512)]
    public void FailureAfterAPartialRead_PlacesNothingOfThatRead(int failingRead, int placed)
    {
        // FREAD が頼まれた数の半分を置き場に書いてから失敗: その回の分はページに 1 バイトも置かない
        var file = FileData(8192);
        var nx = Machine(file);
        nx.Plan = k => k == failingRead ? Read.HalfThenFail : Read.Normal;
        Assert.Equal((placed, true, ErrorNo), nx.Call(30, 8192));
        Compare(nx, Expect(file, 0, 30, placed));
    }

    [Fact]
    public void ShortRead_EndsThere()
    {
        // 2 回目の FREAD が半分 (256) だけ返す: そこまで置いて終わる (もう読まない)
        var file = FileData(8192);
        var nx = Machine(file);
        nx.Plan = k => k == 2 ? Read.Short : Read.Normal;
        Assert.Equal((768, false), (nx.Call(30, 8192).Value, nx.Cpu.Cy));
        Compare(nx, Expect(file, 0, 30, 768));
        Assert.Equal(2, nx.Reads);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void GivesBackMmu2AndTheInterruptState(bool iff)
    {
        // Call が、MMU2 と割り込みの状態が呼ぶ前のとおりか、写す間に割り込みが止まっているかを見る
        var file = FileData(9000);
        var nx = Machine(file);
        nx.Cpu.Iff = iff;
        Assert.Equal(9000, nx.Call(30, 9000).Value);
        Compare(nx, Expect(file, 0, 30, 9000));
    }

    [Fact]
    public void LdAiMisread_StillGivesBackTheInterrupts()
    {
        // NMOS の Z80 は、LD A,I の間に割り込みを受けると、許していても P/V を 0 と読む。1 回目だけ読み違えても、
        // 割り込みを許したまま戻る
        var first = true;
        var file = FileData(600);
        var nx = Machine(file, () => { var miss = first; first = false; return miss; });
        Assert.Equal(600, nx.Call(30, 600).Value);
        Compare(nx, Expect(file, 0, 30, 600));
    }

    // ---- 組み込まれる断片 ----

    private string Compile(string name, string source)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"slang_frp_{Environment.ProcessId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var sl = Path.Combine(dir, name + ".SL");
            var asmPath = Path.ChangeExtension(sl, ".ASM");
            File.WriteAllText(sl, source);
            var psi = new ProcessStartInfo(TestTools.SlangcPath)
            {
                WorkingDirectory = _repo,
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

    [Fact]
    public void OnlyProgramsThatUseItGetItAndItsBuffer()
    {
        var plain = Compile("PLAIN", "VAR F, V;\nMAIN() BEGIN F = FOPEN(\"A.BIN\", 1); V = FREAD(F, $C000, 10); FCLOSE(F); END;\n");
        Assert.DoesNotContain("FREADPAGE:", plain);
        Assert.DoesNotContain("FRP_BUF", plain);

        var used = Compile("USED", "VAR F, V;\nMAIN() BEGIN F = FOPEN(\"A.BIN\", 1); V = FREADPAGE(F, 32, 49152); FCLOSE(F); END;\n");
        Assert.Contains("FREADPAGE:", used);
        Assert.Contains("FREAD:", used);
        Assert.Contains("FRP_BUF", used);
    }
}

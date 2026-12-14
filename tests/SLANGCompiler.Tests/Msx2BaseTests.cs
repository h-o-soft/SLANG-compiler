using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// msx2 の env の始まりと終わり (runtime/libmsx2_base.asm)。TPA の検査・ページ 3 の場所 (P3) とスタック・
/// 終わるときに戻す物 (H.TIMI・PSG の音量・キーバッファ・画面のモード・($0001))・MSX-DOS2 の中断のルーチン。断片を MiniZ80 で動かす。
/// P3 の入口と BDOS の入口は <see cref="Msx2TrampolineTests"/>
/// </summary>
public class Msx2BaseTests : IDisposable
{
    private readonly string _repo = TestTools.RepoRoot();
    private readonly string _dir;

    public Msx2BaseTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "slang_msx2base_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private const int Tpa = 0xD906;       // BDOS の入口 ((0006H))
    private const int Wboot = 0xDA03;     // 始まりの ($0001)

    private sealed class Dos
    {
        public int DosverB;                // _DOSVER が B に返す値
        public int? Defab;                 // _DEFAB に渡された番地
        public string? Message;            // STROUT (09H) で出した字
        public bool MainCalled;
        public int? SetupSp;               // M2TRSETUP を呼んだときの SP
        public byte[]? AtMain;             // MAIN を呼んだときのメモリー
        public readonly List<string> Calls = new();
        /// <summary>中断のルーチンを登録したとき (_DEFAB) に読む WORK の番地と、その時の値</summary>
        public int? HookAddr;
        public int? HookAtDefab;
    }

    private List<string> SlangInit() => MiniZ80.Routine(_repo, "libmsx2_base.asm", "SLANGINIT")
        .Where(l => l != "<<callinitializer>>").ToList();

    /// <summary>
    /// __WORK__〜__WORKEND__ を workEnd の下に置き、(0006H) を tpa にする。SLANGINIT は SP を P3 ((0006H) - 256) にするので、
    /// MiniZ80 の SP の釣り合いの検査のため、初めの SP も P3 にしておく (字を出して止まるときは、SP を変えずに JP 0 する)
    /// </summary>
    private (MiniZ80 Cpu, byte[] Mem, Dos Dos) Machine(int workEnd, int dosverB = 2, int tpa = Tpa)
    {
        var mem = new byte[0x10000];
        var dos = new Dos { DosverB = dosverB };
        MiniZ80? self = null;
        var cpu = new MiniZ80(mem)
        {
            SP = (tpa - 256) & 0xFFFF,
            LabelBase = 0xE000,
            OnCall = (target, c) =>
            {
                if (target == "m2trsetup")
                {
                    dos.SetupSp = c.SP;
                    return true;
                }
                if (target == "main")
                {
                    dos.MainCalled = true;
                    dos.AtMain = (byte[])mem.Clone();
                    return true;
                }
                if (target != "$0005") return false;
                dos.Calls.Add($"{c.C:X2}");
                switch (c.C)
                {
                    case 0x09:
                    {
                        var sb = new StringBuilder();
                        for (var a = c.DE; mem[a] != '$'; a++) sb.Append((char)mem[a]);
                        dos.Message = sb.ToString();
                        return true;
                    }
                    case 0x6F: c.B = dos.DosverB; c.A = 0; return true;
                    case 0x63:
                        dos.Defab = c.DE;
                        if (dos.HookAddr is int h) dos.HookAtDefab = mem[h] | mem[h + 1] << 8;
                        c.A = 0;
                        return true;
                }
                return false;
            },
        };
        self = cpu;
        PlaceWork(cpu);
        cpu.PlaceLabel("__work__", workEnd - 0x40);
        cpu.PlaceLabel("__workend__", workEnd);
        mem[0x0001] = Wboot & 0xFF; mem[0x0002] = Wboot >> 8;
        mem[0x0006] = (byte)(tpa & 0xFF); mem[0x0007] = (byte)(tpa >> 8);
        return (cpu, mem, dos);
    }

    private static byte Pattern(int i) => (byte)(i * 7 + 3);

    /// <summary>控えの置き場 (MiniZ80 が自分で置くラベルは 4 バイトずつなので、5 バイトの H.TIMI の控えは決めて置く)</summary>
    private static void PlaceWork(MiniZ80 cpu)
    {
        cpu.PlaceLabel("wbootbk", 0xEF00);
        cpu.PlaceLabel("htimibk", 0xEF10);
        cpu.PlaceLabel("scrmodbk", 0xEF20);
        cpu.PlaceLabel("_ctcvec", 0xEF30);
        cpu.PlaceLabel("m2tramp", 0xEF40);
    }

    /// <summary>
    /// WORK の後ろにスタック 512 と P3 256 が入り (__WORKEND__ + 768 ≤ (0006H))、スタックの下の端がページ 3
    /// ((0006H) - 768 ≥ C000H) なら動く。外れれば字を出すだけで、何も書かずに DOS に戻る。プログラムは写さない
    /// </summary>
    [Theory]
    [InlineData(Tpa, Tpa - 768, true)]          // __WORKEND__ + 768 が (0006H) ちょうど
    [InlineData(Tpa, Tpa - 767, false)]
    [InlineData(Tpa, Tpa - 0x1000, true)]
    [InlineData(0xC300, 0x8000, true)]          // スタックの下の端がちょうど C000H
    [InlineData(0xC2FF, 0x8000, false)]
    [InlineData(0xBF00, 0x8000, false)]
    [InlineData(0xFFFF, 0xFE50, false)]         // __WORKEND__ + 768 が 1 周する
    public void TpaCheck(int tpa, int workEnd, bool fits)
    {
        var (cpu, mem, dos) = Machine(workEnd, tpa: tpa);
        for (var a = 0x0100; a < 0x10000; a++) mem[a] = Pattern(a);
        mem[0x0006] = (byte)(tpa & 0xFF); mem[0x0007] = (byte)(tpa >> 8);
        var before = (byte[])mem.Clone();

        var to = cpu.Run(SlangInit());

        if (fits)
        {
            Assert.Equal("msx2exit", to);
            Assert.True(dos.MainCalled);
            Assert.Equal(tpa - 256, dos.SetupSp);                       // SP は P3。M2TRSETUP の前に替わっている
            var p3 = cpu.LabelAddress("m2tramp");
            Assert.Equal(tpa - 256, dos.AtMain![p3] | dos.AtMain[p3 + 1] << 8);
            for (var a = 0x0100; a < workEnd - 0x40; a++)               // プログラムを写さない
                Assert.True(dos.AtMain[a] == before[a], $"{a:X4} が変わった");
            return;
        }
        Assert.Equal("0", to);
        Assert.False(dos.MainCalled);
        Assert.Null(dos.SetupSp);
        Assert.Equal("Not enough memory\r\n", dos.Message);
        Assert.Equal(new[] { "09" }, dos.Calls);                 // 字を出すだけ
        for (var a = 0x0100; a < 0x10000; a++)
            if (a is < 0xE000 or >= 0xF000)                     // (E000H〜 は MiniZ80 が字の置き場に使う)
                Assert.True(mem[a] == before[a], $"{a:X4} が変わった");
        Assert.Equal(Wboot, mem[1] | mem[2] << 8);
    }

    /// <summary>
    /// 終わるときの VDP の戻しの差し込み口 (M2EXITVDP) は WORK にある。VDP の部品を使わないプログラムでも、
    /// SLANGINIT が WORK を 0 にするので、終わり方 (中断のルーチン・($0001)) をつないだ時にはもう 0
    /// </summary>
    [Fact]
    public void ExitVdpHook_IsZeroBeforeExitPathsAreSet()
    {
        const int workEnd = 0x2000;
        var (cpu, mem, dos) = Machine(workEnd, 2);
        var hook = workEnd - 0x10;
        cpu.PlaceLabel("m2exitvdp", hook);
        for (var a = workEnd - 0x40; a < workEnd; a++) mem[a] = 0xFF;
        dos.HookAddr = hook;

        Assert.Equal("msx2exit", cpu.Run(SlangInit()));

        Assert.NotNull(dos.HookAtDefab);
        Assert.Equal(0, dos.HookAtDefab);
        Assert.Equal(0, dos.AtMain![hook] | dos.AtMain[hook + 1] << 8);
    }

    [Theory]
    [InlineData(2, true)]     // MSX-DOS2・Nextor
    [InlineData(3, true)]
    [InlineData(1, false)]    // LSX-Dodgers (BC = 011DH)
    [InlineData(0, false)]    // MSX-DOS1・似非DOS
    public void Start_SavesWhatExitRestores_AndRegistersAbortOnDos2(int dosverB, bool dos2)
    {
        var (cpu, mem, dos) = Machine(0x2000, dosverB);
        var hook = new byte[] { 0xC3, 0x34, 0x12, 0xC9, 0xC9 };
        hook.CopyTo(mem, 0xFD9F);
        mem[0xFCAF] = 1;

        Assert.Equal("msx2exit", cpu.Run(SlangInit()));
        var m = dos.AtMain!;

        Assert.Equal(Wboot, m[cpu.LabelAddress("wbootbk")] | m[cpu.LabelAddress("wbootbk") + 1] << 8);
        var h = cpu.LabelAddress("htimibk");
        Assert.Equal(hook, m[h..(h + 5)]);
        Assert.Equal(1, m[cpu.LabelAddress("scrmodbk")]);
        Assert.Equal(cpu.LabelAddress("msx2exit"), m[1] | m[2] << 8);   // ウォームブートも戻しを通る
        if (dos2) Assert.Equal(cpu.LabelAddress("msx2abort"), dos.Defab);
        else Assert.Null(dos.Defab);
    }

    private const int Putpnt = 0xF3F8;    // キーバッファの書き込み位置
    private const int Getpnt = 0xF3FA;    // キーバッファの読み出し位置

    /// <summary>GETPNT を書き換えたときの割り込みの許可 (1 バイト書くたびに 1 つ)</summary>
    private readonly List<bool> _iffAtGetpnt = new();

    private (MiniZ80 Cpu, byte[] Mem, List<(int Port, int Value)> Outs, List<(int Ix, int A)> Bios) ExitMachine(int scrNow, int scrSaved)
    {
        var mem = new byte[0x10000];
        var outs = new List<(int, int)>();
        var bios = new List<(int, int)>();
        MiniZ80? self = null;
        var cpu = new MiniZ80(mem)
        {
            SP = 0xF800,
            LabelBase = 0xE000,
            OnOut = (port, a) => outs.Add((port & 0xFF, a)),
            Map = (a, write) =>
            {
                if (write && a is Getpnt or Getpnt + 1) _iffAtGetpnt.Add(self!.Iff);
                return (mem, a);
            },
            OnCall = (target, c) =>
            {
                if (target != "$001c") return false;
                bios.Add((c.IX, c.A));
                return true;
            },
        };
        PlaceWork(cpu);
        var h = cpu.LabelAddress("htimibk");
        new byte[] { 0xC9, 0xC9, 0xC9, 0xC9, 0xC9 }.CopyTo(mem, h);
        new byte[] { 0xC3, 0x00, 0x50, 0x00, 0x00 }.CopyTo(mem, 0xFD9F);   // ドライバが差し込んだまま
        var w = cpu.LabelAddress("wbootbk");
        mem[w] = Wboot & 0xFF; mem[w + 1] = Wboot >> 8;
        mem[cpu.LabelAddress("scrmodbk")] = (byte)scrSaved;
        mem[0xFCAF] = (byte)scrNow;
        mem[0xFCC0] = 0x00; mem[0xFCC1] = 0x80;
        // STICK で操作している間に BIOS がキーバッファに足した 3 つのキーが、読み出されずに残っている
        mem[Putpnt] = 0xF3; mem[Putpnt + 1] = 0xFB;
        mem[Getpnt] = 0xF0; mem[Getpnt + 1] = 0xFB;
        self = cpu;
        return (cpu, mem, outs, bios);
    }

    private List<string> ExitPieces() => MiniZ80.Fragments(_repo, "libmsx2_base.asm", "MSX2EXIT", "MSX2ABORT", "MSX2RESTORE");

    private void AssertRestored(byte[] mem, List<(int Port, int Value)> outs)
    {
        Assert.Equal(new byte[] { 0xC9, 0xC9, 0xC9, 0xC9, 0xC9 }, mem[0xFD9F..0xFDA4]);
        Assert.Equal(new (int, int)[] { (0xA0, 8), (0xA1, 0), (0xA0, 9), (0xA1, 0), (0xA0, 10), (0xA1, 0) }, outs);
        // キーバッファは空 (読み出し位置を書き込み位置に合わせる)。DOS に戻った後、残っていたキーが DOS への入力にならない
        Assert.Equal(0xFBF3, mem[Putpnt] | mem[Putpnt + 1] << 8);
        Assert.Equal(0xFBF3, mem[Getpnt] | mem[Getpnt + 1] << 8);
        // 割り込み処理によるキーバッファへの追加と重ならないように、割り込みを禁止している間に書き換える
        Assert.Equal(new[] { false, false }, _iffAtGetpnt);
    }

    [Theory]
    [InlineData(2, 0, true)]    // SCREEN 2 のまま終わる → SCREEN 0 に戻す
    [InlineData(0, 0, false)]   // テキストのまま → 画面を消さない
    [InlineData(1, 1, false)]
    public void Exit_RestoresHookPsgScreenAndWboot(int scrNow, int scrSaved, bool chgmod)
    {
        var (cpu, mem, outs, bios) = ExitMachine(scrNow, scrSaved);
        Assert.Equal("0", cpu.Run(ExitPieces(), "msx2exit"));
        AssertRestored(mem, outs);
        Assert.Equal(Wboot, mem[1] | mem[2] << 8);
        if (chgmod) Assert.Equal((0x005F, scrSaved), Assert.Single(bios));
        else Assert.Empty(bios);
    }

    [Fact]
    public void Abort_RestoresAndReturnsWithAAndBKept()
    {
        var (cpu, mem, outs, bios) = ExitMachine(2, 0);
        mem[1] = 0x11; mem[2] = 0x22;
        cpu.A = 0x9E; cpu.B = 0x5C; cpu.C = 0x33; cpu.DE = 0x4455; cpu.HL = 0x6677;
        Assert.Null(cpu.Run(ExitPieces(), "msx2abort"));   // RET で戻る (JP 0 しない。SP は呼ぶ前と同じ)
        Assert.Equal((0x9E, 0x5C, 0x33, 0x4455, 0x6677), (cpu.A, cpu.B, cpu.C, cpu.DE, cpu.HL));
        AssertRestored(mem, outs);
        Assert.Equal((0x005F, 0), Assert.Single(bios));
        Assert.Equal(0x2211, mem[1] | mem[2] << 8);       // ($0001) は DOS に任せる
    }

    /// <summary>1 行入力は、入力の間だけ ($0001) を自分の行き先にし、終わったら WBOOTBK でなく終わりの戻しへ向け直す</summary>
    [Fact]
    public void Getl_PointsWbootBackToExit()
    {
        var body = MiniZ80.Routine(_repo, "libmsx2_base.asm", "sGETL");
        Assert.DoesNotContain(body, l => l == "ld (wbootbk),hl");
        Assert.DoesNotContain(body, l => l == "ld hl,(wbootbk)");
        var set = body.FindLastIndex(l => l == "ld (00001h),hl");
        Assert.Equal("ld hl,msx2exit", body[set - 1]);
    }

    /// <summary>
    /// 1 行入力の中で CTRL+C (DOS が 0000H へ飛ぶ) で戻ったときは、BDOS から戻らずに来たので、BDOS の中の深さ (INDOS) を
    /// 0 に戻す (戻さないと、割り込みのドライバがずっと BDOS から戻るのを待つ)
    /// </summary>
    [Fact]
    public void Getl_BreakResetsInDos()
    {
        var body = MiniZ80.Routine(_repo, "libmsx2_base.asm", "sGETL");
        var brk = body.IndexOf(".zgetlbrk");
        var end = body.IndexOf(".zgetnobrk");
        Assert.True(brk >= 0 && end > brk);
        Assert.Equal(new[] { "ld hl,(m2tramp)", "ld de,m2t_indosofs", "add hl,de", "ld (hl),0" },
            body.Skip(brk + 3).Take(4));
        Assert.Equal(new[] { "ld hl,(sspbk)", "ld sp,hl" }, body.Skip(brk + 1).Take(2));
    }

    /// <summary>
    /// 断片を先にまとめてからリンクする使い方でも扱える形: SLANGINIT に #IF と ORG が無く、
    /// リンクで決まる名前は「名前 ± 定数」の形だけ (2 つの名前の差を使わない)
    /// </summary>
    [Fact]
    public void SlangInit_UsesOnlyNamePlusConstant()
    {
        var body = MiniZ80.Routine(_repo, "libmsx2_base.asm", "SLANGINIT");
        var names = new[] { "slang_prog_end", "slang_init_end", "__work__", "__workend__", "__iywork" };
        foreach (var l in body)
        {
            Assert.False(l.StartsWith("#if") || l.StartsWith("org "), l);
            var used = names.Count(n => Regex.IsMatch(l, $@"(?<![\w.]){n}(?![\w])"));
            Assert.True(used <= 1, $"2 つの名前を使う式: {l}");
        }
        foreach (var f in new[] { "libmsx2_base.asm" })
            Assert.DoesNotContain("MSXROMADR", File.ReadAllText(Path.Combine(_repo, "runtime", f)));
    }

    private (int Code, string Output) Run(string file, params string[] args)
    {
        var psi = new ProcessStartInfo(file)
        {
            WorkingDirectory = _repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi)!;
        var so = proc.StandardOutput.ReadToEndAsync();
        var se = proc.StandardError.ReadToEndAsync();
        Assert.True(proc.WaitForExit(180_000), $"{file} timed out");
        return (proc.ExitCode, so.Result + "\n" + se.Result);
    }

    private string Build(string env, string name, string source)
    {
        var asmTool = Path.Combine(_repo, "tools", OperatingSystem.IsWindows() ? "AILZ80ASM.exe" : "AILZ80ASM");
        Skip.IfNot(File.Exists(asmTool), "AILZ80ASM がない (make setup-tools で取得)");
        var sl = Path.Combine(_dir, $"{name}_{env}.SL");
        var asm = Path.ChangeExtension(sl, ".ASM");
        var bin = Path.ChangeExtension(sl, ".bin");
        File.WriteAllText(sl, source);
        var (code, output) = Run(TestTools.SlangcPath, "-E", env, sl, "-o", asm);
        Assert.True(code == 0, output);
        (code, output) = Run(asmTool, "-i", asm, "-bin", bin, "-f");
        Assert.True(code == 0 && File.Exists(bin), output);
        Assert.DoesNotMatch(new Regex(@"\sE\d{4}:"), output);
        return File.ReadAllText(asm);
    }

    private const string Hello = "MAIN()\nBEGIN\n  PRINT(\"HI\", /);\nEND;\n";

    /// <summary>msx2 の ASM は 0100H から 1 つの並び: ORG $0100 の後ろに __CODE__、写すための切り替えは無い</summary>
    [SkippableTheory]
    [InlineData("msx2")]
    [InlineData("msxlsx")]   // msx2 と同じ部品 (互換のための名前)
    public void Msx2_RunsFrom0100(string env)
    {
        var asm = Build(env, "HELLO", Hello);
        Assert.Matches(new Regex(@"(?m)^\s*ORG\s+\$0100\s*\n__CODE__:"), asm);
        Assert.Single(Regex.Matches(asm, @"(?m)^\s*ORG\s"));
        Assert.DoesNotMatch(new Regex(@"(?m)^SLANG_INIT_END:"), asm);
        Assert.DoesNotContain("__GLOBALINIT", asm);
    }

    /// <summary>前の msxlsx のソース (CONST ASM MSXROMADR を書いた物) も、そのまま組める (書いた値は使われない)</summary>
    [SkippableTheory]
    [InlineData("$4000")]
    [InlineData("0")]
    public void Msxlsx_OldSourceWithMsxRomAdr_StillAssembles(string value)
    {
        var asm = Build("msxlsx", "OLD", $"CONST ASM MSXROMADR = {value};\n" + Hello);
        Assert.Matches(new Regex(@"(?m)^__CODE__:"), asm);
    }

    /// <summary>msxlsx の env は msx2 と同じ部品を、同じ並びで読む。置き方 (置き場の範囲) も同じ</summary>
    [Fact]
    public void Msxlsx_UsesTheSamePartsAsMsx2()
    {
        string[] Keys(string env) => File.ReadAllLines(Path.Combine(_repo, "runtime", "env", env + ".env"))
            .Select(l => l.Split('#')[0].Trim()).Where(l => l != "" && !l.StartsWith("env_type") && !l.StartsWith("os_type")).ToArray();
        Assert.Equal(Keys("msx2"), Keys("msxlsx"));
    }

    /// <summary>どの env の ASM にも、実行部を写すための切り替えは出ない</summary>
    [SkippableTheory]
    [InlineData("msx2")]
    [InlineData("lsx")]
    [InlineData("x1")]
    [InlineData("msxrom")]
    [InlineData("zxn")]
    public void OtherEnvs_DoNotSplit(string env)
    {
        var asm = Build(env, "HELLO", Hello);
        Assert.DoesNotMatch(new Regex(@"(?m)^SLANG_INIT_END:"), asm);
        Assert.DoesNotMatch(new Regex(@"(?m)^\s*ORG\s+\$4000,"), asm);
    }

    /// <summary>msx2 で、PSG・グラフィック・スプライトの関数を 1 つだけ使うプログラムが組める</summary>
    [SkippableTheory]
    [InlineData("msx2", "PSG_INIT()")]
    [InlineData("msx2", "PSG_PLAY(0)")]
    [InlineData("msx2", "PSG_PAUSE()")]
    [InlineData("msx2", "PSG_END()")]
    [InlineData("msx2", "MSX_SCREEN(2)")]
    [InlineData("msx2", "MSX_CALLBIOS(0)")]
    [InlineData("msx2", "STICK2(0)")]
    [InlineData("msx2", "SPDRV_INITIALIZE()")]
    [InlineData("msx2", "SPDRV_UPDATE()")]
    [InlineData("msx2", "SPDRV2_FLIP()")]
    [InlineData("msx2", "SCREEN(1,2)")]
    [InlineData("msxrom", "PSG_SFX(0)")]
    [InlineData("msxrom", "MSX_SCREEN(2)")]
    [InlineData("msxrom", "SPDRV_INITIALIZE()")]
    [InlineData("msxrom", "SCREEN(1,2)")]
    [InlineData("msxrom", "INKEY(0)")]
    [InlineData("msxrom", "INPUT()")]
    public void OneFunctionAlone_Assembles(string env, string call)
    {
        Build(env, "ONE", $"VAR R;\nMAIN()\nBEGIN\n  R = {call};\nEND;\n");
    }

    /// <summary>
    /// PSG_INIT: レジスタ 13〜0 をポートに直に書き (7 は B8H、ほかは 0)、最後にミキサーを BFH にする。
    /// 書くのはいつも DI の中。H.TIMI へは、env の土台の MSXTIMIHOOK でドライバを差し込む (H.TIMI に直に書かない)
    /// </summary>
    [Fact]
    public void PsgInit_WritesRegistersThroughPortsWithInterruptsOff()
    {
        var mem = new byte[0x10000];
        var outs = new List<(int Port, int Value)>();
        var hooked = new List<int>();
        MiniZ80? cpu = null;
        cpu = new MiniZ80(mem)
        {
            SP = 0xF800,
            LabelBase = 0xE000,
            OnOut = (port, a) =>
            {
                Assert.False(cpu!.Iff, "割り込みを許したまま PSG に書いた");
                outs.Add((port & 0xFF, a));
            },
            OnCall = (target, c) =>
            {
                if (target != "!msxtimihook") return false;
                Assert.False(c.Iff, "割り込みを許したまま差し込んだ");
                hooked.Add(c.HL);
                return true;
            },
        };
        new byte[] { 0xC9, 0xC9, 0xC9, 0xC9, 0xC9 }.CopyTo(mem, 0xFD9F);
        cpu.Iff = true;
        var body = MiniZ80.Fragments(_repo, "libmsx_psg.asm", "PSG_BASE", "PSG_INIT", "PSG_PROC");
        Assert.Null(cpu.Run(body, "psg_init"));

        var regs = new List<(int, int)>();
        for (var i = 0; i + 1 < outs.Count; i += 2)
        {
            Assert.Equal(0xA0, outs[i].Port);
            Assert.Equal(0xA1, outs[i + 1].Port);
            regs.Add((outs[i].Value, outs[i + 1].Value));
        }
        var expect = Enumerable.Range(0, 14).Reverse().Select(r => (r, r == 7 ? 0xB8 : 0)).ToList();
        expect.Add((7, 0xBF));
        Assert.Equal(expect, regs);
        Assert.True(cpu.Iff);   // 戻るときは EI
        Assert.Equal(cpu.LabelAddress("sounddrv_exec"), Assert.Single(hooked));
        Assert.Equal(new byte[] { 0xC9, 0xC9, 0xC9, 0xC9, 0xC9 }, mem[0xFD9F..0xFDA4]);
    }

    /// <summary>
    /// ドライバは RET で終わる (元の H.TIMI へは、MSXTIMIHOOK の入口が続ける)。PSG_END は MSXTIMIUNHOOK で外す
    /// </summary>
    [Fact]
    public void Psg_DriverEndsWithRet_EndUnhooks()
    {
        var text = File.ReadAllText(Path.Combine(_repo, "runtime", "libmsx_psg.asm"));
        Assert.DoesNotContain("SOUNDDRV_H_TIMI_BACKUP", text);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*LD\s+\(H_TIMI"), text);
        Assert.Matches(new Regex(@"(?m)^SOUNDDRV_EXIT:\s*\n\s*RET\s*$"), text);
        Assert.Contains("CALL !MSXTIMIUNHOOK", MiniZ80RawFragment(text, "PSG_END"));
    }

    private static string MiniZ80RawFragment(string text, string name)
    {
        var parts = Regex.Split(text, @"^; @name (\w+)\r?\n", RegexOptions.Multiline);
        for (var k = 1; k + 1 < parts.Length; k += 2)
            if (parts[k] == name) return parts[k + 1];
        throw new Xunit.Sdk.XunitException($"{name} が無い");
    }

    /// <summary>
    /// msx2・msxlsx のランタイムの BDOS は、SLANGINIT の中の 3 つ (Not enough memory・_DOSVER・_DEFAB) と M2BDOS の中の
    /// 1 つのほかは、全部 BDOS (= M2BDOS) を通す。BDOS の中でドライバを呼ばないため
    /// </summary>
    [SkippableTheory]
    [InlineData("msx2")]
    [InlineData("msxlsx")]
    public void Msx2_AllBdosCallsGoThroughM2Bdos(string env)
    {
        var asm = Build(env, "BDOS", "ARRAY BYTE S[80], BUF[16];\nVAR R, F;\nMAIN()\nBEGIN\n"
            + "  PRINT(\"HI\", /);\n  R = INKEY(0);\n  R = GETL(S);\n"
            + "  F = FOPEN(\"A.TXT\", 1);\n  R = FREAD(F, BUF, 16);\n  FCLOSE(F);\n"
            + "  PSG_INIT();\n  PSG_END();\n  MSX_VWRITE(S, 0, 1);\nEND;\n");
        var calls = Regex.Matches(asm, @"(?im)^\s*(CALL|JP)\s+(\$0*5|0*5H?|5)\s*(;.*)?$");
        Assert.Equal(4, calls.Count);
        var m2bdos = Regex.Match(asm, @"(?m)^M2BDOS:");
        Assert.True(m2bdos.Success);
        Assert.Equal(3, calls.Count(c => c.Index < asm.IndexOf("CALL MAIN", StringComparison.Ordinal)));
        Assert.Single(calls, c => c.Index > m2bdos.Index && c.Index < asm.IndexOf("RET", m2bdos.Index, StringComparison.Ordinal));
        Assert.Matches(new Regex(@"(?m)^M2BDOS:\s*\n(;.*\n)*BDOS:"), asm);   // CALL BDOS は M2BDOS の頭
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*BDOS\s+EQU"), asm);
    }

    /// <summary>
    /// MSX の部品の断片が、最後に RET・JP・JR (条件なし) で終わらずに次の断片へ続くなら、その次の断片を @calls に持つ
    /// (持たないと、その断片だけを使うプログラムで次に何が置かれるか決まらない)。EQU とデータだけの断片は除く
    /// </summary>
    [Theory]
    [InlineData("libmsx_grp.asm")]
    [InlineData("libmsx_spdrv.asm")]
    [InlineData("libmsx_psg.asm")]
    [InlineData("libmsx_iot.asm")]
    [InlineData("libmsx2_base.asm")]
    [InlineData("libmsx2_file.asm")]
    [InlineData("libmsxrom_base.asm")]
    [InlineData("libmsxrom_print.asm")]
    [InlineData("libmsxrom_input.asm")]
    public void FallThrough_IsDeclaredInCalls(string file)
    {
        var text = File.ReadAllText(Path.Combine(_repo, "runtime", file));
        var parts = Regex.Split(text, @"^; @name (\w+)\r?\n", RegexOptions.Multiline);
        var bad = new List<string>();
        for (var k = 1; k + 1 < parts.Length; k += 2)
        {
            var name = parts[k];
            var body = parts[k + 1];
            var calls = Regex.Matches(body, @"^; @calls (.*)$", RegexOptions.Multiline)
                .SelectMany(m => m.Groups[1].Value.Split(',')).Select(c => c.Trim()).ToHashSet();
            var code = new List<string>();
            foreach (var raw in body.Split('\n'))
            {
                var l = raw.Split(';')[0].Trim();
                l = Regex.Replace(l, @"^[\w.]+:\s*", "");
                if (l == "" || (l.StartsWith('.') && !l.Contains(' '))) continue;
                code.Add(l.ToLowerInvariant());
            }
            if (code.Count == 0) continue;
            var last = code[^1];
            var ends = Regex.IsMatch(last, @"^(ret|reti|retn|halt)$") || Regex.IsMatch(last, @"^(jp|jr)\s+[^,]+$")
                || Regex.IsMatch(last, @"^jp\s*\((hl|ix|iy)\)$") || Regex.IsMatch(last, @"^([\w.]+\s+)?(db|dw|ds)\b")
                || Regex.IsMatch(last, @"(^|\s)equ\s");
            if (ends || k + 2 >= parts.Length) continue;
            var next = parts[k + 2];
            if (!calls.Contains(next)) bad.Add($"{name} -> {next} (last: {last})");
        }
        Assert.True(bad.Count == 0, string.Join("\n", bad));
    }

    /// <summary>大域の変数の初期化は、ほかの env と同じく SLANGINIT の中 (CALL MAIN の前) に置く</summary>
    [SkippableFact]
    public void Msx2_GlobalInitBeforeMain()
    {
        var asm = Build("msx2", "GINIT", "VAR G1 = 5, G2 = 7;\nMAIN()\nBEGIN\n  PRINT(G1 + G2, /);\nEND;\n");
        var main = asm.IndexOf("CALL MAIN", StringComparison.Ordinal);
        Assert.Matches(new Regex(@"LD\s+\(_V_G1\)"), asm[..main]);
        Assert.DoesNotContain("__GLOBALINIT", asm);
    }

    /// <summary>msxrom で、1 行入力の関数を使うプログラムが組める (前は INKEY などが無くアセンブルで止まった)</summary>
    [SkippableFact]
    public void MsxRom_LineInput_Assembles()
    {
        Build("msxrom", "LINE", "ARRAY BYTE S[80];\nVAR R;\nMAIN()\nBEGIN\n  R = GETL(S);\n  R = GETLIN(S, 10);\n  R = LINPUT(S, 10);\n  R = INPUT();\n  R = INKEY(1);\nEND;\n");
    }

    /// <summary>
    /// スプライトドライバのモード 1 (SPDRV_*) と 2 (SPDRV2_*) を 1 つのプログラムで使える
    /// (前は VRAM の番地の EQU と WORK の名前が同じで、組めなかった)
    /// </summary>
    [SkippableTheory]
    [InlineData("msx2")]
    [InlineData("msxrom")]
    public void SpriteDriver_BothModesInOneProgram_Assemble(string env)
    {
        Build(env, "SPR12", "MAIN()\nBEGIN\n  SPDRV_INITIALIZE();\n  SPDRV_MOVE(0, 1, 2);\n  SPDRV_UPDATE();\n"
            + "  SPDRV2_INITIALIZE();\n  SPDRV2_MOVE(0, 1, 2);\n  SPDRV2_UPDATE();\nEND;\n#ASM\nsprite_color_table:\n  DS 16\n#END\n");
    }

    /// <summary>
    /// スプライトドライバは、断片を先にまとめる使い方でも扱える形: WORK の番地の下位・上位バイト (low・high) を使わない。
    /// 利用者の名前 (sprite_color_table) は ! を付けて書く
    /// </summary>
    [Fact]
    public void SpriteDriver_NoLowHighOfWork_UserNameMarked()
    {
        var text = File.ReadAllText(Path.Combine(_repo, "runtime", "libmsx_spdrv.asm"));
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*ld\s+a\s*,\s*(low|high)\s"), text);
        Assert.DoesNotContain("NAME_SPACE_DEFAULT.sprite_color_table", text);
        Assert.Contains("!sprite_color_table", text);
    }

    /// <summary>PSG を BIOS でなくポートに直に書く (DOS の上ではページ 0 が BIOS でない)</summary>
    [Fact]
    public void Psg_DoesNotCallBiosDirectly()
    {
        var text = File.ReadAllText(Path.Combine(_repo, "runtime", "libmsx_psg.asm"));
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*(GICINI|WRTPSG)\s*:?\s*EQU"), text);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*CALL\s+GICINI"), text);
    }
}

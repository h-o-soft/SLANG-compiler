using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using SLANGCompiler.Runtime;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// msx2 の割り込みの入口 (P3 に写す M2TRAMPT)・BDOS の入口 (M2BDOS)・ドライバの差し込み (MSXTIMIHOOK・MSXTIMIUNHOOK)・
/// VRAM へ送る所 (MSXLDIRVM) と、msxrom の同じ名前の物。入口は写して書き換えて使うので、断片を AILZ80ASM で組み、
/// その機械語を <see cref="Z80Bytes"/> で動かす。メモリーはスロットのまね (基本スロット 4 × 副スロット 4、A8H、
/// 拡張された基本スロットの FFFFH)
/// </summary>
public class Msx2TrampolineTests
{
    private const int P3 = 0xD800;
    private const int Driver = 0x0030;   // ドライバのまね (CALL DriverBody / RET。M2BDOS は JP (HL) で入る)
    private const int DriverBody = 0x0020;
    private const int OldHook = 0x0040;  // 元の H.TIMI のまね
    private const byte VdpStatus = 0x9F; // BIOS が H.TIMI に渡す A

    private static readonly Lazy<Dictionary<string, int>> Msx2Sym = new(() => Assemble("libmsx2_base.asm", out Msx2Bin, Msx2Source));
    private static byte[] Msx2Bin = Array.Empty<byte>();
    private static readonly Lazy<Dictionary<string, int>> RomSym = new(() => Assemble("libmsxrom_base.asm", out RomBin, RomSource));
    private static byte[] RomBin = Array.Empty<byte>();

    internal static string Fragment(string file, string name)
    {
        var text = File.ReadAllText(Path.Combine(TestTools.RepoRoot(), "runtime", file));
        var parts = Regex.Split(text, @"^; @name (\w+)\r?\n", RegexOptions.Multiline);
        for (var k = 1; k + 1 < parts.Length; k += 2)
            if (parts[k] == name) return $"{name}:\n{parts[k + 1]}\n";
        throw new Xunit.Sdk.XunitException($"{file} に {name} が無い");
    }

    private static string Msx2Source() =>
        " ORG $0100\n"
        + string.Concat(new[] { "LSXCALLS", "M2TRDEFS", "M2TRAMPT", "M2TRPUT", "M2TRSETUP", "M2BDOS", "MSXTIMIHOOK", "MSXTIMIUNHOOK", "MSXLDIRVM" }
            .Select(n => Fragment("libmsx2_base.asm", n)))
        + "MSX2EXIT:\n HALT\nM2TRAMP: DW 0\nM2TRDRV: DW 0\nM2TRHOOKED: DB 0\nM2TRBAD: DB 0\n";

    private static string RomSource() =>
        " ORG $0100\n"
        + string.Concat(new[] { "MSXTIMIHOOK", "MSXTIMIUNHOOK", "MSXLDIRVM" }.Select(n => Fragment("libmsxrom_base.asm", n)))
        + "TIMISTUB: DS 10\nTIMIHOOKED: DB 0\n";

    internal static Dictionary<string, int> Assemble(string name, out byte[] bin, Func<string> source)
    {
        var repo = TestTools.RepoRoot();
        var asmTool = Path.Combine(repo, "tools", OperatingSystem.IsWindows() ? "AILZ80ASM.exe" : "AILZ80ASM");
        Skip.IfNot(File.Exists(asmTool), "AILZ80ASM がない (make setup-tools で取得)");
        var dir = Path.Combine(Path.GetTempPath(), "slang_m2tramp_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var src = Path.Combine(dir, "t.asm");
            File.WriteAllText(src, source());
            var binPath = Path.Combine(dir, "t.bin");
            var symPath = Path.Combine(dir, "t.sym");
            var psi = new ProcessStartInfo(asmTool) { WorkingDirectory = dir, RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in new[] { "-i", src, "-bin", binPath, "-sym", symPath, "-sm", "minimal-equ", "-f" }) psi.ArgumentList.Add(a);
            using var proc = Process.Start(psi)!;
            var so = proc.StandardOutput.ReadToEndAsync();
            var se = proc.StandardError.ReadToEndAsync();
            Assert.True(proc.WaitForExit(120_000), "AILZ80ASM timed out");
            Assert.True(proc.ExitCode == 0 && File.Exists(binPath), $"{name}: {so.Result}{se.Result}");
            bin = File.ReadAllBytes(binPath);
            return SymFileReader.ReadFile(symPath);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>スロットのまね</summary>
    private sealed class Slots
    {
        private readonly Dictionary<int, byte[]> _banks = new();
        public int A8;
        public readonly int[] Sub = new int[4];
        public readonly bool[] Exp = new bool[4];
        public int FfffAccess;
        public int A8Writes;

        public byte[] Bank(int p, int s)
        {
            var id = p * 4 + s;
            if (!_banks.TryGetValue(id, out var b))
            {
                b = new byte[0x10000];
                Array.Fill(b, (byte)(0x10 + id));   // 中身の無い所は、スロットごとに違う値
                _banks[id] = b;
            }
            return b;
        }

        public (int P, int S) SlotOf(int page)
        {
            var p = A8 >> page * 2 & 3;
            return (p, Exp[p] ? Sub[p] >> page * 2 & 3 : 0);
        }

        public int Read(int a)
        {
            var p3 = A8 >> 6 & 3;
            if (a == 0xFFFF && Exp[p3]) { FfffAccess++; return ~Sub[p3] & 0xFF; }
            var (p, s) = SlotOf(a >> 14);
            return Bank(p, s)[a];
        }

        public void Write(int a, int v)
        {
            var p3 = A8 >> 6 & 3;
            if (a == 0xFFFF && Exp[p3]) { FfffAccess++; Sub[p3] = v & 0xFF; return; }
            var (p, s) = SlotOf(a >> 14);
            Bank(p, s)[a] = (byte)v;
        }
    }

    private sealed class Rig
    {
        public required Slots Slots;
        public required Z80Bytes Cpu;
        public required Dictionary<string, int> Sym;
        public readonly List<(int P0, int P1, int P2)> DriverSaw = new();
        public readonly List<int> OldHookA = new();
        public readonly List<(int Ix, int Hl, int De, int Bc)> Bios = new();
        public readonly List<int> BdosC = new();
        public readonly byte[] Vram = new byte[0x20000];
        public Func<Z80Bytes, bool>? Bdos;
        public int Word(string name) => Slots.Read(Sym[name]) | Slots.Read(Sym[name] + 1) << 8;
        public int Byte(string name) => Slots.Read(Sym[name]);
        public void SetWord(string name, int v) { Slots.Write(Sym[name], v & 0xFF); Slots.Write(Sym[name] + 1, v >> 8); }

        /// <summary>BIOS が H.TIMI を呼ぶ形 (今のスロットのまま、A = VDP の状態)。レジスタは戻す</summary>
        public void Interrupt()
        {
            var c = Cpu;
            var saved = (c.A, c.B, c.C, c.D, c.E, c.H, c.L, c.PC, c.S, c.Z, c.Cy);
            c.A = VdpStatus;
            Assert.Null(c.Call(0xFD9F));
            (c.A, c.B, c.C, c.D, c.E, c.H, c.L, c.PC, c.S, c.Z, c.Cy) = saved;
        }
    }

    /// <summary>
    /// ram[page] = そのページのプログラムの RAM のスロット (副スロットは拡張されたときだけ使う)。expanded = 拡張された基本スロット。
    /// 組んだ物を 0100H〜 に置き、P3 を決めて M2TRSETUP を呼んだところまで
    /// </summary>
    private static Rig Start((int P, int S)[] ram, bool[] expanded, int p3 = P3, int sp = P3)
    {
        var sym = Msx2Sym.Value;
        var slots = new Slots();
        for (var i = 0; i < 4; i++) slots.Exp[i] = expanded[i];
        for (var page = 0; page < 4; page++)
        {
            slots.A8 |= ram[page].P << page * 2;
            if (expanded[ram[page].P]) slots.Sub[ram[page].P] |= ram[page].S << page * 2;
        }
        for (var page = 0; page < 4; page++)
            slots.Bank(ram[page].P, ram[page].S)[page * 0x4000 + 0x10] = (byte)(0xA0 + page);   // プログラムの RAM の印
        for (var i = 0; i < Msx2Bin.Length; i++) slots.Write(0x0100 + i, Msx2Bin[i]);
        new byte[] { 0xCD, DriverBody & 0xFF, DriverBody >> 8, 0xC9 }.Select((b, i) => (b, i)).ToList().ForEach(x => slots.Write(Driver + x.i, x.b));
        for (var i = 0; i < 4; i++) slots.Write(0xFCC1 + i, expanded[i] ? 0x80 : 0);
        new byte[] { 0xCD, OldHook & 0xFF, OldHook >> 8, 0xC9, 0xC9 }.Select((b, i) => (b, i)).ToList().ForEach(x => slots.Write(0xFD9F + x.i, x.b));
        Rig? rig = null;
        var cpu = new Z80Bytes
        {
            Read = a => slots.Read(a),
            Write = (a, v) => slots.Write(a, v),
            In = port => port == 0xA8 ? slots.A8 : throw new Xunit.Sdk.XunitException($"IN {port:X2}"),
            Out = (port, v) =>
            {
                Assert.Equal(0xA8, port);
                slots.A8Writes++;
                slots.A8 = v;
            },
            OnCall = (to, c) =>
            {
                switch (to)
                {
                    case DriverBody:
                        rig!.DriverSaw.Add((slots.Read(0x0010), slots.Read(0x4010), slots.Read(0x8010)));
                        c.A = c.B = c.C = c.D = c.E = c.H = c.L = 0x55;   // ドライバはレジスタを壊す
                        c.Cy = true; c.Z = false;
                        return true;
                    case OldHook:
                        rig!.OldHookA.Add(c.A);
                        return true;
                    case 0x0005:
                        rig!.BdosC.Add(c.C);
                        return rig.Bdos?.Invoke(c) ?? true;
                    case 0x001C:
                        rig!.Bios.Add((c.IX, c.HL, c.DE, c.BC));
                        if (c.IX == 0x005C)   // LDIRVM のまね: BIOS の間はページ 0 が BIOS (0 番)
                            for (var i = 0; i < c.BC; i++)
                            {
                                var a = c.HL + i & 0xFFFF;
                                rig.Vram[c.DE + i] = a < 0x4000 ? slots.Bank(0, 0)[a] : (byte)slots.Read(a);
                            }
                        c.A = c.B = c.C = c.D = c.E = c.H = c.L = 0x66;   // BIOS はレジスタを壊す
                        c.IX = 0x6666;
                        return true;
                }
                return false;
            },
            SP = sp,
        };
        rig = new Rig { Slots = slots, Cpu = cpu, Sym = sym };
        rig.SetWord("M2TRAMP", p3);
        Assert.Null(cpu.Call(sym["M2TRSETUP"]));
        return rig;
    }

    private static void Hook(Rig r, int driver = Driver)
    {
        r.Cpu.HL = driver;
        r.Cpu.Iff = false;
        Assert.Null(r.Cpu.Call(r.Sym["MSXTIMIHOOK"]));
    }

    private static (int, int)[] Same(int p, int s) => new[] { (p, s), (p, s), (p, s), (p, s) };
    private static bool[] Exp(params int[] ps) => Enumerable.Range(0, 4).Select(ps.Contains).ToArray();

    /// <summary>
    /// T-1: BDOS の外 (INDOS = 0) の割り込みで、ドライバからページ 0〜2 がプログラムの RAM に見え、戻った後のスロットは
    /// 割り込みの前と同じ。元のフックには A (VDP の状態) がそのまま渡る
    /// </summary>
    [SkippableTheory]
    [InlineData("a", 3, -1, 0, -1)]   // RAM 3 (拡張無し)・BIOS 0
    [InlineData("b", 3, 2, 0, -1)]    // RAM 3-2・BIOS 0
    [InlineData("c", 3, 0, 0, 0)]     // RAM 3-0・BIOS 0-0 (turbo R の形)
    [InlineData("d", 0, 2, 0, 0)]     // RAM 0-2・BIOS 0-0 (同じ基本スロット)
    [InlineData("e", 3, 2, 0, -1)]    // SUB-ROM の呼び出し中: 3 の副スロットのレジスタのページ 0 は 3-1
    [InlineData("f", 3, 2, 0, -1)]    // SUB-ROM 3-1 がページ 0 に出ている (A8H のページ 0 も 3)
    [InlineData("g", 3, 2, 0, -1)]    // ページ 1 にディスクの ROM (1 番)
    [InlineData("h", 3, 2, 0, -1)]    // ページ 1 にディスクの ROM (3-3。同じ基本スロットの別の副スロット)
    public void Interrupt_DriverSeesProgramRam_SlotsComeBack(string form, int ramP, int ramS, int biosP, int biosS)
    {
        var expanded = new bool[4];
        if (ramS >= 0) expanded[ramP] = true;
        if (biosS >= 0) expanded[biosP] = true;
        var r = Start(Same(ramP, Math.Max(ramS, 0)), expanded);
        Hook(r);
        var s = r.Slots;
        // 割り込みのときのスロット
        s.A8 = s.A8 & ~3 | biosP;
        if (biosS >= 0) s.Sub[biosP] = s.Sub[biosP] & ~3 | biosS;
        switch (form)
        {
            case "e": s.Sub[3] = s.Sub[3] & ~3 | 1; break;
            case "f": s.A8 = s.A8 & ~3 | 3; s.Sub[3] = s.Sub[3] & ~3 | 1; break;
            case "g": s.A8 = s.A8 & ~0x0C | 1 << 2; break;
            case "h": s.Sub[3] = s.Sub[3] & ~0x0C | 3 << 2; break;
        }
        var a8 = s.A8;
        var sub = (int[])s.Sub.Clone();
        Assert.NotEqual(0xA0, s.Read(0x0010));   // 割り込みのときは、ページ 0 はプログラムの RAM でない

        r.Interrupt();

        Assert.Equal((0xA0, 0xA1, 0xA2), Assert.Single(r.DriverSaw));
        Assert.Equal(a8, s.A8);
        Assert.Equal(sub, s.Sub);
        Assert.Equal(VdpStatus, Assert.Single(r.OldHookA));
        Assert.Equal(0, r.Slots.Read(P3 + 127));   // PEND は立たない
    }

    /// <summary>T-5 の一番低い所: P3 = C200H、SP がスタックの下の端の近く (C010H) でも、スロットを替えている間にスタックが壊れない</summary>
    [SkippableFact]
    public void Interrupt_WithTheLowestStack()
    {
        var r = Start(Same(3, 2), Exp(3), p3: 0xC200, sp: 0xC010);
        Hook(r);
        r.Slots.A8 &= ~3;
        r.Interrupt();
        Assert.Equal((0xA0, 0xA1, 0xA2), Assert.Single(r.DriverSaw));
        Assert.Equal(0xC010, r.Cpu.SP);
    }

    /// <summary>T-2: BDOS の中 (INDOS > 0) では、ドライバを呼ばず PEND を立て、スロットに触らずに元のフックへ続く</summary>
    [SkippableTheory]
    [InlineData(1)]
    [InlineData(2)]
    public void Interrupt_InsideBdos_OnlyMarksPending(int depth)
    {
        var r = Start(Same(3, 2), Exp(3));
        Hook(r);
        var s = r.Slots;
        s.Write(P3 + 126, depth);
        s.A8 = s.A8 & ~0x0F | 1 << 2;            // ページ 0 は BIOS、ページ 1 はディスクの ROM
        s.Sub[3] = s.Sub[3] & ~0x30 | 1 << 4;    // ページ 2 は別の副スロット
        var (a8, sub) = (s.A8, (int[])s.Sub.Clone());
        var (writes, ffff) = (s.A8Writes, s.FfffAccess);

        r.Interrupt();

        Assert.Empty(r.DriverSaw);
        Assert.Equal(1, s.Read(P3 + 127));
        Assert.Equal(depth, s.Read(P3 + 126));
        Assert.Equal((a8, writes, ffff), (s.A8, s.A8Writes, s.FfffAccess));
        Assert.Equal(sub, s.Sub);
        Assert.Equal(VdpStatus, Assert.Single(r.OldHookA));
    }

    /// <summary>T-3: 拡張されていない機械では、入口も M2TRSETUP も FFFFH を読み書きしない</summary>
    [SkippableFact]
    public void NotExpanded_NeverTouchesFfff()
    {
        var r = Start(Same(3, 0), Exp());
        Assert.Equal(0, r.Byte("M2TRBAD"));
        Hook(r);
        r.Slots.A8 &= ~3;
        r.Interrupt();
        Assert.Equal((0xA0, 0xA1, 0xA2), Assert.Single(r.DriverSaw));
        Assert.Equal(0, r.Slots.FfffAccess);
    }

    /// <summary>
    /// T-3: ページ 0 の RAM の基本スロットがページ 3 と違い、かつ拡張されていれば、FFFFH で直せないので印を立て、
    /// MSXTIMIHOOK が字を出して終わる。拡張されていなければ、A8H だけで直せるので動く
    /// </summary>
    [SkippableTheory]
    [InlineData(true)]
    [InlineData(false)]
    public void Page0InAnotherSlot(bool page0Expanded)
    {
        var ram = new[] { (1, 0), (3, 2), (3, 2), (3, 2) };
        var r = Start(ram, page0Expanded ? Exp(1, 3) : Exp(3));
        if (page0Expanded)
        {
            Assert.Equal(1, r.Byte("M2TRBAD"));
            var message = new StringBuilder();
            r.Bdos = c =>
            {
                for (var a = c.DE; r.Slots.Read(a) != '$'; a++) message.Append((char)r.Slots.Read(a));
                return true;
            };
            r.Cpu.HL = Driver;
            Assert.Equal(r.Sym["MSX2EXIT"], r.Cpu.Call(r.Sym["MSXTIMIHOOK"]));
            Assert.Equal(new[] { 9 }, r.BdosC);
            Assert.Equal("Unsupported slot layout\r\n", message.ToString());
            Assert.Equal(0xCD, r.Slots.Read(0xFD9F));   // 差し込まない
            return;
        }
        Assert.Equal(0, r.Byte("M2TRBAD"));
        Hook(r);
        r.Slots.A8 &= ~3;
        r.Interrupt();
        Assert.Equal((0xA0, 0xA1, 0xA2), Assert.Single(r.DriverSaw));
    }

    /// <summary>入口の型は P3 の中の場所 (INDOS の前、126 バイト) に収まる</summary>
    [SkippableFact]
    public void Template_FitsInItsPlace()
    {
        var sym = Msx2Sym.Value;
        Assert.InRange(sym["M2TRAMPT_END"] - sym["M2TRAMPT"], 1, 126);
    }

    /// <summary>
    /// 断片を先にまとめてからつなぐ使い方でも扱える形: msx の土台に、名前を含む #IF と、2 つの名前の差 (M2T_xxx - M2TRAMPT) を
    /// 書かない。msx2 の BDOS は EQU でなく、M2BDOS の断片の頭の BDOS: (数の EQU の BDOS EQU $0005 は lsx・cpm のまま)
    /// </summary>
    [Theory]
    [InlineData("libmsx2_base.asm")]
    [InlineData("libmsxrom_base.asm")]
    [InlineData("libmsx_psg.asm")]
    [InlineData("libmsx_vdp.asm")]
    public void Runtime_UsesPrePackableForms(string file)
    {
        var text = File.ReadAllText(Path.Combine(TestTools.RepoRoot(), "runtime", file));
        var code = string.Join("\n", text.Split('\n').Select(l => l.Split(';')[0]));
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*#IF"), code);
        Assert.DoesNotMatch(new Regex(@"(?i)\b[a-z_]\w*\s*-\s*M2TRAMPT\b(?!_END)"), code);
        Assert.DoesNotMatch(new Regex(@"(?im)^\s*BDOS\s+EQU\s+[a-z_]"), code);
    }

    /// <summary>T-4: 1 回目で元の 5 バイトを入口の末尾に控えて H.TIMI を入口へ。2 回目はドライバだけ替わる。外すと戻る</summary>
    [SkippableFact]
    public void HookTwice_ThenUnhook()
    {
        var r = Start(Same(3, 2), Exp(3));
        var old = Enumerable.Range(0, 5).Select(i => r.Slots.Read(0xFD9F + i)).ToArray();
        Hook(r);
        Assert.Equal(new[] { 0xC3, P3 & 0xFF, P3 >> 8 }, Enumerable.Range(0, 3).Select(i => r.Slots.Read(0xFD9F + i)));
        var tail = r.Sym["M2T_OLD"] - r.Sym["M2TRAMPT"];
        Assert.Equal(old, Enumerable.Range(0, 5).Select(i => r.Slots.Read(P3 + tail + i)));
        Assert.Equal(1, r.Byte("M2TRHOOKED"));

        Hook(r, 0x0038);   // 2 回目 (別のドライバ)
        Assert.Equal(old, Enumerable.Range(0, 5).Select(i => r.Slots.Read(P3 + tail + i)));
        Assert.Equal(0x0038, r.Word("M2TRDRV"));

        Assert.Null(r.Cpu.Call(r.Sym["MSXTIMIUNHOOK"]));
        Assert.Equal(old, Enumerable.Range(0, 5).Select(i => r.Slots.Read(0xFD9F + i)));
        Assert.Equal(0, r.Word("M2TRDRV"));
        Assert.Equal(0, r.Byte("M2TRHOOKED"));
        Assert.Null(r.Cpu.Call(r.Sym["MSXTIMIUNHOOK"]));   // 2 回目は何もしない
        Assert.Equal(old, Enumerable.Range(0, 5).Select(i => r.Slots.Read(0xFD9F + i)));
    }

    /// <summary>
    /// T-7: M2BDOS は BDOS の間 INDOS を立て、BDOS の中で来た割り込みは、戻ったときに 1 回だけドライバを呼ぶ。
    /// BDOS の返したレジスタは、ドライバを呼んでも保つ。戻るときは EI
    /// </summary>
    [SkippableTheory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(3)]
    public void M2Bdos_DefersTheDriverToTheReturn(int interrupts)
    {
        var r = Start(Same(3, 2), Exp(3));
        Hook(r);
        var c = r.Cpu;
        r.Bdos = cpu =>
        {
            Assert.Equal(1, r.Slots.Read(P3 + 126));
            for (var i = 0; i < interrupts; i++)
            {
                r.Slots.A8 &= ~3;          // 割り込みは BIOS の中で来る
                r.Interrupt();
                r.Slots.A8 |= 3;
            }
            Assert.Empty(r.DriverSaw);
            (cpu.A, cpu.B, cpu.C, cpu.D, cpu.E, cpu.H, cpu.L) = (0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE);
            (cpu.IX, cpu.IY) = (0x1111, 0x2222);
            (cpu.B2, cpu.C2, cpu.D2, cpu.E2, cpu.H2, cpu.L2, cpu.A2) = (1, 2, 3, 4, 5, 6, 7);
            cpu.Iff = false;
            return true;
        };
        c.C = 0x02;
        Assert.Null(c.Call(r.Sym["M2BDOS"]));

        Assert.Equal(interrupts > 0 ? 1 : 0, r.DriverSaw.Count);
        Assert.Equal((0x12, 0x34, 0x56, 0x78, 0x9A, 0xBC, 0xDE), (c.A, c.B, c.C, c.D, c.E, c.H, c.L));
        Assert.Equal((0x1111, 0x2222), (c.IX, c.IY));
        Assert.Equal((1, 2, 3, 4, 5, 6, 7), (c.B2, c.C2, c.D2, c.E2, c.H2, c.L2, c.A2));
        Assert.Equal((0, 0), (r.Slots.Read(P3 + 126), r.Slots.Read(P3 + 127)));
        Assert.True(c.Iff);
        Assert.Equal(new[] { 0x02 }, r.BdosC);
    }

    /// <summary>T-7: 入れ子の BDOS では、外側から戻ったときにだけ呼ぶ。外した後は、PEND があっても呼ばない</summary>
    [SkippableFact]
    public void M2Bdos_NestedAndUnhooked()
    {
        var r = Start(Same(3, 2), Exp(3));
        Hook(r);
        var c = r.Cpu;
        var depth = 0;
        r.Bdos = cpu =>
        {
            depth++;
            if (depth == 1)
            {
                var pc = cpu.PC;
                Assert.Null(cpu.Call(r.Sym["M2BDOS"]));   // BDOS の中から、もう一度 (中断のルーチンなど)
                cpu.PC = pc;
                Assert.Empty(r.DriverSaw);
            }
            else
            {
                Assert.Equal(2, r.Slots.Read(P3 + 126));
                r.Slots.A8 &= ~3;
                r.Interrupt();
                r.Slots.A8 |= 3;
            }
            return true;
        };
        Assert.Null(c.Call(r.Sym["M2BDOS"]));
        Assert.Single(r.DriverSaw);

        Assert.Null(c.Call(r.Sym["MSXTIMIUNHOOK"]));
        r.Slots.Write(P3 + 127, 1);
        r.Bdos = _ => true;
        Assert.Null(c.Call(r.Sym["M2BDOS"]));
        Assert.Single(r.DriverSaw);
    }

    /// <summary>
    /// T-6: MSXLDIRVM は、BIOS から見えるメモリ (ページ 0 は ROM) で LDIRVM が読むことを踏まえ、4000H より下の物は
    /// P3 の受け渡し (P3 + 128) に 128 バイトずつ写してから渡す。4000H からはそのまま。長さ 0 は呼ばない
    /// </summary>
    [SkippableTheory]
    [InlineData(0x2000, 300)]
    [InlineData(0x2000, 128)]
    [InlineData(0x2000, 129)]
    [InlineData(0x3FF0, 0x40)]
    [InlineData(0x4100, 50)]
    [InlineData(0x2000, 0)]
    public void Ldirvm_SendsProgramMemory(int src, int len)
    {
        var r = Start(Same(3, 2), Exp(3));
        var s = r.Slots;
        for (var i = 0; i < len; i++) s.Write(src + i, (byte)(i * 13 + 7));
        var c = r.Cpu;
        c.IY = 0x7777;
        c.HL = src; c.DE = 0x1800; c.BC = len;
        Assert.Null(c.Call(r.Sym["MSXLDIRVM"]));

        Assert.All(r.Bios, b => Assert.Equal(0x005C, b.Ix));
        for (var i = 0; i < len; i++) Assert.True(r.Vram[0x1800 + i] == (byte)(i * 13 + 7), $"VRAM {0x1800 + i:X4}");
        var (expect, at, rest) = (0, src, len);
        while (rest > 0)
        {
            expect++;
            if (at >= 0x4000) break;
            var n = Math.Min(rest, 128);
            at += n; rest -= n;
        }
        Assert.Equal(expect, r.Bios.Count);
        foreach (var (_, hl, _, bc) in r.Bios)
            Assert.True(hl >= 0x4000 || (hl == P3 + 128 && bc <= 128), $"{hl:X4} {bc}");
        Assert.Equal(0x7777, c.IY);
    }

    /// <summary>msxrom: 小さな入口 (PUSH AF・CALL ドライバ・POP AF・元の 5 バイト) を WORK に作る。2 回目はドライバだけ。外すと戻る</summary>
    [SkippableFact]
    public void MsxRom_HookStubAndUnhook()
    {
        var sym = RomSym.Value;
        var mem = new byte[0x10000];
        RomBin.CopyTo(mem, 0x0100);
        var old = new byte[] { 0xCD, OldHook & 0xFF, OldHook >> 8, 0xC9, 0xC9 };
        old.CopyTo(mem, 0xFD9F);
        var saw = new List<string>();
        var cpu = new Z80Bytes
        {
            Read = a => mem[a],
            Write = (a, v) => mem[a] = (byte)v,
            SP = 0xF000,
            OnCall = (to, c) =>
            {
                if (to == Driver || to == 0x0038) { saw.Add($"drv{to:X2}"); c.A = 0x55; return true; }
                if (to == OldHook) { saw.Add($"old{c.A:X2}"); return true; }
                return false;
            },
        };
        cpu.HL = Driver;
        Assert.Null(cpu.Call(sym["MSXTIMIHOOK"]));
        var stub = sym["TIMISTUB"];
        Assert.Equal(new byte[] { 0xC3, (byte)(stub & 0xFF), (byte)(stub >> 8) }, mem[0xFD9F..0xFDA2]);
        Assert.Equal(old, mem[(stub + 5)..(stub + 10)]);
        cpu.A = VdpStatus;
        Assert.Null(cpu.Call(0xFD9F));
        Assert.Equal(new[] { "drv30", $"old{VdpStatus:X2}" }, saw);

        cpu.HL = 0x0038;
        Assert.Null(cpu.Call(sym["MSXTIMIHOOK"]));
        Assert.Equal(old, mem[(stub + 5)..(stub + 10)]);
        saw.Clear();
        cpu.A = VdpStatus;
        Assert.Null(cpu.Call(0xFD9F));
        Assert.Equal(new[] { "drv38", $"old{VdpStatus:X2}" }, saw);

        Assert.Null(cpu.Call(sym["MSXTIMIUNHOOK"]));
        Assert.Equal(old, mem[0xFD9F..0xFDA4]);
        Assert.Null(cpu.Call(sym["MSXTIMIUNHOOK"]));
        Assert.Equal(old, mem[0xFD9F..0xFDA4]);
    }

    /// <summary>msxrom の MSXLDIRVM は、そのまま 1 回 LDIRVM を呼ぶ (長さ 0 は呼ばない)。IY は保つ</summary>
    [SkippableTheory]
    [InlineData(0x0100, 300, 1)]
    [InlineData(0x0100, 0, 0)]
    public void MsxRom_Ldirvm(int src, int len, int calls)
    {
        var sym = RomSym.Value;
        var mem = new byte[0x10000];
        RomBin.CopyTo(mem, 0x0100);
        var bios = new List<(int, int, int, int)>();
        var cpu = new Z80Bytes
        {
            Read = a => mem[a],
            Write = (a, v) => mem[a] = (byte)v,
            SP = 0xF000,
            OnCall = (to, c) => { if (to != 0x001C) return false; bios.Add((c.IX, c.HL, c.DE, c.BC)); return true; },
        };
        cpu.IY = 0x7777;
        cpu.HL = src; cpu.DE = 0x1800; cpu.BC = len;
        Assert.Null(cpu.Call(sym["MSXLDIRVM"]));
        Assert.Equal(calls, bios.Count);
        if (calls == 1) Assert.Equal((0x005C, src, 0x1800, len), bios[0]);
        Assert.Equal(0x7777, cpu.IY);
    }
}

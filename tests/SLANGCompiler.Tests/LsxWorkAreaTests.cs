using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// lsx・x1・msx2・cpm の env のランタイムが LSX-Dodgers の作業領域を読む所。
/// 作業領域は 256 バイト境界にあり、($0001) (WBOOT の飛び先) の上位バイトがその上位で、中の位置 (_CTC +$8C・
/// _TXADR +$8E・_KEYD +$92・CTC0 +$C0) は版・機種によらない。ランタイムは起動時に作業領域の番地を LSXWORK に控え、
/// そこからの位置で読む (固定の番地 $EExx を書かない)。
/// INKEY(0) (sGETKY) の押しているキーの直読みは、初回 (GETKY_DOINIT) に _DOSVER で LSX-Dodgers かどうかだけを見て
/// (版は見ない)、LSX-Dodgers なら LD A,(作業領域+$92) に書き換える
/// </summary>
public class LsxWorkAreaTests : IDisposable
{
    private readonly string _repo = TestTools.RepoRoot();
    private readonly string _dir;

    public LsxWorkAreaTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "slang_lsxwork_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    /// <summary>
    /// GETKY_DOINIT を動かす。BDOS の _DOSVER (C=$6F) は BC・DE を返す。作業領域の上位は page
    /// </summary>
    [Theory]
    [InlineData(0x011D, 0x0162, 0xEE, true)]   // X1 版 1.62c
    [InlineData(0x011D, 0x0163, 0xEE, true)]   // 1.63
    [InlineData(0x011D, 0x0164, 0xEE, true)]   // 1.64
    [InlineData(0x011D, 0x0161, 0xF4, true)]   // 1.61a・1.61b (X1 の作業領域が $F400)
    [InlineData(0x011D, 0x0999, 0xEE, true)]   // この先の版
    [InlineData(0x001D, 0x0164, 0xE6, true)]   // MSX 版 (BC = $001D、作業領域 $E600)
    [InlineData(0x011D, 0x0164, 0xF0, true)]   // MZ-700 版 (作業領域 $F000)
    [InlineData(0x0231, 0x0220, 0xEE, false)]  // MSX-DOS2 (B が 2 以上)
    [InlineData(0x021D, 0x0164, 0xEE, false)]  // B が 2 以上
    [InlineData(0x006F, 0x0000, 0xEE, false)]  // C がそのまま (MSX-DOS1・CP/M)
    public void GetkyDoinit_ReadsKeyFromWorkAreaOnlyOnLsxDodgers(int bc, int de, int page, bool lsx)
    {
        var mem = new byte[0x10000];
        var bdos = 0;
        var cpu = new MiniZ80(mem)
        {
            SP = 0x0400,
            LabelBase = 0x0100,
            OnCall = (target, c) =>
            {
                if (target != "$0005" || c.C != 0x6F) return false;
                bdos++;
                c.BC = bc; c.DE = de; c.HL = 0x0000; c.A = 0;
                return true;
            },
        };
        var lsxwork = cpu.LabelAddress("lsxwork");
        mem[lsxwork] = 0x00;
        mem[lsxwork + 1] = (byte)page;
        var init = cpu.LabelAddress("getky_init");
        mem[init] = 0xC3; mem[init + 1] = 0x34; mem[init + 2] = 0x12;   // JP GETKY_DOINIT
        var patch = cpu.LabelAddress("getky_patch");                    // NOP×3 のまま来る

        cpu.BC = 0x3333; cpu.DE = 0x2222; cpu.HL = 0x1111;
        var to = cpu.Run(MiniZ80.Routine(_repo, "liblsx_base.asm", "GETKY_DOINIT"));

        Assert.Equal("getky_main", to);
        Assert.Equal(1, bdos);
        Assert.Equal(new byte[] { 0, 0, 0 }, mem[init..(init + 3)]);    // 初期化は 1 回だけ
        var expect = lsx ? new byte[] { 0x3A, 0x92, (byte)page } : new byte[] { 0, 0, 0 };
        Assert.Equal(expect, mem[patch..(patch + 3)]);
        Assert.Equal((0x3333, 0x2222, 0x1111), (cpu.BC, cpu.DE, cpu.HL));
    }

    /// <summary>LSX-Dodgers の作業領域を読むランタイムに、作業領域の固定の番地 ($EExx) が無い (注釈を除く)</summary>
    [Theory]
    [InlineData("liblsx_base.asm")]
    [InlineData("libx1_base.asm")]
    [InlineData("libx1_psg.asm")]
    [InlineData("libx1_print.asm")]
    public void Runtime_HasNoFixedLsxWorkAddress(string file)
    {
        var fixedAddr = new Regex(@"(\$EE[0-9A-F]{2}\b|\b0?EE[0-9A-F]{2}H\b)", RegexOptions.IgnoreCase);
        var hits = File.ReadAllLines(Path.Combine(_repo, "runtime", file))
            .Select((l, i) => (code: l.Split(';')[0], line: i + 1))
            .Where(x => fixedAddr.IsMatch(x.code))
            .Select(x => $"{file}:{x.line}: {x.code.Trim()}")
            .ToList();
        Assert.True(hits.Count == 0, string.Join("\n", hits));
    }

    private const string UsesInkey = @"VAR K;
MAIN()
BEGIN
  K = INKEY(0);
END;
";

    /// <summary>
    /// INKEY(0) を使うプログラムが各 env で組めて、GETKY_DOINIT が入り、固定の $EE92 を読まない。
    /// msx2 は MSX の DOS 用の base (libmsx2_base) で、LSX-Dodgers の押しているキーを読まない
    /// (MSX 版の LSX-Dodgers はそこを書かない)
    /// </summary>
    [Theory]
    [InlineData("lsx")]
    [InlineData("x1")]
    [InlineData("cpm")]
    public void InkeyProgram_UsesWorkAreaNotFixedAddress(string env)
    {
        var sl = Path.Combine(_dir, $"INKEY_{env}.SL");
        var asmPath = Path.ChangeExtension(sl, ".ASM");
        File.WriteAllText(sl, UsesInkey);
        var psi = new ProcessStartInfo(TestTools.SlangcPath)
        {
            WorkingDirectory = _repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in new[] { "-E", env, sl, "-o", asmPath }) psi.ArgumentList.Add(a);
        using (var proc = Process.Start(psi)!)
        {
            var so = proc.StandardOutput.ReadToEndAsync();
            var se = proc.StandardError.ReadToEndAsync();
            Assert.True(proc.WaitForExit(180_000), "slangc timed out");
            Assert.True(proc.ExitCode == 0, so.Result + "\n" + se.Result);
        }
        var asm = File.ReadAllText(asmPath);
        Assert.Contains("GETKY_DOINIT:", asm);
        Assert.DoesNotContain("$EE92", asm);
        Assert.DoesNotContain("EEC0H", asm);
    }
}

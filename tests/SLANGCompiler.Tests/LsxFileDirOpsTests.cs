using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// LSX-Dodgers 系の env (lsx・msxlsx・x1) の FDELETE・FRENAME・FFIRST・FNEXT。
/// 4 つを使うプログラムが組み立てられること、使わないプログラムには作業の FCB と DTA が入らないことを確かめる
/// </summary>
public class LsxFileDirOpsTests : IDisposable
{
    private readonly string _repo = TestTools.RepoRoot();
    private readonly string _dir;

    public LsxFileDirOpsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "slang_lsxdir_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private const string UsesAll = @"ARRAY BYTE ENT[31];
VAR R;
MAIN()
BEGIN
    R = FDELETE(""OLD.TXT"");
    R = FRENAME(""A.TXT"", ""B:C.TXT"");
    R = FFIRST(ENT);
    WHILE R == 0 DO BEGIN
        R = FNEXT(ENT);
    END;
END;
";

    // 一覧だけを使うプログラム (名前を FCB にする下回りを持ち込まなくても組める)
    private const string UsesListOnly = @"ARRAY BYTE ENT[31];
VAR R;
MAIN()
BEGIN
    R = FFIRST(ENT);
    WHILE R == 0 DO BEGIN
        R = FNEXT(ENT);
    END;
END;
";

    private const string UsesOpenOnly = @"VAR R;
MAIN()
BEGIN
    R = FOPEN(0, ""A.TXT"", 0);
    FCLOSE(0);
END;
";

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

    /// <summary>slangc で ASM にし、AILZ80ASM で組む。ASM の中身を返す</summary>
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

    [SkippableTheory]
    [InlineData("lsx")]
    [InlineData("msxlsx")]
    [InlineData("x1")]
    public void AllFour_Assemble(string env)
    {
        var asm = Build(env, "ALL", UsesAll);
        foreach (var label in new[] { "FDELETE", "FRENAME", "FFIRST", "FNEXT", "LSXXFIND", "LSXXNAME" })
            Assert.Matches(new Regex($@"(?m)^{label}:?\s*$"), asm);
        Assert.Contains("LSXTFCB", asm);
        Assert.Contains("LSXDTA", asm);
        // 名前を消す・変えるだけなら、FOPEN とその作業 (8 つの FCB) は持ち込まない
        Assert.DoesNotMatch(new Regex(@"(?m)^FOPEN:?\s*$"), asm);
        Assert.DoesNotContain("LSXFCBS", asm);
    }

    [SkippableTheory]
    [InlineData("lsx")]
    [InlineData("msxlsx")]
    [InlineData("x1")]
    public void ListOnly_Assembles(string env)
    {
        var asm = Build(env, "LIST", UsesListOnly);
        Assert.Matches(new Regex(@"(?m)^LSXXFIND:?\s*$"), asm);
        Assert.DoesNotMatch(new Regex(@"(?m)^LSXXNAME:?\s*$"), asm);
    }

    [SkippableTheory]
    [InlineData("lsx")]
    [InlineData("msxlsx")]
    [InlineData("x1")]
    public void OtherFileFunctions_DoNotBringTheNewWork(string env)
    {
        var asm = Build(env, "OPEN", UsesOpenOnly);
        Assert.DoesNotContain("LSXTFCB", asm);
        Assert.DoesNotContain("LSXDTA", asm);
        Assert.DoesNotContain("LSXXFIND", asm);
    }

    // FDELETE・FRENAME の戻り値。断片を MiniZ80 で動かし、BDOS は偽物で受ける

    private const int Tfcb = 0x8100;     // LSXTFCB (37 バイト)
    private const int Dta = 0x8180;      // LSXDTA
    private const int OldName = 0x9000;
    private const int NewName = 0x9020;

    /// <summary>
    /// 13H・17H と、その前と後の 5FH の A を決める偽の BDOS。5FH の B・D を記録する。
    /// 5FH は B を 0 にして戻る。MSX-DOS1 に存在しない BDOS 呼び出しを行った場合と同じ
    /// </summary>
    private sealed class FakeBdos
    {
        public int OpA, BeforeFlushA, AfterFlushA;
        public readonly List<string> Calls = new();

        public bool Call(string target, MiniZ80 c)
        {
            if (target != "bdos") return false;
            switch (c.C)
            {
                case 0x5F:
                    var after = Calls.Any(x => x is "13" or "17");
                    Calls.Add($"5F B={c.B:X2} D={c.D:X2}");
                    c.A = after ? AfterFlushA : BeforeFlushA;
                    c.B = 0;
                    return true;
                case 0x13:
                case 0x17:
                    Calls.Add($"{c.C:X2}");
                    c.A = OpA;
                    return true;
                case 0x19:
                    Calls.Add("19");
                    c.A = 0;
                    return true;
            }
            return false;
        }
    }

    private (int HL, List<string> Calls) RunOp(string file, string op, int opA, int afterFlushA,
        int beforeFlushA = 0, string oldName = "OLD.TXT")
    {
        var dos = new FakeBdos { OpA = opA, BeforeFlushA = beforeFlushA, AfterFlushA = afterFlushA };
        var mem = new byte[0x10000];
        var cpu = new MiniZ80(mem) { SP = 0xF000, LabelBase = 0xA000, OnCall = dos.Call };
        cpu.PlaceLabel("lsxtfcb", Tfcb);
        cpu.PlaceLabel("lsxdta", Dta);
        Encoding.ASCII.GetBytes(oldName + "\0").CopyTo(mem, OldName);
        Encoding.ASCII.GetBytes("NEW.TXT\0").CopyTo(mem, NewName);
        var body = MiniZ80.Fragments(_repo, file, "FDELETE", "FRENAME", "LSXXNAME", "FWORKX");
        cpu.HL = OldName;
        cpu.DE = NewName;
        Assert.Null(cpu.Run(body, op));
        return (cpu.HL, dos.Calls);
    }

    /// <summary>
    /// 消す・変える (13H・17H) の A と、その後の書き出し (5FH) の A のどちらかが 0 でなければ 255。
    /// LSX-Dodgers 1.65 からは、書き出せないと 5FH が $FF を返す。MSX-DOS2 はエラーコード ($F8 など) を返す
    /// </summary>
    [Theory]
    [InlineData("liblsx_file.asm", "fdelete", 0x00, 0x00, 0)]
    [InlineData("liblsx_file.asm", "fdelete", 0x00, 0xFF, 255)]
    [InlineData("liblsx_file.asm", "fdelete", 0x00, 0xF8, 255)]
    [InlineData("liblsx_file.asm", "fdelete", 0xFF, 0x00, 255)]
    [InlineData("liblsx_file.asm", "fdelete", 0xFF, 0xFF, 255)]
    [InlineData("liblsx_file.asm", "frename", 0x00, 0x00, 0)]
    [InlineData("liblsx_file.asm", "frename", 0x00, 0xFF, 255)]
    [InlineData("liblsx_file.asm", "frename", 0x00, 0xF8, 255)]
    [InlineData("liblsx_file.asm", "frename", 0xFF, 0x00, 255)]
    [InlineData("liblsx_file.asm", "frename", 0xFF, 0xFF, 255)]
    [InlineData("libmsx2_file.asm", "fdelete", 0x00, 0x00, 0)]
    [InlineData("libmsx2_file.asm", "fdelete", 0x00, 0xFF, 255)]
    [InlineData("libmsx2_file.asm", "fdelete", 0x00, 0xF8, 255)]
    [InlineData("libmsx2_file.asm", "fdelete", 0xFF, 0x00, 255)]
    [InlineData("libmsx2_file.asm", "fdelete", 0xFF, 0xFF, 255)]
    [InlineData("libmsx2_file.asm", "frename", 0x00, 0x00, 0)]
    [InlineData("libmsx2_file.asm", "frename", 0x00, 0xFF, 255)]
    [InlineData("libmsx2_file.asm", "frename", 0x00, 0xF8, 255)]
    [InlineData("libmsx2_file.asm", "frename", 0xFF, 0x00, 255)]
    [InlineData("libmsx2_file.asm", "frename", 0xFF, 0xFF, 255)]
    public void DeleteRename_FailsWhenTheFlushAfterFails(string file, string op, int opA, int afterFlushA, int expect)
    {
        var (hl, calls) = RunOp(file, op, opA, afterFlushA);
        Assert.Equal(expect, hl);
        // 消す・変える前と後に書き出す。どちらも全ドライブ (B=$FF) を、書き出してから捨てる (D=$FF)。
        // FRENAME は、名前にドライブが無いので先に今のドライブ (19H) を聞く
        const string flush = "5F B=FF D=FF";
        Assert.Equal(new[] { flush, op == "fdelete" ? "13" : "17", flush }, calls.Where(c => c != "19"));
    }

    /// <summary>消す・変える前の書き出しの結果は、前の操作の分なので見ない</summary>
    [Theory]
    [InlineData("liblsx_file.asm", "fdelete")]
    [InlineData("liblsx_file.asm", "frename")]
    [InlineData("libmsx2_file.asm", "fdelete")]
    [InlineData("libmsx2_file.asm", "frename")]
    public void DeleteRename_IgnoreTheFlushBefore(string file, string op)
    {
        var (hl, _) = RunOp(file, op, 0x00, 0x00, beforeFlushA: 0xFF);
        Assert.Equal(0, hl);
    }

    /// <summary>名前が使えなければ、BDOS を呼ばずに 255</summary>
    [Theory]
    [InlineData("liblsx_file.asm", "fdelete")]
    [InlineData("liblsx_file.asm", "frename")]
    [InlineData("libmsx2_file.asm", "fdelete")]
    [InlineData("libmsx2_file.asm", "frename")]
    public void DeleteRename_BadName_DoesNotCallDos(string file, string op)
    {
        var (hl, calls) = RunOp(file, op, 0x00, 0x00, oldName: "*.TXT");
        Assert.Equal(255, hl);
        Assert.Empty(calls);
    }
}

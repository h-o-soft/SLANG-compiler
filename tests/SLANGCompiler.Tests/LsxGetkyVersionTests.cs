using System.Diagnostics;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// liblsx_base の INKEY(0) (sGETKY)。新しく押されたキーが無いときは LSX-Dodgers のワーク $EE92 (押しているキー) を
/// 直に読むので、押し続けている間は同じ値が返り続ける。この読み込みは初回 (GETKY_DOINIT) に _DOSVER を見て、
/// LSX-Dodgers 1.62c ($0162) と 1.63 ($0163) のときだけ残し、ほかでは NOP にする
/// (1.63 で消えていると、押し続けても最初の 1 回しか返らない)。
/// GETKY_DOINIT の判定の命令を、DE の値ごとにたどって確かめる
/// </summary>
public class LsxGetkyVersionTests : IDisposable
{
    private readonly string _repo = TestTools.RepoRoot();
    private readonly string _dir;

    public LsxGetkyVersionTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "slang_lsxgetky_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private const string UsesInkey = @"VAR K;
MAIN()
BEGIN
  K = INKEY(0);
END;
";

    private List<string> Compile(string env)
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
        // 注釈と空白を落とす
        return File.ReadAllLines(asmPath)
            .Select(l => { var i = l.IndexOf(';'); return (i >= 0 ? l[..i] : l).Trim(); })
            .Select(l => System.Text.RegularExpressions.Regex.Replace(l, @"\s+", " "))
            .ToList();
    }

    /// <summary>
    /// GETKY_DOINIT の _DOSVER (CALL $0005) の後から、DE = d・e のときに $EE92 の読み込みを残すか (.getky_patchdone へ行くか)。
    /// 知らない命令があれば試験を落とす (判定の形が変わったら、この試験も見直す)
    /// </summary>
    private static bool KeepsKeyRead(List<string> lines, int d, int e)
    {
        var start = lines.IndexOf("GETKY_DOINIT:");
        Assert.True(start >= 0, "GETKY_DOINIT が無い");
        var call = lines.IndexOf("CALL $0005", start);
        Assert.True(call > start, "GETKY_DOINIT に _DOSVER (CALL $0005) が無い");
        int a = 0;
        bool z = false;
        for (var i = call + 1; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l == "") continue;
            if (l == ".getky_nopatch:") return false;
            if (l == ".getky_patchdone:") return true;
            var parts = l.Split(' ', 2);
            var op = parts[0];
            var arg = parts.Length > 1 ? parts[1] : "";
            switch (op)
            {
                case "LD" when arg == "A,D": a = d; break;
                case "LD" when arg == "A,E": a = e; break;
                case "CP": z = a == Num(arg); break;
                case "AND": a &= Num(arg); z = a == 0; break;
                case "JR" when arg.StartsWith("Z,"):
                case "JR" when arg.StartsWith("NZ,"):
                    var jump = arg.StartsWith("Z,") ? z : !z;
                    var label = arg[(arg.IndexOf(',') + 1)..];
                    if (jump)
                    {
                        if (label == ".getky_nopatch") return false;
                        if (label == ".getky_patchdone") return true;
                        Assert.Fail($"知らない飛び先: {l}");
                    }
                    break;
                default:
                    Assert.Fail($"GETKY_DOINIT の判定に知らない命令: {l}");
                    break;
            }
        }
        Assert.Fail("GETKY_DOINIT の判定が終わらない");
        return false;
    }

    private static int Num(string s)
    {
        Assert.StartsWith("$", s);
        return Convert.ToInt32(s[1..], 16);
    }

    [Theory]
    [InlineData("lsx")]
    [InlineData("x1")]
    [InlineData("msx2")]
    [InlineData("cpm")]
    public void KeyRead_KeptOnLsxDodgers162cAnd163Only(string env)
    {
        var lines = Compile(env);
        Assert.Contains("LD A,($EE92)", lines);
        Assert.True(KeepsKeyRead(lines, 0x01, 0x62), "1.62c ($0162) で $EE92 の読み込みを消している");
        Assert.True(KeepsKeyRead(lines, 0x01, 0x63), "1.63 ($0163) で $EE92 の読み込みを消している");
        Assert.False(KeepsKeyRead(lines, 0x01, 0x61), "$0161 で $EE92 を読む");
        Assert.False(KeepsKeyRead(lines, 0x01, 0x64), "$0164 で $EE92 を読む");
        Assert.False(KeepsKeyRead(lines, 0x02, 0x62), "$0262 で $EE92 を読む");
        Assert.False(KeepsKeyRead(lines, 0x00, 0x63), "$0063 で $EE92 を読む");
    }
}

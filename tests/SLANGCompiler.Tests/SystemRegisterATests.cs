using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// `^A` は A だけ (上位バイトは 0)。slangc が書き出した MAIN と GETREG を、slangc が決めたワークの番地のまま
/// 小さな Z80 (<see cref="MiniZ80"/>) で動かし、`FREAD` の後の `^A`・`^CARRY` と、`^A` への代入の後を見る。
/// ワークはプログラムのはじめに 0 で埋まる (SLANGINIT・既定のはじめの処理) ので、ここでも 0 から始める
/// </summary>
public class SystemRegisterATests
{
    private readonly string _repo = TestTools.RepoRoot();

    private const string Source = """
        VAR N,E,C,AF,A2,C2,A3,E2,C3,H;
        ARRAY BYTE BUF[16];
        MAIN()
        BEGIN
         N = FREAD(H, BUF, 10);
         GETREG();
         E = ^A;
         C = ^CARRY;
         AF = ^AF;
         ^A = 99;
         A2 = ^A;
         C2 = ^CARRY;
         ^A = $1234;
         A3 = ^A;
         N = FREAD(H, BUF, 10);
         GETREG();
         E2 = ^A;
         C3 = ^CARRY;
        END;

        """;

    private const int Work = 0x8000;

    private sealed record Result(int N, int E, int C, int AF, int A2, int C2, int A3, int E2, int C3);

    /// <summary>FREAD を A・CF・読んだ数で返させて、MAIN を動かす</summary>
    private Result RunMain(int a, bool cy, int count)
    {
        var asm = Compile(_repo, Source);
        var mem = new byte[0x10000];
        var z = new MiniZ80(mem)
        {
            OnCall = (target, cpu) =>
            {
                if (target != "fread") return false;
                cpu.A = a; cpu.Cy = cy; cpu.Z = a == 0; cpu.S = (a & 0x80) != 0;
                cpu.BC = count; cpu.HL = count;
                return true;
            },
        };
        PlaceWork(z, asm);
        var body = Section(asm, "MAIN");
        body.AddRange(Section(asm, "GETREG"));
        z.SP = 0xFF00;
        z.IX = 0x1234; z.IY = 0x5678;
        Assert.Null(z.Run(body, "main"));
        int Word(string label) => Read16(z, WorkLabels(asm)[label]);
        Assert.Equal(0x1234, Word("_IX"));   // GETREG がほかのワークを書く所は変わらない
        Assert.Equal(0x5678, Word("_IY"));
        Assert.Equal(count, Word("_HL"));
        Assert.Equal(count, Word("_BC"));
        return new Result(Word("_V_N"), Word("_V_E"), Word("_V_C"), Word("_V_AF"), Word("_V_A2"), Word("_V_C2"),
            Word("_V_A3"), Word("_V_E2"), Word("_V_C3"));
    }

    [Theory]
    [InlineData(6)]      // ファイルの終わりを越えた などのエラーの番号
    [InlineData(0x2A)]
    [InlineData(0xFF)]
    public void AfterFailedFread_AIsTheErrorNumber(int error)
    {
        var r = RunMain(error, cy: true, count: 3);
        Assert.Equal(3, r.N);
        Assert.Equal(error, r.E);   // 256 + エラーの番号 ではない
        Assert.Equal(1, r.C);
        Assert.Equal((error << 8) | 0x01 | (error >= 0x80 ? 0x80 : 0), r.AF); // ^AF は [F, A] のまま
    }

    [Fact]
    public void AfterSuccessfulFread_AIsAAndCarryIsZero()
    {
        var r = RunMain(0x5A, cy: false, count: 10);
        Assert.Equal(10, r.N);
        Assert.Equal(0x5A, r.E);
        Assert.Equal(0, r.C);
        Assert.Equal(0, r.C2);
    }

    [Theory]
    [InlineData(6)]
    [InlineData(0xFF)]
    public void AssigningA_KeepsCarry(int error)
    {
        var r = RunMain(error, cy: true, count: 0);
        Assert.Equal(99, r.A2);
        Assert.Equal(1, r.C2);      // ^A = 99 で ^CARRY を壊さない
    }

    [Theory]
    [InlineData(6, true)]
    [InlineData(0x5A, false)]
    public void AssignedHighByte_IsClearedByTheNextGetreg(int a, bool cy)
    {
        var r = RunMain(a, cy, count: 1);
        Assert.Equal(0x1234, r.A3);   // 代入した値は、次の GETREG までそのまま読める
        Assert.Equal(a, r.E2);        // 次の GETREG の後は A だけ ($12xx ではない)
        Assert.Equal(cy ? 1 : 0, r.C3);
    }

    [Fact]
    public void AIsNotOverlappedByOtherWork()
    {
        // ^A の 2 バイト (_AF + 1・_AF + 2) に、ほかのワークのラベルが掛からない
        var asm = Compile(_repo, Source);
        var labels = WorkLabels(asm);
        var a = labels["_A"];
        Assert.Equal(labels["_AF"] + 1, a);
        var overlapping = labels.Where(kv => kv.Key is not ("_A" or "_AF") && kv.Value >= labels["_AF"] && kv.Value <= a + 1)
            .Select(kv => kv.Key).ToList();
        Assert.Empty(overlapping);
    }

    // ---- slangc の出力を読む ----

    private static int Read16(MiniZ80 z, int a) => z.Read(a) | (z.Read(a + 1) << 8);

    private static readonly Regex WorkEqu = new(@"^(\w+)\s+EQU\s+\(__WORK__\s*\+\s*(\d+)\)\s*$", RegexOptions.Compiled);
    private static readonly Regex AEqu = new(@"^_A\s+EQU\s+\(_AF\s*\+\s*(\d+)\)\s*$", RegexOptions.Compiled);

    /// <summary>`名前 EQU (__WORK__ + n)` と `_A EQU (_AF + n)` を、<see cref="Work"/> を __WORK__ とした番地に</summary>
    private static Dictionary<string, int> WorkLabels(string asm)
    {
        var labels = new Dictionary<string, int>();
        foreach (var line in asm.Split('\n').Select(l => l.Trim()))
        {
            if (WorkEqu.Match(line) is { Success: true } m)
                labels[m.Groups[1].Value] = Work + int.Parse(m.Groups[2].Value);
        }
        foreach (var line in asm.Split('\n').Select(l => l.Trim()))
        {
            if (AEqu.Match(line) is { Success: true } m)
                labels["_A"] = labels["_AF"] + int.Parse(m.Groups[1].Value);
        }
        Assert.Contains("_A", labels.Keys);
        return labels;
    }

    private static void PlaceWork(MiniZ80 z, string asm)
    {
        foreach (var (name, addr) in WorkLabels(asm))
            z.PlaceLabel(name.ToLowerInvariant(), addr);
    }

    /// <summary>`名前:` の行から最初の RET まで (注釈と空行を落とし、空白をまとめて小文字に)</summary>
    private static List<string> Section(string asm, string name)
    {
        var lines = asm.Split('\n');
        var start = Array.FindIndex(lines, l => l.TrimEnd() == name + ":");
        Assert.True(start >= 0, $"出力に {name}: が無い");
        var body = new List<string>();
        for (var i = start; i < lines.Length; i++)
        {
            var l = lines[i];
            var c = l.IndexOf(';');
            if (c >= 0) l = l[..c];
            l = Regex.Replace(l.Trim(), @"\s+", " ").ToLowerInvariant();
            if (l == "") continue;
            body.Add(l);
            if (l == "ret") return body;
        }
        throw new Xunit.Sdk.XunitException($"{name} に RET が無い");
    }

    private static string Compile(string repo, string source)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"slang_rega_{Environment.ProcessId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var sl = Path.Combine(dir, "REGA.SL");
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
}

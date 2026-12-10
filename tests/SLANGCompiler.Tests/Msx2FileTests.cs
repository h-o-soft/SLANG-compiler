using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// msx2 の env のファイルの関数 (runtime/libmsx2_file.asm、MSX-DOS2 のハンドルの呼び出し)。
/// 断片を MiniZ80 で動かし、BDOS は MSX-DOS2 の 43H〜4AH をまねる小さなファイルの置き場で受ける
/// </summary>
public class Msx2FileTests : IDisposable
{
    private readonly string _repo = TestTools.RepoRoot();
    private readonly string _dir;

    public Msx2FileTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "slang_msx2file_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private const int Table = 0x8000;      // LSXFCBS (8 バイト)
    private const int FcbVar = 0x8008;     // LSXFCB
    private const int ModeVar = 0x800A;    // LSXFMODE
    private const int PathBuf = 0x8010;      // LSXPATH (64 バイト)
    private const int AfterPath = PathBuf + 64;
    private const int Name = 0x9000;       // 呼ぶ側の名前

    /// <summary>MSX-DOS2 の _OPEN・_CREATE・_CLOSE・_READ・_WRITE・_SEEK をまねる</summary>
    private sealed class FakeDos2
    {
        public readonly Dictionary<string, List<byte>> Files = new();
        private readonly Dictionary<int, (string Name, long Pos)> _open = new();
        private int _next = 5;              // 0〜4 は標準のハンドル
        public readonly List<string> Calls = new();
        /// <summary>_SEEK に渡された (起点, DE:HL)</summary>
        public readonly List<(int Method, long Offset)> Seeks = new();
        public string? LastPath;

        public bool Call(string target, MiniZ80 c)
        {
            if (target is not ("bdos" or "$0005")) return false;
            switch (c.C)
            {
                case 0x43:
                case 0x44:
                {
                    var name = ReadZ(c, c.DE);
                    LastPath = name;
                    Calls.Add($"{(c.C == 0x43 ? "open" : "create")} {name}");
                    if (c.C == 0x44) Files[name] = new List<byte>();
                    if (!Files.ContainsKey(name)) { c.A = 0xD7; c.B = 0x99; return true; }   // .NOFIL (B はハンドルでない)
                    _open[_next] = (name, 0);
                    c.B = _next++; c.A = 0;
                    return true;
                }
                case 0x45:
                    Calls.Add($"close {c.B}");
                    c.A = _open.Remove(c.B) ? 0 : 0xC2;   // .IHAND
                    return true;
                case 0x48:
                case 0x49:
                {
                    if (!_open.TryGetValue(c.B, out var f)) { c.A = 0xC2; return true; }
                    var data = Files[f.Name];
                    if (c.C == 0x49)
                    {
                        for (var i = 0; i < c.HL; i++)
                        {
                            var at = (int)f.Pos + i;
                            while (data.Count <= at) data.Add(0);
                            data[at] = (byte)c.Read(c.DE + i);
                        }
                        Calls.Add($"write {c.B} {c.HL}");
                        _open[c.B] = (f.Name, f.Pos + c.HL);
                        c.A = 0;
                        return true;
                    }
                    var n = (int)Math.Max(0, Math.Min(c.HL, data.Count - f.Pos));
                    for (var i = 0; i < n; i++) c.Write(c.DE + i, data[(int)f.Pos + i]);
                    Calls.Add($"read {c.B} {c.HL}");
                    _open[c.B] = (f.Name, f.Pos + n);
                    c.HL = n;
                    c.A = n == 0 ? 0xC7 : 0;   // .EOF
                    return true;
                }
                case 0x4A:
                {
                    var off = (long)(((uint)c.DE << 16) | (uint)c.HL);
                    if ((c.DE & 0x8000) != 0) off -= 1L << 32;
                    Seeks.Add((c.A, off));
                    Calls.Add($"seek {c.B}");
                    if (!_open.TryGetValue(c.B, out var f)) { c.A = 0xC2; return true; }
                    long pos = c.A switch { 0 => off, 1 => f.Pos + off, 2 => Files[f.Name].Count + off, _ => -1 };
                    if (c.A > 2 || pos < 0) { c.A = 0x8B; return true; }   // .IPARM
                    _open[c.B] = (f.Name, pos);
                    c.HL = (int)(pos & 0xFFFF); c.DE = (int)((pos >> 16) & 0xFFFF); c.A = 0;
                    return true;
                }
            }
            return false;
        }

        private static string ReadZ(MiniZ80 c, int at)
        {
            var sb = new StringBuilder();
            for (var a = at; c.Read(a) != 0 && sb.Length < 256; a++) sb.Append((char)c.Read(a));
            return sb.ToString();
        }
    }

    private static readonly string[] Pieces = { "LSXFILE", "FOPEN", "FSEEK", "FCLOSE", "FGETC", "FPUTC", "FREAD", "FWRITE" };

    private (MiniZ80 Cpu, byte[] Mem, List<string> Body) Machine(FakeDos2 dos)
    {
        var mem = new byte[0x10000];
        var cpu = new MiniZ80(mem) { SP = 0xF000, LabelBase = 0xA000, OnCall = dos.Call };
        cpu.PlaceLabel("lsxfcbs", Table);
        cpu.PlaceLabel("lsxfcb", FcbVar);
        cpu.PlaceLabel("lsxfmode", ModeVar);
        cpu.PlaceLabel("lsxpath", PathBuf);
        return (cpu, mem, MiniZ80.Fragments(_repo, "libmsx2_file.asm", Pieces));
    }

    private static int Call(MiniZ80 cpu, List<string> body, string entry, int hl, int de = 0, int bc = 0)
    {
        cpu.HL = hl; cpu.DE = de; cpu.BC = bc;
        Assert.Null(cpu.Run(body, entry));
        return cpu.HL;
    }

    private static void PutName(byte[] mem, string name)
    {
        var b = Encoding.ASCII.GetBytes(name);
        b.CopyTo(mem, Name);
        mem[Name + b.Length] = 0;
    }

    [Fact]
    public void Fputc_WritesTheCharAndReturnsIt()
    {
        var dos = new FakeDos2();
        var (cpu, mem, body) = Machine(dos);
        PutName(mem, "OUT.TXT");
        Assert.Equal(0, Call(cpu, body, "fopen", 0, Name, 3));
        Assert.Equal('A', Call(cpu, body, "fputc", 0, 'A'));
        Assert.Equal('B', Call(cpu, body, "fputc", 0, 'B'));
        Assert.Equal(0, Call(cpu, body, "fclose", 0));
        Assert.Equal("AB", Encoding.ASCII.GetString(dos.Files["OUT.TXT"].ToArray()));

        // 書いたものを FGETC で読み戻す
        Assert.Equal(0, Call(cpu, body, "fopen", 1, Name, 0));
        Assert.Equal('A', Call(cpu, body, "fgetc", 1));
        Assert.Equal('B', Call(cpu, body, "fgetc", 1));
        Assert.True(Call(cpu, body, "fgetc", 1) > 255);   // 終わり
    }

    [Theory]
    [InlineData(0, 0x9000, 0x9000L)]     // 頭から: 符号なし (32768 以上も頭から数える)
    [InlineData(0, 0xFFFF, 0xFFFFL)]
    [InlineData(1, 0x0005, 5L)]          // 今から: 符号付き
    [InlineData(1, 0xFFFE, -2L)]
    [InlineData(2, 0xFFFF, -1L)]         // 終わりから: 符号付き
    [InlineData(2, 0x8000, -32768L)]
    [InlineData(2, 0x0000, 0L)]
    public void Fseek_PassesWhenceAndOffset(int whence, int offset, long expect)
    {
        var dos = new FakeDos2();
        dos.Files["D.DAT"] = Enumerable.Repeat((byte)0, 0x10000).ToList();
        var (cpu, mem, body) = Machine(dos);
        PutName(mem, "D.DAT");
        Assert.Equal(0, Call(cpu, body, "fopen", 2, Name, 0));
        if (whence == 1) Call(cpu, body, "fseek", 2, 0x1000, 0);   // 今の位置を 1000H に
        dos.Seeks.Clear();

        Assert.Equal(0, Call(cpu, body, "fseek", 2, offset, whence));
        Assert.Equal((whence, expect), Assert.Single(dos.Seeks));
    }

    [Fact]
    public void Fseek_ThenFgetc_ReadsFromThatPlace()
    {
        var dos = new FakeDos2();
        dos.Files["ABC.TXT"] = Encoding.ASCII.GetBytes("ABCDEFGH").ToList();
        var (cpu, mem, body) = Machine(dos);
        PutName(mem, "ABC.TXT");
        Assert.Equal(0, Call(cpu, body, "fopen", 0, Name, 0));
        Call(cpu, body, "fseek", 0, 0xFFFE, 2);       // 終わりから 2 つ前
        Assert.Equal('G', Call(cpu, body, "fgetc", 0));
        Call(cpu, body, "fseek", 0, 2, 0);            // 頭から 2
        Assert.Equal('C', Call(cpu, body, "fgetc", 0));
        Call(cpu, body, "fseek", 0, 0xFFFF, 1);       // 今から 1 つ戻る
        Assert.Equal('C', Call(cpu, body, "fgetc", 0));
    }

    [Fact]
    public void Fclose_OfANumberNotOpen_DoesNotCallDos()
    {
        var dos = new FakeDos2();
        var (cpu, mem, body) = Machine(dos);
        Assert.Equal(0, Call(cpu, body, "fclose", 3));
        Assert.Empty(dos.Calls);   // ハンドル 0 (標準入力) を閉じない
    }

    [Fact]
    public void Fclose_Twice_ClosesOnce()
    {
        var dos = new FakeDos2();
        dos.Files["A.TXT"] = new List<byte> { 1 };
        var (cpu, mem, body) = Machine(dos);
        PutName(mem, "A.TXT");
        Assert.Equal(0, Call(cpu, body, "fopen", 4, Name, 0));
        var handle = mem[Table + 4];
        Assert.Equal(0, Call(cpu, body, "fclose", 4));
        Assert.Equal(0, mem[Table + 4]);
        Assert.Equal(0, Call(cpu, body, "fclose", 4));
        Assert.Equal(new[] { "open A.TXT", $"close {handle}" }, dos.Calls);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(0x100)]
    public void Fclose_OfANumber8OrMore_Returns255AndWritesNothing(int fnum)
    {
        var dos = new FakeDos2();
        var (cpu, mem, body) = Machine(dos);
        for (var a = Table; a < AfterPath + 8; a++) mem[a] = 0x5A;
        Assert.Equal(255, Call(cpu, body, "fclose", fnum));
        Assert.Empty(dos.Calls);
        for (var a = Table; a < AfterPath + 8; a++) Assert.Equal(0x5A, mem[a]);
    }

    [Fact]
    public void Fopen_ThatFails_LeavesTheNumberClosed()
    {
        var dos = new FakeDos2();
        var (cpu, mem, body) = Machine(dos);
        PutName(mem, "NONE.TXT");
        mem[Table + 1] = 0x77;
        Assert.NotEqual(0, Call(cpu, body, "fopen", 1, Name, 0));
        Assert.Equal(0, mem[Table + 1]);   // DOS が B に返した値 (ハンドルでない) を残さない
        Assert.Equal(0, Call(cpu, body, "fclose", 1));
        Assert.Equal(new[] { "open NONE.TXT" }, dos.Calls);
    }

    [Theory]
    [InlineData(63)]
    [InlineData(64)]
    [InlineData(70)]
    public void Fopen_LongName_StaysInsideThePathBuffer(int length)
    {
        var dos = new FakeDos2();
        var (cpu, mem, body) = Machine(dos);
        var name = new string('A', length);
        PutName(mem, name);
        for (var a = AfterPath; a < AfterPath + 8; a++) mem[a] = 0x5A;
        Call(cpu, body, "fopen", 0, Name, 0);
        Assert.Equal(name[..Math.Min(length, 63)], dos.LastPath);
        for (var a = AfterPath; a < AfterPath + 8; a++) Assert.Equal(0x5A, mem[a]);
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

    /// <summary>msx2 の env で、ファイルの関数を全部使うプログラムが組める (FPUTC は組めなかった)</summary>
    [SkippableFact]
    public void AllFileFunctions_Assemble()
    {
        var asmTool = Path.Combine(_repo, "tools", OperatingSystem.IsWindows() ? "AILZ80ASM.exe" : "AILZ80ASM");
        Skip.IfNot(File.Exists(asmTool), "AILZ80ASM がない (make setup-tools で取得)");
        var sl = Path.Combine(_dir, "ALL.SL");
        var asm = Path.ChangeExtension(sl, ".ASM");
        var bin = Path.ChangeExtension(sl, ".bin");
        File.WriteAllText(sl, @"ARRAY BYTE BUF[15];
VAR R;
MAIN()
BEGIN
    R = FOPEN(0, ""SUB\T.DAT"", 3);
    R = FPUTC(0, 65);
    R = FWRITE(0, BUF, 16);
    R = FSEEK(0, 0, 0);
    R = FGETC(0);
    R = FREAD(0, BUF, 16);
    R = FCLOSE(0);
END;
");
        var (code, output) = Run(TestTools.SlangcPath, "-E", "msx2", sl, "-o", asm);
        Assert.True(code == 0, output);
        (code, output) = Run(asmTool, "-i", asm, "-bin", bin, "-f");
        Assert.True(code == 0 && File.Exists(bin), output);
        Assert.DoesNotMatch(new Regex(@"\sE\d{4}:"), output);

        // 開いているハンドルの表は WORK の中 (始まりで 0 になる)。プログラムの終わりの DS だと、
        // COM の外になって中身が決まらず、開いていない番号の FCLOSE がでたらめなハンドルを閉じる
        var text = File.ReadAllText(asm);
        foreach (var name in new[] { "LSXFCBS", "LSXFCB", "LSXFMODE", "LSXPATH" })
            Assert.Matches(new Regex($@"(?m)^{name}\s+EQU\s+\(__WORK__\s*\+\s*\d+\)"), text);
        Assert.DoesNotMatch(new Regex(@"(?m)^LSXFCBS:"), text);
    }
}

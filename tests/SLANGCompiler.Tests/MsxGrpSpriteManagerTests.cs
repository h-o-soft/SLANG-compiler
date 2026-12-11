using System.Text.RegularExpressions;
using SLANGCompiler.Compilation;
using SLANGCompiler.Runtime;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// include/MSXGRP.LIB のスプライトマネージャ (SPMAN_INIT・SPMAN_ALLOC_PAT)。
/// SPMAN_ALLOC_PAT は、次に使うパターンの番号 SP_LAST_PAT の所 (3800H + 番号 × 32) にパターンを書き、
/// 番号を 1 つずつ進め、TP ごとに覚えた番号 × 4 (16×16 のスプライトのパターンの番号) を返す。
/// 小さなプログラムを組み、MAIN と MSXGRP.LIB の関数の ASM を <see cref="MiniZ80"/> で動かして、
/// VRAM に書く所 (MSX_VWRITE_DIRECT の DE)・左右反転の番号・返す値を見る
/// </summary>
public class MsxGrpSpriteManagerTests : IDisposable
{
    private readonly string _repo = TestTools.RepoRoot();
    private readonly string _dir;

    private const int Work = 0xC000;
    private const int Frame = 0x8000;

    public MsxGrpSpriteManagerTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "slang_msxgrp_spman_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, true); } catch { }
    }

    private const string Program = """
        #INCLUDE MSXGRP.LIB
        ARRAY BYTE PAT[96];
        VAR R1, R2, R3, R4;
        MAIN()
        {
            SPMAN_INIT();
            R1 = SPMAN_ALLOC_PAT(3, PAT, 2, 0);
            R2 = SPMAN_ALLOC_PAT(5, PAT, 1, 1);
            R3 = SPMAN_ALLOC_PAT(3, PAT, 2, 0);
            R4 = SPMAN_ALLOC_PAT(1, PAT, 1, 0);
        }
        """;

    [Theory]
    [InlineData("msx2")]
    [InlineData("msxlsx")]
    [InlineData("msxrom")]
    public void AllocPat_WritesPatternsInOrderFrom3800(string env)
    {
        var asm = Compile(env);
        var body = new List<string>();
        foreach (var f in new[] { "MAIN", "SPMAN_INIT", "SPMAN_ALLOC_PAT", "SET_SPRITE_16" })
            body.AddRange(Function(asm, f));

        var mem = new byte[0x10000];
        var writes = new List<(int Vram, int Len)>();
        var flips = new List<int>();
        var cpu = new MiniZ80(mem)
        {
            IY = Frame,
            SP = 0xF000,
            OnCall = (name, c) =>
            {
                switch (name)
                {
                    case "memset":
                        for (var i = 0; i < c.BC; i++) c.Write(c.HL + i, c.E);
                        return true;
                    case "lshifthlde":
                        c.HL = c.HL << c.DE & 0xFFFF;
                        return true;
                    case "msxlib.msx_vwrite_direct":
                        writes.Add((c.DE, c.BC));
                        return true;
                    case "msxlib.set_sprite_16hflip":
                        flips.Add(c.HL);
                        return true;
                    case "spman_sprite_flush" or "spman_hide_all_sprites":
                        return true;
                }
                return false;
            },
        };
        foreach (Match m in Regex.Matches(asm, @"^(_V_\w+)\s+EQU\s+\(__WORK__\s*\+\s*(\d+)\)", RegexOptions.Multiline))
            cpu.PlaceLabel(m.Groups[1].Value.ToLowerInvariant(), Work + int.Parse(m.Groups[2].Value));

        Assert.Null(cpu.Run(body, "main"));

        // TP 3 は 2 つ (番号 0・1)、TP 5 は左右反転で 1 つ (番号 2)、TP 3 の 2 回目は書かない、TP 1 は番号 3
        Assert.Equal(new[] { (0x3800, 32), (0x3820, 32), (0x3860, 32) }, writes);
        Assert.Equal(new[] { 2 }, flips);
        Assert.Equal(0 * 4, Word(cpu, "_v_r1"));
        Assert.Equal(2 * 4, Word(cpu, "_v_r2"));
        Assert.Equal(0 * 4, Word(cpu, "_v_r3"));
        Assert.Equal(3 * 4, Word(cpu, "_v_r4"));
    }

    private static int Word(MiniZ80 cpu, string label)
    {
        var a = cpu.LabelAddress(label);
        return cpu.Read(a) | cpu.Read(a + 1) << 8;
    }

    private string Compile(string env)
    {
        var path = Path.Combine(_dir, "SPMAN.SL");
        File.WriteAllText(path, Program);
        var paths = new PathResolver(new List<string> { Path.Combine(_repo, "include") }, new List<string> { _repo });
        using var log = new StringWriter();
        var resolution = SlangCompilation.ResolveEnvironment(env, paths, log);
        Assert.True(resolution != null, log.ToString());
        var r = SlangCompilation.CompileFile(path, resolution.Value.Config, paths, new DiagnosticBag(), log);
        Assert.True(r.Ok, log.ToString());
        return r.MainAsm!;
    }

    /// <summary>
    /// 組んだ ASM の関数 1 つ (`名前:` から `_名前_EXIT:` の後の RET まで)。
    /// <see cref="MiniZ80.Routine"/> と同じく、注釈を落として空白を 1 つにし、小文字にする
    /// </summary>
    private static List<string> Function(string asm, string name)
    {
        var lines = asm.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        var start = lines.IndexOf(name + ":");
        Assert.True(start >= 0, $"{name} が無い");
        var body = new List<string>();
        var exit = false;
        for (var i = start; i < lines.Count; i++)
        {
            var l = lines[i];
            var c = l.IndexOf(';');
            if (c >= 0) l = l[..c];
            l = Regex.Replace(l.Trim(), @"\s+", " ").ToLowerInvariant();
            if (l == "") continue;
            body.Add(l);
            if (l == $"_{name.ToLowerInvariant()}_exit:") exit = true;
            if (exit && l == "ret") return body;
        }
        Assert.Fail($"{name} の終わりが無い");
        return body;
    }
}

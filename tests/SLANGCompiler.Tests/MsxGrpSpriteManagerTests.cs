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

    // --- SPMAN_UPDATE: SP_IDX (毎フレーム、普通のスプライトの並びを回す位置) が 0〜SP_LAST_SPRITE − 1 に収まる ---

    private sealed record UpdateFrame(int Idx, int Count, byte[] Sent, int SentFrom);

    /// <summary>
    /// main を動かし、SPMAN_UPDATE のフレームごとに、普通のスプライトを VRAM に送ったときの SP_IDX・数・送った中身を記録する。
    /// memcpy の書く先が SP_BUFFER (256 バイト) の外なら、外に書いた数を数える
    /// </summary>
    private (List<UpdateFrame> Frames, int Outside, int BufStart) RunUpdate(string env, string program, Action<MiniZ80>? setup = null)
    {
        var asm = Compile(env, program);
        var body = new List<string>();
        foreach (var f in new[] { "MAIN", "SPMAN_INIT", "SPMAN_SPRITE_FLUSH", "SPMAN_ALLOC_SPRITE", "SPMAN_ALLOC_FIXED_SPRITE", "SPMAN_UPDATE" })
            body.AddRange(Function(asm, f).Where(l => l != "halt"));   // HALT はフレームを待つだけ
        var mem = new byte[0x10000];
        var frames = new List<UpdateFrame>();
        var outside = 0;
        MiniZ80? cpu = null;
        int bufStart = 0, fixedStart = 0;
        cpu = new MiniZ80(mem)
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
                    case "memcpy":
                        for (var i = 0; i < c.BC; i++)
                        {
                            var to = c.HL + i;
                            if (to < bufStart || to >= bufStart + 256)
                            {
                                if (to < fixedStart || to >= fixedStart + 128) outside++;
                            }
                            c.Write(to, c.Read(c.DE + i));
                        }
                        return true;
                    case "lshifthlde":
                        c.HL = c.HL << c.DE & 0xFFFF;
                        return true;
                    case "msxlib.msx_vwrite_direct":
                        if (c.HL < fixedStart || c.HL >= fixedStart + 128)     // 固定のスプライトの表から送る物は除く
                        {
                            var sent = Enumerable.Range(0, c.BC).Select(i => (byte)c.Read(c.HL + i)).ToArray();
                            frames.Add(new UpdateFrame(Word(c, "_v_sp_idx"), Word(c, "_v_sp_last_sprite"), sent, c.HL));
                        }
                        return true;
                    case "msxlib.msx_vwrite" or "spman_hide_all_sprites":
                        return true;
                }
                return false;
            },
        };
        foreach (Match m in Regex.Matches(asm, @"^(_V_\w+)\s+EQU\s+\(__WORK__\s*\+\s*(\d+)\)", RegexOptions.Multiline))
            cpu.PlaceLabel(m.Groups[1].Value.ToLowerInvariant(), Work + int.Parse(m.Groups[2].Value));
        // SPR_HIDE (CONST の表) は 0xE000 に置く
        cpu.PlaceLabel("_v_spr_hide", 0xE000);
        foreach (var (v, i) in new[] { 208, 0, 0, 0 }.Select((v, i) => (v, i))) mem[0xE000 + i] = (byte)v;
        bufStart = cpu.LabelAddress("_v_sp_buffer");
        fixedStart = cpu.LabelAddress("_v_sp_fixed");
        setup?.Invoke(cpu);
        Assert.Null(cpu.Run(body, "main"));
        return (frames, outside, bufStart);
    }

    /// <summary>普通のスプライト 1 つ・固定 5 つ (合計 6、偶数): 毎フレーム 2 進んで 1 引くだけだと、SP_IDX が増え続ける</summary>
    [Theory]
    [InlineData("msx2")]
    [InlineData("msxlsx")]
    [InlineData("msxrom")]
    public void Update_OneSpriteWithFiveFixed_KeepsIndexInRange(string env)
    {
        const string program = """
            #INCLUDE MSXGRP.LIB
            ARRAY BYTE S[4];
            VAR K, I;
            MAIN()
            {
                SPMAN_INIT();
                FOR K = 1 TO 100 {
                    SPMAN_ALLOC_SPRITE(S);
                    FOR I = 1 TO 5 { SPMAN_ALLOC_FIXED_SPRITE(S); }
                    SPMAN_UPDATE();
                }
            }
            """;
        var (frames, outside, buf) = RunUpdate(env, program);
        Assert.Equal(100, frames.Count);
        foreach (var f in frames)
        {
            Assert.InRange(f.Idx, 0, f.Count - 1);
            Assert.InRange(f.SentFrom, buf, buf + 256 - f.Sent.Length);
        }
        Assert.Equal(0, outside);
    }

    /// <summary>数が減ったとき: 10 個で SP_IDX = 8 になった後、普通 2 個・固定 4 個 (合計 6) にすると、1 回引くだけでは範囲に戻らない</summary>
    [Theory]
    [InlineData("msx2")]
    [InlineData("msxlsx")]
    [InlineData("msxrom")]
    public void Update_FewerSprites_BringsIndexBackInRange(string env)
    {
        const string program = """
            #INCLUDE MSXGRP.LIB
            ARRAY BYTE S[4];
            VAR K, I;
            MAIN()
            {
                SPMAN_INIT();
                FOR K = 1 TO 4 {
                    FOR I = 1 TO 10 { SPMAN_ALLOC_SPRITE(S); }
                    SPMAN_UPDATE();
                }
                FOR K = 1 TO 10 {
                    SPMAN_ALLOC_SPRITE(S);
                    SPMAN_ALLOC_SPRITE(S);
                    FOR I = 1 TO 4 { SPMAN_ALLOC_FIXED_SPRITE(S); }
                    SPMAN_UPDATE();
                }
            }
            """;
        var (frames, outside, buf) = RunUpdate(env, program);
        Assert.Equal(14, frames.Count);
        Assert.Equal(new[] { 2, 4, 6, 8 }, frames.Take(4).Select(f => f.Idx));
        foreach (var f in frames)
        {
            Assert.InRange(f.Idx, 0, f.Count - 1);
            Assert.InRange(f.SentFrom, buf, buf + 256 - f.Sent.Length);
        }
        Assert.Equal(0, outside);
    }

    /// <summary>範囲の中で回るときは今までと同じ: 普通 3 つ・固定 2 つ (合計 5、奇数) は 1 つずつ回り、回した並びの後ろに終わりの印 (208)</summary>
    [Theory]
    [InlineData("msx2")]
    [InlineData("msxlsx")]
    [InlineData("msxrom")]
    public void Update_InRange_RotatesAsBefore(string env)
    {
        const string program = """
            #INCLUDE MSXGRP.LIB
            ARRAY BYTE SA[12];
            ARRAY BYTE F[4];
            VAR K;
            MAIN()
            {
                SPMAN_INIT();
                FOR K = 1 TO 10 {
                    SPMAN_ALLOC_SPRITE(&SA[0]);
                    SPMAN_ALLOC_SPRITE(&SA[4]);
                    SPMAN_ALLOC_SPRITE(&SA[8]);
                    SPMAN_ALLOC_FIXED_SPRITE(F);
                    SPMAN_ALLOC_FIXED_SPRITE(F);
                    SPMAN_UPDATE();
                }
            }
            """;
        var (frames, outside, _) = RunUpdate(env, program, cpu =>
        {
            var sa = cpu.LabelAddress("_v_sa");
            for (var i = 0; i < 12; i++) cpu.Write(sa + i, 0x10 + i);
        });
        Assert.Equal(10, frames.Count);
        Assert.Equal(0, outside);
        for (var k = 0; k < 10; k++)
        {
            var idx = (k + 1) % 3;
            Assert.Equal(idx, frames[k].Idx);
            var expect = new List<byte>();
            for (var j = 0; j < 3; j++) expect.AddRange(Enumerable.Range(0, 4).Select(b => (byte)(0x10 + (idx + j) % 3 * 4 + b)));
            expect.AddRange(new byte[] { 208, 0, 0, 0 });
            Assert.Equal(expect.ToArray(), frames[k].Sent);
        }
    }

    private static int Word(MiniZ80 cpu, string label)
    {
        var a = cpu.LabelAddress(label);
        return cpu.Read(a) | cpu.Read(a + 1) << 8;
    }

    private string Compile(string env, string program = Program)
    {
        var path = Path.Combine(_dir, "SPMAN.SL");
        File.WriteAllText(path, program);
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

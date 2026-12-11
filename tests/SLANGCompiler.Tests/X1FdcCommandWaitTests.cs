using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// x1native のディスクの下回り (runtime/libx1native_slfs.asm・libx1native_hufs.asm・runtime/x1/hufsboot.asm) が、
/// FDC (MB8877) にリストア・シークの命令を書いた後、BUSY が立つまで待ってから終わりを待つこと。
/// 実機の MB8877 は、命令を受けてから BUSY を立てるまでに遅れがある。待たずに状態を見ると、まだ BUSY が 0 なので
/// 終わったと思って先へ進み、続く命令が (BUSY の間に書かれて) 無視される。
/// </summary>
public class X1FdcCommandWaitTests
{
    /// <summary>
    /// FDC のまね (ポート 0FF8H〜0FFCH)。
    /// - 命令を書いてから、CPU が <see cref="DelaySteps"/> 個の命令を動かすまでは、状態は「命令の前の状態で BUSY が 0」に見える
    /// - BUSY の間 (見えない間も) に書かれた命令は無視する (強制割り込み D0H を除く)
    /// - Type I (リストア・シーク) は、BUSY が見えてから <see cref="SeekReads"/> 回状態を読むと終わる
    /// - 読む命令 (80H) は、ヘッドのいるシリンダ・面・セクタ番号から決まる 256 バイトを DRQ で渡す
    /// </summary>
    private sealed class Fdc
    {
        public required Func<long> Steps { get; init; }
        public int DelaySteps { get; init; }
        public int SeekReads { get; init; } = 3;

        public int Head;            // ヘッドのいるシリンダ
        public int TrackReg, SectorReg, DataReg, Side;
        public int Ignored, Commands;
        public readonly List<string> Log = new();

        private int _status;
        private bool _busy;
        private int _cmd;
        private int _target, _left;
        private bool _hidden;
        private long _at;
        private int _before;
        private byte[]? _data;
        private int _pos;

        public static int Pattern(int cyl, int side, int sec, int i) => (cyl * 37 + side * 11 + sec * 5 + i) & 0xFF;

        public void Out(int port, int v)
        {
            switch (port)
            {
                case 0x0FF8:
                    if (_busy && (v & 0xF0) != 0xD0) { Ignored++; Log.Add($"ignored {v:X2}"); return; }
                    Commands++;
                    Log.Add($"cmd {v:X2}");
                    _before = _status;
                    _hidden = DelaySteps > 0;
                    _at = Steps();
                    _cmd = v;
                    if ((v & 0xF0) == 0xD0) { _busy = false; _status &= ~0x03; _hidden = false; return; }
                    if ((v & 0x80) == 0)
                    {
                        _target = (v & 0xF0) == 0x00 ? 0 : DataReg;
                        _left = SeekReads;
                        _busy = true;
                        _status = 0x21;
                    }
                    else
                    {
                        Assert.Equal(0x80, v & 0xE0);   // 読む命令だけ
                        _busy = true;
                        _pos = 0;
                        if (TrackReg != Head) { _data = null; _left = SeekReads; _status = 0x01; }
                        else
                        {
                            var sec = SectorReg - 1;
                            _data = Enumerable.Range(0, 256).Select(i => (byte)Pattern(Head, Side, sec, i)).ToArray();
                            _status = 0x03;
                        }
                    }
                    break;
                case 0x0FF9: TrackReg = v; break;
                case 0x0FFA: SectorReg = v; break;
                case 0x0FFB: DataReg = v; break;
                case 0x0FFC: Side = v >> 4 & 1; break;
                default: throw new Xunit.Sdk.XunitException($"知らないポート {port:X4}");
            }
        }

        public int In(int port)
        {
            switch (port)
            {
                case 0x0FF8:
                    if (_hidden)
                    {
                        if (Steps() - _at < DelaySteps) return _before & ~0x03;
                        _hidden = false;
                    }
                    if (!_busy) return _status;
                    if ((_cmd & 0x80) == 0)
                    {
                        if (--_left >= 0) return _status;
                        Head = _target;
                        TrackReg = _target;
                        _busy = false;
                        _status = 0x20 | (Head == 0 ? 0x04 : 0);
                        return _status;
                    }
                    if (_data == null)
                    {
                        if (--_left >= 0) return _status;
                        _busy = false;
                        _status = 0x10;     // RNF
                        return _status;
                    }
                    if (_pos < 256) return 0x03;
                    _busy = false;
                    _status = 0x00;
                    return _status;
                case 0x0FFB:
                    Assert.True(_busy && _data != null && _pos < 256, "DRQ が無いのにデータを読んだ");
                    return _data![_pos++];
                default: throw new Xunit.Sdk.XunitException($"知らないポート {port:X4}");
            }
        }
    }

    private const int Org = 0x1000;

    private static string SlfsSource() =>
        $" ORG ${Org:X4}\n"
        + string.Concat(new[] { "WAIT_SLFS1", "WAIT_FDC_BUSY_SLFS", "FDC_CMD_SLFS", "FDC_SEEK_SLFS", "FDC_READ_SLFS", "FDC_LOAD_SECTORS_SLFS" }
            .Select(n => Msx2TrampolineTests.Fragment("libx1native_slfs.asm", n)));

    private static string HufsSource() =>
        $" ORG ${Org:X4}\n"
        + string.Concat(new[] { "WAIT_FDC_BUSY_HUFS", "FDC_CMD_HUFS", "FDC_SEEK_HUFS" }
            .Select(n => Msx2TrampolineTests.Fragment("libx1native_hufs.asm", n)));

    private static string LoaderSource() =>
        File.ReadAllText(Path.Combine(TestTools.RepoRoot(), "runtime", "x1", "hufsboot.asm"));

    private static (Z80Bytes Cpu, Fdc Fdc, byte[] Mem) Machine(byte[] bin, int org, int delaySteps)
    {
        var mem = new byte[0x10000];
        bin.CopyTo(mem, org);
        Z80Bytes? cpu = null;
        var fdc = new Fdc { Steps = () => cpu!.Steps, DelaySteps = delaySteps };
        cpu = new Z80Bytes
        {
            Read = a => mem[a & 0xFFFF],
            Write = (a, v) => mem[a & 0xFFFF] = (byte)v,
            In = fdc.In,
            Out = fdc.Out,
            SP = 0xF000,
        };
        return (cpu, fdc, mem);
    }

    // 待ちの遅れ: 0 (今のエミュレーター)・3・6・12 命令 (命令は 4T 以上なので 12 命令は 12µs 以上)。
    // 待ちが無いと、命令を書いてから 2 命令目に状態を読むので、3 以上で BUSY が見えない。
    // 12 命令は、読む命令の後の待ち (WAIT_SLFS1 など、CALL から 17 命令) より短い
    public static readonly TheoryData<int> Delays = new() { 0, 3, 6, 12 };

    [SkippableTheory]
    [MemberData(nameof(Delays))]
    public void SlfsSeek_WaitsUntilSeekEnds(int delay)
    {
        var sym = Msx2TrampolineTests.Assemble("slfs", out var bin, SlfsSource);
        var (cpu, fdc, _) = Machine(bin, Org, delay);
        fdc.Head = 3; fdc.TrackReg = 3;
        cpu.A = 17;
        Assert.Null(cpu.Call(sym["FDC_SEEK_SLFS"]));
        Assert.True(cpu.Z, $"エラーで戻った: A={cpu.A:X2} {string.Join(",", fdc.Log)}");
        Assert.Equal(17, fdc.Head);
        Assert.Equal(0, fdc.Ignored);
        // 戻った後すぐ次の命令を書いても無視されない (シークが終わっている)
        fdc.Out(0x0FF8, 0x02);
        Assert.Equal(0, fdc.Ignored);
    }

    [SkippableTheory]
    [MemberData(nameof(Delays))]
    public void SlfsLoadSectors_AcrossCylinders_ReadsRightData(int delay)
    {
        var sym = Msx2TrampolineTests.Assemble("slfs", out var bin, SlfsSource);
        var (cpu, fdc, mem) = Machine(bin, Org, delay);
        fdc.Head = 0; fdc.TrackReg = 0;
        // シリンダ 1・面 1・セクタ 10 から 40 セクタ (シリンダ 1〜3 にまたがる)
        cpu.A = 40;
        cpu.DE = 1 << 5 | 1 << 4 | 10;
        cpu.HL = 0x8000;
        Assert.Null(cpu.Call(sym["FDC_LOAD_SECTORS_SLFS"]));
        Assert.False(cpu.Cy, $"エラーで戻った: {string.Join(",", fdc.Log)}");
        Assert.Equal(0, fdc.Ignored);
        var idx = 1 << 5 | 1 << 4 | 10;
        for (var n = 0; n < 40; n++, idx++)
        {
            int cyl = idx >> 5, side = idx >> 4 & 1, sec = idx & 15;
            for (var i = 0; i < 256; i++)
                Assert.True(mem[0x8000 + n * 256 + i] == Fdc.Pattern(cyl, side, sec, i),
                    $"{n} 番目のセクタ (C{cyl} H{side} R{sec + 1}) の {i} バイト目が違う");
        }
        Assert.Equal(3, fdc.Head);
    }

    [SkippableTheory]
    [MemberData(nameof(Delays))]
    public void HufsSeek_WaitsUntilSeekEnds(int delay)
    {
        var sym = Msx2TrampolineTests.Assemble("hufs", out var bin, HufsSource);
        var (cpu, fdc, _) = Machine(bin, Org, delay);
        fdc.Head = 3; fdc.TrackReg = 3;
        cpu.A = 17;
        Assert.Null(cpu.Call(sym["FDC_SEEK_HUFS"]));
        Assert.True(cpu.Z, $"エラーで戻った: A={cpu.A:X2} {string.Join(",", fdc.Log)}");
        Assert.Equal(17, fdc.Head);
        Assert.Equal(0, fdc.Ignored);
        fdc.Out(0x0FF8, 0x02);
        Assert.Equal(0, fdc.Ignored);
    }

    [SkippableTheory]
    [MemberData(nameof(Delays))]
    public void LoaderSeek_WaitsUntilSeekEnds(int delay)
    {
        var sym = Msx2TrampolineTests.Assemble("hufsboot", out var bin, LoaderSource);
        var (cpu, fdc, _) = Machine(bin, 0x0100, delay);
        fdc.Head = 3; fdc.TrackReg = 3;
        cpu.A = 17;
        Assert.Null(cpu.Call(sym["FDCSEEK"]));
        Assert.True(cpu.Z, $"エラーで戻った: A={cpu.A:X2} {string.Join(",", fdc.Log)}");
        Assert.Equal(17, fdc.Head);
        Assert.Equal(0, fdc.Ignored);
        fdc.Out(0x0FF8, 0x02);
        Assert.Equal(0, fdc.Ignored);
    }

    /// <summary>
    /// 命令を書く OUT (C),A の直後が LD A,n / DEC A / JR NZ,-3 で、n ≥ 15 (7 + 16n − 5 T ≥ 242T。4MHz で 60µs 以上)
    /// </summary>
    private static void AssertWaitAfterOut(byte[] mem, int at, string what)
    {
        // LD BC,0FF8H / OUT (C),A
        Assert.True(mem[at] == 0x01 && mem[at + 1] == 0xF8 && mem[at + 2] == 0x0F && mem[at + 3] == 0xED && mem[at + 4] == 0x79,
            $"{what}: 頭が LD BC,0FF8H / OUT (C),A でない");
        Assert.True(mem[at + 5] == 0x3E && mem[at + 7] == 0x3D && mem[at + 8] == 0x20 && mem[at + 9] == 0xFD,
            $"{what}: OUT の後が LD A,n / DEC A / JR NZ でない");
        Assert.True(mem[at + 6] >= 15, $"{what}: 待ちが短い (n={mem[at + 6]})");
    }

    [SkippableFact]
    public void CommandRoutines_WaitAtLeast60usAfterOut()
    {
        var s = Msx2TrampolineTests.Assemble("slfs", out var sb, SlfsSource);
        AssertWaitAfterOut(Pad(sb, Org), s["FDC_CMD_SLFS"], "FDC_CMD_SLFS");
        var h = Msx2TrampolineTests.Assemble("hufs", out var hb, HufsSource);
        AssertWaitAfterOut(Pad(hb, Org), h["FDC_CMD_HUFS"], "FDC_CMD_HUFS");
        var l = Msx2TrampolineTests.Assemble("hufsboot", out var lb, LoaderSource);
        AssertWaitAfterOut(Pad(lb, 0x0100), l["FDCCMD"], "hufsboot の FDCCMD");
        // コンパイラが持つローダのバイト列も同じ (HuLoaderTests が全体の一致を見る)
        AssertWaitAfterOut(Pad(SLANGCompiler.SlfsPack.HuLoader.Bytes, 0x0100), l["FDCCMD"], "HuLoader.Bytes の FDCCMD");
    }

    private static byte[] Pad(byte[] bin, int org)
    {
        var mem = new byte[0x10000];
        bin.CopyTo(mem, org);
        return mem;
    }
}

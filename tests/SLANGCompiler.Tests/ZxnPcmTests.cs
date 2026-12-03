using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;
using SkippableFactAttribute = Xunit.SkippableFactAttribute;

namespace SLANGCompiler.Tests;

/// <summary>
/// zxn の PCM_PLAY・PCM_LOOP・PCM_UPDATE・PCM_STOP (libzxn_base.asm)。断片の ASM を小さな Z80 (<see cref="MiniZ80"/>) で
/// 動かし、zxnDMA はポート 6BH に送られたバイトを読み解く模型 (<see cref="Dma"/>) でまねる。DMA は試験が決めた数だけ
/// 1 バイトずつ送る (1 フレームの間に送る分)。DAC (ポート FFDFH) に届いたバイトの並びを、音のデータと比べる。
/// 音のデータは 80H (無音) を含まない並びにして、音の後の 80H と見分ける。
/// Next の部分は NextReg (ポート 243BH・253BH と NEXTREG) と MMU2 (4000H〜5FFFH に 8K のページを写す) をまねる。
/// どの呼び出しでも、次のことも見る:
/// - 戻ったとき、MMU2 と割り込みの状態が呼ぶ前のとおり
/// - MMU2 の窓 (ページ) は、割り込みを止めている間だけ読む。ページには書かない。NEXTREG は割り込みを止めて書く
/// - リング (PCM_BUF)・データの置き場・スタックの外を書かない
/// </summary>
public class ZxnPcmTests
{
    private readonly string _repo = TestTools.RepoRoot();
    private const string RuntimeFile = "libzxn_base.asm";

    private const int Ring = 0xC000, RingSize = 1024;
    private const int DataLow = 0x9000, DataHigh = 0x9200;
    private const int StackLow = 0xDF00, StackTop = 0xE000;
    private const int Mmu2Before = 33;
    private const int Reg08Before = 0xD2;

    private static readonly string[] Fragments =
        { "PCM_CORE", "PCM_PLAY", "PCM_LOOP", "PCM_UPDATE", "PCM_STOP", "DMA_COPY", "DMA_FILL", "ZXN_DMAGO", "SPR_LOAD" };

    /// <summary>音のデータ: 位置ごとに違い、80H を含まない</summary>
    private static byte[] Sound(int len, int seed = 1)
    {
        var d = new byte[len];
        for (var i = 0; i < len; i++)
        {
            var v = (i * 7 + (i >> 8) * 13 + seed) & 0xFF;
            d[i] = (byte)(v == 0x80 ? 0x81 : v);
        }
        return d;
    }

    private static int Prescaler(int hz) => (875000 + hz / 2) / hz;

    // ---- zxnDMA の模型 ----

    /// <summary>
    /// zxnDMA: WR0〜WR6 を読み解き、A→B の転送を 1 バイトずつまねる (長さ = 転送するバイトの数)。
    /// 連続モードで自動の再スタートが無い転送 (DMA_COPY・DMA_FILL・SPR_LOAD) は ENABLE で全部済ませる。
    /// バーストモードは <see cref="Step"/> で試験が決めた数だけ送る。読み出し (BBH・A7H・IN) は、読んだその時の値
    /// </summary>
    private sealed class Dma
    {
        public int AStart, BStart, Length, AStep, BStep, Prescaler, Mode, CurA, CurB, Count;
        public bool AIo, BIo, AToB, AutoRestart, Enabled;
        /// <summary>ブロックの終わりで、番地を頭へ戻すのを次のバイトまで遅らせる (読み出しに「頭 + 長さ」が見える)</summary>
        public bool LazyRestart;
        public int? PrescalerAtLastContinuous;
        public int Writes;
        private bool _restartPending;
        private int _readMask = 0x7F, _readIndex;
        private readonly Queue<Action<int>> _follow = new();
        public required Func<int, int> MemRead;
        public required Action<int, int> MemWrite;
        public required Action<int, int> IoWrite;
        public required Action<string> Fault;

        public void Write(int b)
        {
            Writes++;
            if (_follow.Count > 0) { _follow.Dequeue()(b); return; }
            if ((b & 0x80) == 0)
            {
                if ((b & 3) != 0)
                {
                    // WR0: D2 = A→B、D3〜D6 = A の下位・上位・長さの下位・上位が続く
                    AToB = (b & 4) != 0;
                    if ((b & 0x08) != 0) _follow.Enqueue(v => AStart = (AStart & 0xFF00) | v);
                    if ((b & 0x10) != 0) _follow.Enqueue(v => AStart = (AStart & 0x00FF) | (v << 8));
                    if ((b & 0x20) != 0) _follow.Enqueue(v => Length = (Length & 0xFF00) | v);
                    if ((b & 0x40) != 0) _follow.Enqueue(v => Length = (Length & 0x00FF) | (v << 8));
                    return;
                }
                // WR1 (D2..D0 = 100) は A、WR2 (000) は B: D3 = I/O、D5 D4 = 00 減る・01 増える・1x 固定、D6 = タイミングが続く
                var isA = (b & 7) == 4;
                if ((b & 7) != 4 && (b & 7) != 0) { Fault($"DMA に知らないバイト ${b:X2}"); return; }
                var step = ((b >> 4) & 3) switch { 0 => -1, 1 => 1, _ => 0 };
                if (isA) { AIo = (b & 8) != 0; AStep = step; } else { BIo = (b & 8) != 0; BStep = step; }
                if ((b & 0x40) != 0)
                    _follow.Enqueue(t => { if (!isA && (t & 0x20) != 0) _follow.Enqueue(p => Prescaler = p); });
                return;
            }
            switch (b & 3)
            {
                case 0: // WR3
                    if ((b & 0x08) != 0) _follow.Enqueue(_ => { });
                    if ((b & 0x10) != 0) _follow.Enqueue(_ => { });
                    return;
                case 1: // WR4: D6 D5 = 00 バイト・01 連続・10 バースト、D2・D3 = B の下位・上位が続く
                    Mode = (b >> 5) & 3;
                    if ((b & 0x04) != 0) _follow.Enqueue(v => BStart = (BStart & 0xFF00) | v);
                    if ((b & 0x08) != 0) _follow.Enqueue(v => BStart = (BStart & 0x00FF) | (v << 8));
                    if ((b & 0x10) != 0) _follow.Enqueue(_ => { });
                    return;
                case 2: // WR5: D5 = 自動の再スタート
                    if ((b & 0xC7) != 0x82) { Fault($"DMA に知らないバイト ${b:X2}"); return; }
                    AutoRestart = (b & 0x20) != 0;
                    return;
            }
            switch (b)
            {
                case 0xC3: Prescaler = 0; AutoRestart = false; _readMask = 0x7F; Enabled = false; return; // RESET
                case 0xCF: CurA = AStart; CurB = BStart; Count = 0; _restartPending = false; return;     // LOAD
                case 0x87: Enable(); return;
                case 0x83: Enabled = false; return;
                case 0xBB: _follow.Enqueue(v => _readMask = v & 0x7F); return;
                case 0xA7: _readIndex = 0; return;
                default: Fault($"DMA に知らない命令 ${b:X2}"); return;
            }
        }

        private void Enable()
        {
            if (!AToB) { Fault("DMA の向きが B→A"); return; }
            Enabled = true;
            if (Mode == 1 && !AutoRestart)
            {
                PrescalerAtLastContinuous = Prescaler;
                while (Enabled) Step(1);
            }
        }

        /// <summary>n バイト送る (止まっていれば送らない)</summary>
        public void Step(int n)
        {
            for (var i = 0; i < n && Enabled; i++)
            {
                if (_restartPending) { CurA = AStart; CurB = BStart; Count = 0; _restartPending = false; }
                if (AIo) { Fault("DMA が I/O から読む"); return; }
                var v = MemRead(CurA);
                if (BIo) IoWrite(CurB, v); else MemWrite(CurB, v);
                CurA = (CurA + AStep) & 0xFFFF;
                CurB = (CurB + BStep) & 0xFFFF;
                if (++Count == Length)
                {
                    if (!AutoRestart) Enabled = false;
                    else if (LazyRestart) _restartPending = true;
                    else { CurA = AStart; CurB = BStart; Count = 0; }
                }
            }
        }

        /// <summary>IN (6BH): 読むマスクの順に、状態・数・A・B を 1 バイトずつ</summary>
        public int Read()
        {
            var items = Enumerable.Range(0, 7).Where(k => (_readMask & (1 << k)) != 0).ToList();
            if (items.Count == 0) { Fault("DMA の読むマスクが 0"); return 0; }
            var k = items[_readIndex++ % items.Count];
            return k switch
            {
                0 => Enabled ? 0x1A : 0x3A,
                1 => Count & 0xFF, 2 => Count >> 8,
                3 => CurA & 0xFF, 4 => CurA >> 8,
                5 => CurB & 0xFF, _ => CurB >> 8,
            };
        }
    }

    // ---- Next ----

    private sealed class Next
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly Dictionary<int, byte[]> Pages = new();
        public readonly int[] Reg = new int[256];
        public readonly List<string> Faults = new();
        /// <summary>DMA が DAC に送ったバイト (CPU の OUT は入れない)</summary>
        public readonly List<byte> Dac = new();
        /// <summary>DAC が今出している値 (DMA と CPU の OUT の、最後に書いた物)</summary>
        public int DacValue = -1;
        public readonly MiniZ80 Cpu;
        public readonly Dma Dma;
        /// <summary>PCM_UPDATE の中の何回目の IN (6BH) か (1 から) を受け取り、その前に DMA を進めるなどする</summary>
        public Action<int>? BeforeDmaIn;
        private readonly List<string> _body;
        private int _sel, _dmaIns;

        public Next(List<string> body, Func<bool>? ldAiMisses = null)
        {
            _body = body;
            Reg[0x52] = Mmu2Before;
            Reg[0x08] = Reg08Before;
            Pages[Mmu2Before] = Enumerable.Repeat((byte)0x33, 0x2000).ToArray();
            Dma = new Dma
            {
                MemRead = a => Mem[a],
                MemWrite = (a, v) => Mem[a] = (byte)v,
                IoWrite = (port, v) =>
                {
                    if (port == 0xFFDF) { Dac.Add((byte)v); DacValue = v; }
                    else if (port != 0x005B) Faults.Add($"DMA が I/O ${port:X4} に書いた");
                },
                Fault = Faults.Add,
            };
            Cpu = new MiniZ80(Mem)
            {
                LabelBase = DataLow,
                MaxSteps = 2_000_000,
                RunOtir = true,
                Map = MapAddress,
                JumpAliases = new() { ["pcm_core+26"] = ".pcm_core.update", ["pcm_core+3"] = ".pcm_core.stop" },
                OnNextReg = (reg, a) =>
                {
                    if (Cpu!.Iff) Faults.Add($"割り込みを許したまま NEXTREG ${reg:X2} を書いた");
                    Reg[reg] = a;
                },
                OnOut = (port, a) =>
                {
                    if (port == 0x243B) _sel = a;
                    else if (port == 0x253B) Reg[_sel] = a;
                    else if ((port & 0xFF) == 0x6B) Dma!.Write(a);
                    else if (port == 0xFFDF) DacValue = a;
                    else if (port != 0x303B) Faults.Add($"OUT (${port:X4})");
                },
                OnIn = port =>
                {
                    if (port == 0x253B) return Reg[_sel];
                    if ((port & 0xFF) == 0x6B)
                    {
                        BeforeDmaIn?.Invoke(++_dmaIns);
                        return Dma!.Read();
                    }
                    Faults.Add($"IN (${port:X4})");
                    return 0;
                },
                LdAiMissesIff = ldAiMisses,
            };
            Cpu.PlaceLabel("pcm_buf", Ring);
            Cpu.Iff = true;
        }

        private (byte[], int) MapAddress(int a, bool write)
        {
            if (a >= 0x4000 && a < 0x6000)
            {
                var page = Reg[0x52];
                if (Cpu.Iff) Faults.Add($"割り込みを許したまま ページ {page} を{(write ? "書いた" : "読んだ")}");
                if (write) Faults.Add($"ページ {page} を書いた");
                if (!Pages.TryGetValue(page, out var mem))
                {
                    Faults.Add($"用意していないページ {page} を読んだ");
                    return (new byte[0x2000], a - 0x4000);
                }
                return (mem, a - 0x4000);
            }
            if (write && !(a >= DataLow && a < DataHigh) && !(a >= Ring && a < Ring + RingSize) && !(a >= StackLow && a < StackTop)
                && !(a >= 0xA000 && a < 0xA400)) // DMA_COPY・DMA_FILL の先 (試験で使う所)
                Faults.Add($"${a:X4} を書いた");
            return (Mem, a);
        }

        /// <summary>ページ page の頭から、データを続けて置く (8K を越えた分は次のページへ)</summary>
        public void PutSound(int page, byte[] data, int offset = 0)
        {
            for (var i = 0; i < data.Length; i++)
            {
                var at = offset + i;
                var p = page + at / 0x2000;
                if (!Pages.TryGetValue(p, out var mem)) Pages[p] = mem = Enumerable.Repeat((byte)0x80, 0x2000).ToArray();
                mem[at % 0x2000] = data[i];
            }
        }

        /// <summary>断片を呼ぶ。値 (HL) を返す。MMU2・割り込みの状態が元のままで、おかしな事が無いことを見る</summary>
        public int Call(string name, int hl = 0, int de = 0, int bc = 0)
        {
            var iff = Cpu.Iff;
            var mmu2 = Reg[0x52];
            _dmaIns = 0;
            Cpu.SP = StackTop;
            Cpu.HL = hl; Cpu.DE = de; Cpu.BC = bc; Cpu.A = 0x55;
            var what = $"{name}({hl}, {de}, {bc})";
            Assert.Null(Cpu.Run(_body, name.ToLowerInvariant()));
            Assert.True(Faults.Count == 0, $"{what}: {string.Join(" / ", Faults.Distinct().Take(5))}");
            Assert.True(Reg[0x52] == mmu2, $"{what}: MMU2 が {Reg[0x52]} (呼ぶ前は {mmu2})");
            Assert.True(Cpu.Iff == iff, $"{what}: 割り込みの状態が {Cpu.Iff} (呼ぶ前は {iff})");
            return Cpu.HL;
        }
    }

    private Next NewNext(Func<bool>? ldAiMisses = null) =>
        new(MiniZ80.Fragments(_repo, RuntimeFile, Fragments), ldAiMisses);

    /// <summary>
    /// 1 フレームに perFrame バイトを DMA が送り、その後 PCM_UPDATE を呼ぶ。値が 0 になるまで (多くても maxFrames)。
    /// 値は「DAC に音の最後のバイトがまだ届いていなければ 1」と同じであることを見る
    /// </summary>
    private static void PlayToEnd(Next nx, int len, int perFrame, int maxFrames = 2000)
    {
        for (var f = 0; f < maxFrames; f++)
        {
            nx.Dma.Step(perFrame);
            var sent = nx.Dac.Count;
            var r = nx.Call("PCM_UPDATE");
            Assert.True(r == (sent < len ? 1 : 0), $"フレーム {f}: DAC に {sent} バイト (音は {len}) で PCM_UPDATE() = {r}");
            if (r == 0)
            {
                Assert.False(nx.Dma.Enabled, "止めた後も DMA が動いている");
                Assert.Equal(0, nx.Dma.Prescaler);
                Assert.True(nx.DacValue == 0x80, $"止めた後の DAC が ${nx.DacValue:X2}");
                return;
            }
        }
        throw new Xunit.Sdk.XunitException("止まらない");
    }

    /// <summary>DAC の並びが、音 → 80H だけ</summary>
    private static void AssertOnce(IList<byte> dac, byte[] data, string what)
    {
        Assert.True(dac.Count >= data.Length, $"{what}: DAC に {dac.Count} バイト (音は {data.Length})");
        for (var i = 0; i < data.Length; i++)
            if (dac[i] != data[i]) Assert.Fail($"{what}: DAC の {i} バイト目が ${dac[i]:X2} (音は ${data[i]:X2})");
        for (var i = data.Length; i < dac.Count; i++)
            if (dac[i] != 0x80) Assert.Fail($"{what}: 音の後の {i} バイト目が ${dac[i]:X2}");
    }

    // ---- 1 回鳴らす ----

    [Theory]
    [InlineData(40, 1, 11025)]
    [InlineData(40, 1023, 11025)]
    [InlineData(40, 1024, 11025)]
    [InlineData(40, 1025, 11025)]
    [InlineData(41, 8191, 8000)]
    [InlineData(41, 8192, 31250)]
    [InlineData(42, 8193, 31250)]
    [InlineData(43, 20000, 22050)]
    [InlineData(255, 8192, 3432)]  // いちばん後ろのページ
    [InlineData(254, 16384, 11025)]
    public void Play_SendsTheSoundThenSilenceAndStops(int page, int len, int hz)
    {
        var nx = NewNext();
        var data = Sound(len);
        nx.PutSound(page, data);
        nx.Call("PCM_PLAY", page, len, hz);
        Assert.True(nx.Dma.Enabled);
        Assert.Equal(Prescaler(hz), nx.Dma.Prescaler);
        Assert.Equal(Reg08Before | 0x08, nx.Reg[0x08]); // DAC の bit 3 だけを立てる
        Assert.Equal(0xFFDF, nx.Dma.BStart);
        PlayToEnd(nx, len, Math.Max(1, hz / 50));
        AssertOnce(nx.Dac, data, $"PCM_PLAY({page}, {len}, {hz})");
        Assert.True(nx.Dac.Count < len + RingSize + hz / 50, "止まるのが遅い");

        // 続けて別の音も鳴らせる
        var data2 = Sound(3000, 5);
        nx.PutSound(50, data2);
        nx.Dac.Clear();
        nx.Call("PCM_PLAY", 50, 3000, 8000);
        PlayToEnd(nx, 3000, 160);
        AssertOnce(nx.Dac, data2, "2 つ目の音");
    }

    [Theory]
    [InlineData(37)]
    [InlineData(1)]
    [InlineData(600)]
    [InlineData(1023)]
    [InlineData(250)]   // 5000 を割り切る: 最後のバイトがフレームの最後に送られ、その後に 80H が 1 つも届かないまま止める
    [InlineData(1000)]
    public void Play_StopsRightAfterTheLastByte_WhateverTheFrameSize(int perFrame)
    {
        var nx = NewNext();
        var data = Sound(5000);
        nx.PutSound(40, data);
        nx.Call("PCM_PLAY", 40, 5000, 11025);
        PlayToEnd(nx, 5000, perFrame, 10000);
        AssertOnce(nx.Dac, data, $"1 フレーム {perFrame} バイト");
        Assert.True(nx.Dac.Count < 5000 + perFrame, "最後のバイトの後のフレームで止まっていない");
    }

    [Fact]
    public void Play_WhilePlaying_StartsTheNewSoundFromItsHead()
    {
        var nx = NewNext();
        var a = Sound(9000, 1);
        var b = Sound(2000, 9);
        nx.PutSound(40, a);
        nx.PutSound(45, b);
        nx.Call("PCM_PLAY", 40, 9000, 11025);
        for (var f = 0; f < 5; f++) { nx.Dma.Step(220); Assert.Equal(1, nx.Call("PCM_UPDATE")); }
        var before = nx.Dac.ToList();
        nx.Dac.Clear();
        nx.Call("PCM_PLAY", 45, 2000, 11025);
        PlayToEnd(nx, 2000, 220);
        Assert.Equal(a.Take(before.Count), before);
        AssertOnce(nx.Dac, b, "鳴っている間の PCM_PLAY");
    }

    // ---- 繰り返す ----

    [Theory]
    [InlineData(40, 256, 31250, 625)]
    [InlineData(40, 257, 31250, 625)]   // リングを割り切らない
    [InlineData(40, 300, 11025, 220)]
    [InlineData(41, 9000, 11025, 220)]  // 2 ページにまたがる (2 周目からリングの終わりとページの終わりがずれる)
    [InlineData(42, 8192, 8000, 160)]
    public void Loop_RepeatsWithoutGaps_UntilStop(int page, int len, int hz, int perFrame)
    {
        var nx = NewNext();
        var data = Sound(len);
        nx.PutSound(page, data);
        nx.Call("PCM_LOOP", page, len, hz);
        Assert.Equal(Prescaler(hz), nx.Dma.Prescaler);
        var frames = Math.Max(40, 3 * len / perFrame);
        for (var f = 0; f < frames; f++)
        {
            nx.Dma.Step(perFrame);
            Assert.Equal(1, nx.Call("PCM_UPDATE"));
        }
        for (var i = 0; i < nx.Dac.Count; i++)
            if (nx.Dac[i] != data[i % len]) Assert.Fail($"PCM_LOOP({page}, {len}, {hz}): DAC の {i} バイト目が ${nx.Dac[i]:X2} (音は ${data[i % len]:X2})");
        Assert.True(nx.Dac.Count > 2 * len);

        Assert.NotEqual(0x80, nx.DacValue);
        Assert.Equal(0, nx.Call("PCM_STOP"));
        Assert.False(nx.Dma.Enabled);
        Assert.Equal(0, nx.Dma.Prescaler);
        Assert.Equal(0x80, nx.DacValue); // 止めた所の値を残さない
        var n = nx.Dac.Count;
        nx.Dma.Step(1000);
        Assert.Equal(n, nx.Dac.Count);
        Assert.Equal(0, nx.Call("PCM_UPDATE"));
    }

    // ---- 速さ ----

    public static IEnumerable<object[]> HzCases()
    {
        var set = new SortedSet<int> { 3432, 3438, 8000, 11025, 22050, 30701, 31250 };
        // プリスケーラが変わる境目とその手前 (四捨五入の境目)
        for (var hz = 3433; hz <= 31250; hz++)
            if (Prescaler(hz) != Prescaler(hz - 1)) { set.Add(hz); set.Add(hz - 1); }
        return set.Select(h => new object[] { h });
    }

    [Fact]
    public void Prescaler_IsRoundedDivision_ForEveryBoundary()
    {
        var nx = NewNext();
        nx.PutSound(40, Sound(1024));
        foreach (var c in HzCases())
        {
            var hz = (int)c[0];
            nx.Call("PCM_PLAY", 40, 1024, hz);
            Assert.True(nx.Dma.Prescaler == Prescaler(hz), $"{hz}Hz: プリスケーラ {nx.Dma.Prescaler} (期待 {Prescaler(hz)})");
        }
        Assert.Equal(255, Prescaler(3432));
        Assert.Equal(28, Prescaler(31250));
        Assert.Equal(29, Prescaler(30701));
    }

    // ---- おかしい引数 ----

    public static IEnumerable<object[]> BadArgs() => new[]
    {
        new object[] { "PCM_PLAY", 40, 0, 11025 },
        new object[] { "PCM_PLAY", 40, 100, 3431 },
        new object[] { "PCM_PLAY", 40, 100, 31251 },
        new object[] { "PCM_PLAY", 40, 100, 0 },
        new object[] { "PCM_PLAY", 40, 100, 65535 },
        new object[] { "PCM_PLAY", 256, 100, 11025 },
        new object[] { "PCM_PLAY", 65535, 100, 11025 },  // -1
        new object[] { "PCM_PLAY", 255, 8193, 11025 },   // 最後のバイトのページが 256
        new object[] { "PCM_PLAY", 254, 16385, 11025 },
        new object[] { "PCM_LOOP", 40, 0, 11025 },
        new object[] { "PCM_LOOP", 40, 255, 11025 },     // 繰り返す音は 256 バイト以上
        new object[] { "PCM_LOOP", 40, 3, 11025 },
        new object[] { "PCM_LOOP", 40, 1, 11025 },
        new object[] { "PCM_LOOP", 40, 300, 3431 },
        new object[] { "PCM_LOOP", 40, 300, 31251 },
        new object[] { "PCM_LOOP", 256, 300, 11025 },
        new object[] { "PCM_LOOP", 255, 8193, 11025 },
    };

    [Theory]
    [MemberData(nameof(BadArgs))]
    public void BadArguments_DoNothing_AndKeepThePlayingSound(string name, int page, int len, int hz)
    {
        // 鳴っていないとき: DMA に 1 バイトも送らない
        var nx = NewNext();
        nx.Call(name, page, len, hz);
        Assert.Equal(0, nx.Dma.Writes);
        Assert.Equal(Reg08Before, nx.Reg[0x08]);
        Assert.Equal(0, nx.Call("PCM_UPDATE"));
        Assert.Equal(0, nx.Dma.Writes);

        // 鳴っているとき: 前の音がそのまま最後まで鳴る
        var data = Sound(4000);
        nx.PutSound(40, data);
        nx.Call("PCM_PLAY", 40, 4000, 11025);
        nx.Dma.Step(220);
        Assert.Equal(1, nx.Call("PCM_UPDATE"));
        var writes = nx.Dma.Writes;
        nx.Call(name, page, len, hz);
        Assert.Equal(writes, nx.Dma.Writes);
        PlayToEnd(nx, 4000, 220);
        AssertOnce(nx.Dac, data, $"{name}({page}, {len}, {hz}) の後");
    }

    [Fact]
    public void GoodArguments_Control_Play()
    {
        // 上の対照: 範囲の端の正しい呼び出しでは鳴らす
        foreach (var (name, page, len, hz) in new[]
                 { ("PCM_PLAY", 40, 1, 3432), ("PCM_PLAY", 40, 1, 31250), ("PCM_PLAY", 255, 8192, 11025), ("PCM_LOOP", 40, 256, 11025) })
        {
            var nx = NewNext();
            nx.PutSound(page, Sound(len));
            nx.Call(name, page, len, hz);
            Assert.True(nx.Dma.Enabled, $"{name}({page}, {len}, {hz}) で鳴らない");
        }
    }

    // ---- 割り込み ----

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InterruptState_IsKept(bool iff)
    {
        var nx = NewNext();
        var data = Sound(3000);
        nx.PutSound(40, data);
        nx.Cpu.Iff = iff;
        nx.Call("PCM_PLAY", 40, 3000, 11025);
        PlayToEnd(nx, 3000, 220);
        AssertOnce(nx.Dac, data, $"割り込み {(iff ? "許す" : "止める")}");
    }

    [Fact]
    public void LdAiMisread_KeepsInterruptsEnabled()
    {
        // 1 回目の LD A,I が P/V を 0 と読んでも (NMOS の Z80)、割り込みを許したまま戻る (Call が見る)
        var first = true;
        var nx = NewNext(() => { var m = first; first = false; return m; });
        nx.PutSound(40, Sound(2000));
        nx.Call("PCM_PLAY", 40, 2000, 11025);
        Assert.True(nx.Cpu.Iff);
    }

    // ---- ほかの関数が DMA を使った ----

    [Theory]
    [InlineData("DMA_COPY_FROM_RING")]
    [InlineData("DMA_COPY")]
    [InlineData("DMA_FILL")]
    [InlineData("SPR_LOAD")]
    public void OtherDmaUse_StopsThePcm(string what)
    {
        var nx = NewNext();
        nx.PutSound(40, Sound(9000));
        nx.Call("PCM_PLAY", 40, 9000, 11025);
        for (var f = 0; f < 3; f++) { nx.Dma.Step(220); Assert.Equal(1, nx.Call("PCM_UPDATE")); }
        switch (what)
        {
            case "DMA_COPY_FROM_RING": nx.Call("DMA_COPY", 0xA000, Ring + 0x100, 0x100); break; // ポート A の終わりはリングの中
            case "DMA_COPY": nx.Call("DMA_COPY", 0xA000, 0x8000, 0x100); break;
            case "DMA_FILL": nx.Call("DMA_FILL", 0xA000, 0x55, 0x100); break;
            case "SPR_LOAD": nx.Call("SPR_LOAD", 0, 0x8000, 0x100); break;
        }
        var n = nx.Dac.Count;
        Assert.Equal(0, nx.Call("PCM_UPDATE"));
        Assert.Equal(0x80, nx.DacValue);
        nx.Dma.Step(1000);
        Assert.Equal(n, nx.Dac.Count);
    }

    [Fact]
    public void SprLoad_AfterPcm_ResetsThePrescaler()
    {
        // PCM のプリスケーラが残ったまま連続の転送をすると、1 バイトごとにその時間を待つ
        var nx = NewNext();
        nx.PutSound(40, Sound(9000));
        nx.Call("PCM_PLAY", 40, 9000, 11025);
        nx.Dma.Step(220);
        nx.Call("SPR_LOAD", 0, 0x8000, 0x4000);
        Assert.Equal(0, nx.Dma.PrescalerAtLastContinuous);
    }

    // ---- DMA の番地を読む間に DMA が進む ----

    [Theory]
    [InlineData(0x0FF, 1, false)]  // 下位の繰り上がり (C0FFH → C100H) の所
    [InlineData(0x0FF, 2, false)]
    [InlineData(0x0FF, 3, false)]
    [InlineData(0x0FF, 4, false)]
    [InlineData(0x0FF, 5, false)]
    [InlineData(0x0FF, 6, false)]
    [InlineData(0x0FF, 7, false)]
    [InlineData(0x3FF, 1, false)]  // リングの終わり (C3FFH → C000H) の所
    [InlineData(0x3FF, 2, false)]
    [InlineData(0x3FF, 3, false)]
    [InlineData(0x3FF, 4, false)]
    [InlineData(0x3FF, 5, false)]
    [InlineData(0x3FF, 6, false)]
    [InlineData(0x3FF, 7, false)]
    [InlineData(0x3FF, 2, true)]   // 頭へ戻るのを次のバイトまで遅らせる DMA (C400H が見える)
    [InlineData(0x3FF, 6, true)]
    [InlineData(0x400, 1, true)]
    public void AddressRead_WhileTheDmaMoves_KeepsTheOrder(int before, int atIn, bool lazy)
    {
        var nx = NewNext();
        nx.Dma.LazyRestart = lazy;
        var data = Sound(20000);
        nx.PutSound(40, data);
        nx.Call("PCM_PLAY", 40, 20000, 31250);
        // 前の PCM_UPDATE からリング 1 周 (1,024 バイト) は進めない (1 フレームに 1 回呼ぶ前提)
        if (before > 0x200)
        {
            nx.Dma.Step(0x200);
            Assert.Equal(1, nx.Call("PCM_UPDATE"));
            before -= 0x200;
        }
        nx.Dma.Step(before);
        nx.BeforeDmaIn = k => { if (k == atIn) nx.Dma.Step(1); };
        Assert.Equal(1, nx.Call("PCM_UPDATE"));
        nx.BeforeDmaIn = null;
        PlayToEnd(nx, 20000, 600);
        AssertOnce(nx.Dac, data, $"{before:X3} バイトの後、{atIn} 回目の IN の前に進む");
    }

    // ---- 組み込み ----

    [SkippableFact]
    public void EntryOffsets_And_Linking()
    {
        var asmTool = Path.Combine(_repo, "tools", OperatingSystem.IsWindows() ? "AILZ80ASM.exe" : "AILZ80ASM");
        Skip.IfNot(File.Exists(asmTool), "AILZ80ASM がない");

        var plain = Compile("PLAIN", "MAIN() BEGIN PRINT(\"A\"); END;\n");
        Assert.DoesNotContain("PCM_CORE", plain);
        Assert.DoesNotContain("PCM_BUF", plain);

        foreach (var f in new[] { "PCM_STOP()", "PCM_UPDATE()", "PCM_PLAY(40, 100, 11025)", "PCM_LOOP(40, 300, 11025)" })
        {
            var one = Compile("ONE", $"VAR V;\nMAIN() BEGIN V = {f}; END;\n");
            Assert.Contains("PCM_CORE:", one);
            Assert.Contains("PCM_BUF EQU", one);
        }

        // PCM_UPDATE・PCM_STOP は PCM_CORE+26・+3 へ飛ぶ: そこが .update・.stop であること
        var all = Compile("ALL", "VAR V;\nMAIN() BEGIN PCM_PLAY(40, 100, 11025); PCM_LOOP(40, 300, 11025); V = PCM_UPDATE(); PCM_STOP(); END;\n");
        var dir = Path.Combine(Path.GetTempPath(), $"slang_pcm_{Environment.ProcessId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var asm = Path.Combine(dir, "ALL.ASM");
            var lst = Path.Combine(dir, "ALL.LST");
            File.WriteAllText(asm, all);
            var (rc, log) = RunTool(asmTool, dir, "-i", asm, "-o", lst, "-om", "lst", "-f");
            Assert.True(rc == 0 && File.Exists(lst), log);
            var lines = File.ReadAllLines(lst);
            var from = Array.FindIndex(lines, x => Regex.IsMatch(x, @"\sPCM_CORE:\s*$"));
            Assert.True(from >= 0, "リストに PCM_CORE が無い");
            int Addr(string pattern)
            {
                var l = lines.Skip(from).First(x => Regex.IsMatch(x, pattern));
                return Convert.ToInt32(Regex.Match(l, @"^\s*(?:[0-9A-F]{6}\s+)?([0-9A-F]{4})\s").Groups[1].Value, 16);
            }
            var core = Addr(@"\sPCM_CORE:\s*$");
            Assert.Equal(core + 3, Addr(@"^\s*[0-9A-F]{4}\s+\.stop\b"));
            Assert.Equal(core + 26, Addr(@"^\s*[0-9A-F]{4}\s+\.update\b"));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private string Compile(string name, string source)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"slang_pcm_{Environment.ProcessId}_{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var sl = Path.Combine(dir, name + ".SL");
            var asmPath = Path.ChangeExtension(sl, ".ASM");
            File.WriteAllText(sl, source);
            var (rc, log) = RunTool(TestTools.SlangcPath, _repo, "-E", "zxn", sl, "-o", asmPath);
            Assert.True(rc == 0, log);
            return File.ReadAllText(asmPath);
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static (int, string) RunTool(string exe, string cwd, params string[] args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = cwd,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var proc = Process.Start(psi)!;
        var so = proc.StandardOutput.ReadToEndAsync();
        var se = proc.StandardError.ReadToEndAsync();
        Assert.True(proc.WaitForExit(180_000), $"{Path.GetFileName(exe)} timed out");
        return (proc.ExitCode, so.Result + "\n" + se.Result);
    }
}

using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// zxn の INKEY (runtime/libzxn_input.asm) を、時間 (画面のライン) が進む模型の上で <see cref="MiniZ80"/> で動かす。
/// - INKEY(1) 以上: 押されたキーを返す。押し続けると 25 フレーム後にもう一度、その後は 3 フレームごとに返す
///   (キーのくり返し)。1 回の短い押しでは 1 回しか返らない。離せばくり返しは止まり、次の押しを待つ
/// - INKEY(0): 待たずに今のキーを返す。押しっぱなしなら呼ぶたびに同じ字。GETC を 1 回だけ呼び、NextReg に触らない
/// 模型: 時間の単位は画面の 1 ライン。GETC は今押されているキーを返し、時間を <see cref="Bench.GetcLines"/> 進める。
/// NextReg 1EH (bit 0 = ラインの上位)・1FH (下位) は今のラインを返し、IN のたびに時間を <see cref="Bench.InLines"/> 進める。
/// 1 フレームは <see cref="Bench.FrameLines"/> ライン (50Hz は 311、60Hz は 264)。
/// 素の Spectrum (zxs) は、フレームの目盛りが ZXN_FRAMETICK__ZXS (CPU の待ち) に差し替わる。その模型では時間の単位が
/// T ステートで、GETC は GETC__NOROM の約 2,300 T、待ちのループは 1 回り 26 T 進め、ポートには触らない
/// </summary>
public class ZxnInkeyTests
{
    private readonly string _repo = TestTools.RepoRoot();

    private const int X = 'x', Y = 'y';

    private sealed class Bench
    {
        public int FrameLines = 311;
        public int GetcLines = 5;
        public int InLines;
        public long T;
        public int GetcCalls, PortWrites;
        private int _sel = -1;
        private readonly List<(long From, long To, int Key)> _presses = new();
        public readonly MiniZ80 Cpu;
        private readonly List<string> _body;

        public Bench(string repo, bool zxs = false)
        {
            _body = MiniZ80.Fragments(repo, "libzxn_input.asm", "INKEY");
            if (zxs)
            {
                // ZXN_FRAMETICK を ZXN_FRAMETICK__ZXS の中身にする (zxs.env の variants と同じ)
                var tick = MiniZ80.Fragments(repo, "libzxs.asm", "ZXN_FRAMETICK__ZXS");
                tick[0] = "zxn_frametick:";
                _body.AddRange(tick);
                FrameLines = 69888;
                GetcLines = 2300;
            }
            else
            {
                _body.AddRange(MiniZ80.Fragments(repo, "libzxn_input.asm", "ZXN_FRAMETICK"));
            }
            Cpu = new MiniZ80(new byte[0x10000])
            {
                MaxSteps = 20_000_000,
                OnCall = (name, c) => name == "getc" && Getc(c),
                OnOut = zxs ? (_, _) => Assert.Fail("zxs で OUT") : Out,
                OnIn = zxs ? _ => throw new Xunit.Sdk.XunitException("zxs で IN") : In,
                OnLabel = zxs ? l => { if (l == ".zxn_frametick__zxs.wait") T += 26; } : null,
            };
        }

        /// <summary>key を、フレーム from から frames フレームの間押す</summary>
        public void Press(int key, double from, double frames) =>
            _presses.Add(((long)(from * FrameLines), (long)((from + frames) * FrameLines), key));

        public double Frame => (double)T / FrameLines;

        private int KeyNow()
        {
            foreach (var p in _presses)
                if (T >= p.From && T < p.To) return p.Key;
            return 0;
        }

        private bool Getc(MiniZ80 cpu)
        {
            var a = KeyNow();
            GetcCalls++;
            T += GetcLines;
            cpu.A = a; cpu.L = a; cpu.H = 0;
            return true;
        }

        private void Out(int port, int a)
        {
            Assert.True(port == 0x243B, $"OUT (${port:X4})");
            PortWrites++;
            _sel = a;
        }

        private int In(int port)
        {
            Assert.True(port == 0x253B, $"IN (${port:X4})");
            var line = (int)(T % FrameLines);
            T += InLines;
            return _sel switch
            {
                0x1E => line >> 8,
                0x1F => line & 0xFF,
                _ => throw new Xunit.Sdk.XunitException($"NextReg ${_sel:X2} を読んだ"),
            };
        }

        /// <summary>INKEY(n) を呼んで、返した値 (HL)</summary>
        public int Inkey(int n)
        {
            Cpu.HL = n;
            Cpu.SP = 0xFF00;
            Assert.Null(Cpu.Run(_body, "inkey"));
            return Cpu.HL;
        }
    }

    public static IEnumerable<object[]> Modes()
    {
        foreach (var n in new[] { 1, 2, 255 })
            foreach (var lines in new[] { 311, 264 })
                yield return new object[] { n, lines };
    }

    [Theory]
    [MemberData(nameof(Modes))]
    public void Inkey1_HeldKey_RepeatsAfter25FramesThenEvery3(int n, int frameLines)
    {
        var b = new Bench(_repo) { FrameLines = frameLines };
        b.Press(X, 10, 100);           // フレーム 10 から 110 まで x
        b.Press(Y, 130, 5);            // 離した後、フレーム 130 に y

        Assert.Equal(X, b.Inkey(n));   // 押されたとき
        var first = b.Frame;
        Assert.InRange(first, 10, 10.1);

        var times = new List<double>();
        while (true)
        {
            var k = b.Inkey(n);
            if (k != X) { Assert.Equal(Y, k); break; }
            times.Add(b.Frame);
        }
        // 離した後は x を返さず、y が押されたときに y
        Assert.InRange(b.Frame, 130, 130.1);
        // (返る時刻は、キーを読んだ GETC の分 (5 ライン) だけ後になる)
        Assert.All(times, t => Assert.True(t < 110.05, $"離した後 (フレーム {t:F2}) に x が返った"));

        // 2 つ目は 25 フレーム後 (呼んでからラインが 25 回戻る間)、その後は 3 フレームごと
        Assert.InRange(times[0] - first, 24, 25.1);
        for (var i = 1; i < times.Count; i++)
            Assert.InRange(times[i] - times[i - 1], 2, 3.1);
        // 押していた 100 フレームの間に、1 + 1 + (100 - 25) / 3 ほど
        Assert.InRange(times.Count, 24, 27);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(255)]
    public void Inkey1_OneShortPress_ReturnsOnce(int n)
    {
        // 0.1 秒 (5 フレーム) の 1 回の押しの後、2 つ目の INKEY(1) は次の押しまで返らない
        var b = new Bench(_repo);
        b.Press(X, 2, 5);
        b.Press(Y, 40, 5);
        Assert.Equal(X, b.Inkey(n));
        Assert.InRange(b.Frame, 2, 2.1);
        Assert.Equal(Y, b.Inkey(n));
        Assert.InRange(b.Frame, 40, 40.1);
    }

    [Fact]
    public void Inkey1_NoKeyHeld_ReturnsThePressAtOnce()
    {
        var b = new Bench(_repo);
        b.Press(X, 3, 2);
        Assert.Equal(X, b.Inkey(1));
        Assert.InRange(b.Frame, 3, 3.1);
    }

    [Fact]
    public void Inkey1_KeyHeldBeforeTheCall_ComesAfter25Frames()
    {
        // 呼ぶ前から押されていたキー (INKEY(0) の遊びで押していた物など) は、押し続ければ 25 フレーム後
        var b = new Bench(_repo);
        b.Press(X, 0, 50);
        Assert.Equal(X, b.Inkey(1));
        Assert.InRange(b.Frame, 24, 25.1);
    }

    [Fact]
    public void Inkey1_KeyHeldBeforeTheCall_ReleasedEarly_WaitsForTheNextPress()
    {
        // 25 フレームより前に離されたら、そのキーは返さず、次の押しを待つ
        var b = new Bench(_repo);
        b.Press(X, 0, 10);
        b.Press(Y, 20, 5);
        Assert.Equal(Y, b.Inkey(1));
        Assert.InRange(b.Frame, 20, 20.1);
    }

    [Fact]
    public void Inkey1_AnotherKeyWhileWaiting_ReturnsItAtOnce()
    {
        var b = new Bench(_repo);
        b.Press(X, 1, 14);             // x を押したまま
        b.Press(Y, 15, 30);            // フレーム 15 で y に替わる
        Assert.Equal(X, b.Inkey(1));
        Assert.Equal(Y, b.Inkey(1));
        Assert.InRange(b.Frame, 15, 15.1);
    }

    [Fact]
    public void Inkey1_RepeatStopsOnRelease_AndAPressStartsWith25Frames()
    {
        // くり返しの後に離して、同じキーをまた押したときも、2 つ目は 25 フレーム後 (3 フレームではない)
        var b = new Bench(_repo);
        b.Press(X, 0.5, 40);           // くり返しまで押す
        b.Press(X, 60, 40);            // 離して、また押す
        double again;
        do { Assert.Equal(X, b.Inkey(1)); again = b.Frame; } while (again < 50);
        Assert.InRange(again, 60, 60.1);   // 離した後の押し (離している間は返らない)
        Assert.Equal(X, b.Inkey(1));
        Assert.InRange(b.Frame - again, 24, 25.1);
    }

    [Theory]
    [InlineData(311)]
    [InlineData(264)]
    public void Inkey1_LineCarriesBetweenTheReads_NoExtraFrames(int frameLines)
    {
        // ラインの上位と下位を読む間にも時間が進む (IN のたびに 1 ライン)。下位から上位へ繰り上がる所 (255 → 256) を
        // 読み違えると、フレームが変わったと数えて早く返る
        foreach (var getc in new[] { 1, 2, 3, 4 })
        {
            var b = new Bench(_repo) { FrameLines = frameLines, GetcLines = getc, InLines = 1 };
            b.Press(X, 1, 200);
            Assert.Equal(X, b.Inkey(1));
            var first = b.Frame;
            var prev = first;
            Assert.Equal(X, b.Inkey(1));
            Assert.InRange(b.Frame - prev, 24, 25.1);
            for (var i = 0; i < 20; i++)
            {
                prev = b.Frame;
                Assert.Equal(X, b.Inkey(1));
                Assert.InRange(b.Frame - prev, 2, 3.1);
            }
        }
    }

    [Fact]
    public void Inkey0_HeldKey_ReturnsTheSameKeyEveryCall_WithoutWaiting()
    {
        // INKEY(0) は待たない: 押しっぱなしなら呼ぶたびに x。GETC は 1 回ずつで、NextReg に触らない
        var b = new Bench(_repo);
        b.Press(X, 0, 100);
        for (var i = 1; i <= 10; i++)
        {
            Assert.Equal(X, b.Inkey(0));
            Assert.Equal(i, b.GetcCalls);
        }
        Assert.Equal(0, b.PortWrites);
    }

    [Fact]
    public void Inkey0_AfterInkey1_IsUnchanged()
    {
        // INKEY(1) がくり返しの途中でも、INKEY(0) は今のキーをすぐ返す
        var b = new Bench(_repo);
        b.Press(X, 1, 100);
        Assert.Equal(X, b.Inkey(1));
        Assert.Equal(X, b.Inkey(1));   // くり返し (25 フレーム後)
        var calls = b.GetcCalls;
        var writes = b.PortWrites;
        for (var i = 1; i <= 5; i++)
        {
            Assert.Equal(X, b.Inkey(0));
            Assert.Equal(calls + i, b.GetcCalls);
        }
        Assert.Equal(writes, b.PortWrites);
    }

    [Theory]
    [InlineData(69888)]   // 48K
    [InlineData(70908)]   // 128K・+2・+2A・+3
    public void Zxs_Inkey1_HeldKey_RepeatsAfter25FramesThenEvery3_WithoutPorts(int frameT)
    {
        // 素の Spectrum: NextReg が無いので、CPU の待ちで約 1 フレームを数える (ポートには触らない)
        var b = new Bench(_repo, zxs: true) { FrameLines = frameT };
        b.Press(X, 10, 100);
        b.Press(Y, 130, 5);
        Assert.Equal(X, b.Inkey(1));
        var first = b.Frame;
        Assert.InRange(first, 10, 10.1);
        var times = new List<double>();
        while (true)
        {
            var k = b.Inkey(1);
            if (k != X) { Assert.Equal(Y, k); break; }
            times.Add(b.Frame);
        }
        Assert.InRange(b.Frame, 130, 131.1);   // 離した後は、次の押しを (待ちの 1 フレームの内に) 返す
        Assert.All(times, t => Assert.True(t < 111.1, $"離した後 (フレーム {t:F2}) に x が返った"));
        Assert.InRange(times[0] - first, 24, 26);
        for (var i = 1; i < times.Count; i++)
            Assert.InRange(times[i] - times[i - 1], 2.5, 3.5);
        Assert.InRange(times.Count, 24, 28);
    }

    [Fact]
    public void Zxs_Inkey1_OneShortPress_ReturnsOnce()
    {
        var b = new Bench(_repo, zxs: true);
        b.Press(X, 2, 5);
        b.Press(Y, 40, 5);
        Assert.Equal(X, b.Inkey(1));
        Assert.InRange(b.Frame, 2, 2.1);
        Assert.Equal(Y, b.Inkey(1));
        Assert.InRange(b.Frame, 40, 41.1);
    }

    [Fact]
    public void Inkey0_NoKey_Returns0AtOnce()
    {
        var b = new Bench(_repo);
        b.Press(X, 1, 1);
        Assert.Equal(0, b.Inkey(0));
        Assert.Equal(1, b.GetcCalls);
        Assert.Equal(0, b.PortWrites);
    }
}

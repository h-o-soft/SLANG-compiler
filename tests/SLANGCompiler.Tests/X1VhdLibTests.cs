using System.Text;
using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// include/VHDPC.LIB と include/X1TV.LIB の ASM を <see cref="MiniZ80"/> で動かす。
/// VHDPC.LIB は、コマンドに答えるプレーヤーの模型 (<see cref="Player"/>) とつなぐ。答えは 1 バイトごとに受信の割り込みの処理を呼んで渡す
/// </summary>
public class X1VhdLibTests
{
    private const int None = 0, Page = 1, Ready = 2, Fail = 3, Lost = 4;
    private const int WaitPolls = 30, UnseenPolls = 90, SeekPolls = 1500;
    private readonly string _repo = TestTools.RepoRoot();

    private sealed class Player
    {
        private readonly List<string> _body;
        private readonly StringBuilder _line = new();
        private readonly List<(int Due, int Value)> _wire = new();
        private int _frame;
        public readonly byte[] Mem = new byte[0x10000];
        public readonly MiniZ80 Cpu;
        public readonly List<string> Commands = new();
        public readonly List<(int Port, int Value)> Outs = new();
        public int PageNow = 500, Status;
        public bool TxReady = true, Card = true;
        /// <summary>0 以上なら、あとこの文字数だけ送れて、その後は TxRDY が立たなくなる</summary>
        public int SendLimit = -1;
        /// <summary>CAN ($18) を受けたら、受信途中の行を捨てる (false なら無視する)</summary>
        public bool Cancels = true;
        /// <summary>サーチのコマンドを受けた後、R1 に順に返す状態。最後の値は繰り返す</summary>
        public int[] Script = { 0x0C, 0x0E };
        private Queue<int> _statuses = new();
        private int _target = -1;
        /// <summary>答えを変える: (コマンドの通し番号, コマンド, 答え) → (遅れの回数, 値) の並び</summary>
        public Func<int, string, int[], IEnumerable<(int Delay, int Value)>> Reply = (_, _, a) => a.Select(v => (0, v));

        public Player(string repo, int workEnd = 0x3000, int progEnd = 0x2000)
        {
            _body = MiniZ80.IncludeAsm(repo, "VHDPC.LIB");
            Cpu = new MiniZ80(Mem) { OnIn = In, OnOut = Out, SP = 0xF000 };
            Cpu.PlaceLabel("__workend__", workEnd);
            Cpu.PlaceLabel("slang_prog_end", progEnd);
        }

        public int Call(string entry, int hl = 0)
        {
            Cpu.HL = hl;
            Assert.Null(Cpu.Run(_body, entry));
            return Cpu.HL;
        }

        private int In(int port)
        {
            if (!Card) return 0xFF;
            if (port == 0x0C01) return TxReady && SendLimit != 0 ? 1 : 0;
            Assert.Equal(0x0C00, port);
            return _received;
        }

        private int _received;

        private void Out(int port, int value)
        {
            if (port != 0x0C00) { Outs.Add((port, value)); return; }
            Assert.True(TxReady && SendLimit != 0);
            if (SendLimit > 0) SendLimit--;
            if (value == 0x18)
            {
                if (Cancels) _line.Clear();
                return;
            }
            if (value != 0x0D) { _line.Append((char)value); return; }
            var cmd = _line.ToString();
            _line.Clear();
            if (cmd == "") return;
            Commands.Add(cmd);
            if (Regex.Match(cmd, @"^G(\d+)(:P?)?$") is { Success: true } g)
            {
                _target = int.Parse(g.Groups[1].Value);
                _statuses = new Queue<int>(Script);
                return;
            }
            int[] answer;
            if (cmd == "R1")
            {
                if (_statuses.Count > 0) Status = _statuses.Dequeue();
                if (_statuses.Count == 0 && Status is 0x0E or 0x00 && _target >= 0) { PageNow = _target; _target = -1; }
                answer = new[] { 0xA8, 0x80, Status, 0x80, 0x80, 0x80, 0x80 };
            }
            else if (cmd != "RG")
            {
                return;
            }
            else
            {
                answer = PageAnswer(PageNow);
            }
            foreach (var (delay, v) in Reply(Commands.Count - 1, cmd, answer)) _wire.Add((_frame + delay, v));
        }

        public static int[] PageAnswer(int page) => new[]
        {
            0xA0, 0x40 | page / 10000, (page / 1000 % 10) << 4 | page / 100 % 10, (page / 10 % 10) << 4 | page % 10, 0x80, 0x80, 0x80,
        };

        /// <summary>受信の割り込みを 1 回起こす</summary>
        public void Receive(int value)
        {
            _received = value;
            Call("vhdl_isr", Cpu.HL);
        }

        /// <summary>1 フレーム: 届いたバイトを渡してから VHD_POLL を呼ぶ</summary>
        public int Poll()
        {
            _frame++;
            var due = _wire.Where(w => w.Due < _frame).ToList();
            _wire.RemoveAll(w => w.Due < _frame);
            foreach (var (_, v) in due) Receive(v);
            return Call("vhdl_poll");
        }

        /// <summary>count 回まで VHD_POLL を呼び、変化のあった回の (戻り値, そのときのページ) を返す</summary>
        public List<(int Event, int Page)> Run(int count)
        {
            var events = new List<(int, int)>();
            for (var i = 0; i < count; i++)
                if (Poll() is var e && e != None) events.Add((e, Call("vhdl_getnow")));
            return events;
        }

        public Player Init()
        {
            Assert.Equal(0, Call("vhdl_init"));
            return this;
        }

        public void Search(int page) => Assert.Equal(0, Call("vhdl_search", page));
    }

    [Theory]
    [InlineData(0x2000, 0xFF62, 0)]
    [InlineData(0x2000, 0xFF63, 2)]
    [InlineData(0xFF62, 0xC000, 0)]    // WORK でワークを下に置いたプログラム
    [InlineData(0xFF63, 0xC000, 2)]
    public void Init_ChecksProgramAndWorkEnd(int progEnd, int workEnd, int expected)
    {
        var p = new Player(_repo, workEnd, progEnd);
        Assert.Equal(expected, p.Call("vhdl_init"));
        Assert.Equal(expected == 0, p.Cpu.Iff);
        Assert.Equal(expected == 0, p.Mem[0xFF62] != 0 || p.Mem[0xFF63] != 0);
        Assert.Equal(expected == 0, p.Outs.Count > 0);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Init_WithoutCard_ChangesNothing(bool iff)
    {
        var p = new Player(_repo) { Card = false };
        p.Cpu.Iff = iff;
        Assert.Equal(1, p.Call("vhdl_init"));
        Assert.Equal(iff, p.Cpu.Iff);
        Assert.Empty(p.Outs);
        Assert.Equal(0, p.Mem[0xFF62] | p.Mem[0xFF63]);
    }

    [Theory]
    [InlineData(0, "G00000:P")]
    [InlineData(9, "G00009:P")]
    [InlineData(12345, "G12345:P")]
    [InlineData(53999, "G53999:P")]
    public void Search_SendsPage(int page, string command)
    {
        var p = new Player(_repo).Init();
        p.Search(page);
        Assert.Equal(new[] { command }, p.Commands);
        Assert.Contains((Page, page), p.Run(20));
    }

    [Theory]
    [InlineData(54000)]
    [InlineData(0xFFFF)]
    public void Search_RejectsOutOfRange(int page)
    {
        var p = new Player(_repo).Init();
        Assert.Equal(0xFFFF, p.Call("vhdl_search", page));
        Assert.Empty(p.Commands);
        Assert.Equal((Page, 500), p.Run(10)[0]);
    }

    [Fact]
    public void Send_GivesUp_WhenNotReady()
    {
        var p = new Player(_repo).Init();
        p.TxReady = false;
        p.Mem[0x8000] = (byte)'P';
        p.Mem[0x8001] = 0x0D;
        Assert.Equal(0xFFFF, p.Call("vhdl_send", 0x8000));
        Assert.Equal(0xFFFF, p.Call("vhdl_search", 100));
        // サーチは始まっていないので、ページを聞く形のまま
        p.TxReady = true;
        Assert.Equal((Page, 500), p.Run(10)[0]);
    }

    private static void Put(Player p, string s)
    {
        for (var i = 0; i < s.Length; i++) p.Mem[0x8000 + i] = (byte)s[i];
        p.Mem[0x8000 + s.Length] = 0;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Send_AfterCutAtAnyPosition_ArrivesWhole(bool cancels)
    {
        const string command = "G12345:P\r";
        for (var cut = 0; cut < command.Length; cut++)
        {
            foreach (var search in new[] { true, false })
            {
                var p = new Player(_repo) { Cancels = cancels }.Init();
                Put(p, "S\r");
                int Send() => search ? p.Call("vhdl_search", 12345) : p.Call("vhdl_user", 0x8000);
                if (!search) Put(p, command);
                p.SendLimit = cut;
                Assert.Equal(0xFFFF, Send());
                Assert.Empty(p.Commands);
                p.SendLimit = 1;    // CAN だけ送れて、CR が送れない
                Assert.Equal(0xFFFF, Send());
                Assert.Empty(p.Commands);
                p.SendLimit = -1;
                Assert.Equal(0, Send());
                // CAN が効かなければ、途中までの分も 1 つのコマンドになる。その後のコマンドは正しく届く
                Assert.Equal(cancels || cut == 0 ? 1 : 2, p.Commands.Count);
                Assert.Equal(command[..^1], p.Commands[^1]);
                if (search) Assert.Contains((Page, 12345), p.Run(20));
            }
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public void Poll_AfterCutQuery_AsksAgain(int cut)
    {
        var p = new Player(_repo).Init();
        p.SendLimit = cut;
        Assert.Equal(None, p.Poll());
        p.SendLimit = -1;
        var events = p.Run(WaitPolls + 5);
        Assert.Equal((Lost, 0), events[0]);
        Assert.Equal((Page, 500), events[1]);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void FailedSend_EndsFormerSearch(bool cancels, bool search)
    {
        // サーチの途中で、次のサーチが G300 まで送れて失敗する。CAN が効かないと、後で 300 ページへのサーチとして働く
        for (var polls = 0; polls < 3; polls++)
        {
            var p = new Player(_repo) { Cancels = cancels, Script = new[] { 0x0C, 0x0C, 0x0C, 0x0E } }.Init();
            Assert.Equal(None, p.Poll());   // ページを聞いている途中でサーチを出す
            p.Search(20000);
            Assert.Empty(p.Run(polls));
            p.SendLimit = 4;
            Put(p, "G30000:P\r");
            Assert.Equal(0xFFFF, search ? p.Call("vhdl_search", 30000) : p.Call("vhdl_user", 0x8000));
            p.SendLimit = -1;
            Assert.Equal(Fail, p.Poll());
            var events = p.Run(30);
            Assert.DoesNotContain(events, e => e.Event is Ready or Fail);
            // 送り直せば、新しいサーチとして終わりまで進む
            p.Search(30000);
            events = p.Run(40);
            Assert.Equal(Ready, events[0].Event);
            Assert.All(events.Skip(1), e => Assert.Equal((Page, 30000), e));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Send_WhileWaiting_KeepsQuery(bool searching)
    {
        var p = new Player(_repo).Init();
        if (searching) p.Search(20000);
        Assert.Equal(None, p.Poll());
        var asked = p.Commands.Count;
        // 問い合わせ、つないだ問い合わせ、改行で終わらない物、空
        foreach (var query in new[] { "RG\r", "R1\r", "rt\r", "S\rRG\r", "S:RG\r", "S: RG\r", "S", "" })
        {
            Put(p, query);
            Assert.Equal(0xFFFF, p.Call("vhdl_user", 0x8000));
        }
        Assert.Equal(asked, p.Commands.Count);
        Put(p, "S\r");
        Assert.Equal(0, p.Call("vhdl_user", 0x8000));
        Assert.Equal("S", p.Commands[^1]);
        var events = p.Run(20);
        if (searching) Assert.Equal(Ready, events[0].Event);
        Assert.Equal((Page, searching ? 20000 : 500), events[searching ? 1 : 0]);
    }

    [Fact]
    public void Isr_KeepsRegisters_AndSignalsEnd()
    {
        var p = new Player(_repo).Init();
        p.Outs.Clear();
        (p.Cpu.A, p.Cpu.BC, p.Cpu.DE, p.Cpu.HL) = (0x12, 0x3456, 0x789A, 0xBCDE);
        foreach (var v in Player.PageAnswer(1234).Append(0x55).Append(0xA0))
        {
            p.Cpu.Iff = false;
            p.Receive(v);
            Assert.Equal((0x12, 0x3456, 0x789A, 0xBCDE), (p.Cpu.A, p.Cpu.BC, p.Cpu.DE, p.Cpu.HL));
            Assert.True(p.Cpu.Iff);
        }
        Assert.Equal(Enumerable.Repeat((0x0C03, 0), 9), p.Outs);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void LostByte_AsksAgain(int position)
    {
        var p = new Player(_repo) { PageNow = 1234 }.Init();
        p.Reply = (n, _, a) =>
        {
            if (n > 0) return a.Select(v => (0, v));
            p.PageNow = 45678;
            return a.Where((_, i) => i != position).Select(v => (0, v));
        };
        // 先頭を失うと 1 バイトも溜まらないので時間切れになる。ほかは、途切れたと分かって、すぐに聞き直す
        var events = p.Run(position == 0 ? WaitPolls + 10 : 7);
        if (position == 0)
        {
            Assert.Equal((Lost, 0), events[0]);
            events.RemoveAt(0);
        }
        Assert.NotEmpty(events);
        Assert.All(events, e => Assert.Equal((Page, 45678), e));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    [InlineData(5)]
    [InlineData(6)]
    public void AnswerAcrossTimeout_IsNotMixed(int onTime)
    {
        // 初めの onTime バイトは時間内に、残りは時間切れの後に届く。0 なら丸ごと遅れる
        var p = new Player(_repo) { PageNow = 1234 }.Init();
        p.Reply = (n, _, a) =>
        {
            if (n > 0) return a.Select(v => (0, v));
            p.PageNow = 45678;
            return a.Select((v, i) => (i < onTime ? 0 : WaitPolls + 1, v));
        };
        var events = p.Run(WaitPolls + 20);
        if (onTime == 0) Assert.Equal(Lost, events[0].Event);
        Assert.All(events.Where(e => e.Event != Lost), e => Assert.Contains(e, new[] { (Page, 1234), (Page, 45678) }));
        if (onTime > 0) Assert.DoesNotContain((Page, 1234), events);
        Assert.Equal((Page, 45678), events[^1]);
    }

    [Fact]
    public void SlowAnswer_IsNotTakenAsTruncated()
    {
        // 1 フレームおきに 1 バイトずつ届く (増えない回は 1 回だけ)
        var p = new Player(_repo) { PageNow = 1234 }.Init();
        p.Reply = (_, _, a) => a.Select((v, i) => (i * 2, v));
        Assert.Equal((Page, 1234), p.Run(14)[0]);
        Assert.Single(p.Commands);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(3)]
    [InlineData(6)]
    public void NewAnswer_AfterTruncatedOne_IsReadFromItsHead(int kept)
    {
        // 前の答えが途中で切れ、そのすぐ後に次の答えが丸ごと届く
        var p = new Player(_repo).Init();
        p.Reply = (n, _, a) => (n == 0 ? Player.PageAnswer(1234).Take(kept).Concat(Player.PageAnswer(45678)) : a).Select(v => (0, v));
        Assert.Equal((Page, 45678), p.Run(3)[0]);
    }

    [Theory]
    [InlineData(0, 0xA8)]
    [InlineData(1, 0x00)]
    [InlineData(1, 0x46)]
    [InlineData(2, 0x1A)]
    [InlineData(3, 0xB0)]
    [InlineData(4, 0x00)]
    [InlineData(5, 0x00)]
    [InlineData(6, 0x00)]
    public void BrokenPageAnswer_IsNotUsed(int position, int value)
    {
        var p = new Player(_repo) { PageNow = 1234 }.Init();
        p.Reply = (n, _, a) => a.Select((v, i) => (0, n == 0 && i == position ? value : v));
        var events = p.Run(WaitPolls + 10);
        Assert.Equal((Lost, 0), events[0]);
        Assert.Equal((Page, 1234), events[1]);
    }

    [Theory]
    [InlineData(new[] { 0x00, 0x00, 0x00, 0x0C, 0x0C, 0x0E }, 6)]  // サーチが始まるまで通常再生のまま
    [InlineData(new[] { 0x0E }, 1)]                                // サーチ中を見ないまま完了
    [InlineData(new[] { 0x0C, 0x00 }, 2)]                          // 完了を見ないまま通常再生
    [InlineData(new[] { 0x0C, 0x7F, 0x0E }, 3)]                    // 知らない状態は待つ
    public void Search_Ready_ThenOnlyNewPages(int[] script, int asked)
    {
        var p = new Player(_repo) { Script = script }.Init();
        Assert.Equal((Page, 500), p.Run(10)[0]);
        p.Commands.Clear();
        p.Search(20000);
        var events = p.Run(40);
        Assert.Equal(Ready, events[0].Event);
        Assert.NotEmpty(events.Skip(1));
        Assert.All(events.Skip(1), e => Assert.Equal((Page, 20000), e));
        Assert.Equal(asked, p.Commands.Count(c => c == "R1"));
    }

    [Fact]
    public void Search_Fail()
    {
        var p = new Player(_repo) { Script = new[] { 0x0C, 0x0D } }.Init();
        p.Search(20000);
        Assert.Equal(Fail, p.Run(10)[0].Event);
        Assert.Equal(0x0D, p.Call("vhdl_getstat"));
    }

    [Theory]
    [InlineData(0x00, UnseenPolls)]
    [InlineData(0x0C, SeekPolls)]
    public void Search_GivesUp(int status, int polls)
    {
        var p = new Player(_repo) { Script = new[] { status, status, status } }.Init();
        // 模型は、並びの最後まで来ると 00 でもページを変えるので、ここではページを見ない
        p.Search(20000);
        Assert.Empty(p.Run(polls - 1));
        Assert.Equal(Fail, p.Poll());
    }

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    [InlineData(40)]
    public void Search_DropsAnswerAskedBefore(int delay)
    {
        // サーチの前に聞いたページの答えが、サーチの後に届く (40 は時間切れの後)
        var p = new Player(_repo).Init();
        p.Reply = (n, _, a) => a.Select(v => (n == 0 ? delay : 0, v));
        Assert.Equal(None, p.Poll());
        p.Search(20000);
        var events = p.Run(100);
        Assert.Equal(Ready, events.First(e => e.Event != Lost).Event);
        Assert.All(events.Where(e => e.Event == Page), e => Assert.Equal(20000, e.Page));
        Assert.Contains((Page, 20000), events);
    }

    [Fact]
    public void Search_DuringSearch_IgnoresFormerCompletion()
    {
        var p = new Player(_repo) { Script = new[] { 0x0E } }.Init();
        p.Search(10000);
        Assert.Equal(None, p.Poll());   // R1 を送った。前のサーチの完了 ($0E) がこの後に届く
        p.Script = new[] { 0x0C, 0x0C, 0x0E };
        p.Search(20000);
        p.Commands.Clear();
        var events = p.Run(40);
        Assert.Equal(Ready, events[0].Event);
        Assert.Equal(3, p.Commands.Count(c => c == "R1"));
        Assert.All(events.Skip(1), e => Assert.Equal((Page, 20000), e));
    }

    [Theory]
    [InlineData(0x1F)]
    [InlineData(0x1D)]
    public void TvMode_SendsTwoBytes(int code)
    {
        var sent = new List<int>();
        var busy = 3;
        var cpu = new MiniZ80(new byte[0x10000])
        {
            SP = 0xF000,
            OnIn = port => { Assert.Equal(0x1A01, port); return busy-- > 0 ? 0x40 : 0; },
            OnOut = (port, v) => { Assert.Equal(0x1900, port); sent.Add(v); busy = 3; },
            HL = code,
        };
        Assert.Null(cpu.Run(MiniZ80.IncludeAsm(_repo, "X1TV.LIB"), "tvl_mode"));
        Assert.Equal(new[] { 0xE7, code }, sent);
        Assert.Equal(0, cpu.HL);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public void TvMode_AfterFailure_Continues(int accepted)
    {
        // 模型のサブ CPU: $E7 の次のバイトをコードとして受ける。accepted バイト受けたところで、しばらく書けなくなる
        var left = accepted;
        var waitsCode = false;
        var modes = new List<int>();
        var cpu = new MiniZ80(new byte[0x10000])
        {
            SP = 0xF000,
            MaxSteps = 1_000_000,
            OnIn = _ => left == 0 ? 0x40 : 0,
            OnOut = (_, v) =>
            {
                left--;
                if (waitsCode) modes.Add(v); else Assert.Equal(0xE7, v);
                waitsCode = !waitsCode;
            },
        };
        var body = MiniZ80.IncludeAsm(_repo, "X1TV.LIB");
        int Mode(int code) { cpu.HL = code; Assert.Null(cpu.Run(body, "tvl_mode")); return cpu.HL; }
        Assert.Equal(0xFFFF, Mode(0x1F));
        Assert.Equal(0xFFFF, Mode(0x1F));
        left = 100;
        Assert.Equal(0, Mode(0x1E));
        Assert.Equal(0, Mode(0x1D));
        Assert.Equal(new[] { 0x1E, 0x1D }, modes);
    }

    [Fact]
    public void TvMode_GivesUp_WhenBusy()
    {
        var cpu = new MiniZ80(new byte[0x10000])
        {
            SP = 0xF000,
            MaxSteps = 1_000_000,
            OnIn = _ => 0x40,
            OnOut = (_, _) => Assert.Fail("書けないのに書いた"),
            HL = 0x1F,
        };
        Assert.Null(cpu.Run(MiniZ80.IncludeAsm(_repo, "X1TV.LIB"), "tvl_mode"));
        Assert.Equal(0xFFFF, cpu.HL);
    }

    [Theory]
    [InlineData(40, 40, "_c4025l")]
    [InlineData(80, 80, "_c8025l")]
    public void TvWidth_UsesLowResolutionTable(int width, int atWidth, string table)
    {
        var mem = new byte[0x10000];
        var calls = 0;
        var cpu = new MiniZ80(mem)
        {
            SP = 0xF000,
            HL = width,
            OnCall = (name, c) =>
            {
                Assert.Equal("init_crtc", name);
                Assert.Equal(c.LabelAddress(table), c.HL);
                calls++;
                return true;
            },
        };
        Assert.Equal("clear_screen", cpu.Run(MiniZ80.IncludeAsm(_repo, "X1TV.LIB"), "tvl_width"));
        Assert.Equal(1, calls);
        Assert.Equal(atWidth, mem[cpu.LabelAddress("at_width")]);
    }
}

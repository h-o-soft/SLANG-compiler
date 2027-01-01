using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// x1native の INKEY (runtime/libx1native_input.asm) を <see cref="MiniZ80"/> で動かす。キーの値を返すことと、
/// 割り込みの許可・禁止を、途中でも戻った後でも変えないことを確かめる。
/// 模型: サブ CPU は、$1900 に $E6 を書くと 2 バイト (ファンクションキー、文字) を用意する。$1A01 の bit 6 は「まだ書けない」、
/// bit 5 は「まだ読めない」で、どちらも <see cref="Bench.Busy"/> 回読むまで 1 のまま
/// </summary>
public class X1NativeInkeyTests
{
    private readonly string _repo = TestTools.RepoRoot();

    private const int Status = 0x1A01, Data = 0x1900;

    private sealed class Bench
    {
        private const int Busy = 3;
        private readonly Queue<int> _keys;
        private readonly Queue<int> _reply = new();
        private readonly List<string> _body;
        private int _writeWait = Busy, _readWait = Busy;
        public readonly MiniZ80 Cpu;
        /// <summary>ポートを読み書きするたびの、割り込みの許可の状態</summary>
        public readonly List<bool> IffAtIo = new();
        public int Commands;

        public Bench(string repo, params int[] keys)
        {
            _keys = new Queue<int>(keys);
            _body = MiniZ80.Fragments(repo, "libx1native_input.asm", "INKEY", "sGETKY", "sFLGET", "sINKEY");
            Cpu = new MiniZ80(new byte[0x10000]) { OnIn = In, OnOut = Out, SP = 0xF000 };
        }

        private int In(int port)
        {
            IffAtIo.Add(Cpu.Iff);
            if (port == Status)
            {
                var v = 0;
                if (_writeWait > 0) { _writeWait--; v |= 0x40; }
                if (_reply.Count == 0) v |= 0x20;
                else if (_readWait > 0) { _readWait--; v |= 0x20; }
                return v;
            }
            Assert.Equal(Data, port);
            Assert.Equal(0, _readWait);
            _readWait = Busy;
            return _reply.Dequeue();
        }

        private void Out(int port, int value)
        {
            IffAtIo.Add(Cpu.Iff);
            Assert.Equal(Data, port);
            Assert.Equal(0xE6, value);
            Assert.Equal(0, _writeWait);
            Assert.Empty(_reply);
            Commands++;
            _writeWait = Busy;
            _readWait = Busy;
            _reply.Enqueue(0xBF);
            _reply.Enqueue(_keys.Dequeue());
        }

        public void Call(string entry) => Cpu.Run(_body, entry);

        public void AssertReplyRead() => Assert.Empty(_reply);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(true, 'A')]
    [InlineData(false, 0)]
    [InlineData(false, 'A')]
    public void Inkey0_ReturnsKey_AndKeepsInterruptState(bool iff, int key)
    {
        var b = new Bench(_repo, key);
        b.Cpu.Iff = iff;
        b.Cpu.HL = 0;
        b.Call("inkey");
        Assert.Equal(key, b.Cpu.HL);
        Assert.Equal(1, b.Commands);
        b.AssertReplyRead();
        Assert.Equal(iff, b.Cpu.Iff);
        Assert.All(b.IffAtIo, v => Assert.Equal(iff, v));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    [InlineData(false, 2)]
    public void InkeyWait_ReturnsFirstKey_AndKeepsInterruptState(bool iff, int mode)
    {
        var b = new Bench(_repo, 0, 0, 'Z', 'Y');
        b.Cpu.Iff = iff;
        b.Cpu.HL = mode;
        b.Call("inkey");
        Assert.Equal('Z', b.Cpu.HL);
        Assert.Equal(3, b.Commands);
        b.AssertReplyRead();
        Assert.Equal(iff, b.Cpu.Iff);
        Assert.All(b.IffAtIo, v => Assert.Equal(iff, v));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(' ')]
    public void Sgetky_KeepsBc_AndSetsZeroFlag(int key)
    {
        var b = new Bench(_repo, key);
        b.Cpu.BC = 0x1234;
        b.Call("sgetky");
        Assert.Equal(key, b.Cpu.A);
        Assert.Equal(key == 0, b.Cpu.Z);
        Assert.Equal(0x1234, b.Cpu.BC);
    }
}

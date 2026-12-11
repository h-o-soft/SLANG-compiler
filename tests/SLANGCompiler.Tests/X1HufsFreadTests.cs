using SLANGCompiler.SlfsPack;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// runtime/libx1native_hufs.asm の FREAD (x1native_hufs)。位置がレコードの頭で、頼まれた残りもファイルの残りも 256 バイト以上の所は、
/// レコードを FCB の緩衝を通さずに読む先へ直接読む (速い道)。そのほかは 1 バイトずつ緩衝から写す。
/// ファイルの関数の断片を AILZ80ASM で組み、<see cref="Z80Bytes"/> で動かす。ディスクは <see cref="HuDiskImage"/> で作り、
/// FDC (MB8877) のまねが、その中身をセクタごとに読み書きする
/// </summary>
public class X1HufsFreadTests
{
    private const int Org = 0x8000;
    private const int Dest = 0x0100;       // 読む先 (30000 + 余り が入る)
    private const int Name = 0x7F00;       // ファイルの名前 (0 で終わる)

    /// <summary>ディスクの中身 (HuDiskImage の生のレコードの並び) を持つ FDC のまね (ポート 0FF8H〜0FFCH)</summary>
    private sealed class Disk
    {
        public readonly byte[] Raw;
        public readonly HashSet<int> Rnf = new();       // 読めない (RNF) レコード
        public readonly HashSet<int> CrcAfter = new();  // 256 バイトを送った後で CRC エラーを返すレコード
        public readonly List<int> Reads = new();        // 読む命令のレコード (読めたかによらず)

        public int Head, TrackReg, SectorReg, DataReg, Side;
        private int _status;
        private bool _busy;
        private int _cmd, _left, _target, _rec, _pos;
        private readonly byte[] _wbuf = new byte[256];

        public Disk(byte[] raw) { Raw = raw; }

        public void Out(int port, int v)
        {
            switch (port)
            {
                case 0x0FF8:
                    if ((v & 0xF0) == 0xD0) { _busy = false; _status = 0x20 | (Head == 0 ? 0x04 : 0); return; }
                    Assert.False(_busy, $"BUSY の間に命令 {v:X2}");
                    _cmd = v;
                    _busy = true;
                    if ((v & 0x80) == 0)
                    {
                        _target = (v & 0xF0) == 0 ? 0 : DataReg;
                        _left = 2;
                        _status = 0x21;
                        return;
                    }
                    Assert.True((v & 0xE0) is 0x80 or 0xA0, $"知らない命令 {v:X2}");
                    _rec = Head * 32 + Side * 16 + SectorReg - 1;
                    _pos = 0;
                    if ((v & 0xE0) == 0x80) Reads.Add(_rec);
                    if (TrackReg != Head || SectorReg is < 1 or > 16 || ((v & 0xE0) == 0x80 && Rnf.Contains(_rec)))
                    {
                        _left = 2;
                        _status = 0x01;
                        _cmd = 0x1FF;   // 見つからない
                        return;
                    }
                    _status = 0x03;
                    return;
                case 0x0FF9: TrackReg = v; return;
                case 0x0FFA: SectorReg = v; return;
                case 0x0FFB:
                    if (!_busy) { DataReg = v; return; }       // シークの目当てのトラック
                    Assert.True((_cmd & 0xE0) == 0xA0 && _pos < 256, "DRQ が無いのに書いた");
                    _wbuf[_pos++] = (byte)v;
                    if (_pos == 256) _wbuf.CopyTo(Raw, _rec * 256);
                    return;
                case 0x0FFC: Side = v >> 4 & 1; return;
                default: throw new Xunit.Sdk.XunitException($"知らないポート {port:X4}");
            }
        }

        public int In(int port)
        {
            switch (port)
            {
                case 0x0FF8:
                    if (!_busy) return _status;
                    if (_cmd == 0x1FF)
                    {
                        if (--_left >= 0) return _status;
                        _busy = false;
                        return _status = 0x10;      // RNF
                    }
                    if ((_cmd & 0x80) == 0)
                    {
                        if (--_left >= 0) return _status;
                        Head = _target;
                        TrackReg = _target;
                        _busy = false;
                        return _status = 0x20 | (Head == 0 ? 0x04 : 0);
                    }
                    if (_pos < 256) return 0x03;
                    _busy = false;
                    return _status = (_cmd & 0xE0) == 0x80 && CrcAfter.Contains(_rec) ? 0x08 : 0x00;
                case 0x0FF9: return TrackReg;
                case 0x0FFB:
                    Assert.True(_busy && (_cmd & 0xE0) == 0x80 && _pos < 256, "DRQ が無いのに読んだ");
                    return Raw[_rec * 256 + _pos++];
                default: throw new Xunit.Sdk.XunitException($"知らないポート {port:X4}");
            }
        }
    }

    private static readonly string[] Fragments =
    {
        "WAIT_HUFS1", "WAIT_FDC_BUSY_HUFS", "FDC_CMD_HUFS", "FDC_SEEK_HUFS", "FDC_XFER_HUFS", "FDC_RWREC_HUFS", "HUFS_RAWIO",
        "HUFS_OPENW", "HUFS_CORE", "FOPEN", "FCLOSE", "FREAD", "FWRITE", "FGETC", "FSEEK", "FERR",
    };

    private static string Source()
    {
        var text = File.ReadAllText(Path.Combine(TestTools.RepoRoot(), "runtime", "libx1native_hufs.asm"));
        var src = $" ORG ${Org:X4}\n" + string.Concat(Fragments.Select(n => Msx2TrampolineTests.Fragment("libx1native_hufs.asm", n)));
        // @works の作業の場所
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(text, @"^; @works (.+)$", System.Text.RegularExpressions.RegexOptions.Multiline))
            foreach (var w in m.Groups[1].Value.Split(','))
            {
                var p = w.Trim().Split(':');
                src += $"{p[0]}: DS {p[1]}\n";
            }
        return src;
    }

    private static readonly Lazy<(Dictionary<string, int> Sym, byte[] Bin)> Built = new(() =>
    {
        var sym = Msx2TrampolineTests.Assemble("hufs", out var bin, Source);
        return (sym, bin);
    });

    private sealed class Machine
    {
        public readonly byte[] Mem = new byte[0x10000];
        public readonly Disk Disk;
        public readonly Z80Bytes Cpu;
        public readonly Dictionary<string, int> S;
        public bool WatchBuf;
        public int BufWrites;
        private readonly int _buf;

        public Machine(byte[] raw)
        {
            var (sym, bin) = Built.Value;
            S = sym;
            bin.CopyTo(Mem, Org);
            Disk = new Disk(raw);
            _buf = S["HUFS_FCBS"] + 16;    // ファイル番号 0 の緩衝
            Cpu = new Z80Bytes
            {
                Read = a => Mem[a & 0xFFFF],
                Write = (a, v) =>
                {
                    a &= 0xFFFF;
                    if (WatchBuf && a >= _buf && a < _buf + 256) BufWrites++;
                    Mem[a] = (byte)v;
                },
                In = Disk.In,
                Out = Disk.Out,
                SP = 0xFF00,
                MaxSteps = 200_000_000,
            };
            Cpu.Iff = true;
        }

        public int Call(string name, int hl = 0, int de = 0, int bc = 0)
        {
            Cpu.HL = hl; Cpu.DE = de; Cpu.BC = bc;
            Assert.Null(Cpu.Call(S[name]));
            Assert.True(Cpu.Iff, $"{name} が割り込みを止めたまま戻った");
            return Cpu.HL;
        }

        public int Open(string name, int mode)
        {
            var b = System.Text.Encoding.ASCII.GetBytes(name);
            b.CopyTo(Mem, Name);
            Mem[Name + b.Length] = 0;
            return Call("FOPEN", 0, Name, mode);
        }
    }

    /// <summary>決まった乱数のバイト列</summary>
    private static byte[] Data(int len, int seed)
    {
        var r = new Random(seed);
        var b = new byte[len];
        r.NextBytes(b);
        return b;
    }

    private static readonly int[] Lengths = { 0, 1, 255, 256, 257, 4095, 4096, 4097, 10000, 30000 };

    private static (byte[] Raw, Dictionary<int, byte[]> Files) MakeDisk()
    {
        var disk = HuDiskImage.CreateBlank();
        var files = new Dictionary<int, byte[]>();
        foreach (var len in Lengths)
        {
            files[len] = Data(len, len + 7);
            disk.AddFile($"F{len}.BIN", files[len], HuDiskImage.AddKind.Bin);
        }
        return (disk.ToRaw(), files);
    }

    /// <summary>ファイルのレコード rec が、ディスクのどのレコードにあるか</summary>
    private static int DiskRecord(byte[] raw, string name, int rec)
    {
        var e = HuDiskImage.FromRaw(raw).Find(name)!;
        var (chain, _) = HuDiskImage.FromRaw(raw).Chain(e.StartCluster);
        return chain[rec / 16] * 16 + rec % 16;
    }

    /// <summary>
    /// 位置 pos から size バイトを FREAD する。返す数・読んだ中身・頼んだ所の後ろ (変わらない)・続く FGETC (次のバイトか終わり)
    /// </summary>
    private static void CheckRead(Machine m, byte[] file, int pos, int size)
    {
        Assert.Equal(0, m.Call("FSEEK", 0, pos, 0));
        var guard = Math.Min(size + 64, 0x7E00 - Dest);
        for (var i = 0; i < guard; i++) m.Mem[Dest + i] = 0xEE;
        var n = m.Call("FREAD", 0, Dest, size);
        var expect = Math.Max(0, Math.Min(size, file.Length - pos));
        Assert.True(n == expect, $"長さ {file.Length}・位置 {pos}・大きさ {size}: 返した数 {n} (期待 {expect})");
        for (var i = 0; i < n; i++)
            if (m.Mem[Dest + i] != file[pos + i])
                Assert.Fail($"長さ {file.Length}・位置 {pos}・大きさ {size}: {i} バイト目が違う");
        for (var i = n; i < guard; i++)
            if (m.Mem[Dest + i] != 0xEE)
                Assert.Fail($"長さ {file.Length}・位置 {pos}・大きさ {size}: 読んだ後ろの {i} バイト目が変わった");
        Assert.Equal(0, m.Call("FERR", 0));
        var next = m.Call("FGETC", 0);
        Assert.Equal(pos + n < file.Length ? file[pos + n] : 0xFFFF, next);
    }

    [SkippableFact]
    public void Read_VariousPositionsAndSizes_MatchFile()
    {
        var (raw, files) = MakeDisk();
        var m = new Machine(raw);
        foreach (var len in Lengths)
        {
            Assert.Equal(0, m.Open($"F{len}.BIN", 0));
            var positions = new[] { 0, 1, 255, 256, 4095, 4096, len - 1, len }.Where(p => p >= 0 && p <= len).Distinct();
            foreach (var pos in positions)
                foreach (var size in new[] { 0, 1, 255, 256, 257, 512, 4096, len, len + 1000 }.Distinct())
                {
                    if (size > 4096 && pos != 0 && pos != 1) continue;     // 大きい読みは頭からだけ (時間のため)
                    CheckRead(m, files[len], pos, size);
                }
            Assert.Equal(0, m.Call("FCLOSE", 0));
        }
    }

    /// <summary>1 バイトずつの道 (FGETC・256 バイトより少ない FREAD のくり返し) と、大きい FREAD が同じ中身になる</summary>
    [SkippableFact]
    public void Read_FastAndByteWayGiveSameBytes()
    {
        var (raw, files) = MakeDisk();
        var file = files[10000];
        var m = new Machine(raw);
        Assert.Equal(0, m.Open("F10000.BIN", 0));
        Assert.Equal(10000, m.Call("FREAD", 0, Dest, 10000));
        var big = m.Mem.AsSpan(Dest, 10000).ToArray();

        Assert.Equal(0, m.Call("FSEEK", 0, 0, 0));
        var small = new List<byte>();
        for (var n = 1; n != 0;)
        {
            n = m.Call("FREAD", 0, Dest, 255);
            small.AddRange(m.Mem.AsSpan(Dest, n).ToArray());
        }
        Assert.Equal(0, m.Call("FSEEK", 0, 0, 0));
        var bytes = new List<byte>();
        for (int c; (c = m.Call("FGETC", 0)) != 0xFFFF;) bytes.Add((byte)c);

        Assert.Equal(file, big);
        Assert.Equal(file, small.ToArray());
        Assert.Equal(file, bytes.ToArray());
    }

    /// <summary>速い道は FCB の緩衝に書かない (レコードの頭から 256 の倍数を読むとき)。読む命令は 1 レコード 1 回</summary>
    [SkippableFact]
    public void Read_WholeRecords_BypassBuffer()
    {
        var (raw, files) = MakeDisk();
        var m = new Machine(raw);
        Assert.Equal(0, m.Open("F4096.BIN", 0));
        m.Disk.Reads.Clear();
        m.WatchBuf = true;
        Assert.Equal(4096, m.Call("FREAD", 0, Dest, 4096));
        m.WatchBuf = false;
        Assert.Equal(0, m.BufWrites);
        Assert.Equal(16, m.Disk.Reads.Count);
        Assert.Equal(files[4096], m.Mem.AsSpan(Dest, 4096).ToArray());
    }

    /// <summary>続いていない鎖 (クラスタが飛び、逆の順にも並ぶ) でも正しく読む</summary>
    [SkippableFact]
    public void Read_ScatteredChain()
    {
        var (raw0, files) = MakeDisk();
        var disk = HuDiskImage.FromRaw(raw0);
        var e = disk.Find("F30000.BIN")!;
        var (chain, _) = disk.Chain(e.StartCluster);
        // 鎖を 75 → 70 → 72 → 71 → 74 → 73 … のように散らす (データのクラスタを動かし、FAT と頭のクラスタを書き換える)
        var raw = disk.ToRaw();
        var targets = new[] { 75, 70, 72, 71, 74, 73, 76, 69 }.Take(chain.Count).ToArray();
        var data = chain.Select(c => raw.AsSpan(c * 4096, 4096).ToArray()).ToArray();
        var fat = HuDiskImage.FatRecord * 256;
        var last = raw[fat + chain[^1]];
        foreach (var c in chain) raw[fat + c] = 0;
        for (var i = 0; i < targets.Length; i++)
        {
            data[i].CopyTo(raw, targets[i] * 4096);
            raw[fat + targets[i]] = i + 1 < targets.Length ? (byte)targets[i + 1] : last;
        }
        var dirOff = HuDiskImage.DirFirstRecord * 256 + e.Index * 32;
        raw[dirOff + 0x1E] = (byte)targets[0];
        var m = new Machine(raw);
        Assert.Equal(0, m.Open("F30000.BIN", 0));
        CheckRead(m, files[30000], 0, 30000);
        CheckRead(m, files[30000], 4096, 12000);
        CheckRead(m, files[30000], 4000, 9000);
    }

    /// <summary>書いた直後に読む: 緩衝に残る変更 (ディスクにまだ無いレコード) を、速い道の前に書き出す</summary>
    [SkippableFact]
    public void Read_RightAfterWrite_SeesWrittenBytes()
    {
        var (raw, _) = MakeDisk();
        var m = new Machine(raw);
        var data = Data(1536, 99);
        data.CopyTo(m.Mem, 0x6000);
        Assert.Equal(0, m.Open("W.BIN", 5));            // 読み書き・Bin
        Assert.Equal(1536, m.Call("FWRITE", 0, 0x6000, 1536));   // 終わりのレコード (5) は緩衝にだけある
        Assert.Equal(0, m.Call("FSEEK", 0, 0, 0));
        Assert.Equal(1536, m.Call("FREAD", 0, Dest, 1536));
        Assert.Equal(data, m.Mem.AsSpan(Dest, 1536).ToArray());
        Assert.Equal(0, m.Call("FSEEK", 0, 1280, 0));
        Assert.Equal(256, m.Call("FREAD", 0, Dest, 256));
        Assert.Equal(data.AsSpan(1280, 256).ToArray(), m.Mem.AsSpan(Dest, 256).ToArray());
        Assert.Equal(0, m.Call("FCLOSE", 0));

        Assert.Equal(0, m.Open("W.BIN", 0));
        Assert.Equal(1536, m.Call("FREAD", 0, Dest, 2000));
        Assert.Equal(data, m.Mem.AsSpan(Dest, 1536).ToArray());
        Assert.Equal(0, m.Call("FCLOSE", 0));
    }

    /// <summary>途中のレコードが読めない (RNF・1 回目もやり直しも): そこまでの数を返し、FERR = $FF09、位置は読めないレコードの頭</summary>
    [SkippableFact]
    public void Read_SectorNotFound_ReturnsCountSoFar()
    {
        var (raw, files) = MakeDisk();
        var m = new Machine(raw);
        m.Disk.Rnf.Add(DiskRecord(raw, "F30000.BIN", 20));
        Assert.Equal(0, m.Open("F30000.BIN", 0));
        for (var i = 0; i < 31000; i++) m.Mem[Dest + i] = 0xEE;
        Assert.Equal(20 * 256, m.Call("FREAD", 0, Dest, 30000));
        Assert.Equal(files[30000].AsSpan(0, 20 * 256).ToArray(), m.Mem.AsSpan(Dest, 20 * 256).ToArray());
        Assert.True(m.Mem.AsSpan(Dest + 20 * 256, 31000 - 20 * 256).ToArray().All(b => b == 0xEE), "読めなかった所より後ろが変わった");
        Assert.Equal(0xFF09, m.Call("FERR", 0));
        Assert.Equal(0xFF09, m.Call("FGETC", 0));        // 位置は読めないレコードの頭のまま
    }

    /// <summary>
    /// 256 バイトを送った後で失敗する (CRC。1 回目もやり直しも): そこまでの数を返し、FERR = $FF09。
    /// 返した数までは正しい中身。その後ろ 256 バイトは決まらない。それより後ろは変わらない
    /// </summary>
    [SkippableFact]
    public void Read_CrcAfterData_LeavesOnlyFailedRecordUndefined()
    {
        var (raw, files) = MakeDisk();
        var m = new Machine(raw);
        m.Disk.CrcAfter.Add(DiskRecord(raw, "F30000.BIN", 20));
        Assert.Equal(0, m.Open("F30000.BIN", 0));
        for (var i = 0; i < 31000; i++) m.Mem[Dest + i] = 0xEE;
        Assert.Equal(20 * 256, m.Call("FREAD", 0, Dest, 30000));
        Assert.Equal(files[30000].AsSpan(0, 20 * 256).ToArray(), m.Mem.AsSpan(Dest, 20 * 256).ToArray());
        Assert.True(m.Mem.AsSpan(Dest + 21 * 256, 31000 - 21 * 256).ToArray().All(b => b == 0xEE), "失敗したレコードより後ろが変わった");
        Assert.Equal(0xFF09, m.Call("FERR", 0));
        Assert.Equal(0xFF09, m.Call("FGETC", 0));
    }

    /// <summary>
    /// 鎖が壊れている (頭のクラスタの次が 0): 頭のクラスタの分を返し、FERR = $FF0D。
    /// FOPEN が鎖を確かめるので、開いた後で FAT の写し (HUFS_FAT) を壊す
    /// </summary>
    [SkippableFact]
    public void Read_BrokenChain_ReturnsCountSoFar()
    {
        var (raw, files) = MakeDisk();
        var disk = HuDiskImage.FromRaw(raw);
        var (chain, _) = disk.Chain(disk.Find("F30000.BIN")!.StartCluster);
        var m = new Machine(raw);
        Assert.Equal(0, m.Open("F30000.BIN", 0));
        m.Mem[m.S["HUFS_FAT"] + chain[0]] = 0;
        Assert.Equal(4096, m.Call("FREAD", 0, Dest, 30000));
        Assert.Equal(files[30000].AsSpan(0, 4096).ToArray(), m.Mem.AsSpan(Dest, 4096).ToArray());
        Assert.Equal(0xFF0D, m.Call("FERR", 0));
    }
}

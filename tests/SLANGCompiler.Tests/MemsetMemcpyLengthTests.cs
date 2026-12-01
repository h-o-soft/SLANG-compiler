using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// ランタイムの MEMSET・MEMCPY (runtime.asm と、その写しの core.asm)。長さ 0・1 などの短い長さで、
/// 決めた範囲だけを書き、ほかのメモリーを書き換えないことを確かめる
/// (LDIR は BC = 0 を 65536 と見るので、長さの扱いを誤ると 64K を書く)。
/// 試験には Z80 のエミュレーターが無いので、ルーチンの ASM を読み、使う命令だけを 64K のメモリーの上で動かす。
/// 知らない命令が出たら落とす (ルーチンの形が変わったら、この試験も見直す)
/// </summary>
public class MemsetMemcpyLengthTests
{
    private readonly string _repo = TestTools.RepoRoot();

    private const int Dst = 0x8000;
    private const int Src = 0x4000;
    // SP は 0 から始める。PUSH は $FFFE・$FFFF の側に積むので、そこは比べない
    private const int StackLow = 0xFFF0;

    public static IEnumerable<object[]> Cases()
    {
        foreach (var file in new[] { "runtime.asm", "core.asm" })
            foreach (var len in new[] { 0, 1, 2, 3, 256 })
                yield return new object[] { file, len };
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Memset_WritesOnlyTheGivenLength(string file, int len)
    {
        var body = Routine(file, "MEMSET");
        var mem = Pattern();
        var before = (byte[])mem.Clone();
        const int value = 0xA5;

        var cpu = new MiniZ80(mem) { HL = Dst, DE = value, BC = len };
        cpu.Run(body);

        for (var i = 0; i < 0x10000; i++)
        {
            if (i >= StackLow) continue;
            var expect = i >= Dst && i < Dst + len ? (byte)value : before[i];
            Assert.True(mem[i] == expect,
                $"{file} MEMSET(${Dst:X4}, ${value:X2}, {len}): ${i:X4} が ${mem[i]:X2} (期待 ${expect:X2})");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Memcpy_CopiesOnlyTheGivenLength(string file, int len)
    {
        var body = Routine(file, "MEMCPY");
        var mem = Pattern();
        var before = (byte[])mem.Clone();

        var cpu = new MiniZ80(mem) { HL = Dst, DE = Src, BC = len };
        cpu.Run(body);

        for (var i = 0; i < 0x10000; i++)
        {
            if (i >= StackLow) continue;
            var expect = i >= Dst && i < Dst + len ? before[Src + (i - Dst)] : before[i];
            Assert.True(mem[i] == expect,
                $"{file} MEMCPY(${Dst:X4}, ${Src:X4}, {len}): ${i:X4} が ${mem[i]:X2} (期待 ${expect:X2})");
        }
    }

    /// <summary>番地ごとに違う値で埋めたメモリー (MEMSET の値 $A5 とも、写す元とも見分けられるように)</summary>
    private static byte[] Pattern()
    {
        var mem = new byte[0x10000];
        for (var i = 0; i < mem.Length; i++)
            mem[i] = (byte)((i * 7 + (i >> 8) + 1) & 0xFF);
        return mem;
    }

    /// <summary>`; @name NAME` の次の行から、次の `; @name` の前まで。注釈と空行を落とし、小文字にする</summary>
    private List<string> Routine(string file, string name)
    {
        var lines = File.ReadAllLines(Path.Combine(_repo, "runtime", file));
        var start = Array.FindIndex(lines, l => Regex.IsMatch(l, $@"^;\s*@name\s+{name}\s*$"));
        Assert.True(start >= 0, $"{file} に {name} が無い");
        var body = new List<string>();
        for (var i = start + 1; i < lines.Length; i++)
        {
            if (Regex.IsMatch(lines[i], @"^;\s*@name\s")) break;
            var l = lines[i];
            var c = l.IndexOf(';');
            if (c >= 0) l = l[..c];
            l = Regex.Replace(l.Trim(), @"\s+", " ").ToLowerInvariant();
            if (l != "") body.Add(l);
        }
        Assert.NotEmpty(body);
        return body;
    }

    /// <summary>MEMSET・MEMCPY が使う命令だけを動かす Z80。フラグは Z だけを持つ</summary>
    private sealed class MiniZ80
    {
        private readonly byte[] _m;
        public int A, B, C, D, E, H, L, SP;
        public bool Z;

        public MiniZ80(byte[] mem) { _m = mem; }

        public int HL { get => (H << 8) | L; set { H = (value >> 8) & 0xFF; L = value & 0xFF; } }
        public int DE { get => (D << 8) | E; set { D = (value >> 8) & 0xFF; E = value & 0xFF; } }
        public int BC { get => (B << 8) | C; set { B = (value >> 8) & 0xFF; C = value & 0xFF; } }

        private int Get8(string r) => r switch
        {
            "a" => A, "b" => B, "c" => C, "d" => D, "e" => E, "h" => H, "l" => L,
            "(hl)" => _m[HL],
            _ => throw new Xunit.Sdk.XunitException($"知らないレジスター: {r}"),
        };

        private void Set8(string r, int v)
        {
            v &= 0xFF;
            switch (r)
            {
                case "a": A = v; break;
                case "b": B = v; break;
                case "c": C = v; break;
                case "d": D = v; break;
                case "e": E = v; break;
                case "h": H = v; break;
                case "l": L = v; break;
                case "(hl)": _m[HL] = (byte)v; break;
                default: throw new Xunit.Sdk.XunitException($"知らないレジスター: {r}");
            }
        }

        private int Get16(string r) => r switch
        {
            "bc" => BC, "de" => DE, "hl" => HL,
            _ => throw new Xunit.Sdk.XunitException($"知らないレジスター対: {r}"),
        };

        private void Set16(string r, int v)
        {
            v &= 0xFFFF;
            switch (r)
            {
                case "bc": BC = v; break;
                case "de": DE = v; break;
                case "hl": HL = v; break;
                default: throw new Xunit.Sdk.XunitException($"知らないレジスター対: {r}");
            }
        }

        public void Run(List<string> body)
        {
            foreach (var line in body)
            {
                var sp = line.IndexOf(' ');
                var op = sp < 0 ? line : line[..sp];
                var arg = sp < 0 ? "" : line[(sp + 1)..].Replace(" ", "");
                var args = arg.Split(',');
                switch (op)
                {
                    case "ret" when arg == "":
                        return;
                    case "ret" when arg == "z":
                        if (Z) return;
                        break;
                    case "ld" when args.Length == 2:
                        Set8(args[0], Get8(args[1]));
                        break;
                    case "or" when args.Length == 1:
                        A = (A | Get8(args[0])) & 0xFF;
                        Z = A == 0;
                        break;
                    case "inc" when args.Length == 1:
                        Set16(args[0], Get16(args[0]) + 1);
                        break;
                    case "dec" when args.Length == 1:
                        Set16(args[0], Get16(args[0]) - 1);
                        break;
                    case "push" when args.Length == 1:
                        {
                            var v = Get16(args[0]);
                            SP = (SP - 1) & 0xFFFF; _m[SP] = (byte)(v >> 8);
                            SP = (SP - 1) & 0xFFFF; _m[SP] = (byte)v;
                            break;
                        }
                    case "pop" when args.Length == 1:
                        {
                            int v = _m[SP];
                            SP = (SP + 1) & 0xFFFF;
                            v |= _m[SP] << 8;
                            SP = (SP + 1) & 0xFFFF;
                            Set16(args[0], v);
                            break;
                        }
                    case "ex" when arg == "de,hl":
                        (D, E, H, L) = (H, L, D, E);
                        break;
                    case "ldir" when arg == "":
                        // BC = 0 で入ると 65536 回
                        do
                        {
                            _m[DE] = _m[HL];
                            DE = DE + 1;
                            HL = HL + 1;
                            BC = BC - 1;
                        } while (BC != 0);
                        break;
                    default:
                        throw new Xunit.Sdk.XunitException($"知らない命令: {line}");
                }
            }
            throw new Xunit.Sdk.XunitException("RET に来ないまま終わった");
        }
    }
}

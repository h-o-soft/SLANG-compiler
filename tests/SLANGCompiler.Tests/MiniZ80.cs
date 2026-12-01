using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// ランタイムの短いルーチンを、ASM のまま 64K のメモリーの上で動かす小さな Z80 (試験には Z80 のエミュレーターが無いので)。
/// 試すルーチンが使う命令だけを持ち、フラグは Z と C だけ。知らない命令が出たら試験を落とす
/// (ルーチンの形が変わったら、試験も見直す)。
/// 本体の中のラベル (`.name`) へは飛び、本体の外のラベルへの JP は、そこで止めて飛び先を返す
/// </summary>
internal sealed class MiniZ80
{
    private readonly byte[] _m;
    private readonly Dictionary<string, int> _labelAddr = new();
    public int A, B, C, D, E, H, L, SP;
    public bool Z, Cy;

    /// <summary>
    /// CALL の飛び先を受け取って、呼ばれた先の働きをまねる (レジスターを書き換える)。
    /// 扱えない飛び先なら false (試験を落とす)
    /// </summary>
    public Func<string, MiniZ80, bool>? OnCall { get; init; }

    /// <summary>本体の中のデータのラベル (`.value` など) に割り当てる番地の始まり。試すメモリーの範囲と重ねない</summary>
    public int LabelBase { get; init; } = 0x0100;

    public MiniZ80(byte[] mem) { _m = mem; }

    public int HL { get => (H << 8) | L; set { H = (value >> 8) & 0xFF; L = value & 0xFF; } }
    public int DE { get => (D << 8) | E; set { D = (value >> 8) & 0xFF; E = value & 0xFF; } }
    public int BC { get => (B << 8) | C; set { B = (value >> 8) & 0xFF; C = value & 0xFF; } }

    /// <summary>本体の中のラベルの番地 (データの置き場として使う)</summary>
    public int LabelAddress(string label)
    {
        if (!_labelAddr.TryGetValue(label, out var a))
        {
            a = LabelBase + _labelAddr.Count * 4; // 2 バイトの値も置けるように、ラベルごとに 4 バイト空ける
            _labelAddr[label] = a;
        }
        return a;
    }

    /// <summary>
    /// runtime/&lt;file&gt; の `; @name NAME` の次の行から、次の `; @name` の前まで。
    /// 注釈と空行を落とし、空白を 1 つにまとめて小文字にする
    /// </summary>
    public static List<string> Routine(string repo, string file, string name)
    {
        var lines = File.ReadAllLines(Path.Combine(repo, "runtime", file));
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

    private static int? Num(string s)
    {
        if (s.StartsWith('$')) return Convert.ToInt32(s[1..], 16);
        if (s.StartsWith('%')) return Convert.ToInt32(s[1..], 2);
        if (Regex.IsMatch(s, @"^[0-9][0-9a-f]*h$")) return Convert.ToInt32(s[..^1], 16);
        if (Regex.IsMatch(s, @"^[0-9]+$")) return int.Parse(s);
        return null;
    }

    private static bool IsReg8(string r) => r is "a" or "b" or "c" or "d" or "e" or "h" or "l" or "(hl)";
    private static bool IsReg16(string r) => r is "bc" or "de" or "hl";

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

    private void Push(int v)
    {
        SP = (SP - 1) & 0xFFFF; _m[SP] = (byte)(v >> 8);
        SP = (SP - 1) & 0xFFFF; _m[SP] = (byte)v;
    }

    private int Pop()
    {
        int v = _m[SP];
        SP = (SP + 1) & 0xFFFF;
        v |= _m[SP] << 8;
        SP = (SP + 1) & 0xFFFF;
        return v;
    }

    private bool Cond(string cc) => cc switch
    {
        "z" => Z, "nz" => !Z, "c" => Cy, "nc" => !Cy,
        _ => throw new Xunit.Sdk.XunitException($"知らない条件: {cc}"),
    };

    /// <summary>
    /// 本体を頭から動かす。RET で戻ったら null、本体の外のラベルへ JP したらそのラベル、OTIR に来たら "(otir)" を返す。
    /// SP は呼ぶ前の値に戻っていなければ落とす (PUSH と POP の釣り合い)
    /// </summary>
    public string? Run(List<string> body)
    {
        // ラベルは「. で始まる (ローカル)」か「: で終わる」形だけ。1 語の命令 (CPL・SCF など) をラベルと取り違えない
        var labels = new Dictionary<string, int>();
        for (var i = 0; i < body.Count; i++)
        {
            var m = Regex.Match(body[i], @"^(?:(\.[a-z_][\w.]*):?|([a-z_][\w.]*):)$");
            if (m.Success) labels[m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value] = i;
        }
        var sp0 = SP;
        var steps = 0;
        var pc = 0;
        while (pc < body.Count)
        {
            if (++steps > 100_000) throw new Xunit.Sdk.XunitException("終わらない");
            var line = body[pc++];
            var sp = line.IndexOf(' ');
            var op = sp < 0 ? line : line[..sp];
            var arg = sp < 0 ? "" : line[(sp + 1)..].Replace(" ", "");
            var args = arg.Split(',');
            if (sp < 0 && labels.ContainsKey(op.TrimEnd(':'))) continue;
            switch (op)
            {
                case "ret" when arg == "":
                    Assert.True(SP == sp0, $"RET のとき SP が ${SP:X4} (呼んだときは ${sp0:X4})");
                    return null;
                case "ret":
                    if (Cond(arg))
                    {
                        Assert.True(SP == sp0, $"RET {arg} のとき SP が ${SP:X4} (呼んだときは ${sp0:X4})");
                        return null;
                    }
                    break;
                case "jr" or "jp":
                    {
                        var target = args[^1];
                        if (args.Length == 2 && !Cond(args[0])) break;
                        if (labels.TryGetValue(target, out var to)) { pc = to; break; }
                        Assert.True(args.Length == 1, $"本体の外への条件つきの飛び先: {line}");
                        Assert.True(SP == sp0, $"{op.ToUpperInvariant()} {target} のとき SP が ${SP:X4} (呼んだときは ${sp0:X4})");
                        return target;
                    }
                case "ld" when args.Length == 2:
                    Ld(args[0], args[1], line);
                    break;
                case "call" when args.Length == 1:
                    Assert.True(OnCall != null && OnCall(args[0], this), $"扱えない CALL: {line}");
                    break;
                case "cp" when args.Length == 1 && Num(args[0]) is int cpv:
                    Z = A == cpv; Cy = A < cpv;
                    break;
                case "xor" when arg == "a":
                    A = 0; Z = true; Cy = false;
                    break;
                case "or" when args.Length == 1 && IsReg8(args[0]):
                    A = (A | Get8(args[0])) & 0xFF; Z = A == 0; Cy = false;
                    break;
                case "and" when args.Length == 1 && Num(args[0]) is int andv:
                    A &= andv; Z = A == 0; Cy = false;
                    break;
                case "bit" when args.Length == 2 && Num(args[0]) is int bit && IsReg8(args[1]):
                    Z = (Get8(args[1]) & (1 << bit)) == 0;
                    break;
                case "inc" when args.Length == 1 && IsReg16(args[0]):
                    Set16(args[0], Get16(args[0]) + 1);
                    break;
                case "dec" when args.Length == 1 && IsReg16(args[0]):
                    Set16(args[0], Get16(args[0]) - 1);
                    break;
                case "add" when arg == "hl,bc" || arg == "hl,de":
                    {
                        var r = HL + Get16(args[1]);
                        Cy = r > 0xFFFF; HL = r;
                        break;
                    }
                case "sbc" when arg == "hl,de" || arg == "hl,bc":
                    {
                        var r = HL - Get16(args[1]) - (Cy ? 1 : 0);
                        Cy = r < 0; HL = r & 0xFFFF; Z = HL == 0;
                        break;
                    }
                case "push" when args.Length == 1 && IsReg16(args[0]):
                    Push(Get16(args[0]));
                    break;
                case "pop" when args.Length == 1 && IsReg16(args[0]):
                    Set16(args[0], Pop());
                    break;
                case "ex" when arg == "de,hl":
                    (D, E, H, L) = (H, L, D, E);
                    break;
                case "otir" when arg == "":
                    // ポートへ送るところで止める (送る中身は呼んだ側がラベルの置き場から読む)
                    Assert.True(SP == sp0, $"OTIR のとき SP が ${SP:X4} (呼んだときは ${sp0:X4})");
                    return "(otir)";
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

    private void Ld(string dst, string src, string line)
    {
        // ld (ラベル[+n]),a / ld (ラベル[+n]),rr / ld a,(ラベル[+n])
        if (LabelRef(dst) is int a)
        {
            if (src == "a") { _m[a] = (byte)A; return; }
            if (IsReg16(src)) { var v = Get16(src); _m[a] = (byte)v; _m[(a + 1) & 0xFFFF] = (byte)(v >> 8); return; }
        }
        if (dst == "a" && LabelRef(src) is int sa) { A = _m[sa]; return; }
        if (IsReg8(dst) && IsReg8(src)) { Set8(dst, Get8(src)); return; }
        if (IsReg8(dst) && dst != "(hl)" && Num(src) is int n8) { Set8(dst, n8); return; }
        if (IsReg16(dst) && Num(src) is int n16) { Set16(dst, n16); return; }
        if (IsReg16(dst) && src.StartsWith('.')) { Set16(dst, LabelAddress(src)); return; }
        // ld b,.length など、EQU で決まる 8 ビットの値。ここでは中身を使わない (OTIR で止める) ので 0 にしておく
        if (IsReg8(dst) && dst != "(hl)" && src.StartsWith('.')) { Set8(dst, 0); return; }
        throw new Xunit.Sdk.XunitException($"知らない命令: {line}");
    }

    /// <summary>`(ラベル)` か `(ラベル+n)` ならその番地。レジスターの `(hl)` などは null</summary>
    private int? LabelRef(string s)
    {
        var m = Regex.Match(s, @"^\(([a-z_.][\w.]*)(?:\+(\d+))?\)$");
        if (!m.Success || m.Groups[1].Value is "hl" or "de" or "bc" or "sp" or "ix" or "iy") return null;
        var off = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        return (LabelAddress(m.Groups[1].Value) + off) & 0xFFFF;
    }
}

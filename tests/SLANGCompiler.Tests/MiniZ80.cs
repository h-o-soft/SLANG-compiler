using System.Text.RegularExpressions;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// ランタイムの短いルーチンを、ASM のまま 64K のメモリーの上で動かす小さな Z80 (試験には Z80 のエミュレーターが無いので)。
/// 試すルーチンが使う命令だけを持ち、フラグは S・Z・P/V・C (H・N は持たない)。知らない命令が出たら試験を落とす
/// (ルーチンの形が変わったら、試験も見直す)。
/// 本体の中のラベルへは飛び・呼び、本体の外のラベルへの JP は、そこで止めて飛び先を返す。本体の外への CALL は
/// <see cref="OnCall"/> に渡す。データのラベル (`name:` か `.name` の後に DB・DW が続く物) は、DB・DW の大きさのとおりに
/// <see cref="LabelBase"/> から順に並べる (続けて置いた値を 1 つの表として読むルーチンのため)
/// </summary>
internal sealed class MiniZ80
{
    private readonly byte[] _m;
    private readonly Dictionary<string, int> _labelAddr = new();
    private int _labelNext = -1;
    public int A, B, C, D, E, H, L, SP;

    /// <summary>IX・IY (LD (nn),IX・LD (nn),IY で書き出すだけ)</summary>
    public int IX, IY;
    public bool S, Z, PV, Cy;

    /// <summary>割り込みの許可 (IFF1・IFF2 をまとめて 1 つ)。DI・EI で変わり、LD A,I が P/V に写す</summary>
    public bool Iff;

    /// <summary>
    /// CALL の飛び先を受け取って、呼ばれた先の働きをまねる (レジスターを書き換える)。
    /// 扱えない飛び先なら false (試験を落とす)
    /// </summary>
    public Func<string, MiniZ80, bool>? OnCall { get; init; }

    /// <summary>本体の中のデータのラベル (`.value` など) に割り当てる番地の始まり。試すメモリーの範囲と重ねない</summary>
    public int LabelBase { get; init; } = 0x0100;

    /// <summary>1 回の <see cref="Run"/> で動かす命令の数の上限 (越えたら「終わらない」で落とす)</summary>
    public int MaxSteps { get; init; } = 100_000;

    /// <summary>
    /// 番地 → 読み書きする所 (配列と位置)。2 つ目の引数は書くとき true。null なら 64K のメモリーそのもの
    /// (ページを差し替える窓をまねる)
    /// </summary>
    public Func<int, bool, (byte[] Mem, int At)>? Map { get; init; }

    /// <summary>`DB $ED,$92,reg` (Next の NEXTREG reg,A)。引数は reg と A</summary>
    public Action<int, int>? OnNextReg { get; init; }

    /// <summary>IN A,(C)。引数は BC (ポート)、戻り値が A</summary>
    public Func<int, int>? OnIn { get; init; }

    /// <summary>OUT (C),A。引数は BC (ポート) と A</summary>
    public Action<int, int>? OnOut { get; init; }

    /// <summary>本体の中のラベルの行に来たとき (ラベルの名前)。そのときの状態を見る</summary>
    public Action<string>? OnLabel { get; init; }

    /// <summary>
    /// LD A,I のたびに呼び、true なら P/V を 0 と読ませる (NMOS の Z80 が LD A,I の間に割り込みを受けたときの読み違い)
    /// </summary>
    public Func<bool>? LdAiMissesIff { get; init; }

    public MiniZ80(byte[] mem) { _m = mem; }

    public int HL { get => (H << 8) | L; set { H = (value >> 8) & 0xFF; L = value & 0xFF; } }
    public int DE { get => (D << 8) | E; set { D = (value >> 8) & 0xFF; E = value & 0xFF; } }
    public int BC { get => (B << 8) | C; set { B = (value >> 8) & 0xFF; C = value & 0xFF; } }
    private int F
    {
        get => (S ? 0x80 : 0) | (Z ? 0x40 : 0) | (PV ? 0x04 : 0) | (Cy ? 0x01 : 0);
        set { S = (value & 0x80) != 0; Z = (value & 0x40) != 0; PV = (value & 0x04) != 0; Cy = (value & 0x01) != 0; }
    }

    /// <summary>本体の中のラベルの番地 (データの置き場として使う)</summary>
    public int LabelAddress(string label) => LabelAddress(label, 4); // 2 バイトの値も置けるように、ラベルごとに 4 バイト空ける

    /// <summary>ラベルを決めた番地に置く (WORK の大きな置き場など。<see cref="Run"/> の前に呼ぶ)</summary>
    public void PlaceLabel(string label, int address)
    {
        Assert.False(_labelAddr.ContainsKey(label), $"{label} はもう置いてある");
        _labelAddr[label] = address;
    }

    private int LabelAddress(string label, int size)
    {
        if (!_labelAddr.TryGetValue(label, out var a))
        {
            if (_labelNext < 0) _labelNext = LabelBase;
            a = _labelNext;
            _labelNext += size;
            _labelAddr[label] = a;
        }
        return a;
    }

    /// <summary>メモリーを読む (<see cref="Map"/> を通す)</summary>
    public int Read(int a)
    {
        a &= 0xFFFF;
        if (Map == null) return _m[a];
        var (mem, at) = Map(a, false);
        return mem[at];
    }

    /// <summary>メモリーに書く (<see cref="Map"/> を通す)</summary>
    public void Write(int a, int v)
    {
        a &= 0xFFFF;
        if (Map == null) { _m[a] = (byte)v; return; }
        var (mem, at) = Map(a, true);
        mem[at] = (byte)v;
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

    /// <summary>
    /// いくつかの断片を 1 つの本体にまとめる。断片ごとに頭に `名前:` を置き、ローカルのラベル (`.x`) は
    /// `.名前.x` に名前を変える (断片ごとに別の物になるように)。<see cref="Run"/> の entry に断片の名前を渡して呼ぶ
    /// </summary>
    public static List<string> Fragments(string repo, string file, params string[] names)
    {
        var body = new List<string>();
        foreach (var name in names)
        {
            var n = name.ToLowerInvariant();
            body.Add(n + ":");
            foreach (var l in Routine(repo, file, name))
                body.Add(LocalRef.Replace(l, m => $".{n}.{m.Groups[1].Value}"));
        }
        return body;
    }

    private static readonly Regex LocalRef = new(@"(?<![\w.$])\.([a-z_]\w*)", RegexOptions.Compiled);
    private static readonly Regex LabelLine = new(@"^(?:(\.[a-z_][\w.]*):?|([a-z_][\w.]*):)$", RegexOptions.Compiled);
    private static readonly Regex LabelRefRe = new(@"^\(([a-z_.][\w.]*)(?:\+(\d+))?\)$", RegexOptions.Compiled);
    private static readonly Regex NameRe = new(@"^[a-z_.][\w.]*$", RegexOptions.Compiled);

    private static int? Num(string s)
    {
        if (s.StartsWith('-') && Num(s[1..]) is int neg) return -neg;
        if (s.StartsWith('$') && s.Length > 1) return Convert.ToInt32(s[1..], 16);
        if (s.StartsWith('%')) return Convert.ToInt32(s[1..], 2);
        if (Regex.IsMatch(s, @"^[0-9][0-9a-f]*h$")) return Convert.ToInt32(s[..^1], 16);
        if (Regex.IsMatch(s, @"^[0-9]+$")) return int.Parse(s);
        return null;
    }

    private static bool IsReg8(string r) => r is "a" or "b" or "c" or "d" or "e" or "h" or "l" or "(hl)";
    private static bool IsReg16(string r) => r is "bc" or "de" or "hl";
    private static bool IsName(string s) => NameRe.IsMatch(s) && !IsReg8(s) && !IsReg16(s) && s is not ("sp" or "af" or "i" or "r");

    private int Get8(string r) => r switch
    {
        "a" => A, "b" => B, "c" => C, "d" => D, "e" => E, "h" => H, "l" => L,
        "(hl)" => Read(HL),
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
            case "(hl)": Write(HL, v); break;
            default: throw new Xunit.Sdk.XunitException($"知らないレジスター: {r}");
        }
    }

    /// <summary>8 ビットの値: レジスター・(HL)・数</summary>
    private int Operand8(string s, string line)
    {
        if (IsReg8(s)) return Get8(s);
        if (Num(s) is int n) return n & 0xFF;
        throw new Xunit.Sdk.XunitException($"知らない命令: {line}");
    }

    private int Get16(string r) => r switch
    {
        "bc" => BC, "de" => DE, "hl" => HL, "sp" => SP, "af" => (A << 8) | F,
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
            case "af": A = v >> 8; F = v & 0xFF; break;
            default: throw new Xunit.Sdk.XunitException($"知らないレジスター対: {r}");
        }
    }

    /// <summary>スタックに積む (呼ぶ側が引数を積むのにも使う)</summary>
    public void Push(int v)
    {
        SP = (SP - 1) & 0xFFFF; Write(SP, v >> 8);
        SP = (SP - 1) & 0xFFFF; Write(SP, v);
    }

    private int Pop()
    {
        int v = Read(SP);
        SP = (SP + 1) & 0xFFFF;
        v |= Read(SP) << 8;
        SP = (SP + 1) & 0xFFFF;
        return v;
    }

    private static bool Parity(int v)
    {
        v &= 0xFF;
        v ^= v >> 4; v ^= v >> 2; v ^= v >> 1;
        return (v & 1) == 0;
    }

    /// <summary>AND・OR・XOR・IN・シフトの後: S・Z・P (偶数)</summary>
    private void Szp(int v) { S = (v & 0x80) != 0; Z = (v & 0xFF) == 0; PV = Parity(v); }

    private bool Cond(string cc) => cc switch
    {
        "z" => Z, "nz" => !Z, "c" => Cy, "nc" => !Cy, "p" => !S, "m" => S, "pe" => PV, "po" => !PV,
        _ => throw new Xunit.Sdk.XunitException($"知らない条件: {cc}"),
    };

    /// <summary>
    /// 本体を頭から (entry を渡せばそのラベルから) 動かす。RET で戻ったら null、本体の外のラベルへ JP したらそのラベル、
    /// OTIR に来たら "(otir)" を返す。SP は呼ぶ前の値に戻っていなければ落とす (PUSH と POP の釣り合い)
    /// </summary>
    public string? Run(List<string> body, string? entry = null)
    {
        // ラベルは「. で始まる (ローカル)」か「: で終わる」形だけ。1 語の命令 (CPL・SCF など) をラベルと取り違えない
        var labels = new Dictionary<string, int>();
        for (var i = 0; i < body.Count; i++)
        {
            var m = LabelLine.Match(body[i]);
            if (!m.Success) continue;
            var name = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            labels[name] = i;
            PlaceData(body, i, name);
        }
        var sp0 = SP;
        var depth = 0; // 本体の中の CALL の深さ
        var steps = 0;
        var pc = 0;
        if (entry != null)
        {
            Assert.True(labels.TryGetValue(entry, out pc), $"本体に {entry} が無い");
        }
        while (pc < body.Count)
        {
            if (++steps > MaxSteps) throw new Xunit.Sdk.XunitException("終わらない");
            var line = body[pc++];
            var sp = line.IndexOf(' ');
            var op = sp < 0 ? line : line[..sp];
            var arg = sp < 0 ? "" : line[(sp + 1)..].Replace(" ", "");
            var args = arg.Split(',');
            if (sp < 0 && labels.ContainsKey(op.TrimEnd(':')))
            {
                OnLabel?.Invoke(op.TrimEnd(':'));
                continue;
            }
            switch (op)
            {
                case "ret" when arg == "" || Cond(arg):
                    if (depth > 0) { pc = Pop(); depth--; break; }
                    Assert.True(SP == sp0, $"RET{(arg == "" ? "" : " " + arg)} のとき SP が ${SP:X4} (呼んだときは ${sp0:X4})");
                    return null;
                case "ret":
                    break;
                case "jr" or "jp":
                    {
                        var target = args[^1];
                        if (args.Length == 2 && !Cond(args[0])) break;
                        if (labels.TryGetValue(target, out var to)) { pc = to; break; }
                        Assert.True(args.Length == 1, $"本体の外への条件つきの飛び先: {line}");
                        Assert.True(depth == 0, $"呼ばれた先から本体の外へ飛ぶ: {line}");
                        Assert.True(SP == sp0, $"{op.ToUpperInvariant()} {target} のとき SP が ${SP:X4} (呼んだときは ${sp0:X4})");
                        return target;
                    }
                case "djnz":
                    B = (B - 1) & 0xFF;
                    if (B != 0)
                    {
                        Assert.True(labels.TryGetValue(arg, out var to), $"本体に {arg} が無い");
                        pc = to;
                    }
                    break;
                case "call":
                    {
                        var target = args[^1];
                        if (args.Length == 2 && !Cond(args[0])) break;
                        if (labels.TryGetValue(target, out var to))
                        {
                            Push(pc);
                            depth++;
                            pc = to;
                            break;
                        }
                        Assert.True(OnCall != null && OnCall(target, this), $"扱えない CALL: {line}");
                        break;
                    }
                case "ld" when args.Length == 2:
                    Ld(args[0], args[1], line);
                    break;
                case "cp" when args.Length == 1:
                    {
                        var v = Operand8(args[0], line);
                        var r = A - v;
                        S = (r & 0x80) != 0; Z = (r & 0xFF) == 0; Cy = r < 0;
                        PV = ((A ^ v) & (A ^ r) & 0x80) != 0;
                        break;
                    }
                case "add" when args.Length == 2 && args[0] == "a":
                    {
                        var v = Operand8(args[1], line);
                        var r = A + v;
                        PV = (~(A ^ v) & (A ^ r) & 0x80) != 0;
                        Cy = r > 0xFF; A = r & 0xFF; S = (A & 0x80) != 0; Z = A == 0;
                        break;
                    }
                case "and" when args.Length == 1:
                    A &= Operand8(args[0], line); Szp(A); Cy = false;
                    break;
                case "or" when args.Length == 1:
                    A |= Operand8(args[0], line); Szp(A); Cy = false;
                    break;
                case "xor" when args.Length == 1:
                    A ^= Operand8(args[0], line); Szp(A); Cy = false;
                    break;
                case "inc" or "dec" when args.Length == 1 && IsReg8(args[0]):
                    {
                        var v = Get8(args[0]);
                        var r = (v + (op == "inc" ? 1 : -1)) & 0xFF;
                        Set8(args[0], r);
                        S = (r & 0x80) != 0; Z = r == 0; PV = op == "inc" ? r == 0x80 : r == 0x7F;
                        break;
                    }
                case "inc" when args.Length == 1 && IsReg16(args[0]):
                    Set16(args[0], Get16(args[0]) + 1);
                    break;
                case "dec" when args.Length == 1 && IsReg16(args[0]):
                    Set16(args[0], Get16(args[0]) - 1);
                    break;
                case "bit" when args.Length == 2 && Num(args[0]) is int bit && IsReg8(args[1]):
                    Z = (Get8(args[1]) & (1 << bit)) == 0;
                    break;
                case "rlca" when arg == "":
                    Cy = (A & 0x80) != 0; A = ((A << 1) | (A >> 7)) & 0xFF;
                    break;
                case "rrca" when arg == "":
                    Cy = (A & 1) != 0; A = ((A >> 1) | (A << 7)) & 0xFF;
                    break;
                case "srl" when args.Length == 1 && IsReg8(args[0]):
                    {
                        var v = Get8(args[0]);
                        Cy = (v & 1) != 0; v >>= 1; Set8(args[0], v); Szp(v);
                        break;
                    }
                case "rr" when args.Length == 1 && IsReg8(args[0]):
                    {
                        var v = Get8(args[0]);
                        var nc = (v & 1) != 0; v = (v >> 1) | (Cy ? 0x80 : 0); Cy = nc; Set8(args[0], v); Szp(v);
                        break;
                    }
                case "scf" when arg == "": Cy = true; break;
                case "ccf" when arg == "": Cy = !Cy; break;
                case "cpl" when arg == "": A ^= 0xFF; break;
                case "di" when arg == "": Iff = false; break;
                case "ei" when arg == "": Iff = true; break;
                case "add" when args.Length == 2 && args[0] == "hl" && (IsReg16(args[1]) || args[1] == "sp"):
                    {
                        var r = HL + Get16(args[1]);
                        Cy = r > 0xFFFF; HL = r;
                        break;
                    }
                case "sbc" when args.Length == 2 && args[0] == "hl" && IsReg16(args[1]):
                    {
                        var v = Get16(args[1]);
                        var r = HL - v - (Cy ? 1 : 0);
                        PV = ((HL ^ v) & (HL ^ r) & 0x8000) != 0;
                        Cy = r < 0; HL = r & 0xFFFF; Z = HL == 0; S = (HL & 0x8000) != 0;
                        break;
                    }
                case "push" when args.Length == 1 && (IsReg16(args[0]) || args[0] == "af"):
                    Push(Get16(args[0]));
                    break;
                case "pop" when args.Length == 1 && (IsReg16(args[0]) || args[0] == "af"):
                    Set16(args[0], Pop());
                    break;
                case "ex" when arg == "de,hl":
                    (D, E, H, L) = (H, L, D, E);
                    break;
                case "in" when arg == "a,(c)":
                    Assert.True(OnIn != null, $"扱えない命令: {line}");
                    A = OnIn!(BC) & 0xFF; Szp(A);
                    break;
                case "out" when arg == "(c),a":
                    Assert.True(OnOut != null, $"扱えない命令: {line}");
                    OnOut!(BC, A);
                    break;
                case "db" when args.Length == 3 && args[0] == "$ed" && args[1] == "$92" && Num(args[2]) is int reg:
                    // NEXTREG reg,A
                    Assert.True(OnNextReg != null, $"扱えない命令: {line}");
                    OnNextReg!(reg, A);
                    break;
                case "db" or "dw":
                    throw new Xunit.Sdk.XunitException($"データの行に来た: {line}");
                case "otir" when arg == "":
                    // ポートへ送るところで止める (送る中身は呼んだ側がラベルの置き場から読む)
                    Assert.True(SP == sp0, $"OTIR のとき SP が ${SP:X4} (呼んだときは ${sp0:X4})");
                    return "(otir)";
                case "ldir" when arg == "":
                    // BC = 0 で入ると 65536 回
                    do
                    {
                        Write(DE, Read(HL));
                        DE = DE + 1;
                        HL = HL + 1;
                        BC = BC - 1;
                    } while (BC != 0);
                    PV = false;
                    break;
                default:
                    throw new Xunit.Sdk.XunitException($"知らない命令: {line}");
            }
        }
        throw new Xunit.Sdk.XunitException("RET に来ないまま終わった");
    }

    /// <summary>ラベルの行の後に DB・DW (NEXTREG の DB $ED,$92 は除く) が続けば、その大きさで置き場を決め、中身を書く</summary>
    private void PlaceData(List<string> body, int labelLine, string name)
    {
        var values = new List<byte>();
        for (var j = labelLine + 1; j < body.Count; j++)
        {
            var l = body[j];
            var isDb = l.StartsWith("db ") && !l.StartsWith("db $ed,$92,");
            var isDw = l.StartsWith("dw ");
            if (!isDb && !isDw) break;
            foreach (var v in l[3..].Replace(" ", "").Split(','))
            {
                var n = Num(v) ?? throw new Xunit.Sdk.XunitException($"知らないデータ: {l}");
                values.Add((byte)n);
                if (isDw) values.Add((byte)(n >> 8));
            }
        }
        if (values.Count == 0 || _labelAddr.ContainsKey(name)) return;
        var a = LabelAddress(name, values.Count);
        for (var k = 0; k < values.Count; k++) Write(a + k, values[k]);
    }

    private void Ld(string dst, string src, string line)
    {
        // ld (ラベル[+n]),a / ld (ラベル[+n]),rr (ix・iy も) / ld a,(ラベル[+n]) / ld rr,(ラベル)
        if (LabelRef(dst) is int a)
        {
            if (src == "a") { Write(a, A); return; }
            if (IsReg16(src) || src is "ix" or "iy")
            {
                var v = src switch { "ix" => IX, "iy" => IY, _ => Get16(src) };
                Write(a, v); Write(a + 1, v >> 8);
                return;
            }
        }
        if (dst == "a" && LabelRef(src) is int sa) { A = Read(sa); return; }
        if (IsReg16(dst) && LabelRef(src) is int sa16) { Set16(dst, Read(sa16) | (Read(sa16 + 1) << 8)); return; }
        if (dst == "a" && src == "i")
        {
            // I は 0 のまま。P/V = IFF2
            A = 0; S = false; Z = true;
            PV = Iff && !(LdAiMissesIff?.Invoke() ?? false);
            return;
        }
        if (dst == "(de)" && src == "a") { Write(DE, A); return; }
        if (dst == "a" && src == "(de)") { A = Read(DE); return; }
        if (IsReg8(dst) && IsReg8(src)) { Set8(dst, Get8(src)); return; }
        if (IsReg8(dst) && Num(src) is int n8) { Set8(dst, n8); return; }
        if (IsReg16(dst) && Num(src) is int n16) { Set16(dst, n16); return; }
        if (IsReg16(dst) && IsName(src)) { Set16(dst, LabelAddress(src)); return; }
        // ld b,.length など、EQU で決まる 8 ビットの値。ここでは中身を使わない (OTIR で止める) ので 0 にしておく
        if (IsReg8(dst) && dst != "(hl)" && src.StartsWith('.')) { Set8(dst, 0); return; }
        throw new Xunit.Sdk.XunitException($"知らない命令: {line}");
    }

    /// <summary>`(ラベル)` か `(ラベル+n)` ならその番地。レジスターの `(hl)` などは null</summary>
    private int? LabelRef(string s)
    {
        var m = LabelRefRe.Match(s);
        if (!m.Success || m.Groups[1].Value is "hl" or "de" or "bc" or "sp" or "ix" or "iy" or "c") return null;
        var off = m.Groups[2].Success ? int.Parse(m.Groups[2].Value) : 0;
        return (LabelAddress(m.Groups[1].Value) + off) & 0xFFFF;
    }
}

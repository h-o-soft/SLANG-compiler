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

    /// <summary>
    /// true なら OTIR を止めずに動かす (1 バイトずつ <see cref="OnOut"/> へ送る)。false なら OTIR に来たところで止める
    /// </summary>
    public bool RunOtir { get; init; }

    /// <summary>JP・CALL の飛び先の書き方 → 本体の中のラベル (`pcm_core+19` → `.pcm_core.update` など、番地の足し算で飛ぶ所)</summary>
    public Dictionary<string, string> JumpAliases { get; init; } = new();

    private readonly Dictionary<string, int> _equ = new();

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
        var body = Clean(lines.Skip(start + 1).TakeWhile(l => !Regex.IsMatch(l, @"^;\s*@name\s")));
        Assert.NotEmpty(body);
        return body;
    }

    /// <summary>include/&lt;file&gt; の、いちばん長い `#ASM`〜`#END` の中身。整え方は <see cref="Routine"/> と同じ</summary>
    public static List<string> IncludeAsm(string repo, string file)
    {
        var text = File.ReadAllText(Path.Combine(repo, "include", file)).Replace("\r", "");
        var body = Regex.Matches(text, @"(?ms)^#ASM\n(.*?)^#END$")
            .Select(m => Clean(m.Groups[1].Value.Split('\n')))
            .MaxBy(b => b.Count);
        Assert.True(body is { Count: > 0 }, $"{file} に #ASM が無い");
        return body!;
    }

    private static List<string> Clean(IEnumerable<string> lines)
    {
        var body = new List<string>();
        foreach (var line in lines)
        {
            var l = line;
            var c = CommentStart(l);
            if (c >= 0) l = l[..c];
            l = LowerOutsideQuotes(Regex.Replace(l.Trim(), @"\s+", " "));
            // `ラベル: 命令` は、ラベルの行と命令の行に分ける (EQU の行はそのまま)
            if (Regex.Match(l, @"^([a-z_][\w.]*): (\S.*)$") is { Success: true } lm && !lm.Groups[2].Value.StartsWith("equ "))
            {
                body.Add(lm.Groups[1].Value + ":");
                l = lm.Groups[2].Value;
            }
            if (l != "") body.Add(l);
        }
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
    private static readonly Regex LabelRefRe = new(@"^\(([a-z_.][\w.]*)(?:\+(\d+))*\)$", RegexOptions.Compiled);
    private static readonly Regex NameRe = new(@"^[a-z_.][\w.]*$", RegexOptions.Compiled);

    /// <summary>注釈の `;` の位置 (引用符の中の `;` は注釈でない)。無ければ -1</summary>
    private static int CommentStart(string l)
    {
        char q = '\0';
        for (var i = 0; i < l.Length; i++)
        {
            var ch = l[i];
            if (q != '\0') { if (ch == q) q = '\0'; continue; }
            if (ch is '\'' or '"') { q = ch; continue; }
            if (ch == ';') return i;
        }
        return -1;
    }

    /// <summary>引用符 ('x'・"…") の外だけを小文字にする (CP 'A' の字を変えない)</summary>
    private static string LowerOutsideQuotes(string l) =>
        Regex.Replace(l, "('[^']*'|\"[^\"]*\")|([^'\"]+)", m => m.Groups[1].Success ? m.Value : m.Value.ToLowerInvariant());

    private static int? Num(string s)
    {
        if (s.Length == 3 && s[0] == '\'' && s[2] == '\'') return s[1];   // 'x'
        if (s.StartsWith('-') && Num(s[1..]) is int neg) return -neg;
        if (Regex.IsMatch(s, @"^\$[0-9a-f]+$")) return Convert.ToInt32(s[1..], 16);
        if (Regex.IsMatch(s, @"^%[01]+$")) return Convert.ToInt32(s[1..], 2);
        if (Regex.IsMatch(s, @"^[0-9][0-9a-f]*h$")) return Convert.ToInt32(s[..^1], 16);
        if (Regex.IsMatch(s, @"^[0-9]+$")) return int.Parse(s);
        return null;
    }

    private static readonly Regex PortRe = new(@"^\((\$[0-9a-f]+|[0-9][0-9a-f]*h?)\)$", RegexOptions.Compiled);
    private static readonly Regex IndexRe = new(@"^\((ix|iy)(?:([+-])(\$?[0-9a-f]+))?\)$", RegexOptions.Compiled);
    private static bool IsReg8(string r) => r is "a" or "b" or "c" or "d" or "e" or "h" or "l" or "(hl)" || IndexRe.IsMatch(r);

    /// <summary>`(ix+d)`・`(iy+d)` の番地</summary>
    private int IndexAddress(string r)
    {
        var m = IndexRe.Match(r);
        var d = m.Groups[3].Success ? Num(m.Groups[3].Value)!.Value : 0;
        if (m.Groups[2].Value == "-") d = -d;
        return ((m.Groups[1].Value == "ix" ? IX : IY) + d) & 0xFFFF;
    }
    private static bool IsReg16(string r) => r is "bc" or "de" or "hl";
    private static bool IsName(string s) => NameRe.IsMatch(s) && !IsReg8(s) && !IsReg16(s) && s is not ("sp" or "af" or "i" or "r");

    private int Get8(string r) => r switch
    {
        "a" => A, "b" => B, "c" => C, "d" => D, "e" => E, "h" => H, "l" => L,
        "(hl)" => Read(HL),
        _ when IndexRe.IsMatch(r) => Read(IndexAddress(r)),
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
            case var x when IndexRe.IsMatch(x): Write(IndexAddress(x), v); break;
            default: throw new Xunit.Sdk.XunitException($"知らないレジスター: {r}");
        }
    }

    /// <summary>8 ビットの値: レジスター・(HL)・数・数だけの式 (`$20+1` など)</summary>
    private int Operand8(string s, string line)
    {
        if (IsReg8(s)) return Get8(s);
        if (Num(s) is int n) return n & 0xFF;
        if (ConstValue(s) is int e) return e & 0xFF;
        throw new Xunit.Sdk.XunitException($"知らない命令: {line}");
    }

    /// <summary>数と EQU の定数と + - * だけの式の値 (ラベルの番地を含む式は null)</summary>
    private int? ConstValue(string s)
    {
        var tokens = Regex.Split(s, @"([+\-*])").Where(t => t != "").ToList();
        return tokens.Count > 0 && tokens.All(t => t is "+" or "-" or "*" || Num(t) != null || _equ.ContainsKey(t)) ? Eval(s) : null;
    }

    private int Get16(string r) => r switch
    {
        "bc" => BC, "de" => DE, "hl" => HL, "sp" => SP, "af" => (A << 8) | F, "ix" => IX, "iy" => IY,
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
            case "ix": IX = v; break;
            case "iy": IY = v; break;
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
        // データの置き場に属さない `名前 equ 数` (定数) も読む
        foreach (var l in body)
            if (EquLine.Match(l) is { Success: true } q && !_equ.ContainsKey(q.Groups[1].Value)
                && ConstValue(q.Groups[2].Value.Replace(" ", "")) is int qv)
                _equ[q.Groups[1].Value] = qv;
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
            // 空白は引用符の外だけ落とす (CP ' ' の字を残す)。',' も引用符の外だけで分ける
            var arg = sp < 0 ? "" : Regex.Replace(line[(sp + 1)..], "('[^']*')|\\s+", m => m.Groups[1].Success ? m.Value : "");
            var args = Regex.Matches(arg, "(?:'[^']*'|[^,'])+").Select(m => m.Value).ToArray();
            if (args.Length == 0) args = new[] { "" };
            if (sp < 0 && labels.ContainsKey(op.TrimEnd(':')))
            {
                OnLabel?.Invoke(op.TrimEnd(':'));
                continue;
            }
            switch (op)
            {
                case "reti" when arg == "":
                case "ret" when arg == "" || Cond(arg):
                    if (depth > 0) { pc = Pop(); depth--; break; }
                    Assert.True(SP == sp0, $"RET{(arg == "" ? "" : " " + arg)} のとき SP が ${SP:X4} (呼んだときは ${sp0:X4})");
                    return null;
                case "ret":
                    break;
                case "jr" or "jp":
                    {
                        var target = JumpAliases.GetValueOrDefault(args[^1], args[^1]);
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
                        var target = JumpAliases.GetValueOrDefault(args[^1], args[^1]);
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
                case "sub" when args.Length == 1:
                    {
                        var v = Operand8(args[0], line);
                        var r = A - v;
                        S = (r & 0x80) != 0; Z = (r & 0xFF) == 0; Cy = r < 0;
                        PV = ((A ^ v) & (A ^ r) & 0x80) != 0;
                        A = r & 0xFF;
                        break;
                    }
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
                case "adc" or "sbc" when args.Length == 2 && args[0] == "a":
                    {
                        var v = Operand8(args[1], line);
                        var c = Cy ? 1 : 0;
                        var r = op == "adc" ? A + v + c : A - v - c;
                        PV = op == "adc" ? (~(A ^ v) & (A ^ r) & 0x80) != 0 : ((A ^ v) & (A ^ r) & 0x80) != 0;
                        Cy = r > 0xFF || r < 0; A = r & 0xFF; S = (A & 0x80) != 0; Z = A == 0;
                        break;
                    }
                case "set" or "res" when args.Length == 2 && Num(args[0]) is int sbit && IsReg8(args[1]):
                    Set8(args[1], op == "set" ? Get8(args[1]) | (1 << sbit) : Get8(args[1]) & ~(1 << sbit));
                    break;
                case "out" when args.Length == 2 && args[1] == "a" && PortRe.IsMatch(args[0]):
                    Assert.True(OnOut != null, $"扱えない命令: {line}");
                    OnOut!((A << 8) | Num(args[0][1..^1])!.Value, A);
                    break;
                case "in" when args.Length == 2 && args[0] == "a" && PortRe.IsMatch(args[1]):
                    Assert.True(OnIn != null, $"扱えない命令: {line}");
                    A = OnIn!((A << 8) | Num(args[1][1..^1])!.Value) & 0xFF; // IN A,(n) はフラグを変えない
                    break;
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
                case "rlc" when args.Length == 1 && IsReg8(args[0]):
                    {
                        var v = Get8(args[0]);
                        Cy = (v & 0x80) != 0; v = ((v << 1) | (v >> 7)) & 0xFF; Set8(args[0], v); Szp(v);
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
                case "add" when args.Length == 2 && args[0] is "ix" or "iy" && args[1] is "bc" or "de" or "sp":
                    {
                        var r = (args[0] == "ix" ? IX : IY) + Get16(args[1]);
                        Cy = r > 0xFFFF;
                        Set16(args[0], r & 0xFFFF);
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
                case "push" when args.Length == 1 && (IsReg16(args[0]) || args[0] is "af" or "ix" or "iy"):
                    Push(Get16(args[0]));
                    break;
                case "pop" when args.Length == 1 && (IsReg16(args[0]) || args[0] is "af" or "ix" or "iy"):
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
                case "otir" when arg == "" && RunOtir:
                    Assert.True(OnOut != null, $"扱えない命令: {line}");
                    do
                    {
                        var v = Read(HL);
                        B = (B - 1) & 0xFF;
                        OnOut!(BC, v);
                        HL = HL + 1;
                    } while (B != 0);
                    Z = true;
                    break;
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
                case "lddr" when arg == "":
                    // BC = 0 で入ると 65536 回 (後ろから写す)
                    do
                    {
                        Write(DE, Read(HL));
                        DE = DE - 1;
                        HL = HL - 1;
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

    /// <summary>DB・DW の並び。`"..."` は 1 字ずつの数にする (中に `,` を持たない文字列だけ。字は小文字になっている)</summary>
    private static IEnumerable<string> DataItems(string list)
    {
        foreach (Match m in Regex.Matches(list, "\"[^\"]*\"|[^,]+"))
        {
            var v = m.Value.Trim();
            if (v.StartsWith('"'))
                foreach (var ch in v[1..^1]) yield return ((int)ch).ToString();
            else if (v != "")
                yield return v.Replace(" ", "");
        }
    }
    private static bool IsDataLine(string l) => (l.StartsWith("db ") && !l.StartsWith("db $ed,$92,")) || l.StartsWith("dw ");
    private static readonly Regex EquLine = new(@"^([a-z_.][\w.]*):? equ (.+)$", RegexOptions.Compiled);

    /// <summary>
    /// ラベルの行から、ラベル・DB・DW (NEXTREG の DB $ED,$92 は除く)・EQU の行が続く所を 1 つの置き場にまとめ、
    /// 書いた順に続けて置いて中身を書く (間のラベルは、その所の番地)。`名前 equ 式` の式の `$` はその行の所。
    /// DB・DW が 1 つも無ければ置かない
    /// </summary>
    private void PlaceData(List<string> body, int labelLine, string name)
    {
        if (_labelAddr.ContainsKey(name)) return;
        var offsets = new List<(string Label, int Offset)>();
        var equs = new List<(string Label, string Expr, int Offset)>();
        var items = new List<(string Value, bool Word)>();
        var size = 0;
        var j = labelLine;
        for (; j < body.Count; j++)
        {
            var l = body[j];
            var m = LabelLine.Match(l);
            if (m.Success) { offsets.Add((m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value, size)); continue; }
            if (EquLine.Match(l) is { Success: true } e) { equs.Add((e.Groups[1].Value, e.Groups[2].Value.Replace(" ", ""), size)); continue; }
            if (!IsDataLine(l)) break;
            var isDw = l.StartsWith("dw ");
            foreach (var v in DataItems(l[3..]))
            {
                items.Add((v, isDw));
                size += isDw ? 2 : 1;
            }
        }
        if (items.Count == 0) return;
        offsets.RemoveAll(o => o.Offset >= size && o.Label != name); // 最後のデータの後のラベル (次の断片など) は置き場に入れない
        foreach (var (label, offset) in offsets)
            if (_labelAddr.ContainsKey(label) && label != name) throw new Xunit.Sdk.XunitException($"{label} はもう置いてある");
        var a = LabelAddress(name, size);
        foreach (var (label, offset) in offsets) _labelAddr[label] = a + offset;
        foreach (var (label, expr, offset) in equs) _equ[label] = Eval(expr, a + offset) ?? throw new Xunit.Sdk.XunitException($"知らない式: {expr}");
        var at = a;
        foreach (var (v, word) in items)
        {
            var n = Eval(v, at) ?? throw new Xunit.Sdk.XunitException($"知らないデータ: {v}");
            Write(at++, n);
            if (word) Write(at++, n >> 8);
        }
    }

    /// <summary>
    /// 式の値: 数・ラベル (番地)・EQU の名前と、+ - * (* が先)。`$` は here。分からなければ null
    /// </summary>
    private int? Eval(string expr, int? here = null)
    {
        if (Num(expr) is int n) return n;
        var tokens = Regex.Split(expr, @"([+\-*])").Where(t => t != "").ToList();
        var pos = 0;
        int? Factor()
        {
            if (pos >= tokens.Count) return null;
            var t = tokens[pos++];
            if (t == "-") return -Factor();
            if (t == "$") return here;
            if (Num(t) is int v) return v;
            if (_equ.TryGetValue(t, out var q)) return q;
            if (NameRe.IsMatch(t) && !IsReg8(t) && !IsReg16(t)) return LabelAddress(t);
            return null;
        }
        int? Term()
        {
            var v = Factor();
            while (v != null && pos < tokens.Count && tokens[pos] == "*") { pos++; v *= Factor(); }
            return v;
        }
        var r = Term();
        while (r != null && pos < tokens.Count && tokens[pos] is "+" or "-")
        {
            var op = tokens[pos++];
            var t = Term();
            r = t == null ? null : op == "+" ? r + t : r - t;
        }
        return pos == tokens.Count ? r : null;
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
        if ((IsReg16(dst) || dst is "ix" or "iy") && LabelRef(src) is int sa16) { Set16(dst, Read(sa16) | (Read(sa16 + 1) << 8)); return; }
        if (dst == "a" && src == "i")
        {
            // I は 0 のまま。P/V = IFF2
            A = 0; S = false; Z = true;
            PV = Iff && !(LdAiMissesIff?.Invoke() ?? false);
            return;
        }
        if (dst == "sp" && src == "hl") { SP = HL; return; }
        if (dst == "(de)" && src == "a") { Write(DE, A); return; }
        if (dst == "a" && src == "(de)") { A = Read(DE); return; }
        if (IsReg8(dst) && IsReg8(src)) { Set8(dst, Get8(src)); return; }
        if (IsReg8(dst) && Num(src) is int n8) { Set8(dst, n8); return; }
        if (IsReg8(dst) && dst != "(hl)" && ConstValue(src) is int c8) { Set8(dst, c8); return; }
        if ((IsReg16(dst) || dst is "ix" or "iy") && Num(src) is int n16) { Set16(dst, n16); return; }
        if ((IsReg16(dst) || dst is "ix" or "iy") && IsName(src) && !_equ.ContainsKey(src)) { Set16(dst, LabelAddress(src)); return; }
        if ((IsReg16(dst) || dst is "ix" or "iy") && Eval(src) is int e16) { Set16(dst, e16); return; }
        // ld b,.length など、EQU で決まる 8 ビットの値。置き場の EQU で決まっていなければ 0 (OTIR で止めるときは中身を使わない)
        if (IsReg8(dst) && dst != "(hl)" && src.StartsWith('.')) { Set8(dst, _equ.GetValueOrDefault(src)); return; }
        throw new Xunit.Sdk.XunitException($"知らない命令: {line}");
    }

    /// <summary>`(ラベル)` か `(ラベル+n)` ならその番地。レジスターの `(hl)` などは null</summary>
    private int? LabelRef(string s)
    {
        if (PortRe.Match(s) is { Success: true } p && Num(p.Groups[1].Value) is int addr) return addr & 0xFFFF;   // (数)
        var m = LabelRefRe.Match(s);
        if (!m.Success || m.Groups[1].Value is "hl" or "de" or "bc" or "sp" or "ix" or "iy" or "c") return null;
        var off = m.Groups[2].Captures.Sum(c => int.Parse(c.Value));   // (名前+16+13) のように足す数が続いてもよい
        var name = m.Groups[1].Value;
        return ((_equ.TryGetValue(name, out var q) ? q : LabelAddress(name)) + off) & 0xFFFF;
    }
}

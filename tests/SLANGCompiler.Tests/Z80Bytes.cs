using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// 組んだ機械語を動かす小さな Z80 (<see cref="MiniZ80"/> は ASM の文を動かすので、走るときに写して書き換える
/// コードを試せない)。試すルーチンが使う命令だけを持ち、フラグは S・Z・C と、LD A,I の P/V だけ。知らない命令が出たら試験を落とす。
/// メモリーとポートは関数で渡す (スロットのまね)。<see cref="OnCall"/> は CALL の飛び先の番地で呼ばれ、true を返せば
/// その CALL は済んだ物とする (BDOS・BIOS・ドライバのまね)
/// </summary>
internal sealed class Z80Bytes
{
    public int A, B, C, D, E, H, L, SP, PC, IX, IY;
    public int A2, F2, B2, C2, D2, E2, H2, L2;
    public bool S, Z, Cy, Iff;
    /// <summary>P/V。LD A,I (IFF) だけが決める</summary>
    public bool PV;
    /// <summary>EI を通った数</summary>
    public int EiCount;
    /// <summary>動かした命令の数 (Call の中。OnCall で済ませた CALL は 1 つと数える)</summary>
    public long Steps;
    /// <summary>割り込みを止めたまま続けて動かした命令の数の、いちばん長い所 (Call の中)</summary>
    public int LongestDi;
    /// <summary>LD A,I の P/V を、IFF の代わりに 0 にするか (NMOS の Z80 の、LD A,I の最中に割り込みを受けたときのまね)</summary>
    public Func<bool>? LdAiMisses { get; init; }

    public required Func<int, int> Read { get; init; }
    public required Action<int, int> Write { get; init; }
    public Func<int, int>? In { get; init; }
    public Action<int, int>? Out { get; init; }
    public Func<int, Z80Bytes, bool>? OnCall { get; init; }
    public int MaxSteps { get; init; } = 1_000_000;

    public int HL { get => H << 8 | L; set { H = value >> 8 & 0xFF; L = value & 0xFF; } }
    public int DE { get => D << 8 | E; set { D = value >> 8 & 0xFF; E = value & 0xFF; } }
    public int BC { get => B << 8 | C; set { B = value >> 8 & 0xFF; C = value & 0xFF; } }
    private int F
    {
        get => (S ? 0x80 : 0) | (Z ? 0x40 : 0) | (PV ? 0x04 : 0) | (Cy ? 1 : 0);
        set { S = (value & 0x80) != 0; Z = (value & 0x40) != 0; PV = (value & 0x04) != 0; Cy = (value & 1) != 0; }
    }

    private int Fetch() { var v = Read(PC); PC = PC + 1 & 0xFFFF; return v; }
    private int Fetch16() { var lo = Fetch(); return Fetch() << 8 | lo; }
    private int Read16(int a) => Read(a) | Read(a + 1 & 0xFFFF) << 8;
    private void Write16(int a, int v) { Write(a, v & 0xFF); Write(a + 1 & 0xFFFF, v >> 8 & 0xFF); }
    public void Push(int v) { SP = SP - 2 & 0xFFFF; Write16(SP, v); }
    public int Pop() { var v = Read16(SP); SP = SP + 2 & 0xFFFF; return v; }

    /// <summary>
    /// at から呼ぶ (戻り番地を積んで飛ぶ)。積んだ所まで RET で戻ったら null、HALT に来たらその番地を返す
    /// </summary>
    public int? Call(int at)
    {
        var sp0 = SP;
        var diRun = 0;
        Push(0);
        PC = at;
        for (var steps = 0; ; steps++)
        {
            Assert.True(steps < MaxSteps, "終わらない");
            if (SP == sp0 && PC == 0) return null;
            if (Iff) diRun = 0; else if (++diRun > LongestDi) LongestDi = diRun;
            var pc = PC;
            Steps++;
            if (!Step()) return pc;
        }
    }

    private int Reg(int r) => r switch
    {
        0 => B, 1 => C, 2 => D, 3 => E, 4 => H, 5 => L, 6 => Read(HL), _ => A,
    };

    private void SetReg(int r, int v)
    {
        v &= 0xFF;
        switch (r)
        {
            case 0: B = v; break;
            case 1: C = v; break;
            case 2: D = v; break;
            case 3: E = v; break;
            case 4: H = v; break;
            case 5: L = v; break;
            case 6: Write(HL, v); break;
            default: A = v; break;
        }
    }

    private int Pair(int p) => p switch { 0 => BC, 1 => DE, 2 => HL, _ => SP };

    private void SetPair(int p, int v)
    {
        v &= 0xFFFF;
        switch (p)
        {
            case 0: BC = v; break;
            case 1: DE = v; break;
            case 2: HL = v; break;
            default: SP = v; break;
        }
    }

    private bool Cond(int cc) => cc switch
    {
        0 => !Z, 1 => Z, 2 => !Cy, 3 => Cy, 4 => !PV, 5 => PV, 6 => !S, 7 => S,
        _ => throw new Xunit.Sdk.XunitException($"扱えない条件 {cc}"),
    };

    private void Alu(int op, int v)
    {
        int r;
        switch (op)
        {
            case 0: r = A + v; Cy = r > 0xFF; A = r & 0xFF; break;        // ADD
            case 1: r = A + v + (Cy ? 1 : 0); Cy = r > 0xFF; A = r & 0xFF; break;   // ADC
            case 3: r = A - v - (Cy ? 1 : 0); Cy = r < 0; A = r & 0xFF; break;      // SBC
            case 2: r = A - v; Cy = r < 0; A = r & 0xFF; break;           // SUB
            case 4: A &= v; Cy = false; break;                            // AND
            case 5: A ^= v; Cy = false; break;                            // XOR
            case 6: A |= v; Cy = false; break;                            // OR
            case 7: r = A - v; Cy = r < 0; S = (r & 0x80) != 0; Z = (r & 0xFF) == 0; return;  // CP
            default: throw new Xunit.Sdk.XunitException($"扱えない演算 {op}");
        }
        S = (A & 0x80) != 0; Z = A == 0;
    }

    private void Call16(int to)
    {
        if (OnCall != null && OnCall(to, this)) return;
        Push(PC);
        PC = to;
    }

    /// <summary>1 命令。HALT なら false</summary>
    private bool Step()
    {
        var op = Fetch();
        switch (op)
        {
            case 0x00: return true;
            case 0x76: PC = PC - 1 & 0xFFFF; return false;
            case 0x07: Cy = (A & 0x80) != 0; A = (A << 1 | (Cy ? 1 : 0)) & 0xFF; return true;   // RLCA
            case 0x0F: Cy = (A & 1) != 0; A = A >> 1 | (Cy ? 0x80 : 0); return true;          // RRCA
            case 0x1F: { var c = Cy; Cy = (A & 1) != 0; A = A >> 1 | (c ? 0x80 : 0); return true; }  // RRA
            case 0x37: Cy = true; return true;                                                 // SCF
            case 0x3F: Cy = !Cy; return true;                                                  // CCF
            case 0x08: (A, A2) = (A2, A); { var f = F; F = F2; F2 = f; } return true;        // EX AF,AF'
            case 0xD9:
                (B, B2) = (B2, B); (C, C2) = (C2, C); (D, D2) = (D2, D);
                (E, E2) = (E2, E); (H, H2) = (H2, H); (L, L2) = (L2, L); return true;      // EXX
            case 0x18: { var e = (sbyte)Fetch(); PC = PC + e & 0xFFFF; return true; }
            case 0x10: { var e = (sbyte)Fetch(); B = B - 1 & 0xFF; if (B != 0) PC = PC + e & 0xFFFF; return true; }   // DJNZ
            case 0x20 or 0x28 or 0x30 or 0x38:
                { var e = (sbyte)Fetch(); if (Cond(op >> 3 & 3)) PC = PC + e & 0xFFFF; return true; }
            case 0x02: Write(BC, A); return true;                                              // LD (BC),A
            case 0x0A: A = Read(BC); return true;                                              // LD A,(BC)
            case 0x12: Write(DE, A); return true;                                              // LD (DE),A
            case 0x1A: A = Read(DE); return true;                                              // LD A,(DE)
            case 0x22: Write16(Fetch16(), HL); return true;
            case 0x2A: HL = Read16(Fetch16()); return true;
            case 0x32: Write(Fetch16(), A); return true;
            case 0x3A: A = Read(Fetch16()); return true;
            case 0x2F: A ^= 0xFF; return true;                                                 // CPL
            case 0xC3: PC = Fetch16(); return true;
            case 0xCD: { var to = Fetch16(); Call16(to); return true; }
            case 0xC9: PC = Pop(); return true;
            case 0xD3: Out!(Fetch(), A); return true;
            case 0xDB: A = In!(Fetch()) & 0xFF; return true;
            case 0xE3: { var v = Read16(SP); Write16(SP, HL); HL = v; return true; }        // EX (SP),HL
            case 0xE9: PC = HL; return true;                                                   // JP (HL)
            case 0xEB: (D, H) = (H, D); (E, L) = (L, E); return true;                          // EX DE,HL
            case 0xF3: Iff = false; return true;
            case 0xFB: Iff = true; EiCount++; return true;
            case 0xF5: Push(A << 8 | F); return true;
            case 0xF1: { var v = Pop(); A = v >> 8; F = v & 0xFF; return true; }
            case 0xCB:
                {
                    var o = Fetch();
                    var reg = o & 7;
                    var bit = o >> 3 & 7;
                    switch (o & 0xC0)
                    {
                        case 0x40: Z = (Reg(reg) >> bit & 1) == 0; return true;            // BIT b,r
                        case 0x80: SetReg(reg, Reg(reg) & ~(1 << bit)); return true;       // RES b,r
                        case 0xC0: SetReg(reg, Reg(reg) | 1 << bit); return true;          // SET b,r
                    }
                    var v = Reg(reg);
                    int res;
                    switch (bit)
                    {
                        case 2: res = (v << 1 | (Cy ? 1 : 0)) & 0xFF; Cy = (v & 0x80) != 0; break;   // RL
                        case 3: res = v >> 1 | (Cy ? 0x80 : 0); Cy = (v & 1) != 0; break;            // RR
                        case 4: res = v << 1 & 0xFF; Cy = (v & 0x80) != 0; break;                    // SLA
                        case 5: res = v >> 1 | v & 0x80; Cy = (v & 1) != 0; break;                   // SRA
                        case 7: res = v >> 1; Cy = (v & 1) != 0; break;                              // SRL
                        default: throw new Xunit.Sdk.XunitException($"扱えない命令 CB {o:X2}");
                    }
                    SetReg(reg, res);
                    S = (res & 0x80) != 0; Z = res == 0;
                    return true;
                }
            case 0xED:
                {
                    var o = Fetch();
                    switch (o)
                    {
                        case 0x57:                                                             // LD A,I (I は 0)
                            A = 0; S = false; Z = true;
                            PV = Iff && !(LdAiMisses?.Invoke() ?? false);
                            return true;
                        case 0x78:                                                             // IN A,(C) (ポートは BC の 16 ビット)
                            A = In!(BC) & 0xFF; S = (A & 0x80) != 0; Z = A == 0;
                            return true;
                        case 0x79: Out!(BC, A); return true;                                   // OUT (C),A (ポートは BC の 16 ビット)
                        case 0xB3:                                                             // OTIR
                            do { Out!(C, Read(HL)); HL = HL + 1 & 0xFFFF; B = B - 1 & 0xFF; } while (B != 0);
                            Z = true;
                            return true;
                        case 0xB0:                                                             // LDIR
                            do { Write(DE, Read(HL)); HL = HL + 1 & 0xFFFF; DE = DE + 1 & 0xFFFF; BC = BC - 1 & 0xFFFF; }
                            while (BC != 0);
                            return true;
                        case 0x42 or 0x52 or 0x62 or 0x72:                                    // SBC HL,rr
                            {
                                var r = HL - Pair(o >> 4 & 3) - (Cy ? 1 : 0);
                                Cy = r < 0; HL = r & 0xFFFF; Z = HL == 0; S = (HL & 0x8000) != 0;
                                return true;
                            }
                        case 0x43 or 0x53 or 0x73: Write16(Fetch16(), Pair(o >> 4 & 3)); return true;  // LD (nn),rr
                        case 0x4B or 0x5B or 0x7B: SetPair(o >> 4 & 3, Read16(Fetch16())); return true; // LD rr,(nn)
                    }
                    throw new Xunit.Sdk.XunitException($"扱えない命令 ED {o:X2} ({PC - 2:X4})");
                }
            case 0xDD or 0xFD:
                {
                    var o = Fetch();
                    var ix = op == 0xDD;
                    int Get() => ix ? IX : IY;
                    void Set(int v) { if (ix) IX = v & 0xFFFF; else IY = v & 0xFFFF; }
                    int Ea() { var d = (sbyte)Fetch(); return Get() + d & 0xFFFF; }
                    switch (o)
                    {
                        case 0x21: Set(Fetch16()); return true;
                        case 0x2A: Set(Read16(Fetch16())); return true;
                        case 0x22: Write16(Fetch16(), Get()); return true;                          // LD (nn),IX
                        case 0xE5: Push(Get()); return true;
                        case 0xE1: Set(Pop()); return true;
                        case 0x23: Set(Get() + 1); return true;                                     // INC IX
                        case 0x2B: Set(Get() - 1); return true;                                     // DEC IX
                        case 0xE3: { var v = Read16(SP); Write16(SP, Get()); Set(v); return true; } // EX (SP),IX
                        case 0xE9: PC = Get(); return true;                                         // JP (IX)
                        case 0xF9: SP = Get(); return true;                                         // LD SP,IX
                        case 0x09 or 0x19 or 0x29 or 0x39:                                          // ADD IX,rr
                            {
                                var rr = (o >> 4) switch { 0 => BC, 1 => DE, 2 => Get(), _ => SP };
                                var r = Get() + rr;
                                Cy = r > 0xFFFF; Set(r); return true;
                            }
                        case 0x36: { var a = Ea(); Write(a, Fetch()); return true; }               // LD (IX+d),n
                        case 0x34 or 0x35:                                                          // INC・DEC (IX+d)
                            {
                                var a = Ea();
                                var v = Read(a) + (o == 0x34 ? 1 : -1) & 0xFF;
                                Write(a, v); Z = v == 0; S = (v & 0x80) != 0; return true;
                            }
                        case 0xCB:                                                                  // DD CB d op
                            {
                                var a = Ea();
                                var o2 = Fetch();
                                var bit = o2 >> 3 & 7;
                                Assert.True((o2 & 7) == 6, $"扱えない命令 {op:X2} CB {o2:X2}");
                                switch (o2 & 0xC0)
                                {
                                    case 0x40: Z = (Read(a) >> bit & 1) == 0; return true;
                                    case 0x80: Write(a, Read(a) & ~(1 << bit)); return true;
                                    case 0xC0: Write(a, Read(a) | 1 << bit); return true;
                                }
                                throw new Xunit.Sdk.XunitException($"扱えない命令 {op:X2} CB {o2:X2}");
                            }
                    }
                    if ((o & 0xC7) == 0x46 && o != 0x76) { SetReg(o >> 3 & 7, Read(Ea())); return true; }   // LD r,(IX+d)
                    if ((o & 0xF8) == 0x70 && o != 0x76) { var a = Ea(); Write(a, Reg(o & 7)); return true; } // LD (IX+d),r
                    if ((o & 0xC7) == 0x86) { Alu(o >> 3 & 7, Read(Ea())); return true; }                    // ALU A,(IX+d)
                    throw new Xunit.Sdk.XunitException($"扱えない命令 {op:X2} {o:X2}");
                }
        }
        switch (op & 0xC0)
        {
            case 0x00:
                switch (op & 0x0F)
                {
                    case 0x01: SetPair(op >> 4, Fetch16()); return true;                    // LD rr,nn
                    case 0x03: SetPair(op >> 4, Pair(op >> 4) + 1); return true;            // INC rr
                    case 0x0B: SetPair(op >> 4, Pair(op >> 4) - 1); return true;            // DEC rr
                    case 0x09:                                                              // ADD HL,rr
                        {
                            var r = HL + Pair(op >> 4);
                            Cy = r > 0xFFFF; HL = r & 0xFFFF; return true;
                        }
                }
                switch (op & 7)
                {
                    case 4: { var v = Reg(op >> 3 & 7) + 1 & 0xFF; SetReg(op >> 3 & 7, v); Z = v == 0; S = (v & 0x80) != 0; return true; }
                    case 5: { var v = Reg(op >> 3 & 7) - 1 & 0xFF; SetReg(op >> 3 & 7, v); Z = v == 0; S = (v & 0x80) != 0; return true; }
                    case 6: SetReg(op >> 3 & 7, Fetch()); return true;                      // LD r,n
                }
                break;
            case 0x40: SetReg(op >> 3 & 7, Reg(op & 7)); return true;                      // LD r,r'
            case 0x80: Alu(op >> 3 & 7, Reg(op & 7)); return true;
            case 0xC0:
                switch (op & 7)
                {
                    case 0: if (Cond(op >> 3 & 7)) PC = Pop(); return true;                 // RET cc
                    case 1: { var v = Pop(); if ((op >> 4 & 3) == 3) { A = v >> 8; F = v & 0xFF; } else SetPair(op >> 4 & 3, v); return true; }
                    case 2: { var to = Fetch16(); if (Cond(op >> 3 & 7)) PC = to; return true; }  // JP cc
                    case 4: { var to = Fetch16(); if (Cond(op >> 3 & 7)) Call16(to); return true; }  // CALL cc
                    case 5: Push(Pair(op >> 4 & 3)); return true;                           // PUSH rr (AF は上)
                    case 6: Alu(op >> 3 & 7, Fetch()); return true;                         // ALU n
                }
                break;
        }
        throw new Xunit.Sdk.XunitException($"扱えない命令 {op:X2} ({PC - 1:X4})");
    }
}

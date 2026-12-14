; SLANG Runtime Library: MSX の DOS (MSX-DOS1・MSX-DOS2・Nextor・LSX-Dodgers の MSX 版・似非DOS) の始まりと終わり
;
; プログラムは 0100H から動く。DOS の上で BIOS を CALSLT で呼ぶと、その間 0000H〜3FFFH が BIOS に替わる。
; そのため、次の 2 つを、TPA の上端の 256 バイト (ページ 3。以下 P3) を使って扱う。
; - 割り込み (H.TIMI) から呼ぶドライバ: P3 に写した入口 (M2TRAMPT) が、ページ 0〜2 をプログラムの RAM に戻してから呼ぶ。
;   ランタイムが BDOS を呼んでいる間 (M2BDOS。DOS の中ではディスクの ROM・マッパーの区画が替わっている) は呼ばず、
;   BDOS から戻ったところで 1 回呼ぶ。
; - BIOS の LDIRVM に渡すメモリ (MSXLDIRVM): 0000H〜3FFFH の物は、P3 の受け渡しの場所に写してから渡す。
; P3 の並び: +0 入口 (126 バイトまで)、+126 INDOS (BDOS の中の深さ)、+127 PEND (BDOS の中で割り込みが来た)、
; +128 受け渡し (128 バイト)。スタック (512 バイト) は P3 の下で、全部ページ 3 に入れる。

; @name SLANGINIT
; @resident local
; @calls sWORK,LSXCALLS,MSX2EXIT,MSX2ABORT,M2TRSETUP
; 初めに、WORK・スタック (512 バイト)・P3 (256 バイト) が TPA に収まるか (__WORKEND__ + 768 ≤ (0006H)。
; (0006H) は BDOS の入口で、TPA の上端の次) と、スタックの下の端がページ 3 にあるか ((0006H) - 768 ≥ C000H) を見る。
; どちらかを越えれば、何も書かずに字を出して DOS に戻る
LD HL,__WORKEND__
LD DE,768
ADD HL,DE
JR C,.nomem
EX DE,HL
LD HL,($0006)
OR A
SBC HL,DE
JR C,.nomem
LD HL,($0006)
LD DE,$C000+768
OR A
SBC HL,DE
JR NC,.fit
.nomem
LD DE,.nomemmsg
LD C,$09
CALL $0005
JP 0
.nomemmsg
DB "Not enough memory",$0D,$0A,"$"
.fit

; WORK ZERO CLEAR (長さは走るときに求める)
LD HL,__WORKEND__-1
LD DE,__WORK__
OR A
SBC HL,DE
LD B,H
LD C,L
LD HL,__WORK__
LD DE,__WORK__+1
XOR A
LD (HL),A
LDIR

; 終わるときに戻す物を控える: WBOOT の飛び先 ($0001)・H.TIMI の 5 バイト・画面のモード (SCRMOD)
LD HL,($0001)
LD (WBOOTBK),HL
LD HL,$FD9F
LD DE,HTIMIBK
LD BC,5
LDIR
LD A,($FCAF)
LD (SCRMODBK),A

; P3 = (0006H) - 256。スタックは P3 の下 (SLANGINIT は DOS へ RET で戻らないので、SP を替えてよい)。
; 入口を写し、スロットを書き込む
LD HL,($0006)
DEC H
LD (M2TRAMP),HL
LD SP,HL
CALL M2TRSETUP

; MSX-DOS2 (_DOSVER の B が 2 以上) なら、中断のルーチンを登録する (Ctrl+C・ディスクの誤りの中止など)
LD B,0
LD C,$6F
CALL $0005
LD A,B
CP 2
JR C,.nodos2
LD DE,MSX2ABORT
LD C,$63
CALL $0005
.nodos2
; ウォームブート (0000H) も、戻してから DOS へ行くようにする
LD HL,MSX2EXIT
LD ($0001),HL

<<CALLINITIALIZER>>

LD HL,F0C0H
LD (_CTCVEC),HL

LD IY,__IYWORK

CALL MAIN
JP MSX2EXIT


; @name M2TRAMPT
; @resident shared
; @calls M2TRDEFS
; 割り込み (H.TIMI) の入口の型。SLANGINIT が P3 に写し、M2TRSETUP・MSXTIMIHOOK が中の即値と番地を書き込む
; (番地によらない形。書き込む所は M2TRPUT が走るときに求める。断片を先にまとめる使い方のため、2 つの名前の差の式と、
; 名前を含む #IF を書かない。型の大きさ (126 バイトまで) は試験で見る)。
; INDOS が 0 なら、A8H (と、拡張されていれば FFFFH) を始まりの値にしてドライバを呼び、元に戻す。
; INDOS が 0 でなければ、ドライバを呼ばずに PEND を 1 にする。どちらも最後に元の H.TIMI (末尾の 5 バイト) へ続く。
; A は VDP の状態で、元のフックに渡すので保つ。ドライバはレジスタを壊してよい (控えはスタックに置く)
PUSH AF
M2T_INDOSA:
LD A,($0000)
OR A
JR NZ,M2T_INDOS
IN A,($A8)
PUSH AF
M2T_A8:
LD A,0
OUT ($A8),A
M2T_EXP:
JR M2T_NOSUB
LD A,($FFFF)
CPL
PUSH AF
M2T_SUB:
LD A,0
LD ($FFFF),A
M2T_DRV1:
CALL M2T_NONE
POP AF
LD ($FFFF),A
JR M2T_BACK
M2T_INDOS:
LD A,1
M2T_PENDW:
LD ($0000),A
JR M2T_CHAIN
M2T_NOSUB:
M2T_DRV2:
CALL M2T_NONE
M2T_BACK:
POP AF
OUT ($A8),A
M2T_CHAIN:
POP AF
M2T_OLD:
RET
RET
RET
RET
RET
M2TRAMPT_END:
M2T_NONE:
RET


; @name M2TRDEFS
; @resident shared
; P3 の中の位置
M2T_INDOSOFS EQU 126
M2T_BUFOFS EQU 128
M2T_BUFLEN EQU 128


; @name M2TRPUT
; @resident shared
; @calls sWORK,M2TRAMPT,M2TRDEFS
; HL = 型 (M2TRAMPT) の中の番地 → HL = P3 に写した入口の中の同じ所 (P3 + HL - M2TRAMPT)。A・BC・DE は保つ
PUSH DE
LD DE,M2TRAMPT
OR A
SBC HL,DE
LD DE,(M2TRAMP)
ADD HL,DE
POP DE
RET


; @name M2TRSETUP
; @resident shared
; @calls sWORK,M2TRAMPT,M2TRPUT
; 入口の型を P3 に写し、INDOS・PEND を 0 にして、次を書き込む。
; - INDOS・PEND の番地
; - 始まりの A8H (ページ 0〜3 がプログラムの RAM)
; - ページ 3 の基本スロットが拡張されていれば、始まりの副スロット (FFFFH を反転) と、FFFFH の所を通る形 (JR の飛び先 0)。
;   拡張されていなければ、入口は FFFFH に触らない
; - ページ 0 の基本スロットがページ 3 と違い、かつ拡張されていれば、FFFFH でページ 0 の副スロットを直せないので
;   M2TRBAD を立てる (MSXTIMIHOOK が止める)
LD HL,M2TRAMPT_END
LD DE,M2TRAMPT
OR A
SBC HL,DE
LD B,H
LD C,L
LD HL,M2TRAMPT
LD DE,(M2TRAMP)
LDIR
LD HL,(M2TRAMP)
LD DE,M2T_INDOSOFS
ADD HL,DE
LD (HL),0
INC HL
LD (HL),0
DEC HL
EX DE,HL
LD HL,M2T_INDOSA+1
CALL M2TRPUT
LD (HL),E
INC HL
LD (HL),D
INC DE
LD HL,M2T_PENDW+1
CALL M2TRPUT
LD (HL),E
INC HL
LD (HL),D
IN A,($A8)
LD HL,M2T_A8+1
CALL M2TRPUT
LD (HL),A
; ページ 3 の基本スロットの拡張
RLCA
RLCA
AND 3
LD E,A
LD D,0
LD HL,$FCC1
ADD HL,DE
BIT 7,(HL)
JR Z,.noexp
LD HL,M2T_EXP+1
CALL M2TRPUT
LD (HL),0
LD A,($FFFF)
CPL
LD HL,M2T_SUB+1
CALL M2TRPUT
LD (HL),A
.noexp
; ページ 0 の基本スロット (E はページ 3 の基本スロット)
IN A,($A8)
AND 3
CP E
RET Z
LD E,A
LD D,0
LD HL,$FCC1
ADD HL,DE
BIT 7,(HL)
RET Z
LD A,1
LD (M2TRBAD),A
RET


; @name M2BDOS
; @resident shared
; @calls sWORK,M2TRDEFS
; ランタイムの BDOS の入口 (msx2 の LSXCALLS の BDOS)。INDOS を 1 増やして BDOS を呼び、戻ったら 1 減らす。
; 0 に戻ったとき、BDOS の中で割り込みが来ていれば (PEND)、ドライバを 1 回呼ぶ (ページ 0〜2 はプログラムの RAM)。
; BDOS の返した AF・BC・DE・HL・IX・IY・裏のレジスタは保つ。戻るときは EI。
; msx2 のランタイムの CALL BDOS は、ここの BDOS: に来る (LSXCALLS は @calls でこの断片を持つ)
BDOS:
PUSH HL
PUSH DE
LD HL,(M2TRAMP)
LD DE,M2T_INDOSOFS
ADD HL,DE
INC (HL)
POP DE
POP HL
CALL $0005
DI
PUSH HL
PUSH DE
PUSH AF
LD HL,(M2TRAMP)
LD DE,M2T_INDOSOFS
ADD HL,DE
DEC (HL)
JR NZ,.ret
INC HL
LD A,(HL)
OR A
JR Z,.ret
LD (HL),0
LD HL,(M2TRDRV)
LD A,H
OR L
JR Z,.ret
PUSH BC
PUSH IX
PUSH IY
EX AF,AF'
PUSH AF
EX AF,AF'
EXX
PUSH BC
PUSH DE
PUSH HL
EXX
CALL .drv
EXX
POP HL
POP DE
POP BC
EXX
EX AF,AF'
POP AF
EX AF,AF'
POP IY
POP IX
POP BC
.ret
POP AF
POP DE
POP HL
EI
RET
.drv
JP (HL)


; @name MSXTIMIHOOK
; @resident shared
; @calls sWORK,M2TRPUT,MSX2EXIT,LSXCALLS
; HL = ドライバ (RET で終わる)。H.TIMI から P3 の入口を通して呼ぶようにする。DI の中で呼ぶ。
; 2 回目からは、ドライバの番地を書き換えるだけ (元の H.TIMI は 1 回目に控えた物のまま)
LD A,(M2TRBAD)
OR A
JR NZ,.bad
LD (M2TRDRV),HL
EX DE,HL
LD HL,M2T_DRV1+1
CALL M2TRPUT
LD (HL),E
INC HL
LD (HL),D
LD HL,M2T_DRV2+1
CALL M2TRPUT
LD (HL),E
INC HL
LD (HL),D
LD A,(M2TRHOOKED)
OR A
RET NZ
INC A
LD (M2TRHOOKED),A
LD HL,M2T_OLD
CALL M2TRPUT
EX DE,HL
LD HL,$FD9F
LD BC,5
LDIR
LD A,$C3
LD ($FD9F),A
LD HL,(M2TRAMP)
LD ($FDA0),HL
RET
.bad
LD DE,.badmsg
LD C,$09
CALL BDOS
JP MSX2EXIT
.badmsg
DB "Unsupported slot layout",$0D,$0A,"$"


; @name MSXTIMIUNHOOK
; @resident shared
; @calls sWORK,M2TRPUT
; MSXTIMIHOOK で差し込んでいれば、H.TIMI を元に戻す (DI の中で呼ぶ)。差し込んでいなければ何もしない
LD A,(M2TRHOOKED)
OR A
RET Z
XOR A
LD (M2TRHOOKED),A
LD H,A
LD L,A
LD (M2TRDRV),HL
LD HL,M2T_OLD
CALL M2TRPUT
LD DE,$FD9F
LD BC,5
LDIR
RET


; @name MSXLDIRVM
; @resident shared
; @calls sWORK,M2TRDEFS
; HL = 元、DE = VRAM、BC = 長さ。プログラムから見えるメモリを VRAM へ送る (BIOS の LDIRVM)。長さ 0 は何もしない。
; 元が 4000H 以上ならそのまま LDIRVM に渡す (ページ 1〜3 は BIOS の間も見える)。4000H より下は、128 バイトずつ
; P3 の受け渡しに写してから渡す。IX は壊す
LD A,B
OR C
RET Z
.loop
LD A,H
CP $40
JR NC,.direct
PUSH BC
LD A,B
OR A
JR NZ,.n128
LD A,C
CP M2T_BUFLEN+1
JR C,.nset
.n128
LD BC,M2T_BUFLEN
.nset
PUSH BC
PUSH DE
CALL .buf
LDIR
POP DE
POP BC
PUSH HL
PUSH DE
PUSH BC
CALL .buf
EX DE,HL
POP BC
POP DE
PUSH DE
PUSH BC
CALL .ldirvm
POP BC
POP HL
ADD HL,BC
EX DE,HL
POP HL
EX (SP),HL
OR A
SBC HL,BC
LD B,H
LD C,L
POP HL
LD A,B
OR C
JR NZ,.loop
RET
.direct
.ldirvm
PUSH IY
LD IX,$005C
LD IY,($FCC0)
CALL $001C
POP IY
EI
RET
.buf
; DE = P3 の受け渡し
PUSH HL
LD HL,(M2TRAMP)
LD DE,M2T_BUFOFS
ADD HL,DE
EX DE,HL
POP HL
RET


; @name LSXCALLS
; @resident shared
; @calls M2BDOS
; ランタイムの BDOS は M2BDOS を通す (BDOS: は M2BDOS の断片の頭。SLANGINIT の中の 3 つだけは $0005 を直に呼ぶ)
PRNOUT EQU $05
INPOUT EQU $06
DIRIO EQU $06
DIRIN	EQU	$07
GETS EQU $0A
CONST	EQU	$0B
FCB1	EQU	005CH
FCB2	EQU	006CH
DTA1	EQU	0080H


; @name STOP
; @resident shared
; @param_count 0
; @calls MSX2EXIT
JP MSX2EXIT


; @name MSX2EXIT
; @resident shared
; @calls MSX2RESTORE,sWORK
; 終わり (MAIN から戻る・STOP・($0001) を通るウォームブート)。H.TIMI・PSG・画面を戻し、キーバッファを空にして、
; ($0001) を始まりの値に戻して DOS へ
CALL MSX2RESTORE
LD HL,(WBOOTBK)
LD ($0001),HL
JP 0


; @name MSX2ABORT
; @resident shared
; @calls MSX2RESTORE
; MSX-DOS2 の中断のルーチン (_DEFAB で登録)。戻した後、A・B (中断の理由) を保って RET で戻り、DOS が中断を続ける
PUSH AF
PUSH BC
PUSH DE
PUSH HL
PUSH IX
PUSH IY
CALL MSX2RESTORE
POP IY
POP IX
POP HL
POP DE
POP BC
POP AF
RET


; @name MSX2RESTORE
; @resident shared
; @calls sWORK
; H.TIMI の 5 バイトを始まりの値に戻し、PSG の音量 (レジスタ 8〜10) を 0 にして、キーバッファを空にする。
; 画面のモードが始まりと違えば CHGMOD で戻す (同じなら画面を消さない)。
; VDP の部品 (libmsx_vdp) が VDPEXITHOOK でつないだ戻し (M2EXITVDP、0 = 無し) を、CHGMOD の前に A = 0、
; 後に A = 1 で呼ぶ (モードが同じで CHGMOD を呼ばないときも A = 1 で呼ぶ)。M2EXITVDP は SLANGINIT が WORK を
; 0 にした後でつなぐので、ここへ来るときはいつも決まった値
DI
LD HL,HTIMIBK
LD DE,$FD9F
LD BC,5
LDIR
LD A,8
.vol
OUT ($A0),A
LD C,A
XOR A
OUT ($A1),A
LD A,C
INC A
CP 11
JR C,.vol
; キーバッファを空にする。BIOS の KILBUF と同じく、書き込み位置 PUTPNT (F3F8H) の値を読み出し位置 GETPNT (F3FAH) へ写す。
; STICK・STRIG はキーボードを直接読み、キーバッファの入力を読み出さないので、実行中に押したキーが残り、
; DOS に戻った後に DOS への入力として処理される (上カーソルなら COMMAND2 がコマンド履歴をさかのぼる)。
; 割り込み処理がキーバッファに足すのと重ならないように、割り込みを禁止している間に行う
LD HL,($F3F8)
LD ($F3FA),HL
EI
XOR A
CALL .vdp
LD A,(SCRMODBK)
LD HL,$FCAF
CP (HL)
JR Z,.same
LD IX,$005F
LD IY,($FCC0)
CALL $001C
EI
.same
LD A,1
.vdp
LD HL,(M2EXITVDP)
INC H
DEC H
JR NZ,.call
INC L
DEC L
RET Z
.call
JP (HL)


; @name VDPEXITHOOK
; @resident shared
; @calls sWORK
; 終わるときの VDP の戻し (HL) を MSX2RESTORE につなぐ (libmsx_vdp の始まりの処理が呼ぶ)。msxrom では何もしない
LD (M2EXITVDP),HL
RET


; @name sSYSTEM
; @resident shared
; @param_count 0
; @calls LSXCALLS
EXX
PUSH	BC
PUSH	DE
PUSH	HL
PUSH	IX
PUSH	IY
EXX
CALL	BDOS
EXX
POP	IY
POP	IX
POP	HL
POP	DE
POP	BC
EXX
RET


; @name sMSG
; @resident shared
; @param_count 0
; @calls LSXCALLS,sMSX
PUSH	HL
LD	H,$0D
JR	sMSG1


; @name sMSX
; @resident shared
; @param_count 0
; @calls LSXCALLS,sPRINT
PUSH	HL
LD	H,0
sMSG1:
PUSH	AF
PUSH	DE
sMSX1:
LD	A,(DE)
CP	H
JR	Z,sMSX2
CALL	sPRINT
INC	DE
JR	sMSX1
sMSX2:
POP	DE
POP	AF
POP	HL
RET


; @name sLPTOF
; @resident shared
; @param_count 0
RET


; @name sLPTON
; @resident shared
; @param_count 0
RET


; @name sWIDCH
; @resident shared
; @param_count 0
RET


; @name sMPRNT
; @resident shared
; @param_count 0
; @calls sPRINT
EX	(SP),HL
.mprnt1
LD	A,(HL)
INC	HL
OR	A
CALL	NZ,sPRINT
OR	A
JR	NZ,.mprnt1
EX	(SP),HL
RET


; @name sNL
; @resident shared
; @param_count 0
; @calls sZPRINT,sWORK,sPCLR
PUSH	AF
LD	A,(sXYADR)
OR	A
JR	Z,.nlx
CALL	sZPRINT
DB	$0D,$0A,0
CALL	sPCLR
.nlx
POP	AF
RET


; @name sPRINTS
; @resident shared
; @param_count 0
; @calls sPRINT
PUSH	AF
LD	A,$20
LTNL1:
CALL	sPRINT
POP	AF
RET


; @name sLTNL
; @resident shared
; @param_count 0
; @calls sPRINTS
PUSH	AF
LD	A,$0D
JR	LTNL1


; @name sCSR
; @resident shared
; @param_count 0
; @calls sWORK
LD	HL,(sXYADR)
RET


; @name sLOC
; @resident shared
; @param_count 0
; @calls sWORK,sPCLR,sZPRINT
CALL	sPCLR
LD	A,H
ADD	A,$20
LD	(sLOCY),A
LD	A,L
ADD	A,$20
LD	(sLOCX),A
CALL	sZPRINT
DB	$1B,"Y"
sLOCY:	DB	$20
sLOCX:	DB	$20
DB	0
AND	A		;CF=0
RET


; @name sPAUSE
; @resident shared
; @param_count 0
; @calls sBRKEY,sGETKY,sINKEY,sBRKEY
CALL	sBRKEY
JR	Z,.pause2
CP	$20
JR	NZ,.pause1
.null
CALL	sGETKY
OR	A
JR	NZ,.null
CALL	sINKEY
CALL	BRKEY1
JR	Z,.pause2

.pause1
EX	(SP),HL
INC	HL
INC	HL
EX	(SP),HL
RET

.pause2
EX	(SP),HL
LD	A,(HL)
INC	HL
LD	H,(HL)
LD	L,A
EX	(SP),HL
RET


; @name sBRKEY
; @resident shared
; @param_count 0
; @calls sGETKY
CALL	sGETKY
BRKEY1:
  CP	$1B
  RET	Z
  CP	3
  RET


; @name sHEX
; @resident shared
; @param_count 0
; @calls sCAP
CALL	sCAP
SUB	$30
RET	C
CP	$0A
CCF
RET	NC
CP	$11
RET	C
SUB	7
CP	$10
CCF
RET


; @name sCAP
; @resident shared
; @param_count 0
CP	"a"
RET	C
CP	"z"+1
RET	NC
SUB	$20
RET


; @name sZPRINT
; @resident shared
; @param_count 0
; @calls sSYSTEM
EX	(SP),HL
.zprnt1
LD	A,(HL)
INC	HL
OR	A
JR	Z,.zprnt2
CALL	.zprnt3
JR	.zprnt1
.zprnt2
EX	(SP),HL
RET

.zprnt3
PUSH	BC
PUSH	DE
PUSH	HL
LD	E,A
LD	C,INPOUT
CALL sSYSTEM
POP	HL
POP	DE
POP	BC
RET


; @name BEEP
; @resident shared
; @param_count 0
; @calls sPRNT0
PUSH	AF
LD	A,7
JR	sPRNT01


; @name sPRNT0
; @resident shared
; @param_count 0
; @calls sPRINT
PUSH	AF
CP	$20
JR	NC,sPRNT01
LD	A,$20
sPRNT01:
CALL	sPRINT
POP	AF
RET


; @name sGETL
; @resident shared
; @param_count 0
; @calls sPRINT,sWORK,sFGETL,sKYBFC,MSX2EXIT,M2TRDEFS
PUSH	BC
PUSH	HL
PUSH	DE

;----------------
;Breakを抑制 (入力の間だけ ($0001) を自分の行き先に。WBOOTBK は始まりに控えた物のまま)
LD	HL,.zgetlbrk
LD	(00001H),HL
LD	(sSPBK),SP
;----------------

CALL	sFGETL
JR	NC,.zgetl2
CALL	sKYBFC

LD	DE,sKBFAD0
LD	A,80
LD	(DE),A
LD	C,GETS
CALL	sSYSTEM
.zgetl2
JR	.zgetnobrk

;----------------
;Break押されて飛んできたのでSPを戻す
.zgetlbrk
LD	HL,(sSPBK)
LD	SP,HL
; BDOS から戻らずに来た (DOS が CTRL+C で 0000H へ飛んだ) ので、BDOS の中の深さ (INDOS) を 0 に戻す。
; 戻さないと、割り込みのドライバが BDOS から戻るのを待ったままになる
LD	HL,(M2TRAMP)
LD	DE,M2T_INDOSOFS
ADD	HL,DE
LD	(HL),0
LD	A,01BH
LD	(sKBFADX),A	; ESC(break)
;----------------
.zgetnobrk

; ($0001) を、終わりの戻しのルーチンに戻す
LD	HL,MSX2EXIT
LD	(00001H),HL

POP	DE
PUSH	DE
LD	B,80
LD	A,(sKBFADX)	;break
CP	$0D
JR	Z,.getp0
CP	9
JR	Z,.getp0
CP	$20
JR	NC,.getp0
LD	A,$1B
LD	(DE),A
INC	DE
DEC	B
JR	.getl2
.getp0
LD	A,(sXYADR)
OR	A
JR	Z,.getl0
LD	C,A
LD	HL,sPRBF
.getp1
LD	A,(HL)
INC	HL
LD	(DE),A
INC	DE
DEC	B
JR	Z,.getl3
DEC	C
JR	NZ,.getp1
.getl0
LD	HL,sKBFADX
.getl1
LD	A,(HL)
INC	HL
CP	9
JR	NZ,.getlt
LD	A,$20
JR	.getlt2
.getlt
CP	$20
JR	C,.getl2
.getlt2
LD	(DE),A
INC	DE
DJNZ	.getl1
JR	.getl3
.getl2
XOR	A
LD	(DE),A
INC	DE
DJNZ	.getl2
.getl3
POP	DE
POP	HL
POP	BC
LD	A,$0D
JP	sPRINT


; @name sFGETL
; @resident shared
; @param_count 0
; @calls sWORK,sBRKEY,sINKBF
CALL	.fgetl1
RET	C

LD	HL,$0D00
LD	(sKBFAD1),HL
RET
.fgetl1
CALL	sBRKEY
SCF
RET	Z
CALL	sINKBF
;
CP	$0D
RET	Z
CP	$0A
JR	Z,.fgetl1
;
OR	A
SCF
RET	Z
CP	$1A
SCF
RET	Z
;
CP	$09
JR	NZ,.fgetl2
LD	A,$20
.fgetl2
CALL	sPRINT
JR	.fgetl1


; @name sINKBF
; @resident shared
; @param_count 0
; @calls sWORK
PUSH	HL
LD	HL,(sSUBPS)
LD	A,H
XOR	L
JR	Z,.inkbf1
LD	A,H
INC	A
LD	(sSUBPS+1),A
LD	L,A
LD	H,sSUBBF/256
LD	A,(HL)
SCF
.inkbf1
POP	HL
RET


; @name sASC
; @resident shared
; @param_count 0
AND	$0F
OR	$30
CP	$3A
RET	C
ADD	A,7
RET


; @name sGETKY
; @resident shared
; @param_count 0
; @calls LSXCALLS,sFLGET
PUSH	BC
PUSH	DE
PUSH	HL
LD	E,$FF
LD	C,INPOUT
JR	GETKY1


; @name sFLGET
; @resident shared
; @param_count 0
; @calls sSYSTEM
PUSH	BC
PUSH	DE
PUSH	HL
LD	C,DIRIN
GETKY1:
CALL	sSYSTEM
POP	HL
POP	DE
POP	BC
CP	4
JR	NZ,.fl1
LD	A,$1C
RET
.fl1
CP	5
JR	NZ,.fl2
LD	A,$1E
RET
.fl2
CP	$13
JR	NZ,.fl3
LD	A,$1D
RET
.fl3
CP	$18
JR	NZ,.fl4
LD	A,$1F
RET
.fl4
AND	A
RET


; @name sINKEY
; @resident shared
; @param_count 0
; @calls sGETKY
CALL	sGETKY
OR	A
JR	Z,sINKEY
RET


; @name sLPRNT
; @resident shared
; @param_count 0
; @calls sSYSTEM
PUSH	BC
PUSH	DE
PUSH	HL
LD	E,A
LD	C,$05		;PRNOUT
CALL	sSYSTEM
POP	HL
POP	DE
POP	BC
ADD	A,$01
RET


; @name sKYBFC
; @resident shared
; @param_count 0
; @calls sSYSTEM,sWORK
PUSH	AF
PUSH	BC
PUSH	DE
PUSH	HL
LD	HL,0
LD	(sSUBPS),HL
.keybc1
LD	E,$FF
LD	C,$06
CALL	sSYSTEM
OR	A
JR	NZ,.keybc1
POP	HL
POP	DE
POP	BC
POP	AF
RET


; @name sPRINT
; @resident shared
; @param_count 0
; @calls sWORK,sCTRL,sSYSTEM
PUSH	BC
PUSH	DE
PUSH	HL
PUSH	AF
LD	E,A
CP	$1B
JR	C,sCTRL
.print1
LD	HL,(sXYADR)
LD	H,0
LD	A,L
SUB	80
JR	C,.pr1
LD	L,0
.pr1
INC	L
LD	(sXYADR),HL
DEC	L
LD	BC,sPRBF
ADD	HL,BC
LD	(HL),E
sPRINT2:
LD	C,$06		;INPOUT
CALL	sSYSTEM
sPRINT3:
POP	AF
POP	HL
POP	DE
POP	BC
AND	A
RET


; @name sPCLR
; @resident shared
; @param_count 0
; @calls sWORK
XOR	A
LD	(sXYADR),A
RET


; @name sCTRL
; @resident shared
; @param_count 0
; @calls sWORK,sPCLR,sSYSTEM,sPRINT,sZPRINT
CP	$0D
JR	Z,.CTRL_M
CP	7
JR	Z,sPRINT2
CP	$0C
JR	Z,.CTRL_L
CP	$1A
JR	Z,.CTRL_Z
CP	$0B
JR	Z,.CTRL_K
CP	9
JR	Z,.CTRL_I
JR	sPRINT3
.CTRL_M
CALL	sPCLR
LD	C,$06		;INPOUT
CALL	sSYSTEM
LD	E,$0A		;CRLF
JR	sPRINT2
.CTRL_L
CALL	sPCLR
CALL	sZPRINT
.CTLX1
DB	$1B,"E",0
JR	sPRINT3
.CTRL_Z
CALL	sZPRINT
.CTZX1
DB	$1B,"J",0
JR	sPRINT3
.CTRL_K
CALL	sPCLR
CALL	sZPRINT
.CTKX1
DB	$1B,"H",0
JR	sPRINT3
.CTRL_I
LD	A,(sXYADR)
AND	7
LD	B,A
LD	A,8
SUB	B
LD	B,A
.CTRL_I1
LD	A,$20
CALL	sPRINT
DJNZ	.CTRL_I1
JR	sPRINT3


; @name sBOOT
; @resident shared
; @param_count 0
LD	HL,0
LD	($0001),HL
JP	0


; @name sHLHEX
; @resident shared
; @param_count 0
; @calls sHEX
PUSH	HL
PUSH	DE
CALL	HLHEX5
JR	C,HLHEX3
LD	L,A
LD	H,0
HLHEX1:
CALL	HLHEX6
JR	C,HLHEX2
ADD	HL,HL
ADD	HL,HL
ADD	HL,HL
ADD	HL,HL
ADD	A,L
LD	L,A
LD	A,$00
ADC	A,H
LD	H,A
JR	HLHEX1
HLHEX2:
POP	AF
POP	AF
XOR	A
RET
HLHEX3:
POP	DE
POP	HL
SCF
RET
HLHEX4:
INC	DE
HLHEX5:
LD	A,(DE)
CP	$20
JR	Z,HLHEX4
HLHEX6:
LD	A,(DE)
CALL	sHEX
RET	C
INC	DE
RET


; @name sWORK
; @resident shared
; @param_count 0
; @works sXYADR:2,sKBFAD:128,sKBFAD0:1,sKBFAD1:1,sKBFADX:81,sPRBF:80,sSUBPS:2,sSUBBF:256,sSPBK:2,WBOOTBK:2,_CTCVEC:2,HTIMIBK:5,SCRMODBK:1,M2TRAMP:2,M2TRDRV:2,M2TRHOOKED:1,M2TRBAD:1,M2EXITVDP:2
sCRTCD: DB $6F



; SLANG Runtime Library: MSX の DOS (MSX-DOS1・MSX-DOS2・Nextor・LSX-Dodgers の MSX 版・似非DOS) の始まりと終わり
;
; COM は 0100H から読まれるが、SLANGINIT の後ろ (実行部) は env の run_org (4000H) で動く形に組まれている。
; SLANGINIT が実行部を 4000H へ写してから MAIN を呼ぶ。DOS の上で BIOS を CALSLT で呼ぶと、その間 0000H〜3FFFH が
; BIOS に替わる (割り込みの H.TIMI から呼ばれるコードも同じ) ので、プログラムとデータ・WORK はすべて 4000H より上に置く。

; @name SLANGINIT
; @resident local
; @calls sWORK,LSXCALLS,MSX2EXIT,MSX2ABORT
; 写す前に、写し先・WORK・スタック (512 バイト) が TPA に収まるかを見る。WORK は実行部の後ろにあるので、
; __WORKEND__ + 512 が BDOS の入口 ((0006H)。TPA の上端の次) 以下なら全部収まる。
; 収まらなければ、何も写さず何も書かずに字を出して DOS に戻る
LD HL,__WORKEND__
LD DE,512
ADD HL,DE
JR C,.nomem
EX DE,HL
LD HL,($0006)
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
; 実行部 (SLANG_INIT_END から、SLANG_PROG_END - 4000H バイト) を 4000H へ後ろから写す。
; 写し先の方が上なので、重なっても壊れない。長さは走るときに求める (名前 ± 定数の形だけを使う)
LD HL,SLANG_PROG_END-$4000
LD B,H
LD C,L
LD DE,SLANG_INIT_END-1
ADD HL,DE
LD DE,SLANG_PROG_END-1
LDDR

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


; @name LSXCALLS
; @resident shared
BDOS EQU $0005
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
; 終わり (MAIN から戻る・STOP・($0001) を通るウォームブート)。H.TIMI・PSG・画面を戻し、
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
; H.TIMI の 5 バイトを始まりの値に戻し、PSG の音量 (レジスタ 8〜10) を 0 にする。
; 画面のモードが始まりと違えば CHGMOD で戻す (同じなら画面を消さない)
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
EI
LD A,(SCRMODBK)
LD HL,$FCAF
CP (HL)
RET Z
LD IX,$005F
LD IY,($FCC0)
CALL $001C
EI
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
CALL	$0005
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
; @calls sPRINT,sWORK,sFGETL,sKYBFC,MSX2EXIT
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
; @works sXYADR:2,sKBFAD:128,sKBFAD0:1,sKBFAD1:1,sKBFADX:81,sPRBF:80,sSUBPS:2,sSUBBF:256,sSPBK:2,WBOOTBK:2,_CTCVEC:2,HTIMIBK:5,SCRMODBK:1
sCRTCD: DB $6F



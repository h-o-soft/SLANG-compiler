; Converted from lib/libdef/libmsxrom_input.yml
; SLANG Runtime Library (new format)

; @name STICK
; @resident shared
; @calls MSXCALLS
LD A,L
CALL GTSTCK
LD L,A
LD H,0
RET


; @name STICK2
; @resident shared
; @calls MSXCALLS
LD A,L
CALL GTSTCK
LD HL,STICK_TBL
LD E,A
LD D,0
ADD HL,DE
LD A,(HL)
LD L,A
LD H,0
RET
STICK_TBL:
DB 00H
DB 01H
DB 03H
DB 02H
DB 06H
DB 04H
DB 0CH
DB 08H
DB 09H




; @name INKEY
; @resident shared
; @param_count 1
; INKEY(0): 押されているキーがあれば読み、無ければ 0 (待たない)。INKEY(1 以上): 押されるまで待って読む。
; BIOS の CHSNS (009CH)・CHGET (009FH) を直に呼ぶ (msxrom ではページ 0 が BIOS)
LD A,L
OR H
JR NZ,.wait
CALL $009C              ; CHSNS: Z なら無い
JR Z,.none
.wait
CALL $009F              ; CHGET
LD L,A
LD H,0
RET
.none
LD HL,0
RET


; @name MSXRGETL
; @resident shared
; @param_count 0
; 1 行を入れる (BIOS の CHGET・CHPUT)。DE = 入れ物 (81 バイト以上)。DE・BC・HL は変えない。
; 入れ物には打った字 (最大 80 字) と終わりの 0。ESC なら先頭が 1BH (と 0)。
; BS (08H・7FH) は 1 字消す (空なら何もしない)。80 字の後の普通の字は入れ物にも画面にも出さず、BEEP を鳴らす。
; CR で終わり、改行を出す。20H より小さいほかの字は無視する
PUSH BC
PUSH DE
PUSH HL
LD B,0                  ; 入れた字の数
.loop
CALL $009F              ; CHGET
CP $0D
JR Z,.done
CP $1B
JR Z,.esc
CP $08
JR Z,.bs
CP $7F
JR Z,.bs
CP $20
JR C,.loop
LD C,A
LD A,B
CP 80
JR NC,.full
LD H,0
LD L,B
ADD HL,DE
LD (HL),C
INC B
LD A,C
CALL $00A2              ; CHPUT
JR .loop
.full
PUSH BC                 ; BEEP は BC・DE・HL も壊す
PUSH DE
CALL $00C0              ; BEEP
POP DE
POP BC
JR .loop
.bs
LD A,B
OR A
JR Z,.loop
DEC B
LD A,$08
CALL $00A2
LD A,$20
CALL $00A2
LD A,$08
CALL $00A2
JR .loop
.esc
LD A,$1B
LD (DE),A
INC DE
LD B,0
.done
LD H,0
LD L,B
ADD HL,DE
LD (HL),0
LD A,$0D
CALL $00A2
LD A,$0A
CALL $00A2
POP HL
POP DE
POP BC
RET


; @name GETL
; @resident shared
; @param_count 1
; @calls GETLIN
LD E,0


; @name GETLIN
; @resident shared
; @param_count 2
; @calls MSXRGETL,MSXWORK
; HL = 写す先、E = 写す字の上限 (0 なら 256)。戻り値は写した字の数。ESC なら写す先の頭に 1BH を置いて $FFFF
LD C,E
PUSH HL
LD DE,sKBFAD
CALL MSXRGETL
POP HL
LD A,(DE)
CP $1B
JR NZ,.copy
LD (HL),A
LD HL,$FFFF
RET
.copy
LD B,0
.c1
LD A,(DE)
INC DE
OR A
JR Z,.end
LD (HL),A
INC HL
INC B
DEC C
JR NZ,.c1
.end
LD (HL),0
LD L,B
LD H,0
RET


; @name LINPUT
; @resident shared
; @param_count 2
; @calls GETLIN
; msxrom の 1 行入力は打った字だけを返すので、GETLIN と同じ
JP GETLIN


; @name INPUT
; @resident shared
; @param_count 0
; @calls MSXWORK,GETLIN,sHLHEX,ADECI
; 1 行を入れて数にする (10 進、$ で始まれば 16 進)。数でなければ 0 で、_CARRY を 1 に
LD BC,0
LD (_CARRY),BC
LD HL,sKBFAD
LD DE,0
CALL GETLIN
LD DE,sKBFAD
.input0
LD A,(DE)
CP $20
JR NZ,.input1
INC DE
JR .input0
.input1
CP $24
JR NZ,.input3
INC DE
CALL sHLHEX
JR C,.input4
RET
.input3
LD HL,0
LD A,(DE)
CALL ADECI
JR C,.input4
.input5
ADD HL,HL
LD B,H
LD C,L
ADD HL,HL
ADD HL,HL
ADD HL,BC
LD B,0
LD C,A
ADD HL,BC
INC DE
LD A,(DE)
CALL ADECI
JR NC,.input5
RET
.input4
LD BC,1
LD (_CARRY),BC
LD HL,0
RET


; @name ADECI
; @resident shared
; @param_count 0
SUB $30
RET C
CP $0A
CCF
RET


; @name sHLHEX
; @resident shared
; @param_count 0
; @calls sHEX
PUSH	HL
PUSH	DE
CALL	.hlhex5
JR	C,.hlhex3
LD	L,A
LD	H,0
.hlhex1
CALL	.hlhex6
JR	C,.hlhex2
ADD	HL,HL
ADD	HL,HL
ADD	HL,HL
ADD	HL,HL
ADD	A,L
LD	L,A
LD	A,$00
ADC	A,H
LD	H,A
JR	.hlhex1
.hlhex2
POP	AF
POP	AF
XOR	A
RET
.hlhex3
POP	DE
POP	HL
SCF
RET
.hlhex4
INC	DE
.hlhex5
LD	A,(DE)
CP	$20
JR	Z,.hlhex4
.hlhex6
LD	A,(DE)
CALL	sHEX
RET	C
INC	DE
RET


; @name sHEX
; @resident shared
; @param_count 0
CP	"a"
JR	C,.hex1
CP	"z"+1
JR	NC,.hex1
SUB	$20
.hex1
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

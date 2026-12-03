; Converted from lib/libdef/libzxn_base.yml
; SLANG Runtime Library (new format)

; @name ZXNCALLS
; @resident shared
DUMMY   EQU $0000
KEY_SCAN	EQU $028E
KEY_TEST	EQU $031E
KEY_CODE	EQU $0333
DOS_OPEN EQU $0106
DOS_CLOSE EQU $0109
DOS_GET_EOF EQU $0139


; @name SLANGINIT
; @resident local
; @calls ZXNWORK,ZXNCALLS
; im 1
di

; SP の初め: __STACKTOP (env の stack_top、ソースの CONST __STACKTOP で変えられる。既定 $E000)
LD SP,__STACKTOP

; WORK ZERO CLEAR
XOR A
LD HL,__WORK__
LD DE,__WORK__+1
LD BC,__WORKEND__-__WORK__-1
LD (HL),A
LDIR

<<CALLINITIALIZER>>

LD IY,__IYWORK

; di
ei
call MAIN

di
halt

INFLOOP:
JP INFLOOP


; @name STOP
; @resident shared
; @param_count 0
JP INFLOOP


; @name ZXN_READ_REG
; @requires next
; @resident shared
; @param_count 1
; L = NEXTREG register
; LD H,0
LD A,L
LD BC,$243B
OUT (C),A

INC B
IN A,(C)
LD L,A
RET


; @name ZXN_WRITE_REG
; @requires next
; @resident shared
; @param_count 2
LD A,L
LD BC,$243B
OUT (C),A

LD A,E
INC B
OUT (C),A

; ; 自己書き換え出来る場合はこちら
; ; HL = NEXTREG register, DE = Value
; ; register
; LD A,L
; LD (.nextreg_port),A

; ; value
; LD A,E

; ; NEXTREG r,A
; DB $ED,$92
; .nextreg_port
; DB 0
RET


; @name ZXN_SET_BANK_8K
; @requires next
; @resident shared
; HL = mmu(0〜7)
; DE = page
LD A,$50
ADD A,L
LD BC,$243B
OUT (C),A

INC B
IN A,(C)
LD L,A

OUT (C),E

; RESULT HL -> old bank
RET


; @name ZXN_SET_BANK_16K
; @requires next
; @resident shared
LD A,$50
ADD A,L
LD D,A    ; register number
LD BC,$243B
OUT (C),A

INC B
IN A,(C)
LD L,A

; first 8k bank write(MMU(n) = page)
SLA E
LD A,E
OUT (C),A

; next 8k bank write(MMU(n + 1) = page + 1)
DEC B
LD A,D  ; register number
INC A
OUT (C),A

INC B
INC E
LD A,E
LD BC,$253B
OUT (C),A

RET



; @name ZXN_MODULE
; @requires next
; @resident shared
; @param_count 1
; HL = モジュールの番号 (#MODULE の順、0 から)。そのモジュールの PAGE を、番地の窓に付ける。
; 表 __MODTBL (slangc が本体に出す。モジュールごとに NextReg の番号 (50H + 窓) とページの 2 バイト) を引き、NEXTREG を 1 回 (下の 1 バイトに番号を書く)。
; 本体からだけ呼ぶ (モジュールから届くものは slangc がエラーにする)。番号の範囲は調べない
ADD HL,HL
LD DE,__MODTBL
ADD HL,DE
LD A,(HL)
LD (.reg),A
INC HL
LD A,(HL)
DB $ED,$92
.reg
DB 0
RET

; @name ZXN_BANK_SET_ESX
; @requires next
; @resident shared
; 最初の16kをROMにリセット
; NEXTREG $50,$FF
DB $ED,$91,$50,$FF
; NEXTREG $51,$FF
DB $ED,$91,$51,$FF
RET


; @name SET_CPU_SPEED
; @requires next
; @resident shared
; @calls ZXN_WRITE_REG
; HL = 0 = 3.5MHz / 1 = 7MHz / 2 = 14MHz / 3 = 28MHz
EX DE,HL
LD HL,$07
JP ZXN_WRITE_REG


; @name ZXN_ULA_SET_SHADOW
; @requires next
; @resident shared
; HL = 0 -> not shadow(bank 5) / 1 -> shadow(bank 7)
SLA L
SLA L
SLA L
LD A,L
LD BC,$7FFD
OUT (C),A
RET


; @name ULA_VISIBLE
; @requires next
; @resident shared
; @calls ZXNWORK
; HL 0 = invisible / 1 = visible
; 0 <-> 1
LD A,L
XOR 1
LD L,A
LD A,(ULA_CTRL)
AND $7F
RRC L
OR L
LD (ULA_CTRL),A

DB $ED,$92,$68
RET


; @name SET_PAL
; @requires next
; @resident shared
; @calls ZXNWORK
; HL = Selects palette for read or write($43)
; DE = IDX
; BC = COLOR
; HL が 8〜15 なら $43 の 7 ビット目 (パレットの番号の自動の進みを止める) も立てる (COPPER でパレットを書くとき用)。
; 1 色ずつの SET_PAL・SET_PAL9 は、この「止めた」状態を残す ($8F)。まとめて書く SET_PALALL・SET_PAL9ALL は
; 進みが要るので落とす ($0F)。その後も止めておきたいなら、もう一度 SET_PAL(8〜15, …) を呼ぶ。
LD A,(EULA_CTRL)
AND $8F
SLA L
SLA L
SLA L
SLA L
OR L
LD (EULA_CTRL),A
; NEXTREG $43,A
DB $ED,$92,$43
LD A,E
; NEXTREG $40,A
DB $ED,$92,$40
LD A,C
; NEXTREG $41,A
DB $ED,$92,$41

RET


; @name SET_PALALL
; @requires next
; @resident shared
; @calls ZXNWORK
; HL = Selects palette for read or write($43)
; DE = COLOR Address
; 番号の自動の進みが要るので、7 ビット目を落とす (SET_PAL の注釈)
LD A,(EULA_CTRL)
AND $0F
SLA L
SLA L
SLA L
SLA L
OR L
LD (EULA_CTRL),A
; NEXTREG $43,A
DB $ED,$92,$43
; NEXTREG $40,0
DB $ED,$91,$40,$00
EX DE,HL
; B = 0 で DJNZ が 256 回 (0〜255 番)
LD B,0
.copy8bitpal
LD A,(HL)
INC HL
; NEXTREG $41,A
DB $ED,$92,$41
DJNZ .copy8bitpal

RET


; @name SET_PAL9
; @requires next
; @resident shared
; @calls ZXNWORK
; HL = Selects palette for read or write($43)
; DE = IDX
; BC = COLOR(9bits)
; 1 色ずつなので、7 ビット目 (自動の進みを止める) を残す (SET_PAL の注釈)
LD A,(EULA_CTRL)
AND $8F
SLA L
SLA L
SLA L
SLA L
OR L
LD (EULA_CTRL),A
; NEXTREG $43,A
DB $ED,$92,$43
LD A,E
; NEXTREG $40,A
DB $ED,$92,$40
LD A,C
; NEXTREG $44,A
DB $ED,$92,$44
LD A,B
; NEXTREG $44,A
DB $ED,$92,$44

RET


; @name SET_PAL9ALL
; @requires next
; @resident shared
; @calls ZXNWORK
; HL = Selects palette for read or write($43)
; DE = COLOR Address
; 番号の自動の進みが要るので、7 ビット目を落とす (SET_PAL の注釈)
LD A,(EULA_CTRL)
AND $0F
SLA L
SLA L
SLA L
SLA L
OR L
LD (EULA_CTRL),A
; NEXTREG $43,A
DB $ED,$92,$43
; NEXTREG $40,0
DB $ED,$91,$40,$00
EX DE,HL
; B = 0 で DJNZ が 256 回 (0〜255 番)
LD B,0
.copy9bitpal
LD A,(HL)
INC HL
; NEXTREG $44,A
DB $ED,$92,$44
LD A,(HL)
INC HL
; NEXTREG $44,A
DB $ED,$92,$44
DJNZ .copy9bitpal

RET


; @name L2_SCREEN
; @requires next
; @resident shared
; HL 0 = 256x192 / 1 = 320x256 / 2 = 640x256(4bpp)
SLA L
SLA L
SLA L
SLA L
LD A,L
DB $ED,$92,$70
RET


; @name L2_VISIBLE
; @requires next
; @resident shared
; @calls ZXNWORK
; HL 0 = invisible / 1 = visible
LD A,(L2_ACCESS)
AND $FD
SLA L ; layer 2 visible?
OR L
LD (L2_ACCESS),A
LD BC,$123B
OUT (C),A
RET


; @name L2_SETRAM
; @requires next
; @resident shared
LD A,L
DB $ED,$92,$12
RET


; @name L2_SETRAMSHADOW
; @requires next
; @resident shared
LD A,L
DB $ED,$92,$13
RET


; @name L2_TRANSPARENCY
; @requires next
; @resident shared
LD A,L
DB $ED,$92,$14
RET


; @name L2_OFFSET
; @requires next
; @resident shared
; HL = X Offset
; DE = Y Offset
LD A,L
DB $ED,$92,$16

; 320x256 or 640x256 mode only
LD A,H
DB $ED,$92,$71

; Y Offset
LD A,E
DB $ED,$92,$17
RET


; @name L2_CLIPWINDOW
; @requires next
; @resident shared
; @calls ZXNWORK
; スタックには近い順に(RETADR),Y2,Y1,X2,X1が積まれている
LD (SPTMP),SP
LD IX,(SPTMP)

; LにX1を入れる
LD L,(IX+8)
; HにX2を入れる
LD H,(IX+6)
; DにY1を入れる
LD D,(IX+4)
; EにY2を入れる
LD E,(IX+2)

; reset Layer 2 clip-window register index
DB $ED,$91,$1C,$01

; X1
LD A,L
DB $ED,$92,$18
; X2
LD A,H
DB $ED,$92,$18
; Y1
LD A,D
DB $ED,$92,$18
; Y2
LD A,E
DB $ED,$92,$18

; 戻りアドレスを戻す
LD SP,IX
RET


; @name TILE_INIT
; @requires next
; @resident shared
; @calls ZXNWORK
; HL 0 = 40x32 / 1 = 80x32
; DE 0 = 2byte / 1 = 1byte
LD A,(TILE_CTRL)
AND $1F
OR $80
RRC L
RRC L
RRC E
RRC E
RRC E
OR L
OR E
LD (TILE_CTRL),A
; NEXTREG $6B,A
DB $ED,$92,$6B
RET


; @name TILE_VISIBLE
; @requires next
; @resident shared
; @calls ZXNWORK
; HL 0 = Invisible / 1 = Visible
LD A,(TILE_CTRL)
AND $7F
RRC L
OR L
LD (TILE_CTRL),A
; NEXTREG $6B,A
DB $ED,$92,$6B
RET


; @name TILE_GLOBALATR
; @requires next
; @resident shared
; HL = Default Tilemap Attribute
LD A,L
DB $ED,$92,$6C
RET


; @name TILE_SETADR
; @requires next
; @resident shared
; HL = tilemap address
; DE = tile address

; Set Tilemap offset
LD A,L
DB $ED,$92,$6E

; Set Tile offset
LD A,E
DB $ED,$92,$6F

RET


; @name TILE_CLIP
; @requires next
; @resident shared
; @calls ZXNWORK
; スタックには近い順に(RETADR),Y2,Y1,X2,X1が積まれている
LD (SPTMP),SP
LD IX,(SPTMP)

; LにX1を入れる
LD L,(IX+8)
; HにX2を入れる
LD H,(IX+6)
; DにY1を入れる
LD D,(IX+4)
; EにY2を入れる
LD E,(IX+2)

; reset Tilemap clip-window register index
DB $ED,$91,$1C,$8

; X1
LD A,L
DB $ED,$92,$1B
; X2
LD A,H
DB $ED,$92,$1B
; Y1
LD A,D
DB $ED,$92,$1B
; Y2
LD A,E
DB $ED,$92,$1B

; 戻りアドレスを戻す
LD SP,IX
RET


; @name TILE_OFFSET
; @requires next
; @resident shared
; HL = X Offset
; DE = Y Offset

; X Offset LSB
LD A,L
DB $ED,$92,$30

; X Offset MSB
LD A,H
DB $ED,$92,$2F

; Y Offset
LD A,E
DB $ED,$92,$31
RET


; @name TILE_DEFS
; @requires next
; @resident shared
; HL = Index
; DE = Tile Address
; BC = Tile Count
; Read Tile Definitions Base Address
PUSH BC

; HL = HL * 32
SLA L
RL H
SLA L
RL H
SLA L
RL H
SLA L
RL H
SLA L
RL H

LD A,$6F
LD BC,$243B
OUT (C),A

INC B
IN A,(C)
ADD A,$40
ADD A,H
LD H,A

EX DE,HL

POP BC
; BC = BC * 32
SLA C
RL B
SLA C
RL B
SLA C
RL B
SLA C
RL B
SLA C
RL B

LDIR

RET


; @name TILE_DEF
; @requires next
; @resident shared
; HL Tile Index
; DE Tile Data Address

; HL = HL * 32
SLA L
RL H
SLA L
RL H
SLA L
RL H
SLA L
RL H
SLA L
RL H

; Read Tile Definitions Base Address
LD A,$6F
LD BC,$243B
OUT (C),A

INC B
IN A,(C)
ADD A,$40
ADD A,H
LD H,A

EX DE,HL
; HL = Tile Data Address
; DE = tile def address
LD BC,32
LDIR

RET


; @name TILE_SETMAP
; @requires next
; @resident shared
; @calls MULHLDE,ZXNWORK
; HL = X
; DE = Y
; BC = tile value
PUSH BC
PUSH HL

LD A,(TILE_CTRL)

; bit 6 : 0=40x32 / 1 = 80x32
BIT 6,A
JR Z,.t40
; 80
LD HL,80
JR .mulproc
.t40
LD HL,40
.mulproc
CALL MULHLDE
; HL = Y * (40 or 80)
POP DE
ADD HL,DE
; HL = X + Y * (40 or 80)

LD A,(TILE_CTRL)
BIT 5,A
JR NZ,.tile1
SLA L
RL H
.tile1
PUSH AF

; Read Tilemap Base Address
LD A,$6E
LD BC,$243B
OUT (C),A

INC B
IN A,(C)
ADD A,$40
ADD A,H
LD H,A

POP AF
POP DE

LD (HL),E
BIT 5,A
JR NZ,.tilew1
INC HL
LD (HL),D
.tilew1

RET


; @name LAYER_PRIORITY
; @requires next
; @resident shared
; @calls ZXNWORK
; HL
; 0 S L U
; 1 L S U
; 2 S U L
; 3 L U S
; 4 U S L
; 5 U L S
; 6 (U|T)S(T|U)(B+L)
; 7 (U|T)S(T|U)(B+L-5)
LD A,(SPL_SYS)
AND $E3
SLA L
SLA L
OR L
LD (SPL_SYS),A

DB $ED,$92,$15
RET


; @name SPR_LOAD
; @requires next
; @resident shared
; HL = index
; DE = address
; BC = size
LD (.dmaSource),DE
LD (.dmaLength),BC
LD A,L
LD BC,$303B
OUT (C),A
LD HL,.dmaProgram
LD B,.dmaProgramLength
LD C,$6B
OTIR
RET
.dmaProgram
DB %10000011
DB %11000011                ; WR6 RESET (前に残ったプリスケーラを消す)
DB %01111101
.dmaSource
DW 0
.dmaLength
DW 0
DB %00010100
DB %00101000
DB %10101101
DW $005B
DB %10000010
DB %11001111
DB %10000111
.dmaProgramLength EQU $ - .dmaProgram


; @name DMA_COPY
; @requires next
; @resident shared
; @param_count 3
; @calls ZXN_DMAGO
; HL = 先、DE = 元、BC = 長さ。zxnDMA で長さバイトを写す。長さ 0、または元か先の範囲が FFFFH を
; 越えるときは何もしない。64K の番地で重なっていて先が元より後ろなら、後ろから写す
; (同じページを 2 つの MMU スロットに写したときの重なりは見ない)
LD A,B
OR C
RET Z
DEC BC
PUSH HL
ADD HL,BC
POP HL
RET C
EX DE,HL
PUSH HL
ADD HL,BC
POP HL
RET C
; HL = 元、DE = 先、BC = 長さ - 1
PUSH DE
PUSH HL
EX DE,HL
OR A
SBC HL,DE
JR C,.forward
; 先 >= 元: 先 - 元 <= 長さ - 1 なら重なっている
EX DE,HL
LD H,B
LD L,C
SBC HL,DE
JR C,.forward
POP HL
ADD HL,BC
POP DE
EX DE,HL
ADD HL,BC
EX DE,HL
LD A,%01000100              ; WR1: A はメモリ、減る、タイミングが続く
JR .go
.forward
POP HL
POP DE
LD A,%01010100              ; WR1: A はメモリ、増える、タイミングが続く
.go
INC BC
JP ZXN_DMAGO


; @name DMA_FILL
; @requires next
; @resident shared
; @param_count 3
; @calls ZXN_DMAGO
; HL = 所、E = 値、BC = 長さ。zxnDMA で長さバイトを値で埋める。長さ 0、または範囲が FFFFH を
; 越えるときは何もしない
LD A,B
OR C
RET Z
LD A,E
LD (.value),A
DEC BC
PUSH HL
ADD HL,BC
POP DE
RET C
INC BC
LD HL,.value
LD A,%01100100              ; WR1: A はメモリ、固定、タイミングが続く
JP ZXN_DMAGO
.value
DB 0


; @name ZXN_DMAGO
; @requires next
; @resident shared
; DMA_COPY・DMA_FILL から。HL = A (元) の番地、DE = B (先) の番地、BC = 長さ (1 以上)、
; A = WR1 (A の番地の動き)。B の動きは A と同じ (A が固定なら増える)。リセットしてから
; メモリからメモリへ連続で写す (前のプリスケーラ・サイクルの長さは残さない)。戻ったときには
; 転送は済んでいる。AF・BC・HL が変わる
LD (.source),HL
LD (.dest),DE
LD (.length),BC
LD (.wr1),A
AND $F0
BIT 5,A
JR Z,.port_b
LD A,%01010000              ; A が固定 (埋める) なら B は増える
.port_b
LD (.wr2),A
LD HL,.program
LD B,.programLength
LD C,$6B
OTIR
RET
.program
DB %10000011                ; WR6 DISABLE
DB %11000011                ; WR6 RESET (タイミングとプリスケーラも戻る)
DB %01111101                ; WR0 A→B、A の番地と長さが続く
.source
DW 0
.length
DW 0
.wr1
DB 0
DB %00000010                ; A のタイミング: 2 サイクル
.wr2
DB 0
DB %00000010                ; B のタイミング: 2 サイクル (プリスケーラは続かない)
DB %10101101                ; WR4 連続、B の番地が続く
.dest
DW 0
DB %10000010                ; WR5 終わりで止まる
DB %11001111                ; WR6 LOAD
DB %10000111                ; WR6 ENABLE
.programLength EQU $ - .program


; @name SPR_VISIBLE
; @requires next
; @resident shared
; @calls ZXNWORK
LD A,(SPL_SYS)
AND $FE
OR L
LD (SPL_SYS),A
DB $ED,$92,$15
RET


; @name SPR_SETID
; @requires next
; @resident shared
; HL = Sprite Id
LD A,L
; NEXTREG $34,A
DB $ED,$92,$34
RET


; @name SPR_SET
; @requires next
; @resident shared
; @calls ZXNWORK
;
; スタックには近い順に(RETADR)PAT,Y,X,IDXが積まれている
; PatはAttribute 2が上位、Attribute 3が下位に来た値であるが、特例としてX座標の最上位ビットはX側が使われる
; (Patの上位の0ビット目はX座標の最上位ビットの場所なので0にする。SPR_MOVEのHと同じ)
LD (SPTMP),SP
LD IX,(SPTMP)

; Sprite Index
LD A,(IX+8)
; NEXTREG $34,A
DB $ED,$92,$34

; X
LD A,(IX+6)
DB $ED,$92,$35
; Y
LD A,(IX+4)
DB $ED,$92,$36

; Attribute 2
LD A,(IX+7) ; X 9bit
AND 1
OR (IX+3)   ; PAT の上位 (反転・回転・パレットのずらし)
DB $ED,$92,$37

; Attribute 3
LD A,(IX+2)
OR $80      ; Sprite Visible
DB $ED,$92,$38

; 戻りアドレスを戻す
LD SP,IX
RET


; @name SPR_MOVE
; @requires next
; @resident shared
; HL = (low)spr num / (high)Attribute 2(7-4 pal offset, 3 flip X, 2 flip Y, 1 rotate)
; DE = X
; BC = Y
LD A,L
DB $ED,$92,$34

; Low X
LD A,E
DB $ED,$92,$35

; Y
LD A,C
DB $ED,$92,$36

; High X
LD A,D
AND 1
OR H
DB $ED,$92,$37

RET


; @name SPR_STARTANCHOR
; @requires next
; @resident shared
; SPR_SETの直後に呼び出すとSPR_SETしたスプライトが親スプライトになる
; SPR_SETの第四引数には$40をORする事 (Attribute 3 の 6 ビット目。Attribute 4 を使う印)
LD A,$20
OR L
DB $ED,$92,$79
RET


; @name SPR_SETREL
; @requires next
; @resident shared
; HL = X
; DE = Y
; C  = PAT (Attribute 3)
; B  = Attribute 2 (0ビット目はXの上位から入るので0にする)
; X
LD A,L
DB $ED,$92,$35

; Y
LD A,E
DB $ED,$92,$36

; Attribute 2
LD A,H  ; X 9bit
AND 1
OR B
DB $ED,$92,$37

; Attribute 3
LD A,C
OR $C0      ; Sprite Visible / use attribute 4
DB $ED,$92,$38

; Relative Sprite / ID Increment
; NEXTREG $79,$40
DB $ED,$91,$79,$40

RET


; @name SPR_SCALE
; @requires next
; @resident shared
; HL = (low)spr num  (high)7-6 H+N6(H->4bit sprite)
; DE = X scale factor(1x,2x,4x,8x)
; BC = Y scale factor(1x,2x,4x,8x)
LD A,L
DB $ED,$92,$34

; Attribute
SLA E
SLA E
SLA E
SLA C
XOR A
LD A,E
OR C
OR H
DB $ED,$92,$39

RET


; @name SPR_CLIP
; @requires next
; @resident shared
; @calls ZXNWORK
; スタックには近い順に(RETADR),Y2,Y1,X2,X1が積まれている
LD (SPTMP),SP
LD IX,(SPTMP)

; LにX1を入れる
LD L,(IX+8)
; HにX2を入れる
LD H,(IX+6)
; DにY1を入れる
LD D,(IX+4)
; EにY2を入れる
LD E,(IX+2)

; reset Sprite clip-window register index
DB $ED,$91,$1C,$2

; X1
LD A,L
DB $ED,$92,$19
; X2
LD A,H
DB $ED,$92,$19
; Y1
LD A,D
DB $ED,$92,$19
; Y2
LD A,E
DB $ED,$92,$19

; 戻りアドレスを戻す
LD SP,IX
RET


; @name SPR_HIDE
; @requires next
; @resident shared
; HL Sprite Num
LD A,L
DB $ED,$92,$34

; Attribute 3
XOR A
DB $ED,$92,$38
RET


; @name SPR_UPDATE
; @requires next
; @resident shared
; @param_count 3
; SPR_UPDATE(first, adr, len): スプライト first から、adr の len バイトを属性のポート (57H) へ続けて書く。
; 1 つ 4 バイト (X の下位、Y、attribute 2、3)、attribute 3 のビット 6 が 1 なら attribute 4 も足して 5 バイト。len = 0 なら何もしない
; HL = first、DE = adr、BC = len
LD A,B
OR C
RET Z               ; len = 0 なら、スプライトの番号も選ばない
LD A,L
PUSH BC
LD BC,$303B
OUT (C),A
POP BC
EX DE,HL
LD A,B              ; 256 バイトの塊の数
LD D,C              ; 余り
LD C,$57
OR A
JR Z,.rest
.chunk
LD B,0              ; OTIR を 256 回
OTIR
DEC A
JR NZ,.chunk
.rest
LD A,D
OR A
RET Z
LD B,A
OTIR
RET


; @name SPR_STATUS
; @requires next
; @resident shared
; @param_count 0
; ポート 303BH を読む。ビット 0: どれかのスプライトが透明でない所で重なった、ビット 1: 1 行に出しきれなかった。読むと 0 に戻る
LD BC,$303B
IN L,(C)
LD H,0
RET


; @name MOUSE
; @requires next
; @resident shared
; @param_count 1
; Kempston マウス。0: 横の位置 (FBDFH)、1: 縦の位置 (FFDFH)、2 (ほか): ボタン (押すと 0。ビット 0 右、1 左、2 中) とホイール (ビット 4〜7) (FADFH)
LD A,L
LD BC,$FBDF
OR A
JR Z,.read
LD B,$FF
DEC A
JR Z,.read
LD B,$FA
.read
IN L,(C)
LD H,0
RET


; @name STICK
; @resident shared
; HL = 0 (JOYSTICK 1) or 1 (JOYSTICK2)
LD A,L
CP 1
JR NZ,.joy1
LD A,$37-$1F
.joy1
ADD A,$1F
LD C,A
LD B,0
IN A,(C)
LD L,A
LD H,0
RET


; @name COPPER_SET
; @requires next
; @resident shared
; HL = Copper Instructions Address
; DE = Copper Size

; NEXTREG $61,0
DB $ED, $91, $61, $00
; NEXTREG $62,0
DB $ED, $91, $62, $00

; DE バイト (16 ビットで数える。0 は渡さない)
.nextByte
LD A,(HL)
; NEXTREG $63,A
DB $ED,$92,$63
INC HL
DEC DE
LD A,D
OR E
JR NZ,.nextByte

; NEXTREG $61,0
DB $ED, $91, $61, $00
; NEXTREG $62,$C0
DB $ED, $91, $62, $C0

RET


; @name ZXN_VSYNC
; @resident shared
HALT
RET


; @name ZXN_SETIM2
; @requires next
; @resident shared
; @calls VSYNC_JP
; HL = InterrultHandler
; DE = ($C5)($C4)   ; (CTC channel interrupts)(INT and ULA)
;  C = ($C6)        ; UART interrupts
DI
; NEXTREG $C0, (L & %11100000) | %00000001
LD A,L
AND %11100000
OR %00000001
DB $ED,$92,$C0
LD A,E
DB $ED,$92,$C4
LD A,D
DB $ED,$92,$C5
LD A,C
DB $ED,$92,$C6

LD A,H
LD I,A

IM 2
EI
RET


; @name VSYNC_JP
; @resident shared
JP !VSYNC_PROC


; @name ZXNWORK
; @resident shared
; @param_count 0
; @works LOCX:1,LOCY:1,SPL_SYS:1,ULA_CTRL:1,EULA_CTRL:1,L2_ACCESS:1,TILE_CTRL:1,TXTATR:1,TXTPLANE:1,FHEADER:8,SPTMP:2,WORK10:12
;




; ---- Layer 2 に描く (L2_CLS・L2_PSET・L2_POINT・L2_LINE・L2_BOX・L2_BFILL・L2_DRAWBANK) ----
; 描く先は、L2_DRAWBANK で決めた 16K バンク (0 なら NextReg 12H、表示しているバンク) と、NextReg 70H の
; 解像度 (256x192・320x256・640x256 の 4 ビット)。描く間だけ MMU2 (4000H〜5FFFH) にそのページを写し、
; 割り込みを止める (NEX では ROM の割り込みが 5C00H〜を書く。ユーザーの割り込みの処理も PRINT で
; 4000H〜を書きうる)。戻るときに MMU2 のページと割り込みを元に戻す。0000H〜3FFFH (ポート 123BH の
; 書き込みの窓) は使わない。画面の外の点は書かない (256x192 で y = 192 から先を書くと、Layer 2 の後ろの
; ページを壊すため)。座標は符号付き 16 ビット。描く間の値は断片の中に置く (呼ばれるたびに決め直す)。
; 描く先のバンクだけは WORK (プログラムのはじめに 0)

; @name L2WORK
; @resident shared
; @param_count 0
; @works L2W_BANK:1
;


; @name L2_BEGIN
; @requires next
; @resident shared
; @calls L2WORK
; 描く関数のはじめ。C = 色。割り込みを止め (前の状態を L2W_IFF に)、NextReg 52H (今の MMU2 のページ)・
; 70H (解像度)・描く先のバンク (L2W_BANK、0 なら NextReg 12H) を読み、書く色 L2W_CB (640x256 では
; 下位 4 ビットを上下に並べた値) を決める。解像度が %11 (決まっていない) か、バンクがその解像度の上限
; (256x192: 109、ほか: 107。2MB の Next の範囲) を越えるときは、割り込みを元に戻して CF で返る
; (MMU2 は写し替えていない)。BC・DE・HL は変えない
PUSH BC
PUSH DE
LD A,I                      ; P/V = IFF2
JP PE,.ion
LD A,I                      ; NMOS の Z80 は、LD A,I の間に割り込みを受けると P/V を 0 と読むので、もう一度読む
.ion
DI
LD A,0
JP PO,.iff
INC A
.iff
LD (L2W_IFF),A
LD BC,$243B
LD A,$52
OUT (C),A
INC B
IN A,(C)
LD (L2W_MMU2),A
LD (L2W_CUR),A
DEC B
LD A,$70
OUT (C),A
INC B
IN A,(C)
AND $30
CP $30
JR Z,.fail
RRCA
RRCA
RRCA
RRCA
LD (L2W_MODE),A
LD E,A
LD A,(L2W_BANK)
OR A
JR NZ,.bank
DEC B
LD A,$12
OUT (C),A
INC B
IN A,(C)
AND $7F
.bank
INC E
DEC E
JR Z,.m0
CP 108
JR .limit
.m0
CP 110
.limit
JR NC,.fail
ADD A,A
LD (L2W_BASE),A
POP DE
POP BC
LD A,(L2W_MODE)
CP 2
LD A,C
JR NZ,.cb
AND $0F                     ; 640x256: 下位 4 ビットを上下に
PUSH BC
LD B,A
RLCA
RLCA
RLCA
RLCA
OR B
POP BC
.cb
LD (L2W_CB),A
OR A
RET
.fail
POP DE
POP BC
LD A,(L2W_IFF)
OR A
JR Z,.off
EI
.off
SCF
RET
L2W_MODE:
DB 0
L2W_BASE:
DB 0
L2W_MMU2:
DB 0
L2W_CUR:
DB 0
L2W_IFF:
DB 0
L2W_CB:
DB 0


; @name L2_END
; @requires next
; @resident shared
; @calls L2_BEGIN
; 描く関数の終わり。MMU2 を L2_BEGIN のときのページに戻し、割り込みを元に戻す。BC・DE・HL は変えない
LD A,(L2W_MMU2)
DB $ED,$92,$52              ; NEXTREG $52,A
LD A,(L2W_IFF)
OR A
RET Z
EI
RET


; @name L2_ADDR
; @requires next
; @resident shared
; @calls L2_BEGIN
; HL = x、DE = y (符号付き)。画面の外なら CF。中なら、その点のあるページを MMU2 に写し (今と同じなら
; 写さない)、HL = 4000H〜5FFFH の番地、A = その点のビット (8 ビットの解像度は FFH、640x256 は偶数の x が
; F0H、奇数が 0FH)、NC。DE は変えない。BC が変わる
LD A,D
OR A
SCF
RET NZ                      ; y < 0 か 256 以上
LD A,(L2W_MODE)
OR A
JR NZ,.cols
OR H                        ; 256x192: x は 0〜255、y は 0〜191
SCF
RET NZ
LD A,E
CP 192
CCF
RET C
LD B,$FF
LD C,E                      ; ページ = y / 32、番地 = 4000H + (y mod 32) * 256 + x
LD A,E
JR .page
.cols
DEC A
LD A,H
JR NZ,.c640
OR A                        ; 320x256: x は 0〜319
JR Z,.c320
DEC A
SCF
RET NZ
LD A,L
CP 64
CCF
RET C
.c320
LD B,$FF
JR .col
.c640                       ; 640x256: x は 0〜639、列 = x / 2、偶数の x が上位 4 ビット
CP 2
JR C,.in640
SCF
RET NZ
LD A,L
CP 128
CCF
RET C
.in640
LD B,$F0
SRL H
RR L
JR NC,.col
LD B,$0F
.col                        ; 列ごと: ページ = 列 / 32、番地 = 4000H + (列 mod 32) * 256 + y
LD C,L
LD A,L
LD L,E
.page                       ; A = 行 (列) の下位 8 ビット、H のビット 0 = 列の上位
RLCA
RLCA
RLCA
AND 7
BIT 0,H
JR Z,.map
OR 8
.map                        ; A = Layer 2 のはじめからのページ。今と違えば MMU2 に写す
LD H,A
LD A,(L2W_BASE)
ADD A,H
LD H,A
LD A,(L2W_CUR)
CP H
JR Z,.same
LD A,H
LD (L2W_CUR),A
DB $ED,$92,$52              ; NEXTREG $52,A
.same
LD A,C
AND 31
OR $40
LD H,A
LD A,B
OR A
RET


; @name L2_PUT
; @requires next
; @resident shared
; @calls L2_BEGIN
; HL = 番地、A = 点のビット (L2_ADDR の値)。その点を L2W_CB の色にする。A・B が変わる
LD B,A
LD A,(L2W_CB)
XOR (HL)
AND B
XOR (HL)
LD (HL),A
RET


; @name L2_ARGS
; @requires next
; @resident shared
; 引数 5 つの関数 (x1, y1, x2, y2, c) が L2_BEGIN (割り込みを止める) の後に呼ぶ。スタックの引数を
; L2W_P1〜P4 (x1, y1, x2, y2) に写し、C = 色。呼ばれたときのスタックは、近い順に (この戻り先),
; (関数の戻り先), c, y2, x2, y1, x1
LD HL,4
ADD HL,SP
LD C,(HL)
INC HL
INC HL
LD DE,L2W_P4
LD B,4
.copy
LD A,(HL)
LD (DE),A
INC HL
INC DE
LD A,(HL)
LD (DE),A
INC HL
DEC DE
DEC DE
DEC DE
DJNZ .copy
RET
L2W_P1:
DW 0
L2W_P2:
DW 0
L2W_P3:
DW 0
L2W_P4:
DW 0


; @name L2_RECT
; @requires next
; @resident shared
; @calls L2_BEGIN,L2_ADDR,L2_ARGS
; L2_BEGIN の後に呼ぶ。L2W_P1〜P4 (x1, y1, x2, y2、どちらの順でも) の四角 (両端を含む) を L2W_CB の色で
; 塗る。画面に切り詰めてから、256x192 は行ごと、ほかは列ごと (列の中の番地が続く) に埋める
LD HL,(L2W_P1)
LD DE,(L2W_P3)
CALL .order
LD BC,256                   ; 幅
LD A,(L2W_MODE)
OR A
JR Z,.w
LD BC,320
DEC A
JR Z,.w
LD BC,640
.w
CALL .clip
RET C
LD (.x),HL
LD (.x2),DE
LD HL,(L2W_P2)
LD DE,(L2W_P4)
CALL .order
LD BC,256                   ; 高さ
LD A,(L2W_MODE)
OR A
JR NZ,.h
LD BC,192
.h
CALL .clip
RET C
LD (.y),HL
LD (.y2),DE
LD A,(L2W_MODE)
OR A
JR NZ,.cols
LD HL,(.x2)                 ; 行ごと: 1 行の長さ
LD DE,(.x)
OR A
SBC HL,DE
INC HL
LD (.n),HL
.rows
LD HL,(.x)
LD DE,(.y)
CALL L2_ADDR
CALL .run
LD HL,(.y)
LD DE,(.y2)
OR A
SBC HL,DE
RET Z
LD HL,(.y)
INC HL
LD (.y),HL
JR .rows
.cols
LD HL,(.y2)                 ; 列ごと: 1 列の長さ
LD DE,(.y)
OR A
SBC HL,DE
INC HL
LD (.n),HL
.col
LD HL,(.x)
LD DE,(.y)
CALL L2_ADDR
CP $F0
JR NZ,.fill
PUSH HL                     ; 640x256 の偶数の x: 右の x も塗るなら 1 バイト全部
LD HL,(.x)
LD DE,(.x2)
OR A
SBC HL,DE
POP HL
JR NC,.fill
LD DE,(.x)
INC DE
LD (.x),DE
LD A,$FF
.fill
CALL .run
LD HL,(.x)
LD DE,(.x2)
OR A
SBC HL,DE
RET Z
LD HL,(.x)
INC HL
LD (.x),HL
JR .col
.order                      ; HL > DE (符号付き) なら入れ替える
PUSH HL
PUSH DE
LD A,H
XOR $80
LD H,A
LD A,D
XOR $80
LD D,A
OR A
SBC HL,DE
POP DE
POP HL
RET C
RET Z
EX DE,HL
RET
.clip                       ; HL <= DE、BC = 幅 (高さ)。画面に重ならなければ CF。重なれば HL = max(HL, 0)、DE = min(DE, BC - 1)
BIT 7,D
SCF
RET NZ
BIT 7,H
JR Z,.lo
LD HL,0
.lo
PUSH HL
OR A
SBC HL,BC
POP HL
CCF
RET C
PUSH HL
LD H,D
LD L,E
OR A
SBC HL,BC
POP HL
JR C,.in
LD D,B
LD E,C
DEC DE
.in
OR A
RET
.run                        ; HL = はじめ、A = 点のビット。.n バイト (1〜256。行・列の中で番地が続く) を塗る
LD BC,(.n)
CP $FF
JR NZ,.rmw
LD A,(L2W_CB)
LD (HL),A
DEC BC
LD A,B
OR C
RET Z
LD D,H
LD E,L
INC DE
LDIR
RET
.rmw
LD D,A
LD A,(L2W_CB)
LD E,A
.rmwl
LD A,(HL)
XOR E
AND D
XOR (HL)
LD (HL),A
INC HL
DEC BC
LD A,B
OR C
JR NZ,.rmwl
RET
.x
DW 0
.y
DW 0
.x2
DW 0
.y2
DW 0
.n
DW 0


; @name L2_CLS
; @requires next
; @resident shared
; @param_count 1
; @calls L2_BEGIN,L2_END,DMA_FILL
; L2_CLS(c): 描く先の Layer 2 全体 (256x192 は 6 ページ、ほかは 10 ページ) を色 c で埋める。8K ずつ
; MMU2 に写して DMA で埋める (後の DMA には DMA_FILL と同じ設定が残る)
LD C,L
CALL L2_BEGIN
RET C
LD A,(L2W_MODE)
OR A
LD B,6
JR Z,.pages
LD B,10
.pages
LD A,(L2W_BASE)
.page
PUSH BC
PUSH AF
DB $ED,$92,$52              ; NEXTREG $52,A
LD (L2W_CUR),A
LD HL,$4000
LD A,(L2W_CB)
LD E,A
LD BC,$2000
CALL DMA_FILL
POP AF
INC A
POP BC
DJNZ .page
JP L2_END


; @name L2_PSET
; @requires next
; @resident shared
; @param_count 3
; @calls L2_BEGIN,L2_END,L2_ADDR,L2_PUT
; L2_PSET(x, y, c): HL = x、DE = y、BC = c。画面の外なら何もしない
CALL L2_BEGIN
RET C
CALL L2_ADDR
CALL NC,L2_PUT
JP L2_END


; @name L2_POINT
; @requires next
; @resident shared
; @param_count 2
; @calls L2_BEGIN,L2_END,L2_ADDR
; L2_POINT(x, y): HL = x、DE = y。その点の色 (640x256 は 0〜15) を返す。画面の外、描けないときは 0
CALL L2_BEGIN
JR C,.none
CALL L2_ADDR
JR NC,.in
LD A,0
JR .out
.in
LD B,A
LD A,(HL)
AND B
BIT 0,B
JR NZ,.out
RRCA
RRCA
RRCA
RRCA
.out
LD L,A
LD H,0
JP L2_END
.none
LD HL,0
RET


; @name L2_BFILL
; @requires next
; @resident shared
; @param_count 5
; @calls L2_ARGS,L2_BEGIN,L2_END,L2_RECT
; L2_BFILL(x1, y1, x2, y2, c): 塗った四角 (両端を含む、どちらの順でも)。画面に切り詰める
LD HL,2                     ; C = 色 (いちばん近い引数)。引数を写すのは割り込みを止めてから
ADD HL,SP
LD C,(HL)
CALL L2_BEGIN
RET C
CALL L2_ARGS
CALL L2_RECT
JP L2_END


; @name L2_BOX
; @requires next
; @resident shared
; @param_count 5
; @calls L2_ARGS,L2_BEGIN,L2_END,L2_RECT
; L2_BOX(x1, y1, x2, y2, c): 四角の枠 (両端を含む)。太さ 1 の塗った四角 4 つ (下・上・左・右)
LD HL,2                     ; C = 色。引数を写すのは割り込みを止めてから
ADD HL,SP
LD C,(HL)
CALL L2_BEGIN
RET C
CALL L2_ARGS
LD HL,(L2W_P2)
LD (.y1),HL
LD HL,(L2W_P4)              ; 下 (x1, y2)-(x2, y2)
LD (L2W_P2),HL
CALL L2_RECT
LD HL,(.y1)                 ; 上 (x1, y1)-(x2, y1)
LD (L2W_P2),HL
LD HL,(L2W_P4)
LD (.y2),HL
LD HL,(.y1)
LD (L2W_P4),HL
CALL L2_RECT
LD HL,(.y2)                 ; 左 (x1, y1)-(x1, y2)
LD (L2W_P4),HL
LD HL,(L2W_P3)
LD (.x2),HL
LD HL,(L2W_P1)
LD (L2W_P3),HL
CALL L2_RECT
LD HL,(.x2)                 ; 右 (x2, y1)-(x2, y2)
LD (L2W_P1),HL
LD (L2W_P3),HL
CALL L2_RECT
JP L2_END
.y1
DW 0
.y2
DW 0
.x2
DW 0


; @name L2_LINE
; @requires next
; @resident shared
; @param_count 5
; @calls L2_ARGS,L2_BEGIN,L2_END,L2_ADDR,L2_PUT,L2_RECT
; L2_LINE(x1, y1, x2, y2, c): 線 (両端を含む)。端は -4096〜4095 (その外の端があれば何もしない。この範囲
; なら差・その 2 倍・誤差が符号付き 16 ビットに収まり、歩みは 8192 回まで)。線の全体をブレゼンハムで
; たどり、画面の中の点だけを書く。縦・横の線は L2_RECT で塗る
LD HL,2                     ; C = 色。引数を写す・確かめるのは割り込みを止めてから
ADD HL,SP
LD C,(HL)
CALL L2_BEGIN
RET C
CALL L2_ARGS
LD HL,L2W_P1
LD B,4
.range
LD E,(HL)
INC HL
LD A,(HL)
INC HL
ADD A,$10
AND $E0
JP NZ,L2_END
DJNZ .range
LD HL,(L2W_P1)
LD DE,(L2W_P3)
OR A
SBC HL,DE
JR Z,.rect
LD HL,(L2W_P2)
LD DE,(L2W_P4)
OR A
SBC HL,DE
JR NZ,.slope
.rect
CALL L2_RECT
JP L2_END
.slope
LD HL,(L2W_P1)              ; X = x1、Y = y1
LD (.x),HL
LD HL,(L2W_P2)
LD (.y),HL
LD HL,(L2W_P3)              ; DX = |x2 - x1|、SX = ±1
LD DE,(L2W_P1)
LD BC,1
OR A
SBC HL,DE
JP P,.dxp
CALL .neg
LD BC,-1
.dxp
LD (.dx),HL
LD (.sx),BC
LD HL,(L2W_P4)              ; DY = -|y2 - y1|、SY = ±1
LD DE,(L2W_P2)
LD BC,1
OR A
SBC HL,DE
JP P,.dyp
CALL .neg
LD BC,-1
.dyp
CALL .neg
LD (.dy),HL
LD (.sy),BC
LD DE,(.dx)                 ; ERR = DX + DY
ADD HL,DE
LD (.err),HL
LD HL,(.dy)                 ; 歩み = max(DX, -DY)
CALL .neg
PUSH HL
OR A
SBC HL,DE
POP HL
JR NC,.nmax
EX DE,HL
.nmax
LD (.n),HL
.step
LD HL,(.x)
LD DE,(.y)
CALL L2_ADDR
CALL NC,L2_PUT
LD HL,(.n)
LD A,H
OR L
JP Z,L2_END
DEC HL
LD (.n),HL
.go
LD HL,(.err)                ; E2 = 2 * ERR (BC)
ADD HL,HL
LD B,H
LD C,L
LD DE,(.dy)                 ; E2 >= DY なら ERR += DY、X += SX
OR A
SBC HL,DE
JP M,.ny
LD HL,(.err)
ADD HL,DE
LD (.err),HL
LD HL,(.x)
LD DE,(.sx)
ADD HL,DE
LD (.x),HL
.ny
LD HL,(.dx)                 ; E2 <= DX なら ERR += DX、Y += SY
OR A
SBC HL,BC
JP M,.step
LD HL,(.err)
LD DE,(.dx)
ADD HL,DE
LD (.err),HL
LD HL,(.y)
LD DE,(.sy)
ADD HL,DE
LD (.y),HL
JP .step
.neg                        ; HL = -HL
LD A,H
CPL
LD H,A
LD A,L
CPL
LD L,A
INC HL
RET
.x
DW 0
.y
DW 0
.dx
DW 0
.dy
DW 0
.sx
DW 0
.sy
DW 0
.err
DW 0
.n
DW 0


; @name L2_DRAWBANK
; @requires next
; @resident shared
; @param_count 1
; @calls L2WORK
; L2_DRAWBANK(bank): 描く先の 16K バンク。0 なら表示しているバンク (NextReg 12H。はじめは 0)
LD A,L
LD (L2W_BANK),A
RET


; @name PCM_CORE
; @requires next
; @resident shared
; @works PCM_BUF:1024
; PCM_PLAY・PCM_LOOP・PCM_UPDATE・PCM_STOP の本体。+0 鳴らす (A = 0 は 1 回、1 は繰り返す。HL = ページ、
; DE = 長さ、BC = 1 秒のバイトの数)、+3 止める、+26 進める。音 (符号なし 8 ビット) を 1,024 バイトのリング
; PCM_BUF へ写し、zxnDMA がリングを繰り返し DAC (ポート FFDFH) へ送る (バーストモード・プリスケーラ・
; 自動の再スタート。バイトの間は CPU が走る)。進めるたびに、DMA が送り終えた所をページの続きで満たす
; (MMU2 に音のページを写す間は割り込みを止める。FREADPAGE と同じ)。音の終わりの後は 80H (無音) で満たし、
; リングが全部無音になったら止める。止めるときは DAC を 80H (無音) にする。状態は IX からの相対で読み書きする
JP .start
.stop                       ; +3
LD A,$83                    ; WR6 DISABLE
OUT ($6B),A
LD A,$C3                    ; WR6 RESET (プリスケーラも 0 に戻る)
OUT ($6B),A
LD BC,$FFDF                 ; DAC を 80H (無音) に (止めた所の値を残さない)
LD A,$80
OUT (C),A
XOR A
LD (.v),A                   ; 鳴っていない
.zero
LD HL,0
RET
.update                     ; +26
LD IX,.v
LD A,(IX+0)
OR A
JR Z,.zero
LD A,$BB                    ; 読むマスク: ポート A・B の番地
OUT ($6B),A
LD A,$78
OUT ($6B),A
.again                      ; A の上位を 2 度読み、間に読んだ下位と合わせる (読む間も DMA は進むので、
LD A,$A7                    ; 上位が 2 度とも同じときだけ、下位と同じ時の上位と言える)
OUT ($6B),A
IN A,($6B)                  ; A の下位 (使わない)
IN A,($6B)
LD H,A                      ; A の上位 (1 度目)
IN A,($6B)
LD E,A                      ; B の下位
IN A,($6B)
LD D,A                      ; B の上位
LD A,$A7
OUT ($6B),A
IN A,($6B)
LD L,A                      ; A の下位
IN A,($6B)
CP H                        ; A の上位 (2 度目)
JR NZ,.again
LD A,E                      ; ポート B が FFDFH で、ポート A がリングの中 (頭〜頭 + 1024) のときだけ
CP $DF                      ; PCM の DMA (ほかの関数が DMA を使えば、どちらかが外れる)
JR NZ,.stop
INC D
JR NZ,.stop
LD E,(IX+17)
LD D,(IX+18)
OR A
SBC HL,DE
JR C,.stop
LD BC,-1025
ADD HL,BC
JR C,.stop
INC HL                      ; HL = DMA が次に送る所 (0〜1023)
LD A,H
AND 3
LD H,A
LD E,(IX+12)
LD D,(IX+13)
OR A
SBC HL,DE
LD A,H
AND 3
LD B,A
LD C,L                      ; BC = 送り終えた数
CALL .fill
LD A,(IX+15)
CP 4
JR NC,.stop                 ; 無音を 1,024 バイト満たした (音は全部鳴った)
LD HL,1
RET
.start
OR A                        ; 引数を確かめてから止める (おかしければ、鳴っている音もそのまま)
JR Z,.once
INC D
DEC D
RET Z                       ; 繰り返す音が 256 バイトより短い (頭へ戻るたびに区切るので、写すのが追いつかない)
.once
PUSH AF
LD A,D
OR E
JR Z,.bad                   ; 長さ 0
INC H
DEC H
JR NZ,.bad                  ; ページが 255 より大きい
PUSH DE
DEC DE
LD A,D
RLCA
RLCA
RLCA
AND 7
POP DE
ADD A,L
JR C,.bad                   ; 最後のバイトのページが 255 を越える
PUSH HL
LD HL,-3432
ADD HL,BC
CCF
JR C,.hz                    ; 3,432 より小さい
LD HL,-31251
ADD HL,BC                   ; 31,250 より大きい
.hz
POP HL
JR NC,.ok
.bad
POP AF
RET
.ok
POP AF
LD IX,.v
LD (IX+1),A
LD (IX+2),L
LD (IX+5),E
LD (IX+6),D
PUSH BC
CALL .stop
POP BC
LD H,B                      ; プリスケーラ = (875000 + hz / 2) / hz (28〜255)
LD L,C
SRL H
RR L
LD DE,$59F8                 ; 875000 = 0D59F8H
ADD HL,DE
LD A,$0D
ADC A,0
LD E,$FF
.div
INC E
OR A
SBC HL,BC
SBC A,0
JR NC,.div
LD (IX+25),E
CALL .rewind
XOR A
LD (IX+12),A
LD (IX+13),A
LD (IX+14),A
LD (IX+15),A
LD BC,1024
CALL .fill
LD BC,$243B                 ; NextReg 08H の bit 3 (DAC を働かせる)。ほかの bit は読んだまま
LD A,8
OUT (C),A
INC B
IN A,(C)
OR 8
OUT (C),A
LD HL,.prog
LD BC,.proglen*256+$6B
OTIR
INC (IX+0)
RET
.rewind                     ; 読む所を音の頭に戻す
LD HL,.page0
LD DE,.page
LD BC,5
LDIR
RET
.fill                       ; BC (0〜1024) バイトをリングの WR から満たす
LD A,B
OR C
RET Z
PUSH BC
LD HL,1024
LD E,(IX+12)
LD D,(IX+13)
OR A
SBC HL,DE
CALL .min                   ; リングの終わりまで
LD L,(IX+10)
LD H,(IX+11)
LD A,H
OR L
JR NZ,.data
OR (IX+1)
JR Z,.silence
CALL .rewind                ; 繰り返す: 頭から続ける
POP BC
JR .fill
.silence
LD L,(IX+14)
LD H,(IX+15)
ADD HL,BC
LD (IX+14),L
LD (IX+15),H
CALL .dest
PUSH BC
.s1
LD (HL),$80
INC HL
DEC BC
LD A,B
OR C
JR NZ,.s1
POP BC
JR .next
.data
CALL .min                   ; 音の残りまで
LD HL,$2000
LD E,(IX+8)
LD D,(IX+9)
OR A
SBC HL,DE
CALL .min                   ; ページの終わりまで
LD A,I                      ; P/V = IFF2
JP PE,.ion
LD A,I                      ; NMOS の Z80 の読み違いに備えて、もう一度読む
.ion
PUSH AF
DI
PUSH BC
LD BC,$243B
LD A,$52
OUT (C),A
INC B
IN A,(C)
POP BC
PUSH AF                     ; 今の MMU2 のページ
LD A,(IX+7)
DB $ED,$92,$52              ; NEXTREG $52,A
CALL .dest
EX DE,HL
LD L,(IX+8)
LD H,(IX+9)
SET 6,H                     ; 4000H + ページの中の位置
PUSH BC
LDIR
POP BC
POP AF
DB $ED,$92,$52              ; NEXTREG $52,A
POP AF
JP PO,.ioff
EI
.ioff
LD L,(IX+10)
LD H,(IX+11)
OR A
SBC HL,BC
LD (IX+10),L
LD (IX+11),H
LD L,(IX+8)
LD H,(IX+9)
ADD HL,BC
BIT 5,H
JR Z,.same
INC (IX+7)           ; ページの終わり: 次のページの頭
LD H,0
.same
LD (IX+8),L
LD (IX+9),H
.next
LD L,(IX+12)            ; WR を進める (1024 で 0)
LD H,(IX+13)
ADD HL,BC
LD A,H
AND 3
LD (IX+12),L
LD (IX+13),A
POP HL
OR A
SBC HL,BC
LD B,H
LD C,L
JP .fill
.min                        ; BC = BC と HL の小さい方
OR A
SBC HL,BC
RET NC
ADD HL,BC
LD B,H
LD C,L
RET
.dest                       ; HL = リングの WR の番地
LD L,(IX+12)
LD H,(IX+13)
LD E,(IX+17)
LD D,(IX+18)
ADD HL,DE
RET
.v                          ; IX: +0 .on、+1 .loop、+2 .page0、+5 .len0、+7 .page、+8 .ofs、+10 .left、+12 .wr、
.on                         ; +14 .tail、+17 .buf、+25 .pre
DB 0
.loop
DB 0
.page0                      ; .page0〜.len0 は .page〜.left の初めの値 (.rewind が写す)
DB 0
DW 0
.len0
DW 0
.page
DB 0
.ofs
DW 0
.left
DW 0
.wr
DW 0
.tail                       ; 音の終わりの後に満たした無音の数
DW 0
.prog
DB %01111101                ; WR0 A→B、A の番地と長さが続く
.buf
DW PCM_BUF
DW 1024
DB %01010100                ; WR1 A はメモリ、増える、タイミングが続く
DB %00000010                ; A のタイミング: 2 サイクル
DB %01101000                ; WR2 B は I/O、固定、タイミングが続く
DB %00100010                ; B のタイミング: 2 サイクル、プリスケーラが続く
.pre
DB 0
DB %11001101                ; WR4 バースト、B の番地が続く
DW $FFDF
DB %10100010                ; WR5 自動の再スタート
DB $CF                      ; LOAD
DB $87                      ; ENABLE
.proglen EQU $ - .prog


; @name PCM_PLAY
; @requires next
; @resident shared
; @param_count 3
; @calls PCM_CORE
; PCM_PLAY(page, len, hz): ページ page の頭から len バイト (8K を越えた分は次のページへ) を、1 秒に hz
; バイトの速さで 1 回鳴らす。鳴っている音は止めてから鳴らす。len = 0、hz が 3,432〜31,250 の外、page が
; 255 より大きい、最後のバイトのページが 255 を越えるときは何もしない (鳴っている音もそのまま)。
; ページの範囲は見ない (呼ぶ側の責任)
XOR A
JP PCM_CORE


; @name PCM_LOOP
; @requires next
; @resident shared
; @param_count 3
; @calls PCM_CORE
; PCM_LOOP(page, len, hz): PCM_PLAY と同じ音を PCM_STOP まで繰り返す。len が 256 より小さいときも何もしない
; (短い波形は、繰り返して 256 バイト以上に並べておく)
LD A,1
JP PCM_CORE


; @name PCM_UPDATE
; @requires next
; @resident shared
; @param_count 0
; @calls PCM_CORE
; PCM_UPDATE(): 1 フレームに 1 回呼ぶ。ページから次の分をリングへ写す。鳴っている間は 1、鳴り終わった
; (止まった、ほかの関数が DMA を使った) ら 0
JP PCM_CORE+26


; @name PCM_STOP
; @requires next
; @resident shared
; @param_count 0
; @calls PCM_CORE
; PCM_STOP(): 止める (DMA の DISABLE と RESET、DAC を 80H に)。値は 0
JP PCM_CORE+3

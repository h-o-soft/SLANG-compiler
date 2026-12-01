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



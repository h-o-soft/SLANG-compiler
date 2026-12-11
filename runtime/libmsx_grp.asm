; Converted from lib/libdef/libmsx_grp.yml
; SLANG Runtime Library (new format)

; @name MSXGRPBASE
; @resident shared
; @calls MSXGRPSYS,MSXGRPWORK
; @lib MSXLIB
CONSOLE_COLUMNS equ 32
CONSOLE_ROWS equ 24
CALSLT EQU $001C
WRTVRM EQU $004D
SETWRT EQU $0053
FILVRM equ $0056
LDIRVM equ $005C
INIGRP equ $0072
INIMLT equ $0075
CHGCLR equ $0062
INIT32 equ $006F
INITXT EQU $006C
WRTVDP EQU $0047

BDRCLR equ $F3EB
FORCLR equ $F3E9
BAKCLR equ $F3EA

RG0SAV EQU $F3DF
RG1SAV EQU $F3E0
RG2SAV EQU $F3E1
RG3SAV EQU $F3E2
RG4SAV EQU $F3E3
RG5SAV EQU $F3E4
RG6SAV EQU $F3E5
RG7SAV EQU $F3E6

VDP_DATA EQU $98
VDP_DATAIN EQU $98
VDP_CMD EQU $99
VDP_STATUS EQU $99


; @name MSX_CALLBIOS
; @resident shared
; @calls MSXGRPSYS
; @lib MSXLIB
	push hl
	pop ix
	jp msxbios

; @name MSX_SCREEN
; @resident shared
; @calls MSXGRPSYS
; @lib MSXLIB
	ld	a,l
	ld	hl, 005Fh	; CHGMOD
	push	hl
	pop	ix
	jp msxbios

; @name MSXGRPSYS
; @resident shared
; @lib MSXLIB

msxbios:
	push iy
	ld	iy,($FCC0)
	call	$001C		; CALSLT
	pop iy
	ei
	ret

; @name MSX_SET_COLOR
; @resident shared
; @calls MSXGRPBASE,MSXGRPWORK,MSXGRPSYS
; @lib MSXLIB
	; HL = foreground
	; DE = background
	; BC = border
	ld	a,e		;border
	ld	(BDRCLR),a
	ld	a,l		;foreground
	and	$0f
	ld	(FORCLR),a
	rlca
	rlca
	rlca
	rlca
	and	$f0
	ld	l,a
	ld	a,c		;background
	and	$0f
	ld	(BAKCLR),a
	or	l
	ld	(VDP_ATTR),a
	ld	a,(0FCAFh)	;SCRMOD
	ld	ix,CHGCLR
	call	msxbios
	ret

; @name MSX_VWRITE
; @resident shared
; @calls MSXGRPBASE,MSXGRPWORK,MSXGRPSYS,MSXLDIRVM
; @lib MSXLIB
	; hl = source, de = dest, bc = count
	; プログラムから見えるメモリを送る (env の土台の MSXLDIRVM。msx2・msxlsx では 0100H〜3FFFH のデータも送れる)。
	; count = 0 は何もしない
	jp	!MSXLDIRVM

; @name MSX_VWRITE_BIOS
; @resident shared
; @calls MSXGRPBASE,MSXGRPWORK,MSXGRPSYS
; @lib MSXLIB
	; hl = source, de = dest, bc = count
	; BIOS の LDIRVM をそのまま呼ぶ。0000H〜3FFFH は BIOS の ROM として読む (字の形 (CGTABL) などを写す)。
	; 4000H より上はプログラムのメモリ。count = 0 は何もしない
	ld	a,b
	or	c
	ret	z
	ld	ix,LDIRVM
	jp	msxbios

; @name MSX_VWRITE_DIRECT
; @resident shared
; @calls MSXGRPBASE,MSXGRPWORK,MSXGRPSYS
; @lib MSXLIB
	; hl = source, de = dest, bc = count
	push ix
	ex de,hl

	ld	ix,SETWRT
	call	msxbios
	ld	l,c	; count - bc is preserved by bios
	ld	h,b

	ld	bc,VDP_DATA
wrtloop:
	ld	a,(de)
	out	(c),a

	inc	de
	dec	hl
	ld	a,h
	or	l
	jr	nz,wrtloop
	pop	ix
	ret

; @name MSX_VFILL
; @resident shared
; @calls MSXGRPBASE,MSXGRPWORK,MSXGRPSYS
; @lib MSXLIB
	; hl = addr, value = de, count = bc
	ld a, e		; value

	ld ix,FILVRM
	jp	msxbios

; @name GET_VDP_REG
; @resident shared
; @calls MSXGRPBASE,MSXGRPWORK,MSXGRPSYS
; @lib MSXLIB
	ld de,RG0SAV
	add hl,de

	ld	l,(hl)
	ld	h,0

	ret

; @name SET_VDP_REG
; @resident shared
; @calls MSXGRPBASE,MSXGRPWORK,MSXGRPSYS
; @lib MSXLIB
	push	ix
	ld	c,l
	ld	b,e
	ld	ix,WRTVDP
	call	msxbios
	pop	ix
	ret

; @name SET_SPRITE_16HFLIP
; @resident shared
; @calls MSXGRPBASE,MSXGRPWORK,MSXGRPSYS
; @lib MSXLIB
	; hl = pattern index, de = data
SP_PATTERNS EQU $3800

_ubox_set_sprite_pat16_flip:
	; add pattern(hl = pattern index)
	add hl, hl
	add hl, hl
	add hl, hl
	add hl, hl
	add hl, hl
	ld bc,SP_PATTERNS
	add hl, bc

	push de
	ld bc, 16
	ex de, hl
	add hl, bc
	ex de, hl
	call flip

	pop de
	call flip

	ret

flip:
	ld b, 16
flip0:
	call flip_and_copy
	inc hl
	inc de
	djnz flip0
	ret

flip_and_copy:
	ld a, (de)
	ld c, a
  	rlca
  	rlca
  	xor c
 	and $aa
	xor c
	ld c, a
	rlca
	rlca
	rlca
	rrc c
	xor c
	and $66
	xor c

	ld ix,WRTVRM
	jp MSXLIB.msxbios
	;jp WRTVRM

; @name MSXGRPWORK
; @resident shared
; @lib MSXLIB
; @works VDP_ATTR:1
;


; @name MSXCALLS
; @resident shared
CHPUT   EQU $00A2
EXPTBL  EQU $FCC1
ENASLT  EQU $0024
INIT32  EQU $006F
RSLREG  EQU $0138
CHGMOD  EQU $005F
LINL40  EQU $F3AE
POSIT   EQU $00C6
GTSTCK  EQU $00D5


; @name sSCRN
; @resident shared
; @calls MSXGRPSYS
; 画面の字を読む (SCREEN(x,y) の下回り)。L = 桁、H = 行 (LOCATE と同じ 0 から)。A に字。
; SCREEN 0 (40 桁・80 桁) と SCREEN 1 のときだけ読む。ほかのモードでは 0。VRAM は BIOS の RDVRM で読む (CALSLT 越し)。
; BIOS は字の並び (LINLEN 桁) を画面の真ん中に寄せるので、左に (本当の桁数 + 1 - LINLEN) / 2 桁の空きがある
PUSH IX
PUSH BC
PUSH DE
PUSH HL
LD A,($FCAF)            ; SCRMOD
OR A
JR Z,.scr0
DEC A
JR NZ,.none
LD DE,($F3BD)           ; T32NAM
LD B,32
JR .calc
.scr0
LD DE,($F3B3)           ; TXTNAM
LD A,($F3AE)            ; LINL40
LD B,40
CP 41
JR C,.calc
LD B,80
.calc
LD A,B
INC A
LD C,A
LD A,($F3B0)            ; LINLEN
LD H,A
LD A,C
SUB H
SRL A                   ; 左の空き
POP HL
PUSH HL                 ; L = 桁、H = 行
ADD A,L
LD L,A
LD A,H                  ; 行
LD H,0                  ; HL = 左の空き + 桁
ADD HL,DE
LD E,B
LD D,0                  ; DE = 1 行の字の数
.mul
OR A
JR Z,.read
ADD HL,DE
DEC A
JR .mul
.read
LD IX,$004A             ; RDVRM
CALL MSXLIB.msxbios
JR .done
.none
XOR A
.done
POP HL
POP DE
POP BC
POP IX
RET


; @name STICK2
; @resident shared
; @calls MSXCALLS,MSXGRPSYS
LD A,L
LD IX,GTSTCK
CALL MSXLIB.msxbios
; CALL GTSTCK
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


; @name STRIG
; @resident shared
; @param_count 1
; @calls MSXCALLS,MSXGRPSYS
; STRIG(n): トリガーのボタンが押されていれば 1、いなければ 0 (PC-8001 の env の STRIG と同じ値)。
; n = 0 スペースキー、1 ジョイスティック 1 のボタン A、2 ジョイスティック 2 のボタン A、3 ジョイスティック 1 の
; ボタン B、4 ジョイスティック 2 のボタン B (BIOS の GTTRIG、00D8H)。n が 0〜4 の外なら BIOS を呼ばずに 0
LD A,H
OR A
JR NZ,.no
LD A,L
CP 5
JR NC,.no
LD IX,$00D8             ; GTTRIG
CALL MSXLIB.msxbios
LD HL,0
OR A
RET Z
INC L
RET
.no
LD HL,0
RET



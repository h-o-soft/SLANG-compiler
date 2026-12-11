; Converted from lib/libdef/libmsxrom_base.yml
; SLANG Runtime Library (new format)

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


; @name SLANGINIT
; @resident local
; @calls MSXWORK,MSXCALLS
; MSX 32k ROM

; ### ROM header ###
db "AB"   ; ID for auto-executable ROM
dw INIT   ; Main program execution address.
dw 0      ; STATEMENT
dw 0      ; DEVICE
dw 0      ; TEXT
dw 0,0,0  ; Reserved

INIT:
call RSLREG
rrca
rrca
and 3
ld c,a
ld b,0
ld hl,EXPTBL
add hl,bc
ld a,(hl)
and 80h
or c
ld c,a
inc hl
inc hl
inc hl
inc hl
ld a,(hl)
and 0Ch
or c
ld h,080h
call ENASLT

; WORK ZERO CLEAR
XOR A
LD HL,__WORK__
LD DE,__WORK__+1
LD BC,__WORKEND__-__WORK__-1
LD (HL),A
LDIR

<<CALLINITIALIZER>>

LD IY,__IYWORK

CALL MAIN
INFLOOP:
JP INFLOOP


; @name STOP
; @resident shared
; @param_count 0
JP INFLOOP


; @name MSXTIMIWORK
; @resident shared
; MSXTIMIHOOK の小さな入口と印 (PSG を使うプログラムだけの WORK)
; @works TIMISTUB:10,TIMIHOOKED:1


; @name MSXTIMIHOOK
; @resident shared
; @calls MSXTIMIWORK
; HL = ドライバ (RET で終わる)。H.TIMI から呼ぶようにする。DI の中で呼ぶ。
; WORK に小さな入口 (PUSH AF・CALL ドライバ・POP AF + 元の H.TIMI の 5 バイト) を作り、H.TIMI をそこへ向ける
; (A は VDP の状態で、元のフックに渡すので保つ)。ROM の形では、割り込みの間もページ 1・2 はカートリッジのままなので、
; スロットは替えない。2 回目からは、ドライバの番地を書き換えるだけ
LD (TIMISTUB+2),HL
LD A,(TIMIHOOKED)
OR A
RET NZ
INC A
LD (TIMIHOOKED),A
LD A,$F5
LD (TIMISTUB),A
LD A,$CD
LD (TIMISTUB+1),A
LD A,$F1
LD (TIMISTUB+4),A
LD HL,$FD9F
LD DE,TIMISTUB+5
LD BC,5
LDIR
LD A,$C3
LD ($FD9F),A
LD HL,TIMISTUB
LD ($FDA0),HL
RET


; @name MSXTIMIUNHOOK
; @resident shared
; @calls MSXTIMIWORK
; MSXTIMIHOOK で差し込んでいれば、H.TIMI を元に戻す (DI の中で呼ぶ)。差し込んでいなければ何もしない
LD A,(TIMIHOOKED)
OR A
RET Z
XOR A
LD (TIMIHOOKED),A
LD HL,TIMISTUB+5
LD DE,$FD9F
LD BC,5
LDIR
RET


; @name MSXLDIRVM
; @resident shared
; HL = 元、DE = VRAM、BC = 長さ。BIOS の LDIRVM で VRAM へ送る (ROM の形では、プログラムから見えるメモリと
; BIOS から見えるメモリは同じ)。長さ 0 は何もしない。IX は壊す
LD A,B
OR C
RET Z
PUSH IY
LD IX,$005C
LD IY,($FCC0)
CALL $001C
POP IY
EI
RET


; @name MSXWORK
; @resident shared
; @param_count 0
; @works sXYADR:2,sKBFAD:128,sKBFAD0:1,sKBFAD1:1,sKBFADX:81,sPRBF:80,sSUBPS:2,sSUBBF:256,sSPBK:2,WBOOTBK:2,WORK10:10
sCRTCD: DB $6F


; @name VDPEXITHOOK
; @resident shared
; 終わるときの VDP の戻しをつなぐ所 (msx2 の物と同じ名前)。ROM は DOS に戻らないので何もしない
RET

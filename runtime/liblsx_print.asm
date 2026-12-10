; Converted from lib/libdef/liblsx_print.yml
; SLANG Runtime Library (new format)

; @name WIDTH
; @resident shared
; @param_count 1
; WIDTH not supported
RET


; @name PRMODE
; @resident shared
; @param_count 1
; PRMODE not supported
RET


; @name SCREEN
; @resident shared
; @param_count 2
; @calls sSCRN
LD H,E
CALL sSCRN
LD L,A
LD H,0
RET


; @name LOCATE
; @resident shared
; @param_count 2
; @calls sLOC
LD H,E
JP sLOC


; @name PTAB
; @resident shared
; @param_count 1
; @calls PCR1
LD E,$09
JR PCR1


; @name PSPC
; @resident shared
; @param_count 1
; @calls PCR1
LD E,' '
JR PCR1


; @name PCRONE
; @resident shared
; @param_count 0
; @calls PCR
LD HL,1


; @name PCR
; @resident shared
; @param_count 1
; @calls PSTR2
EX DE,HL
LD HL,$0D0A
JR PSTR2


; @name PCR1
; @resident shared
; @param_count 1
; @calls PSTR
EX DE,HL


; @name PSTR
; @resident shared
; @param_count 2
; @calls PRT
.pstr1
LD A,D
OR E
RET Z
LD A,L
CALL PRT
DEC DE
JR .pstr1


; @name PSTR2
; @resident shared
; @param_count 2
; @calls PCHR
.pstr1
LD A,D
OR E
RET Z
CALL PCHR
DEC DE
JR .pstr1


; @name PCHR
; @resident shared
; @calls PRT
; 16-bit 値 HL のうち 0 バイトは出力しない。
; 従来はゼロを出力していたため、BDOS 6 で NUL が出て CP/M 実機は
; 問題なくても runcpm.sh の awk パイプ等で NUL 以降が欠落する。
LD A, H
OR A
CALL NZ,PRT
LD A, L
OR A
JR NZ,PRT
RET


; @name CRDISP
; @resident shared
; @calls PRT
LD A,$0D
JR PRT


; @name PHEX4
; @resident shared
; @param_count 1
; @calls PHEX2
LD A,H
CALL PHEX


; @name PHEX2
; @resident shared
; @param_count 1
; @calls PHEX
LD A,L


; @name PHEX
; @resident shared
; @param_count 1
; @calls SASC,PRT
PUSH AF
RRCA
RRCA
RRCA
RRCA
CALL SASC
CALL PRT

POP AF
CALL SASC


; @name PRT
; @resident shared
; @param_count 1
; @calls LSXCALLS
PUSH HL
PUSH DE
PUSH BC
PUSH IY
LD E,A
LD C,$06
CALL BDOS
POP IY
POP BC
POP DE
POP HL
RET

WORK10:
DB  "12345",0
DS  4


; @name PSIGN
; @resident shared
; @param_count 1
; @calls PRT,NEGHL,P10
BIT 7, H
JR Z,.psign1
LD A, $2D
CALL PRT
CALL NEGHL
.psign1


; @name P10
; @resident shared
; @param_count 1
; @function_type Machine
; @calls P10to5,P10toN
LD DE, -1
JR P10toN


; @name P10to5
; @resident shared
; @param_count 1
; @function_type Machine
; @calls P10toN
LD DE, 0005


; @name P10toN
; @resident shared
; @param_count 2
; @function_type Machine
; @calls PRT,VTOS,PMSX
PUSH DE
LD DE, WORK10
CALL VTOS
EX DE, HL
POP DE
LD A, E
CP $05
JR NC, .p10ton1
LD A, $05
SUB E
.p10ton2
INC HL
DEC A
JR NZ, .p10ton2
JR PMSX
.p10ton1
LD A, E
CP $FF
JR NZ, PMSX
.p10ton4
LD A, (HL)
CP $20
JR NZ, PMSX
INC HL
JR .p10ton4


; @name PMSX
; @resident shared
; @calls PMSX1
LD B, 00


; @name PMSX1
; @resident shared
; @calls PRT,PMSG
LD A, (HL)
CP B
RET Z
CALL PRT
INC HL
JR PMSX1


; @name PMSG
; @resident shared
; @calls PMSX1
LD B, $0D
JR PMSX1


; @name MPRNT
; @resident shared
; @calls PRT
EX (SP),HL
.mprnt2
LD A, (HL)
INC HL
OR A
JR Z, .mprnt1
CALL PRT
JR .mprnt2
.mprnt1
EX (SP),HL
RET


; @name VTOS
; @resident shared
; @param_count 2
; @function_type Machine
; @calls DIVHLDE8
PUSH HL
EXX
POP HL
EXX
LD HL, $0005
ADD HL, DE
LD (HL), $00
LD B, $05
.vtos1
EXX
LD E, $0A
CALL DIVHLDE8
LD A, E
ADD A, $30
EXX
DEC HL
LD (HL), A
DJNZ .vtos1
LD B, $04
.vtos3
LD A, (HL)
CP $30
JR NZ, .vtos2
LD (HL), $20
INC HL
DJNZ .vtos3
.vtos2
RET



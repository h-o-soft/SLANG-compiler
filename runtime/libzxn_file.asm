; Converted from lib/libdef/libzxn_file.yml
; SLANG Runtime Library (new format)

; NextZXOS の esxDOS の呼び出し (RST $08 / DB $9A〜$A1) は、引数を表の組 (A・BC・DE・HL・IX) のまま渡す。
; EXX はしない (前は各関数に EXX があり、モード・数・位置が届いていなかった。注釈にした M_P3DOS ($94) の呼び方の名残)。

; @name FOPEN
; @requires next
; @resident shared
; @calls ZXNCALLS,ZXNWORK
; HL = fname addr, DE = mode
PUSH IX

LD A,'*'
PUSH HL
POP IX
LD B,E

LD DE,FHEADER

RST $08
DB $9A  ; F_OPEN

LD L,A
LD H,0
POP IX

RET


; ; HL=fnum DE=fname addr BC=mode/open action/create action

; ; modeは3つの情報をマージした値となっている
; ; 0-2bit
; ; CONST DOS_MODE_EX_READ = 1;
; ; CONST DOS_MODE_EX_WRITE = 2;
; ; CONST DOS_MODE_EX_READWRITE = 3;
; ; CONST DOS_MODE_SHARED_READ = 5;
; ; CONST DOS_MODE_SHARED_WRITE = 6;
; ; CONST DOS_MODE_SHARED_READWRITE = 7;
; ;
; ; 3-5bit
; ; CONST DOS_OPENACT_ERROR = 0;
; ; CONST DOS_OPENACT_HEADER = (1 << 3);
; ; CONST DOS_OPENACT_NOHEADER = (2 << 3);
; ; CONST DOS_OPENACT_BACKUP = (3 << 3);
; ; CONST DOS_OPENACT_CREATE = (4 << 3);
; ;
; ; 6-7bit
; ; CONST DOS_CREATEACT_ERROR = 0;
; ; CONST DOS_CREATEACT_HEADER = (1 << 6);
; ; CONST DOS_CREATEACT_NOHEADER = (2 << 6);

; EX DE,HL
; LD B,L
; ; B = File number 0...15
; ; HL = fname address
; ; C  = mode
; LD D,C  ; backup mode

; ; mode
; LD A,C
; AND 7
; LD C,A

; ; open action
; LD A,D
; SRA A
; SRA A
; SRA A
; AND 7
; LD E,A

; ; create action
; LD A,D
; RLCA
; RLCA
; AND 3
; LD D,A

; PUSH IX

; EXX
; LD DE,DOS_OPEN
; LD C,0
; RST $08
; DB $94
; ; CALL DOS_OPEN


; POP IX
; JR NC,.error
; LD A,0
; JR .end
; .error
; .end
; LD L,A
; RET


; @name FCLOSE
; @requires next
; @resident shared
; @calls ZXNCALLS,ZXNWORK
; HL = File Handle
LD A,L

RST $08
DB $9B  ; F_CLOSE

LD L,A
LD H,0
RET


; PUSH IX

; EXX
; LD DE,DOS_CLOSE
; LD C,0
; RST $08
; DB $94
; ;CALL DOS_CLOSE

; POP IX

; JR NC,.error
; LD A,0
; JR .end
; .error
; .end
; LD L,A

; RET


; @name FSEEK
; @requires next
; @resident shared
; @calls ZXNCALLS,ZXNWORK
; HL = file handle, DE = bytes to seek address, BC = mode
PUSH IX

EX DE,HL
PUSH BC
POP IX

LD A,E
; HL = bytes to seek address
LD E,(HL)
INC HL
LD D,(HL)
INC HL
LD C,(HL)
INC HL
LD B,(HL)

RST $08
DB $9F  ; F_SEEK

EX DE,HL
LD E,C
LD D,B

POP IX
RET


; @name FSTAT
; @requires next
; @resident shared
; @calls ZXNCALLS,ZXNWORK
; HL = file handle, DE = stat address
PUSH IX

LD A,L
PUSH DE
POP IX

RST $08
DB $A1  ; F_STAT

POP IX
RET


; @name FREAD
; @requires next
; @resident shared
; @calls ZXNCALLS,ZXNWORK
; HL = file handle, DE = address, BC = size
; 値 (HL) は読んだバイトの数 (ファイルの終わりは 0)。失敗は Fc = 1 (GETREG() の後の ^CARRY)
PUSH IX
LD A,L
PUSH DE
POP IX

RST $08
DB $9D    ; F_READ

LD H,B    ; 値 = 読んだ数 (BC)。失敗 (Fc = 1、A = エラーの番号) でも BC はそこまでの数
LD L,C
POP IX;
RET


; @name FWRITE
; @requires next
; @resident shared
; @calls ZXNCALLS,ZXNWORK
; HL = file handle, DE = address, BC = size
; 値 (HL) は書いたバイトの数。失敗は Fc = 1 (GETREG() の後の ^CARRY)
PUSH IX
LD A,L
PUSH DE
POP IX

RST $08
DB $9E    ; F_WRITE

LD H,B    ; 値 = 書いた数 (BC)。失敗 (Fc = 1、A = エラーの番号) でも BC はそこまでの数
LD L,C
POP IX;
RET


; @name FREADPAGE
; @requires next
; @resident shared
; @calls FREAD
; @works FRP_BUF:512
; HL = file handle, DE = 物理ページ (8K)、BC = 最大の数 (0〜65535)
; ファイルから最大 BC バイトを、ページ DE の頭から順に置く (8K を越えた分は次のページへ)。
; ファイルの関数の間は MMU2 がページ 10 でなければならないので、512 バイトずつ置き場 FRP_BUF へ FREAD で
; 読み、割り込みを止めて MMU2 にページを写し、4000H〜へ写す。写した後に MMU2 (NextReg 52H を読んで控えた
; ページ) と割り込みの状態 (LD A,I の P/V) を戻す。ページの範囲は見ない (呼ぶ側の責任)。
; 値 (HL) はページに置いたバイトの数。ファイルの終わりで止まれば、そこまでの数 (Fc = 0)。
; 失敗は Fc = 1・A = エラーの番号 (FREAD と同じ) で、値はそれまでに置いた数 (失敗した回に読めた分は置かない)
LD (.fh),HL
LD A,E
LD (.page),A
LD (.rest),BC
LD HL,$4000
LD (.dst),HL
LD HL,0
LD (.done),HL
.loop
LD BC,(.rest)
LD A,B
OR C
JR Z,.end
LD A,B                      ; 512 か、残りが 512 より少なければ残り (NextZXOS は F_READ ごとに 512 バイトの
CP 2                        ; セクタを読むので、読む回数を減らす)
JR C,.chunk
LD BC,512
.chunk
PUSH BC                     ; この回に読む数
LD HL,(.fh)
LD DE,FRP_BUF
CALL FREAD                  ; HL = 読んだ数
POP BC
JR C,.end                   ; 失敗: Fc・A はそのまま、この回の分は置かない
LD A,H
OR L
JR Z,.end                   ; ファイルの終わり
PUSH BC
LD A,I                      ; P/V = IFF2
JP PE,.ion
LD A,I                      ; NMOS の Z80 は、LD A,I の間に割り込みを受けると P/V を 0 と読むので、もう一度読む
.ion
PUSH AF
DI
PUSH HL
LD BC,$243B
LD A,$52
OUT (C),A
INC B
IN A,(C)
LD (.mmu2),A                ; 今の MMU2 のページ
LD A,(.page)
DB $ED,$92,$52              ; NEXTREG $52,A
POP BC                      ; 読んだ数
PUSH BC
LD HL,FRP_BUF
LD DE,(.dst)
LDIR
LD A,(.mmu2)
DB $ED,$92,$52              ; NEXTREG $52,A
POP BC
POP AF
JP PO,.ioff
EI
.ioff
LD A,D                      ; 次に置く番地。ページの終わりなら次のページの頭
CP $60
JR C,.same
LD D,$40
LD HL,.page
INC (HL)
.same
LD (.dst),DE
LD HL,(.done)
ADD HL,BC
LD (.done),HL
POP DE                      ; この回に読む数
LD HL,(.rest)
SBC HL,BC                   ; (Fc = 0: ADD HL,BC は 64K を越えない)
LD (.rest),HL
EX DE,HL
SBC HL,BC
JR Z,.loop                  ; 短く返った (ファイルの終わり) なら終わる
.end
LD HL,(.done)
RET
.fh
DW 0
.page
DB 0
.mmu2
DB 0
.dst
DW 0
.done
DW 0
.rest
DW 0

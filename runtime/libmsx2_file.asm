; SLANG Runtime Library: msx2 のファイルの関数
;
; 走るときに DOS を見分けて (_DOSVER の B が 2 以上なら MSX-DOS2・Nextor)、
;   DOS2 ならハンドル (43H〜4AH。名前にフォルダを書ける)、
;   そうでなければ FCB (MSX-DOS1・似非DOS・LSX-Dodgers。今のドライブ・フォルダだけ)
; を使う。FOPEN などは、FDOS2 を見て *_H (ハンドル) か *_F (FCB) へ飛ぶだけ。
; FSEEK の起点 (whence) の決まりは両方で同じ: 0 = 頭から (offset は符号なし)、1 = 今から・2 = 終わりから (符号付き)。

; @name LSXFILE
; @resident shared
; @calls MULHLDE
; fnum (0〜7) の FCB の番地 (FCB の道)
LSXCALCFCB:
PUSH BC
PUSH DE
LD DE,37
CALL MULHLDE
LD DE,LSXFCBS
ADD HL,DE
POP DE
POP BC
RET

; fnum (0〜7) のハンドルの表の番地 (ハンドルの道)
M2CALCH:
PUSH DE
LD DE,M2HANDLES
ADD HL,DE
POP DE
RET

; HL >= 8 ? (CF=1 なら 8 より小さい)
LSXFCHECKNUM:
PUSH HL
PUSH DE
LD DE,8
OR A
SBC HL,DE
POP DE
POP HL
RET


; @name FOPEN
; @resident shared
; @calls FWORK,FOPEN_H,FOPEN_F
LD A,(FDOS2)
OR A
JP NZ,FOPEN_H
JP FOPEN_F


; @name FSEEK
; @resident shared
; @calls FWORK,FSEEK_H,FSEEK_F
LD A,(FDOS2)
OR A
JP NZ,FSEEK_H
JP FSEEK_F


; @name FGETC
; @resident shared
; @calls FWORK,FGETC_H,FGETC_F
LD A,(FDOS2)
OR A
JP NZ,FGETC_H
JP FGETC_F


; @name FPUTC
; @resident shared
; @calls FWORK,FPUTC_H,FPUTC_F
LD A,(FDOS2)
OR A
JP NZ,FPUTC_H
JP FPUTC_F


; @name FCLOSE
; @resident shared
; @calls FWORK,FCLOSE_H,FCLOSE_F
LD A,(FDOS2)
OR A
JP NZ,FCLOSE_H
JP FCLOSE_F


; @name FREAD
; @resident shared
; @calls FWORK,FREAD_H,FREAD_F
LD A,(FDOS2)
OR A
JP NZ,FREAD_H
JP FREAD_F


; @name FWRITE
; @resident shared
; @calls FWORK,FWRITE_H,FWRITE_F
LD A,(FDOS2)
OR A
JP NZ,FWRITE_H
JP FWRITE_F


; @name FOPEN_H
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum DE=fname addr BC=mode
LD (LSXFCB),HL
LD A,C
AND 3
LD C,A
LD (LSXFMODE),BC

CALL LSXFCHECKNUM
JP C,.fopen1
; return $FF
LD HL,255
RET

.fopen1
; LSXFCB=fnum+M2HANDLES
.fopen_sp1           ;SPCUT
LD A,(DE)
CP $20
JR NZ,.fopen_sp2
INC DE
JR .fopen_sp1
.fopen_sp2

; LSXPATH は 64 バイト。名前は 63 文字までにして、終わりの 0 を中に収める
LD B,63
LD HL,LSXPATH
.fopen_path1
LD A,(DE)
CP $20+1
JR C,.fopen_path2
INC DE
LD (HL),A
INC HL
DJNZ .fopen_path1
.fopen_path2
XOR A
LD (HL),A

LD HL,(LSXFCB)
CALL M2CALCH
LD (LSXFCB),HL

LD HL,(LSXFMODE)
; mode >= 3
LD DE,3
OR A
SBC HL,DE
JR C,.fopen2
LD BC,$2044  ; _CREATE
JR .fopen3
.fopen2
LD C,$43  ; _OPEN
.fopen3

LD DE,LSXPATH
XOR A
PUSH IY
CALL BDOS
POP IY
LD C,A
LD HL,(LSXFCB)
OR A
JR Z,.fopen4
; 開けなかったときの B はハンドルではないので、表は 0 (開いていない) にする
LD B,0
.fopen4
LD (HL),B
LD A,C
LD L,A
ADD A,0FFH
SBC A,A
LD H,A
LD A,L
RET


; @name FSEEK_H
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum DE=offset BC=mode(0=head, 1=current, 2=tail)
CALL LSXFCHECKNUM
JP C,.fseek1
; return $FF
LD HL,255
RET

.fseek1
; _SEEK は A に起点 (0 頭・1 今・2 終わり)、DE:HL に位置を取る。
; 頭からのときは offset を符号なし (0〜65535)、今・終わりからのときは符号付きにする。
; 動かした先が頭より前なら、元の位置に戻して $FFFF を返す (FCB の道と同じ。DOS2 は負の位置も受けてしまう)
LD A,C
; LSXFCB=fnum+M2HANDLES
CALL M2CALCH
LD B,(HL)
PUSH DE                     ; offset
PUSH AF                     ; 起点
; 今の位置を控える (今から 0)
LD A,1
LD DE,0
LD HL,0
LD C,$4A  ; _SEEK
PUSH BC
PUSH IY
CALL BDOS
POP IY
POP BC
LD (FSEEKTMP),HL
LD (FSEEKTMP+2),DE
POP AF
POP HL
LD DE,0
OR A
JR Z,.fseek2
BIT 7,H
JR Z,.fseek2
DEC DE
.fseek2
LD C,$4A  ; _SEEK
PUSH BC
PUSH IY
CALL BDOS
POP IY
POP BC
OR A
JR NZ,.fseekerr
BIT 7,D
JR Z,.fseekok
; 頭より前: 控えた位置に戻す
LD HL,(FSEEKTMP)
LD DE,(FSEEKTMP+2)
LD C,$4A  ; _SEEK (頭から)
PUSH IY
CALL BDOS
POP IY
LD HL,$FFFF
RET
.fseekok
LD H,A
LD L,A
RET
.fseekerr
LD L,A
LD H,$FF
RET


; @name FGETC_H
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum

CALL LSXFCHECKNUM
JP C,.fgetc1
; return $FF
LD HL,255
RET

.fgetc1
; LSXFCB=fnum+M2HANDLES
CALL M2CALCH
LD B,(HL)

LD  DE,.fgetbuf
LD  HL,1
LD  C,$48 ; _READ
PUSH IY
CALL  BDOS
POP IY
CP 0
JR NZ,.fgeterr

; ok
LD A,(.fgetbuf)
LD L,A
LD H,0
LD A,0
RET

.fgeterr
LD H,$FF
LD L,1    ; error code (tekito-)
LD A,L
SCF
RET

.fgetbuf
DS  1


; @name FPUTC_H
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum DE=chr

CALL LSXFCHECKNUM
JP C,.fputc1
; return $FF
LD HL,255
RET

.fputc1
; LSXFCB=fnum+M2HANDLES
CALL M2CALCH
LD B,(HL)

LD  A,E
LD  (.fputbuf),A
LD  DE,.fputbuf
LD  HL,1
LD  C,$49 ; _WRITE
PUSH IY
CALL  BDOS
POP IY
CP 0
JR NZ,.fputerr

; ok
LD A,(.fputbuf)
LD L,A
LD H,0
LD A,0
RET

.fputerr
LD H,$FF
LD L,1    ; error code (tekito-)
LD A,L
SCF
RET

.fputbuf
DS  1


; @name FCLOSE_H
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum
CALL LSXFCHECKNUM
JP C,.fclose1
; return $FF
LD HL,255
RET

.fclose1
CALL M2CALCH
; 表が 0 なら開いていない (ハンドル 0 は標準入力なので、閉じずに戻る)
LD A,(HL)
OR A
JR Z,.fclose2
LD B,A
PUSH HL
LD C,$45  ; _CLOSE
PUSH IY
CALL BDOS
POP IY
POP HL
; 閉じられたときだけ表を 0 に (閉じられなければ、もう一度 FCLOSE できる)
OR A
JR NZ,.fclose2
LD (HL),0
.fclose2
LD L,A
LD H,0
RET


; @name FREAD_H
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum DE=address BC=size

CALL LSXFCHECKNUM
JP C,.fread1
; return $FF
LD HL,255
RET

.fread1
; LSXFCB=fnum+M2HANDLES
CALL M2CALCH
PUSH BC
LD B,(HL)
POP HL
LD C,$48 ; _READ
PUSH IY
CALL BDOS
POP IY
ADD A,$FF
SBC A,A
RET NC
LD L,A
LD H,A  ;HL=$FFFF CF=1
RET


; @name FWRITE_H
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum DE=address BC=size

CALL LSXFCHECKNUM
JP C,.fread1
; return $FF
LD HL,255
RET

.fread1
; LSXFCB=fnum+M2HANDLES
CALL M2CALCH
PUSH BC
LD B,(HL)
POP HL
LD C,$49  ; _WRITE
PUSH IY
CALL BDOS
POP IY

LD L,A
LD H,0

RET


; @name FOPEN_F
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum DE=fname addr BC=mode
LD (LSXFCB),HL
LD A,C
AND 3
LD C,A
LD (LSXFMODE),BC

CALL LSXFCHECKNUM
JP C,.fopen0
; return $FF
LD HL,255
RET

.fopen0
; FCB ではフォルダを書けない ('\' を含む名前は開かない)
PUSH DE
.fopen_bs
LD A,(DE)
INC DE
OR A
JR Z,.fopen_bs_ok
CP $5C
JR NZ,.fopen_bs
POP DE
LD HL,255
RET
.fopen_bs_ok
POP DE
.fopen1
; LSXFCB=fnum*37+LSXFCBS
LD HL,(LSXFCB)
CALL LSXCALCFCB
LD (LSXFCB),HL

; LD C,$29  ; _PPATH
; CALL BDOS
CALL PPATH

; FCB+12(セクタインデックス)、+14〜15(開くディレクトリ)と+32(カレントレコード)をクリア
; _FOPENはFCB+12をセクタインデックス、+14〜15をディレクトリのクラスタ番号+1 (0 = カレント
; ディレクトリ) として使用するため、0にしておく必要がある (LSX-Dodgers の LDFCB.TXT)。
; FREAD/FWRITE は +14〜15 をレコードサイズ 1 にするので、そのままでは同じ fnum で開き直すと
; ルートディレクトリを探す
PUSH HL
LD HL,(LSXFCB)
LD BC,12
ADD HL,BC
LD (HL),0
INC HL
INC HL
LD (HL),0
INC HL
LD (HL),0
LD HL,(LSXFCB)
LD BC,32
ADD HL,BC
LD (HL),0
POP HL

LD HL,(LSXFMODE)
; mode >= 3
LD DE,3
OR A
SBC HL,DE
JR C,.fopen2
LD C,$16  ; _FMAKE
JR .fopen3
.fopen2
LD C,$0F  ; _FOPEN
.fopen3
LD DE,(LSXFCB)
PUSH IY
CALL BDOS
POP IY
; 開けなかったら、名前の 1 字目を 0 にして「開いていない」にする (後の FCLOSE が何も閉じない)
OR A
JR Z,.fopen4
LD HL,(LSXFCB)
INC HL
LD (HL),0
.fopen4

; SET RANDOM RECORD to 0(4bytes)
LD HL,(LSXFCB)
LD DE,33
ADD HL,DE
LD (HL),0
INC HL
LD (HL),0
INC HL
LD (HL),0
INC HL
LD (HL),0

LD L,A
LD H,0
RET

PPATH:
CALL	MGETDV	;文字列からデバイス名を取り出します
SUB	'A'-1
LD	(HL),A
INC	HL

CALL	CLRWFG
LD	B,8	;プライマリ名
FNML11:
CALL	GTFLTR
LD	(HL),A
INC	HL
DJNZ	FNML11
CALL	SKPPRD
CALL	CLRWFG
LD	B,3	;拡張子
FNML12:
CALL	GTFLTR
LD	(HL),A
INC	HL
DJNZ	FNML12
CALL	SKPPRD

XOR	A	;ＣＹ←０
RET

MGETDV:
CALL	SPSKIP	;文字列の空白を読み飛ばします
LD	A,(DE)
OR	A
JR	Z,MGTDV1	;文字列の終わりに達していました
INC	DE
LD	A,(DE)
DEC	DE
CP	':'
JR	NZ,MGTDV1	;デバイスが指定されていません

;	デバイスが指定されています
LD	A,(DE)
CALL	TOUPR
INC	DE
INC	DE
OR	A	;ＣＹ←０
RET

;	デバイスが指定されていません
MGTDV1:
; カレントドライブ(0)
LD  A,'A'-1
SCF		;ＣＹ←１
RET

SPSLP:	INC	DE

SPSKIP:
LD	A,(DE)
CP	' '
JR	Z,SPSLP
CP	09H	;ＴＡＢ
JR	Z,SPSLP

RET

TOUPR:
CP	'a'
RET	C
CP	'z'+1
RET	NC
SUB	20H
RET

CLRWFG:
XOR	A
LD	(WASFLG),A
RET

WASFLG:	DS	1	;＝FFHで「*」フェイズ中
GFLLP:	INC	DE

GTFLTR:
;	「*」フェイズかチェックします
LD	A,(WASFLG)
OR	A
JR	NZ,GFLWLD

LD	A,(DE)	;Ａｃｃ←１文字

;	区切りに達したか調べます
OR	A	;ＮＵＬ
JR	Z,GFLESC
CP	0DH	;ＲＥＴ
JR	Z,GFLESC
CP	':'
JR	Z,GFLESC
CP	'.'
JR	Z,GFLESC

;	コントロール･コードとスペースをスキップします
LD	A,(DE)
CP	7FH	;ＤＥＬ
JR	Z,GFLLP
CP	21H	;00H～20H
JR	C,GFLLP

;	「*」かチェックします
CP	'*'
JR	Z,GFLAST

;	通常終了
INC	DE	;ＤＥのカウント･アップ
JP	TOUPR

;	「*」を発見しました
GFLAST:	LD	A,0FFH
LD	(WASFLG),A
INC	DE

;	「*」フェイズ
GFLWLD:	LD	A,'?'
RET

;	ピリオドかファイル名の最後に達しました
GFLESC:	LD	A,' '
RET
SKPLP:	INC	DE

SKPPRD:
LD	A,(DE)	;Ａｃｃ←１文字

;	区切りに達したか調べます
OR	A	;ＮＵＬ
RET	Z
CP	0DH	;ＲＥＴ
RET	Z
CP	':'
RET	Z

;	ピリオドに達したか調べます
CP	'.'
JR	NZ,SKPLP

;	ピリオドをスキップ
INC	DE
RET


; @name FSEEK_F
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum DE=offset BC=whence (0=頭から: offset は符号なし、1=今から・2=終わりから: 符号付き)
; 位置は FCB のランダムレコード (+33〜+36。FGETC・FREAD などがレコードの大きさを 1 にする) に置く。
; 動かした先が負になるとき・whence が 3 以上のときは、位置を変えずに $FFFF を返す。動かせたら 0
CALL LSXFCHECKNUM
JP C,.fseek1
; return $FF
LD HL,255
RET

.fseek1
CALL LSXCALCFCB
LD (LSXFCB),HL
LD A,C
LD BC,33
OR A
JR Z,.head
DEC A
JR Z,.signed
DEC A
JR NZ,.bad
LD BC,16                    ; 終わりから: ファイルの大きさ (+16〜+19) が元
.signed
ADD HL,BC                   ; HL = 元の 4 バイト
LD A,D
ADD A,A
SBC A,A
LD B,A                      ; B = offset の上の 2 バイト (0 か FFH)
JR .add
.head
LD HL,FSEEKZERO             ; 頭から: 元は 0、offset は符号なし
LD B,0
.add
LD A,(HL)
ADD A,E
LD (FSEEKTMP),A
INC HL
LD A,(HL)
ADC A,D
LD (FSEEKTMP+1),A
INC HL
LD A,(HL)
ADC A,B
LD (FSEEKTMP+2),A
INC HL
LD A,(HL)
ADC A,B
LD (FSEEKTMP+3),A
BIT 7,A
JR NZ,.bad                  ; 頭より前
LD HL,(LSXFCB)
LD BC,33
ADD HL,BC
EX DE,HL
LD HL,FSEEKTMP
LD BC,4
LDIR
LD HL,0
RET
.bad
LD HL,$FFFF
RET
FSEEKZERO:
DB 0,0,0,0


; @name FGETC_F
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum

CALL LSXFCHECKNUM
JP C,.fgetc1
; return $FF
LD HL,255
RET

.fgetc1
; LSXFCB=fnum*37+LSXFCBS
CALL LSXCALCFCB
LD (LSXFCB),HL

; SET DTA
PUSH HL
LD  DE,.fgetbuf
LD  C,$1A ; _SETDTA
CALL  BDOS
POP HL

; FCB head to DE
LD E,L
LD D,H

; SET RECORD SIZE(FCB+14)
LD BC,14
ADD HL,BC
LD (HL),1
INC HL
LD (HL),0

LD HL,1     ; read record size

LD C,$27    ; _RDBLK
PUSH IY
CALL BDOS
POP IY
CP 0
JR NZ,.fgeterr

; ok
LD A,(.fgetbuf)
LD L,A
LD H,0
LD A,0
RET

.fgeterr
LD H,$FF
LD L,1    ; error code (tekito-)
LD A,L
SCF
RET

.fgetbuf
DS  1


; @name FPUTC_F
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum DE=chr

CALL LSXFCHECKNUM
JP C,.fgetc1
; return $FF
LD HL,255
RET

.fgetc1
; LSXFCB=fnum*37+LSXFCBS
CALL LSXCALCFCB
LD (LSXFCB),HL


; SET DTA
PUSH HL

LD HL,.fputbuf
LD (HL),E

LD  DE,.fputbuf
LD  C,$1A ; _SETDTA
CALL  BDOS
POP HL

; FCB head to DE
LD E,L
LD D,H

; SET RECORD SIZE(FCB+14)
LD BC,14
ADD HL,BC
LD (HL),1
INC HL
LD (HL),0

LD HL,1     ; write record size

LD C,$26    ; _WRBLK
PUSH IY
CALL BDOS
POP IY
CP 0
JR NZ,.fputerr

; ok
LD A,(.fputbuf)
LD L,A
LD H,0
LD A,0
RET

.fputerr
LD H,$FF
LD L,1    ; error code (tekito-)
LD A,L
SCF
RET

.fputbuf
DS  1


; @name FREAD_F
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE,FREADWRITE
; HL=fnum DE=address BC=size

CALL LSXFCHECKNUM
JP C,.fread1
; return $FF
LD HL,255
RET

.fread1
; LSXFCB=fnum*37+LSXFCBS
CALL LSXCALCFCB
LD (LSXFCB),HL

CALL FREADWRITE

LD C,$27
PUSH IY
CALL BDOS
POP IY
ADD A,1
SBC A,A
RET NC
LD L,A
LD H,A  ;HL=$FFFF CF=1
RET


; @name FWRITE_F
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE,FREADWRITE
; HL=fnum DE=address BC=size

CALL LSXFCHECKNUM
JP C,.fread1
; return $FF
LD HL,255
RET

.fread1
; LSXFCB=fnum*37+LSXFCBS
CALL LSXCALCFCB
LD (LSXFCB),HL

CALL FREADWRITE

LD C,$26
PUSH IY
CALL BDOS
POP IY

LD L,A
LD H,0

RET


; @name FCLOSE_F
; @resident shared
; @calls LSXCALLS,FWORK,LSXFILE
; HL=fnum
CALL LSXFCHECKNUM
JP C,.fclose1
; return $FF
LD HL,255
RET

.fclose1
CALL LSXCALCFCB
; 名前の 1 字目が 0 なら開いていない (BDOS を呼ばずに 0 を返す。ハンドルの道と同じ)
INC HL
LD A,(HL)
DEC HL
OR A
JR Z,.fclose2
EX DE,HL
PUSH DE
LD C,$10  ; _FCLOSE
PUSH IY
CALL BDOS
POP IY
POP HL
; 閉じられたときだけ「開いていない」の印にする (閉じられなければ、もう一度 FCLOSE できる)
OR A
JR NZ,.fclose2
INC HL
LD (HL),0                   ; 閉じた印
.fclose2
LD L,A
LD H,0
RET


; @name FREADWRITE
; @resident shared
; SET DTA (DE)
PUSH BC
LD  C,$1A ; _SETDTA
PUSH IY
CALL  BDOS
POP IY

; SET RECORD SIZE(FCB+14)
LD HL,(LSXFCB)
LD BC,14
ADD HL,BC
LD (HL),1
INC HL
LD (HL),0

POP BC

LD HL,(LSXFCB)  ; DE->FCB
EX DE,HL

LD L,C          ; HL->read record size
LD H,B

RET


; @name FWORK
; @resident shared
; @calls LSXCALLS
; @works LSXFCBS:296,LSXFCB:2,LSXFMODE:2,LSXPATH:64,M2HANDLES:8,FSEEKTMP:4,FDOS2:1
; FCB の表 (8 × 37)・ハンドルの表 (0 = 開いていない)・名前の写し。WORK に置くので、始まりで 0 になる。
; FDOS2 は始まりに _DOSVER で決める (1 = MSX-DOS2・Nextor)
; @init_code
LD B,0
LD C,$6F
CALL BDOS
LD A,B
CP 2
SBC A,A
INC A
LD (FDOS2),A
RET
; @end_init


; @name FDELETE
; @resident shared
; @param_count 1
; @calls LSXCALLS,FWORKX,LSXXNAME
; HL=name。消せたら 0、無い・消せないときは 255。
; 名前に * か ? があれば、何も消さずに 255 を返す (まとめて消さない)
PUSH HL
CALL LSXXCLR
POP DE
LD HL,LSXTFCB
CALL LSXXNAME
JP C,LSXXERR
CALL LSXXFLUSH
LD DE,LSXTFCB
LD C,$13  ; _FDEL
CALL LSXXBDOS
; LSX は、クラスタの無いファイルを消すとき、ディレクトリの緩衝を書き換えたところで戻る。
; ここでディスクに書き出す。消せなかったときも、書き出せなかったときも 255
PUSH AF
CALL LSXXFLUSH
POP BC
OR B
ADD A,$FF
SBC A,A
LD L,A
LD H,0
RET


; @name FRENAME
; @resident shared
; @param_count 2
; @calls LSXCALLS,FWORKX,LSXXNAME
; HL=old DE=new。変えられたら 0、できないときは 255。
; どちらかの名前に * か ? があるとき、new のドライブが old と違うときも 255
PUSH DE
PUSH HL
CALL LSXXCLR
POP DE
LD HL,LSXTFCB
CALL LSXXNAME
POP DE
JP C,LSXXERR
LD HL,LSXTFCB+16  ; 新しい名前は FCB+10H (ドライブ) と +11H (名前)
CALL LSXXNAME
JP C,LSXXERR
; 名前を変えるのは old のドライブの上。old のドライブを決め (省いたら今のドライブ)、
; new にドライブを書いたらそれと同じでなければならない。new のドライブも old と同じにしておく
; (省いたまま 0 にすると、LSX は new を今のドライブの名前として調べることがある)
LD A,(LSXTFCB)
OR A
JR NZ,.od
LD C,$19  ; _CURDRV (A:=0)
CALL LSXXBDOS
INC A
LD (LSXTFCB),A
.od
LD B,A
LD A,(LSXTFCB+16)
OR A
JR Z,.setnew
CP B
JP NZ,LSXXERR
.setnew
LD A,B
LD (LSXTFCB+16),A
CALL LSXXFLUSH
; new の名前がもうあるかを調べるときに、隠し・システムのファイルとフォルダも見る
; (LSX のファイルの作成と同じ $FF。名前の変更は項目の属性を書き換えない)
LD A,$FF
LD (LSXTFCB+16+13),A
LD DE,LSXTFCB
LD C,$17  ; _FREN
CALL LSXXBDOS
; LSX の名前の変更は、ディレクトリの緩衝を書き換えたところで戻る。ここでディスクに書き出す。
; 変えられなかったときも、書き出せなかったときも 255
PUSH AF
CALL LSXXFLUSH
POP BC
OR B
ADD A,$FF
SBC A,A
LD L,A
LD H,0
RET


; @name FFIRST
; @resident shared
; @param_count 1
; @calls LSXCALLS,FWORKX
; HL=buf (32 バイト)。今のドライブの今のフォルダの最初の項目を buf に写して 0、無ければ $FFFF
PUSH HL
CALL LSXXCLR
LD HL,LSXTFCB+1
LD B,11
LD A,'?'
.wild
LD (HL),A
INC HL
DJNZ .wild
; FCB+13 は検索で含める属性。隠し・システムのファイルとフォルダも出す (ボリュームラベルは出さない)
LD A,$16
LD (LSXTFCB+13),A
LD C,$11  ; _SFIRST
JP LSXXFIND


; @name FNEXT
; @resident shared
; @param_count 1
; @calls LSXCALLS,FWORKX
; HL=buf (32 バイト)。FFIRST の続きの項目を buf に写して 0、もう無ければ $FFFF
PUSH HL
LD C,$12  ; _SNEXT
JP LSXXFIND


; @name LSXXNAME
; @resident shared
; @calls FWORKX
; HL=書く先 (FCB+0 か FCB+10H)、DE=名前 (0 で終わる)。ドライブと 8+3 の名前にする。
; 名前は「ドライブ (A:〜H:、省ける) + 1〜8 文字 + (. + 0〜3 文字)」。
; LSX が名前に使えない文字とする + , / : ; = \ も断る。
; 半角の英小文字は大文字にする (FOPEN と同じ)。使える $80 以上の文字は半角のカナ ($A1〜$DF) だけで、
; 全角の文字は断る (FOPEN は全角の 2 バイト目も大文字にするので、同じ名前が FOPEN と別のファイルを指すため)。
; そうでない (ワイルドカード・空白や制御文字・長すぎる・区切りが多い・空・LSX が別の文字として
; 扱うバイト) ときは Cy=1 (その FCB は使わない)。
; 8.3 に入らない分を黙って捨てたり、LSX と違う読み方をしたりして、別のファイルを消したり変えたりしないため
XOR A
LD (HL),A
INC DE
LD A,(DE)
DEC DE
CP ':'
JR NZ,.nodrv
LD A,(DE)
OR $20
SUB 'a'
CP 8
CCF
RET C
INC A
LD (HL),A
INC DE
INC DE
.nodrv
INC HL
PUSH HL
LD B,11
LD A,' '
.fill
LD (HL),A
INC HL
DJNZ .fill
POP HL
PUSH HL
LD C,8
CALL .part
POP HL
RET C
LD A,B
OR A
SCF
RET Z
LD A,(DE)
CP '.'
JR NZ,.tail
INC DE
LD BC,8
ADD HL,BC
LD C,3
CALL .part
RET C
LD A,(DE)
.tail
OR A
RET Z
SCF
RET

; HL=書く先、C=いちばん長いバイト数、DE=名前。0・'.' で止まる。B=写したバイト数。
; 使えない文字か、C より長いときは Cy=1
.part
LD B,0
.p1
LD A,(DE)
OR A
RET Z
CP '.'
RET Z
CP $21
RET C
CP $7F
JR Z,.pbad
CP '*'
JR Z,.pbad
CP '?'
JR Z,.pbad
CP ':'
JR Z,.pbad
CP '/'
JR Z,.pbad
CP $5C
JR Z,.pbad
CP '+'
JR Z,.pbad
CP ','
JR Z,.pbad
CP ';'
JR Z,.pbad
CP '='
JR Z,.pbad
CP $80
JR C,.one
CP $A1
JR C,.pbad
CP $E0
JR NC,.pbad
.one
INC B
LD A,C
CP B
RET C
LD A,(DE)
CP 'a'
JR C,.st
CP 'z'+1
JR NC,.st
SUB $20
.st
LD (HL),A
INC HL
INC DE
JR .p1
.pbad
SCF
RET


; @name FWORKX
; @resident shared
; @calls LSXCALLS
; @works LSXTFCB:37,LSXDTA:33
; FDELETE・FRENAME・FFIRST・FNEXT の作業の FCB と DTA、共通の下回り

; 作業の FCB を 0 で埋める
LSXXCLR:
LD HL,LSXTFCB
LD B,37
XOR A
.clr
LD (HL),A
INC HL
DJNZ .clr
RET

LSXXERR:
LD HL,255
RET

LSXXBDOS:
PUSH IY
CALL BDOS
POP IY
RET

; ディスクの緩衝を書き出す (BDOS 5FH)。LSX は最後に検索で見つけた項目の写しを持っていて、
; 同じ名前を消す・変えるときにディスクの項目でなくその写しを書き換えてしまう (FAT だけが空く)。
; 5FH はその写しを捨てるので、消す・変える前に呼ぶ。LSX-Dodgers 1.65 は D=0 では FAT の写しを残すので、
; D=$FF で呼んで、データと FAT の写しも捨てる。
; 書き出せなければ A が 0 でない (LSX-Dodgers 1.65 からは $FF、MSX-DOS2 はエラーコード)。
; LSX-Dodgers 1.64 までは、LSX のディスクエラーの処理になって戻らない。MSX-DOS1 など、5FH を持たない DOS は A=0 を返す。
; FDELETE・FRENAME は、13H・17H の A と後の 5FH の A のどちらかが 0 でなければ 255 を返す
LSXXFLUSH:
LD B,$FF
LD D,$FF
LD C,$5F  ; _FLUSH
JP LSXXBDOS

; C=11H か 12H、スタックの上に buf (呼んだ側から JP で来る)。
; 見つかれば項目 32 バイトを buf に写して HL=0、無ければ HL=$FFFF。
; どちらでも、戻る前に DTA を既定の 0080H に戻す (今の DTA を読む呼び出しが無いので、元の値には戻せない)
LSXXFIND:
PUSH BC
LD DE,LSXDTA
LD C,$1A  ; _SETDTA
CALL LSXXBDOS
POP BC
LD DE,LSXTFCB
CALL LSXXBDOS
PUSH AF
LD DE,$0080
LD C,$1A  ; _SETDTA
CALL LSXXBDOS
POP AF
POP DE
OR A
JR NZ,.none
LD HL,LSXDTA+1
LD BC,32
LDIR
LD HL,0
RET
.none
LD HL,$FFFF
RET


; @name VDP_BLOAD
; @resident shared
; @param_count 3
; @calls FWORK,FOPEN,FREAD,FCLOSE,VDPBASE
; @works VDPBLF:2,VDPBLNAME:2,VDPBLHDR:8,VDPBLBUF:128,VDPBLCUR:2,VDPBLEND:2,VDPBLPEND:2,VDPBLBASE:2,VDPBLHI:1,VDPBLN:2,VDPBLGOT:2,VDPBLRET:2,VDPBLW:1,VDPBLIFF:1
; VDP_BLOAD(f, name, p): BASIC の BSAVE "name",始め,終わり,S で作ったファイルを、ファイルの番号 f で開いて、
; SCREEN 5・8 のページ p の「始め〜終わり」の番地へ読み、閉じる。ページの終わり (SCREEN 5 は 7FFFH、8 は FFFFH)
; より先のバイトは読み捨てる。戻り値: 0 = 読めた、1 = 開けない、2 = BSAVE の形でない、3 = 途中で読めない
; (そこまでは書いてある)、4 = 描けない (MSX1・SCREEN 5・8 でない・p が範囲の外。ファイルは開かない)、
; 5 = 閉じられなかった (読めたかどうかを問わず、FCLOSE が 0 でない。f は開いたままなので、FCLOSE(f) で閉じ直す)。
; 長さ (終わり − 始め + 1) は 65536 になりうるので持たず、「終わり − 今の番地」で数え、終わりの番地を書いたら止める。
; VRAM の番地は 16KB の境ごとに決め直す (R#14 へ繰り上がるかに頼らない)。ファイルを読む間は、DOS (M2BDOS) が
; 割り込みを許す。VRAM に書く間 (128 バイトまで) だけ割り込みを止める。戻るときは、呼んだときの割り込みの許しに戻す
LD (VDPBLF),HL
LD (VDPBLNAME),DE
LD A,I                  ; 呼んだときの割り込みの許し (P/V)。NMOS の Z80 の癖のため 2 回読む
JP PE,.on
LD A,I
JP PE,.on
XOR A
JR .iff
.on
LD A,1
.iff
LD (VDPBLIFF),A
CALL VDPREADY
JP C,.r4
LD A,B
OR A
JP NZ,.r4
LD A,(VDPYMAX+1)        ; ページの数 − 1
CP C
JP C,.r4
LD A,($FCAF)
CP 8
JR Z,.s8
LD A,C                  ; SCREEN 5: ページ p は p × 8000H から。A16 = p / 2、下の 16 ビットの頭 = (p AND 1) × 8000H
SRL A
LD (VDPBLHI),A
LD A,C
AND 1
RRCA
LD H,A
LD L,0
LD (VDPBLBASE),HL
LD HL,$7FFF
JR .pg
.s8
LD A,C                  ; SCREEN 8: ページ p は p × 10000H から
LD (VDPBLHI),A
LD HL,0
LD (VDPBLBASE),HL
LD HL,$FFFF
.pg
LD (VDPBLPEND),HL
LD HL,(VDPBLF)
LD DE,(VDPBLNAME)
LD BC,1
CALL FOPEN
LD A,H
OR L
JP NZ,.r1
LD HL,(VDPBLF)          ; 頭の 7 バイト: FEH・始め・終わり・実行の番地
LD DE,VDPBLHDR
LD BC,7
CALL FREAD
LD DE,7
OR A
SBC HL,DE
JP NZ,.r2
LD A,(VDPBLHDR)
CP $FE
JP NZ,.r2
LD HL,(VDPBLHDR+3)
LD (VDPBLEND),HL
LD DE,(VDPBLHDR+1)
LD (VDPBLCUR),DE
OR A
SBC HL,DE
JP C,.r2                ; 終わり < 始め
.loop
LD HL,(VDPBLEND)        ; 終わり − 今 (= 残り − 1)
LD DE,(VDPBLCUR)
OR A
SBC HL,DE
LD A,H
OR A
JR NZ,.full
LD A,L
CP 127
JR NC,.full
INC HL                  ; 残りが 128 より少ない
JR .n
.full
LD HL,128
.n
LD (VDPBLN),HL
LD B,H
LD C,L
LD HL,(VDPBLF)
LD DE,VDPBLBUF
CALL FREAD
LD A,H                  ; FFFFH = 読めない
AND L
INC A
JP Z,.r3
LD A,H
OR L
JP Z,.r3                ; ファイルが短い
LD (VDPBLGOT),HL
CALL .put
LD HL,(VDPBLGOT)
LD DE,(VDPBLN)
OR A
SBC HL,DE
JP NZ,.r3               ; 読めたのが足りない
LD HL,(VDPBLEND)        ; 終わり − 今 = 読んだ数 − 1 なら、終わりまで書いた
LD DE,(VDPBLCUR)
OR A
SBC HL,DE
LD DE,(VDPBLN)
DEC DE
OR A
SBC HL,DE
JP Z,.r0
LD HL,(VDPBLCUR)
LD DE,(VDPBLN)
ADD HL,DE
LD (VDPBLCUR),HL
JR .loop
.r0
LD HL,0
JR .close
.r2
LD HL,2
JR .close
.r3
LD HL,3
.close
LD (VDPBLRET),HL
LD HL,(VDPBLF)
CALL FCLOSE
LD A,H                  ; 閉じられなければ 5 (f は開いたまま)
OR L
LD HL,5
JR NZ,.ret
LD HL,(VDPBLRET)
JR .ret
.r1
LD HL,1
JR .ret
.r4
LD HL,4
.ret                    ; 呼んだときに割り込みが止まっていたなら、止めて戻る (DOS が許したままにしない)
LD A,(VDPBLIFF)
OR A
RET NZ
DI
RET
; 読んだ VDPBLGOT バイトのうち、ページの終わりまでの分を、今の番地から VRAM に書く
.put
LD HL,(VDPBLPEND)
LD DE,(VDPBLCUR)
OR A
SBC HL,DE               ; ページの終わり − 今
RET C                   ; 今がページの外
LD BC,(VDPBLGOT)
DEC BC
PUSH HL
OR A
SBC HL,BC
POP HL
JR C,.part              ; ページの終わりが、読んだ分の途中
LD A,(VDPBLGOT)
JR .w
.part
LD A,L
INC A
.w
LD (VDPBLW),A           ; 書く数 (1〜128)
CALL VDPENTER
CALL VDPWAITCE
LD HL,(VDPBLBASE)
LD DE,(VDPBLCUR)
ADD HL,DE
EX DE,HL                ; DE = VRAM の番地の下 16 ビット (ページの中なので繰り上がらない)
LD HL,VDPBLBUF
LD A,(VDPBLW)
LD B,A
CALL .addr
.byte
LD A,(HL)
OUT ($98),A
INC HL
INC DE
LD A,D                  ; 16KB の境を越えたら、番地を決め直す
AND $3F
OR E
CALL Z,.addr
DJNZ .byte
JP VDPLEAVE
; 書く番地を DE (下 16 ビット) と VDPBLHI (A16) に決める (DI の中)。A・C が変わる
.addr
LD A,D
RLCA
RLCA
AND 3
LD C,A
LD A,(VDPBLHI)
ADD A,A
ADD A,A
OR C
OUT ($99),A
LD A,$8E                ; R#14 = A16〜A14
OUT ($99),A
LD A,E
OUT ($99),A
LD A,D
AND $3F
OR $40                  ; 書く
OUT ($99),A
RET

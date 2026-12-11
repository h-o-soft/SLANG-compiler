; SLANG Runtime Library — MSX2 の VDP (V9938・V9958)
;
; SCREEN 5 (256×212・16 色) と SCREEN 8 (256×212・256 色) に、VDP コマンドで描く。パレット・表示ページ・スクロール。
; BIOS を通さず VDP のポート (98H〜9BH) に直に書くので、スロットは替わらない (どこにあるデータも読める)。
;
; - MSX1 (メインの ROM の 002DH が 0) では、どの関数も何もしない (VDP_POINT は 0)。
; - 描く関数は SCREEN 5・8 のときだけ描く (SCRMOD (FCAFH) を見る)。パレット・スクロールはどのモードでも効く。
; - 座標: x は 0〜255。y は「ページ × 256 + 行」(SCREEN 5 は 0〜1023、8 は 0〜511)。符号付き 16 ビットとして読み、
;   範囲の外は切り詰めて描く (全部が外なら何もしない)。
; - 割り込み: BIOS の割り込みの処理は 99H を読んで S#0 を得る。99H への 2 バイトの書き込みと、R#15 ≠ 0 の間は
;   割り込みを止める。関数は入るときの割り込みの許しを覚え、入るときに許されていたときだけ EI する
;   (DI のまま呼ばれたら DI のまま戻る)。コマンドの終わりを待つ間は、1 回読むごとに割り込みを通す。
; - コマンドは出したら待たずに戻る (次のコマンドの前と VDP_WAIT・VDP_POINT で待つ)。

; @name VDPWORK
; @resident shared
; @calls VDPEXITHOOK,VDPRESTORE
; @works VDPVER:1,VDPLOP:1,VDPIFF:1,VDPCMDB:15,VDPYMAX:2,VDPARG:8
; VDPVER: 0 = まだ読んでいない。読んだら 80H + メインの ROM の 002DH (0 = MSX1・1 = MSX2・2 = MSX2+・3 = turbo R)。
; VDPLOP: 論理演算 (VDP_LOGOP)。
; VDPIFF: 関数に入るときの割り込みの許し (1 = 許されていた)。VDPCMDB: R#32〜R#46 に書く 15 バイト
; (SX・SY・DX・DY・NX・NY・CLR・ARG・CMD)。VDPYMAX: 今の画面のモードの y の上の端。VDPARG: X1・X2・Y1・Y2。
; 始まりの処理は、本体の ASM に入ったときだけ走る (#MODULE の中だけで使うと走らない)。版を読み、終わるときの
; 戻しをつなぐ。#MODULE の中だけで使うときは、版は VDPGETVER が初めに使うときに読み、戻しはつながない
; (つなぐと、別のモジュールに入れ替わった後に、そこへ飛ぶことがある)
; @init_code
LD A,($FCC1)            ; EXPTBL (メインの ROM のスロット)
LD HL,$002D
CALL $000C              ; RDSLT (割り込みを止めて戻る)
EI
OR $80
LD (VDPVER),A
XOR A
LD (VDPLOP),A
LD HL,VDPRESTORE
JP VDPEXITHOOK
; @end_init


; @name VDPBASE
; @resident shared
; @calls VDPWORK
; 中の下回り。VDPGETVER (版)・VDPENTER (割り込みの許しを覚えて DI)・VDPLEAVE (覚えた許しに戻して RET)・VDPREADY (描けるか)・
; VDPWAITCE (コマンドの終わりを待つ)・VDPCMD (前のコマンドの終わりを待って VDPCMDB を R#32〜R#46 に書く)・
; VDPSTAT (状態レジスタを読む)・VDPCLIP (1 つの軸を切り詰める)・VDPCOLOR (色をモードに合わせる)

; A = 版 (0 = MSX1・1 = MSX2・2 = MSX2+・3 = turbo R)、Z = MSX1。まだ読んでいなければ、メインの ROM の 002DH を
; RDSLT で読んで VDPVER に覚える (割り込みの許しは元に戻す)。HL・DE・BC は変えない
VDPGETVER:
LD A,(VDPVER)
OR A
JR Z,.read
AND $7F
RET
.read
PUSH HL
PUSH DE
PUSH BC
LD A,I
JP PE,.on
LD A,I
.on
PUSH AF                 ; P/V = 割り込みの許し
LD A,($FCC1)            ; EXPTBL
LD HL,$002D
CALL $000C              ; RDSLT (割り込みを止めて戻る)
OR $80
LD (VDPVER),A
POP AF
JP PO,.di
EI
.di
POP BC
POP DE
POP HL
JR VDPGETVER

; 割り込みの許し (IFF) を VDPIFF に覚えて DI。A・F が変わる。NMOS の Z80 は LD A,I の最中に割り込みを受けると
; P/V が 0 に読めるので、2 回読んでどちらかが 1 なら許されていたとする
VDPENTER:
LD A,I
JP PE,.on
LD A,I
JP PE,.on
XOR A
JR .set
.on
LD A,1
.set
DI
LD (VDPIFF),A
RET

; 覚えた許しに戻して戻る (HL・DE・BC は変えない)
VDPLEAVE:
LD A,(VDPIFF)
OR A
RET Z
EI
RET

; 描けるか。キャリー = 描けない (MSX1・SCREEN 5・8 でない)。描けるとき A = 画面のモード (5・8)、VDPYMAX を決める。
; HL・DE・BC は変えない
VDPREADY:
CALL VDPGETVER
JR Z,.no
LD A,($FCAF)            ; SCRMOD
CP 5
JR Z,.s5
CP 8
JR Z,.s8
.no
SCF
RET
.s5
PUSH HL
LD HL,1023
JR .set
.s8
PUSH HL
LD HL,511
.set
LD (VDPYMAX),HL
POP HL
OR A
RET

; 状態レジスタ S#A を読んで A に返す (DI の中で呼ぶ。R#15 は 0 に戻す)。B が変わる
VDPSTAT:
OUT ($99),A
LD A,$8F
OUT ($99),A
IN A,($99)
LD B,A
XOR A
OUT ($99),A
LD A,$8F
OUT ($99),A
LD A,B
RET

; 動いているコマンドの終わり (S#2 の CE が 0) を待つ。DI の中で呼ぶ。1 回読むごとに、入るときに許されていれば
; 割り込みを通す (EI の次の命令の後で受ける)。A・B が変わる
VDPWAITCE:
LD A,2
CALL VDPSTAT
RRCA
RET NC
LD A,(VDPIFF)
OR A
JR Z,VDPWAITCE
EI
NOP
DI
JR VDPWAITCE

; 前のコマンドの終わりを待って、VDPCMDB の 15 バイトを R#32〜R#46 に書く (最後の R#46 でコマンドが始まる)。
; DI の中で呼ぶ。A・B・C・H・L が変わる
VDPCMD:
CALL VDPWAITCE
LD A,32                 ; R#17 = 32 (番号が進む間接の書き込み)
OUT ($99),A
LD A,$91
OUT ($99),A
LD HL,VDPCMDB
LD BC,$0F9B             ; 15 バイトをポート 9BH へ
OTIR
RET

; 1 つの軸の両端 (HL の所に lo、HL + 2 に hi、符号付き) を lo ≤ hi に並べ替え、0〜DE に詰めて書き戻す。
; キャリー = 全部が外 (hi < 0 か lo > DE)。DE は 0〜1023。A・B・C・D・E・H・L が変わる
VDPCLIP:
PUSH HL
LD C,(HL)
INC HL
LD A,(HL)
XOR $80
LD B,A                  ; BC = lo + 8000H (符号付きの大きさを、符号なしで比べられる形に)
INC HL
LD A,(HL)
INC HL
LD H,(HL)
LD L,A
LD A,H
XOR $80
LD H,A                  ; HL = hi + 8000H
OR A
SBC HL,BC
JR NC,.ord
ADD HL,BC               ; lo > hi: 入れ替える
PUSH HL
LD H,B
LD L,C
POP BC
JR .chk
.ord
ADD HL,BC
.chk
BIT 7,H                 ; hi < 0 なら全部が外
JR Z,.out
LD A,D
OR $80
LD D,A                  ; DE = 上の端 + 8000H
PUSH HL
LD H,B
LD L,C
OR A
SBC HL,DE               ; lo > 上の端 なら全部が外
POP HL
JR Z,.lo
JR NC,.out
.lo
BIT 7,B                 ; lo < 0 なら 0 に
JR NZ,.hi
LD BC,$8000
.hi
PUSH HL
OR A
SBC HL,DE               ; hi > 上の端 なら上の端に
POP HL
JR C,.put
EX DE,HL
.put
LD A,H
XOR $80
LD D,A
LD E,L                  ; DE = hi
POP HL
LD (HL),C
INC HL
LD A,B
XOR $80
LD (HL),A
INC HL
LD (HL),E
INC HL
LD (HL),D
OR A
RET
.out
POP HL
SCF
RET

; C = 色を、今の画面のモード (A = 5・8) の 1 点の色にする (SCREEN 5 は下の 4 ビット)。A が変わる
VDPCOLOR:
CP 8
RET Z
LD A,C
AND $0F
LD C,A
RET


; @name VDPRESTORE
; @resident shared
; 終わるときの戻し (msx2・msxlsx の MSX2RESTORE が、VDPEXITHOOK でつないだこれを呼ぶ)。MSX1 では何もしない。
; A = 0 (画面のモードを戻す前): 動いているコマンドを止め、縦・横のスクロールを 0 にする。
; A = 1 (画面のモードを戻した後): SUB-ROM の INIPLT でパレットを初めの色に戻す。
; 終わるときの道で呼ぶので、割り込みは許して戻る
LD B,A
LD A,(VDPVER)           ; (つなぐのは始まりの処理だけで、そのとき版を読んでいる)
AND $7F
RET Z
LD C,A
LD A,B
OR A
JR NZ,.after
DI
XOR A
OUT ($99),A
LD A,$80+46             ; R#46 = 0 (STOP)
OUT ($99),A
XOR A
OUT ($99),A
LD A,$80+23             ; R#23 = 0
OUT ($99),A
XOR A
LD ($FFF6),A            ; R#23 の控え (RG8SAV + 15)
LD A,C
CP 2
JR C,.done
XOR A
OUT ($99),A
LD A,$80+26             ; R#26 = 0 (MSX2+ から)
OUT ($99),A
XOR A
OUT ($99),A
LD A,$80+27             ; R#27 = 0
OUT ($99),A
XOR A
LD ($FFFB),A            ; R#26・R#27 の控え
LD ($FFFC),A
.done
EI
RET
.after
PUSH IX
PUSH IY
LD IY,($FAF7)           ; IY の上のバイト = EXBRSA (FAF8H、SUB-ROM のスロット)
LD IX,$0141             ; INIPLT
CALL $001C              ; CALSLT
POP IY
POP IX
EI
RET


; @name VDP_LOGOP
; @resident shared
; @param_count 1
; @calls VDPWORK
; VDP_LOGOP(op): この後の VDP_PSET・VDP_BFILL・VDP_LINE・VDP_BOX・VDP_COPY の論理演算。下の 4 ビットを使う
; (0 = IMP・1 = AND・2 = OR・3 = XOR・4 = NOT・8〜12 = 色 0 を描かない T つき)。始めは 0
LD A,L
AND $0F
LD (VDPLOP),A
RET


; @name VDP_WAIT
; @resident shared
; @param_count 0
; @calls VDPBASE
; VDP_WAIT(): 動いている VDP コマンドの終わりを待つ。BIOS の VRAM の関数・MSX_SCREEN・SET_VDP_REG の前に使う
CALL VDPGETVER
RET Z
CALL VDPENTER
CALL VDPWAITCE
JP VDPLEAVE


; @name VDP_PALETTE
; @resident shared
; @param_count 4
; @calls VDPBASE
; VDP_PALETTE(n, r, g, b): パレット n (下の 4 ビット) を r・g・b (それぞれ下の 3 ビット、0〜7) にする。
; スタックは近い順に (戻り先), b, g, r, n
CALL VDPGETVER
RET Z
LD HL,2
ADD HL,SP
LD A,(HL)               ; b
AND 7
LD C,A
INC HL
INC HL
LD A,(HL)               ; g
AND 7
LD B,A
INC HL
INC HL
LD A,(HL)               ; r
AND 7
RLCA
RLCA
RLCA
RLCA
OR C
LD C,A                  ; C = 0RRR0BBB
INC HL
INC HL
LD A,(HL)               ; n
AND $0F
LD E,A
CALL VDPENTER
LD A,E
OUT ($99),A
LD A,$90                ; R#16 = n
OUT ($99),A
LD A,C
OUT ($9A),A
LD A,B
OUT ($9A),A
JP VDPLEAVE


; @name VDP_PALINIT
; @resident shared
; @param_count 0
; @calls VDPBASE
; VDP_PALINIT(): パレットを初めの色に戻す (SUB-ROM の INIPLT)
CALL VDPGETVER
RET Z
CALL VDPENTER
PUSH IX
PUSH IY
LD IY,($FAF7)           ; IY の上のバイト = EXBRSA (SUB-ROM のスロット)
LD IX,$0141             ; INIPLT
CALL $001C              ; CALSLT
POP IY
POP IX
DI
JP VDPLEAVE


; @name VDP_DISPPAGE
; @resident shared
; @param_count 1
; @calls VDPBASE
; VDP_DISPPAGE(p): 表示するページ (SCREEN 5 は 0〜3、8 は 0〜1)。範囲の外・描けないモードでは何もしない。
; 描く先は変えない (描く関数は y で決める)。R#2 = p × 32 + 1FH
CALL VDPREADY
RET C
LD A,H
OR A
RET NZ
LD A,(VDPYMAX+1)        ; ページの数 - 1 (1023 → 3、511 → 1)
CP L
RET C
LD A,L
RRCA
RRCA
RRCA
OR $1F
LD E,A
CALL VDPENTER
LD A,E
OUT ($99),A
LD ($F3E1),A            ; RG2SAV
LD A,$82
OUT ($99),A
JP VDPLEAVE


; @name VDP_VSCROLL
; @resident shared
; @param_count 1
; @calls VDPBASE
; VDP_VSCROLL(y): 縦のスクロール (R#23 = y の下の 8 ビット)。どのモードでも効く
CALL VDPGETVER
RET Z
CALL VDPENTER
LD A,L
OUT ($99),A
LD ($FFF6),A            ; R#23 の控え (RG8SAV + 15)
LD A,$80+23
OUT ($99),A
JP VDPLEAVE


; @name VDP_HSCROLL
; @resident shared
; @param_count 1
; @calls VDPBASE
; VDP_HSCROLL(x): 横のスクロール (MSX2+ からの R#26・R#27)。x の下の 8 ビット (0〜255) だけ、画面を左へずらす。
; R#26 = (x + 7) / 8、R#27 = (−x) の下の 3 ビット。MSX2 では何もしない
CALL VDPGETVER
CP 2
RET C
LD A,L
ADD A,7
RRA                     ; キャリー (x + 7 の 9 ビットめ) から入れて 8 で割る
RRCA
RRCA
AND $3F
LD D,A                  ; R#26
XOR A
SUB L
AND 7
LD E,A                  ; R#27
CALL VDPENTER
LD A,D
OUT ($99),A
LD ($FFFB),A            ; R#26 の控え
LD A,$80+26
OUT ($99),A
LD A,E
OUT ($99),A
LD ($FFFC),A            ; R#27 の控え
LD A,$80+27
OUT ($99),A
JP VDPLEAVE


; @name VDP_CLS
; @resident shared
; @param_count 2
; @calls VDPBASE
; VDP_CLS(p, c): ページ p の見える所 (256 × 212、y = p × 256 〜 p × 256 + 211) を色 c で埋める (HMMV)。
; 212 行より下 (BIOS のスプライトの表・パレットの表がある所) は消さない。p が範囲の外・描けないモードでは何もしない
CALL VDPREADY
RET C
LD C,E                  ; 色
LD B,A                  ; モード
LD A,H
OR A
RET NZ
LD A,(VDPYMAX+1)        ; ページの数 - 1
CP L
RET C
LD A,B
CALL VDPCOLOR
LD A,B
CP 8
JR Z,.byte
LD A,C
RLCA
RLCA
RLCA
RLCA
OR C
LD C,A                  ; SCREEN 5 は 1 バイトに 2 点
.byte
CALL VDPENTER
LD A,L
LD HL,0
LD (VDPCMDB+4),HL       ; DX = 0
LD (VDPCMDB+7),A        ; DY = p × 256
XOR A
LD (VDPCMDB+6),A
LD H,1
LD (VDPCMDB+8),HL       ; NX = 256
LD HL,212
LD (VDPCMDB+10),HL      ; NY = 212
LD A,C
LD (VDPCMDB+12),A       ; CLR
XOR A
LD (VDPCMDB+13),A       ; ARG
LD A,$C0                ; HMMV
LD (VDPCMDB+14),A
CALL VDPCMD
JP VDPLEAVE


; @name VDP_PSET
; @resident shared
; @param_count 3
; @calls VDPBASE
; VDP_PSET(x, y, c): 点 (PSET コマンド、VDP_LOGOP の論理演算)。範囲の外・描けないモードでは何もしない
CALL VDPREADY
RET C
CALL VDPCOLOR
LD A,H                  ; x は 0〜255
OR A
RET NZ
PUSH HL
LD HL,(VDPYMAX)         ; y は 0〜VDPYMAX
OR A
SBC HL,DE
POP HL
RET C
CALL VDPENTER
CALL VDPPSET
JP VDPLEAVE

; HL = x、DE = y、C = 色 (範囲の中、DI の中) の点を描く。VDP_LINE (はみ出す線) も使う
VDPPSET:
LD (VDPCMDB+4),HL       ; DX
LD (VDPCMDB+6),DE       ; DY
LD A,C
LD (VDPCMDB+12),A       ; CLR
XOR A
LD (VDPCMDB+13),A       ; ARG
LD A,(VDPLOP)
OR $50                  ; PSET
LD (VDPCMDB+14),A
PUSH HL
PUSH DE
PUSH BC
CALL VDPCMD
POP BC
POP DE
POP HL
RET


; @name VDP_POINT
; @resident shared
; @param_count 2
; @calls VDPBASE
; VDP_POINT(x, y): 点の色 (POINT コマンド)。範囲の外・描けないモード・MSX1 では 0
CALL VDPREADY
JR C,.none
LD B,A
LD A,H
OR A
JR NZ,.none
PUSH HL
LD HL,(VDPYMAX)
OR A
SBC HL,DE
POP HL
JR C,.none
PUSH BC
CALL VDPENTER
LD (VDPCMDB+0),HL       ; SX
LD (VDPCMDB+2),DE       ; SY
LD A,$40                ; POINT
LD (VDPCMDB+14),A
CALL VDPCMD
CALL VDPWAITCE
LD A,7
CALL VDPSTAT            ; S#7 = 色
POP BC
LD L,A
LD A,B
CP 8
JR Z,.st
LD A,L
AND $0F
LD L,A
.st
LD H,0
JP VDPLEAVE
.none
LD HL,0
RET


; @name VDP_BFILL
; @resident shared
; @param_count 5
; @calls VDPBASE
; VDP_BFILL(x1, y1, x2, y2, c): 塗った四角 (両端を含む、どちらの順でも。LMMV、VDP_LOGOP の論理演算)。
; 範囲に切り詰めて塗る (全部が外なら何もしない)。スタックは近い順に (戻り先), c, y2, x2, y1, x1
CALL VDPREADY
RET C
LD HL,2
ADD HL,SP
LD C,(HL)               ; 色
CALL VDPCOLOR
INC HL
INC HL
LD E,(HL)
INC HL
LD D,(HL)
INC HL
LD (VDPARG+6),DE        ; y2
LD E,(HL)
INC HL
LD D,(HL)
INC HL
LD (VDPARG+2),DE        ; x2
LD E,(HL)
INC HL
LD D,(HL)
INC HL
LD (VDPARG+4),DE        ; y1
LD E,(HL)
INC HL
LD D,(HL)
LD (VDPARG),DE          ; x1
CALL VDPENTER
CALL VDPFILL
JP VDPLEAVE

; VDPARG の四角 (X1・X2・Y1・Y2、符号付き、どちらの順でも) を、範囲に切り詰めて色 C で塗る (LMMV)。
; DI の中で、VDPREADY の後に呼ぶ。全部が外なら何もしない。VDP_BOX も使う
VDPFILL:
PUSH BC
LD HL,VDPARG
LD DE,255
CALL VDPCLIP
JR C,.out
LD HL,VDPARG+4
LD DE,(VDPYMAX)
CALL VDPCLIP
JR C,.out
LD HL,(VDPARG)
LD (VDPCMDB+4),HL       ; DX = X1
LD DE,(VDPARG+2)
EX DE,HL
OR A
SBC HL,DE
INC HL
LD (VDPCMDB+8),HL       ; NX = X2 - X1 + 1
LD HL,(VDPARG+4)
LD (VDPCMDB+6),HL       ; DY = Y1
LD DE,(VDPARG+6)
EX DE,HL
OR A
SBC HL,DE
INC HL
LD (VDPCMDB+10),HL      ; NY = Y2 - Y1 + 1
POP BC
LD A,C
LD (VDPCMDB+12),A       ; CLR
XOR A
LD (VDPCMDB+13),A       ; ARG
LD A,(VDPLOP)
OR $80                  ; LMMV
LD (VDPCMDB+14),A
JP VDPCMD
.out
POP BC
RET

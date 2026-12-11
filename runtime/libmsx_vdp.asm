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
; @works VDPVER:1,VDPLOP:1,VDPIFF:1,VDPR8:1,VDPCMDB:15,VDPYMAX:2,VDPARG:8
; VDPVER: 0 = まだ読んでいない。読んだら 80H + メインの ROM の 002DH (0 = MSX1・1 = MSX2・2 = MSX2+・3 = turbo R)。
; VDPLOP: 論理演算 (VDP_LOGOP)。VDPR8: 始まりの RG8SAV (R#8 の控え。終わるときに戻す)。
; VDPIFF: 関数に入るときの割り込みの許し (1 = 許されていた)。VDPCMDB: R#32〜R#46 に書く 15 バイト
; (SX・SY・DX・DY・NX・NY・CLR・ARG・CMD)。VDPYMAX: 今の画面のモードの y の上の端。VDPARG: X1・X2・Y1・Y2。
; 始まりの処理は、本体の ASM に入ったときだけ走る (#MODULE の中だけで使うと走らない)。版を読み、R#8 の控えを覚え、
; 終わるときの戻しをつなぐ。#MODULE の中だけで使うときは、版は VDPGETVER が初めに使うときに読み、戻しはつながない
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
LD A,($FFE7)            ; RG8SAV
LD (VDPR8),A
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

; 動いているコマンドの終わり (S#2 の CE が 0) を待つ。DI の中で呼ぶ。読む前に毎回、入るときに許されていれば
; 割り込みを通す (待たずに済むときも通すので、コマンドを続けて出す長い描き方でも割り込みが止まらない)。A・B が変わる
VDPWAITCE:
CALL VDPOPEN
LD A,2
CALL VDPSTAT
RRCA
JR C,VDPWAITCE
RET

; 入るときに割り込みが許されていれば、ここで 1 度割り込みを通す (EI の次の命令の後で受ける)。DI のまま戻る。A が変わる
VDPOPEN:
LD A,(VDPIFF)
OR A
RET Z
EI
NOP
DI
RET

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

; C = 色を、今の画面のモードの 1 点の色にする (SCREEN 5 は下の 4 ビット)。A が変わる
VDPCOLOR:
LD A,($FCAF)            ; SCRMOD
CP 8
RET Z
LD A,C
AND $0F
LD C,A
RET


; @name VDPRESTORE
; @resident shared
; 終わるときの戻し (msx2・msxlsx の MSX2RESTORE が、VDPEXITHOOK でつないだこれを呼ぶ)。MSX1 では何もしない。
; A = 0 (画面のモードを戻す前): R#8 と RG8SAV を始まりの値にし (スプライトを消す SPD などを残さない。RG8SAV も
; 戻すので、後の CHGMOD が RG8SAV から R#8 を作っても始まりの値)、動いているコマンドを止め、縦・横のスクロールを 0 にする。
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
LD A,(VDPR8)
LD ($FFE7),A            ; RG8SAV
OUT ($99),A
LD A,$80+8              ; R#8 = 始まりの値
OUT ($99),A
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


; @name VDPDRAW2
; @resident shared
; @calls VDPBASE
; @works VDPARG2:12,VDPI0:2,VDPI1:2,VDPLIM:2
; VDP_LINE・VDP_BOX・VDP_COPY・VDP_PUT の下回り。VDPGETARGS (スタックの引数を VDPARG2 へ)・VDPINXY (点が範囲の中か)・
; VDPSPAN (写す・送る四角の 1 つの軸を切り詰める)・VDPSORT (2 つの値を小さい順に)

; B = 引数の数 (4〜6)。関数から直に呼ぶ。スタックの引数を、1 つめから順に VDPARG2 (+0, +2, …) へ写す。
; スタックは近い順に (この戻り先), (関数の戻り先), 最後の引数, …, 1 つめの引数。A・B・D・E・H・L が変わる
VDPGETARGS:
LD HL,4
ADD HL,SP
LD DE,VDPARG2-2
LD A,B
ADD A,A
ADD A,E
LD E,A
ADC A,D
SUB E
LD D,A                  ; DE = VDPARG2 + 2 × (B - 1) (最後の引数の置き場)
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

; HL = x、DE = y (符号付き) が範囲の中なら NC、外ならキャリー。A が変わる
VDPINXY:
LD A,H
OR A
SCF
RET NZ
PUSH HL
LD HL,(VDPYMAX)
OR A
SBC HL,DE               ; y > VDPYMAX (負の数も) ならキャリー
POP HL
RET

; HL の所の 2 つの値 (符号付き) を小さい順に並べ替える。A・B・C・D・E・H・L が変わる
VDPSORT:
LD E,(HL)
INC HL
LD D,(HL)
INC HL
LD C,(HL)
INC HL
LD B,(HL)               ; DE = 1 つめ、BC = 2 つめ
PUSH HL
LD H,B
LD L,C
LD A,H
XOR $80
LD H,A
LD A,D
XOR $80
LD D,A
OR A
SBC HL,DE               ; 2 つめ − 1 つめ (符号付きの大きさを、8000H を足して符号なしで比べる)
POP HL
RET NC
LD A,D
XOR $80
LD D,A                  ; DE を元に戻す
LD (HL),D
DEC HL
LD (HL),E
DEC HL
LD (HL),B
DEC HL
LD (HL),C
RET

; 1 つの軸の切り詰め。HL の所に元の座標 s、HL + 4 に長さ n、HL + 8 に先の座標 d (符号付き)、DE = 範囲の数 (1〜1024)。
; 写すのは 0 ≤ i < n のうち、s + i と d + i がどちらも 0〜DE − 1 にある i だけ (i0 ≤ i < i1)。
; s・d に i0 を足し、n を i1 − i0 にして書き戻す。キャリー = 写す所が無い。VDPI0 に i0 が残る
VDPSPAN:
PUSH HL
LD (VDPLIM),DE
LD BC,4
ADD HL,BC
LD E,(HL)
INC HL
LD D,(HL)               ; DE = n
LD A,D
OR E
JR Z,.none
BIT 7,D
JR NZ,.none             ; n ≤ 0
LD (VDPI1),DE
LD HL,0
LD (VDPI0),HL
POP HL
PUSH HL
CALL .one               ; s
JR C,.none
POP HL
PUSH HL
LD BC,8
ADD HL,BC
CALL .one               ; d
JR C,.none
LD HL,(VDPI0)
LD DE,(VDPI1)
OR A
SBC HL,DE
JR NC,.none             ; i0 ≥ i1
POP HL
PUSH HL
CALL .add               ; s += i0
POP HL
PUSH HL
LD BC,8
ADD HL,BC
CALL .add               ; d += i0
POP HL
LD BC,4
ADD HL,BC
PUSH HL
LD HL,(VDPI1)
LD DE,(VDPI0)
OR A
SBC HL,DE
EX DE,HL                ; DE = i1 − i0
POP HL
LD (HL),E
INC HL
LD (HL),D
OR A
RET
.none
POP HL
SCF
RET
; HL の所の座標 v: v ≥ 範囲の数ならキャリー。i1 = min(i1, 範囲の数 − v)、v < 0 なら i0 = max(i0, −v)
.one
LD E,(HL)
INC HL
LD D,(HL)               ; DE = v
LD HL,(VDPLIM)
BIT 7,D
JR NZ,.neg
OR A
SBC HL,DE               ; 範囲の数 − v
JR Z,.full
JR C,.full
JR .min
.neg
OR A
SBC HL,DE               ; 範囲の数 − v (= 範囲の数 + |v|、符号なしで 33792 まで)
PUSH HL
LD HL,0
OR A
SBC HL,DE               ; −v
LD DE,(VDPI0)
OR A
SBC HL,DE
ADD HL,DE
JR C,.keep
LD (VDPI0),HL
.keep
POP HL
.min
LD DE,(VDPI1)
OR A
SBC HL,DE
ADD HL,DE
JR NC,.ok
LD (VDPI1),HL
.ok
OR A
RET
.full
SCF
RET
; (HL) += i0
.add
LD E,(HL)
INC HL
LD D,(HL)
EX DE,HL
LD BC,(VDPI0)
ADD HL,BC
EX DE,HL
LD (HL),D
DEC HL
LD (HL),E
RET


; @name VDP_LINE
; @resident shared
; @param_count 5
; @calls VDPDRAW2,VDP_PSET
; @works VDPLNX:2,VDPLNY:2,VDPLARG:1,VDPLX:2,VDPLY:2,VDPLE:2,VDPLN:2
; VDP_LINE(x1, y1, x2, y2, c): 線 (両端を含む、VDP_LOGOP の論理演算)。端が両方とも範囲の中なら LINE コマンド。
; どちらかが外なら、LINE コマンドと同じ歩み方で線の全体をたどり、範囲の中の点だけを PSET コマンドで描く。
; 端が −4096〜4095 の外にあるとき・両端が同じ側の外にあるときは何もしない。スタックは近い順に (戻り先), c, y2, x2, y1, x1
CALL VDPREADY
RET C
LD B,5
CALL VDPGETARGS         ; x1 +0, y1 +2, x2 +4, y2 +6, c +8
LD A,(VDPARG2+8)
LD C,A
CALL VDPCOLOR
CALL VDPENTER
CALL VDPLINE
JP VDPLEAVE

; VDPARG2 の線 (x1, y1, x2, y2) を色 C で描く (DI の中)
VDPLINE:
LD HL,VDPARG2+1
LD B,4
.rng
LD A,(HL)               ; 上のバイト + 10H の上の 3 ビットが 0 なら −4096〜4095
ADD A,$10
AND $E0
RET NZ
INC HL
INC HL
DJNZ .rng
LD B,0                  ; ARG (MAJ・DIX・DIY)
LD HL,(VDPARG2+4)
LD DE,(VDPARG2)
OR A
SBC HL,DE               ; x2 − x1
BIT 7,H
JR Z,.ax
SET 2,B                 ; DIX (左へ)
CALL .neg
.ax
PUSH HL                 ; |x2 − x1|
LD HL,(VDPARG2+6)
LD DE,(VDPARG2+2)
OR A
SBC HL,DE               ; y2 − y1
BIT 7,H
JR Z,.ay
SET 3,B                 ; DIY (上へ)
CALL .neg
.ay
POP DE                  ; DE = |dx|、HL = |dy|
OR A
SBC HL,DE
ADD HL,DE
JR C,.xmaj
JR Z,.xmaj
SET 0,B                 ; MAJ (y が長い)
EX DE,HL
.xmaj
LD (VDPLNX),DE          ; 長い方
LD (VDPLNY),HL          ; 短い方
LD A,B
LD (VDPLARG),A
LD HL,(VDPARG2)
LD DE,(VDPARG2+2)
CALL VDPINXY
JR C,.soft
LD HL,(VDPARG2+4)
LD DE,(VDPARG2+6)
CALL VDPINXY
JR C,.soft
LD HL,(VDPARG2)
LD (VDPCMDB+4),HL       ; DX
LD HL,(VDPARG2+2)
LD (VDPCMDB+6),HL       ; DY
LD HL,(VDPLNX)
LD (VDPCMDB+8),HL       ; NX
LD HL,(VDPLNY)
LD (VDPCMDB+10),HL      ; NY
LD A,C
LD (VDPCMDB+12),A       ; CLR
LD A,(VDPLARG)
LD (VDPCMDB+13),A       ; ARG
LD A,(VDPLOP)
OR $70                  ; LINE
LD (VDPCMDB+14),A
JP VDPCMD
.neg
EX DE,HL
LD HL,0
OR A
SBC HL,DE
RET
; どちらかの端が外: 両端が同じ側の外なら何もしない。そうでなければ、LINE コマンドと同じ歩み方 (誤差の初めは
; (長い方 − 1) / 2、1 点ごとに短い方を引き、負になったら長い方を足して短い軸を 1 つ進める) で線の全体を
; たどり、範囲の中の点だけを描く
.soft
LD HL,(VDPARG2)
LD DE,(VDPARG2+4)
CALL .sidex
RET C
LD HL,(VDPARG2+2)
LD DE,(VDPARG2+6)
CALL .sidey
RET C
LD HL,(VDPARG2)
LD (VDPLX),HL
LD HL,(VDPARG2+2)
LD (VDPLY),HL
LD HL,(VDPLNX)
DEC HL
SRA H
RR L
LD (VDPLE),HL           ; (長い方 − 1) / 2
LD HL,(VDPLNX)
INC HL
LD (VDPLN),HL           ; 点の数 = 長い方 + 1
.walk
CALL VDPOPEN            ; 画面の外の点が続いても、1 点ごとに割り込みを通す
LD HL,(VDPLX)
LD DE,(VDPLY)
CALL VDPINXY
CALL NC,VDPPSET
LD A,(VDPLARG)
RRCA
JR C,.ymaj
CALL .stepx
JR .err
.ymaj
CALL .stepy
.err
LD HL,(VDPLE)
LD DE,(VDPLNY)
OR A
SBC HL,DE
BIT 7,H
JR Z,.keep
LD DE,(VDPLNX)
ADD HL,DE
LD (VDPLE),HL
LD A,(VDPLARG)
RRCA
JR C,.minx
CALL .stepy
JR .cnt
.minx
CALL .stepx
JR .cnt
.keep
LD (VDPLE),HL
.cnt
LD HL,(VDPLN)
DEC HL
LD (VDPLN),HL
LD A,H
OR L
JR NZ,.walk
RET
.stepx
LD HL,(VDPLX)
LD A,(VDPLARG)
BIT 2,A
JR NZ,.decx
INC HL
JR .setx
.decx
DEC HL
.setx
LD (VDPLX),HL
RET
.stepy
LD HL,(VDPLY)
LD A,(VDPLARG)
BIT 3,A
JR NZ,.decy
INC HL
JR .sety
.decy
DEC HL
.sety
LD (VDPLY),HL
RET
; HL・DE (x の両端) が、どちらも 0 より左か、どちらも 255 より右ならキャリー
.sidex
LD A,H
AND D
RLCA
RET C
LD A,H
OR A
JR Z,.no
BIT 7,H
JR NZ,.no
LD A,D
OR A
JR Z,.no
BIT 7,D
JR NZ,.no
SCF
RET
.no
OR A
RET
; HL・DE (y の両端) が、どちらも 0 より上か、どちらも VDPYMAX より下ならキャリー
.sidey
LD A,H
AND D
RLCA
RET C
CALL .below
JR NC,.no
EX DE,HL
.below
BIT 7,H                 ; HL > VDPYMAX (負の数は除く) ならキャリー
JR NZ,.no
PUSH DE
EX DE,HL
LD HL,(VDPYMAX)
OR A
SBC HL,DE
EX DE,HL
POP DE
RET


; @name VDP_BOX
; @resident shared
; @param_count 5
; @calls VDPDRAW2,VDP_BFILL
; @works VDPBOX:8
; VDP_BOX(x1, y1, x2, y2, c): 四角の枠 (両端を含む、どちらの順でも、VDP_LOGOP の論理演算)。重ならない 4 つの四角
; (上・下・左・右) を VDP_BFILL と同じに切り詰めて塗るので、どの点にも論理演算を 1 回だけ掛ける。
; スタックは近い順に (戻り先), c, y2, x2, y1, x1
CALL VDPREADY
RET C
LD B,5
CALL VDPGETARGS         ; x1 +0, y1 +2, x2 +4, y2 +6, c +8
LD A,(VDPARG2+8)
LD C,A
CALL VDPCOLOR
LD HL,(VDPARG2)
LD (VDPBOX),HL          ; x1
LD HL,(VDPARG2+4)
LD (VDPBOX+2),HL        ; x2
LD HL,(VDPARG2+2)
LD (VDPBOX+4),HL        ; y1
LD HL,(VDPARG2+6)
LD (VDPBOX+6),HL        ; y2
PUSH BC
LD HL,VDPBOX
CALL VDPSORT
LD HL,VDPBOX+4
CALL VDPSORT
POP BC
CALL VDPENTER
LD HL,(VDPBOX+4)        ; 上: (x1, y1)〜(x2, y1)
LD (VDPARG+4),HL
LD (VDPARG+6),HL
CALL .xs
CALL .fill
LD HL,(VDPBOX+6)        ; 下: (x1, y2)〜(x2, y2)。y2 = y1 なら描かない
LD DE,(VDPBOX+4)
OR A
SBC HL,DE
JR Z,.done
LD A,H                  ; y2 − y1 < 2 なら、左右は無い
OR A
JR NZ,.sides
LD A,L
CP 2
JR C,.bottom
.sides
LD HL,(VDPBOX+4)        ; 左: (x1, y1 + 1)〜(x1, y2 − 1)
INC HL
LD (VDPARG+4),HL
LD HL,(VDPBOX+6)
DEC HL
LD (VDPARG+6),HL
LD HL,(VDPBOX)
LD (VDPARG),HL
LD (VDPARG+2),HL
CALL .fill
LD HL,(VDPBOX+2)        ; 右: (x2, y1 + 1)〜(x2, y2 − 1)。x2 = x1 なら描かない
LD DE,(VDPBOX)
OR A
SBC HL,DE
JR Z,.bottom
LD HL,(VDPBOX+4)
INC HL
LD (VDPARG+4),HL
LD HL,(VDPBOX+6)
DEC HL
LD (VDPARG+6),HL
LD HL,(VDPBOX+2)
LD (VDPARG),HL
LD (VDPARG+2),HL
CALL .fill
.bottom
LD HL,(VDPBOX+6)
LD (VDPARG+4),HL
LD (VDPARG+6),HL
CALL .xs
CALL .fill
.done
JP VDPLEAVE
.xs
LD HL,(VDPBOX)
LD (VDPARG),HL
LD HL,(VDPBOX+2)
LD (VDPARG+2),HL
RET
; VDPFILL は C (色) を壊すので、残す
.fill
PUSH BC
CALL VDPFILL
POP BC
RET


; @name VDP_COPY
; @resident shared
; @param_count 6
; @calls VDPDRAW2
; VDP_COPY(sx, sy, w, h, dx, dy): VRAM の中の四角 (w × h) を (sx, sy) から (dx, dy) へ写す (LMMM、VDP_LOGOP の
; 論理演算。T つきなら色 0 の点を写さない)。元と先の両方が範囲の中の所だけ写す。重なっても壊さない
; (先が右・下なら、右・下の端から写す)。スタックは近い順に (戻り先), dy, dx, h, w, sy, sx
CALL VDPREADY
RET C
LD B,6
CALL VDPGETARGS         ; sx +0, sy +2, w +4, h +6, dx +8, dy +10
CALL VDPENTER
LD HL,VDPARG2
LD DE,256
CALL VDPSPAN
JR C,.out
LD HL,VDPARG2+2
LD DE,(VDPYMAX)
INC DE
CALL VDPSPAN
JR C,.out
LD B,0
LD HL,(VDPARG2+8)       ; dx > sx なら右の端から
LD DE,(VDPARG2)
OR A
SBC HL,DE
JR Z,.y
JR C,.y
SET 2,B
LD HL,VDPARG2
CALL .end
.y
LD HL,(VDPARG2+10)      ; dy > sy なら下の端から
LD DE,(VDPARG2+2)
OR A
SBC HL,DE
JR Z,.cmd
JR C,.cmd
SET 3,B
LD HL,VDPARG2+2
CALL .end
.cmd
LD HL,(VDPARG2)
LD (VDPCMDB+0),HL       ; SX
LD HL,(VDPARG2+2)
LD (VDPCMDB+2),HL       ; SY
LD HL,(VDPARG2+8)
LD (VDPCMDB+4),HL       ; DX
LD HL,(VDPARG2+10)
LD (VDPCMDB+6),HL       ; DY
LD HL,(VDPARG2+4)
LD (VDPCMDB+8),HL       ; NX
LD HL,(VDPARG2+6)
LD (VDPCMDB+10),HL      ; NY
LD A,B
LD (VDPCMDB+13),A       ; ARG
LD A,(VDPLOP)
OR $90                  ; LMMM
LD (VDPCMDB+14),A
CALL VDPCMD
.out
JP VDPLEAVE
; HL の軸 (s が HL、n が HL + 4、d が HL + 8) の s・d に n − 1 を足す (向きを逆にして端から写す)。B は変えない
.end
PUSH BC
PUSH HL
LD BC,4
ADD HL,BC
LD C,(HL)
INC HL
LD B,(HL)
DEC BC                  ; BC = n − 1
POP HL
PUSH HL
CALL .addbc
POP HL
LD DE,8
ADD HL,DE
CALL .addbc
POP BC
RET
.addbc
LD E,(HL)
INC HL
LD D,(HL)
EX DE,HL
ADD HL,BC
EX DE,HL
LD (HL),D
DEC HL
LD (HL),E
RET


; @name VDP_PUT
; @resident shared
; @param_count 5
; @calls VDPDRAW2
; @works VDPPTR:2,VDPROWS:2,VDPRB:2,VDPSTRIDE:2,VDPXSKIP:2
; VDP_PUT(x, y, w, h, src): プログラムのメモリーの絵 src (w × h、1 行 = w ドット分のバイト。SCREEN 5 は 1 バイトに
; 2 ドットで、上の 4 ビットが左) を、VRAM の四角 (x, y)〜 へ送る (HMMC)。SCREEN 5 は x・w を偶数に切り捨てる。
; 先が範囲の中の所だけ送り、はみ出した列・行のバイトは飛ばす。スタックは近い順に (戻り先), src, h, w, y, x
CALL VDPREADY
RET C
LD B,5
CALL VDPGETARGS         ; x +0, y +2, w +4, h +6, src +8
LD HL,(VDPARG2+8)
LD (VDPPTR),HL
LD HL,(VDPARG2+4)       ; 1 行のバイトの数 (切り詰める前)
LD A,($FCAF)
CP 8
JR Z,.s8
LD A,(VDPARG2)          ; SCREEN 5: x・w を偶数に
AND $FE
LD (VDPARG2),A
LD A,L
AND $FE
LD L,A
LD (VDPARG2+4),HL
SRA H
RR L
.s8
LD (VDPSTRIDE),HL
LD HL,(VDPARG2)         ; 先だけを見るので、元の座標 (+8・+10) にも先と同じ値を置く
LD (VDPARG2+8),HL
LD HL,(VDPARG2+2)
LD (VDPARG2+10),HL
CALL VDPENTER
LD HL,VDPARG2
LD DE,256
CALL VDPSPAN
JP C,.out
LD HL,(VDPI0)
LD (VDPXSKIP),HL        ; 左ではみ出したドットの数
LD HL,VDPARG2+2
LD DE,(VDPYMAX)
INC DE
CALL VDPSPAN
JP C,.out
LD DE,(VDPI0)           ; 上ではみ出した行の数 × 1 行のバイト
LD BC,(VDPSTRIDE)
CALL .mul
LD DE,(VDPPTR)
ADD HL,DE
LD DE,(VDPXSKIP)
LD BC,(VDPARG2+4)       ; 1 行に送るドット
LD A,($FCAF)
CP 8
JR Z,.b8
SRL D
RR E                    ; SCREEN 5 はドットの半分がバイト
SRL B
RR C
.b8
ADD HL,DE
LD (VDPPTR),HL          ; 初めの行の初めのバイト
LD (VDPRB),BC
LD HL,(VDPARG2+6)
LD (VDPROWS),HL
LD HL,(VDPARG2)
LD (VDPCMDB+4),HL       ; DX
LD HL,(VDPARG2+2)
LD (VDPCMDB+6),HL       ; DY
LD HL,(VDPARG2+4)
LD (VDPCMDB+8),HL       ; NX
LD HL,(VDPARG2+6)
LD (VDPCMDB+10),HL      ; NY
LD HL,(VDPPTR)
LD A,(HL)
LD (VDPCMDB+12),A       ; 初めのバイトは、コマンドを出す前に R#44 へ
XOR A
LD (VDPCMDB+13),A       ; ARG
LD A,$F0                ; HMMC
LD (VDPCMDB+14),A
CALL VDPCMD
LD A,44+$80             ; R#17 = 44 (番号を進めない間接の書き込み)
OUT ($99),A
LD A,$91
OUT ($99),A
LD HL,(VDPPTR)
INC HL
LD DE,(VDPRB)
DEC DE                  ; 初めの行の残り
.row
LD A,D
OR E
JR Z,.next
CALL .tr
JP C,.out
LD A,(HL)
OUT ($9B),A
INC HL
DEC DE
JR .row
.next
LD HL,(VDPROWS)
DEC HL
LD (VDPROWS),HL
LD A,H
OR L
JR Z,.out
LD HL,(VDPPTR)
LD DE,(VDPSTRIDE)
ADD HL,DE
LD (VDPPTR),HL
LD DE,(VDPRB)
JR .row
.out
JP VDPLEAVE
; S#2 の TR が 1 になるまで待つ (NC)。CE が 0 (コマンドが終わった) ならキャリー。読む前に毎回、入るときに許されて
; いれば割り込みを通す (TR がすぐ 1 でも通すので、長い絵を送る間も割り込みが止まらない)。A・B が変わる
.tr
CALL VDPOPEN
LD A,2
CALL VDPSTAT
RLCA
CCF
RET NC                  ; TR = 1
RRCA
RRCA
CCF
RET C                   ; CE = 0
JR .tr
; HL = DE × BC (下の 16 ビット)
.mul
LD HL,0
LD A,16
.mul1
ADD HL,HL
EX DE,HL
ADD HL,HL
EX DE,HL
JR NC,.mul2
ADD HL,BC
.mul2
DEC A
JR NZ,.mul1
RET


; @name VDP_CIRCLE
; @resident shared
; @param_count 4
; @calls VDPDRAW2,VDP_PSET
; @works VDPCPX:2,VDPCPY:2,VDPCD:2,VDPCC:1,VDPCA:2,VDPCB:2
; VDP_CIRCLE(x, y, r, c): 中心 (x, y)・半径 r の円の線 (中点の円、縦横の比 1。VDP_LOGOP の論理演算)。どの点にも
; 1 回だけ描く (XOR でも消えない)。範囲の外の点は描かない。x・y が −4096〜4095 の外、r が 0〜4095 の外なら描かない。
; r = 0 は中心の 1 点。スタックは近い順に (戻り先), c, r, y, x
CALL VDPREADY
RET C
LD B,4
CALL VDPGETARGS         ; x +0, y +2, r +4, c +6
LD A,(VDPARG2+6)
LD C,A
CALL VDPCOLOR
LD A,C
LD (VDPCC),A
LD A,(VDPARG2+1)        ; x: −4096〜4095
ADD A,$10
AND $E0
RET NZ
LD A,(VDPARG2+3)        ; y: −4096〜4095
ADD A,$10
AND $E0
RET NZ
LD A,(VDPARG2+5)        ; r: 0〜4095
AND $F0
RET NZ
LD HL,(VDPARG2)         ; 外接する四角が全部外なら描かない: x + r < 0
LD DE,(VDPARG2+4)
ADD HL,DE
BIT 7,H
RET NZ
LD HL,(VDPARG2)         ; x − r > 255
OR A
SBC HL,DE
LD BC,256
OR A
SBC HL,BC
BIT 7,H
RET Z
LD HL,(VDPARG2+2)       ; y + r < 0
ADD HL,DE
BIT 7,H
RET NZ
LD HL,(VDPARG2+2)       ; y − r > VDPYMAX
OR A
SBC HL,DE
LD BC,(VDPYMAX)
INC BC
OR A
SBC HL,BC
BIT 7,H
RET Z
CALL VDPENTER
LD HL,0
LD (VDPCPX),HL
LD HL,(VDPARG2+4)
LD (VDPCPY),HL
LD A,H
OR L
JR NZ,.start
LD DE,0                 ; r = 0: 中心の 1 点
CALL .pt
JP VDPLEAVE
.start
EX DE,HL
LD HL,1
OR A
SBC HL,DE
LD (VDPCD),HL           ; d = 1 − r
.loop
CALL VDPOPEN            ; 1 歩ごとに割り込みを通す
LD HL,(VDPCPY)          ; px ≤ py の間
LD DE,(VDPCPX)
OR A
SBC HL,DE
JP C,VDPLEAVE
CALL .plot
LD HL,(VDPCPX)          ; px を 1 進める
INC HL
LD (VDPCPX),HL
LD HL,(VDPCD)
BIT 7,H
JR Z,.dge
LD DE,(VDPCPX)          ; d < 0: d += 2px + 1
ADD HL,DE
ADD HL,DE
INC HL
LD (VDPCD),HL
JR .loop
.dge
LD DE,(VDPCPY)          ; d ≥ 0: py を 1 減らし、d += 2(px − py) + 1
DEC DE
LD (VDPCPY),DE
PUSH HL
LD HL,(VDPCPX)
OR A
SBC HL,DE
ADD HL,HL
INC HL
POP DE
ADD HL,DE
LD (VDPCD),HL
JR .loop
; この歩みの点を、同じ点を 2 回描かずに描く。px = 0: (0, ±py)・(±py, 0)、px = py: (±px, ±py)、ほか 8 点
.plot
LD HL,(VDPCPX)
LD A,H
OR L
JR NZ,.notaxis
LD DE,(VDPCPY)
CALL .pt                ; (0, py)
CALL .negd
CALL .pt                ; (0, −py)
LD HL,(VDPCPY)
LD DE,0
CALL .pt                ; (py, 0)
CALL .negh
JP .pt                  ; (−py, 0)
.notaxis
LD DE,(VDPCPY)
CALL .quad              ; (±px, ±py)
LD HL,(VDPCPX)
LD DE,(VDPCPY)
OR A
SBC HL,DE
RET Z                   ; px = py なら 4 点だけ
LD HL,(VDPCPY)
LD DE,(VDPCPX)
; (±HL, ±DE) の 4 点 (HL・DE はどちらも 0 でない)
.quad
LD (VDPCA),HL
LD (VDPCB),DE
CALL .pt                ; ( a,  b)
CALL .negh
CALL .pt                ; (−a,  b)
CALL .negd
CALL .pt                ; (−a, −b)
LD HL,(VDPCA)
JP .pt                  ; ( a, −b)
; 中心 + (HL, DE) の点が範囲の中なら描く。HL・DE は変えない
.pt
PUSH HL
PUSH DE
LD BC,(VDPARG2)
ADD HL,BC
EX DE,HL
LD BC,(VDPARG2+2)
ADD HL,BC
EX DE,HL                ; HL = x + dx、DE = y + dy
CALL VDPINXY
JR C,.ptx
LD A,(VDPCC)
LD C,A
CALL VDPPSET
.ptx
POP DE
POP HL
RET
.negh
PUSH DE
EX DE,HL
LD HL,0
OR A
SBC HL,DE
POP DE
RET
.negd
EX DE,HL
CALL .negh
EX DE,HL
RET

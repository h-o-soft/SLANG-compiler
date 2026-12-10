# SLANG 言語仕様書

原典: Oh!X 1988年3月号掲載 / 1990年1月号再掲載 / 1993年9月号再掲載
作: 大貫 信昭

本ドキュメントは原典の仕様を整理し、新コンパイラ実装に必要な情報をまとめたものです。
(※) は原典に記載されていなかった情報（後の記事等で追加）。

---

## 概要

SLANGはC言語風のスタイルを持つ、S-OSオリジナルのプログラミング言語（コンパイラ）。
1パスでオブジェクトを出力し、最適化にも力を入れている。
文法はAlgol系をベースに、BASICやWICSの雰囲気も持つ。

---

## 書式に関する規定

### フリーフォーマット
- 基本的にC言語同様のフリーフォーマット（行の概念なし）
- 例外:
  - `//` コメント: 行末まで
  - `"文字列"`: 2行にまたがれない
  - 配列: 配列名と `[` の間を空白で区切れない
  - 関数: 関数名と `(` の間を空白で区切れない

### コメント
```
// コメント        // から行末まで
/* コメント */     ネスティング不可
(* コメント *)     ネスティング不可
```

### 文括弧（すべて互換）
```
{ }
[ ]
( )
｢ ｣
BEGIN ... END;
```

---

## プリプロセッサ (#コマンド)

```
#INCLUDE ファイル名    別のソースを取り込む（ネスティング不可）
#CHAIN ファイル名      続きのソースを読み込む
#IF 式                 条件付きコンパイル
#ELSE
#ENDIF
```
- `#CHAIN` は、そのファイルへ移って戻らない。同じファイルの `#CHAIN` より後ろ（`#IF` の外も）は読まない（何か書いてあれば warning）。
  `#INCLUDE` で取り込んだファイルの中の `#CHAIN` は、そのファイルの残りを読まないだけで、取り込んだ側は続ける。同じファイルへ 2 度移るとエラー。
  `#CHAIN` で移るのは 64 回まで（超えるとエラー）。
- `#IF` の式で使える CONST は、それより前で値が決まったもの（右辺が式でもよい。値の規則は CONST そのものと同じ）。
  値が決まらないもの（後ろの CONST・ラベル・FLOAT）と知らない名前は 0。
  右辺が同じファイル（同じ `#IF` の中）の `,` か `;` で終わらない CONST（`;` を省いて次の行が `#IF`、右辺が `#IF` の中で切れるなど）は
  値が分からないとし、`#IF` で使うとエラー（`;` を書けば使える）。
- `#IF` の中の `#INCLUDE`・`#CHAIN` は、その `#IF` を書いたファイルの場所から探す。

---

## アドレス宣言

```
ORG 定数式      オブジェクトコードの先頭アドレス
WORK 定数式     変数・配列のワークエリア先頭アドレス
OFFSET 定数式   コード生成時のオフセット
```

スタックの初めの番地は、env に `stack_top` がある環境 (いまは zxn だけ。既定 `$E000`) では、大域の
`CONST __STACKTOP = 定数式;` で変えられる (Next の SLANG IDE と同じ名前・意味。SLANGINIT が `LD SP,__STACKTOP` する)。
値は 0〜65535 の数でなければエラー (`CONST ASM`・CODE の CONST・小数・変数の名前もエラー)。ほかの環境では、ふつうの CONST のまま。

env に `area_start`・`area_end`・`stack_size` がある環境 (いまは zxn だけ。8000H〜FCFFH、1024 バイト) では、slangbuild が組んだ後に、
コード (ORG〜プログラムの終わり)・WORK (WORK〜IY の場所の終わり)・スタック (`__STACKTOP` − 1KB を 16 バイトに切り下げた所〜`__STACKTOP`) が、
どれもその範囲に収まり、互いに重ならないことを調べる (ちょうど接するのは通す。FFFFH を越えて一周するものは拒む)。
Next の SLANG IDE のリンク時の検査と同じで、エラーの文も同じ (コードが範囲を越えたら `Code does not fit`、ほかは `Areas overlap or leave 8000H-FCFFH`)。
FD00H〜FFFFH は IDE の予約域。6000H〜7FFFH (タイルマップなど) は検査の外。`#MODULE` のモジュールと、slangc だけで ASM を作るときは調べない。

env に `norom: true` がある環境 (いまは zxn だけ) では、大域の `CONST __NOROM = 1;` で、ROM を使う部品を ROM を使わない版にする。
zxn では次の 3 つ (ランタイムの `runtime/libzxn_norom.asm` の `名前__NOROM` の断片。
slangc がコード生成の前に、元の断片の中身をそれに差し替える。名前と出力の順は元のまま):
- `PRT` (PRINT など字を出すもの全部): 字の形を ROM の 3D00H でなく、ランタイムの字 (`ZXN_FONT`、32〜127 の 768 バイト。5×7 の字) から描く。
  5EH・60H は ASCII の `^`・`` ` `` (ROM は ↑・£)、7FH は ROM と同じ ©
- `GETC` (INKEY): ROM の KEY_SCAN などを呼ばず、キーのポートを読んで表 (`ZXN_KEYMAP`、120 バイト) で字にする。
  値は ROM の L モード・CAPS LOCK が切れているときと同じ。違う所: 普通のキーの同時押しは最初の 1 つ (ROM は 0)、CAPS と SYMBOL の両方は SYMBOL の表
- `SLANGINIT`: Next のハードウェアの IM 2 にする (ROM の 0038H を使わない)。表は WORK の中の 32 バイト (32 の境目)、
  割り込みは ULA (フレーム) だけで、処理は何もしない (`HALT` を解くだけ)。`ZXN_SETIM2` で自分の IM 2 に替えてよい

値は 0 か 1 の数でなければエラー。0 か、書かなければ、いままでどおり ROM を使う (出力は変わらない)。ほかの環境では、ふつうの CONST のまま。
ROM を使う `GETC` も、字のキーの値は CAPS LOCK が切れているときのもの (ROM の `KEY_CODE` は CAPS LOCK を `(IY+30H)` で見るので、
呼ぶ間だけ IY を 0 のバイトに向ける。前は、そこにある局所の変数しだいで大文字・小文字が変わった)。

env に `features` がある環境 (zxn は `[next]`、素の Spectrum の zxs は `[]`) では、部品の `; @requires 機能` の機能が env に無いと、その部品を使ったときに
エラー (`slangc: error: SPR_MOVE needs ZX Spectrum Next (env zxs)`)。env の `variants` (zxs は `[__NOROM, __ZXS]`) は、`CONST` を書かなくても
いつもその順に `X` を `X名前` に差し替える。zxs は [docs/ZXS.md](ZXS.md)。

zxn のファイルの関数 (`runtime/libzxn_file.asm`、NextZXOS の `RST $08`) の `FREAD(ハンドル, 番地, 数)`・`FWRITE(…)` は、読んだ・書いたバイトの数を返す
(ファイルの終わりは 0)。失敗すると、そこまでの数を返し、直後の `GETREG()` の `^CARRY` が 1 (`^A` はエラーの番号)。
読み終わりは「要求した数が 1 以上で、値が 0、`^CARRY` が 0」。

env に `lowram: true` がある環境 (いまは zxn だけ) では、大域の `CONST __LOWRAM = ページ;` で、0000H〜3FFFH を RAM にする
(0000H〜1FFFH に 8K のページ n、2000H〜3FFFH に n+1)。単独の NEX のためのもの (Next の SLANG IDE の中では使えない)。
- `CONST __NOROM = 1;` も要る (無ければエラー `CONST __LOWRAM needs CONST __NOROM = 1`)。
  値は 0 か 18〜222 の数 (0〜17 は NextZXOS のページ)。ほかはエラー (`CONST __LOWRAM must be 0 or a page from 18 to 222`)。
  0 か、書かなければ、いままでどおり (出力は変わらない)。ほかの環境では、ふつうの CONST のまま。
  1MB の Next はページが少ないので、人に渡すプログラムは 30〜55 (IDE のユーザーのページ) から選ぶとよい。
- 使えるのは **0010H〜3FFFH の 16,368 バイトで、番地を指定した大域の変数と配列だけ** (`ARRAY BYTE MAP[16367]:$0010;`、`VAR X:$0010;`)。
  WORK・コードは置けない (いまどおり 8000H〜FCFFH)。0000H〜000FH はランタイムが使う。初期値の無いものの中身は決まっていない (0 にしない)。
- しくみ: SLANGINIT が NextReg B9H を 0 にし (0000H〜0038H の divMMC の入口を「ROM 3 が見えているときだけ」にする)、MMU0・1 をそのページにし、
  RAM の 0008H に `JP ZXN_LOWRAM_RST8` を置く。ファイルの関数の `RST $08` はそこへ来て、呼ぶ間だけ MMU0・1 を ROM に戻して本当の `RST $08` を呼ぶ。
  確かめたのは NextZXOS 2.10 で起動したとき (CSpect)。
- 決まり (検査はしない):
  - **ファイルの関数に渡す読み書きの先とファイル名は 4000H 以上**。0000H〜3FFFH を渡すと、呼ぶ間は ROM なので黙って届かない。
  - 0000H〜3FFFH の見え方を変えない: MMU0・1 の付け替え (`ZXN_SET_BANK_8K(0 か 1, …)` など)、`ZXN_BANK_SET_ESX`、`ZXN_ULA_SET_SHADOW` と
    7FFDH・DFFDH・1FFDH・EFF7H への書き込み (Next はこれで MMU0・1 を ROM に戻す)、Layer 2 の読み書きの窓を 0000H〜3FFFH に開くこと。
  - `ZXN_SETIM2` で自分の IM 2 にするなら、表と割り込みの処理は 4000H 以上に置き、割り込みの処理から 0000H〜3FFFH を読み書きせず、ファイルの関数を呼ばない。
    割り込みの処理から、ポート 243BH・253BH で NextReg を選んで読み書きもしない (`ZXN_READ_REG`・`ZXN_WRITE_REG`・`ZXN_SET_BANK_8K`・`GETKEY` など。
    包みは呼ぶ前の MMU0・1 をこのポートで読むので、その間に選ぶレジスタが変わると、ほかのレジスタの値を MMU0・1 に戻してしまう)
    (ファイルの関数の間は 0000H〜3FFFH が ROM。包みの関数の番号と、呼ぶ前の MMU0・1 の控えの置き場は 1 つ)。

---

## 型

| 型表記      | サイズ | 説明 |
|------------|--------|------|
| `BYTE`, `!` | 1バイト | 8ビット符号なし整数 |
| `WORD`, `%` | 2バイト | 16ビット符号なし整数（**デフォルト**） |
| `FLOAT`, `%%` | 3バイト | 24ビット浮動小数点 **(※ クロスコンパイラ版拡張)** |

型を省略した場合は **WORD** とみなされる。

### FLOAT型について (クロスコンパイラ版拡張)
- 24ビット浮動小数点（3バイト）
- `%%` プレフィックスで宣言: `VAR %% myFloat;`
- 専用ランタイム関数: `f24add`, `f24sub`, `f24mul`, `f24div`, `f24cmp`, `f24neg`
- 型変換: `i16tof24` (整数→float), `FTOI` (float→整数)
- ローカル変数として確保する場合は3バイト（BYTE/WORDは常に2バイト）
- 定数畳み込み対応（コンパイル時のfloat演算）

#### FLOAT の値を使える所

FLOAT の値（FLOAT のリテラル・定数・変数・配列の要素、FLOAT を返す関数、それらの演算の結果）は、次の所でだけ使える。
整数が混ざったときは、整数を FLOAT に変える（`i16tof24`。符号付き）。

| 使える所 | 例 |
|---|---|
| 四則 `+ - * /`（符号付きの `.*.` `./.` も） | `F * 2`、`I + TWO()` |
| 単項の `-` `+` | `-F` |
| 比較 `== <> < > <= >=`（値は 0/1 の整数） | `F < G`、`W = F > 0.5` |
| `?:` の側 | `C ? F : 1` |
| 代入（代入先の型に変える。整数へは `FTOI`） | `F = 1`、`I = F`、`FA[I] = F`、`MEM[X] = F` |
| FLOAT の変数・要素の `++ -- += -= *= /=` | `F += 0.5` |
| ユーザーの関数の FLOAT の引数・FLOAT の関数の戻り値 | `FX(3)`、`RETURN 2.5` |
| 引数の型の決まったランタイムの関数の引数（下） | `FSIN(1)`、`FPOW(F, 2)`、`FL$(5)` |
| MACHINE の関数の、ただ 1 つの引数（宣言の引数の数も 1。AHL のまま渡る） | `M(F)` |
| 局所の変数の初期値、大域・静的の FLOAT の変数の初期値（下の形だけ） | `VAR FLOAT H = 1.5;` |

ほかの所はエラー:

| エラーになる所 | 代わりの書き方 |
|---|---|
| 条件（IF・WHILE・UNTIL・`?:` の条件・`&&` `\|\|` `NOT` の辺） | `F <> 0.0` と比べる |
| PRINT の数・`HEX4$` など | `FL$(F)` |
| `MOD`・`AND` `OR` `XOR`・`CPL`・シフト・符号付きの比較（`.<.` など）・`HIGH` `LOW` | `FTOI` で整数にする |
| 添字・番地（`A[F]`・`MEM[F]`・`PORT[F]`・`&MEM[F]`） | `FTOI` で整数にする |
| FOR の変数・初期値・終わり | 整数の変数を使う |
| 型のキャスト（`%F` など。キャストは値を変えない） | 代入か `FTOI` |
| MACHINE の関数の引数が 1 つでないとき（渡す数か宣言の数）の FLOAT の引数 | `FTOI` |
| `CODE` の中で作る値（`CODE([F])`） | `FTOI` |

小数部のない FLOAT のリテラル・CONST（`1.0`、`CONST X = 2.0`）は、整数の定数としても読む（`IF 1.0`・`A[1.0]` は整数の 1）。

#### ランタイムの関数の引数

ランタイムの関数は、`; @param_types` の注釈で引数の型が決まる（ユーザーが同じ名前の MACHINE を宣言したときは、その宣言のまま）。
引数の数が違えばエラー。FLOAT の引数へは整数を FLOAT に変え、整数の引数に FLOAT を渡すとエラー。

- FLOAT 1 つ: `FABS` `FACOS` `FACOSH` `FASIN` `FASINH` `FATAN` `FATANH` `FCOS` `FCOSH` `FEXP` `FLOG` `FLOG2` `FLOG10`
  `FPOW2` `FPOW10` `FSIN` `FSINH` `FSQRT` `FTAN` `FTANH` `FTOI`
- FLOAT 2 つ（x を AHL、y を CDE で渡す）: `FPOW(x, y)`（x の y 乗）、`FLOGY(x, y)`（y を底とする x の対数）
- 整数 1 つ: `ITOF` `UTOF`（整数を FLOAT に変える。`UTOF` は符号なし）

#### FLOAT が関わる定数の式

FLOAT が関わる定数の四則演算（`5.0 / 2.0` など）は、FLOAT の値が要る所（FLOAT の代入先への代入の値・FLOAT の引数・`FL$` の値・
FLOAT の局所の変数の初期値・FLOAT の関数の戻り値）では正しい値で畳み込む（2.5）。f24 で正確に表せないもの（`1.0 / 3.0`）は
実行時に計算する。それ以外の所（条件・添字・整数の代入先・CONST）では、整数として畳み込む（`5.0 / 2.0` は 2）。
式はすべて16ビット長で演算を行う。

---

## データ形式

### 定数

| 形式 | 例 | 説明 |
|------|-----|------|
| 10進数 | `1234`, `-5` | 数字の文字列 |
| 16進数 | `$ABCD`, `12ABH`, `0FFFFH` | `$` 接頭辞 または `H` 接尾辞 |
| 2進数 | `111011001010B` | `B` 接尾辞 |
| 文字定数 | `'A'`, `'\N'` | シングルクォート。エスケープ文字使用可 |
| 文字列定数 | `"メッセージ\n"` | 自動的に末尾 `$00` 付加。格納アドレスが値 |
| 記号定数 | `PC` | CONST宣言で定義 |
| `$` | | 次に生成するオブジェクトコードのアドレス |

### 登録済み記号定数
```
FALSE = 0
TRUE  = 1
```

### エスケープ文字

| 表記 | 値 |
|------|------|
| `\\` | `\` |
| `\"` | `"` |
| `\'` | `'` |
| `\N` | `$0D` |
| `\/` | `$0D` |
| `\C` | `$0C` |
| `\R` | `$1C` |
| `\L` | `$1D` |
| `\U` | `$1E` |
| `\D` | `$1F` |
| `\0` | `$00` |

---

## 変数宣言 (VAR)

### 単純変数
```
VAR HENSUU, ABC;
```

### 間接変数（変数としても配列としても使える）
```
VAR BYTE POINT[], %KANSETU[], FLOAT FP[];
```
間接変数の値をアドレスとしてメモリをアクセスする。
型省略時はWORD。FLOAT 指定時はアクセス単位が 3 バイトになり、
整数値の代入では自動的に `i16tof24` 変換が挿入される (クロスコンパイラ版拡張)。

```
VAR FLOAT FP[];
ARRAY FLOAT BUF[5];
MAIN() BEGIN
  FP = &BUF[0];
  FP[0] = 1.5;
  FP[1] = 7;            (* 整数→FLOAT 自動変換 *)
  PRINT(FL$(FP[0]));
END;
```

### アドレス指定
```
VAR XY:$C000, BYTE Z[]:$D000;
```
番地は、その場で値が決まる式（定数・CONST の名前とその式）か、アセンブラのラベルの式（ARRAY の番地と同じ）。
VAR の番地の式で使える名前は、`#ASM` のラベルと SLANG の大域の名前（変数・配列・CONST・関数・CODE の本体のある MACHINE）。
番地だけの MACHINE（`MACHINE F(0):$1234`）・ランタイムの名前・SLANG の文のラベル（`LBL:`）は使えない（エラー。クロスコンパイラ版）。
`VAR X:LBL = 7;` のように番地と初期値を両方書ける（初期値は起動時に代入する）。

### 初期化（大域・静的宣言のみ）
```
VAR A=0, B=3, C[]=$C000;
```
間接変数（`C[]`）の初期値は、変数そのもの（指す番地）の値。大きさのある配列の初期値は `{…}` の並びで書く（`= 式` はエラー）。
クロスコンパイラ版では、大域・静的の変数の初期値と間接変数の初期値は、その場で決まる整数の定数（リテラル・CONST・その式）だけ。
FLOAT を使う式・変数やラベル（`&Y` など）を使う式はエラー。
大域・静的の FLOAT の変数の初期値は、FLOAT のリテラル（前に `-` が 1 つあってもよい）・FLOAT の CONST・整数の定数の式
（符号付きで FLOAT にする。`40000` は -25536.0）・FLOAT が関わる定数の四則演算で値の決まるもの（`2.0 * 3`）だけ。
ほか（`1.5 + 2.5` のような小数どうしの式、変数）はエラー（MAIN の頭で代入する）。
単純変数の `{…}` の初期値もエラー。
初期化はコンパイル時のみ行われ、実行時には行われない。
初期値を持つ変数はWORK宣言に関わらずオブジェクトコード中に埋め込まれる。

### 二次元間接変数 (※)
```
VAR F[][15];
```

---

## 配列宣言 (ARRAY)

### 基本
```
ARRAY BYTE ABUF[5], WORD C[3], FLOAT FA[3];
```
**定数式+1個分** の配列が確保される（`ARRAY BYTE BUFF[10]` → BUFF[0]～BUFF[10] の11個）。
添字省略時は0とみなされ、1個分確保。型省略時はWORD。
FLOAT 配列は 1 要素あたり 3 バイト (mantissa 2byte + exponent 1byte) を確保する。

### 二次元配列
```
ARRAY BYTE ABC[5][3];
```

### アドレス指定
```
ARRAY ABC[10]:$C000;
ARRAY ABC[]:$C000;     // 添字省略可
```

### 初期化 ({CODEリスト})
```
ARRAY BYTE DT[4]={0, 1, 2, 3, 4};
```
初期値が足りない場合は0で埋められる。多すぎる場合はエラー。

### FLOAT 配列の初期化 (クロスコンパイラ版拡張)
```
CONST PI = 3.14;
ARRAY FLOAT FA[3] = {1.5, 2.5, 3.5};
ARRAY FLOAT FB[3] = {1, 2, 3};           (* 整数→FLOAT 自動変換 *)
ARRAY FLOAT FC[2] = {PI, PI / 2.0};      (* CONST 参照 + FLOAT 定数式 *)
```
要素は全て FLOAT (3バイト) として展開される。足りない分は 0.0 で埋められる。
`%` (BYTE/WORD キャスト) を FLOAT 配列のトップレベル要素に書くのは禁止
(混在を防ぐため。式の内部に含まれる形 (`(%5) + 1.0` 等) は許容)。

---

## CONST宣言

```
CONST PC=$8001, MZ=2000;
```
静的宣言と局所宣言の差異はなく、どちらも局所的な記号定数の宣言となる。

クロスコンパイラ版では、関数の中の CONST に次の制限がある (どれも、はっきりエラーになる)。

- 値は、宣言したその場で決まる整数か FLOAT の定数だけ (リテラル、それより前の大域・局所の CONST、その式)。
  ラベル・変数のアドレスや、後ろで宣言する定数は使えない。
- 大域の名前 (関数・VAR・ARRAY・CONST・MACHINE。ファイルのどこで宣言したものでも) と同じ名前は使えない
  (仕様では局所的な名前が優先されるが、隠すことは受け付けない)。引数や、同じ関数の VAR・ARRAY と同じ名前も使えない。
- 宣言より前では使えない。代入・`++`・`--`・FOR の制御変数・`&`・添字 (`K[0]`) には使えない。
- `#IF` の条件には使えない (`#IF` はファイル全体に効くので、ほかの関数の `#IF` を変えてしまうため)。
- CODE ブロックの CONST (`CONST T = [1, 2];`) と `CONST ASM` は、関数の中には書けない。MACHINE の CODE 定義の
  静的宣言にも書けない。C の出力 (c64 の env) では、関数の中の CONST は使えない。

### CONST ASM (大域宣言のみ)

```
CONST ASM _CHIP_VVRAMW_MAX = 42;
CONST ASM _CHIP_VVRAMH_MAX = 28;
```

通常の CONST に加えて ASM のキーワードを付けると、コンパイラが出力 ASM
ソース中に `EQU` 疑似命令として定数値を書き出す。ライブラリ内の `#ASM`
ブロックや MACHINE 実装から同名ラベルとして参照できるようになるため、
ライブラリが提供するパラメータ (例えばバッファ最大サイズ) を、ユーザー側
SLANG ソースの CONST ASM で `#include` より前に再定義することで上書き
できる。

```
// ユーザーコード
CONST _CHIP_VVRAM_OVERRIDE = 1;
CONST ASM _CHIP_VVRAMW_MAX = 50;
CONST ASM _CHIP_VVRAMH_MAX = 30;
#include CHIPLIB.LIB

// ライブラリ側 (概念図)
#IF (_CHIP_VVRAM_OVERRIDE != 1)
CONST ASM _CHIP_VVRAMW_MAX = 42;
CONST ASM _CHIP_VVRAMH_MAX = 28;
#ENDIF
```

値はコンパイル時定数でなければならない (リテラル、既定義 CONST の式など)。

---

## MACHINE宣言（大域宣言のみ）

```
MACHINE MSUB(2):$C000;     // 外部サブルーチン、引数2個
MACHINE MON(0):$1F8E;      // 引数なし
MACHINE PRINTF();           // 引数数省略（スタック渡し、HLに引数数）
```

クロスコンパイラ版:
- 呼び出しの引数の数は、宣言の数と同じでなければエラー（組み込みの関数 `BEEP`〜`CALL` も）。
- 引数の数の省略（スタック渡し・HL に引数の数）は未対応。省略した宣言（`MACHINE P();`・`MACHINE P:$1234;`）は引数 0 として扱い、
  引数を渡すとエラー。

MACHINE の CODE の定義（本体を機械語のバイトで書く MACHINE）は、`F(引数の数)[CODE(...);]` と、引数 0 の `F()[CODE(...);]`
（`F() BEGIN CODE(...); END;` も同じ。戻り値の型は書かないか `:WORD`）。CODE の項の定数はバイトになる（`CODE(OP)` は `DB OP`）。
本体が CODE だけで、引数の名前か `:BYTE`・`:FLOAT` の戻り値の型を書くとエラー（ふつうの関数にするなら、CODE の前に文を書く）。

---

## 名前の有効範囲

- **局所的な名前**: 静的/局所宣言、仮引数、ラベル → 関数内のみ有効
- **大域的な名前**: 関数名、大域宣言 → プログラム全体で有効（宣言以後）
- 同名の場合、局所的な名前が優先
- クロスコンパイラ版: 大域の CONST（`CONST T = [1, 2]` の CODE の並びの CONST も）と同じ名前の引数・局所変数・静的変数は、
  関数の中ではその変数（定数として畳み込まない）。その変数の名前は、宣言の式（配列の大きさ・番地・初期値の項・CODE の定義の項）
  には使えない（エラー）。
- `TRUE`・`FALSE` は、変数・配列・引数の名前にできない（式の中では、いつも 1・0）。

---

## 宣言の種類

| 種類 | メモリ割当 | 使用可能な機能 |
|------|-----------|--------------|
| 大域宣言 | 静的 | アドレス指定、初期化、MACHINE宣言 |
| 静的宣言 | 静的 | アドレス指定、初期化 |
| 局所宣言 | 動的 | **240バイト以内**。アドレス指定・初期化不可 |

---

## 関数

### 関数定義
```
SUB(X, Y)
  VAR I;            (* 静的宣言 *)
  BEGIN
    VAR L;          (* 局所宣言 *)
    I = X + Y;
    RETURN(I);
  END;
```

関数の入口のラベルは、ふつうは関数名そのまま。ただし、アセンブラ (AILZ80ASM) がラベルに使えない名前
(Z80 の命令・レジスタ・条件の名前 (`ADD`・`F`・`H`・`NZ` など)、`EQU`、`ABH` のように 16 進数に読めるもの) の関数は、
ラベルが `_F_<名前>` になる (`ADD` → `_F_ADD`)。`#ASM` から呼ぶときは、その名前で書く。
付け替えたラベルが、ほかの関数・MACHINE のラベルや `CONST ASM` の名前とぶつかるときはエラー。
`CONST ASM` の名前は付け替えられないので、アセンブラが使えない名前ならエラー。

`#ASM` からランタイムの関数を呼ぶとき、その関数がプログラムに入るのは、関数の中の `#ASM` の、大文字の `CALL 名前` の行で呼んだものだけ。
関数の外 (トップレベル) の `#ASM` の `CALL` では入らない (ほかで入らなければアセンブルのエラー)。
トップレベルの `#ASM` で使うランタイムの関数は、その `#ASM` の中に `; @calls 名前` の行を書いて求める (クロスコンパイラ版拡張。
ランタイムの `.asm` の `@calls` と同じ書き方)。

```
#ASM
; @calls MULHLDE
MYFUNC:
	call MULHLDE
	ret
#END
```

- 行の頭 (前は空白だけ) の `;` の後に `@calls` (大文字・小文字は問わない) と、`,` で区切った名前を書く (`;@calls MULHLDE, MODHLDE` も同じ)。
  命令の後ろの注釈 (`ld a,b ; @calls X`) は読まない
- 書いた名前は、本体の SLANG からその関数を呼んだのと同じに扱う (その関数が `@calls` で使う関数も入る。`#MODULE` との分け方も同じ)
- 名前は、ランタイムの関数の名前か別名を、名前空間を付けずに書く。次の名前は、警告
  (`; @calls 名前 is ignored: 理由`) を出して無視する (ただの注釈のまま。組み立ては止まらない)
  - その env のランタイムに無い名前 (名前空間つきの名前も)
  - 別名や `@calls` をたどった先の関数が出すラベル (関数の名前・`名前_INITIALIZE`・`@works` のラベル・本体の中のラベル) に、
    本体の ASM に出る利用者の関数 (本体の関数と、本体が呼ぶ `#MODULE` の関数) と同じ名前があるもの (入れるとラベルが 2 つになる)。
    `@lib` の関数の名前・ワーク・本体の中のラベルは名前空間の中に出るので、当たらない (初期化の中のラベルは外に出るので調べる)
  - プログラムの入口 (`SLANGINIT` とその版) と、env の差し替え用の版 (`PRT__NOROM` のような `名前__版`)。
    別名や `@calls` をたどって届くときも同じ
  - `ZXN_MODULE` と、`@calls` をたどると `ZXN_MODULE` に届く関数 (`ZXN_MODULE(n)` は SLANG から呼ぶ)
- 書いた名前そのもの (別名なら、そのランタイムの関数の名前) が、本体の ASM に出る利用者の関数と同じ名前なら、エラー
  (`@lib` の関数は除く。`#ASM` からは `名前空間.名前` で呼ぶので、利用者の関数とは分かれる)
  (無視すると、その `#ASM` の `CALL` が黙って利用者の関数を呼ぶため)。
  同梱のライブラリを取り込むときは、本体の関数に `MULHLDE` の名前を使えない
- 関数の中の `#ASM` の `; @calls` は読まない (ただの注釈)。SLANG の `#IF` で外れた `#ASM` も読まない。
  アセンブラの `#if`・`MACRO` の中に書いた行は読む (アセンブラが組むかどうかは見ない)
- 同じ名前のラベルを `#ASM` で自分で決めていると、アセンブルで同名のラベルのエラーになる
- 前からのプログラムとの違い: トップレベルの `#ASM` に、この形の注釈がすでにあり、名前がランタイムの関数のときは、そのランタイムが入る。
  プログラムが大きくなるほか、その関数に初期化 (`@init_code`) があれば起動のときに動き (`RND` なら種を決める)、
  `RESIDENT` のモジュールがその関数を本体のものに切り替える。その名前の関数を利用者が書いていれば、上のとおりエラーになる

同梱の `TILELIB.LIB`・`CHIPLIB.LIB` は、この書き方でランタイムの `MULHLDE` を使う。

### 引数の型指定 (クロスコンパイラ版拡張)
仮引数に型を指定できる。指定しない場合は `WORD` として扱われる (既存互換)。

```
SUB(WORD A, FLOAT B, BYTE C)         (* 各引数の型を明示 *)
  BEGIN
    ...
  END;
```

- `WORD` (デフォルト): 2バイト、(IY+offset) に2バイト格納
- `FLOAT` (`%%`): 3バイト、(IY+offset) に3バイト格納 (mantissa 2byte + exponent 1byte)
- `BYTE` (`!`): 現状は WORD と同じ2バイト確保

呼び出し側は仮引数の型に応じて値を渡す:
```
SUB(10, 1.5, 0)   (* 第1: WORD整数, 第2: FLOAT, 第3: BYTE/WORD *)
```

### 戻り値の型指定 (クロスコンパイラ版拡張)
関数名の直後に `:型` を書くと戻り値の型を指定できる。指定しない場合は `WORD` (既存互換)。

```
FX:FLOAT(FLOAT X)
  BEGIN
    RETURN X * X;
  END;

VAR FLOAT R;
MAIN()
  BEGIN
    R = FX(2.5);   (* 6.25 *)
  END;
```

- `FX:FLOAT(...)`: FLOAT を返す
- `FX:WORD(...)` または `FX(...)`: WORD を返す (デフォルト)
- 戻り値型が `FLOAT` の関数は **AHL レジスタ** で値を返す (A=exponent, HL=mantissa)
- 戻り値型が `WORD` の関数は従来通り **HL レジスタ** で値を返す

### 暗黙の型変換
関数引数および戻り値で、整数 (WORD/BYTE) → FLOAT への自動変換が入る (`i16tof24` 挿入)。
逆方向 (FLOAT → WORD) はコンパイルエラー。明示的に `FTOI` で変換する必要がある。

引数は呼ぶ側が `(IY+$70)` から順に書くので、引数の大きさの合計は 16 バイトまで (BYTE・WORD・配列は 2、FLOAT は 3。
`FLOAT` 4 つと `WORD` 2 つで 16)。越えると関数の定義がエラーになる。

```
FX:FLOAT(FLOAT X) BEGIN RETURN X * 2.0; END;
MAIN() BEGIN
  R = FX(3);          (* 整数 3 が自動的に FLOAT 3.0 に変換される *)
  R = FX(FTOI(2.5));  (* 明示的な FLOAT→WORD は FTOI で *)
END;
```

### 引数個数チェック
関数の仮引数の個数と、呼び出し側の実引数の個数が一致しない場合はコンパイルエラー。
(型指定なし関数の場合は型情報がないため個数チェックも行わない = 既存互換)

### MACHINE 関数の戻り値型 (現状制限)
MACHINE 関数 (`FOO:アドレス(N);` 形式) には戻り値型を指定できない (常に WORD)。
`FOO:FLOAT(2);` のように書くとコンパイルエラーになる。

### 関数の返値
- `RETURN(式);` で返す
- `END(式);` で関数定義の末尾で返す
- 関数から戻ったときの値 (戻り値型に応じて HL または AHL) が関数の値

### MAIN関数
プログラムには必ず `MAIN()` 関数が必要。実行 = MAIN()の実行。
MAIN()の定義位置は任意。

---

## 関数コールの実際（呼出規約）

### IYレジスタによるローカル変数管理

```
引数ワーク:   (IY+$70) ～ (IY+$7F)   最大8個
動的変数:     (IY+$00) ～ (IY+$6F)   最大240バイト
```

#### 引数渡し（ユーザー関数）
WORD 引数の場合 (2バイト):
```asm
LD   HL,(VARA)
LD   (IY+$70),L
LD   (IY+$71),H     ; 第1引数
LD   HL,(VARB)
LD   (IY+$72),L
LD   (IY+$73),H     ; 第2引数
CALL SUB
```

FLOAT 引数の場合 (3バイト)、`PUSH AF + PUSH HL` で AHL 値をスタックに退避し、
呼び出し側で IY+offset に書き込む:
```asm
; FX(2.5) — 第1引数 FLOAT
LD   HL,$4000      ; mantissa
LD   A,$40         ; exponent
PUSH AF
PUSH HL
; CALL 直前で POP HL → IY+$70..$71 (mantissa)、POP AF → IY+$72 (exponent)
CALL FX
```

BYTE/WORD/FLOAT 引数を混在させた場合、各引数のサイズに応じて IY+offset の格納位置と
バイト数が決まる (FLOAT は 3 バイト、それ以外は 2 バイト)。

#### 関数プロローグ/エピローグ
動的変数がある場合:
```asm
; プロローグ
PUSH IY
LD   BC, n      ; n = 動的変数の合計バイト数
ADD  IY, BC
; エピローグ
POP  IY
```

#### 動的変数のアドレス例
```
SUB(I, J)         ; 仮引数
  VAR K;          ; 静的宣言（静的メモリ）
  BEGIN
    VAR L;        ; 局所宣言（動的）
```
動的変数は I, J, L の3個:
```
I: (IY+$6A), (IY+$6B)   ← 実引数の値で初期化
J: (IY+$6C), (IY+$6D)   ← 実引数の値で初期化
L: (IY+$6E), (IY+$6F)   ← 不定
```

### MACHINE関数の引数渡し

| 引数数 | 渡し方 |
|--------|--------|
| 0個 | CALLのみ |
| 1個 | HL |
| 2個 | HL, DE |
| 3個 | HL, DE, BC |
| 4個以上 | スタックに積んでCALL |
| 省略 | スタックに積み、HLに引数の数を代入してCALL（クロスコンパイラ版は未対応。引数を渡すとエラー） |

---

## 演算子

### 算術演算子
```
+  -  *  /  MOD        （符号なし）
+(単項)  -(単項)
```

### ピリオド演算子（符号付き）
```
.*.  ./.  .MOD.  .<<.  .>>.  .<=.  .>=.  .<.  .>.
```

### ビット演算子
```
AND  OR  XOR  CPL
<<  >>
HIGH  LOW
```

シフト (`<<`・`>>`・`.<<.`・`.>>.`) の回数は、下 4 ビットだけを見る (16 回は 0 回、17 回は 1 回と同じ)。
`>>` は符号なし (左から 0 が入る)。

定数どうしの計算をコンパイル時に済ませるときも、実行時と同じ値にする。`/`・`MOD`・`>>` は、負の定数を
16 ビットに切ってから符号なしで計算する (`-7 / 2` は `$FFF9 / 2` で `$7FFC`、`-2 >> 1` は `$7FFF`)。

### 論理演算子
```
NOT    （論理否定、真=1/偽=0）
```

### 関係演算子（真=1、偽=0）
```
==  <>  !=  >  >=  <  <=
```

### 代入演算子
```
=
```
代入先（`=`・複合代入・`++` `--`）は、変数・配列の要素・`MEM[ ]` `MEMW[ ]` `SOS[ ]` `SOSW[ ]` `PORT[ ]` `PORTW[ ]`・間接変数の要素
だけ（クロスコンパイラ版。ほかの式・CONST・関数の名前はエラー）。`MEM[ ]` などと間接変数の添字は 1 つ。

### その他
```
++  --    インクリメント/デクリメント（前置・後置）
&         アドレス演算子
?:        三項演算子
,         カンマ演算子
```
- 後置の `++` `--` の値は、足す前・引く前の値。前置の値は、足した後・引いた後の値（配列の要素・間接変数・`MEM[ ]` でも同じ）。
- FLOAT の変数・配列の要素の `++` `--`・`+=` `-=` `*=` `/=` は、`F = F + 1`・`F = F op 値` と同じ（FLOAT の四則演算）。
  FLOAT の後置の `++` `--` の値は使えない（エラー。文として書くか、前置にする）。
- `?:` は、どちらかの側が FLOAT なら FLOAT の値（もう片方を FLOAT に変える）。
- 代入式（`=`・`+=` など）の値は、代入先に書いた値（代入先の型に変えたもの）。BYTE の代入先では、上位を切る前の値。
- 比較（`==` `<` など）の値は、辺が FLOAT でも 0/1 の整数。
- 式の中の副作用（代入・`++`・関数の呼び出し）と、同じ式のほかの辺の読み取りの順は決めない（C 言語と同じ）。
- `++` `--`・複合代入は、代入先の番地（配列の添字など）を、読むときと書くときの 2 回計算する（クロスコンパイラ版）。
  そのため、代入先の添字に副作用のある式（`++`・`--`・代入・関数の呼び出し・`PORT` の読み取り）を書いたもの（`T[I++]++`・`T[I++] += 1`）と、
  代入先の添字・番地が変数を読むときに、複合代入の右辺に代入・`++`・`--` を書いたもの（`T[I] += (I = I + 1)`・`T[I] += (MEMW[&I] = 1)`）はエラー。

### 演算の優先順位（上が高い）
```
1.  ( ) [ ]
2.  ++ -- &
3.  + - HIGH LOW NOT CPL    （すべて単項）
4.  * / MOD << >> .*. ./. .MOD. .<<. .>>.
5.  + -
6.  == <> != <= >= < > .<=. .>=. .<. .>.
7.  AND OR XOR
8.  ? :
9.  =
10. ,
```

**注意**: 原典の優先順位では `AND OR XOR` が関係演算子より低い。
`&&` `||` は原典の仕様書には記載されていない（後の拡張と思われる）。

---

## 文

### IF文
```
IF 式 [THEN] 文1 [ELSE 文2] [ENDIF;]
```
- `ELSE IF` は `ELSEIF` または `EF` とも書ける
- THEN, ENDIF は省略可

### FOR文
```
FOR 変数名 = 式1 TO|DOWNTO 式2 [DO] 文 [NEXT;]
```
- **まず文を実行してから、終値の判定を行う**（do-while型）
- 式1と式2の間に0をはさむ場合、1回で終了

### WHILE文
```
WHILE 式 [DO] 文 [WEND;]
```

### REPEAT文
```
REPEAT 文 UNTIL 式;
```

### LOOP文 (※)
```
LOOP 文;
```
永久ループ。

### CASE文
```
CASE 式0 [OF] {
  定数式1 [:] 文1
  定数式1 TO 定数式2 [:] 文1    ← 範囲指定
  定数式1, 定数式2, 定数式3 [:] 文1  ← 複数値
  OTHERS [:] 文
}
```
上から順に比較。一致したら実行してCASE文を脱出。

### EXIT文
```
EXIT;                    ループから脱出（C言語のbreak）
EXIT TO ラベル名;        ラベルにジャンプ（あと戻り不可）
EXIT(式);               （※）式の値の数だけループを抜ける
```
- `EXIT(式)` の式は、その場で値が決まる定数（1 以上）。`EXIT;` は `EXIT(1)` と同じ。
  定数でないもの・0 以下・囲むループの数より大きいものはエラー（クロスコンパイラ版）。
- CASE はループではない。CASE の中の `EXIT` は、CASE を囲むループを抜ける（`EXIT(式)` の段にも CASE を数えない）。
  ループの外の `EXIT` はエラー。

### CONTINUE文
仕様書に明示的記載なし（後の拡張と思われる）。クロスコンパイラ版では、いちばん内側のループの次の回へ進む。
行き先は、FOR は制御変数を足す所、WHILE は条件、REPEAT は UNTIL の条件（C 言語の do-while と同じ）、LOOP は本体の頭。
EXIT と同じく CASE は数えない（CASE の中の `CONTINUE` は、CASE を囲むループに効く）。ループの外の `CONTINUE` はエラー。

### RETURN文
```
RETURN;
RETURN(式);
```

### GOTO文
```
GOTO ラベル名;
```
EXIT TOと違い、ジャンプ先に制限なし。

---

## システム配列

| 名前 | 説明 |
|------|------|
| `MEM[式]` | メモリを1バイト単位でアクセス |
| `MEMW[式]` | メモリを2バイト単位でアクセス |
| `PORT[式]` | I/Oポートを1バイト単位でアクセス |
| `PORTW[式]` | I/Oポートを2バイト単位でアクセス |
| `SOS[式]` | S-OS特殊ワークを1バイト単位でアクセス |
| `SOSW[式]` | S-OS特殊ワークを2バイト単位でアクセス |

---

## 登録済み変数

| 名前 | 説明 |
|------|------|
| `^A` | Aレジスタ。CALL/GETREG関数で使用 |
| `^BC`, `^DE`, `^HL` | 各レジスタペア |
| `^IX`, `^IY` | インデックスレジスタ |
| `^AF` | AFレジスタ |
| `^SP` | スタックポインタ |
| `^CARRY`, `^CY` | CYフラグ（1 or 0） |
| `^ZERO` | Zフラグ（1 or 0） |
| `@KBUFF` | キー入力用バッファのアドレス |

---

## システム関数（CODE / PRINT）

### CODE関数
直接データをオブジェクトに落とす。式中で使用可。

#### CODEリスト項目
| 形式 | 説明 |
|------|------|
| `"文字列"` | 文字列をそのまま出力（末尾$00なし） |
| `[式]` | 式の値をHLに代入するコード |
| `<ラベル名>` | ラベルのアドレスを2バイトで出力 |
| `型, 定数式` | 型に応じて1or2バイトで出力。型省略時は1バイト |

### PRINT関数

| 書式項 | 説明 |
|--------|------|
| `"文字列"` | 文字列をそのまま出力 |
| `/` | 改行 |
| `値` | 10進左詰め出力 |
| `FORM$(値, n)` | 10進n桁右詰め |
| `DECI$(値)` | 10進5桁右詰め |
| `%(値)` / `PN$(値)` | 符号付き10進左詰め |
| `HEX2$(値)` | 16進2桁 |
| `HEX4$(値)` | 16進4桁 |
| `MSG$(値)` | アドレスから$0Dの直前までASCII出力 |
| `MSX$(値)` / `!(値)` | アドレスから$00の直前までASCII出力 |
| `STR$(値, n)` | 値のキャラクタをn個出力 |
| `CHR$(n)` | 上位・下位バイトの順にASCII出力 |
| `SPC$(n)` | 空白をn個出力 |
| `CR$(n)` | 改行をn個出力 |
| `TAB$(n)` | カーソルをn回右移動 |

---

## 登録済み基本関数

| 関数 | 説明 |
|------|------|
| `BEEP()` | BEEP音 |
| `STOP()` | 実行終了 |
| `LOCATE(X, Y)` | カーソル移動 |
| `INKEY(n)` | キー入力（n=0: GETKY, n=1: FLGET, 他: INKEY） |
| `INPUT()` | 数値入力 |
| `GETL(addr)` | 1行入力 |
| `GETLIN(addr, len)` | 長さ指定1行入力 |
| `LINPUT(addr, len)` | カーソル以降読み込み |
| `WIDTH(n)` | 画面モード切替 |
| `SCREEN(X, Y)` | 画面キャラクタ読み出し |
| `PRMODE(n)` | PRINT出力先切替 |
| `BIT(val, n)` | 第nビット取得 |
| `SET(val, n)` | 第nビットを1に |
| `RESET(val, n)` | 第nビットを0に |
| `ABS(n)` | 絶対値（符号付きとみなす） |
| `SEX(n)` | 符号拡張（1バイト→2バイト） |
| `SGN(n)` | 符号判定（正:1, 零:0, 負:-1） |
| `RND(n)` | 0～n-1の乱数 |
| `VTOS(val, buff)` | 数値→文字列変換（buff 6バイト必要） |
| `GETREG()` | 全レジスタ値を登録済み変数に代入 |
| `CALL(addr)` | レジスタ設定してコール |

### LSX-Dodgers 系の env のファイルの関数 (lsx・x1・msx2・msxlsx)

msx2・msxlsx では、`FOPEN` などは MSX-DOS2・Nextor の上でハンドル、ほかの DOS の上で FCB を使い、`FSEEK` の起点 2 (終わりから) は「終わり + offset (符号付き)」です (README の msx2 の節)。下の `FDELETE`・`FRENAME`・`FFIRST`・`FNEXT` は、どの env でも同じ FCB の形です。

`FOPEN`・`FCLOSE`・`FREAD`・`FWRITE`・`FGETC`・`FPUTC`・`FSEEK` のほかに、名前を消す・変える関数と、フォルダの一覧を取る関数がある。名前は `"B:NAME.EXT"` の形 (ドライブは省ける)。

| 関数 | 戻り値 | 説明 |
|------|--------|------|
| `FDELETE(name)` | 0 / 255 | ファイルを消す。無い・消せないときは 255 |
| `FRENAME(old, new)` | 0 / 255 | 名前を変える。無い・変えられないときは 255。new にドライブを書くなら old と同じドライブ (違えば 255) |
| `FFIRST(buf)` | 0 / `$FFFF` | 今のドライブの今のフォルダの最初の項目を、buf (32 バイト) に写す。無ければ `$FFFF` |
| `FNEXT(buf)` | 0 / `$FFFF` | `FFIRST` の続きの項目を buf に写す。もう無ければ `$FFFF` |

- `FDELETE`・`FRENAME` の名前は「ドライブ (`A:`〜`H:`、省ける) + 1〜8 文字 + (`.` + 0〜3 文字)」。`*`・`?`・空白と、LSX が名前に使えない文字 (`+` `,` `/` `:` `;` `=` `\`) を含む名前、長すぎる名前、`.` が 2 つある名前、空の名前は、何もしないで 255 を返す (まとめて消す・8.3 に詰めて別のファイルを消すことはしない)。半角の英小文字は大文字として扱う。制御文字 (改行を含む) と、全角の文字を含む名前も 255 (使える `$80` 以上の文字は半角のカナだけ。`FOPEN` は全角の文字の 2 バイト目も大文字にしてしまうので、同じ名前が別のファイルを指さないよう、消す・変える側では全角を断る)。
- `FDELETE`・`FRENAME` は、消す・変える前にディスクの緩衝を書き出す (BDOS `$5F`)。LSX が持っている検索の結果の写しを捨てて、ディスクの項目そのものを書き換えるため。消した・変えた後にも書き出すので、戻ったときにはディスクに書いてある。書けなかったとき (書き込み禁止など) は、LSX のディスクの誤りの扱い (画面に出る) になる。
- `FRENAME` の new と同じ名前のファイルやフォルダが、隠し・システムのものも含めてあれば 255。
- 開いているファイルを消す・名前を変えることは止めない。開いているファイルには使わないこと。
- buf に写るのは MSX-DOS の形のディレクトリの項目 (名前 8 バイト・拡張子 3 バイト・属性 1 バイト …)。フォルダ (属性 `$10`) と隠し・システムのファイルも出る (ボリュームラベルは出ない)。x1native_hufs の `FFIRST`/`FNEXT` (Hu-BASIC の形の項目) とは並びが違う。
- `FFIRST` と `FNEXT` の間に、ほかのファイルの関数を呼ばないこと (一覧の続きが保たれない)。
- `FFIRST`・`FNEXT` は、戻る前に DTA を既定の `$0080` に戻す (LSX-Dodgers には今の DTA を読む呼び出しが無いので、前の値には戻せない)。`#ASM` で BDOS を直に呼ぶときは、自分で DTA を設定してから呼ぶこと。

---

## 制限事項

| 項目 | 制限 |
|------|------|
| 動的局所域 | 1関数240バイト |
| 引数ワーク | 最大8個 |
| ループネスト | 16レベル |
| 行長 | 255文字 |
| 名前長 | 32文字 |
| #INCLUDEネスト | 8レベル |

---

## 新コンパイラでの拡張点（原典との差異）

以下は新コンパイラ (クロスコンパイラ版) で追加された機能:

- `FLOAT` (`%%`) 型: 浮動小数点演算
- `&&`, `||`: 論理AND/OR演算子
- `CONTINUE` 文
- `LOOP` 文
- `EXIT(式)`: 多重ループ脱出
- `+=`, `-=`, `*=`, `/=`: 複合代入演算子
- マルチプラットフォーム対応（MSX, X1, PC-8001, PC-8801, ZX Next, VGS0等）
- ランタイムライブラリシステム
- モジュールシステム (`#MODULE`)
- プリプロセッサ定数 `ENV_TYPE` / `OS_TYPE`（`#IF` 条件式で環境判定可能）

---

## MODULE / オーバーレイ機能

`#MODULE` 指定により、同一アドレス空間で動的に切り替えて使用する
モジュール (オーバーレイ) を分割出力できる。

```slang
#MODULE $8000              /* Local モード (省略時、後述) */
    VAR X;
    SUB() BEGIN ... END;
#END
```

### 出力ファイル

`slangc` が直接モジュール単位の ASM を出力する:

```
slangc source.SL
  → source.ASM         (メイン部)
  → source._m0.ASM     (モジュール 0)
  → source._m1.ASM     (モジュール 1)
  → source.inc         (共有シンボル定義、各 ASM が INCLUDE)
```

全モジュールを 1 パスでコンパイルし、シンボルテーブルを共有する。
実行ファイル (.bin) を作るには `slangbuild` driver を使う (後述「slangbuild
driver」節)。

---

### モジュール専用ワークエリア

`#MODULE` 直下で宣言された `VAR` / `ARRAY` は **モジュール私有のワーク
エリア `__WORK_M<N>__`** に配置され、メイン側 `__WORK__` とは物理的に
独立した領域になる。これにより複数モジュールを同じメモリ範囲に swap
しても、各モジュールの変数が干渉しない (= 本来のオーバーレイ動作)。

- モジュール私有変数の ASM ラベルは **`_V_M<N>_<NAME>`** (例: module 0 の
  `X` → `_V_M0_X`)。メイン側 `.inc` には出力されない
- 関数定義 / `MACHINE` / `CONST` は従来どおり **global** に登録 (main から
  module の関数を呼ぶ既存運用を維持)
- モジュール内関数から、メイン側 global 変数と自モジュール私有変数の
  両方を参照できる。同名の場合は自モジュール私有側が優先
- モジュール内関数本体の **インライン `#ASM`** は従来どおり使用可能
- モジュールから、本体で決まる名前も使える: レジスタ (`^HL`、`GETREG()` の後の `^CARRY` など)、
  ラベルの式に置いた VAR・ARRAY (`VAR X:LABEL` の `LABEL` が本体の `#ASM` のラベルでもよい)
- モジュールの `#ASM` から、本体の (関数の外の) `#ASM` のラベルを使える。拾うのは、行の頭に `名前:` か
  `名前 EQU` と書いたものだけ (前の空白はよい。ほかの書き方はアセンブルのエラー)。モジュールの `#ASM` が同じ名前を
  行の頭で決めていれば、モジュールの中ではそちら

#### `WORK` ディレクティブ (module 内)

`#MODULE` 内で `WORK <定数式>` を書くと、そのモジュール専用ワークの
ORG を明示できる:

```slang
#MODULE $8000
    WORK $9000          /* __WORK_M0__ を $9000 に配置 */
    VAR X;
    ARRAY BYTE BUF[16];
    SUB()
    BEGIN
        X = 1;
        BUF[0] = $42;
    END;
#END
```

省略時はモジュール私有ワークが overlay コードの末尾に連続配置される。
アドレスには定数式が使える (`CONST WA = $9000; WORK WA` など)。
メイン側のトップレベル `WORK` も同様に定数式対応。

#### モジュール直下での制約

以下はモジュール直下 (`#MODULE ... #END` のトップレベル) では
**コンパイルエラー** となる:

- 初期値付き `VAR X = 10;` / `ARRAY BYTE A[] = {1,2,3};`
  — swap 時の初期化タイミングが曖昧なため。必要なら main の共有ワーク
  として宣言する
- 固定アドレス指定 `VAR X:$9000;` / `ARRAY BYTE A[]:$ADDR;`
  — モジュール私有 namespace と固定アドレスの組合せは意味論が複雑な
  ため。固定アドレスが必要なら main トップレベルで宣言する
- トップレベル `#ASM ... #END` ブロック
  — overlay GlobalData 未サポート。必要なら関数本体にインライン展開する

(関数内ローカル `VAR` / `ARRAY` やインライン `#ASM` はこの制限の対象外)

`#MODULE` のネスト (`#END` 前に別の `#MODULE` を書く) も禁止。`#END`
の付け忘れ検出も兼ねて compile エラーにする。

---

### Next のページ (`#MODULE $addr PAGE n`、zxn)

env に `module_pages: true` がある環境 (いまは zxn だけ) では、モジュールを入れる 8K のページを `#MODULE` の行に書ける:

```slang
CONST __STACKTOP = $C000;      /* 本体のスタックと WORK を、窓 (C000H〜DFFFH) の外へ */
WORK $A000;
MAIN()
BEGIN
    ZXN_MODULE(0);             /* モジュール 0 (ページ 40) を窓に付けてから呼ぶ */
    FA(1);
    ZXN_MODULE(1);             /* モジュール 1 (ページ 41) に替える */
    FB(2);
END;

#MODULE $C000 PAGE 40
    VAR CNT;                   /* 私有の変数はページの中 (入れ替えても残る) */
    FA(X) BEGIN CNT++; END;
#END
#MODULE $C000 PAGE 41 RESIDENT
    FB(X) BEGIN ... END;
#END
```

- `PAGE` は `RESIDENT` より前に書く。書かなければ、いままでどおり (ページを決めない別の bin)。**Next の SLANG IDE では `PAGE` が要る** (IDE はページにしか書き出さない)
- 1 つのモジュールは **8K の窓 1 つ** に収める (コード・Local のランタイム・私有のワーク)。窓は番地の上 3 ビット。
  使える窓は **0000H〜3FFFH と 8000H〜DFFFH** (4000H〜7FFFH と E000H〜FFFFH は使えない。IDE と同じ)。
  4000H〜5FFFH は ULA の画面と NextZXOS の変数で、`PRINT` が画面に書くほか、NEX (IM 1) では割り込みが毎フレーム 5C00H〜 (FRAMES など) を書き、
  そこに付けたページが壊れるため
- ページは 18〜222 (0〜17 は NextZXOS)。**人に渡すプログラムは 30〜55** (IDE のユーザーのページ。1MB 機でも 2MB 機でも同じ番号) から選ぶとよい。モジュールどうしで同じページはエラー
- 0000H〜3FFFH の窓は `CONST __LOWRAM = n` が要る (コードを 0000H〜3FFFH に置ける)。0000H〜1FFFH のモジュールは 0010H から (0000H〜000FH はランタイム) で、ページは n。
  2000H〜3FFFH のモジュールは n 以外。ほかの窓は n と n+1 を使えない (始まりで n の 0008H に JP を書くため)
- PAGE のあるモジュールの中で `WORK` は書けない (私有のワークはコードの直後)
- **窓が同じモジュールどうしの呼び出しはエラー** (本体の関数を通って届くものも)。窓が違うモジュールどうしは呼べる (両方を付けておく)。
  呼び出しは、関数の呼び出しと `#ASM` の中の名前を書いた `CALL` の行 (`CALL 名前`・`CALL Z,名前`。大文字・小文字は問わない) からたどる。
  `CALL(番地)`・関数の番地を使う呼び出し・`#ASM` の中の間接の飛び先 (`JP (HL)` など) は調べないので、窓が同じモジュールへは使わない
- slangbuild は組んだ後に、モジュール (コードと私有のワーク) が窓に収まること、窓が本体のコード・WORK・スタックと重ならないことを調べる。
  zxn の既定 (WORK D000H、スタック E000H から下) は C000H〜DFFFH の窓と重なるので、その窓を使うなら `WORK`・`CONST __STACKTOP` で外へ動かす
- **`ZXN_MODULE(n)`**: モジュール n (#MODULE の順、0 から) のページを、その番地の窓に付ける (NEXTREG を 1 回)。slangc が本体に表 (`__MODTBL`、モジュールごとに 2 バイト) を出す。
  - **本体からだけ呼ぶ**。モジュールの関数から静的にたどって届くもの (本体の関数を通るもの、`#ASM` の `CALL` の行も) はエラー (自分の窓を付け替えると、戻る先が消えるため)
  - 使うなら、全部のモジュールに `PAGE` が要る (無ければエラー)。n の範囲は調べない
  - 呼ぶ前に自動で付けることはしない (付けるのは使う側。コードを太らせない)
  - 見本は `examples/zxn/MODULE.SL` (`make module`)
- ページに入れるのは `slangbuild --emit nex` (下)

#### NEX (`slangbuild --emit nex`、zxn)

env に `nex: true` がある環境 (zxn) では、`slangbuild -E zxn NAME.SL -o NAME --emit nex` で、NextZXOS のブラウザから起動できる `NAME.nex` (NEX 1.2) を書く。
Next の SLANG IDE の EXTEND W と同じ形:

- 本体の bin を、番地でバンク 2 (8000H〜BFFFH)・0 (C000H〜FFFFH) に入れる。PC = コードの頭 (`SLANGINIT`)、SP = `__STACKTOP`
- `#MODULE $addr PAGE n` のモジュールを、ページ n の `addr AND 1FFFH` から入れる。**PAGE の無いモジュールはエラー**
- ソースの `//#PAGE ページ ファイル` の行 (IDE の A+ と同じ。slangc には注釈) のファイルを、ページの頭から入れる (8K を越えたら次のページへ):
  - 行の頭から `//#PAGE`、空白、ページ (10 進、**30〜55**)、空白、ファイル名 (名前だけ、34 文字まで。ソースと同じフォルダから読む)。16 行まで。`#INCLUDE` したファイルの中は見ない
  - エラーは IDE と同じ文 (`//#PAGE line n: write //#PAGE page name, page 30-55, a name only.`、`Data file NAME: cannot be read.`、`goes past page 55.`、`overlaps another //#PAGE.`)。
    モジュールのページや `__LOWRAM` の n・n+1 と重なるときは `Data file NAME: overlaps #MODULE n (page p).` など
- 入れたページを含む 16K のバンクだけを入れ、バンクの残り (同じバンクのもう半分も) は 0
- 頭: 要る RAM は、使うページ (モジュール・データ・`__LOWRAM` の n+1) が 96 以上なら 1792K (2MB)、ほかは 768K。枠の色 7、要るコアの版 3.1.10 (IDE と同じ)
- nexcreator の `.cfg` の `!PCSP` と `!MMU file,page,$0000` (ページの頭から) に当たる。**ページの途中や本体のバンクの番地 (`file,bank,offset`) に置くもの、
  30〜55 の外のページのデータ** は書けないので、そのときは今までどおり nexcreator を使う

### ランタイム集約ポリシー (`#MODULE $addr RESIDENT`)

`#MODULE` ヘッダに optional のポリシー識別子を書ける:

```slang
#MODULE $8000              /* Local モード (省略時、現状互換) */
#MODULE $8000 RESIDENT     /* Resident モード (main 集約)       */
```

両モードの違い:

| モード | 動作 | 用途 |
|---|---|---|
| **Local** (default) | overlay 内に runtime 関数を **local 複製**。互換性最優先 | 通常用途 |
| **RESIDENT** | overlay 間で共有可能な runtime 関数を **main 側に集約**、overlay は EXTERN 参照 | overlay バイナリのメモリ節約 |

ランタイム関数側にも対応する `; @resident shared|local` 属性を持つ:

```asm
; runtime/foo.asm 内
; @name MPRNT
; @resident shared        ← main 常駐に向く (PRINT 系 = 安全に共有可)
...

; @name FRAGILE
; @resident local         ← 各 ASM に local 強制 (override)
...
```

#### コンフリクト解決マトリクス

| Module ↓ \ Function → | Local (= 関数側未指定) | Shared |
|---|---|---|
| Local (= module 側 default) | local | local (module 側 Local が勝つ) |
| Resident                    | local (override 効く) | **shared** ← メモリ節約効果 |

メモリ節約効果が出るのは **Resident × Shared の交点のみ**。安全な関数だけ
opt-in で集約され、`@resident local` を明示した関数 (self-modifying /
overlay-specific WORK を持つ等) は `#MODULE RESIDENT` でも overlay 内に
local 展開される (安全策)。

#### 既存環境のカバー状況

全 13 環境 (lsx / x1 / msxlsx / msx2 / msxrom / sos / sosx1 / pc80mk2 /
pc80mk2x / pc88mk2sr / vgs0 / zxn / cpm) の runtime ライブラリには
`@resident shared|local` 属性が付与済 (= 共有 773 関数 / overlay-local
14 関数)。`#MODULE $addr RESIDENT` を書けば即効果が出る。

`SELFCONTAIN` / `AUTO` 識別子は enum 予約済み、現時点はコンパイルエラー。

#### 実測効果 (`examples/MODTEST_RESIDENT.SL`)

| | overlay バイナリサイズ |
|---|---|
| Local (`#MODULE $3000`)             | 248 byte |
| Resident (`#MODULE $3000 RESIDENT`) | **57 byte** (-77%) |

overlay を増やすほど節約効果が大きい (= 共有関数を main 1 箇所で持つため)。

---

### slangbuild driver

`slangc` は ASM 生成までを担当し、`slangbuild` driver が AILZ80ASM を呼んで
main + overlay の bin を生成する (GCC 的責務分離)。

```
# bin 出力 (default、--emit bin と同等)
slangbuild source.SL -E lsx
  → source.bin         (メイン bin)
  → source._m0.bin     (モジュール 0 bin、main の shared label を解決済み)
  → source._mN.bin     (...)

# disk image 出力 (--emit disk、後述「ディスクイメージ出力」節を参照)
slangbuild source.SL -E lsx --emit disk --disk-image out.d88
  → source.bin / source._m*.bin (中間)
  → out.d88            (template 由来の D88 に main + overlay を注入)
```

`#MODULE` を使わない通常の SL でも `slangbuild` で OK (単段フローで動く)。

```
slangbuild <input.SL> [options]

# 入出力 / 環境
  -o <prefix>          Output file prefix (default: derived from input)
  -E <env>             Environment name (default: lsx)
  -I <path>            Include search path (passed to slangc, repeatable)
  -L <path>            Library search path (passed to slangc, repeatable)

# 出力モード (--emit disk 関連)
  --emit <bin|disk>    Output mode (default: bin)
  --disk-image <path>  Output disk image path (--emit disk 時、default: <prefix>.d88)
  --disk-template <p>  Override env's disk.template (--emit disk 時のみ)
  --disk-main-name <s> Override env's disk.main_name = IPL の起動名 (--emit disk + tool=slfs-pack 時のみ、docs/SLFS.md)

# ツール path (省略時は ToolResolver で自動解決)
  --slangc <path>      slangc executable path
  --asm <path>         AILZ80ASM executable path
  --ndc <path>         ndc executable path      (--emit disk + tool=ndc 時)
  --hudisk <path>      HuDisk executable path   (--emit disk + tool=hudisk 時)
  --udostool <path>    udostool executable path (--emit disk + tool=udostool 時)

# その他
  --keep-asm           Keep intermediate ASM / sym files
  --verbose            Show subprocess output
  -h, --help           Show usage
  -v, --version        Show version
```

`--emit disk` / `--disk-image` / `--disk-template` の組み合わせ:

- `--emit disk` 単独: 出力先 = `<output_prefix>.d88` (= `-o build/PROG --emit disk` なら `build/PROG.d88`)
- `--disk-image <p>` を付ければ任意の出力先に書ける
- `--disk-template <p>` で env file の `disk.template` を CLI 上書き (= installed 環境で template が無い場合の代替策、または別 template での実験用)
- `--disk-image` / `--disk-template` を `--emit bin` (= default) で指定すると **error** (= ユーザー意図の取り違え防止)

#### 動作モード (自動選択)

| モード | 適用条件 | 動作 |
|---|---|---|
| **単段** | `#MODULE` 未使用 | 従来の `slangc + AILZ80ASM` 1 回相当 |
| **二段** | `#MODULE` 使用、関数 cross-reference なし | main を先にアセンブル → overlay は main.sym から filtered EQU 注入で解決 |
| **prelink** | `#MODULE` 使用、関数 cross-reference あり | 各 target を 3 pass でアセンブル (= 関数 cross-reference 対応、後述) |

二段モードでは `AILZ80ASM` 側で `-sm minimal-equ` 指定。raw `source.sym` を
overlay に渡すと compiler 内部ラベルとの衝突リスクがあるため、overlay 内の
`; EXTERN` リストと交集合した filtered imports.asm を都度生成する。

#### ツール解決順

`AppContext.BaseDirectory` を起点に決定論的に探す。共通の install dir 検索順は
`$SLANG_HOME/tools/` → `~/.config/SLANG/tools/` (= `make install` 後の配置先)。

- **slangc**: `--slangc` → 同梱 `{baseDir}/slangc(.exe)` / `{baseDir}/bin/slangc(.exe)` → dev publish 物 (`src/SLANGCompiler.CLI/bin/Release/net10.0/<rid>/publish/slangc`) → `PATH`。どれにも無ければ止まる (開発の木では、`dotnet publish src/SLANGCompiler.CLI -c Release -r <rid> --self-contained true /p:PublishSingleFile=true` で publish するか、`--slangc` で指す)
- **AILZ80ASM**: `--asm` → `AILZ80ASM_PATH` 環境変数 → `PATH` → 同梱 `{baseDir}/tools/`
  → 同梱 `{baseDir}/../tools/` → install dir → repo root `tools/` (dev fallback)
- **ndc** (`--emit disk` の `tool: ndc`): `--ndc` → `NDC_PATH` 環境変数 → 同梱
  `{baseDir}/tools/` → 同梱 `{baseDir}/../tools/` → install dir → `PATH` →
  repo root `tools/`
- **HuDisk** (`--emit disk` の `tool: hudisk`): `--hudisk` → `HUDISK_PATH` 環境変数
  → 同梱 `{baseDir}/tools/HuDisk.exe` → install dir → `PATH` → repo root。
  Windows は `.exe` 直接実行、**Linux/macOS は mono 経由起動** (= setup-tools が
  取得する `HuDisk.exe` は ho-ogino/HuDisk fork の .NET assembly)
- **udostool** (`--emit disk` の `tool: udostool`): `--udostool` → `UDOSTOOL_PATH`
  環境変数 → 同梱 `{baseDir}/tools/udostool.exe` → install dir → `PATH` → repo
  root。Windows は `.exe` 直接実行、**Linux/macOS は mono 経由起動**
  (= Bookworm's Library 公開の汎用ディスクルーチン用 .NET assembly、repo 同梱
  なので setup-tools 不要)

配布スクリプト (`Makefile.dist` / `publish.sh`) では `--slangc` / `--asm` /
`--ndc` / `--hudisk` / `--udostool` を明示指定する運用 (PATH 優先は再現性が
低いため)。`make setup-tools` がライセンス都合で同梱できない `ndc` /
`HuDisk.exe` をダウンロードして `tools/` に配置し、`./install.sh`
(または `make install`) で `~/.config/SLANG/tools/` にコピーする
(`udostool.exe` は repo 同梱されているため setup-tools 不要)。

#### pc88mk2sr の disk 内ファイル名規約 (= libp88_file API 対応表)

`pc88mk2sr` 環境では `Disk_Load` / `Disk_Load3` 系で disk 内ファイルを読む。
`disk.overlay_name` で指定する disk 内 base name と、`Disk_Load(name, addr)`
の `name` 引数 (= space 区切り 8.3 名) は次の対応:

| disk 内ファイル名 (`overlay_name` 展開) | `Disk_Load` での指定 |
|---|---|
| `M0.BIN` | `Disk_Load("M0 BIN", addr)` |
| `M1.BIN` | `Disk_Load("M1 BIN", addr)` |
| `$1A00.$$$` (main bin) | (boot 時に IPL/SUB/SYS が読み込むので user code からの直接 load は通常不要) |

**現在の制約**: pc88mk2sr の `--emit disk` は **`#ORG $1A00` 固定運用**。SL 側
で `#ORG $XXXX` 上書きすると main bin の disk 内ファイル名 (= env file の
`main_name: "$1A00.$$$"` で literal 固定) と loader 期待値が不整合になり、
build は通るが boot しない状態になる。

#### pc88mk2sr の `USE_GAMEVSYNC` 制約 (= VRTC 割り込みでの GAMEVSYNC 呼出し)

`libp88_base.asm` の VRTC 割り込みハンドラ (`INTVRTC`) は、SL 側で
`CONST ASM USE_GAMEVSYNC = 1;` を立てた場合のみ `GAMEVSYNC` 関数を呼ぶ
(`#if exists USE_GAMEVSYNC` で条件化)。VSYNC 同期処理が必要な SL は次の
ように書く:

```
CONST ASM USE_GAMEVSYNC = 1;
GAMEVSYNC() BEGIN
  // VSYNC 毎の処理 (= sprite 移動、サウンド更新 等)
END;
MAIN() BEGIN
  // ...
END;
```

VSYNC 同期処理が不要な SL は `USE_GAMEVSYNC` も `GAMEVSYNC` 関数も書かなく
て良い (= VRTC 割り込み自体は鳴り続けるが何も呼ばない、軽量)。

---

### 関数 cross-reference (prelink モード)

`main / overlay 0 / overlay 1 / ...` の任意の組み合わせ間で **SLANG 関数を
相互呼び出し** できる。`slangbuild` が cross-reference を検出すると自動的に
prelink モードに入る (ユーザーが明示する必要なし)。

#### サポート範囲 (関数シンボルのみ)

- main → overlay 関数
- overlay → main 関数
- overlay → overlay 関数

overlay private 変数 / overlay work / data の cross-reference は対応外。

#### 仕様 — swap 制御はユーザー責任

- 解決するのは **アドレスだけ**。呼び先 overlay が実行時にメモリにロード
  されている保証は driver / runtime には無い
- 同一 ORG を共有する overlay 間 call は未定義動作になりうる
- swap タイミング / 呼び出し可否はすべて **ユーザー責任**

つまり SLANG は呼び出しコードを `CALL <address>` として吐くだけで、その
address に呼び先 overlay が今居るかは関知しない (低レベル言語の責務分担)。

#### 仕組み (内部、参考)

`slangc` が各 ASM に **Exports** (= 自分が定義する関数) と **User Function
References** (= 自分が呼ぶ他ファイル関数) の 2 セクションをコメントとして
出力する。`slangbuild` がこれらを検出した場合、3 pass で prelink:

```
Pass 1: 各 target に dummy imports (全 extern を $0000 EQU) を渡してアセンブル
        → 各 target.pass1.sym 取得 (= 自身が定義する label のアドレス確定)
Pass 2: 全 target の Exports セクションに列挙された関数だけを拾って
        ExportedFunctionTable を構築
Pass 3: combined imports.asm を生成 (user function は ExportedFunctionTable
        から、shared runtime / globals は main.sym から解決) → 各 target を
        本番アセンブル
```

`-nsa` (no super-assemble) は **prelink モード時のみ** 付与され、Pass 1 と
Pass 3 で同じ target 内のラベルアドレスが一致することを保証する (二段
モードでは付けない、単段モードと挙動互換のため)。

---

### overlay loader sample

`examples/MODTEST_RESIDENT.SL` が `#MODULE $3000 RESIDENT` + LSX-Dodgers の
ファイル API (`FOPEN` / `FREAD` / `FCLOSE`) で overlay バイナリを実行時に
ロードする最小実装サンプル。

```bash
# lsx / x1: D88 イメージに PROG.com + M0.BIN を書き込み (実機エミュレータ用)
make ENV=lsx TARGET=examples/MODTEST_RESIDENT disk_image
make ENV=x1  TARGET=examples/MODTEST_RESIDENT disk_image

# cpm: RunCPM staging に PROG.com + M0.BIN を配置して即実行
make ENV=cpm TARGET=examples/MODTEST_RESIDENT run
```

実装は env ごとに分担:
- **lsx / x1** (D88, ndc): `Makefile.dist` の `disk_image` ターゲットが `slangbuild --emit disk` を呼ぶ。slangbuild が env file の `disk:` セクション (`template`, `tool: ndc`, `main_name: PROG.COM`, `overlay_name: M{index}.BIN`) を読み、template d88 を **コピーしてから** `ndc P` で `PROG.COM` + `M0.BIN` 群を書き込む (template 自体は不変)
- **sos / sosx1** (D88, HuDisk): 同じく `slangbuild --emit disk --hudisk` を呼ぶ。env file は `tool: hudisk` + `main_load: "$3000"` / `main_exec: "$3000"` / `overlay_load: "$3000"` を持ち、HuDisk を `-a <d88> <file> -r <load> -g <exec>` で起動 (Linux/macOS では mono 経由)
- **pc88mk2sr** (D88, udostool): 同じく `slangbuild --emit disk --udostool` を呼ぶ。env file は `tool: udostool` + `main_name: "$1A00.$$$"` (literal、ORG hex) + `overlay_name: M{index}.BIN` + `system_files` (= IPL/SUB/SYS の path + flag) を持ち、template copy → udostool で IPL/SUB/SYS 書込 → main + overlay を staging dir に bulk copy → `udostool disk <staging>` で 1 回 flush (Linux/macOS では mono 経由)
- **cpm** (RunCPM): `tools/runcpm.{sh,bat}` が staging dir に `PROG._m*.bin` を `M<N>.BIN` としてコピーしてから RunCPM を起動

`slangbuild input.SL -E lsx --emit disk --disk-image out.d88` の形で直接呼び
出すこともできる (Makefile.dist 経由はこの 1 行への薄い wrapper)。env file の
`disk.template` は `--disk-template <path>` で CLI 上書き可能 (= installed 環境
の代替策 + 実験用)。

旧 `tools/disk-add-overlays.py` は legacy helper として残置 (新規利用は非推奨)。
msx2 / msxlsx 等の d88 系 env は従来の `tools/disk-add-overlays.py` 経路を
維持している。

#### CMT (cassette tape) 出力 env (= pc80mk2)

`pc80mk2` (PC-8001mkII ROM 環境) は disk image ではなく **cassette tape 形式
(CMT)** で出力する。env file (`runtime/env/pc80mk2.env`) の新フィールド
`output: cmt` を見て、`slangbuild` が AILZ80ASM 起動時に `-bin` shortcut を
`-cmt` に置換 + `-gap 0` を自動付与し、出力拡張子を `.bin` → `.cmt` に
切替える (`-bin` と `-cmt` を同時に渡すと両 format が出るので、format ごとに
1 つに切替える設計):

```yaml
# runtime/env/pc80mk2.env (抜粋)
env_type: 5
os_type: 3
default_org: "$C000"
output: cmt          # ← この一行で AILZ80ASM `-cmt -gap 0` + `.cmt` 拡張子
libraries:
  - runtime.yml
  ...
```

`output:` フィールドの仕様:

| 値 | 意味 |
|---|---|
| 未指定 / `bin` | `.bin` 拡張子、AILZ80ASM `-bin <path>` (= default) |
| `cmt` | `.cmt` 拡張子、AILZ80ASM `-cmt <path> -gap 0` (= `-bin` の代わりに `-cmt`、加えて `-gap 0`) |
| その他 (`rom` / `sna` 等) | env load 時 `InvalidDataException` で reject (= typo 早期検出) |

`make ENV=pc80mk2 build / run / disk_image` のいずれでも `examples/PROG.cmt`
が生成され、M88 等のエミュレータで CLOAD 経由で読み込める想定 (`Makefile.dist`
の `EMU` 変数はユーザー側設定)。`disk:` セクションは持たないので
`--emit disk` は env load 後に early reject される。

**現在の制約**: overlay (`#MODULE` 使用時) も `_m0.cmt` 別ファイルで出るのみ
で、main への結合 / loader 組み立てはユーザー側責務。pc80mk2x (XBIOS 直接
環境) では結合 build flow (= 下記 CMT 結合 env) が用意されている。

#### CMT 結合 env (= pc80mk2x)

`pc80mk2x` (PC-8001mkII XBIOS 直接環境) は CMT 出力 + **XBIOS.CMT 自動結合**
を行う。env file (`runtime/env/pc80mk2x.env`) の `output: cmt` + `cmt_concat:`
フィールドで build flow が決まる:

```yaml
# runtime/env/pc80mk2x.env (抜粋)
output: cmt
cmt_concat:
  - ../templates/XBIOS.CMT       # env file dir = runtime/env/
```

`slangbuild` は AILZ80ASM 出力後に **main.cmt + cmt_concat 群 + 各
overlay._mN.cmt** の順で 1 本の cmt に結合する (= 旧 dev Makefile で書か
れていた `COPY /B PROG.CMT+XBIOS.CMT+OVERLAY.CMT GAME.CMT` を内製化)。
overlay も CMT 形式 (= main と同じ) で出力されて結合される (= テープ上
で各 block に CMT header が必要なため)。

結合の semantics:
- 結合先 = main.cmt 上書き (= 同一 dir tmp file + overwrite move で
  delete-then-move の中間状態を回避)
- cmt_concat の path が存在しない場合は明示エラー
- 結合に消費された overlay._mN.cmt は intermediate cleanup 対象 (=
  `--keep-asm` 指定時のみ残る)
- `cmt_concat` は `output: cmt` 専用 (= bin / null env で指定すると
  env load 時 reject)

#### SD カード経路 env (= pc80mk2xsd)

`pc80mk2xsd` は CMT 結合せずに **個別ファイル**で出力する SD カード経路。
env file (`runtime/env/pc80mk2xsd.env`) は `output: cmt` + 以下 3 フィールドで
build flow を切替える:

```yaml
# runtime/env/pc80mk2xsd.env (抜粋)
output: cmt
overlay_output_format: bin       # overlay は raw binary (header / gap なし)
overlay_name: "M{index}.BIN"     # overlay rename: M0.BIN, M1.BIN, ...
cmt_assets:
  - ../templates/XBIOS.CMT       # output dir に copy
```

build 後、output dir には:
- `<prefix>.cmt` (main、CMT 形式)
- `M0.BIN`, `M1.BIN`, ... (= overlay、raw binary、`overlay_name` template
  で rename 済)
- `XBIOS.CMT` (= `cmt_assets` で copy 済)

が揃う。ユーザーは output dir 全体を SD カードに移すだけで動作する。
env file の `defines: { PC8001_SD: 1 }` (後述) により、libpc80mk2xbios_base.asm
の SD ROM/RAM 切替経路 + SL 側の `#IF PC8001_SD==1` が自動的に活きるので、
**SL 側で `CONST ASM PC8001_SD = 1;` を書く必要はない**。

新 env file フィールド (CMT 系):

| フィールド | 内容 |
|---|---|
| `cmt_assets:` | output dir に copy する static asset の path リスト (env file dir 基準の相対 path)。`cmt_concat` とは排他 |
| `overlay_name:` | overlay 出力 file 名 template (= `{index}` 必須、separator/.. 禁止) |
| `overlay_output_format:` | overlay 専用の出力 format (`bin` / `cmt`)。null = main の `output:` に追従 |

すべて `output: cmt` 専用 (= bin / null env で指定すると env load 時 reject)。

#### env file `defines:` (env 別の自動定義)

env file に `defines:` を書くと、env 選択時に slangc / AILZ80ASM の両方
に同名定数が自動的に注入される:

```yaml
defines:
  PC8001_SD: 1
```

- **slangc 側**: `Preprocessor.DefineConst()` 経由で SL の `#IF NAME==VAL`
  判定に登録される。例: `#IF PC8001_SD==1 ... #ELSE ... #ENDIF` で SD/CMT
  分岐コードを書ける
- **slangbuild 側**: AILZ80ASM 起動時に `-dl NAME=VAL` を main / overlay /
  prelink Pass 1/3 全段に pass する。ASM 側の `#IF exists NAME` も活きる
  (例: `libpc80mk2xbios_base.asm` の SD ROM/RAM 切替経路)

仕様:
- value は int 限定 (= hex / 式は未対応)
- 名前は `^[A-Za-z_][A-Za-z0-9_]*$` (= C/asm 識別子規則と同等) で validate、
  違反は env load 時 `InvalidDataException` で reject
- `ENV_TYPE` / `OS_TYPE` は env file `env_type:` / `os_type:` から
  自動的に登録される (= 既存挙動、`defines:` を書かなくても利用可能)

#### bin padding env (= vgs0)

固定サイズ ROM 出力や bank switching ハードに対応するため、env file に
`bin_pad_size:` (= main 用、固定 byte) と `overlay_pad_align:` (= overlay
用、指定値の倍数に切り上げ) を指定すると、slangbuild が AILZ80ASM 出力後
に末尾を 0 で埋めて指定サイズに揃える:

```yaml
# runtime/env/vgs0.env (抜粋)
bin_pad_size: 16384         # main を 16KB 固定 (VGS-Zero ROM 領域 = 8KB×2)
overlay_pad_align: 8192     # 各 overlay を 8KB 倍数に切り上げ
                            # (= 8KB bank switching に揃える)
```

| フィールド | 内容 |
|---|---|
| `bin_pad_size:` (int) | main bin の **固定 byte サイズ**。padding 後に必ずこの size になる。既存サイズが超えていたら `slangbuild: bin_pad_size: bin size N byte exceeds target ...` の明示エラーで exit 1 (= silent truncation 防止) |
| `overlay_pad_align:` (int) | 各 overlay bin を指定値の **倍数に切り上げ** padding。上限なし。empty overlay は no-op |

両者の semantics:
- null / 0 / 負 = padding なし (= 既存挙動、Loader 上で null 相当に正規化)
- `output: cmt` env で指定すると env load 時 `InvalidDataException` で
  reject (= cmt header 込み bin に padding は意味不明)
- 拡張領域は slangbuild が明示的に 0 を書き出して padding する (= `dd if=/dev/zero conv=notrunc` と等価、Windows / Linux / macOS で同じ挙動)

VGS-Zero (https://github.com/suzukiplan/vgszero) は 8KB 単位の bank
switching を持つハードで、各 overlay を 8KB 単位に揃えることで bank
switch loader が読み込み可能になる。SL から bank 切替を呼ぶ helper は
`runtime/libvgs0_base.asm` に既存。

#### raw bin 出力 env (= zxn)

`zxn` (ZX Spectrum Next) は env file (`runtime/env/zxn.env`) に
`output:` / `bin_pad_size:` / `cmt_concat:` / `disk:` 等の特殊
フィールドを **一切持たない** 最小 env で、lsx と同じ raw bin 出力
経路で動作する。`Makefile.dist` には `ENV=zxn` 用の ENV ブロックが
あり (`BIN_EXT = .bin`、`SRC_EXT = .sl` で小文字 `.sl` ファイル名に
対応、`DISK_IMAGE = $(OUTPROG)`)、`make ENV=zxn build TARGET=...` で
slangbuild 経由 build が可能。

`.nex` 形式 (= CSpect 等で実行可能形式) への変換は外部ツール
`nexcreator` を使う運用 (= `examples/zxn/Makefile` 参照)。slangbuild は
raw `.bin` の生成までを担当し、`.nex` 化は外部ツールに委ねている。

# SLANG-compiler
SLANG Compiler (Z80 + C64/oscar64) 0.30.0

# 概要

これは主に国産8bit PCで使われたOS「S-OS」オリジナルの構造型コンパイラ言語「SLANG」のクロスコンパイラです。

コンパイルする事で、 Z80 backend ではアセンブラソースを、 C64 backend では oscar64 向けの C ソースを出力するため、 柔軟な活用が可能です。

現状、 Z80 backend は LSX-Dodgers / S-OS / X1 / PC-8001mkII / PC-8801mkIISR / MZ-2500 等の各種 8bit 環境で、 C64 backend は oscar64 経由で Commodore 64 で動作します。 OS 依存部分を個々作る事で、 様々な環境を追加できる設計です。

> **Note:** 旧コンパイラ(SLANGCompiler)のソースは `obsolete/` フォルダに移動しています。旧コンパイラを使用する場合は `obsolete/Makefile` を参照してください。

# 使い方

主要なビルドコマンドの例:

```sh
# Z80 (= LSX-Dodgers disk image)
slangbuild -E lsx -I include examples/STARS.SL -o STARS --emit disk

# Z80 + X1 OS なし (= cassette tape)
slangbuild -E x1native -I include examples/X1NATIVE_HELLO.SL -o HELLO --emit tape

# Z80 + X1 OS なし (= D88 disk image with SLFS asset)
slangbuild --emit disk -E x1native_slfs examples/X1NATIVE_SLFS/SLFSDEMO.SL -o SLFSDEMO \
  --slfs-add examples/X1NATIVE_SLFS/assets/

# 6502 + Commodore 64 (= .prg via oscar64)
slangbuild -E c64 -I include examples/c64/SPRITE.SL -o SPRITE

# Z80 + MZ-2500 slash
slangbuild -E mz25slash6 examples/mz25slash/hello.sl -o hello

```

環境別の詳細: [docs/X1.md](docs/X1.md) (x1native / SLFS) / [docs/SLFS.md](docs/SLFS.md) (SLFS) / [docs/C64.md](docs/C64.md) (Commodore 64)。

X1 の HuBASIC のテキストを SLANG に変換するツール (アルファ版) も同梱しています: [docs/HUBASIC.md](docs/HUBASIC.md)。

## slangc 単体 (= compile のみ、 link しない)

```
SLANG Compiler v0.30.0
Usage: slangc [options] <input.sl>

Options:
  -o <file>       Output file path
  -E <env>        Environment name (default: lsx)
  -I <path>       Add include search path (repeatable)
  -L <path>       Add library search path (repeatable)
  --dump-ast      Dump AST to stdout
  --dump-ir       Dump IR to stdout
  -h, --help      Show this help
  --version       Show version
```

コマンドラインにSLANGのソースファイル(拡張子は通常は .SL )を渡す事で、ソースファイルの拡張子を .ASM にしたアセンブラソースが出力されます(-o オプションにファイル名を渡すと、そちらに出力されます)。

アセンブラソースは、Z80アセンブラ [AILZ80ASM](https://github.com/AILight/AILZ80ASM) でアセンブル出来るものが出力されますので、適宜ご利用ください。

-E オプションに続けて、環境名を設定する事で、各種環境用のORG値が設定され、対応するライブラリが読み込まれます。現在、環境は「lsx」「sos」「x1」「msx2」などがあり、デフォルト環境名は「lsx」になります。

-I オプションに続けてインクルードフォルダを指定する事で、SLANGソース内で読み込みを行うSLANGソースファイルのフォルダを追加出来ます。

-L オプションに続けてライブラリフォルダを指定する事で、ランタイムライブラリ(.asm)のあるフォルダを追加出来ます。

## 旧コンパイラとの主な違い

- コマンド名が `SLANGCompiler` から `slangc` に変更
- 出力オプションが `-O` から `-o` に変更
- ランタイムライブラリが `.yml` 形式から `.asm` 形式に変更（`runtime/` フォルダ）
- `#MODULE` 指定時のモジュール分割ASMが直接出力されるため、ModuleSplitterは不要
- 関数名・変数名は常にソース名ベースのラベルで出力（`--use-symbol` オプションは廃止）
- プリプロセッサ定数 `ENV_TYPE` / `OS_TYPE` が `#IF` 条件式で参照可能
- `--case-sensitive`、`--source-comment`、`--output-debug-symbol` は未実装

# 環境について

SLANG Compilerは-Eオプションで環境を指定する事で、様々な環境に向けたコンパイルが可能です。現在、指定出来る環境には下記があります。

## lsx ( LSX-Dodgers / MSX(2) / CP/M / 他 )

SLANGコンパイラの標準環境です。-Eオプションを指定しないとこの環境が選ばれます。

X1/turbo/ZやMZ-700/1500やPC-8801mkIISRでCP/M80やMSX-DOSのソフトを実行するためのOS [LSX-Dodgers](https://github.com/tablacus/LSX-Dodgers) 用になります。

**LSX-Dodgers 1.61a 以上が必要です。** ランタイムライブラリがLSX-Dodgersの作業領域を読み書きしています（詳細は「LSX-Dodgersバージョン依存について」を参照）。

LSX-Dodgersにて安定して動作する環境です。一部を除き、MSX(2)、CP/M環境などでも動作すると思われます。

ファイルオープンの際のMSX-DOS2の処理を省略しています。

WIDTH関数は動作しません。

## x1 ( SHARP X1 )

lsx環境をベースとし、テキスト表示関連についてX1専用にカスタマイズした環境です。

**LSX-Dodgers 1.61a 以上が必要です。** lsx環境と同様、ランタイムがLSX-Dodgersの作業領域を読み書きしています。

WIDTH関数が正常に動作し、文字表示について高速化されます。

ただし、LSX-Dodgers側との整合性は取っていないので、入力関連や、OSに戻ってからの挙動については保証しません。

また、PCG定義関数が追加されます。

## x1native ( SHARP X1 native - OS なし環境 )

OS (LSX-Dodgers / S-OS) を使わずに、X1 のハードウェアを直接操作する環境です。カセットテープ (`.tap` / `.wav`) でゲームを配布することを主な目的とした最小限の構成で、次の機能に対応しています。

- テキスト VRAM への直接の書き込みと、サブ CPU (`$1900`) へのポーリングによるキー入力
- CRTC の初期化と、WIDTH / LOCATE / SCREEN / HOME / CLEAR、スクロール
- グラフィック (GRDISP / GRCLS)
- PSG (CTC による IM2 割り込みと、RAM の高位アドレスに置いた ISR トランポリンを使います)

ファイルの入出力はありません。使うとリンクエラーになります。ファイルが必要な場合は、`lsx` か `sosx1` 環境を使ってください。

`slangbuild --emit tape` で X1 のカセットテープのイメージ (`.tap`、必要なら `.wav` も) を作成できます。このテープは、X1 の標準の IPL から OS なしで自動的に起動します。1 本のテープに収録したプログラムやデータを順に読み込む多段ロードにも対応しています。後続のデータはランタイムの `MTREAD` / `MTREADJP` で読み込み、`#MODULE` のオーバーレイはビルド時に同じテープイメージへ自動的に連結されます。詳細は [docs/X1.md](docs/X1.md) を参照してください。

## x1native_slfs ( x1native + SLANG File System )

`x1native` 環境をベースに、ゲームのアセットを 2D の D88 ディスクイメージに格納する独自のファイルシステム **SLANG File System (SLFS)** を使う環境です。SLANG のプログラムからは、`FS_READ_BY_ID` / `FS_SAVE_R` / `FS_SAVE_W` で、アセットの読み込みとセーブ領域の読み書きを行います。

ホスト側のツール `slfs-pack` を同梱しています。アセットを D88 に格納するほか、`list` / `info` / `extract` / `extract-main` / `extract-save` のサブコマンドがあります。詳細は [docs/SLFS.md](docs/SLFS.md) を参照してください。

## x1native_hufs ( x1native + Hu-BASIC と同じ形のディスク )

`x1native` 環境をベースに、Hu-BASIC (CZ-8FB01) と同じ形式の 2D D88 ディスクを使う環境です。作成したディスクは、Hu-BASIC や HuDisk でもファイルの一覧表示・読み書きができます。

ディスクイメージは `slfs-pack hu pack` か `slangbuild --emit disk -E x1native_hufs` で作成します。slangbuild でファイルを追加する場合は、`--hufs-add` を指定します。プログラムからは、ファイルを名前で読み書きする関数 (`FOPEN` / `FREAD` / `FWRITE` / `FDELETE` / `FRENAME` / `FFIRST` など) と、レコードを直接読み書きする `FRAWREAD` / `FRAWWRITE` を使えます。hubasic2sl のファイル命令 (`OPEN` / `PRINT#` / `INPUT#` / `FIELD` / `GET` / `PUT` / `FILES` / `DEVI$` / `DEVO$` など) を使うプログラムも、この環境でビルドします。詳細は [docs/HUFS.md](docs/HUFS.md) を参照してください。

## sos ( S-OS )

機種非依存のS-OS環境です。S-OSの標準BIOSコールのみを使用し、特定の機種（X1等）のハードウェアには依存しません。

S-OSを搭載した各種機種（X1、MZ-2500、PC-8801、FM-7等）で動作することを想定しています。

X1専用のグラフィックス（libx1_grp、libx1_sgl）、PSG、MAGIC、PCG、CTC割り込みパッチなどは含まれません。それらが必要な場合は `sosx1` 環境を使用してください。

## sosx1 ( S-OS for SHARP X1 )

従来の `sos` 環境相当。S-OSとX1固有のライブラリ（グラフィックス、PSG、MAGIC、PCG等）を同梱し、SLANGINIT時にX1 CTCの検出やX1turbo向け割り込みベクタパッチも行います。

X1/X1turbo上のS-OSで動作させる場合はこちらを選択してください。なお、他機種のS-OSでは動作しません。

## sosmz2500 ( S-OS for SHARP MZ-2500 )

S-OSをMZ-2500上で動作させるための環境です。`sos` 環境をベースに標準の入出力・ファイル・SOROBAN ライブラリを使用します。MAGIC 系ライブラリは含まれません。

D88 イメージ作成は X1 用 SOSPROG.D88 (= sos / sosx1 と同じ template) を流用します。MZ-2500 実機 (またはエミュレータ) では、このディスクを B ドライブに挿入し、別途 X1 用の SOSPROG ディスクから呼び出して実行する運用を想定しています。

## msx2 ( MSX / MSX2 / MSX2+ / turbo R の DOS )

MSX の DOS (MSX-DOS2・Nextor・MSX-DOS1・似非DOS など) で動作する COM ファイルを作成する環境です。グラフィック (`libmsx_grp`)・PSG (`libmsx_psg`)・スプライト (`libmsx_spdrv`) を使用できます。

### ファイルの関数

ファイルの関数は、実行時に DOS の種類を判別して、MSX-DOS2・Nextor ではファイルハンドル、それ以外の DOS では FCB を使います。そのため、同じ COM ファイルを、MSX-DOS2・Nextor と MSX-DOS1 などの両方で実行できます。ただし、指定できるファイル名には違いがあります。また、`FOPEN`・`FCLOSE` などが成功時に返す 0 は共通ですが、失敗時の値は DOS によって異なることがあります。

- MSX-DOS2・Nextor では、サブディレクトリ内のファイルも開けます (`"SUB\\DATA.TXT"`)。
- MSX-DOS1・似非DOS・LSX-Dodgers で開けるのは、カレントディレクトリのファイルだけです。ドライブは `B:DATA.TXT` のように指定でき、省略するとカレントドライブになります。名前に `\` を含む場合は、開かずに 255 を返します。
- `FSEEK(f, offset, whence)` の whence は、0 がファイルの先頭から (offset は符号なしの 0〜65535)、1 が現在の位置から、2 がファイルの末尾からです (1・2 の offset は符号付き)。ファイルの先頭より前には移動せず、`$FFFF` を返します。
- `FDELETE`・`FRENAME`・`FFIRST`・`FNEXT` も使用できます。どちらの DOS でも、対象はカレントディレクトリ内のファイルだけです。
- ファイルの関数を使うプログラムは、両方の方式のコードを含むため、コードが約 470 バイト、WORK が約 300 バイト大きくなります。ファイルの関数を使わないプログラムのサイズは変わりません。

### メモリ

プログラムは 0100H から実行されます。`CONST ASM MSXROMADR` の指定は不要です。

- プログラムと変数 (WORK) は、0100H〜CDFFH (約 51KB) に収まる必要があります。slangbuild がビルド時にこれを確認します。
- 実行時には、TPA の上端 (Nextor では D905H) から、ランタイムのワークエリア (256 バイト) とスタック (512 バイト) を確保します。WORK がその下に収まり、スタックがページ 3 (C000H〜) に入るかを確認し、条件を満たさない場合は何も書き込まずに `Not enough memory` を表示して DOS に戻ります。

### BIOS と割り込み

DOS 上で BIOS を呼ぶと、その間は 0000H〜3FFFH が BIOS の ROM に切り替わります。ランタイムは次のようにして、0000H〜3FFFH に置かれたプログラムも正しく動作するようにしています。

- 割り込みから呼ぶ PSG のドライバは、TPA の上端に置いた短い中継ルーチンを経由して呼びます。このルーチンは、0000H〜BFFFH をプログラムの RAM に戻してからドライバを呼びます。SUB-ROM やディスクの ROM が出ている間に割り込みが来ても同じです。
- ランタイムが BDOS (ファイルや文字の入出力) を呼んでいる間に割り込みが来た場合は、その場ではドライバを呼ばず、BDOS から戻った時点で 1 回呼びます。そのため、ディスクの読み書きに時間がかかる間は、音がその分遅れます。
- ASM から BDOS を呼ぶときは、`CALL 5` ではなく `CALL BDOS` を使ってください。`CALL 5` の実行中に割り込みでドライバが呼ばれると、ディスクの ROM などが出ているために暴走することがあります。
- 割り込みから呼べるドライバは PSG の 1 つだけです。

### `MSX_VWRITE` と `MSX_VWRITE_BIOS`

`MSX_VWRITE(元, VRAM, 長さ)` は、プログラムから見えるメモリの内容を VRAM に転送します。0100H〜3FFFH にある配列や文字列も転送できます。

BIOS のフォントなど、ROM の内容を VRAM にコピーするときは、`MSX_VWRITE_BIOS(元, VRAM, 長さ)` を使います。この関数は 0000H〜3FFFH を BIOS の ROM として読みます。4000H 以降はプログラムのメモリです。たとえば、`MSX_VWRITE_BIOS(MEMW[0xF920], 0x0800, 0x800)` はフォントを VRAM にコピーします。`MSXGRP.LIB` の `MSX_GRPINIT` もこの関数を使っています。

**以前のバージョンからの移行:** msx2・msxlsx で、`MSX_VWRITE` に 0000H〜3FFFH のアドレスを渡して ROM の内容 (フォントなど) をコピーしていたプログラムは、`MSX_VWRITE_BIOS` に書き換えてください。書き換えないと、ROM の内容の代わりにプログラムのメモリの内容が転送され、エラーにならずに画面が崩れます。アドレスは実行時に決まる値なので、コンパイラではこの誤りを検出できません。

どちらの関数も、長さが 0 のときは何もしません。msxrom でも同じ名前の関数を使用でき、動作も同じです。

### ランタイムが使う名前

`MSX_VWRITE_BIOS`・`MSXLDIRVM`・`MSXTIMIHOOK`・`MSXTIMIUNHOOK`・`M2BDOS`・`M2TRAMPT`・`M2TRSETUP`・`M2EXITVDP`・`VDPEXITHOOK` などと、後述の「MSX2 の VDP」の `VDP_` で始まる関数・`VDPBASE`・`VDPWORK`・`VDPRESTORE` などは、ランタイムが使う名前です。プログラムに同じ名前の関数があると、アセンブル時にエラーになります。

### 終了時の後始末

プログラムが次のどの方法で終了しても、割り込みのフック (H.TIMI) を開始時の状態に戻し、PSG の音量を 0 にしてから DOS に戻ります。画面モードが開始時と異なる場合は、画面モードも元に戻します。

- MAIN から戻る
- `STOP`
- ウォームブート (0000H)
- MSX-DOS2 の中断 (ディスクエラーでの中止、CTRL+STOP など)

このため、`PSG_END` を呼ばずに終了しても、次に実行するプログラムが暴走することはありません。

- `VDP_` の関数を使うプログラムでは、あわせて VDP コマンドを停止し、縦・横スクロールを 0 にし、パレットを初期値に戻します (後述の「MSX2 の VDP」を参照)。
- 動作を確認した DOS は、Nextor (openMSX、MSX-DOS2 の中断とウォームブート) と似非DOS (openMSX、ウォームブート) です。
- 文字の入出力 (PRINT・INKEY など) は BDOS の直接コンソール入出力を使うため、Ctrl+C では停止しません。1 行入力の途中で押した Ctrl+C は ESC として返ります。

### そのほか

- `SCREEN(x,y)` は、画面の座標 (x, y) にある文字のコードを VRAM から読んで返します。SCREEN 0・1 のときだけ有効で、ほかの画面モードでは 0 を返します。
- `STRIG(n)` はトリガーボタンの状態を返します。押されていれば 1、押されていなければ 0 です (PC-8001 の環境の `STRIG` と同じ値)。n は MSX-BASIC と同じで、0 がスペースキー、1 がジョイスティック 1 のボタン A、2 がジョイスティック 2 のボタン A、3 がジョイスティック 1 のボタン B、4 がジョイスティック 2 のボタン B です。0〜4 以外の値では 0 を返します。方向は `STICK2(n)` で読みます。msxrom でも同じように使えます。`STRIG` はランタイムが使う名前なので、プログラムに同じ名前の関数があるとアセンブル時にエラーになります。
- `#MODULE` (オーバーレイ) を使う場合は、モジュールのアドレスが 0100H から始まる本体と重ならないように指定してください。

### MSX2 の VDP (`libmsx_vdp`)

MSX2・MSX2+・turbo R の VDP を使って、SCREEN 5 (256×212・16 色) と SCREEN 8 (256×212・256 色) に描画します。パレット・表示ページ・スクロールも変更できます。msx2・msxlsx・msxrom 環境で使用できます。

```
MSX_SCREEN(5);
VDP_CLS(0, 4);                       // ページ 0 を色 4 でクリア
VDP_BFILL(10, 10, 60, 40, 15);       // 塗りつぶした矩形
VDP_PSET(100, 50, 8);
VDP_PALETTE(15, 7, 3, 0);            // パレット 15 を R7 G3 B0 に設定
```

| 関数 | 説明 |
|---|---|
| `VDP_CLS(p, c)` | ページ p (SCREEN 5 は 0〜3、SCREEN 8 は 0〜1) の表示領域 (256×212) を色 c でクリア |
| `VDP_PSET(x, y, c)` | 点を描画 |
| `VDP_POINT(x, y)` | 点の色を返す |
| `VDP_BFILL(x1, y1, x2, y2, c)` | 塗りつぶした矩形 (両端を含む。x1 と x2、y1 と y2 はどちらが大きくてもよい) |
| `VDP_LINE(x1, y1, x2, y2, c)` | 直線 (両端を含む) |
| `VDP_BOX(x1, y1, x2, y2, c)` | 矩形の枠 (両端を含む。x1 と x2、y1 と y2 はどちらが大きくてもよい)。XOR で描いても角が消えない |
| `VDP_CIRCLE(x, y, r, c)` | 中心 (x, y)・半径 r の円。各点を 1 回だけ描くので XOR でも消えない。x・y は −4096〜4095、r は 0〜4095 (範囲外なら描画しない)。r = 0 は 1 点 |
| `VDP_COPY(sx, sy, w, h, dx, dy)` | VRAM 内の矩形 (w × h) を (sx, sy) から (dx, dy) へコピー。ページをまたいでも、領域が重なっていてもよい |
| `VDP_PUT(x, y, w, h, src)` | メモリ上の画像 src (w × h) を VRAM の (x, y) へ転送。1 ラインは w ドット分のバイト列で、SCREEN 5 は 1 バイト 2 ドット (上位 4 ビットが左)、SCREEN 8 は 1 バイト 1 ドット。SCREEN 5 では x・w を偶数に切り捨てる |
| `VDP_BLOAD(f, name, p)` | BASIC の `BSAVE "name",開始,終了,S` で保存したファイル (`.SC5`・`.SC8` など) を、ファイル番号 f で開いてページ p に読み込む (msx2・msxlsx のみ。後述の「画像ファイルの読み込み」を参照) |
| `VDP_LOGOP(op)` | 以後の `VDP_PSET`・`VDP_BFILL`・`VDP_LINE`・`VDP_BOX`・`VDP_CIRCLE`・`VDP_COPY` の論理演算を指定 (`VDP_PUT` には効かない)。0 = IMP (指定した色をそのまま書く)・1 = AND・2 = OR・3 = XOR・4 = NOT。8〜12 は同じ演算の T 付き (色 0 の点を描かない)。初期値は 0 |
| `VDP_WAIT()` | 実行中の VDP コマンドの終了を待つ |
| `VDP_PALETTE(n, r, g, b)` | パレット n (0〜15) を r・g・b (各 0〜7) に設定 |
| `VDP_PALINIT()` | パレットを初期値に戻す |
| `VDP_DISPPAGE(p)` | 表示ページを設定 (描画先は変わらない) |
| `VDP_VSCROLL(y)` | 縦スクロール (0〜255)。ページの 256 ライン全体がスクロールするため、表示領域の下の 212〜255 ラインも画面に入る (後述の注意を参照) |
| `VDP_HSCROLL(x)` | 横スクロール (0〜255、画面を左へ x ドット)。MSX2+ と turbo R のみ (MSX2 では何もしない) |

#### 座標とページ

x は 0〜255、y は「ページ番号 × 256 + ページ内の行番号 (0〜255)」で指定します。y の範囲は SCREEN 5 が 0〜1023 (4 ページ)、SCREEN 8 が 0〜511 (2 ページ) です。描画先のページは y で決まります。たとえば `VDP_PSET(10, 256 + 20, 1)` はページ 1 の (10, 20) に描画します。「現在の描画ページ」のような状態は持ちません。

範囲外にはみ出した図形は、範囲内の部分だけを描画します (ZX Spectrum Next の `L2_BFILL` と同じ)。図形がすべて範囲外なら何も描画しません。座標は符号付き (−32768〜32767) として扱います。

- `VDP_PSET` は点が範囲外なら何もせず、`VDP_POINT` は 0 を返します。
- `VDP_LINE` は、はみ出した線でも、範囲内の点は VDP の LINE コマンドと同じ位置に描画します (同じアルゴリズムで線をたどります)。ただし、はみ出した線は 1 点ずつ描画するため遅くなります。端点が −4096〜4095 の範囲外のときは描画しません。
- `VDP_CIRCLE` は範囲内の点だけを描画します。円全体が範囲外なら何もしません。
- `VDP_COPY` は、コピー元とコピー先の両方が範囲内にある部分だけをコピーします。`VDP_PUT` は、転送先が範囲内の部分だけを転送し、はみ出した部分のデータは読み飛ばします。

`VDP_CIRCLE` は中点アルゴリズムで円 (縦横比 1) を描きます。BASIC の `CIRCLE` とは描かれる点が異なります。SCREEN 5・8 のドットは少し横長なので、画面上では縦にやや潰れて見えます。半径 100 の円は約 560 点で、各点を PSET コマンドで描画します。塗りつぶした円・円弧・楕円には対応していません。

`VDP_PUT` は 1 バイトごとに、VDP がデータを受け取れる状態になったことを確認して転送します。速度は MSX2 で約 12KB/秒 (SCREEN 5 の 1 画面 27KB で約 2 秒)、turbo R で約 20KB/秒です (openMSX での測定値)。転送中も割り込みは禁止しません。

#### 動作しない場合

- MSX1 では、どの関数も何もしません (`VDP_POINT` は 0 を返します)。
- 描画系の関数 (`VDP_CLS`・`VDP_PSET`・`VDP_POINT`・`VDP_BFILL`・`VDP_LINE`・`VDP_BOX`・`VDP_CIRCLE`・`VDP_COPY`・`VDP_PUT`・`VDP_DISPPAGE`) は、SCREEN 5・8 のときだけ動作します。パレットとスクロールは、どの画面モードでも有効です。

#### 画像ファイルの読み込み (`VDP_BLOAD`)

`R = VDP_BLOAD(0, "PIC.SC5", 1);` は、ファイル番号 0 で `PIC.SC5` を開き、ページ 1 に読み込んでから閉じます。f には、ほかで使っていないファイル番号 (0〜7) を指定してください。

ファイルのヘッダにある開始・終了アドレス (BSAVE で指定したもの) を、ページ内のアドレスとして扱います。SCREEN 5 の 1 画面は `BSAVE "X.SC5",0,&H69FF,S`、パレットテーブルまで含める場合は `&H7FFF` まで、SCREEN 8 の 1 画面は `&HD3FF` までです。ページの終わり (SCREEN 5 は 7FFFH、SCREEN 8 は FFFFH) を超えるデータは読み捨てます。

戻り値は次のとおりです。

| 値 | 意味 |
|---|---|
| 0 | 成功 |
| 1 | ファイルを開けない |
| 2 | BSAVE 形式のファイルでない |
| 3 | 途中で読み込みに失敗した (そこまでのデータは書き込み済み) |
| 4 | 描画できない (MSX1・SCREEN 5/8 以外・p が範囲外。ファイルは開かない) |
| 5 | ファイルを閉じられなかった (読み込みの成否によらない。f は開いたままなので `FCLOSE(f)` で閉じ直す) |

- ファイル内のパレットテーブルは、パレットに反映しません。
- ファイルの読み込み中は、DOS が割り込みを許可します。関数から戻るときは、呼び出し時の割り込み許可状態に戻します。
- SCREEN 5 の 1 画面 (26.5KB) の読み込みには、MSX2 で約 3.3 秒、turbo R で約 1.5 秒かかります (openMSX のフロッピーディスクで測定。ディスクの読み込みが律速)。
- msxrom では使用できません (ファイル関数が無いため、ビルドするとアセンブルエラーになります)。

#### 注意

- 描画系の関数は、VDP にコマンドを発行すると、その終了を待たずに戻ります (次のコマンドを発行する前に待ちます)。そのため、`VDP_` の関数の後に、BIOS 経由で VRAM・VDP にアクセスする関数 (`MSX_SCREEN`・`MSX_VWRITE`・`MSX_VFILL`・`SET_VDP_REG` など) を使うときは、先に `VDP_WAIT()` を呼んでください。
- SCREEN 5・8 で VRAM に書き込むときは、`MSX_VWRITE`・`MSX_VFILL` (BIOS 経由で、アドレスは 16 ビット) ではなく、`VDP_PUT` などの `VDP_` の関数を使ってください。
- 各ページの表示領域より下の部分 (行番号 212〜255。SCREEN 5 のページ 0、SCREEN 8 のページ 1 など) には、BIOS のスプライトテーブルやパレットテーブルがあります。`VDP_CLS` はこの部分を消去しません。`VDP_BFILL` などでこの部分に描画すると、スプライトの表示が崩れることがあります。
- `VDP_VSCROLL` で縦スクロールすると、VDP がページの 256 ライン全体をスクロールするため、この部分 (行番号 212〜255) も画面の下から表示されます。スプライトテーブルなどがそのまま見えるので、ゴミのように見えます。
  - スプライトを使わない場合は、スプライトを非表示にしてから (`SET_VDP_REG(8, MEM[$FFE7] OR 2)` で R#8 の SPD を立てる)、このラインを背景色で塗りつぶせば見えなくなります (`examples/MSX2VDP.SL` を参照)。`SET_VDP_REG` の前に `VDP_WAIT()` を呼んでください。
  - スプライトを使う場合は、テーブルを塗りつぶすとスプライトが崩れるため、このラインは塗りつぶせません。
- `MSXGRP.LIB`・`libmsx_spdrv` のスプライト機能は SCREEN 1・2 用で、SCREEN 5〜8 にはまだ対応していません。
- VDP の I/O ポート (98H〜9BH) に直接書き込みます。BIOS を経由しないので、スロットの切り替えは発生しません。
- VDP のポートにアクセスする短い間だけ、割り込みを禁止します (BIOS の割り込み処理もポートを読むため)。割り込み禁止の状態で呼んだ場合は、禁止のまま戻ります。割り込み処理の中から `VDP_` の関数を呼ばないでください。
- 終了時 (msx2・msxlsx) には、R#8 (スプライト非表示の SPD など) をプログラム開始時の値に戻し、実行中の VDP コマンドを停止し、縦・横スクロールを 0 にし、パレットを初期値 (BIOS の `INIPLT`) に戻します。プログラムの実行前に DOS でパレットを変更していた場合も、初期値に戻ります。msxrom ではこの後始末を行いません。
  - 後始末を行うのは、`VDP_` の関数を使うプログラムだけです。`VDP_` の関数を使わずに `SET_VDP_REG` で変更したレジスタは元に戻しません。
  - `#MODULE` の中でだけ `VDP_` の関数を使うプログラムには、この後始末が付きません (モジュールが入れ替わった後に、そのコードへ飛ばないようにするため)。後始末が必要な場合は、本体でも `VDP_WAIT()` などを 1 度呼んでください。描画系の関数は、モジュールの中だけでも使えます。
- VRAM が 64KB の MSX2 では、SCREEN 5 のページ 2・3 と SCREEN 8 のページ 1 がありません (描画すると、ほかのページに重なります)。
- サイズ: `VDP_` の関数を 1 つ使うと約 450 バイト増え、すべて使うと約 2.3KB になります。WORK は約 30〜80 バイトです。`VDP_` の関数を使わないプログラムでも、終了時の後始末の分 (コード 17 バイト・WORK 2 バイト) だけ増えます。
- サンプル: `examples/MSX2VDP.SL` (枠・直線・透明色付きのコピー・スクロール)、`examples/MSX2PIC.SL` (SCREEN 5 の画像ファイル `PIC.SC5` を `VDP_BLOAD` で読み込む)。

### msx2 の COM を ROM カートリッジにする (`--emit romdisk`)

```
slangbuild GAME.SL -E msx2 --emit romdisk                     # GAME.ROM (8K バンクのメガ ROM)
slangbuild GAME.SL -E msx2 --emit romdisk --rom-type 32k      # 通常の 32KB ROM
slangbuild GAME.SL -E msx2 --emit romdisk --romdisk-add MAP.DAT --romdisk-add PIC.DAT
```

ビルドした COM を ROM 内のディスク (ROM ディスク) に格納し、ROM カートリッジのイメージ (`.ROM`) を出力します。ROM ディスクには [Tablacus DISK ROM Lite](https://github.com/tablacus/TablacusDiskRomLite) を使い、ディスクからは [似非DOS for MSX](https://github.com/tablacus/dosformsx) (MSX-DOS1 互換) が起動します。

- COM はディスクに `AUTOEXEC.COM` という名前で格納され、似非DOS の起動後にそのまま実行されます。終了後のプロンプトで `AUTOEXEC` と入力すれば、もう一度実行できます。
- `--romdisk-add` で追加したファイルは、プログラムから `FOPEN`・`FREAD` で読み込めます。
- `#MODULE` のオーバーレイは、`M0.BIN`・`M1.BIN`… という名前でディスクに格納されます (lsx 環境と同じ命名規則)。プログラムはこの名前で読み込みます。

`--rom-type` で ROM の形式を選べます。

| 指定 | ROM | サイズ | カートリッジの形式 |
|---|---|---|---|
| `8k` (既定) | DISK ROM Lite の 64KB 対応版 + 720KB のディスク | 728KB | 8K バンクのメガ ROM (ASCII-8K・Konami・Konami SCC)。ESERAMair では DIP スイッチをすべて OFF |
| `16k` | DISK ROM Lite の 32KB・16K バンク用 + 720KB のディスク | 728KB | 16K バンクのメガ ROM (ASCII-16K) |
| `32k` | DISK ROM Lite の 32KB 用 + 24KB のディスク | 32KB | 通常の 32KB ROM (16K バンクでも動作)。似非DOS などを除き、ファイルに使えるのは約 16KB |

DISK ROM Lite と似非DOS は `tools/romdisk/` に同梱しているので (リポジトリと配布 zip の両方)、事前の準備は不要です。入手元とライセンスは [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) を参照してください。

注意:

- RAM が 64KB 必要です (似非DOS の動作条件)。
- ROM ディスクには書き込めません。`FOPEN` でファイルを新規作成したり、書き込み用に開いたりすることはできません。
- 出力した ROM には DISK ROM Lite と似非DOS (どちらも MIT ライセンス) が含まれます。配布するときは、`.ROM` と同じ場所に出力される `<名前>.ROM.LICENSES.txt` (2 つの MIT ライセンス文) を添付してください。
- 動作確認した環境: openMSX (C-BIOS の MSX1・MSX2+)、実機の OneChipBook と ESERAMair (8K)。

### msxlsx

以前のバージョンとの互換性のために残している環境名で、ライブラリもメモリの配置も msx2 と同じです。env_type と os_type は、以前と同じ 4 と 3 です。以前の msxlsx は LSX-Dodgers の MSX 版向けの別の環境でしたが、現在は msx2 と同じになったため、次の 3 点が以前と異なります。

- `CONST ASM MSXROMADR` の指定は不要になりました。指定しても使われません。プログラムは常に 0100H から実行されます。
- `FSEEK(f, offset, 2)` (ファイルの末尾から) の位置は「末尾 + offset (符号付き)」です。以前の msxlsx と lsx では「末尾 − offset」でした。
- MSX-DOS2・Nextor では、ファイルの関数がファイルハンドルを使います。そのため、サブディレクトリ内のファイルも開けます。

## msxrom ( MSX )

MSXのROMカートリッジ用の環境です。

現状では32kbのROM用となっており、ORGは$4000で、$8000からの16kbは、$4000からの16kbと同じスロットに設定されます。

RAM(WORK)は$C000からになります。

- 初期値の付いた変数も RAM (WORK) に配置され、プログラムの開始時に ROM から初期値がコピーされます。そのため、これらの変数は実行中に書き換えられます。
- slangbuild は、コード (ROM) が 4000H〜BFFFH (32KB) に、WORK とスタック (512 バイト) が C000H〜F37FH に収まるかを確認します。
- キー入力: `INKEY(0)` は、押されているキーがあればその文字を返し、なければ待たずに 0 を返します。`INKEY(1 以上)` は、キーが押されるまで待ちます (BIOS の CHSNS・CHGET を使います)。
- 1 行入力 (`GETL`・`GETLIN`・`LINPUT`・`INPUT`) は、最大 80 文字です。80 文字を超えて入力しようとすると、文字は入らずに BEEP が鳴ります。BS で 1 文字消え、ESC で入力を取り消します (戻り値は lsx と同じです)。`LINPUT` は `GETLIN` と同じ動作で、入力した文字列を指定した領域に格納し、文字数を返します。画面の同じ行に先に表示した文字 (プロンプトなど) は含みません。
- `LOCATE(x, y)` の座標は、ほかの環境と同じく 0 から数えます。以前のバージョンでは 1 つずれていました。
- `SCREEN(x, y)` は、画面の座標 (x, y) にある文字のコードを VRAM から読んで返します (SCREEN 0・1)。
- `STRIG(n)` でトリガーボタンの状態を読めます (msx2 の節と同じ)。
- MSX2 の VDP の関数 (`VDP_CLS`・`VDP_PSET` など。msx2 の節の「MSX2 の VDP」を参照) も使えます。ただし、msx2・msxlsx で行う終了時の VDP の後始末 (VDP コマンドの停止、スクロールのリセット、パレットの初期化など) は行いません。

## pc80mk2 (PC-8001mkII)

PC-8001mkII用の環境です。

基本的に前半の$0000〜$7FFFはROMの想定で動作し、PRINT文などはBIOS部を利用して動作します。

ただし、BIOS部を使っている関数を使わない場合は、動的に該当部分をRAMに切り替える事で64KBの空間を自由に使う事が出来ます。

現状、PRINT文は動きますが、INPUTや、キー入力関連については未実装となります。

## pc80mk2x (PC-8001mkIIの全メモリRAM版)

PC-8001mkII用の環境ですが、「pc80mk2」環境と異なり、全てのメモリ領域がRAMになります。

その関係で、本来はROM部にある文字表示処理などのBIOS機能をRAM側に持ってきています。

BIOS処理については比較的汎用的に作られており、PC-8001版のOS「S-OS」をカスタマイズしたものです。

そのため、pc80mk2環境では(手抜きのため)未実装のキー入力関連の処理なども問題なく動作します。

`slangbuild` (および `Makefile.dist build / run / disk_image ENV=pc80mk2x`) は、メイン .cmt の直後に **XBIOS.CMT (= 0000H 配置の bootstrap binary)** を自動的に結合します (= 旧 `COPY /B PROG.CMT+XBIOS.CMT GAME.CMT` 手動結合の内製化)。`#MODULE` を使った overlay も同じ .cmt に結合されます。

SD カード経由でロードする場合は `pc80mk2xsd` 環境を選択してください。`slangbuild` が main `.cmt` + 各 overlay (`M0.BIN`, `M1.BIN`, ...) + `XBIOS.CMT` を出力ディレクトリに**個別配置**するので、出力ディレクトリ全体を SD カードに置けば動作します。`PC8001_SD` 定数は env により自動的に定義されるため、SL コードで `CONST ASM PC8001_SD = 1;` を書く必要はありません。

## pc88mk2sr (PC-8801mkIISR)

PC-8801mkIISR用の環境です。

ORGは$1A00となっており、ディスクベーシックの環境上で動作する想定となっています。

PRINT文はテキストVRAMへの直接書き込みで実現しています。また、VSYNCはV-BLANK割り込みを利用して実装されています。

現状、基本的な文字表示とディスクアクセス機能が実装されていますが、キー入力関連については未実装となります。

## mz25iocs ( SHARP MZ-2500 BASIC / IOCS )

MZ-2500 の BASIC システム / IOCS 上で動作させるための最小環境です。

PRINT・INKEY のみ IOCS (`RST 18H`) 経由で実装しており、その他の入力系 (LINPUT / GETL / GETLIN / INPUT) は呼ばれた場合 ESC キャンセル相当の値を返す stub 実装になっています。グラフィック関連も未実装です。

D88 イメージ作成には外部ツール `mzd88` (issaUt/mz2500-tools の C 実装、MIT、`tools/mzd88-{rid}` として 4 platform binary を同梱) を使用し、`mzd88 -blank` で空 D88 を都度生成して main bin (`PROG.OBJ`) と起動用 BASIC ローダ (`runtime/mz2500/J8000.bas.bsd`) を格納します。BASIC ローダは `&H8000` にバイナリをロードして `CALL` する最小のコードで、`mz25iocs.env` の `default_org: "$8000"` と整合しています。

詳細は [docs/MZ2500.md](docs/MZ2500.md) を参照してください。

## mz25slash / mz25slash6/7 ( SHARP MZ-2500 slash )

`mz25slash` は 4000H 開始の slashAPP、`mz25slash6` / `mz25slash7` は 6000H 開始の外部コマンド (ABI6 / ABI7) 用です。slashAPP では `slash/NATIVE_APP.LIB`、外部コマンドでは `slash/APP.LIB` を使います。

MZ-2500 専用 OS slash 上で動作させる環境です。ファイルシステムは BASIC-M25/S25 のシステムを利用しています。slash向け外部コマンドは、`#include "slash/APP.LIB"` を使ってビルドしてください。詳細は [slashサンプルとビルド手順](examples/mz25slash/README.md) を参照してください。


## vgs0 (VGS-Zero)

VGS-Zero用の環境です。

`slangbuild` (および `Makefile.dist build / run / disk_image ENV=vgs0`) は env file (`bin_pad_size: 16384` + `overlay_pad_align: 8192`) に従って、main を 16KB 固定 ROM、各 overlay (`#MODULE`) を 8KB の倍数に切り上げて末尾を 0 で埋めます。VGS-Zero は 8KB 単位の bank switching を持つため、overlay も 8KB 単位に揃える必要があります。bank 切替は `runtime/libvgs0_base.asm` 既存の helper から呼べます。

## zxn (ZX Spectrum Next)

ZX Spectrum Next用の環境です。

ORGは$8000、ワーク領域は$D000からとなっています。

Layer 2グラフィックス、タイルマップ、スプライト、パレット設定、Copperプロセッサなど、ZX Spectrum Next固有の機能に対応したライブラリが用意されています。

サンプルは examples/zxn フォルダにあります。`game.sl` (NextDAW を使う完全版) と `game_nomusic.sl` (NextDAW なし版) の 2 種類が含まれます。

`slangbuild` (および `Makefile.dist build TARGET=examples/zxn/game ENV=zxn`) で `.bin` を出力できます。`slangbuild --emit nex` で、本体・`#MODULE $addr PAGE n` のモジュール・ソースの `//#PAGE ページ ファイル` のデータを入れた `.nex` を直接書けます (docs/SLANG-spec.md の「NEX」)。モジュールをページに入れて `ZXN_MODULE(n)` で付ける見本は `examples/zxn/MODULE.SL` (`make module`) です。`.nex` 形式 (= CSpect 等の実行可能形式) への変換は外部ツール `nexcreator` を使い、`examples/zxn/Makefile` で flow が完結します。

> **注**: `examples/zxn/Makefile` の `make build` (default) は NextDAW なし版 (`game_nomusic.nex`) を build します。NextDAW を含む完全版 (`game.nex`) を build するには `make music` を使い、`examples/zxn/NextDAW_RuntimePlayer_E000.bin` (= NextDAW Runtime Player) を `examples/zxn/` 配下に配置してください。NextDAW ([https://nextdaw.biasillo.com/](https://nextdaw.biasillo.com/)) は外部製品のため配布物には含まれません。**2026-04-30 時点で公式サイトでの入手はできない状態**で、再公開された場合も driver の仕様変更等により `examples/zxn/game.cfg` や `game.sl` の修正が必要となる可能性があります。

## zxs (ZX Spectrum)

素の ZX Spectrum (48K の機械として動くもの。48K・128K・+2・+2A・+3) 用の環境です。

`slangbuild -E zxs NAME.SL -o NAME --emit tape` で、BASIC の読み込み口と CODE の **TAP と TZX** (`NAME.tap`・`NAME.tzx`) を出力します。
zxn の部品のうち、素の Spectrum でも動くもの (表示・キー・計算・FLOAT・`STOP`・`ZXN_VSYNC`・`STICK(0)`・`GETKEY(0〜7)`) が使えます。
Layer 2・スプライト・ファイルなど Next だけの部品を使うと、コンパイルのときにエラーになります。

ORG は $8000、ワーク領域は $D000、スタックの頭は $FD00 です。サンプルは examples/zxs フォルダにあります。詳しくは [docs/ZXS.md](docs/ZXS.md) を参照してください。

## c64 (Commodore 64 / oscar64)

Commodore 64 (6502) 用の環境です。本環境のみ SLANG コンパイラは 6502 アセンブラを直接出力せず、**SLANG → C ソース → oscar64 → .prg** の二段変換で 6502 バイナリを生成します。oscar64 ([https://github.com/drmortalwombat/oscar64](https://github.com/drmortalwombat/oscar64)) は本配布物に含まれないため別途インストールが必要です。drmortalwombat 氏 + oscar64 project に感謝。

事前準備 / 基本 build / 提供 API (= PRINT / INPUT / sprite / joystick / SID 音源 / SIDFX overlay / HVSC SID BGM / KERNAL file I/O 等) / CFUNC 宣言 / サンプル一式 / 制約は [docs/C64.md](docs/C64.md) を参照してください。

# ランタイムについて

SLANG Compilerはランタイムライブラリとして、`runtime/` フォルダ内の `.asm` ファイルを読み込みます。

通常は -E オプションでの環境指定により、適切なライブラリが読み込まれます。

以下、ランタイムライブラリについてまとめます。

## core.asm / runtime.asm (OS依存しないライブラリ)
全環境で読み込まれるライブラリです。

一般的なZ80の環境であれば実行出来るライブラリコードが含まれるファイルです。

例えば掛け算や割り算など、OSなどの環境に関わらないルーチンはこちらに含まれています。

## LSX-Dodgers関連ライブラリ
* liblsx_base.asm — LSX-Dodgers用の標準的な処理
* liblsx_print.asm — 文字表示関連処理
* liblsx_input.asm — 入力関連処理
* liblsx_file.asm — ファイル入出力関連処理

## S-OS関連ライブラリ
* libsos_base.asm — 機種非依存S-OS用の標準的な処理
* libsosx1_base.asm — X1（およびX1turbo）用S-OSの標準処理（CTC検出・割り込みベクタパッチ付き）
* libsos_print.asm — 文字表示関連処理
* libsos_input.asm — 入力関連処理
* libsos_file.asm — ファイル入出力関連処理
* libsos_pcg.asm — PCG関連処理（X1依存のため `sosx1` 環境でのみ利用可）

## X1関連ライブラリ
* libx1_base.asm — X1固有のライブラリ（VSYNC_CHECK、VSYNC、VSYNC1）
* libx1_pcg.asm — PCG関連処理
* libx1_psg.asm — PSG音楽/効果音再生ライブラリ
* libx1_magic.asm — グラフィックパッケージMAGIC
* libx1_grp.asm — X1専用グラフィックライブラリ（マウスライブラリ含む）
* libx1_sgl.asm — X1 SGLライブラリ

## 汎用ライブラリ
* libfloat.asm — 24bit浮動小数点演算
* libcompress.asm — 圧縮データ解凍（lze、LZEe、LZEee f5、ZX0対応）
* libsoroban.asm — 実数演算ライブラリSOROBAN

## MSX関連ライブラリ
* libmsx2_base.asm — MSX の DOS 用 (msx2・msxlsx。割り込みの入口・BDOS の入口・終わるときに戻す)
* libmsxrom_base.asm — MSX ROMカートリッジ用
* libmsxrom_print.asm — MSX ROM環境用文字表示
* libmsxrom_input.asm — MSX ROM環境用入力
* libmsx2_file.asm — MSX-DOS2用ファイル入出力
* libmsx_grp.asm — MSXグラフィック
* libmsx_vdp.asm — MSX2 の VDP (SCREEN 5・8 に描く・パレット・表示ページ・スクロール)
* libmsx_psg.asm — MSX PSG音楽/効果音
* libmsx_spdrv.asm — MSXスプライトドライバ
* libmsx_iot.asm — MSX IoT

## PC-8001mkII関連ライブラリ
* libpc80mk2_base.asm — PC-8001mkII固有のライブラリ
* libpc80mk2_print.asm — BIOS部を使ったPRINT関連処理
* libpc80mk2_sound.asm — サウンド関連 (PCG-8100 後期 / PCG-8200 / PCG-8800 系互換ボード = PSA3.0 等が搭載する 8253 PIT で 3 ch 矩形波同時発音、`SND_PLAY` / `SND_SEPLAY` で BGM + SE 同時再生に対応)。MML を ASM data に変換する `tools/mml2sound.py` と、サンプル MML `examples/pc80mk2/chouchou.mml` (+ 詳細は `examples/pc80mk2/README.md`) も同梱
* libpc80mk2xbios_base.asm — 全RAM版XBIOS

## PC-8801mkIISR関連ライブラリ
* libp88_base.asm — PC-8801mkIISR固有のライブラリ
* libp88_print.asm — テキストVRAM直接書き込みPRINT処理
* libp88_file.asm — ディスクアクセス関連

## ZX Spectrum Next関連ライブラリ
* libzxn_base.asm — ZX Spectrum Next固有のライブラリ
* libzxn_print.asm — 文字表示関連処理
* libzxn_input.asm — 入力関連処理
* libzxn_file.asm — esxDOSファイルアクセス
* libzxn_nextdaw.asm — NextDAW音楽再生ドライバ
* libzxn_norom.asm — ROM に頼らない部品 (`CONST __NOROM`・`CONST __LOWRAM`)
* libzxs.asm — 素の ZX Spectrum (zxs) の部品 (ROM の字の PRT、素の Z80 の IM 2 の始まり)

## VGS-Zero関連ライブラリ
* libvgs0_base.asm — VGS-Zero固有のライブラリ
* libvgs0_print.asm — VGS-Zero文字表示処理

## X1におけるゲームループの処理

turboではないX1は、一定間隔でゲームなどの処理ループを回すのが大変面倒になっています。これはX1に一定時間おきに発生する割り込みが存在せず、全ての時間管理を自力で行う必要があるためです。

本コンパイラのライブラリには、処理ループを一定に保つための関数がいくつか用意されています。

* VSYNC(num) — numフレーム待ちます
* VSYNC_CHECK() — 1/62秒より短い間隔で呼び続ける事でVBLANK検出を行います
* VSYNC1() — 単純に1フレーム待つ関数です

VSYNC(num)及びVSYNC_CHECK()関数内でVBLANK期間に入った場合、自動的にSLANGで定義した関数「VSYNC_PROC()」が呼ばれます(各自定義してください)。

## X1 グラフィックライブラリ (include/*.LIB)

ランタイム ASM とは別に、X1 用のグラフィック層 SLANG ライブラリを `include/` に用意しています。`#include NAME.LIB` で取り込みます。

| ライブラリ | 役割 | サンプル + リファレンス |
|---|---|---|
| `TILELIB.LIB` | PCG + テキスト VRAM を使った**背景タイルマップ**レイヤ | [examples/tile/README.md](examples/tile/README.md) |
| `SPRLIB.LIB` | グラフィック VRAM にダブルバッファで描く**前景スプライト**レイヤ (最大 8 枚 / 16x16) | [examples/spr/README.md](examples/spr/README.md) |
| `CHIPLIB.LIB` | マップ + チップスプライト + マスク + アニメを GVRAM 一括管理する**全部入り**総合描画 | [examples/chip/README.md](examples/chip/README.md) |
| `TILESPR.LIB` | TILELIB + SPRLIB 併用時のページ同期ヘルパー (統合 shim) | [examples/tilespr/](examples/tilespr/) |
| `UILIB.LIB` | GVRAM に文字・塗り・枠を描く**静的 HUD 専用**レイヤ (両ページ同時書き込み, 256 glyph フォント内蔵) | [examples/ui/README.md](examples/ui/README.md) |
| `VHDPC.LIB` | VHDpc の I/F カードで**ビデオディスクのプレーヤー**を操作する (x1native 系の環境だけ) | [examples/vhd/README.md](examples/vhd/README.md) |
| `X1TV.LIB` | テレビやビデオの映像に X1 の画面を重ねる**スーパーインポーズ** (x1native 系の環境だけ) | [examples/vhd/README.md](examples/vhd/README.md) |

各 README が API リファレンス兼チュートリアルを兼ねています。データ
フォーマット、引数の単位 (4 ドット / キャラクタ / スーパーチップ)、初期化
順序、VVRAM 上書き手順などはそちらを参照してください。

UILIB は SPRLIB と組み合わせる場合、UI 領域にスプライトを侵入させない
制約があります (画面端に HUD を寄せる運用)。詳細は UILIB の README を
参照してください。

## 環境ファイル及びランタイムのパスについて

各環境ファイル(*.env)は `runtime/env/` フォルダに、ランタイムライブラリ(*.asm)は `runtime/` フォルダに配置されています。

検索順序:
1. ソースファイルのあるディレクトリ
2. -I / -L で指定されたパス
3. $SLANG_HOME/{include,lib,runtime}
4. ~/.config/SLANG/
5. <compiler_dir>/../share/slang/

# 環境構築とSLANGプログラムのビルド方法

SLANG Compilerは、Windows/macOS/Linuxでクロスプラットフォームにインストール・ビルドできます。

## 配布 zip からのインストール

[GitHub Releases](https://github.com/h-o-soft/SLANG-compiler/releases) から OS 別の zip をダウンロードし、次の順に実行します。

1. zip を展開する
2. `setupenv` で外部ツールをダウンロードする
3. `install` でインストールする

`install` は、展開したディレクトリの `tools/`・`images/` をインストール先にコピーします。`setupenv` でダウンロードしたツールやディスクイメージもこのときにコピーされるため、`setupenv` は `install` より先に実行してください。

### Linux / macOS

```
unzip SLANG-compiler-<version>-<OS>.zip -d SLANG
cd SLANG
./setupenv.sh     # 外部ツールのダウンロード (tools/・images/ に配置)
./install.sh      # インストール (~/.local/bin と ~/.config/SLANG)
```

`setupenv.sh` の実行には curl・unzip・tar が必要です。

mono は、S-OS 用のディスクイメージ (sos / sosx1 / sosmz2500 の `--emit disk` で使用) の作成にだけ使います。mono がインストールされていない場合、`setupenv.sh` はこのディスクイメージの作成を省略して処理を続けます。あとで mono をインストールしてから `setupenv.sh` を再実行すれば作成できます。

Linux / WSL の mono には日本語のコードページ (CP932) が含まれていないことがあり、その場合はこのディスクイメージの作成に失敗します。Debian / Ubuntu では `sudo apt install libmono-i18n4.0-all` でインストールしてください。

### Windows (コマンドプロンプト)

```
mkdir SLANG
tar -xf SLANG-compiler-<version>-win-x64.zip -C SLANG
cd SLANG
setupenv.bat      REM 外部ツールのダウンロード (tools\・images\ に配置)
install.bat       REM インストール (%USERPROFILE%\.local\bin と %USERPROFILE%\.config\SLANG)
```

zip の展開は、エクスプローラーの「すべて展開」でもかまいません。`setupenv.bat` の実行には curl と tar が必要です (どちらも Windows 10 1803 以降に標準で入っています)。

### setupenv でダウンロードするものと、zip に同梱しているもの

| ツール・ファイル | 用途 | 入手方法 |
|---|---|---|
| AILZ80ASM | アセンブラ (すべての環境で必要) | setupenv で取得 |
| NDC | lsx / x1 / MSX 系の `--emit disk` | setupenv で取得 |
| HuDisk | sos / sosx1 / sosmz2500 の `--emit disk` | setupenv で取得 |
| `images/templates/SOSPROG.D88` | S-OS 用ディスクイメージのテンプレート (作成に mono が必要) | setupenv で取得 |
| `images/dosformsx.dsk` | MSX-DOS 系のディスクイメージ | setupenv で取得 |
| `tools/romdisk/` (Tablacus DISK ROM Lite・似非DOS for MSX) | msx2 / msxlsx の `--emit romdisk` | zip に同梱 |
| RunCPM、mzd88、udostool、LSX-Dodgers 起動ディスクのテンプレートなど | cpm の実行、MZ-2500・PC-8801mkIISR・lsx・x1 のディスクイメージ作成 | zip に同梱 |

setupenv でダウンロードするツールは、ライセンスの都合で zip には同梱していません。zip に同梱しているものの入手元とライセンスは [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) を参照してください。

`setupenv` より先に `install` を実行した場合は、アセンブラが見つからないというエラーで中断します。先に `setupenv` を実行してから、もう一度 `install` を実行してください。`install` の後で `setupenv` を実行した場合も、`install` をもう一度実行すればツールがインストールされます。

`--asm` でアセンブラを指定するなど、`setupenv` を使わずにインストールしたい場合は、`--no-tools-check` を付けて実行します (`./install.sh --no-tools-check` / `install.bat --no-tools-check`)。

### install のオプション

```
./install.sh                              # Linux / macOS (ユーザーローカル、sudo 不要)
install.bat                               # Windows
sudo ./install.sh --prefix /usr/local --config-dir /usr/local/share/slang --force
                                          # システムワイド (sudo 必須、CONFIG_DIR
                                          # も必ず明示しないと sudo の HOME=/root 問題)
./install.sh --uninstall                  # アンインストール
./install.sh --dry-run                    # 何が起こるか事前確認
./install.sh --help                       # 全オプション
```

default では Linux/macOS は `~/.local/bin` (binary) + `~/.config/SLANG/` (lib)、Windows は `%USERPROFILE%\.local\bin\` (binary) + `%USERPROFILE%\.config\SLANG\` (lib) に配置されます (= 両 OS で `~/.local/bin` 系に揃え、uv / pipx 等の CLI ツール慣習に整合)。

互換: `make setup-tools` / `make install` / `make uninstall` も従来通り動作します (内部で setupenv・install.sh・install.bat を呼ぶ wrapper)。**Make 経由は `--force` 既定 ON のため uninstall 時の確認 prompt は出ません**。

## ソースからビルドする場合

### 前提条件

- **.NET 10 SDK** (必須) — slangc / slangbuild のビルドに必要
- **Python 3.x** (一部の機能で必要)
  - PCG / フォント変換ツール (`tools/png_to_asm.py`, `tools/charmap-encode.py`)
  - これらを使わない通常のコンパイル / 単一バイナリ実行には不要
- **mono** (Linux / macOS で .NET assembly な disk ツール `HuDisk.exe` / `udostool.exe` を起動する場合に必須)
  - `setupenv.sh` が S-OS template 生成のため `HuDisk.exe` を mono 経由で実行する。Windows は .NET Framework で直接実行されるため不要
  - **sos / sosx1 / sosmz2500** 環境で `slangbuild --emit disk` を使う場合 (= HuDisk.exe 起動)
  - **pc88mk2sr** 環境で `slangbuild --emit disk` を使う場合 (= udostool.exe 起動、Bookworm's Library 由来の汎用ディスクルーチン用ツール)
  - lsx / x1 の ndc 経路だけ使うなら mono 不要
  - **Linux / WSL**: デフォルトの mono は日本語 (CP932) コードページを含まないため、HuDisk が `Encoding 932 data could not be found` で失敗します。Debian/Ubuntu では `sudo apt install libmono-i18n4.0-all` で別途インストールしてください。macOS の Homebrew mono にはデフォルトで含まれているため不要

### ビルドとインストール

```
make compile              # コンパイルのみ（SLANGTEST.SL）
make asm                  # コンパイル＋アセンブル
make run                  # コンパイル＋アセンブル＋エミュレータ実行
```

別のソースファイルをビルドする場合:

```
make TARGET=examples/STARS ENV=lsx compile
make TARGET=examples/STARS ENV=x1 run
```

#### 利用可能な環境(ENV)

| ENV | 対象環境 |
|-----|---------|
| lsx | LSX-Dodgers (標準) |
| x1 | SHARP X1 (LSX-Dodgers + X1専用最適化) |
| x1native | SHARP X1 (OS なし、 cassette tape boot) |
| x1native_slfs | SHARP X1 (OS なし、 SLFS disk image 出力) |
| sos | S-OS（機種非依存） |
| sosx1 | S-OS for SHARP X1（X1固有ライブラリ同梱・従来のsos互換） |
| msx2 | MSX-DOS2 |
| msxrom | MSX ROMカートリッジ |
| msxlsx | msx2 と同じ (互換のための名前) |
| pc80mk2 | PC-8001mkII |
| pc80mk2x | PC-8001mkII (XBIOS 直接環境) |
| pc80mk2xsd | PC-8001mkII (XBIOS 直接環境、SD カード経路) |
| pc88mk2sr | PC-8801mkIISR |
| sosmz2500 | S-OS for SHARP MZ-2500 (X1 SOSPROG 共用、HuDisk D88 作成) |
| mz25iocs | MZ-2500 BASIC / IOCS 直接環境 (mzd88 で D88 作成) |
| vgs0 | VGS-Zero |
| zxn | ZX Spectrum Next |
| zxs | ZX Spectrum (48K・128K・+2A。TAP・TZX 出力) |
| cpm | CP/Mエミュレータ (RunCPM 同梱) |

### エミュレータの設定

`Makefile` 内の `EMU` 変数を環境に合わせて編集してください。
ただし `ENV=cpm` および `ENV=lsx` は `tools/runcpm/` 以下に同梱された
RunCPM (MIT) を自動的に使うため、特別な設定は不要です。

### ディスクイメージの準備

`slangbuild --emit disk` (Makefile.dist の `disk_image` ターゲット経由) は
**pristine な template ディスクイメージ** を `images/templates/` から読み、
**出力先** `images/<env>PROG.d88` 等にコピーしてから main + overlay を書き込みます
(template 自体は不変、`Makefile.dist` の `DISK_IMAGE` 変数で出力先を上書き可能)。

template の入手:

| 環境 | 出力先 (`DISK_IMAGE`) | template (`disk.template`) | 入手方法 |
|------|----------------------|---------------------------|---------|
| lsx / x1 | `images/LSXPROG.d88` | `images/templates/LSXPROG.D88` | repo 同梱 |
| sos / sosx1 / sosmz2500 | `images/SOSPROG.D88` | `images/templates/SOSPROG.D88` | setupenv (`make setup-tools`) で取得 (S-OS 配布物 + AUTOEXEC.BAT 注入、mono が必要)。MZ-2500 では本ディスクを B ドライブに挿入し X1 用 SOSPROG から呼び出す運用 |
| pc88mk2sr | `images/PC88MK2SR.d88` | `images/templates/PC88MK2SR.D88` | repo 同梱 (Bookworm's Library 由来、`THIRD_PARTY_NOTICES.md` 参照) |
| x1native_slfs | (slfs-pack による生成) | (template 不要) | `slfs-pack` で都度生成 (= pristine 2D D88 を内部生成し、 main + asset を pack) |
| mz25iocs | `<output dir>/M25PROG.d88` | (template 不要) | `mzd88 -blank` で都度生成、`runtime/mz2500/J8000.bas.bsd` を起動用 BASIC ローダとして格納 |
| MSX-DOS 系 | `images/dosformsx.dsk` | `tools/disk-add-overlays.py` 経路 | setupenv (`make setup-tools`) で取得 |

# LSX-Dodgersバージョン依存について

lsx環境およびx1環境のランタイムは、LSX-Dodgers の作業領域を読み書きしています。**LSX-Dodgers 1.61a 以上**で動きます。

作業領域は 256 バイト境界にあり、その上位バイトは `($0001)`（WBOOT の飛び先）の上位バイトと同じです（LSX-Dodgers の LDMAP.TXT）。作業領域の中の位置は 1.61a 以降の版と、X1・MZ-700/1500・PC-8801mkIISR・MSX の各機種で同じです。ランタイムは起動時に作業領域の番地を控え、そこからの位置で読み書きするので、版や機種で作業領域の番地が変わっても動きます（X1 版は 1.61c 以降 `$EE00`、1.61a・1.61b は `$F400`）。

読み書きしている所（位置は作業領域の先頭から）:

| ファイル | 内容 | 位置 |
|----------|------|-------------|
| `runtime/liblsx_base.asm` | CTCベクタ初期化 | `+$C0`（CTC0） |
| `runtime/liblsx_base.asm` | INKEY(0)リアルタイムキー入力 | `+$92`（`_KEYD`、押しているキー）。初回呼び出し時に `_DOSVER` で LSX-Dodgers かどうかを見て、LSX-Dodgers でなければ読まない。MSX 版の LSX-Dodgers はここを書かないので、押しっぱなしは効かない |
| `runtime/libx1_print.asm` | テキストカーソルVRAMアドレス | `+$8E`（`_TXADR`）。BDOS入力とVRAM直接出力のカーソル位置を同期 |
| `runtime/libx1_print.asm` | WIDTH 40/80切替時のワーク同期 | `+$B0`〜（`CRTCD`。`_WIDTH`・`_PAGE_MINUS`・`_WIDTH_MINUS` など）、`+$97`（行数） |
| `runtime/libx1_base.asm`・`runtime/libx1_psg.asm` | CTCのポート（PSG再生ライブラリなど） | `+$8C`（`_CTC`） |

LSX-Dodgers は [LSX-Dodgersのリリースページ](https://github.com/tablacus/LSX-Dodgers) から入手できます。

# 更新履歴

[CHANGELOG.md](CHANGELOG.md) を参照してください。

# ライセンス

MIT License

Copyright (c) 2022-2026 H.O SOFT / OGINO Hiroshi and contributors

詳細は [LICENSE](LICENSE) ファイルを参照してください。

ただし `runtime/libfloat.asm` (と古い `obsolete/libdef/libfloat.yml`) は z80float (https://github.com/Zeda/z80float) を元にしたもので、slang で変えた所も含めてファイルごと Apache License 2.0 です。全文は [LICENSE-APACHE-2.0.txt](LICENSE-APACHE-2.0.txt) にあります。それ以外の slang 独自の部分は MIT、第三者由来の部分はそれぞれの表示に従います ([LICENSE](LICENSE) の頭と [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) を見てください)。

FLOAT の計算や表示 (hubasic2sl で変換したプログラムの浮動小数・`RND` を含む) を使ったプログラムには、`runtime/libfloat.asm` のコードが入ります。そのプログラムを配るときは、`LICENSE` (全体) と `LICENSE-APACHE-2.0.txt` を添えてください。

配布物に同梱される第三者由来の成果物 (= Bookworm's Library / XBIOS / LSXPROG 等) の出典・許諾情報は [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md) に記載しています。RunCPM や UI フォントのように LICENSE 全文を別ファイルで同梱しているもの (= `tools/runcpm/LICENSE` / `assets/ui/LICENSE.font`) は各 LICENSE ファイルを参照してください。

# 更新履歴

## Version 0.30.0

### 動きが変わること (前の版から書き換えが要るかもしれないもの)

- ランタイムに関数が増えたので、同じ名前の関数を自分で書いて呼んでいるプログラムは、ランタイムの関数と両方が出てアセンブルで止まることがある。関数の名前を変える。
  増えた名前は下の各節にある。ランタイムが中で使う名前 (zxn の `L2_BEGIN`・`ZXN_FRAMETICK`、msx2 の `M2BDOS`・`MSXTIMIHOOK`、lsx 系の `FWORKX`・`LSXWORK` など) も避ける
- 全部の Z80 の env: `GETREG()` の後の `^A` は、CF が 1 でも A の値だけになる (前は 256 + A)。システムのワークが 18 バイトから 19 バイトになり、
  `_CARRY` から後ろのワークの番地が 1 つ後ろにずれる。ワークの番地を数で書いている ASM は直す。ラベルで参照していれば変わらない (#317)
- msx2・msxlsx: プログラムは 0100H から動き、プログラムと WORK は 0100H〜CDFFH (約 51KB) に収める。slangbuild がこれを確かめるので、
  0.29.0 でビルドできていた 51KB を越えるプログラムはビルドできなくなる (#321・#329)
- msx2・msxlsx: `MSX_VWRITE` はプログラムから見えるメモリを転送する。0000H〜3FFFH を渡して BIOS の ROM の中身 (フォントなど) を転送していたプログラムは、
  `MSX_VWRITE_BIOS` に替える。替えないと、エラーにならずに画面が崩れる (#329)
- msx2・msxlsx: `#ASM` から `CALL 5` で BDOS を呼んでいるプログラムは `CALL BDOS` に替える。PSG のドライバを使うとき、BDOS の中で割り込みからドライバが呼ばれると暴走することがある (#329)
- msx2・msxlsx: 終わるとき (MAIN から戻る・`STOP`・ウォームブート・MSX-DOS2 の中断) に、H.TIMI と画面のモードを開始時の状態に戻し、PSG の音量を 0 にする。
  `VDP_` の関数を使うプログラムは、VDP コマンドを止め、スクロールを 0・パレットを初期値・R#8 を開始時の値に戻す。終わった後に画面のモードやパレットが残ることを前提にしたプログラムは動きが変わる (#321・#331・#339)
- msx2・msxlsx・msxrom: `CONST __STACKTOP` はエラーになる。この行を消す (#324)
- msxlsx: msx2 と同じライブラリ・同じメモリの配置になった。いつも 0100H から動くので、`CONST ASM MSXROMADR` は要らなくなり、書いても使われない。
  MSX-DOS2・Nextor の上ではファイルハンドルを使い、サブディレクトリのファイルも開ける (#323)
- msx2: `FSEEK` が指定した起点 (whence) を使うようになった。前は offset の符号で起点を決めていた (0 以上なら先頭から、負なら誤った起点)。
  失敗のときの戻り値は DOS によって違う。無いファイルを `FOPEN` したときは、MSX-DOS2 で FFD7H、MSX-DOS1 で 00FFH を返す (#320・#322)
- msxrom: `LOCATE(x, y)` の位置が 1 つずれていたのを、ほかの env と同じく 0 から数える形にした。ずれに合わせて座標を補正していたプログラムは、その補正を外す。
  slangbuild が、コード (ROM) が 4000H〜BFFFH、WORK とスタックが C000H〜F37FH に収まるかを確かめる (#324)
- MSX のスプライトドライバのモード 2 の内部の名前を `vram_sprite2_*`・`sprite2_*` に変えた。`#ASM` からモード 2 の内部の名前を参照していたプログラムは直す (#325)
- zxn・zxs: `INKEY(n)` (n が 1 以上) は、呼んだ後に押されたキーはすぐ返し、呼んだときにもう押されていたキーは 25 フレーム (約 0.5 秒) 待ってから返す。
  同じキーのくり返しでは 3 フレーム (約 0.06 秒) 待つ。待つ時間は `INKEY` の中だけで数える (前は、押している間に続けて呼ぶと毎回すぐ返した)。
  押し続けている間すぐ返ることを当てにしていたプログラムは `INKEY(0)` を使う。`INKEY(0)` と `GETC` は変わらない (#319)
- zxn・zxs: `COLOR(n)` が効くようになった (前は何もしなかった)。0 以外の値で呼んでいたプログラムは、字の色が変わる (#307)
- x1native_hufs: 256 バイト以上の `FREAD` がエラーで終わったとき、読み先の「返した数」より後ろ 256 バイトまで (頼んだ大きさの中) の中身は決まらない (#340)
- slangbuild: hufs-pack の env の `main_load`・`main_exec` が $0000〜$FFFF の外ならエラーにする (前は黙って 16 ビットに詰めていた) (#302)
- 配布 zip の install.sh・install.bat は、アセンブラ (AILZ80ASM) が無ければ何もコピーせずに止まる。「展開 → setupenv → install」の順に実行する。
  アセンブラを `--asm` で渡すときや CI では `--no-tools-check` を付ける (#341)

### MSX (msx2・msxlsx・msxrom)

- msx2 でグラフィック (`libmsx_grp`)・PSG (`libmsx_psg`)・スプライト (`libmsx_spdrv`) を使えるようにした。PSG は BIOS を通さずにポート A0H・A1H に書く (msxrom・msxlsx も) (#321)
- msx2・msxlsx はプログラムを 0100H からそのまま動かす。割り込みのトランポリンは TPA の上端 (ページ 3) に置く。ランタイムの BDOS の呼び出しは入口 `BDOS` を通し、
  BDOS の中で来た割り込みの PSG のドライバの呼び出しは、BDOS から戻った後に行う。
  ページ 0 の RAM がページ 3 と別の拡張スロットにある機械では、PSG のドライバを組み込むときに `Unsupported slot layout` を出して終わる (#329)
- msx2・msxlsx のファイルの関数は、起動時に MSX-DOS1 (FCB) と MSX-DOS2 (ハンドル) のどちらを使うかを選ぶ。同じ COM が Nextor・MSX-DOS2 と MSX-DOS1 の両方で動く。
  ファイルの関数を使うプログラムは両方の処理を持つので大きくなる (#322)
- msx2・msxlsx で `FDELETE`・`FRENAME`・`FFIRST`・`FNEXT` を使える (#301・#322)
- msx2: `FPUTC` がアセンブルで止まっていたのと、開いていない番号の `FCLOSE` がハンドルを閉じていた (0 なら標準入力) のと、長い名前の `FOPEN` が範囲の外に書いていたのを直した (#320)
- MSX2 の VDP ライブラリ `libmsx_vdp` を足した。SCREEN 5・8 に描く `VDP_CLS`・`VDP_PSET`・`VDP_POINT`・`VDP_LINE`・`VDP_BOX`・`VDP_BFILL`・`VDP_CIRCLE`・`VDP_COPY`・`VDP_PUT`、
  `VDP_LOGOP`・`VDP_WAIT`、パレットの `VDP_PALETTE`・`VDP_PALINIT`、表示ページの `VDP_DISPPAGE`、縦のスクロールの `VDP_VSCROLL`、横のスクロールの `VDP_HSCROLL` (MSX2+・turbo R だけ)。
  msx2・msxlsx・msxrom で使える。y は「ページ × 256 + 行」で、SCREEN 5 では 0〜1023、SCREEN 8 では 0〜511。範囲の外の部分は描かない。MSX1 では何もしない (#331・#332・#337)
- msx2・msxlsx: MSX-BASIC の `BSAVE "名前",始め,終わり,S` で作った画像のファイルを VRAM のページへ読む `VDP_BLOAD` を足した (#336)
- 見本 `examples/MSX2VDP.SL`・`examples/MSX2PIC.SL` を足した (#332・#334・#336)
- トリガーのボタンを読む `STRIG(n)` を足した (msx2・msxlsx・msxrom。n は MSX-BASIC と同じ 0〜4) (#335)
- msx2・msxlsx で、COM を MSX の ROM カートリッジのイメージにする `slangbuild --emit romdisk` を足した。COM を `AUTOEXEC.COM` として FAT12 のディスクに書き込み、
  Tablacus DISK ROM Lite と似非DOS for MSX と合わせた `.ROM` を出す。`--rom-type` は `8k` (既定)・`16k`・`32k`、`--romdisk-add` でファイルを足せる。
  `.ROM` の横に出る `<名前>.ROM.LICENSES.txt` は、配布するときに一緒に付ける (#327・#341)
- msxrom: `INKEY(n)` と `GETL`・`GETLIN`・`LINPUT`・`INPUT` を足した (前は無くてアセンブルで止まった) (#324)
- msxrom の `SCREEN(x, y)` がアセンブルで止まっていたのを直した (#321)
- `PSG_INIT` などを 1 つだけ使うプログラムがアセンブルで止まっていたのと、`SPDRV_MOVE`・`SPDRV2_MOVE` に `RET` が無かったのを直した (#321)
- `PSG_INIT` を 2 回呼ぶと、ドライバが自分を呼び続けていたのを直した (#329)
- スプライトドライバのモード 1 (`SPDRV_*`) と 2 (`SPDRV2_*`) を 1 つのプログラムで使えるようにした (#325)
- グラフィック・PSG・スプライトを使うプログラムを slangbuild でビルドすると、`area check: symbol __STACKTOP not found` で止まっていたのを直した (#326)
- `MSXGRP.LIB`: `SPMAN_ALLOC_PAT` がフォントなどを壊していたのを、パターンを 3800H から順に書くように直した。`SPMAN_UPDATE` が `SP_BUFFER` の外に書くことがあったのも直した (#330・#339)

### ZX Spectrum Next・ZX Spectrum (zxn・zxs)

- `PRINT` が一番下の行を越えると、画面を上にスクロールする (前は画面の外のメモリに書いていた) (#307)
- `GETL`・`GETLIN`・`LINPUT`・`INPUT` が動くようにした (前は名前だけで中身が無かった)。`CLS()`・`BORDER(n)` を足した。
  zxn だけ: `SPR_UPDATE`・`SPR_STATUS`・`MOUSE(n)` を足した (#307)
- zxn の `GETC()` の上位バイトが決まっておらず、`GETC() == 'a'` のような比較が正しく判定されなかったのを直した (#308)
- zxn: zxnDMA でメモリをコピーする `DMA_COPY` と埋める `DMA_FILL` を足した。引数の順は `MEMCPY`・`MEMSET` と同じ (#313)
- zxn: Layer 2 に描く `L2_CLS`・`L2_PSET`・`L2_POINT`・`L2_LINE`・`L2_BOX`・`L2_BFILL`・`L2_DRAWBANK` を足した。256×192・320×256・640×256 のどれにも描ける (#315)
- zxn: 開いたファイルから 8K のページへ読む `FREADPAGE` を足した (#316)
- zxn: PCM を鳴らす `PCM_PLAY`・`PCM_LOOP`・`PCM_UPDATE`・`PCM_STOP` を足した。符号なし 8 ビット・モノラルで、zxnDMA で DAC に送るので AY と同時に鳴らせる (#318)

### LSX-Dodgers の上で動く env (lsx・x1・msx2・cpm・msxlsx)

- lsx・x1 にファイルの関数 `FDELETE`・`FRENAME`・`FFIRST`・`FNEXT` を足した (#301)
- LSX-Dodgers の作業領域の番地を、版によらずに求めるようにした。1.61a 以上で動き、1.63・1.64 でも `INKEY(0)` が押し続けたキーを返す (lsx・x1・cpm) (#311・#314)
- lsx・x1: `FREAD`・`FWRITE` の後に別の名前を `FOPEN` すると、カレントディレクトリではなくルートディレクトリを探していたのを直した (#309)
- 1 行入力を一度もしないプログラムで、`STOP()` が OS に戻らなかったのを直した (lsx・x1・msx2・cpm・msxlsx) (#306)
- `sMSG`・`sMSX`・`sNL`・`sPAUSE` を使うプログラムがアセンブルで止まっていたのを直した (lsx・x1・msx2・cpm・msxlsx) (#304)

### X1

- `ARKOS_INIT(1)` で割り込みから鳴らしている間に、`ARKOS_BGM_STOP`・`ARKOS_BGM_PAUSE`・`ARKOS_PSG_END` を呼ぶと、呼んでいる間に入った割り込みでスタックや再生用のデータが壊れることがあったのを直した (x1・sosx1・x1native 系) (#310)

- x1native_hufs で、IPL が小さなローダを読み、ローダが本体を読む形のディスクを作れるようにした (`slangbuild --hufs-loader`・`slfs-pack hu pack --loader`)。
  本体のクラスタが続いていなくてもよい。オプションを付けなければ、ディスクは前と同じ (#302)
- x1native_hufs: 256 バイト以上の `FREAD` は、レコードをバッファを通さずに読み先へ直接読む。エミュレーターで測ると、30KB の読み込みが、開く・閉じるを含めて約 26 秒から約 3.5 秒になった (#340)
- x1native_slfs・x1native_hufs: 実機の MB8877 で、リストア・シークの終わりを待たずに進み、読み込みに失敗することがあったのを直した (#338)

### 全部の Z80 の env

- `MEMSET` の長さ 0・1 と `MEMCPY` の長さ 0 で 64K を書いていたのを直した。長さ 0 は何もしない (#312)

### 配布 zip・インストール

- ROM ディスクのツール (Tablacus DISK ROM Lite・似非DOS for MSX) を配布 zip に同梱した。`--emit romdisk` は何も取得せずに使える (#341)
- setupenv.sh は引数を省けるようにした。どこから実行しても、取得したツールとディスクのイメージを、スクリプトと同じフォルダの `tools/`・`images/` に置く。mono が無くても S-OS のディスクだけ飛ばして続ける。
  setupenv.bat は unzip の代わりに tar (Windows 10 1803 以降) で展開する (#341)

### ドキュメント

- README・docs の説明を、実際の動作に合わせて書き直した (#342〜#347)

## Version 0.29.0

### 動きが変わること (前の版から書き換えが要るかもしれないもの)

- ソースからビルドするには .NET 10 SDK が要る (前は .NET 8)。`global.json` で SDK を 10.0 系に決める。配布 zip は .NET を同梱しているので、zip を使うときは変わらない (#293)
- slangbuild・hubasic2sl は、slangc・slangbuild が見つからないときに開発の木からビルドして動かすのをやめた。`--slangc`・`--slangbuild`、同梱のもの、開発の木で publish したもの、`PATH` の順に探し、どこにも無ければ止まる
  (開発の木では `make publish-local` で publish しておく。`dotnet publish` で publish するときは、
  `dotnet publish src/SLANGCompiler.CLI -c Release -r <RID> --self-contained true /p:PublishSingleFile=true` のように `-r <RID>` を付ける。
  探す所は [docs/SLANG-spec.md](docs/SLANG-spec.md))。配布 zip とインストールでは変わらない (#293)
- X1 の env で、自分で `STICK` という名前の関数を書いて呼んでいるプログラムは、ランタイムの `STICK` とラベルが重なってアセンブルで止まる。関数の名前を変える (#293)
- 関数の外の `#ASM` に `; @calls 名前` の形の注釈があり、名前がランタイムの関数なら、そのランタイムがプログラムに入る (下の「関数の外の `#ASM` から使うランタイム」)。
  書いた名前と同じ名前の関数を本体で書いていると、エラーになる。同梱の `CHIPLIB.LIB`・`TILELIB.LIB` がこの注釈で `MULHLDE` を求めるので、
  それらを取り込むプログラムは、本体の関数に `MULHLDE` という名前を使えない。決まりは [docs/SLANG-spec.md](docs/SLANG-spec.md) (#298)
- 式 (括弧・単項の演算子)・文・`#IF` の式・`#IF` のかたまりの入れ子は、256 段を越えるとエラー (前はスタックを使い果たして落ちていた) (#293)

### X1

- `STICK(n)` を追加 — ジョイスティックのポート (PSG の I/O ポート A・B) の生の値を返す。押しているレバーとボタンのビットが 0 (何も押していなければ `$FF`)。
  X1 の全部の env (`x1`・`lsx`・`sosx1`・`cpm`・`x1native`・`x1native_slfs`・`x1native_hufs`)。詳しくは [docs/X1.md](docs/X1.md) (#293)
- `M8ALOAD` だけを呼び、`PRINT`・`WIDTH` などを呼ばないプログラムが、`x1` の env でアセンブルのエラーになっていたのを直した (#294)
- `CHIPLIB.LIB` を取り込み、掛け算や `RND` などを使わないプログラムが、`MULHLDE` が無くてアセンブルのエラーになっていたのを直した (#296・#298)
- `TILELIB.LIB` の自前の掛け算をやめ、ランタイムの `MULHLDE` を使う (`CHIPLIB.LIB` は前からランタイムの `MULHLDE` を使っている)。
  `TILELIB.LIB` を取り込むプログラムは、ほかでも掛け算 (や `RND` など) を使うなら 21 バイト小さくなり、使わないなら 21 バイト大きくなる (#298)
- 見本 `examples/x1pen` (`x1` の env の画面・音・入力) を足し、配布 zip にも入れた (#293)

### 関数の外の `#ASM` から使うランタイム

- 関数の外 (トップレベル) の `#ASM` の `CALL` だけでは、ランタイムの関数はプログラムに入らない。その `#ASM` に `; @calls 名前` の行を書くと入る
  (ランタイムの `.asm` の `@calls` と同じ書き方。本体の SLANG からその関数を呼んだのと同じに扱う)。決まりは [docs/SLANG-spec.md](docs/SLANG-spec.md) (#298)

### コンパイラの直し

- 小数 (`1.5` など) を、OS の地域の設定に左右されずに読む。小数点が `,` の地域の設定では、`1.5` が黙って `15` になっていた (#293)
- env の `libraries` に空の項目があると落ちていたのを、壊れた env としてエラーで止めるようにした (#293)
- `#IF` の `-2147483648 / -1` で落ちていたのを、ほかの演算と同じく回り込むようにした (#293)
- c64: `#ASM` を使えないというエラーの行を、`#ASM` の行にした (前は、その後ろの字句の行を指していた) (#298)

### HuBASIC の形のディスク (`x1native_hufs`) と hubasic2sl

- ディスクの起動名に `0:` を付けたとき、IPL の見出しの名前にも `0:` が残っていたのを直した (ディレクトリの項目と同じく付けない) (#293)
- ファイルの命令を使う見本 `examples/hubasic/FILEIO` を足した (#293)
- ブラウザ (wasm) 向けの一式で、slangc も動かせるようにした: ソースと env から ASM と診断を返す入口 (アセンブラは呼ばない) と、
  `slangbuild --emit disk -E x1native_hufs` と同じディスクを作る入口。`x1` の env とそのランタイム・X1 向けの include も一式に入る。
  詳しくは [docs/HUBASIC.md](docs/HUBASIC.md) の「ブラウザで使う」 (#293)

## Version 0.28.0

### 動きが変わること (前の版から書き換えが要るかもしれないもの)

- 文字列と文字定数のエスケープ `\N`・`\0` を、仕様書の表どおり `$0D`・`$00` にした (前は `N`・`0` の字になっていた) (#258)
- 定数どうしの計算をコンパイル時に畳み込んだ値を、実行時の計算と同じにした (`1 << 16` は `$0001`、`$8000 >> 16` は `$8000`、負の数の `/`・`MOD`・`>>` など) (#259)
- `EXIT(n)` は内側から n 番目のループを抜ける (前はいつも 1 段)。`EXIT TO ラベル`・`CONTINUE` の行き先も仕様書どおりにした (#265)
- 式の値を正した: 後置・前置の `++`・`--`、代入、`?:`、FLOAT の `++` と複合代入 (#266)
- 大域の CONST と同じ名前の引数・局所変数・静的変数は、その変数を指す (前は CONST の値で畳み込んでいた) (#271)
- これまで黙って違う値になったり何も書かなかったりした、次の書き方をエラーにした:
  - 代入先を 2 回計算する `++`・`--`・複合代入 (`T[I++]++`、`T[I++] += 1`、`T[I] += (I = I + 1)` など) (#269)
  - `VAR` の番地の式と初期値の一部 (大きさのある配列の `= 式`、固定番地の配列の `{…}`、単純変数の `{…}`) (#267)
  - FLOAT を受け付けない所の FLOAT の値 (条件・`PRINT` の数・`MOD` やビット演算・添字と番地・`FOR` など)、引数の大きさの合計が 16 バイトを越える関数 (Z80 の出力) (#270)
  - 書けない代入先 (`X + 1 = 5`、関数や CONST への代入)、`MEM`・`PORT`・間接変数の 2 つ目からの添字、宣言の式の中の変数の名前、
    変数の名前の `TRUE`・`FALSE`、引数の数が宣言と違う MACHINE の呼び出し (#271)
- zxn: `FREAD`・`FWRITE` の戻り値を、読み書きした数にした (前は次の番地)。`GETC` の字のキーの大文字・小文字が局所の変数で変わっていたのを直した (#286)。
  `#MODULE` の窓に 4000H〜5FFFH は使えない (#287)
- hubasic2sl の出力とランタイムに組の印 (`BAS_ABI_n`) を付けた。番号の違う組はアセンブルで止まる (#244)。この版の番号は 4

### hubasic2sl (HuBASIC → SLANG の変換ツール、アルファ版)

- X1 の HuBASIC のテキストを SLANG に変換するツールを同梱 (アルファ版、 版は 0.1.0-alpha で SLANG compiler とは別に数える)。 変換した SLANG は `x1native` / `x1native_slfs` で組み立てる。 ランタイム `libx1_basic` を追加。 使い方・対応している命令・HuBASIC との違いは [docs/HUBASIC.md](docs/HUBASIC.md)、 サンプルは `examples/hubasic/`
- `IF` の `THEN` の省略、`CLEAR`・`CLEAR 番地` (番地はプログラムの終わりの上限として、組み立てた後に検査する)、
  `DIM` の上限の変数 (`N=10:DIM A(N)`。変数に入るのが定数だけのとき)、`PSET(x,y[,色])`・`PRESET(x,y[,色])`・`POINT(x,y)`・
  始点を省いた `LINE -(x,y)` (グラフィックとテキスト) にも対応。どれも HuBASIC で測った動きに合わせた (詳しくは [docs/HUBASIC.md](docs/HUBASIC.md))
- 足した命令・関数: `CONSOLE` と `CHR$(14)`・`CHR$(15)` (#247)、`MIRROR$`・`BIN$`・2 次元の配列 (#246・#249)、`MUSIC` (`PLAY` の別名)、
  X1turbo の形 (`WIDTH` の行数・`KEYLIST`/`KLIST`・`KMODE`。何もしない) (#248)、区切りなしの文・`LABEL`・`POKE`/`PEEK`/`CALL`/`TIME` (#237)、
  HuBASIC にない `VSYNC [n]` (#239)、ファイルの命令 (`OPEN`・`PRINT#`・`INPUT#`・`FIELD`・`GET`・`PUT`・`FILES` など。`x1native_hufs` で組み立てる) (#251)
- オプション: `--emit disk` / `--emit tape` (変換から組み立てまで 1 行で) (#242)、`--no-line-numbers` (#240)、`--string-len` (#241)、
  ディスクイメージの IPL の起動名は BASIC のファイル名 (#238)
- ブラウザ (wasm) から変換を呼ぶ入口と、その一式を作るスクリプト (#243)

### 新しい環境

- `zxs`: 素の ZX Spectrum (48K として動くもの) 向け。`slangbuild -E zxs --emit tape` で TAP と TZX を出力する (#282)。詳しくは [docs/ZXS.md](docs/ZXS.md)
- `x1native_hufs`: `x1native` に、HuBASIC (CZ-8FB01) と同じ形の 2D ディスクとファイル API (`FOPEN`・`FREAD`・`FWRITE` など) を足した環境 (#250・#252)。
  詳しくは [docs/HUFS.md](docs/HUFS.md)

### ZX Spectrum Next (zxn)

- `#MODULE $addr PAGE n` でモジュールを Next のページに置き、`ZXN_MODULE(n)` で付ける。`slangbuild --emit nex` で NEX を直接書く (#283・#284・#285)
- `CONST __STACKTOP` でスタックの初めの番地、`CONST __NOROM = 1` で ROM を使わない `PRT`・`GETC`・`SLANGINIT`、
  `CONST __LOWRAM = ページ` (`CONST __NOROM = 1` と一緒に書く) で 0000H〜3FFFH を RAM にする (#277・#279・#280・#281)
- slangbuild が、Next の SLANG IDE と同じ置き場の検査 (8000H〜FCFFH) を行う (#278)
- Arkos Tracker (AKM) の再生部と見本 `examples/zxn/ARKOS.SL` (#276)
- ランタイムの直し: `PRT` の `DE`・`BC` (#262)、`PCHR` の 0 のバイト (#272)、ファイル関数の `EXX` (#273)、`SET_PALALL`・`SET_PAL9ALL` (#274)、
  `SPR_SET`・`SPR_SETREL`・`SPR_HIDE`・`STICK`・`COPPER_SET` (#275)

### X1

- ランタイムに `TATTR(ATTR)` を追加 — 現在のテキストカーソル位置のセルのテキスト属性を 1 バイト設定する (`x1` / `sosx1` / `x1native` / `x1native_slfs`)。 `LOCATE(X,Y)` → `TATTR(ATTR)` → `PRINT(...)` の順で使う。 戻り値は成功 1 / 検証失敗 0。
  - ビット割当は bit7=横倍角 / bit6=縦倍角 / bit5=PCG 選択 / bit4=点滅 / bit3=反転 / bit2-0=BRG 色。 `$00`-`$FF` をマスクせずそのまま書き込む (`$0100` 以上は書き込まず 0 を返す)。
  - 文字も漢字セレクタも書かず、カーソルも動かさない。 属性を保持しない `PRINT` の既存動作は変更なしで、一度設定した属性は後続の `PRINT` でも維持される。
  - 有効範囲は現在の桁数 × 25 行 (40 桁なら 0-999、 80 桁なら 0-1999 のセル)。 範囲外のカーソル位置では何も書き込まず 0 を返す。
  - `WIDTH` / 画面クリア / スクロールは属性面を塗り直すため、 それらの後は再設定が必要。
  - PCG は `PCGDEF` でパターンを定義した上で、 そのセルの属性 bit5 を立てて初めて表示される (例: `TATTR($27)` = PCG + 白)。
- `slangbuild --emit disk` の IPL の起動名を `--disk-main-name` で変えられるようにした (`x1native_slfs`) (#238)

### コンパイラとランタイムの直し

- FLOAT の定数の畳み込みと、libfloat の `LOG`・`ATN` 系の組み立て (#235)
- 文字列の中の `\` を DB の文字列に入れず `$5C` で出す (#256)、後ろで決まる定数を何段たどっても値を出す (#257)
- アセンブラの予約語と同じ名前の関数 (`ADD` など) のラベルに `_F_` を付ける (#260)、関数の中の CONST を受け付ける (#261)
- `NAME:番地(n)`・`CODE([式])`・`FOR … DO 文` を読めるようにした (#264)、`#CHAIN` を読み、`#IF` の中の CONST を CONST と同じ規則で値にする (#268)
- FLOAT の型の整理 (右の FLOAT を推定せず、ランタイムの関数の引数の型を注釈で決め、大域・静的の FLOAT の初期値を書く。libfloat の `FLOGY` も直した) (#270)
- `#MODULE` のモジュールから、本体の名前 (`^HL`・`VAR X:ラベル`・本体の `#ASM` のラベル) を使える (#288)
- ランタイムの `@calls` の書き損じ (`NOTHL`・`SET_PAINTBUF`) (#255)、`PCHR` の終わりの `RET` (pc80mk2・x1) (#272)

### ライセンス

- ライセンスの表示を足した (コードの動きは変わらない) — `runtime/libfloat.asm` が z80float 由来であることと、slang で変えた所も含めてファイルごと Apache License 2.0 であることを、`LICENSE` の頭・z80float の項・ファイルの頭に書き、全文 `LICENSE-APACHE-2.0.txt` を足した (配布 zip とブラウザ向けの束にも入れる)。 LZE の展開 (zlib、uniabis) の著作権の行と変えたことの注釈、ZX0 の帰属の注釈、mzd88 (MIT) の許諾の文も足した。 FLOAT を使ったプログラムを配るときの案内は README の「ライセンス」の節

## Version 0.27.0

- x1native: X1turbo/Z 実機向け CRTC 初期化を修正 — start port `$1FF0` で 15kHz/24kHz table を自動選択し、`WIDTH(40/80)` でも同じ判定を使用。`$1FD0` の shadow (`_WK1FD0`) も CRTC table と同期。
- ランタイムに `GETCGROM(CODE, ADR)` を追加 — X1 CGROM (ANK) フォントを 1 文字分 (8 ライン × 1 バイト) 読み出す (`x1` / `sosx1` / `x1native` / `x1native_slfs`)。 ADR から 8 バイトに指定 ANK コードの字形を格納。 sample `examples/X1CGROM.SL` (CGROM フォントを読み出して太字化 + 3 倍幅化し PCG 定義)
- x1: テキスト表示の CRTC テーブル値を正典 (LSX-Dodgers `cmd/mode/MODE.ASM` / S-OS) に合わせて修正 (#231) — high-res の R5 を `$01` → `$00`、`$1FD0` 初期値の bit7 を落として `$A0`/`$A3` → `$20`/`$23` に変更 (bit5=1 は据置)

## Version 0.26.0

- X1 に Arkos Tracker (AKG / AKM) サウンドドライバを統合 — PSG の BGM と SFX (効果音) を SLANG から再生、 詳細は [docs/X1.md](docs/X1.md)
  - MACHINE 中間層 `libx1_arkos` (`ARKOS_INIT`/`_SET_CTC_PORT`/`_BGM_PLAY`/`_STOP`/`_PAUSE`/`_RESUME` + `ARKOS_SFX_INIT`/`_PLAY`/`_STOP`、 AKG/AKM 共通)、 4 env (x1 / sosx1 / x1native / x1native_slfs) 対応、 CTC ch1 割込 (IM2) / VSYNC polling 両対応
  - BGM は `.akg` (generic) / `.akm` (minimalist)、 SFX は `.akx` バンクを番号 + channel (0-2) 指定で再生。 player bin は RASM ビルドを固定 ORG ロード、 sample `examples/X1_ARKOS`
  - 出典: Arkos Tracker player (Targhan / Arkos、 MIT)

- X1 に banjo (Furnace tracker → Z80) サウンドドライバを統合 — AY/PSG・OPM/YM2151 の BGM と AY/PSG の SFX (効果音) を SLANG から再生、 詳細は [docs/X1.md](docs/X1.md)
  - MACHINE 中間層 `libx1_banjo` (`BANJO_INIT`/`_PLAY`/`_UPDATE`/`_STOP`/`_END`/`_SET_CTC_PORT` + SFX 用 `BANJO_SFX_PLAY`/`_STOP`/`_INIT`)、 4 env (x1 / sosx1 / x1native / x1native_slfs) 対応
  - driver bin は chip 選択式 (`--chip ay|opm|both`)、 曲/SFX は driver 関数アドレスを EQU 注入して固定 ORG ビルド → 実行時ロード。 X1 PSG 2MHz / FM 4MHz のクロック補正、 CTC ch1 割込 (IM2) と VSYNC polling の両対応
  - SFX は AY/PSG 専用・同時 1 個、 再生 ch は変換時固定、 再生中は対応 BGM ch を mute。 sample `examples/X1_BANJO` (`CHIP=ay` で SPACE 再生、 曲/SFX `.fur` は別途用意)
  - Furnace `.fur` → Z80 データ変換 (`tools/json2sms_x1.py` ほか)、 raw bin → X1 cassette tape 変換 (`tools/bin2x1tap.py`)
  - 複数楽曲/SFX を manifest で一括登録 → bundle 連結 + アドレス CONST (`MUSIC_*` / `SFX_*`) 自動生成する `tools/banjo_pack_assets.py` と sample `examples/X1_BANJO_MULTI` (人手のアドレス計算不要、 `BANJO_PLAY(MUSIC_xxx)` で再生)
  - 出典: banjo (https://github.com/joffb/banjo、 MIT、 Joe Kennedy)。 LICENSE / THIRD_PARTY_NOTICES に attribution

- `dotnet test` が無限ハングする問題を修正 — MSBuild ノード再利用デッドロックとパイプバッファデッドロックを解消 (IntegrationTests / BuildIntegrationTests / SlfsBuildIntegrationTests)

## Version 0.25.0

- Commodore 64 (6502) backend 正式対応 — oscar64 を別途インストールして `SLANG → C ソース → .prg` の二段変換、 詳細は [docs/C64.md](docs/C64.md)
  - SLANG → C transpiler (`CFUNC` 宣言 + `VOID` 予約語 + `BACKEND` const + `slangbuild --c-source`)、 env file `c_bindings:` でホスト C 関数を SLANG 標準 API として一括公開 (= CFUNC 宣言不要、 SLANG コードからそのまま呼べる)
  - VIC sprite (1 個 + VSYNC 同期) / joystick / KERNAL file I/O / SID 音源 (register direct + 単発 SFX + HVSC `.sid` BGM 再生 + oscar64 `audio/sidfx` priority SFX overlay) の bridge と sample
  - 最低限ゲーム API: mmap 切替 (`MMAP_SET` / `MMAP_TRAMPOLINE`)、 VIC mode / bank 切替 (`VIC_SETMODE` / `VIC_SETBANK`)、 memory 操作 (`MEMCPY` / `MEMSET`) の bridge と sample (`examples/c64/MMAPVIC.SL`)
  - ARRAY initializer: `ARRAY BYTE/WORD/FLOAT NAME[N] = { ... }`、 `%値` で WORD LE 2 byte 展開、 `"..."` で string literal (= `-psci` で PETSCII 自動変換)、 `[][M]` 形式 multi-dim (= 第 1 次元省略)。 ARRAY initializer 内の address 参照や ARRAY FLOAT 内の非定数 element は backend 上の制約として明示診断 + workaround メッセージ
  - ARRAY initializer 容量超過 check / ARRAY symbol への代入 guard を `SemanticAnalyzer` に集約し全 backend で揃えた (#190)
  - 40 桁版 mandelbrot demo (`examples/c64/FMANDEL.SL`)、 sprite / joystick / SID / file I/O の sample 一式 (`examples/c64/`)
  - 既存 Z80 backend の codegen / runtime 挙動は無変更だが、 `VOID` 予約語追加 + `CFUNC` 構文追加で Parser には影響あり (= 既存 Z80 SLANG コードへの regression は確認なし)

- X1 環境に OS 非依存の `x1native` env を新設 — D88 boot 不要、 cassette tape (`.tap` / `.wav`) 直接対応、 詳細は [docs/X1.md](docs/X1.md)
  - 新規 `libx1native_*.asm` で SLANGINIT / sGETKY (sub CPU `$1900` polling) / sPRINT (text VRAM `$3000` 直書き) を native 実装、 既存 `x1.env` / `sosx1.env` (= LSX-Dodgers / S-OS 依存) は完全無触
  - text 周り: CRTC init + `WIDTH` / `LOCATE` / `SCREEN` + scroll + `HOME` / `CLEAR` + kanji selector 修正
  - graphics: 既存 graphics 4 library reuse + `GRDISP` / `GRCLS` + sPRINT attribute 修正、 `x1.env` / `sosx1.env` でも `GRDISP` / `GRCLS` を `libmag` → `libx1_grp` に migrate (= libmag 非同梱でも `GRDISP` / `GRCLS` が使える)
  - PSG: `libx1_psg` 統合 + CTC IM2 vector + 高位 RAM ISR trampoline、 `PSG_INIT(0)` 後の不正 OUT を guard
  - file I/O は linker undefined symbol で reject (= 必要なら lsx / sosx1 env を使う)
  - 出典: LSX-Dodgers (MIT) / X1_compatible_rom (CC0) 参考実装、 各 asm header に attribution

- X1turbo: text VRAM 計算 bug 修正 (#207) — `SGL_VRCALC` の text VRAM addr を `$038H` → `$030H` に (= X1turbo で text 表示が崩れていた)

- slangbuild に `--emit tape` を追加 — x1native env の bin → X1 cassette tape `.tap` + optional PCM `.wav` 自動生成
  - env file `tape:` section または CLI option (`--tape-name` / `--tape-load` / `--tape-exec` / `--wav`) で tape header の name / load / exec address を指定、 IPL 経由で OS なし auto boot
  - 多段 cassette tape ロード: `MTREAD` / `MTREADJP` runtime API + `#MODULE` overlay の自動連結対応
  - WAV は default 48kHz/8bit/mono (= xmil 互換)、 16bit option あり
  - `.tap` format は純正 / 互換 IPL の両方で boot 可能 (= sync 41/21 全 9 bit/byte + popcount mod 65536 BE checksum)

- Z80 backend: Local mode overlay の sWORK BSS sym EXTERN + `_CRTCD` 共有を修正 (#209) — overlay 経由で生成された `_CRTCD` が main 側と別実体となり、 環境によっては text I/O / scroll が overlay 側で動作しないことがあった

- SLANG File System (SLFS) を追加 — x1native 環境向けの minimal file I/O
  - 2D D88 disk image に asset を packed file system として収納、 SLANG 側 API `FS_READ_BY_ID` / `FS_SAVE_R` / `FS_SAVE_W` (= read-only main 領域 + read/write save 領域) で読み書き
  - ホスト側ツール `slfs-pack` を同梱 — asset を D88 に pack + `list` / `info` / `extract` / `extract-main` / `extract-save` subcommand
  - generated header — SL コード上から symbol 名で asset を参照可能 (= numeric ID 直書き不要)

## Version 0.24.1

- MZ-2500 環境の MAGIC ライブラリ対応と IOCS 入力ランタイム拡充 (#175)
  - `sosmz2500` 環境に MZ-2500 用 MAGIC ライブラリ (`runtime/libmz2500_magic.asm`) をリンクするよう追加。これにより S-OS / MZ-2500 上で MAGIC を使う SLANG コードがビルド可能 (`examples/MAGICSMPL.SL` がそのまま動作)
  - `mz25iocs` 環境の入力ランタイム (`runtime/libmz25iocs_input.asm`) に `GETL` / `GETLIN` / `LINPUT` / `INPUT` を実装。IOCS `SVC_GETL` (call 0Ch) をベースに、`GETL` / `GETLIN` はカラム 0 から、`LINPUT` / `INPUT` は IOCS ワーク `$05E2` の現在カーソル X を読み飛ばして S-OS 版と同じ "プロンプト除去" 挙動に揃えた
  - `INPUT` は `$` プレフィックスで 16 進数を、それ以外で 10 進数をパース。ESC / SHIFT+BREAK で `_CARRY=1` をセットして 0 を返す
  - `mz25iocs` 環境に `LOCATE(x, y)` を実装 (`libmz25iocs_print.asm`) — IOCS `SVC_CMOV` (call 6Fh) を使用、`L=X` / `H=Y` で呼び出す
  - 新サンプル: `examples/MZ25IOCS.SL` に `INPUT` / `GETL` / `GETLIN` / `LINPUT` の動作確認コードを追加
  - `docs/MZ2500.md` に入力ランタイムの挙動 (`SVC_GETL` 仕様、`length` の下位 8bit 制約 / `0` = 256 文字扱い、推奨バッファサイズ、`LOCATE` の引数渡し) を追記

## Version 0.24.0

- コンパイラ: BYTE 配列引数の型情報伝播 + 関数スコープ重複名検出 (#171)
  - `F(BYTE T[]) ... T[i]` のような BYTE 配列引数が WORD として扱われ、1 byte step / byte load の代わりに 2 byte step / 2 byte load の wrong code を生成していたバグを修正 (`ParamDecl.IsArray` + `Size` を IR の `LocalVarInfo` と semantic の `PointerType` 両方に伝播)
  - 関数引数とローカル/静的宣言が同名でも警告無しに silent overwrite され、IR と semantic で同一識別子の解決先が逆転する dangerous な状態を解消。`SemanticAnalyzer.VisitFuncDef` で param 同士 / param vs static decl / param vs local decl / static vs local decl の 4 ケースを明示エラー化 (case-insensitive default、`_caseSensitive` 尊重)
  - **既存 SLANG コードへの behavior change**: BYTE 配列引数を使ってる既存 SL は wrong code が消えて意図通りに動くようになる。重複名を意図的に書いていた既存 SL は build エラーになる (= 修正対象、silent drop で動いていた挙動は本来未定義)

- PCG ボード (PCG-8100 後期 / PCG-8200 / PCG-8800 + PSA3.0 等の互換) 搭載 8253 3 ch サウンド向けドライバ (`runtime/libpc80mk2_sound.asm`) の品質改善
  - `SND_ISPLAYING()` の 3 ch 判定バグ修正 (CH1/CH2 の判定結果が捨てられて実質 CH3 のみで判定されていた)
  - 休符サポート追加 — `TONE.REST = 0x7F` を MML データに置けば該当 length 分 silence
  - `SND_PROC` 出力段の動的 KEYON マスク (= 休符 / 未使用 ch を 8253 の出力 gate で物理 mute)
  - `SND_PROC` 出力段の shadow 最適化 (= 同 frequency を毎 VSYNC 書き直すと 8253 mode 3 が再ロードでガタつくため、変化時のみ書き込み)
  - 音長カウンタ修正 — 旧版は length=N で内部 N+1 tick 占有していた (= silent end 1 tick が length 値に組込まれていなかった) ため ch ごとに音符数が違うと位相ズレが発生していた
  - `examples/PC80mk2.SL` の SOUNDDATA を新 8 小節 verse (melody + bass + harmony 3 ch、octave doubling 廃止) に更新

- MML → ASM コンバータ `tools/mml2sound.py` を追加
  - 簡易 MML テキスト (note + sharp/flat、八度、長さ + dotted、休符) から `libpc80mk2_sound` 用の byte data (length / note / 0x7F rest / 0x80 end) を生成
  - 出力モード: ASM `.db` 列 (既定、`#ASM` block 互換、length 圧縮済) / `--binary <prefix>` で per-channel raw bin
  - 1..3 ch 制約 + 不足分は `.__empty: db 0x80` で自動 padding
  - MML channel 順を物理 CH に対応 (= 1 番目 ch が物理 CH1、SE 多重化は CH3 = MML 3 番目)
  - サンプル `examples/pc80mk2/chouchou.mml` (8 小節「ちょうちょ」、`PC80mk2.SL` の SOUNDDATA 出元) と `examples/pc80mk2/README.md` を同梱
  - 配布 zip に `tools/mml2sound.py` も同梱

- 配布 zip に `install.sh` / `install.bat` / `uninstall.sh` / `uninstall.bat` を同梱、Makefile に依存せず install / uninstall できるよう導線を切り出し
  - オプション: `--prefix <path>` / `--config-dir <path>` / `--dry-run` / `--verbose` / `--force` / `--uninstall` / `--help`
  - **危険 path guard**: uninstall 時に空 / `/` / `$HOME` / `/tmp` 単体 / `C:\` / `%USERPROFILE%` 等を refuse (絶対パス正規化してから完全一致判定、`/tmp/sub` 等は許可)
  - **ghost file 対策**: install 時、サブディレクトリ (include / runtime / images / tools) は staging copy → 既存削除 → rename でサブディレクトリ単位置換 (= 古い env file 等が残らない)
  - `make install` / `make uninstall` は scripts への薄い wrapper として残置 (`--force` 既定 ON で後方互換、Make 経由は uninstall も非対話)
  - **Windows install default を `%LOCALAPPDATA%\Programs\SLANG` → `%USERPROFILE%\.local\bin` に変更** (= install.sh の `~/.local/bin` と対称、uv / pipx 等の CLI ツール慣習)

- pc88mk2sr 環境を `slangbuild --emit disk` 経路に統合
  - 新ツール `udostool` (Bookworm's Library 公開の汎用ディスクルーチン用、`tools/udostool.exe` 同梱、Linux/macOS は mono 経由起動)
  - `slangbuild --emit disk -E pc88mk2sr` でテンプレート D88 から `PC88MK2SR.D88` を生成、IPL/SUB/SYS の書き込み + main (`$1A00.$$$`) + overlay (`M{index}.BIN`) の格納を 1 コマンドで実行
  - overlay は `M{index}.BIN` として disk に格納される。`#MODULE` を使った SL では `libp88_file` の `Disk_Load` / `Disk_Load3` 系で読み込む (disk 内名は `Disk_Load("M0 BIN", addr)` の space 区切り形式)
  - **ORG = $1A00 固定運用**。SL 側で `#ORG $XXXX` 上書きすると `main_name` (= `"$1A00.$$$"`) と loader 期待が不整合になり、build は通るが boot しない
  - VRTC 割り込みでの `GAMEVSYNC` 呼び出しを SL 側 `CONST ASM USE_GAMEVSYNC = 1;` で有効化する仕組みに変更。`USE_GAMEVSYNC` 未定義の SL では `GAMEVSYNC` 関数を書かずに build 可能
  - AILZ80ASM のアセンブル失敗時の詳細 (未定義 label 等) を `--verbose` 無しでも stderr に出力するよう修正
  - 同梱物の出典を新規 `THIRD_PARTY_NOTICES.md` に記録

- zxn 環境 (ZX Spectrum Next) を `slangbuild` に対応
  - `make ENV=zxn build TARGET=examples/zxn/game` で `.bin` を生成可能。`Makefile.dist` に zxn ENV ブロック追加 (`SRC_EXT = .sl` で `examples/zxn/*.sl` 小文字に対応)
  - `examples/zxn/Makefile` を slangbuild 経由に書き換え。`.nex` 形式 (CSpect 等で実行可能) への変換は外部ツール `nexcreator` を引き続き使用
  - `examples/zxn` のサンプル (`game.sl` / `game_nomusic.sl` + asset) を配布 zip に同梱。`examples/zxn/Makefile` の default target を NextDAW 不要の `game_nomusic.nex` に変更 (`make build` で動作)。NextDAW を含む完全版 (`game.nex`) は `make music` で build 可能 (= 別途 NextDAW Runtime Player の配置が必要、`https://nextdaw.biasillo.com/`、2026-04-30 時点で公式サイト入手不可)

- vgs0 環境 (VGS-Zero) を `slangbuild` に対応 — 8KB bank switching に合わせた bin padding
  - env file 新フィールド `bin_pad_size:` (main 用、固定サイズで末尾 0 padding) と `overlay_pad_align:` (overlay 用、指定値の倍数に切り上げ末尾 0 padding) を追加
  - `runtime/env/vgs0.env` で `bin_pad_size: 16384` + `overlay_pad_align: 8192` を設定 (= main を 16KB 固定 ROM、各 overlay を 8KB bank 単位に揃える)
  - bin が `bin_pad_size` を超えた場合は明示エラーで build 失敗 (= 意図しない切り詰めを防ぐ)
  - `make ENV=vgs0 build` 経路に対応

- pc80mk2xsd 環境 (PC-8001mkII XBIOS 直接環境、SD カード経路) を `slangbuild` に対応
  - env file 新フィールド `cmt_assets:` (output dir にコピーする static asset 群)、`overlay_name:` (overlay 出力ファイル名のテンプレート、`{index}` 展開)、`overlay_output_format:` (overlay 専用の出力フォーマット、`bin` / `cmt` 切替)
  - pc80mk2xsd では main を CMT 形式 + overlay を raw binary で出し、`M{index}.BIN` 命名で output dir に配置。`XBIOS.CMT` も output dir にコピーされるので、output dir 全体を SD カードに移すだけで動作する

- env file `defines:` フィールドを追加 — env 別の整数定数を SL / ASM の両側に自動定義
  - env file `defines: { NAME: int_value }` 形式で定義した整数定数は、SL の `#IF NAME==VAL` と ASM の `#if exists NAME` の両方で参照できる
  - pc80mk2xsd で `defines: { PC8001_SD: 1 }` を定義しているので、SL 側に `CONST ASM PC8001_SD = 1;` を書かなくても env 切替だけで SD 経路が有効化される
  - 名前は識別子規則 (英数字 + アンダースコア、先頭は文字または `_`)、値は整数限定

- pc80mk2x 環境 (PC-8001mkII XBIOS 直接環境) を `slangbuild` に対応 — XBIOS.CMT 結合 build
  - `XBIOS.CMT` を `runtime/templates/` に同梱。slangbuild が pc80mk2x build 時に main.cmt + XBIOS.CMT + 各 overlay を 1 本に結合 (= 旧 `COPY /B` / `cat` の手動結合が不要)
  - env file 新フィールド `cmt_concat:` (build 後の main bin 直後に concat する追加 .cmt ファイルの相対 path リスト)
  - 結合元ファイルが見つからない場合は明示エラー
  - 結合に消費された overlay は通常時クリーンアップ (`--keep-asm` 指定時は残る)
  - `THIRD_PARTY_NOTICES.md` に XBIOS.CMT の出典を記載

- pc80mk2 環境 (PC-8001mkII ROM 環境) を `slangbuild` に統合 — CMT (cassette tape) 出力対応
  - env file 新フィールド `output: cmt` で AILZ80ASM の CMT 形式出力 (`-cmt -gap 0`) に切替、出力拡張子は `.cmt`。`bin` / `cmt` 以外を指定するとエラー
  - `make ENV=pc80mk2 build / run / disk_image` のいずれでも `examples/PROG.cmt` が生成される。M88 等のエミュレータで `.cmt` をそのまま CLOAD 可能 (`EMU` 変数はユーザー側設定)
  - `--emit disk` を `disk:` セクション無し env で指定すると compile 前にエラー終了
  - overlay は `_m0.cmt` 別ファイルで出るのみで、main への結合 / loader 組み立てはユーザー側

- MZ-2500 環境を追加 (#172)
  - `sosmz2500`: S-OS 上で動作させる環境 (HuDisk 経由 D88 作成、既存 sos / sosx1 と同じフロー、MAGIC 系ライブラリは含めない)
  - `mz25iocs`: MZ-2500 BASIC システム / IOCS 上で動作させる最小環境。`PRINT` / `INKEY` のみ IOCS 経由で実装、その他入力系 (`LINPUT` / `GETL` / `GETLIN` / `INPUT`) は ESC キャンセル相当の stub return
  - 新ライブラリ: `runtime/libmz25iocs_print.asm` / `runtime/libmz25iocs_input.asm` (`libsos_print.asm` / `libsos_input.asm` を下敷きに、S-OS 呼び出しを IOCS 直叩きに置換)
  - 新サンプル: `examples/MZ25IOCS.SL`
  - `make run ENV=mz25iocs` で外部ツール `mzd88` 経由 D88 作成に対応 (= `mzd88` は外部依存、`make setup-tools` 対象外、`MZD88=/path/to/mzd88` で指定可)
  - 起動用 BASIC ローダ `runtime/mz2500/J8000.bas.bsd` を同梱 (= `&H8000` にバイナリをロードして `CALL` する最小コード)
  - `mz25iocs.env` に新 `env_type: 7` (MZ-2500 IOCS 系) 割り当て (`sosmz2500.env` は S-OS 系として `env_type: 2`)
  - 新 `Makefile` 変数 `MZD88` (default `mzd88`)、`BIN_EXT = .obj` for mz25iocs
  - `Makefile` の `OUTPROG = ...PROG.bin` ハードコードを `OUTPROG = ...PROG$(BIN_EXT)` に変更 (default `.bin` 維持、`BIN_EXT` を変える env で別拡張子に切替可能に)
  - 配布版 (`Makefile.dist`) の MZ-2500 対応は別途対応予定 (= dev ビルド `Makefile` のみ対応)
  - 詳細メモは `docs/MZ2500.md`

- slangbuild の MZ-2500 系環境 (sosmz2500 / mz25iocs) 対応 — `--emit disk` で D88 image 自動生成
  - sosmz2500: 既存 HuDisk driver でそのまま動作 (env file の `disk:` セクションは sos / sosx1 と同形式)
  - mz25iocs: 新規 mzd88 driver を追加。`mzd88 -blank` で空 D88 を生成し `mzd88 -add` で main + extra_files を格納
  - env file `disk:` セクション拡張: `title` (mzd88 `--title` 用、optional) / `extra_files` (= mzd88 で main 後に追加格納するファイル群、起動用 BASIC ローダ等)
  - 新 CLI option `--mzd88` + 環境変数 `MZD88_PATH` で path override 可能 (= ndc / hudisk と同パターンの解決順)
  - mz25iocs では overlay (`#MODULE`) は当面 scope 外 (= overlay bin が渡されると明示エラーで終了)
  - 配布版 (`Makefile.dist`) の `make ENV=mz25iocs disk_image` 統合は別途対応予定

- mzd88 (MZ-2500 D88 image 操作ツール、issaUt/mz2500-tools の C 実装、MIT) を 4 platform binary として同梱
  - `tools/mzd88-{osx-arm64,osx-x64,linux-x64,win-x64.exe}` を repo に commit
  - publish.sh が現在 OS 用の binary を `tools/mzd88(.exe)` にリネームコピー (= 配布 zip では 1 file)
  - ToolResolver.ResolveMzd88 を platform suffix 付き file 名でも探すよう拡張 (dev 環境で repo の `tools/mzd88-{rid}` を発見可能)
  - cross-build 手順: macOS は `cc -Os` + `clang -arch x86_64 -Os`、Linux/Windows は `zig cc -target x86_64-linux-musl|x86_64-windows-gnu -Os -Wl,-s`
  - source 改変なし。license 文 + 出典は `THIRD_PARTY_NOTICES.md` に記載

- 配布版 `Makefile.dist` の MZ-2500 系対応 (= `make -f Makefile.dist ENV=mz25iocs|sosmz2500 disk_image` で D88 自動生成)
  - sosmz2500: ENV ブロック追加 (`DISK_IMAGE = images/SOSPROG.D88`、sos / sosx1 と template 共用)、`disk_image` target で slangbuild + HuDisk 経路
  - mz25iocs: ENV ブロック追加 (`DISK_IMAGE = $(dir $(TARGET))M25PROG.d88`、`BIN_EXT = .obj`)、`disk_image` target で slangbuild + mzd88 経路
  - mzd88 path は `--mzd88` 明示せず `ResolveMzd88` の auto fallback に任せる (= 配布物では `tools/mzd88(.exe)`、dev 環境では `tools/mzd88-{rid}(.exe)` を発見、他 tool との非対称な唯一の例外)
  - help target の ENV 一覧に sosmz2500 / mz25iocs 追加

- README / setupenv.sh に Linux/WSL 環境での mono CP932 対応 (`libmono-i18n4.0-all`) 注意書きを追加 (= HuDisk 経路の sos / sosx1 / sosmz2500 で `Encoding 932 data could not be found` を踏むため、Debian/Ubuntu では `sudo apt install libmono-i18n4.0-all` で別途インストール必要、macOS Homebrew mono にはデフォルトで含まれるため不要)

## Version 0.23.0


- `#MODULE` (オーバーレイ) のモジュール専用ワーク対応 (#142)
  - モジュール直下の `VAR` / `ARRAY` を **モジュール私有ワークエリア `__WORK_M<N>__`** に配置。main と同名の変数を宣言しても物理メモリ上同居せず、各 overlay の swap 先でメモリを再利用できる
  - `#MODULE` 内に `WORK <定数式>` でモジュール専用ワークの ORG を明示可能 (未指定時は overlay コード末尾に連続配置)
  - `WORK` / `ORG` / `OFFSET` の各ディレクティブが定数式 (`CONST WA = $9000; WORK WA` など) を受けるように拡張
  - モジュール直下の初期値付き変数 / 固定アドレス指定 / トップレベル `#ASM` はコンパイルエラー化

- `#MODULE $addr RESIDENT` を追加 — overlay 間で共有するランタイム関数を main に集約してメモリ節約
  - 既存の `#MODULE $addr` (省略時) は従来通り Local モード (overlay 内に runtime 複製)。`RESIDENT` 指定で共有化が起動
  - 全 13 環境 (lsx / x1 / msxlsx / msx2 / msxrom / sos / sosx1 / pc80mk2 / pc80mk2x / pc88mk2sr / vgs0 / zxn / cpm) の runtime ライブラリに `; @resident shared|local` 属性を付与済 (= 共有 773 関数 / overlay-local 14 関数)
  - 実測 (`examples/MODTEST_RESIDENT.SL`): overlay バイナリが Local 248B → RESIDENT 57B (-77%)。overlay を増やすほど節約効果が大きい

- 二段アセンブル driver `slangbuild` を新ドライバとして追加
  - `slangc` は ASM 生成までを担当、`slangbuild` が main / overlay の AILZ80ASM 実行を orchestrate (GCC 的責務分離)
  - `Makefile.dist` を `slangbuild` 経由に切替。overlay 不要 (`#MODULE` 未使用) の SL は単段フローで動く
  - **prelink モード**: main / overlay 間で **任意の SLANG 関数の相互呼び出し** をサポート (cross-ref 検出時に自動有効化)。解決するのはアドレスのみで、swap 制御・呼び先 overlay のロード状態確認はユーザー責任

- overlay バイナリのディスクイメージ取り込みサンプルを追加
  - `tools/disk-add-overlays.py` を新設 (Mac / Win / Linux 共通、stdlib のみ)、`make ENV=lsx|x1 TARGET=examples/MODTEST_RESIDENT disk_image` が `PROG.com` + `M0.BIN` を d88 に書き込む
  - `examples/MODTEST_RESIDENT.SL` で LSX-Dodgers のファイル API (`FOPEN` / `FREAD`) 経由 overlay ロード → 実機エミュレータ (X Millennium / Cocoa1 等) で動作確認
  - **サンプル限定の最小実装**: 命名は `M<N>.BIN` 固定、overlay 0 が 128 byte 以内であることを前提

- `slangbuild --emit disk` で D88 ディスクイメージまで一気通貫ビルド (#157)
  - 新オプション `--emit disk` / `--disk-image <path>` / `--disk-template <path>` / `--ndc <path>` / `--hudisk <path>` を追加。`slangbuild input.SL -E lsx --emit disk --disk-image out.d88` 1 コマンドで slangc → AILZ80ASM → ディスクイメージ書き込みまで完結 (z88dk + appmake 相当)
  - env file に新規 `disk:` セクション (`format: d88` / `template` / `tool: ndc | hudisk` / `main_name` / `overlay_name` / `main_load` / `main_exec` / `overlay_load`)。アドレス値は `$3000` / `0x3000` / 10進すべて受理
  - pristine template は **`images/templates/`** に分離 (`images/templates/LSXPROG.D88` / `SOSPROG.D88`)。ビルドごとに `$(DISK_IMAGE)` 出力先にコピーしてから書き込み、template 自体は不変 (CI で SHA-256 比較により検証)
  - **対応済 env (`Makefile.dist disk_image`)**: lsx / x1 (ndc 経路)、sos / sosx1 (HuDisk 経路)
  - **従来経路維持 env**: msx2 / msxlsx / pc80mk2 / pc88mk2sr 等は従来の `tools/disk-add-overlays.py` 経路
  - `tools/disk-add-overlays.py` は legacy helper として残置 (旧経路ユーザー保護、新規利用は非推奨)
  - **動作環境**: `make setup-tools && make install` 後の installed 環境 (`~/.config/SLANG/`)、配布 zip 解凍直後、開発時の repo 直下、いずれでも動作。`make install` で `images/` + `tools/` も `~/.config/SLANG/` に配置、`ToolResolver` が install dir 配下を検索する。Linux/macOS の sos 系では `mono` (HuDisk.exe 起動用) と setupenv での S-OS template 取得が前提
  - **配布物の HuDisk**: `make setup-tools` が ho-ogino/HuDisk fork の `feature/write-ascii-mode` ブランチ (= ASCII 書き込み可能版) を curl で取得。Windows は `.exe` 直接実行、Linux/macOS は mono 経由起動
  - **配布同梱**: ライセンス都合で `ndc` / `HuDisk.exe` 本体は配布 zip に含めない (= `make setup-tools` でユーザー側ダウンロード)

- `make install` の default を `~/.local/bin` (= XDG Base Dir Spec) に変更 (Linux/macOS、Windows は元々 `%LOCALAPPDATA%\Programs\SLANG` でユーザーローカル)
  - 旧 default `/usr/local/bin` は sudo 必須で、かつ sudo 起動だと `$(HOME)/.config/SLANG` の `$HOME` が `/root` に取られて lib が user dir に入らない問題があった
  - 新 default はユーザーローカル完結 (sudo 不要)。install 完了メッセージで `~/.local/bin` を PATH に通す案内を表示
  - 従来通りシステムワイドにしたい場合は `sudo make install PREFIX=/usr/local CONFIG_DIR=/usr/local/share/slang` のように `CONFIG_DIR` も明示

- `cpm` 環境を独立 env として明示化 + 専用 file ライブラリ追加 (#145)
  - `runtime/env/cpm.env` を新設。これまで `-E cpm` は env file 不在で全 `runtime/*.asm` を fallback ロードしており、他環境のラベル衝突 (例: `libpc80mk2_print` の `WORK10`) を起こしていた
  - cpm 専用 `runtime/libcpm_file.asm` を新設。CP/M 2.2 互換 BDOS 関数 (`_RDRND` / `_WRRND`) ベースで RunCPM 上で動作 (lsx の `liblsx_file.asm` は CP/M 3+ 専用関数を使うため非互換だった)
  - `FREAD` / `FWRITE` は record-aligned (128 byte 単位)、`FGETC` / `FPUTC` は単一 active fnum + 128 byte 内部バッファ (lsx 完全互換ではない、制約は `runtime/libcpm_file.asm` ヘッダコメント参照)
  - `examples/CPMIOTEST.SL` + `examples/MODTEST_RESIDENT.SL` (cpm 経由) で RunCPM 実機動作を確認

- env 解決を厳格化 — 不明 env は即エラー化 (**breaking change**)
  - 従来は `slangc -E xxx` で env file 不在時に「全 `runtime/*.asm` を fallback ロード」して進行 → 後段で謎エラー
  - 新動作: 起動直後に env 解決失敗で `Error: Unknown environment 'xxx'` で即終了 (`exit 1`)
  - 既存の有効 env (`lsx` / `x1` / `sos` / `msxrom` / `cpm` 等) を指定するワークフローへの影響なし。`-E` typo や独自 env 名で env file 未配置のケースのみ挙動が変わる

- `slangbuild` の overlay 検出 glob を厳密化 — `--keep-asm` 残骸付きで次回 build が無限ループする問題を修正 (#152)
  - case-insensitive な FS (macOS APFS / Windows) で `_m*.ASM` パターンが旧 `--keep-asm` 残骸の `.dummy.imports.asm` 等まで拾い、prelink Pass 1 で再帰的に dummy/imports suffix が積まれる現象を `_m<digits>.ASM` 厳密一致 regex で post-filter

- `make publish-local` を dev `Makefile` に追加 — 現在 OS 向けに `dotnet publish` して `bin/` に slangc / slangbuild を配置する簡易 publish (Windows clone 直後でも `make -f Makefile.dist install / disk_image / run` のテストフローが回せるようにするための導線)
  - `RID` は default で current OS を自動検出 (`win-x64` / `osx-arm64` / `linux-x64` 等)。`RID=win-arm64 make publish-local` で上書き可
  - **release zip 作成ではない** (= リリース用は引き続き `make publish VERSION=x.x.x` → `publish.sh` で 4 platform 一括)

## Version 0.22.0

- X1 グラフィックライブラリ群を include/ に新設 (#139)
  - **TILELIB.LIB**: PCG タイル背景 (スーパーチップ 2×2 + マップ + スクロール + アニメ + ダブルバッファ)
  - **SPRLIB.LIB**: GVRAM 前景スプライト 最大 8 枚 / 16×16 (ダブルバッファ + old1 erase, 4 dot 単位座標)
  - **CHIPLIB.LIB**: GVRAM 直描画の全部入り (VVRAM 差分転送 + チップスプライト合成 + マスク + アニメ + スクロール)
  - **TILESPR.LIB**: TILELIB + SPRLIB 併用時のページ同期 shim
  - **UILIB.LIB**: GVRAM 静的 HUD (両ページ同時書き込み + OR 描画 + 9-slice 枠 + 256 glyph フォント内蔵)
  - 各ライブラリのサンプル + API リファレンスを examples/{chip,spr,tile,tilespr,ui}/ に配置
  - assets/ui/ に UILIB 用フォント資産 (font_charset1.png ASCII / font_charset2.png 日本語拡張 / window.png 9-slice / uicharset*.json CHARMAP) を同梱。美咲フォント由来、改変・商用・再配布自由の free software permit
  - tools/ にホスト側 Python ツール (png_to_asm.py / charmap-encode.py) を追加
- ランタイムに `PCGDEFS(startidx, ptr, count)` を追加 — 連続 PCG 定義の一括登録
- コンパイラに `CONST ASM` のコード生成を実装 — ライブラリ内パラメータをユーザー側 CONST ASM で上書き可能 (例: `_CHIP_VVRAMW_MAX`)
- x1 環境の `WIDTH()` を LSX-Dodgers と整合するよう修正 (#138)
  - LSX-Dodgers の CRTCD 領域に 16 byte LDIR で同期。プログラム終了後に LSX がプロンプト再描画しても画面が崩れない
  - X1 CRTC の 25 行表示を使い切るよう LSX `_HEIGHT` を 25 に書き込み
  - 従来の誤った `_PAGE_MINUS = -WIDTH*24` 固定計算も修正
- lsx 環境の PCHR が NUL バイトを出力していた問題を修正 (#138) — `make ENV=cpm run` で画面に何も出ない問題の原因
- sos 環境を機種非依存化、従来の X1 依存版は `sosx1` 環境として分離 (#137)
- TILELIB の TILE_ATTR アドレスと TileInit テキスト初期値を修正 (#140)
  - TILE_ATTR を X1 仕様通りの `$2000` に (従来 `$2800` はミラー経由で結果的に動作)
  - TileInit のテキスト VRAM 初期値を `$20` (空白) に (PCG glyph 0 = 定義済みタイル 0 が画面下端に露出する問題, X1 turbo / turboZ で顕著)

## Version 0.21.0
- ユーザー定義関数の FLOAT 引数・戻り値に対応
  - 宣言構文: `FX:FLOAT(FLOAT X) BEGIN RETURN X * X; END;`
  - 整数引数→FLOAT 引数の自動変換 (`i16tof24` 挿入)
  - WORD 戻り値との混在を型エラーで検出 (`Cannot pass FLOAT`/`Cannot return FLOAT`)
  - MACHINE 関数は戻り値型指定を拒否 (現状サポート外のため)
- ARRAY FLOAT に対応
  - ロード/ストアで 3 バイト単位の mantissa+exponent を正しく扱う
  - グローバル/ローカル/static の全経路、定数/動的インデックス両対応
  - `ARRAY FLOAT FA[3] = {1.5, 2.5, 3.5};` の初期値付き宣言をサポート
    - 整数リテラルは FLOAT に自動変換 (`{1, 2, 3}` → 1.0, 2.0, 3.0)
    - CONST 参照と FLOAT 定数式 (`{PI, PI/2.0}`) も評価可能
  - 配列要素への代入で整数→FLOAT の自動変換が動作
- FLOAT を指す間接変数 (PointerType) に対応
  - `VAR FLOAT FP[]; FP = &BUF[0]; FP[i] = 1.5;` の形で外部メモリを FLOAT 配列として扱える
  - ×3 スケーリング計算の共通ヘルパーで間接変数 3 経路 (load/AddressOf/store) を統一
- CP/M 実行環境を RunCPM (MIT) に切り替え
  - `make run ENV=cpm|lsx` の CP/M エミュレータを従来の `cpm` 実行環境から RunCPM に変更
  - macOS (arm64/x64) / Linux (x64) / Windows (x64) 4 プラットフォーム分のプリビルド RunCPM バイナリを同梱
  - SUBMIT/EXIT を使った自動終了方式で stdin リダイレクトに依存せず全 OS で動作
  - 配布 zip (Makefile.dist + publish.sh) でも RunCPM 一式を同梱して即実行可能に
- Makefile のクロスプラットフォーム対応強化
  - ツールパスを OS 別に `tools/AILZ80ASM` / `tools\AILZ80ASM.exe` で直接参照 (PATH 依存を排除)
  - `make clean` / 進捗表示 (`ls -la` vs `dir`) / ファイル移動 (`mv` vs `move`) を OS 別に分岐
  - Windows で bat に渡す引数のパス区切りを `\` に自動変換
  - `runcpm.bat` を ASCII + CRLF に統一

## Version 0.20.2
- CASE文の冗長なexprVal初回評価を削除（生成コードのサイズ縮小、JS版コンパイラとの整合性向上）
- x1環境で SGL ライブラリ（libx1_sgl_lsx）が使用可能に
  - LSX-Dodgers のシステム領域と衝突する固定アドレス依存を排除
  - VRAM_ADRS_TBL/BITLINE_BUFFER を @works に統合
  - BitLine の OR-trick を AND+ADD 方式に置換（64箇所）
- @works_align を絶対アドレスでアライン保証
  - EQU 仮想ベース方式 (`__WORK_ALIGNED_<N>__`) で実現
  - __WORK__ 自体は動かさず、WORK 指定の意味を壊さない
  - @works_align は 2 の冪のみ受け付け（不正値はエラー）
- FLOAT 周辺のバグ修正
  - `f24add` の指数差ちょうど18ビット時の誤分岐を修正（FCOS(3.1447)=0.31201 等の異常値を解消）
  - FLOAT 単項マイナスが整数演算として展開されていたバグを修正（`-T` で f24 値が破壊されていた）
  - `@alias` と `@name` 両方使用時に関数本体が重複出力される問題を修正
- ITOF/UTOF エイリアス追加（i16tof24/u16tof24 を呼びやすく）

## Version 0.20.1
- CASE文のカンマ区切り値（`6,7,8: body`）でbodyコードが重複生成される問題を修正
- FLOAT対応の強化
  - CONST定数式でFLOAT演算に対応（`CONST DEG2RAD = 3.14 / 180.0`）
  - ランタイム関数（FCOS, FSIN等）の戻り値型をFLOATとして正しく追跡
  - FL$()関数のPRINT出力に対応
  - FLOAT定数の即値ロード最適化（constant pool廃止、LD DE,imm / LD C,imm 方式）
  - FLOAT二項演算の直接レジスタロード最適化（halfDirectOps/reverseHalfDirectOps対応）
  - FLOAT比較演算の融合ジャンプ対応（fusedCompareJumps）
- x1環境の改善
  - _TXADRをLSX-Dodgers 1.62cの$EE8Eと共有化（GETLIN後のカーソル位置同期）
  - 改行時のスクロール処理をLSX-DodgersのBDOSに委譲（24行スクロール対応）
  - WIDTH(40/80)切替時にLSX-Dodgersのワーク変数を同期

## Version 0.20.0
- 新コンパイラ(slangc)への移行
  - IR(中間表現)ベースのコンパイラに全面書き換え（Parser → SemanticAnalyzer → IrGenerator → CodeGenerator）
  - ランタイムライブラリを .yml から .asm 形式に変更
  - #MODULE 指定時のモジュール分割ASMを直接出力（ModuleSplitter不要）
  - プリプロセッサ定数 ENV_TYPE / OS_TYPE を #IF 条件式で参照可能に
  - #IF プリプロセッサに定数式評価器を実装
  - 文字列データのShift-JIS変換対応
  - コード生成最適化: fusedCompareJumps、MACHINE直接レジスタロード、定数畳み込み等
- 旧コンパイラのソースは obsolete/ フォルダに移動

## Version 0.12.0
- ZX Spectrum Next環境（zxn）を追加
- PC-8801mkIISR環境（pc88mk2sr）を追加
- VGS-Zeroライブラリを1.24.0ベースに更新
  - vgs0_oam_set16()関数を追加
  - vgs0_debug()関数を追加
- Makefileの整理
  - ソースからのビルド・インストールを`make`、`make install`で行えるよう対応
  - `make publish`でリリースパッケージを作成可能に
- runtime.ymlにMIN()、MAX()関数を追加
- MEMSETのバグを修正（bcのデクリメント漏れ）

## Version 0.11.0
- VGS-Zero環境を追加
- 間接変数が正常に動作していなかったのを修正
- MSX0の開発環境を追加
- 最適化が効いていなかった問題を修正
- 引数スタック渡しの関数についてスタックの補正が漏れていたのを修正
- 二進数の解釈に失敗する事がある問題を修正
- BYTE変数でFORループした時に正しくループしない問題を修正
- 2のn乗での符号なしMODをANDに変換するよう対応
- シフト式の左右の値がWORDにキャストされない問題を修正

## Version 0.10.0
- pc80mk2x環境の追加
- X1のグラフィック関数の追加
- X1にマウス関数を追加
- 環境構築時に取得するAILZ80ASMのバージョンをv1.0.7に更新
- X1のS-OS環境でグラフィック関連関数、マウス関連関数を呼べるよう対応

## Version 0.9.0
- msxlsx環境の追加
- ビルド用Makefileの追加
- M8Aライブラリを20230325版に更新
- MSXのBDOSコールでIYを保存するよう対応
- output-debug-symbolをつけると_(関数名/変数名)_というシンボルを定義するよう対応
- PC-8001mkII環境の追加
- ModuleSplitterの追加

## Version 0.8.3
- インクルード／ライブラリフォルダを整理
- syntaxフォルダにVisual Studio Code用のSLANGシンタックスハイライト拡張機能を追加

## Version 0.8.2
- X1 SGLライブラリを追加
- ライブラリとして複数ファイルを読み込めるよう対応

## Version 0.8.1
- MSX ROM用関数をいくつか追加
- 標準関数にMEMCPYとMEMSETを追加
- 文字列0x80から0xffまでをバイナリ値として扱うよう変更
- MSX ROM環境でSOROBANが使えるよう対応

## Version 0.8.0
- MAGICライブラリ追加
- SOROBANライブラリ追加
- GRAPH.LIB、GRAPHF.LIB追加
- 圧縮データの展開ライブラリを追加
- RND()の乱数ロジックを変更

## Version 0.7.3
- FLOAT→WORDの自動キャストが正常に動かない場合があったのを修正
- CONSTでFLOAT値を定義出来るよう対応

## Version 0.7.2
- コンパイラの更新ミスがあったのを急遽修正

## Version 0.7.1
- X1turbo版S-OSにおいてPSG再生が出来ない問題を修正
- PSG再生のテンポを割り込みを持たないX1においても一定に保てるよう対応

## Version 0.7.0
- PSG再生ライブラリを追加(X1/MSX ROM)
- 外部シンボルを格納アドレス指定及びCONSTにて指定可能に

## Version 0.6.0
- Mac用のビルドスクリプト追加
- MAG画像読み込みライブラリを追加
- M8A画像読み込みライブラリを追加
- MSXのROM環境をお試しで追加
- 変数「WORKEND」がワークの末尾を指す変数として自動定義されるよう対応

## Version 0.5.0
- FLOAT型を試験的に追加(SLANG非互換)
- ランタイムを個々に読むのではなく環境ファイルを読むように変更(-Eオプションの追加)

## Version 0.3.0
- S-OS環境で文字入力によりワークが壊れる問題を修正
- ファイル入出力ライブラリの追加

## Version 0.2.0
- CONSTにCODEリストを与える事が出来るよう対応
- MACHINE関数について定義のみで実装出来なかった不具合を修正
- ELSEIFを追加
- 間接変数の二次元配列に対応
- EXIT(num)でnum個ぶんループを抜けられるよう対応

## Version 0.1.0
- --use-symbolオプションを追加
- プリプロセッサのIFの定数評価の仕組みを調整
- ELSEIFを追加

## Version 0.0.2
- 符号反転(NEGHL)が正常に機能しない問題を修正
- コマンドラインオプションをザッと実装

## Version 0.0.1
- 初版

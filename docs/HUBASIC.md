# HuBASIC から SLANG への変換 (アルファ版)

X1 の HuBASIC (CZ-8FB01 系) で書いた行番号付きの BASIC のテキストを SLANG のソースに変換し、
SLANG compiler の `x1native` / `x1native_slfs` 環境 (ファイルの命令を使うプログラムは `x1native_hufs`) で X1 の機械語のプログラムにする変換ツールです。
変換したプログラムは、OS なしで起動するディスクイメージ (`.d88`) やテープ (`.tap`) になります。

**アルファ版です。** 対応している命令・関数はまだ一部で、実際の HuBASIC と動作が異なる部分があります (後述の「HuBASIC との違い」を参照)。

## 使い方

変換ツールの実行ファイルは `hubasic2sl` です。1 行のコマンドで、BASIC のプログラムからディスクイメージかテープを作成します。

```sh
hubasic2sl PROG.BAS --emit disk --wait line:480   # PROG.d88 (ディスクイメージ) を作る (--wait は下を参照)
hubasic2sl PROG.BAS --emit tape --wait line:480   # PROG.tap (テープ) を作る
```

- 内部では、BASIC を SLANG に変換し (`PROG.SL`)、`slangbuild` でビルドし (`PROG.bin`・`PROG.LST`)、プログラムがメモリ ($1000〜$FFDF) に収まるかを確認しています。
  成功した場合は、ディスクイメージかテープのほかに、変換した `.SL` とビルドした `.bin`・`.LST` が残ります。ファイル名は、入力ファイル名 (`-o` を指定した場合はその名前) の拡張子を `.SL`・`.d88`・`.tap` に変えたものです。
  たとえば、`-o out/GAME` と `-o out/GAME.d88` のどちらでも、`out/GAME.SL`・`out/GAME.d88` になります。
- 途中で失敗した場合は、最後の 1 行が「変換で止まりました」「組み立て (slangbuild) で止まりました」「大きさの検査で止まりました」などのメッセージになり、
  ディスクイメージやテープは残りません (前回作成したものも削除されます)。終了コードは 1 です (オプションの誤りの場合は 2)。
- 変換のオプション (`--wait`・`--string-len`・`--no-line-numbers` など) は、`--emit` と一緒に、任意の順番で指定できます。
- `--emit disk` では `x1native_slfs`、`--emit tape` では `x1native` の環境でビルドします。
  ファイルの命令 (`OPEN` など。後述の「[ファイルの命令](#ファイルの命令-x1native_hufs)」を参照) を使うプログラムは、`--emit disk` で `x1native_hufs`
  (Hu-BASIC と同じ形式のディスク) になります。ファイルの命令はテープでは使えません。
- ディスクイメージでは、BASIC のファイル名 (拡張子を除いたもの。13 文字までで、ASCII だけのもの) が IPL の起動名になります。
  これは、変換した SLANG の先頭の `// disk-main-name:` の行で指定され、`--disk-main-name <name>` で変更できます ([SLFS.md](SLFS.md) を参照)。
- テープの名前は `PROG` です (`--tape-name <name>` で変更できます)。`--wav` を付けると `.wav` も作成します ([X1.md](X1.md) を参照)。
- slangbuild は、hubasic2sl と同じディレクトリ、その下の `bin/`、開発環境で publish したもの、PATH の順に探します。
  リポジトリから開発環境として使う場合は、先に `make publish-local` で slangc・slangbuild などを `bin/` に publish しておいてください。
  `--slangbuild <path>` で明示的に指定することもできます。
- 使用する条件は、slangbuild を直接使う場合と同じです。配布 zip を展開したディレクトリで `setupenv` を実行して AILZ80ASM などをダウンロードしてから、`install` を実行してください
  (順番が逆になった場合は `install` をやり直します)。または、展開したディレクトリの中で実行してください。`install` の `--config-dir` でインストール先を変えた場合は、`SLANG_HOME` をそのディレクトリに設定します。
  条件を満たしていない場合は、slangbuild の `env not found` などのエラーの後に「組み立て (slangbuild) で止まりました」と表示されます。
- 各段階を個別に実行する場合は、次の 3 行になります。`--emit` も同じ順に変換・ビルド・大きさの検査を行いますが、それに加えて、ファイルの命令を使うプログラムでは環境を `x1native_hufs` に切り替え、失敗したときはイメージを削除します。
  ファイルの命令を使う場合は、2 行目を `-E x1native_hufs` にしてください。

  ```sh
  hubasic2sl PROG.BAS -o PROG.SL --wait line:480    # 変換
  slangbuild --emit disk -E x1native_slfs PROG.SL -o PROG   # PROG.d88 を作る (テープは --emit tape -E x1native)
  hubasic2sl --check-bin PROG.bin --lst PROG.LST     # メモリ ($1000〜$FFDF) に収まるかを確かめる
  ```
  `--check-bin` には、同じビルドで作成した bin と LST の組を指定してください (`CLEAR 番地` の上限も LST から読み取ります)。
  変換だけを行い、slangbuild を個別に実行した場合は、この 3 行目を実行するまでサイズは確認されません。
- サンプル: [examples/hubasic/](../examples/hubasic/)

### 入力ファイル

- 行番号付きの、通常の BASIC のテキストです。文字コードは UTF-8 です (半角カナはそのまま書けます)。
- X1 でアスキーセーブしたファイルを、X1 の文字コードのまま渡すこともできます。UTF-8 として読めないファイルは
  X1 の文字コードとして読み込み、warning HB0110 を出します (グラフィック文字・カナ・カーソルの制御コードもそのまま扱います)。
  `--input-encoding auto|utf8|sjis|x1` で文字コードを指定することもできます。

### オプション

| オプション | 説明 |
|---|---|
| `-o <path>` | 出力する SLANG のファイル (デフォルトは、入力ファイルの拡張子を `.SL` にしたもの。`--emit` を指定した場合は、拡張子を除いた名前が作成するファイルの名前の元になる) |
| `--env <name>` | `x1native` (デフォルト) / `x1native_slfs` / `x1native_hufs`。`--emit tape` では `x1native`、`--emit disk` では `x1native_slfs` か `x1native_hufs` (指定しなければ、ファイルの命令を使うかどうかで決まる)。ファイルの命令は `x1native_hufs` でだけ使える (ほかの環境を指定すると error HB0315)。ファイルを使わないプログラムを `x1native_hufs` でビルドする場合は、`--env x1native_hufs` を指定して変換し直す (後述の「ファイルの命令」を参照) |
| `--wait <mode>` | `none` (デフォルト。ウェイトなし)、`line:N` (各行の先頭で約 0.1ms × N 待つ。N=450〜500 が HuBASIC に近い速さの目安。1 行の中で回るループには効かない)、`frame` (`'#VSYNC n` と書いた場所で n フレーム待つ。n を省略すると 1。`frame:N` とも書けるが、N は使わない) |
| `--input-encoding <enc>` | `auto` (デフォルト) / `utf8` / `sjis` / `x1` |
| `--emit-line-comments` | 元の BASIC の行をコメントとして出力する |
| `--assume-defint` | 型の接尾辞も DEFxxx もない変数を整数にする (HuBASIC のデフォルトは浮動小数点数。整数のほうがはるかに高速) |
| `--string-len <N>` | 文字列 1 つの長さの上限 (1〜255、デフォルトは 255)。文字列の変数と文字列の配列の要素は N+1 バイトずつ確保するので、使用メモリが減る。N を超える文字列を変数に代入すると、切り詰めずに String too long で停止する。文字列の定数・計算の途中・連結時の上限は 255 のまま |
| `--no-line-numbers` | 各行の先頭 (と GOSUB の戻り先・`LABEL` の位置) で、実行中の行番号を記録しない。行番号を記録する場所ごとに、コードが 6 バイト小さくなり、その場所を通るたびに約 6.5 マイクロ秒速くなる。実行時エラーの表示は「<メッセージ>」と「Ok」だけになり、` in <行番号>` は表示されない |
| `--data-budget <bytes>` | 静的データの上限 (デフォルトは 24576) |
| `--check-bin <bin>` / `--lst <lst>` | ビルド後のサイズを検査する (プログラムの末尾は、bin のサイズと LST の `__WORKEND__` から求める。予約領域 `$FFE0` の手前に収まるか、`CLEAR 番地` を書いたプログラムでは LST の `H_CLRTOP` のアドレスも超えないかを確認する) |
| `--emit disk` / `--emit tape` | 変換・ビルド・サイズの検査を続けて行い、ディスクイメージ (`.d88`) かテープ (`.tap`) を作成する (上記の「使い方」を参照) |
| `--disk-main-name <name>` | IPL の起動名 (`--emit disk` のとき。デフォルトは BASIC のファイル名) |
| `--tape-name <name>` | テープの名前 (`--emit tape` のとき。デフォルトは `PROG`) |
| `--wav` | `.wav` も作成する (`--emit tape` のとき) |
| `--slangbuild <path>` | 使用する slangbuild (`--emit` のとき。デフォルトでは上記の順番で探す) |

### 変換に失敗したとき

```
prog.bas:2:4: error HB0301 (BASIC 20): 未対応の命令 CIRCLE
```

- 「ファイル名:ファイルの行:桁」「エラー番号」「(BASIC の行番号)」「内容」の順に表示されます。
- 構文エラーがあると、その時点で停止し、型の検査は行いません。そのため、構文エラーを直すと、別のエラーが表示されることがあります。
- warning では変換は止まりません。warning は、実行結果が HuBASIC と異なる可能性があることを知らせるものです。

### ブラウザで使う (wasm。X1Pen などに組み込むためのもの)

hubasic2sl の変換、slangc のコンパイル、Hu-BASIC と同じ形式のディスクの作成を、.NET の browser-wasm で実行するためのエントリポイントがあります
(`src/SLANGCompiler.HuBasic.Wasm/`。SLANGCompiler.sln には含まれていません。.NET 10)。アセンブラは含まれていないため、アセンブルは呼び出す側で行います。
ビルドとテストは次の 1 行で行います。必要なものは、.NET 10 SDK、python3、AILZ80ASM (`AILZ80ASM_PATH`・PATH・`tools/` の順に探す)、node 22.7 以上
(`NODE` で指定できます) です。node は、最後に wasm の変換・コンパイル・ディスクの作成の結果が CLI と同じかを確認するために使い、見つからない場合はエラーで停止します。
Linux か macOS で実行してください (Windows では WSL などの Linux 環境で実行します)。バンドルの `manifest.json` は、すべての確認に通ったときだけ作成されます。

```sh
scripts/build-hubasic-wasm.sh out/hubasic-wasm
```

出力ディレクトリの内容:

- `_framework/`: wasm 一式 (`dotnet.js` から読み込む。.NET 10 では、ブートの設定が `dotnet.js` の中に含まれ、ほかのファイルの名前にはハッシュが付きます)
- `runtime/`: `x1native`・`x1native_slfs`・`x1native_hufs`・`x1` の env の libraries に挙がっている `.asm`
- `env/`: 4 つの env ファイルのコピー (`x1` は X1Pen の SLANG タブ用。env の `disk.template` で指定するディスクのテンプレートは、バンドルに含みません)
- `include/`: `x1` の env の `#INCLUDE` で使う X1 用の `.LIB` (CHIPLIB・GRAPH・GRAPHF・SOROBAN・SPRLIB・TILELIB・TILESPR・UILIB)
- `LICENSE`・`LICENSE-APACHE-2.0.txt`: ライセンスの表示 (`runtime/libfloat.asm` は Apache License 2.0、ほかは `LICENSE` を参照してください)。
  バンドルを配布するときや、ほかのプロジェクトに取り込むときは、この 2 つのファイルも一緒に置いてください。
- `testdata/`: HuBASIC のテスト用のプログラム 5 本 (HELLO・GRAPH・MUSIC・FLOAT・FILEIO) の `.BAS`・`.SL`・`.bin`・`.LST`・`.d88`。
  同じリビジョンの hubasic2sl・slangbuild (`--emit disk`)・slangc で作成したもので、ブラウザ側のツールの出力と比較するために使います。
  D88 は日付が 0 なので、同じ入力からは同じバイト列になります。FILEIO はファイルの命令を使う例で、`x1native_hufs` のディスクに
  `FILEIO.GREET.TXT` を `--hufs-add GREET.TXT=…,text` で追加しています。
- `testdata/slang/`: X1Pen の SLANG タブ用 (`x1` の env) のサンプル (`examples/x1pen`) の `.SL` と、それを slangbuild・AILZ80ASM でビルドした `.ASM`・`.bin`
- `manifest.json`: 次の情報を含みます。
  - ビルドしたリビジョンの SHA (`slangCompilerRevision`)、`dirty`、バージョン、変換の出力とランタイムの対応番号 (`basAbi`。後述)、`loadAddress` ($1000)・`reservedStart` ($FFE0)、
    ファイルの命令の対応番号 (`basFileAbi`)
  - env ごとの `envType`・`osType`・`defaultOrg`・`defines`・`libraries` (順番どおり)・`defaultDiskMainName`・`diskMainLoad`・`diskMainExec`・`diskVolume`・
    `diskTool` (`slfs-pack` は SLFS のディスク、`hufs-pack` は Hu-BASIC と同じ形式のディスク。ブラウザ側でディスクを作成するときに区別するために使う)
  - testdata を作成したアセンブラ (`assembler`: バージョンと sha256)、`testdata` (`x1native_slfs` でビルドする例。ケースごとのファイルと起動名)、
    `hufsTestdata` (`x1native_hufs` でビルドする、ファイルの命令の例。ケースごとのファイル・起動名と、`--hufs-add` で追加したファイルの `hufsAdd`
    (`name`・`file`・`kind`))、`slangTestdata` (`env`・`includePaths`・ケースごとの `sl`・`asm`・`bin`)
  - slangc のバージョン (`slangcVersion`)、バンドルのすべてのファイルの `files` (path・sha256・size)

スクリプトは、作成したバンドルが manifest と一致しているか (ファイルの一覧・サイズ・sha256・testdata) を最後に確認します。
特定の SHA からバンドルを作成するときは、`git worktree add <一時ディレクトリ> <SHA>` を実行し、その中のスクリプトを実行します。
一時ディレクトリには AILZ80ASM がないので、`AILZ80ASM_PATH` で指定してください。

wasm とランタイムは、同じ SHA から作成した一式をまとめて使ってください (`dirty: true` の一式は使わないでください)。SLANG のコンパイラとアセンブラに渡す値は、現在の slangc・slangbuild と同じにします。
コンパイラには `ENV_TYPE`・`OS_TYPE` (定義済みの定数)、`defines`、`defaultOrg` を、アセンブラには `OS_TYPE`・`ENV_TYPE` と `defines` を渡します。

JavaScript からの呼び出し方:

```js
const { dotnet } = await import('./hubasic-wasm/_framework/dotnet.js');
const runtime = await dotnet.create();
const api = (await runtime.getAssemblyExports('hubasic2sl-wasm')).SLANGCompiler.HuBasic.Wasm.HuBasicWeb;

const bytes = new Uint8Array(await (await fetch('PROG.BAS')).arrayBuffer());
const r = JSON.parse(api.Transpile(bytes, 'PROG.BAS', JSON.stringify({ wait: 'line:480' })));
// r = { ok, sl, diskMainName, requiredEnv, clearTop, diagnostics: [{ severity, code, message, sourceLine, column, basicLine, text }] }
// requiredEnv は、ファイルの命令を使う場合は "x1native_hufs" (そのディスクでビルドする)、使わない場合は null
// clearTop は、CLEAR 番地のうち最も小さいアドレス (使用できる最後のアドレス)。CLEAR 番地がなければ null
// オプションの誤りは { ok: false, error }

const c = JSON.parse(api.CheckLayout(binLength, workEnd));   // workEnd はアセンブラのシンボル __WORKEND__ の値
// c = { ok, message, loadAddress, reservedStart }。message は --check-bin と同じ 1 行。__WORKEND__ がない場合は、呼び出す側でエラーとして扱う
// r.clearTop が null でなければ、代わりに CheckLayoutClear(binLength, workEnd, r.clearTop) を呼ぶ (値はそのまま渡す)。
// プログラムの末尾がそのアドレスを超えたら ok: false (message は error HB0318)。予約領域の検査は常に行う
const v = JSON.parse(api.Version());                          // { version, informational: "0.1.0-alpha+<SHA>", basAbi }
```

- `Transpile` の第 3 引数は、CLI のオプションに対応する項目の JSON です。省略した項目は CLI のデフォルトになり、空文字列は `{}` と同じです。
  項目は `inputEncoding` (`"auto"`・`"utf8"`・`"sjis"`・`"x1"`)、`wait` (`"none"`・`"line:N"`・`"frame"` など。`--wait` と同じ書き方)、
  `stringLen` (1〜255)、`dataBudget`、`noLineNumbers`・`assumeDefint`・`emitLineComments` (true / false) です。
- 結果の SL・診断メッセージ・サイズの検査のメッセージは、同じバージョンの CLI と同じです。

slangc のコンパイルと、Hu-BASIC と同じ形式のディスクの作成 (同じ wasm の `SlangWeb`):

```js
const slang = (await runtime.getAssemblyExports('hubasic2sl-wasm')).SLANGCompiler.HuBasic.Wasm.SlangWeb;

// 1. バンドルの env・runtime・include と、ソース (ソースが #INCLUDE するファイルも) を、.NET のメモリ上のファイルシステムに置く (絶対パス)
slang.PutFile('/slang/env/x1.env', envBytes);
slang.PutFile('/slang/runtime/runtime.asm', runtimeBytes);            // libraries に挙がっている .asm をすべて
slang.PutFile('/slang/include/GRAPH.LIB', libBytes);
slang.PutFile('/work/PROG.SL', sourceBytes);

// 2. コンパイル (slangc -E x1 -L /slang -I /slang/include /work/PROG.SL と同じ)
const c = JSON.parse(slang.Compile('/work/PROG.SL', JSON.stringify({ env: 'x1', libPaths: ['/slang'], includePaths: ['/slang/include'] })));
// c = { ok, asm, overlays: [{ name, asm }], modules: [行] | null, inc | null, c | null, log: [行] }
// asm は slangc の出力と同じ ASM (アセンブルは呼び出す側で行う)。log は slangc の stderr と同じ行 (; Environment:・; Output: の行は含まない)。
// overlays・modules・inc は #MODULE がある場合、c は OscarC の env の場合に入る。オプションの誤りは { ok: false, error }。
// 止まった場合も例外は投げず、ok: false と log で返す。入力のファイルが無い場合、log の最後の行は "Error: File not found: …"。
// 読めないファイルなど、内部で例外が起きた場合は "slangc: error: …" の行になる

// 3. Hu-BASIC と同じ形式のディスク (slangbuild --emit disk -E x1native_hufs と同じ。ビルドした bin と、追加するファイルを渡す)
slang.PutFile('/work/GREET.TXT', textBytes);
const d = JSON.parse(slang.BuildHuDisk(binBytes, JSON.stringify({ mainName: 'PROG', load: 0x1000, exec: 0x1000, add: ['GREET.TXT=/work/GREET.TXT,text'] })));
// d = { ok, d88 (base64) } または { ok: false, error }。add は --hufs-add と同じ書き方 ([名前=]ファイル[,text|,bin])。
// load を省略すると $1000、exec を省略すると load の値。mainName は表示可能な ASCII で 1〜13 文字 (--disk-main-name と同じ決まり)

const sv = JSON.parse(slang.Version());                           // { slangc, informational: "<バージョン>+<SHA>" }
```

- slangc と同じく、#INCLUDE のファイルはソースのディレクトリ、`includePaths` の順に探します。env は `libPaths` のそれぞれの `env/` から、ランタイムは
  `libPaths` のそれぞれと、その `runtime/` から探します。
- 結果の ASM と log は、同じバージョンの CLI と同じです。式・文・#IF の入れ子が 256 段を超えると、ソースのエラーになります (CLI も同じです)。

### 変換の出力とランタイムの対応番号 (BAS_ABI_n)

変換した SLANG は、MAIN の最初で `BAS_ABI_<n>();` を呼びます。これは何もしない関数で、増える命令は 4 バイトです。
ランタイム (`runtime/libx1_basic.asm`) には、同じ番号の `BAS_ABI_<n>` が 1 つだけあります。
番号の異なる組み合わせ (古い変換の出力と新しいランタイム、またはその逆) を混ぜると、アセンブル時に未定義のラベルのエラーになって停止します。
slangc は未知の関数をそのまま CALL にするので、エラーになるのは変換やコンパイルの時点ではなく、アセンブルの時点です。

- 検出できるのは番号の違いだけです。この番号を導入する前の出力や、番号は同じでもコミットが異なる組み合わせでは停止しません。変換の出力とランタイムは、同じ SHA のものを組み合わせて使ってください。
- 変換の出力とランタイムの間の取り決め (関数の引数・戻り値の意味、ワークエリア・バッファの構造、呼び出し順の前提) を変えた場合は、
  ランタイムの `@name BAS_ABI_<n>` と `SlangBackend.BasAbi` の番号を一緒に 1 つ上げます (迷ったら上げてください)。
  ランタイムの内部だけの修正 (変換の出力が前提にしていない動作を HuBASIC に合わせる、など) では上げません。
- この番号は、ブラウザ向けのバンドルの `manifest.json` の `basAbi` と、wasm の `Version()` の `basAbi` にも出力されます。
- `x1native_hufs` 向けの出力 (ファイルの命令を使うプログラムか、`--env x1native_hufs` を指定したもの) は、続けて `BAS_FABI_<n>();` も呼びます
  (ランタイムは `runtime/libx1_basic_file.asm`、番号は `SlangBackend.BasFileAbi` と manifest の `basFileAbi`)。それ以外の環境向けの出力には含まれません。

## 変数と値

- 変数の型は HuBASIC と同じ決まりで、整数 (`A%` か `DEFINT`)・浮動小数点数 (`A`、`A!` か `DEFSNG`。倍精度の `A#` と `DEFDBL` も同じ浮動小数点数として扱います)・
  文字列 (`A$` か `DEFSTR`) です。型の接尾辞がなく、DEFxxx の対象でもない変数は、HuBASIC と同じく浮動小数点数になります (`--assume-defint` を指定した場合は整数)。`DEFINT A` の後の `A` と `A%` は同じ変数で、`A!` と `A#` は別の変数です。
- `FOR` の変数も浮動小数点数にできます (`STEP .25` のような小数の増分も使えます)。整数の `FOR` より遅いので、速度が必要な場合は `DEFINT` か `%` で整数にしてください。
- 浮動小数点数は SLANG の FLOAT (24 ビット、有効数字約 5 桁、約 ±1.8E+19 まで) で計算します。整数の変数に代入するときは四捨五入します
  (65535 を超えると Overflow)。`PRINT` での表示は HuBASIC と同じ形式 (`.5` / `-.25` / `1E+18`) で、桁数は 5 桁です。
- 整数は 16 ビット (-32768〜32767) です。65535 までの数は、ラップアラウンドした値として代入されます。文字列は 255 バイトまでです (`--string-len N` を指定した場合、変数に代入できるのは N バイトまで)。
- 配列は 2 次元まで (`DIM A(100)`・`DIM B(10,20)`) で、整数・浮動小数点数・文字列の配列を使えます。上限は定数か変数 1 つで指定します (後述)。
  1 次元の配列の上限は、整数の配列で 0〜8191、浮動小数点数の配列で 0〜5460、文字列の配列で 0〜63 です。`--string-len N` を指定した場合、文字列の配列は 0〜16384/(N+1)-1 (割り算の余りは切り捨て) です。
  2 次元の配列では、2 つの次元の要素数の積 ((上限1+1)×(上限2+1)) が、1 次元の場合の要素数 (上限+1) を超えないようにします。
  `DIM` なしで使うと、上限は 10 (2 次元では 11×11) になります。
  添字の範囲は次元ごとに検査します。配列の領域は、`DIM` の上限の分だけ確保します。
  同じ配列の `DIM` が複数ある場合は、大きい方の分を確保します (2 次元の場合は次元ごとに)。`DIM` がない場合は 11 要素、2 次元では 121 要素を確保します。文字列の配列は、デフォルトでは 1 要素 256 バイト (`--string-len N` を指定した場合は N+1 バイト) です。
  メモリを節約したいときは、必要な分だけの `DIM` を書いてください。
- `DIM` の上限には、変数 1 つ (と、それに整数の定数を足し引きしたもの) も書けます (`N=10:DIM A(N)`、`DIM C(N,N+1)`、`DIM B(N-1)`)。
  ただし、その変数に値を代入しているのが、プログラム全体で整数の定数の代入 (`N=10`) だけの場合に限ります。`INPUT`・`READ`・`FOR`・`SWAP` や
  計算 (`N=X*2`) で値が代入される変数や、`DIM A(N*2)`・`DIM A(N+M)` のような式は error HB0304 です。配列の領域は、その変数が取り得る値
  (代入される定数と、プログラムの開始時・`CLEAR` の後の 0) から求めた最大の上限の分だけ確保します (実際には使われない大きな値の代入があっても、その分を確保します)。
  代入される値と、足し引きする定数は、その和も含めて -32768〜32767 にしてください。外れた場合は error HB0304 です (`N%=-&HFFFF` のように 16 ビットでラップアラウンドする値など)。
  実行時に上限が負になった場合は、HuBASIC と同じく Subscript out of range です。どの値でも負になる形 (`N=0:DIM A(N-1)`) は error HB0305 です。
- 3 次元以上の配列は使えません (error HB0303。HuBASIC では使えます)。同じ名前の配列を 1 次元と 2 次元の両方で使うと error HB0314 です (HuBASIC では実行時に Duplicate definition)。
- 文字列の 2 次元の配列を `DIM` なしで使うと、デフォルトの 1 要素 256 バイトでは、121 要素で 1 つの配列の上限を超えます (error HB0305)。
  `DIM` で大きさを指定するか、`--string-len` で文字列の長さの上限を短くしてください (134 以下なら収まります)。静的データの合計が上限を超えた場合 (error HB0309) も、
  文字列を短くすれば収まるときは、収まる `--string-len` の値をエラーメッセージに表示します。
- `VAL`・`READ`・`INPUT` での数値の読み取り方は HuBASIC と同じです。読み取れたところまでの値になり (`12X` は 12)、読み取れなければ 0 です。数値の中の空白は読み飛ばします。
- 数値は 10 進・`&H`・`&O`・`&B`、小数・指数で書けます。32768 以上の 10 進の数は浮動小数点数になります。
- 演算子: `+ - * / \ MOD ^`、`= <> < > <= >=`、`NOT AND OR XOR`、文字列の `+` と比較。優先順位と丸め方は HuBASIC に合わせています。

## 対応している命令

```
REM (')  LET  GOTO  GOSUB  RETURN [行]  ON 式 GOTO/GOSUB/RESTORE  IF … THEN … ELSE …
LABEL "名前"  GOTO "名前"  GOSUB "名前"  ON 式 GOTO/GOSUB 行か "名前",…
FOR … TO … STEP / NEXT [変数,…]  REPEAT / UNTIL  WHILE / WEND  END
DIM  DEFINT/DEFSNG/DEFDBL/DEFSTR  DATA  READ  RESTORE [行]
PRINT (; , SPC() TAB() USING)  PRINT#0  PRINT#n  LOCATE x,y  CLS [n]  COLOR [前景][,背景]  WIDTH 40/80[,行[,a,b]]
CONSOLE [ys,yl[,xs,xl]]   (テキストの窓。下の説明)
CFLASH [n]  CSIZE [n]  CGEN [n]  DEFCHR$(n)=文字列  LINE [(x1,y1)]-(x2,y2),"文字"[,B|BF]
LINE [(x1,y1)]-(x2,y2),PSET|PRESET[,色][,B|BF]   (グラフィック画面の線・箱・塗りつぶした箱。始点を省くと最後の点から)
PSET(x,y[,色])  PRESET(x,y[,色])   (グラフィック画面の点。色は括弧の中)
PAINT (x,y),色[,境界色 (7 つまで)]
MID$(変数,位置[,長さ])=文字列  INPUT ["案内";|,] 変数,…  SWAP a,b  CLEAR [番地]
OUT ポート,値  INIT  CLICK ON/OFF  REPEAT ON/OFF  PALET [c,p]  PRW [n]
POKE 番地,値[,値…]  POKE@ ポート,値[,値…]  CALL 番地  TIME=秒
PLAY "MML"  PLAY n  MUSIC (PLAY と同じ)  TEMPO n  BEEP [0|1]  SOUND レジスタ,値  PAUSE n  RANDOMIZE [n]
VSYNC [n]   (HuBASIC にない命令。下の説明)
KBUF ON/OFF・SCREEN …・KEY n,文字列   (何もしない。warning が出ます)
KEYLIST n・KLIST n・KMODE n   (X1turbo の形。何もしない。0 以外は warning が出ます)
```

- `IF` の `THEN` は、HuBASIC と同じく、条件の後ろに文が続く場合は省略できます (`IF A=1 PRINT "P"`、`IF A$="Y" GOSUB 100 ELSE 200`)。
  動作は `THEN` を書いた場合と同じです。条件の後ろが空の形 (`IF A=1`、`IF A=1 ELSE …`、`IF A=1 :PRINT …`) は error HB0208 です
  (HuBASIC では空の THEN 節として扱われます)。
- 文の区切りの `:` は、HuBASIC と同じく、文が終わる位置であれば省略できます (`COLOR 4 LOCATE 0,2 PRINT "A"`、`A=1 B=2`)。
  `PRINT "A" PRINT "B"` のように、文の続きを読み取る位置で省略するとエラーです (HuBASIC でも Syntax error)。
- `GOTO "名前"` などは、`LABEL "名前"` の文の直後にジャンプします (行の途中でもかまいません)。名前は、大文字小文字と空白まで一致するものだけが対象です。
  同じ名前の `LABEL` が 2 つある場合は、前の方にジャンプします (warning HB0505)。名前には文字列の定数だけを書けます。
- `CALL` は指定したアドレスの機械語を呼び出します (RET で戻ります。IX・IY は保存します)。機械語は `POKE` で書き込んでください。変換したプログラムは
  $1000 から配置され、変数などのワークエリアがその後ろに続きます。機械語や `POKE` で使うアドレスが、これと重ならないようにしてください
  (`CLEAR 番地` を書くと、ビルド後のサイズの検査で、プログラムの末尾がそのアドレスを超えないかを確認します。下の `CLEAR` を参照)。
- 引数のない `CLEAR` は、HuBASIC と同じく、変数を 0 または空にし、配列を削除し (もう一度 `DIM` できます)、FOR・GOSUB のスタックを空にし
  (以後の `NEXT`・`RETURN` は NEXT without FOR・RETURN without GOSUB になります)、`DATA` の読み取り位置を先頭に戻し、開いているファイルを閉じます。
  `CLEAR 番地` は、HuBASIC と同じく変数を消さず、BASIC が使うメモリの上限 (使用できる最後のアドレス) を設定するだけです。
  アドレスには整数の定数だけを書けます (`CLEAR &HDFFF`、`CLEAR 57343` のほか、整数の定数の足し引き・掛け算の式 `CLEAR &H7000+&H1000` も書けます。
  式の中の数は 0〜65535 です。変数を使った式や小数 (`CLEAR 57342.9`、`CLEAR 5E4`) は error HB0317)。`CLEAR 番地` が 2 つ以上ある場合は、最も小さいアドレスを使います。
  変換したプログラムは $1000 から配置するので、$1000 より前のアドレスは error HB0317 です。ビルド後のサイズの検査 (`--emit` と `--check-bin`) で、
  プログラムの末尾がそのアドレスを超えた場合は、error HB0318 で停止します (ブラウザでは `CheckLayoutClear`)。
- `POKE@`・`PEEK@` は I/O 空間 (テキスト VRAM `&H3000`〜・アトリビュート `&H2000`〜 など) を読み書きします。値は 0〜255 で、範囲外は Illegal function call です (`POKE` も同じです)。
  HuBASIC と同じく、値は先に 16 ビットでラップアラウンドするので、`-65535` は 1 として書き込まれます。
- `TIME` はサブ CPU の時計で数える秒数です (`CALL` で機械語を実行している間も進みます)。
- `PRINT USING` は数値の書式だけに対応しています (`# . + - **` と `,` の区切り)。`PRINT#0` は制御コードも文字として表示する画面への出力、`PRINT#n` (n は 1〜15) はファイルへの出力です (後述の「ファイルの命令」を参照)。
- `WIDTH` の 2 つ目以降の引数 (`WIDTH 40,25,0,1` のような X1turbo の形式) には、数値の定数だけを書けます。画面は常に 25 行で、行数が 25 の場合は
  何も表示せずに受け付け、25 以外の場合と 3 つ目・4 つ目の引数がある場合は、warning HB0705 を出して無視します。
  `KEYLIST n`・`KLIST n` (ファンクションキーの表示)・`KMODE n` (漢字モード) も数値の定数だけを受け付け、何もしません (引数のない `KEYLIST` は未対応です)。
- `PLAY` の MML の音量 `V` は 0〜16 です。`V16` は PSG のハードウェアエンベロープを使います (音量のレジスタに 16 を書き込みます)。
  エンベロープの形 (`SOUND 13,…` で設定した値。設定していなければ 0 で、1 回だけ減衰して消える形) は音符ごとに書き直し、最初から始め直します。
  エンベロープの長さ (周期) は書き込まないので、`SOUND 11,…`・`SOUND 12,…` で設定してください。
  `V` の後の数字は、先頭 2 桁が 16 以下なら 2 桁を、そうでなければ先頭 1 桁を使い、それに続く数字は捨てます (`V17` は 1、`V107` は 10。HuBASIC と同じです)。
- `INPUT` は 1 行入力です (BS で 1 文字削除し、RETURN で確定します)。数値として読み取れなくても再入力は求めず、0 になります (HuBASIC と同じです)。
- `PRINT` の文字列の中のカーソル制御コード (`CHR$(28)`〜`CHR$(31)`) でカーソルが移動します。`CHR$(11)` は窓の左上へ移動し、`CHR$(12)` は窓の中を消去します。
  `CHR$(14)` は窓の上端の行からカーソルの行までを 1 行上にずらしてカーソルの行を空け、`CHR$(15)` はカーソルの行から窓の下端の行までを
  1 行下にずらしてカーソルの行を空けます (カーソルは移動しません。HuBASIC と同じです)。`PRINT#0` では、これらはすべて文字として出力されます。
- `PRINT ,` は、10 桁ごとの区切り (画面上の桁) まで空白を出力します。次の区切りが行 (窓) の右端を超える場合は、右端まで空白を書いて
  次の行に折り返し、その位置が区切りでなければ次の区切りまで進みます (HuBASIC と同じです)。
- `CONSOLE ys,yl,xs,xl` は、行 ys から yl 行・桁 xs から xl 桁の長方形を、文字を出力する窓にします (`CONSOLE ys,yl` は全桁が対象で、
  引数のない `CONSOLE` は全画面に戻します)。窓を設定すると、カーソルは窓の左上に移動します。その後の表示・改行・折り返し・スクロール・
  `CLS` (`CLS 4` のテキストも含む)・`INPUT` は窓の中だけで行われ、窓の外は変わりません。`LOCATE`・`TAB`・`PRINT ,` の区切り・
  `CHARACTER$`・`SCRN$` の座標は画面全体での座標のままで、`LOCATE` で窓の外を指定すると Illegal function call です。
  テキストの `LINE` は、窓に関係なく描画します。`WIDTH`・`INIT` を実行すると、窓は全画面に戻ります。引数の範囲 (ys 0〜24、yl 1〜25-ys、
  xs 0〜桁数-1、xl 1〜桁数-xs) を外れると Illegal function call です。これらはすべて HuBASIC で確認した動作です。
  `CONSOLE` の後に `:` なしで別の文を続けることはできません (`CLS` などと同じです)。
- グラフィックの `LINE` は、SLANG の X1 用グラフィックライブラリ (`libx1_grp`) の線の描画を使います (使うとプログラムが約 2KB 大きくなります)。箱と `BF` は直接塗ります。
  `PRESET` は、HuBASIC と同じく、指定した色のビットを落とします (箱と `BF` の場合)。
- `VSYNC [n]` は HuBASIC にない、hubasic2sl 独自の命令です。垂直帰線期間の開始を n 回待ちます (1 秒に約 60 回。n を省略すると 1)。
  ゲームを `--wait none` (ウェイトなし) で変換し、メインループに `VSYNC 1` などを書いて速度をそろえる使い方を想定しています
  (ループの中身が 1 フレームより短ければ、1 周が n フレームになります。長ければ、その分遅くなります)。`--wait` の指定に関係なく有効です。
  n はほかの数値の引数と同じく整数に変換され、0 以下なら待ちません。`VSYNC` を書いたプログラムは、実際の HuBASIC では動きません
  (HuBASIC でも動かしたい場合は、コメントの `'#VSYNC n` と `--wait frame` を使ってください)。
  `VSYNC` は予約語なので、`VSYNC` で始まる名前は使えません (`VSYNCX=1` は `VSYNC` の文として解釈されます)。
- `PSET(x,y[,色])` は点を指定の色で描き、`PRESET(x,y[,色])` は色のビットを落として描きます (HuBASIC と同じく、色は括弧の中に書きます。
  `PSET (x,y),色` は HuBASIC でも Syntax error です)。色を省略すると、現在の前景色 (`COLOR`) を使います (`PRESET` では前景色のビットを落とします)。
  画面の外の点は何もしません。色が 0〜7 の範囲外なら Illegal function call です。`POINT(x,y)` はその点の色 (0〜7) を返し、画面の外なら -1 を返します。
  これらはすべて HuBASIC で測定した動作です (320 ドット・640 ドットの両方)。
- `LINE -(x2,y2)` (始点を省略した形) は、最後に描いた `LINE` (グラフィックの `LINE` とテキストの `LINE` で同じ点を共有します) の終点から線を引きます。
  プログラムの開始時の点は (10,15) です (HuBASIC の起動直後と同じです)。`PSET`・`PRESET`・`PAINT`・`CLS`・`WIDTH`・`INIT`・`CLEAR` では変わりません。
  始点を省略した `LINE` を使うプログラムでは、すべての `LINE` が終点を記録する処理を通ります (使わないプログラムの出力は変わりません)。
- `STEP` (`PSET STEP(…)`・`LINE (…)-STEP(…)`) は HuBASIC (CZ-8FB01) にない書き方で、hubasic2sl でもエラーです。
- `PAINT` は `libx1_grp` の塗りつぶしを使います (使うとプログラムが約 1.3KB 大きくなり、ワークエリアが 1KB 増えます)。境界色を省略すると、塗る色だけが境界になります。
  塗り始めの点が画面の外なら何もしません。HuBASIC よりはるかに高速に塗ります。

## 対応している関数

```
ASC  CHR$(a[,b,…])  MID$(s,n[,m])  LEFT$  RIGHT$  STRING$(n,s または 文字コード)  VAL  STR$  HEXCHR$  MIRROR$  CGPAT$
CHARACTER$(x,y)  INKEY$  INKEY$(0)  INPUT$(n)  INP  STICK  STRIG  RND  INT
ABS  SGN  SQR  SIN  COS  TAN  ATN  LOG  EXP  FIX  CINT  FRAC  CSNG  CDBL  PAI  RAD
LEN  INSTR([n,]a$,b$)  HEX$  BIN$  SPACE$  SCRN$(x,y,n)  PEEK(番地)  PEEK@(ポート)  TIME  POINT(x,y)
```

- 数学関数は FLOAT の精度で計算し、通常は HuBASIC と 4〜5 桁一致します。大きな引数の `SIN`・`COS`、0 に近い引数の `SIN`、1 に近い引数の `LOG` では、一致する桁数が少なくなります。
- `HEXCHR$` は、HuBASIC と同じく、スペースを区切りとして読み飛ばし、スペースか文字列の末尾の直前の 1 桁は 1 バイトとして扱います
  (`"0102 0304"` は 4 バイト、`"123 4"` は &H12・&H03・&H04)。空の文字列と、16 進の数字でもスペースでもない文字は Illegal function call です。
- `MIRROR$(s)` は、各バイトのビットの並びを左右反転します (&H83 は &HC1。PCG のパターンを左右反転するのに使います)。
  HuBASIC と同じく、引数が文字列の変数か配列の要素の場合は、その変数の内容もその場で書き換わります (`B$=MIRROR$(A$)` の後は A$ も反転しています)。
  定数や式 (`MIRROR$(A$+"")`) の場合は、元の値は変わりません。HuBASIC では `MIRROR$(MID$(A$,1))` も A$ を書き換えますが、hubasic2sl では書き換えません。
- `BIN$(n)` は、HuBASIC と同じく、16 ビットの値を先頭の 0 を付けない 2 進数の文字列にします (`BIN$(5)` は `101`、`BIN$(-1)` は `1` が 16 個)。引数の扱いは `HEX$` と同じです。
- `PAI`・`RAD`・`SCRN$`・`PRW`・`LABEL` は、HuBASIC と同じく予約語です (`RADIUS`・`PAIR`・`LABELX` のような変数名は使えません)。

## ファイルの命令 (x1native_hufs)

```
OPEN "O"|"I"|"A",#n,名前   CLOSE [#n,…]   PRINT #n,…   PRINT #n,USING …   WRITE #n,式,…
INPUT #n,変数,…   LINE INPUT #n,文字列の変数   EOF(n)   KILL 名前   NAME 古い名前 AS 新しい名前   MAXFILES n
OPEN "R",#n,名前   FIELD #n,幅 AS 文字列の変数,…   LSET 変数=文字列   RSET 変数=文字列   GET #n[,レコード]   PUT #n[,レコード]
LOC(n)   LOF(n)
FILES [ディスクリプタ]   DEVI$ ディスクリプタ,レコード,文字列の変数,文字列の変数   DEVO$ ディスクリプタ,レコード,文字列,文字列
```

ファイルの命令を使うプログラムは、`x1native_hufs` の環境 (Hu-BASIC (CZ-8FB01) と同じ形式の 2D のディスク。[HUFS.md](HUFS.md) を参照) で
ビルドします。ファイルはプログラムと同じディスクに作成され、Hu-BASIC との間で互いに読み書きできます (同じプログラムを Hu-BASIC と並べて実行し、
画面と、書き込んだファイルのバイト列が同じになることを確認しています)。

- `hubasic2sl PROG.BAS --emit disk` で、`x1native_hufs` のディスクが作成されます。変換だけを行う場合は、SLANG の先頭に
  `// env: x1native_hufs` の行が書かれ、「`slangbuild -E x1native_hufs` で組み立ててください」というメッセージが表示されます。
- `PRINT#0` (制御コードも文字として表示する画面への出力) は、ファイルの命令には含まれません (これまでどおり `x1native_slfs` などでビルドできます)。
- ファイル番号は 1〜`MAXFILES` です (開始時は 2。`MAXFILES n` で 0〜15 に変更できます)。`#` の後ろには式も書けます (`PRINT #N+1` は N+1 番。
  Hu-BASIC と同じです)。ただし、`PRINT#0` の 0 だけは、これまでどおり 1 つの数値だけをファイル番号として読み取ります (`PRINT#0+1` は、`+1` を出力する式として扱い、画面に 1 を表示します)。
- ファイル名には `"0:"` を付けても付けなくてもかまいません。ほかのドライブや `CAS:` などは使えません (Bad file descripter)。
  名前は 13 文字、拡張子は 3 文字までで、大文字と小文字は区別します。
- `MAXFILES`・`WRITE`・`AS`・`DEVI$`・`DEVO$` は、これまでどおり変数名としても使えます (`MAXFILES=2` は代入です。代入として解釈できない場合だけ命令として扱います)。

### サイズ

- ファイルの命令を使うと、プログラムは約 **4.6 KB** 大きくなります。内訳は、ファイルの読み書きの処理が約 3.2 KB、BASIC の命令の処理が約 1.5 KB です。
  この中には、ファイル 2 つ分のバッファと、FAT・ディレクトリのコピーが含まれます。
- ファイル番号 3 以降は、1 つにつき **272 バイト** ずつ大きくなります。バッファを確保する数は、定数で書いたファイル番号と `MAXFILES` の最大値です。
  ここでの定数には、`#1+1` のような整数の定数の足し引き・掛け算の式も含みます。それ以外の式 (変数を含む式や、小数・割り算を含む式など) をファイル番号か `MAXFILES` に書くと 15 個分を確保し、warning HB0707 が出ます。
- `INPUT#` で数値を読むと、`VAL`・`READ`・`INPUT` (キーボード) で数値を読んでいないプログラムでは、数値を読み取る処理の分だけ約 **1.6 KB** 大きくなります。
- ランダムファイル (`OPEN "R"`・`FIELD`・`LSET`・`RSET`・`GET`・`PUT`) を使うと、さらに約 **0.8 KB** 大きくなり、ランダムファイルに使うファイル番号 1 つにつき
  **256 バイト** (レコードのバッファ)、`FIELD` で指定した変数 1 つにつき 5 バイト増えます。レコードのバッファを確保する数は、ランダムファイルに使う、定数で書いたファイル番号の最大値です。
  ファイル番号にそれ以外の式を書いた場合は、ファイルのバッファと同じ数を確保します。シーケンシャルファイルだけを使うプログラムでは増えません。
- `FILES` を使うと約 **0.5 KB**、`DEVI$`・`DEVO$` を使うと約 **0.45 KB** (うち 260 バイトはレコード 1 つ分のワークエリア) 大きくなります。
  使わないプログラムでは増えません。

### Hu-BASIC に合わせてある動作 (Hu-BASIC で測定したもの)

- `PRINT#` はファイルごとに桁位置を数え、`,` は 8 桁ごとの区切りです (画面では 10 桁)。`TAB`・`SPC`・`USING` も使えます。行末は CR だけです。
  桁位置を 0 に戻すのは文の終わりの改行だけで、文字列の中の CR (`CHR$(13)`) は 1 文字として数えます。
  `CLOSE` のときに、ファイルの末尾に `$1A` を 1 つ書き込みます (何も書かずに閉じた場合も、`$1A` だけのファイルになります)。
- `WRITE#` は、値を `,` で区切り、文字列を `"` で囲み、数値は前後に空白を付けずに書き込みます (`1,"A",-2.5`)。
- `INPUT#` は項目を 1 つずつ読み、読み残した部分は次の `INPUT#` で続けて読みます (文や行をまたぎます)。先頭の空白は読み飛ばし、`"` で始まる場合は次の `"` までを読みます
  (間にある `,` も含みます)。文字列は `,` か CR まで (末尾の空白は残ります)、数値は空白か `,` か CR までを読みます (読み取り方は `VAL` と同じで、`12AB` は 12 です)。
  1 項目は 254 文字までです (255 文字目は捨て、その後ろは次の項目として読みます)。
- `LINE INPUT#` は CR までを読みます。255 文字を読んだ場合、残りは次に読みます。
- `EOF(n)` は、次の文字が `$1A` か、ファイルの物理的な末尾であれば -1 を返します。`$1A` の後ろを読むと Input past end です。
- `OPEN "A"` は、最後のレコードの最初の `$1A` の位置から追記します。ファイルがなければ File not found です (新しく作成はしません)。
- `CLOSE #n` の n が開いていなければ、何もしません。`NAME` は開いているファイルにも使えます。
- エラー番号とメッセージ: Bad file mode (30)・FIELD overflow (50)・Bad file number (52)・File not found (53)・Already open (54)・Device I/O error (56)・
  File already exists (57)・Device full (60)・Input past end (61)・Bad allocation table (64)・Bad file descripter (65。Hu-BASIC の綴りのまま)・
  Bad record (66)・File not open (71)・Write protected (72)。

### ランダムファイル (Hu-BASIC で測定したもの)

- レコードは 256 バイト固定です。レコード r は、ファイルの先頭から r×256 バイトの位置です (レコード 0 もあります)。
  ファイルの種類は Asc で、サイズ欄は 0 です (Hu-BASIC と同じです)。
- `GET #n`・`PUT #n` でレコード番号を省略すると、`LOC(n)` の次のレコードが対象になります (開いた直後は 1)。
- `LOC(n)` は最後に `GET`・`PUT` したレコードの番号 (開いた直後は 0)、`LOF(n)` は最後のレコードの番号 (レコード数 - 1。空のファイルなら 0) です。
  シーケンシャルファイルでは、`LOC` は、書き込み用のファイルでは現在のレコード (位置 ÷ 256)、読み込み用のファイルでは最後に読んだバイトのレコード (読む前は -1) です。
- `GET` で `LOF` より後ろを読むと Input past end です (`LOC` もバッファも変わりません)。`PUT` で後ろのレコードに飛ばして書き込むと、その間のレコードの
  内容は不定です (Hu-BASIC も同じです)。1280 番以降 (ディスクの容量より後ろ) への `PUT` は Device full です。
- `FIELD` の幅は 0〜255 (範囲外は Illegal function call) で、合計は 256 までです (超えると FIELD overflow)。`FIELD` の直後から、変数の値は
  バッファの内容になります。同じファイル番号の `FIELD` を何度実行しても、前の `FIELD` も有効なままで、重なった部分は互いの変数から見えます。
  同じ変数を `FIELD` し直すと、後の `FIELD` の位置に対応が移ります。
- `LSET`・`RSET` は、文字列を幅にそろえてバッファに書き込みます。`LSET` は左寄せ、`RSET` は右寄せで、余りを空白で埋め、幅より長い文字列は先頭から幅の分だけを使います。ディスクに書き込むのは
  `PUT` のときだけです。`FIELD` していない変数への `LSET`・`RSET` は、その変数の現在の長さにそろえます。
- `FIELD` した変数に通常の代入 (`LET`・`INPUT`・`READ` など) をすると、変数はその値になり、バッファとの対応が外れます (バッファは変わりません)。
  `MID$` の文と、変数を書き換える `MIRROR$` は、バッファの内容も書き換えます。`SWAP` すると、バッファとの対応も入れ替わります。
- どのモードでも、`OPEN` するとそのファイル番号のバッファは 0 で埋められます。`CLOSE` の後も `FIELD` した変数はバッファと対応したままなので、
  開き直すと、その変数は文字コード 0 の文字の並びになります。
- ランダムファイルへの `INPUT#`・`EOF` と、シーケンシャルファイルへの `GET`・`PUT` は Bad file mode です。開いていないファイル番号への `FIELD`・`GET`・
  `PUT`・`LOC`・`LOF` は File not open です。

### FILES・DEVI$・DEVO$ (Hu-BASIC で測定したもの)

- `FILES` は、最初に `65 Clusters free` (空きクラスタの数。1 クラスタは 4 KB) の行を表示し、続いてディレクトリエントリごとに 1 行を表示します。
  `FILES` の前に改行はしません (カーソルの位置から表示します)。一覧の途中で一時停止はしません。
  ```
  Asc       "0:DATA         .TXT"         '26/11/06 FRI 09:57
  Bin*#     "0:PROT         .   "         '26/01/01 ??? 02:03
  ```
  - 種類は、`Dir` ($80)・`Bin` ($01)・`Bas` ($02)・`Asc` (それ以外) の順に判定します。$40 (書き込み禁止) なら `*` を、$20 なら `#` を後ろに付けます。
    $10 (隠しファイル) のエントリと、削除したエントリは表示しません。
  - 種類・名前・日付の間は、`PRINT` の `,` と同じ 10 桁ごとの区切りです (`WIDTH 40` では、日付は次の行の先頭に表示されます)。
  - 名前と拡張子は空白で埋めたまま、文字は `PRINT` と同じように表示します。
  - 日付は、エントリの年・月と曜日・日・時・分です。年・日・時・分は、4 ビットずつ `'0'` に足した文字で表示します (BCD でない値は `:`〜`?` になります)。
    月は上位 4 ビットを 10 進 2 桁で、曜日は下位 3 ビットで `SUN`〜`SAT` と `???` (7) を表示します (曜日は計算せず、書き込まれている値を使います)。
  - ディスクリプタが `"0:"` で始まるか、`:` を含まない場合 (`""` も含む) は、ドライブ 0 を対象にします (その後ろの名前は見ません)。
- `DEVI$ "0:",r,A$,B$` は、ディスクのレコード r (0〜1279。256 バイト) を、ファイルシステムを経由せずに読み込み、前半の 128 バイトを A$ に、
  後半の 128 バイトを B$ に代入します。変数は配列の要素でもかまいません。`FIELD` した変数の場合は、バッファとの対応が外れます (通常の代入と同じです)。
- `DEVO$ "0:",r,文字列,文字列` は、2 つの文字列 (どちらもちょうど 128 バイト。そうでなければ Illegal function call) をレコード r に書き込みます。
  FAT・ディレクトリのレコードにも書き込めます。書き込んだ後の `FILES`・`OPEN` は、書き換えたディレクトリを読み直します (開いているファイルがない場合)。
- レコード番号は 0〜1279 で、範囲外は Bad record です (小数は四捨五入します)。ディスクリプタの決まりは `FILES` と同じです。

### Hu-BASIC との違い (ファイルの命令)

- 同じファイルを 2 つのファイル番号で開く場合、どちらも読み込みなら開けますが、書き込みのモード (`"O"`・`"A"`・`"R"`) が含まれると Already open です (Hu-BASIC ではエラーになりません)。
- Hu-BASIC では、ファイルを閉じるのは `END` だけで、エラーで停止したとき・プログラムの末尾を越えて終了したとき・`MAXFILES` のときは、書き出さずに破棄します。
  hubasic2sl では、どの場合もファイルを閉じて書き出します。
- `MAXFILES n` は、n がバッファを確保した数を超えると Illegal function call です (定数で書いた場合は超えることはありません)。
  `MAXFILES` は変数を消去します (Hu-BASIC と同じです) が、`FOR`・`GOSUB` の途中の状態は消去しません。
- 作成したファイルの日付は 0 です (`FILES` では `'00/00/00 SUN 00:00` と表示されます)。ドライブ 1〜3 は使えません。
- `FILES`・`DEVI$`・`DEVO$` のディスクリプタに、ドライブ 0 以外 (`"1:"`・`"CAS:"`・`"MEM:"` など) を指定すると Bad file descripter です
  (Hu-BASIC では Device offline (73)・Out of tape (27)・Bad screen mode (25) など)。
- 開いているファイルがあるときに、`DEVO$` でレコード 0〜31 (IPL・FAT・ディレクトリ) に書き込むと Already open です (Hu-BASIC では書き込みます)。
  開いているファイルが持っている FAT・ディレクトリのコピーと食い違い、ディスクを壊すおそれがあるため、エラーにしています。
- `FILES` の空きクラスタの数は、FAT の 2〜79 番の空きを数えます。Hu-BASIC は FAT の 0〜127 番の 0 を数えます。Hu-BASIC でフォーマットした
  ディスクと、hubasic2sl で作成したディスクは、どちらも 80〜127 番が埋まっているので、同じ数になります。
- ランダムファイルへの `PRINT#`・`WRITE#` は Bad file mode です (Hu-BASIC ではレコードのバッファに書き込みます)。
- `FIELD` で重なった変数どうしを、`MID$` の文や `LSET`・`RSET` の左辺と右辺に使うと、結果が異なることがあります。Hu-BASIC はバッファ上で
  1 バイトずつコピーするので、コピーした文字をさらにコピーします。たとえば `FIELD #1,6 AS A$:FIELD #1,6 AS B$:LSET A$="ABCDEF":MID$(A$,2)=B$` は、Hu-BASIC では
  `AAAAAA` になり、hubasic2sl では右辺の値を先に取り出すので `AABCDE` になります。
- `FIELD` の `AS` の後ろに配列の要素は書けません (error HB0301)。`FIELD` した変数と配列の要素を `SWAP` すると、バッファとの対応は外れます
  (Hu-BASIC では配列の要素に対応が移ります)。`--string-len` より広い幅の `FIELD` は String too long です。
- `MKI$`・`CVI` などの数値と文字列の変換 (error HB0302)・`DSKF`・`LFILES` は未対応です。

## 未対応のもの (変換時にエラーになるもの)

- 命令: `CIRCLE`・`POLY` などほかのグラフィックの命令、`DEF FN`、`ON ERROR`、`USR`、`ERASE`、
  `CLEAR` の引数を 2 つ書く形式 (`CLEAR 1,&HDFFF`)、`LOADM`・`RUN "ファイル"`、`TIME$`、キーボードからの `LINE INPUT`、
  `LOAD`/`SAVE` などのディスク・テープの命令 (error HB0301)
- 関数: `OCT$`・`MKI$`・`CVI` など (error HB0302)
- 3 次元以上の配列 (error HB0303。2 次元までに限っています)、`MID$` の文での配列の要素
- `PAINT` の色の省略、タイルパターン (`PAINT`・`BF` の文字列)
- 名前を使ったジャンプ先の式 (`GOTO A$`)、`RESTORE "名前"`・`RETURN "名前"`

## HuBASIC との違い (分かっているもの)

実際の HuBASIC (エミュレータ上で実行したもの) と比較して分かっている違いです。

- 数値と計算
  - 整数の計算結果の絶対値が 65535 を超えても、Overflow で停止せず、ラップアラウンドした値のまま続けます。整数どうしの計算の途中の値も 16 ビットでラップアラウンドします
    (HuBASIC は途中の値を保持します)。整数の変数の -32768 の `ABS` も -32768 です。
  - 浮動小数点数は有効数字約 5 桁・約 ±1.8E+19 までです (HuBASIC は 8 桁・E±38)。表示の桁数のほかに、`INT(65535.9)` が 65536 になる、
    `A%=65535.4` が Overflow になる、などの違いがあります。`EXP(88)` は Overflow、`EXP(-100)` は 0、`TAN(PAI(.5))` は大きな値になります。
  - 浮動小数点数のオーバーフローは、整数への代入・表示・比較の時点でエラーになります (HuBASIC は計算した時点)。
  - 小数の `STEP` を使った `FOR` は、繰り返しの回数が HuBASIC と 1 回異なることがあります。
  - `PRINT USING`: 小数部の桁数が多い (6 桁以上) と、FLOAT の誤差による下位の桁が表示されます。131072 を超える整数は正確に表示されません。`1E18` のような大きな値も表示します
    (HuBASIC は Format over)。書式に数値の欄がない場合、HuBASIC は Illegal function call ですが、変換したプログラムは値を通常どおり表示します。
  - `RANDOMIZE` の後の乱数の並びは HuBASIC と異なります。
- プログラムの流れ
  - 引数のない `CLEAR` の後の `WEND`・`UNTIL` は、HuBASIC では WEND without WHILE・UNTIL without REPEAT ですが、hubasic2sl ではループを続けます。
    WHILE・REPEAT の戻り先を変換時に決めているためです。
  - `CLEAR 番地` で、HuBASIC では低すぎる (Illegal function call。`&H8000` など) か高すぎる (Out of memory。`&HFFFF`) とされるアドレスでも、
    変換したプログラムが収まれば通ります。
  - `DEFINT` などはプログラム全体に効きます (HuBASIC では、その命令を実行した時点から有効です)。型の接尾辞がなく、DEFxxx で指定した頭文字の変数を、それより前の行で使っていると、hubasic2sl は warning HB0411 を出します。
  - 整数だけの代入で、配列の添字の範囲外と右辺のエラーが両方ある場合は、右辺のエラーが先に出ます。
  - 交差した `NEXT` (`FOR Y…FOR X…NEXT Y`) は、そのまま実行を続けます (HuBASIC は FOR without NEXT)。ループが終わった後の余分な `NEXT` は NEXT without FOR です。
  - プログラムが終了したとき、HuBASIC は Ok を表示しますが、変換したプログラムは画面をそのままにして停止します。実行時エラーの後にコマンドは入力できません。
  - ループで行の先頭に戻った直後に実行時エラーが起きると、表示される行番号が 1 つ前の行のままになることがあります (表示だけの問題です)。
  - `SWAP` の型の不一致は、変換時の error HB0404 です (HuBASIC では実行時の Type mismatch)。
  - `PALET`・`PRW`・`KEY`・`SCRN$` の引数で、絶対値が 32767 を超える値は、範囲を検査する前にラップアラウンドするか、Overflow になります。
  - `TIME=` に 65535 を超える値を書くと Overflow です (HuBASIC は 86399 まで書け、86400 以上は 1 日で一周します)。負の値は、ラップアラウンドした大きな値になります
    (HuBASIC は Illegal function call)。
  - `POKE` の値の途中でエラーになった場合、その前の値は書き込まれた後です (HuBASIC での順番は確認していません)。
- 画面
  - グラフィックの `LINE`: 画面からはみ出す線は、HuBASIC と同じく画面の中の点だけを描きます (点の位置も同じです)。ただし 1 点ずつ描くので
    遅く、座標の差が非常に大きい線 (数万) では数秒かかります。座標の差が約 32000 を超える箱は、HuBASIC では何も描かれませんが、hubasic2sl では画面にかかる部分を描きます。
  - 画面の中に収まる線のうち、1 つ目の端点の方が下にある線 (`LINE(100,105)-(300,5)` など) では、計算した y 座標の端数がちょうど半分になる
    点が、HuBASIC と上下に 1 ドットずれることがあります (はみ出す線ではずれません)。
  - 画面の中に収まる `PRESET` の線 (箱でないもの) は色 0 で描きます (HuBASIC は色のビットを落とします。違いが出るのは色の付いた点の上だけです)。
    はみ出す `PRESET` の線と、箱・`BF` は、HuBASIC と同じく色のビットを落とします。
  - 細かい模様などで `PAINT` の待ち行列があふれると、Out of memory で停止します (HuBASIC も同じ模様で Out of memory になりますが、停止するまでに塗った範囲は異なります)。
  - テキストの `LINE …,BF` で画面の外の大きな座標を指定した場合、HuBASIC より速く終わります (結果は同じです)。
  - `SCRN$` で画面の最後 (右下) より先を読むと、常に空白です。
  - `WIDTH` の直後 (`CLS` をしていないとき) は、空白のマスのアトリビュートの値が異なります (見た目は同じです)。
  - HuBASIC の画面は、折り返して続いた行をつないで 1 つの行 (論理行) として管理していて、改行するとその論理行の次の行に移ります
    (40 文字ずつ折り返して埋めた画面の途中で改行すると、下まで移動してスクロールします)。変換したプログラムは行をつながないので、常に次の行に移ります。
  - `INPUT` では、HuBASIC は RETURN を押した行を画面から読み直します (窓の中や行の後ろに残っていた文字も値に含まれます)。また、入力が次の行に
    折り返すときは、上の行を押し上げて行を空けます。変換したプログラムは入力した文字だけを値にし、行を押し上げません。
  - `CSIZE 1`・`3` (縦 2 倍) の `PRINT#0` が行の端で折り返すときの、行の送り方が異なることがあります (画面の下端や窓の中で)。
  - 文字列の配列の上限は、デフォルトでは 63 です (HuBASIC はメモリが続く限り使えます。文字列 1 つは中身の長さの分だけメモリを使います)。
  - `DIM` の上限が 10 より小さい配列を、その `DIM` を実行する前に使うと、`DIM` の上限を超える添字で Subscript out of range になります
    (HuBASIC では上限 10 として使えます。なお、HuBASIC でも、使った後にその `DIM` を実行すると Duplicate definition です)。2 次元の配列でも、次元ごとに同じです
    (`DIM A(2,20)` を実行する前の `A(3,0)` は、HuBASIC では使えますが、hubasic2sl では Subscript out of range です)。
  - 配列の要素に代入するとき、代入先の添字の中の `MIRROR$` が変数を書き換えると、代入される要素が異なります。HuBASIC は代入先の添字を
    2 回計算するようで (`MIRROR$` も 2 回効いて元に戻ります)、変換したプログラムは左から 1 回だけ計算します (1 次元の配列でも同じです)。式の中で読むだけの添字では違いはありません。
- 入力と音
  - `INKEY$` のキーリピート: 1 周が 1 フレームより長いループでは、リピートの回数が少なくなります。
  - `KEY` は何もしません (ファンクションキーを押すと、`INKEY$` はそのキーの文字コードを返します)。
  - 音のない MML (末尾が数字のない `V`、音符のない `"v15:v15:v15"`) の次の `PLAY` は、HuBASIC では 60〜70ms ほど音が途切れてから鳴りますが、hubasic2sl では途切れずに鳴ります。
  - X1turbo の BASIC の動作 (行数の切り替え、ファンクションキーの表示、漢字モード、turbo の MML) は確認していません。HuBASIC (CZ-8FB01) に合わせています。
- 速度: ウェイトを「行ごと」に入れるので、HuBASIC と同じ速度になるのはあくまで目安です。文字列の処理や `PAINT` は HuBASIC よりはるかに高速です。

HuBASIC と比較して、同じになることを確認しているもの: 実行時エラーの表示 (デフォルトでは「<メッセージ> in <行番号>」と「Ok」)、`PLAY` の音程・長さ・テンポ、`BEEP`、
文字の装飾と色、右端での折り返しとスクロール、`PRINT USING` の書式、テキストの `LINE` の点の配置、グラフィックの `LINE` の点の配置
(画面の中の線と箱、`BF`、はみ出す線)、`PAINT` の塗り方、`PSET`・`PRESET` の点と色、`POINT` の値、`LINE -(x,y)` の始点。

## 変換時に出るエラー・警告 (番号の分類)

| 番号 | 内容 |
|---|---|
| error HB01xx | 文字・数値の書き方 (変換できない文字、大きすぎる数、1 行 255 文字超え、DATA が大きすぎる など) |
| error HB02xx | 構文 (文として読めない、`:` や `)` が足りない、行番号がない など) |
| error HB03xx | 未対応 (命令 HB0301、関数 HB0302、3 次元以上の配列 HB0303、1 次元と 2 次元の両方で使う配列 HB0314 など)。HB0305 は配列が大きすぎる、HB0309・HB0312 はメモリに収まらない。HB0317 は `CLEAR` のアドレスが定数でない・範囲外、HB0318 はビルドしたプログラムの末尾が `CLEAR` のアドレスを超えた。HB0315 はファイルの命令を `x1native_hufs` 以外の環境 (テープ・`--env x1native_slfs` など) で使った、HB0316 はファイル番号 (1〜15) か `MAXFILES` (0〜15) の定数が範囲外 |
| error HB04xx | 型 (整数と文字列の取り違え HB0404、同じ頭文字に異なる DEFxxx HB0410 など) |
| error HB05xx | 行番号 (ジャンプ先の行がない HB0503、同じ行番号が 2 回 HB0502、ジャンプ先の名前の `LABEL` がない HB0504) |
| error HB06xx | ループの対応 (FOR に NEXT がない、WEND に WHILE がない など) |
| warning HB0109 | `%` を付けた 32768〜65535 の数 (16 ビットの整数として扱う) |
| warning HB0110 | UTF-8 として読めないので、X1 の文字コードとして読み込んだ |
| warning HB0112 | ファイル名が 13 文字を超えるので IPL の起動名を切り詰めた、または ASCII 以外の文字があるので起動名にしない (環境ファイルの `disk.main_name`、それもなければ `SLFSMAIN` を使う) |
| warning HB0411 | DEFxxx より前の行で、その頭文字の変数を使っている |
| warning HB0412 | 倍精度の変数 (単精度と同じ浮動小数点数として扱う) |
| warning HB0501 | 行番号が昇順でない (並べ替えて続ける) |
| warning HB0505 | 同じ名前の `LABEL` が 2 つ以上ある (前の方にジャンプする) |
| warning HB0701・HB0702・HB0704 | `KBUF`・`SCREEN`・`KEY` (何もしない) |
| warning HB0705 | `WIDTH` の行数 (25 以外) と 3 つ目・4 つ目の引数 (無視する) |
| warning HB0706 | `KEYLIST`・`KLIST`・`KMODE` の 0 以外 (何もしない) |
| warning HB0707 | ファイル番号か `MAXFILES` に、整数の定数の足し引き・掛け算でない式がある (ファイルのバッファを 15 個分確保する) |

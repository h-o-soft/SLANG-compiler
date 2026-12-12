# SLFS (SLANG File System)

ゲーム用の小さなファイルシステムです。`x1native_slfs` 環境で、D88 のディスクイメージからゲームのデータ (以下、アセット) を読み込みます。ブートセクタは Hu-BASIC の IPL と互換の形式で、その後ろは独自のファイルシステムです。X1 の IPL ROM から、そのまま起動できます。

## クイックスタート

```sh
# 1. ホスト側で、SLANG のプログラムをビルドし、アセットと一緒に D88 に格納する
slangbuild --emit disk -E x1native_slfs examples/X1NATIVE_SLFS/SLFSDEMO.SL -o SLFSDEMO \
  --slfs-add examples/X1NATIVE_SLFS/assets/
# → SLFSDEMO.d88 (2D 320KB。IPL・本体・アセットを含む) ができる
#   アセットの ID を定義した SLFSDEMO.assets.inc は、slangbuild がコンパイルの前に作成し、
#   サンプルの #INCLUDE で取り込まれる。通常はビルドの後に削除される。
#   残したい場合は --keep-asm を付ける

# 2. エミュレータで起動する (IPL が D88 を読み込んで自動的に起動する)
xmil -fd SLFSDEMO.d88
```

SLANG のプログラムでは、生成されたヘッダを `#INCLUDE` し、シンボル名でアセットを指定します。

```sl
#INCLUDE SLFSDEMO.assets.inc   // slfs-pack が出力する CONST FILE_<NAME>

VAR SIZE;
MAIN()
BEGIN
    SIZE = FS_READ_BY_ID(FILE_GREETING_TXT, $4000);
    IF SIZE != 0 THEN PRINT("OK SIZE=", SIZE, /);
END;
```

サンプルは `examples/X1NATIVE_SLFS/SLFSDEMO.SL` です。詳細は以下の各節を参照してください。

## SLANG の関数

### `FS_READ_BY_ID` (アセットの読み込み)

```sl
SIZE = FS_READ_BY_ID(id, buffer);   // id: 0〜255、buffer: 読み込み先のアドレス
IF SIZE == 0 THEN ... END            // 0 なら失敗
```

- 引数: HL = id (L だけを使い、H は無視します)、DE = 読み込み先のアドレス
- 戻り値: アセットのバイト数 (1〜65535) を HL に返します。失敗した場合は 0 です。
- 読み込み先には、セクタ単位に切り上げたサイズ (`ceil(バイト数 / 256) * 256` バイト) の領域が必要です。
- ID は、slfs-pack が正規化したファイル名で並べ替えた順番で決まります。
  - ID を数値で直接書かずに、生成されたヘッダ (`#INCLUDE <stem>.assets.inc`) の `CONST FILE_<NAME>` を使うことをおすすめします。

### `FS_SAVE_R` / `FS_SAVE_W` (セーブ領域の読み書き)

```sl
SIZE = FS_SAVE_W(offset_sec, count_sec, buffer);  // セーブ領域に書き込む
SIZE = FS_SAVE_R(offset_sec, count_sec, buffer);  // セーブ領域から読み込む
IF SIZE == 0 THEN ... END                          // 0 なら失敗
```

- 引数は 3 つです。
  - HL = offset_sec: セーブ領域の先頭からの位置 (セクタ単位。L だけを使います)
  - DE = count_sec: セクタ数 (1〜255。E だけを使います)
  - BC = buffer: 読み書きする領域のアドレス
- 戻り値: 読み書きしたバイト数 (count_sec × 256) を HL に返します。失敗した場合は 0 です。
- buffer には count_sec × 256 バイトの領域が必要です。SLANG の `ARRAY BYTE BUF[N]` は N+1 要素なので、`ARRAY BYTE BUF[count_sec * 256 - 1]` で確保します。
- `offset_sec + count_sec` が `save_sector_count` を超える場合は、失敗します。アセットやブートセクタ、ディレクトリの領域に誤って書き込まないようにするためです。
- セーブ領域の使い方 (どこに何を保存するか) はアプリケーション側で管理します。slfs-pack は、セーブスロットの区切りや保存データの形式を解釈しません。

#### セーブスロットの例

```sl
ARRAY BYTE SLOT1[255];   // 256 バイト = 1 セクタ
ARRAY BYTE SLOT2[511];   // 512 バイト = 2 セクタ

// スロット 1: セーブ領域の位置 0 から 1 セクタ
FS_SAVE_W(0, 1, SLOT1);
FS_SAVE_R(0, 1, SLOT1);

// スロット 2: セーブ領域の位置 1 から 2 セクタ
FS_SAVE_W(1, 2, SLOT2);
FS_SAVE_R(1, 2, SLOT2);
```

サンプルは `examples/X1NATIVE_SLFS/SLFSDEMO_SAVE.SL` です (1 セクタを書き込んで読み戻し、合計値を比較します)。

## アセットの ID と生成されるヘッダ

アセットの ID を数値で直接書かずに、コンパイル時の `CONST` で扱うための仕組みです。slfs-pack が、アセットの ID を `CONST FILE_GREETING_TXT = 0, FILE_NUMBERS_BIN = 1;` の形式で `.inc` ファイルに出力し、SLANG のプログラムで `#INCLUDE` して使います。

### 例

```sl
#INCLUDE SLFSDEMO.assets.inc   // slfs-pack が生成したヘッダ

VAR SIZE;
MAIN()
BEGIN
    SIZE = FS_READ_BY_ID(FILE_GREETING_TXT, $4000);   // ID を数値で書く必要はない
    ...
END;
```

### シンボル名の決まり

- `FILE_` に、指定したファイル名をもとにした名前を続けます。ディスク上のファイル名は最大 11 バイトに切り詰められますが、シンボル名は切り詰める前の名前全体から作ります。
- `ToUpperInvariant()` で大文字に変換します。ロケールには依存しません。
- 英字と数字以外の文字 (`.`・`-`・空白・`@` など) は `_` に置き換えます。
- 例:
  - `GREETING.TXT` → `FILE_GREETING_TXT`
  - `LV1.MAP` → `FILE_LV1_MAP`
  - `MY ASSET-1.BIN` → `FILE_MY_ASSET_1_BIN`
- 複数のファイルが同じシンボル名になる場合 (例: `FILE-A.BIN` と `FILE_A.BIN` は、どちらも `FILE_FILE_A_BIN`) は、slfs-pack がエラーにします。ファイル名を変えてください。

### ヘッダのファイル名と置き場所

- ヘッダのファイル名は、入力した SL ファイルの名前から決まります (例: `SLFSDEMO.SL` → `SLFSDEMO.assets.inc`)。`-o` で指定した名前とは関係ありません。
- ヘッダは出力先のディレクトリ (`-o` のディレクトリ) に作成されます。slangc には `-I <出力先のディレクトリ>` が自動的に追加されるので、`#INCLUDE` で見つかります。
- `--keep-asm` を指定しない場合、ビルドが成功した後に削除されます。

### slfs-pack を単体で使う場合の `--header`

```sh
slfs-pack pack -o game.d88 --main main.bin \
  --add path/to/assets/ \
  --header game.assets.inc
```

### ID を数値で書く例 (非推奨)

```sl
VAR SIZE;
MAIN()
BEGIN
    SIZE = FS_READ_BY_ID(0, $4000);
    IF SIZE == 0 THEN PRINT("FAIL",/);
    IF SIZE != 0 THEN PRINT("OK SIZE=", SIZE, /);
END;
```

## slfs-pack

### slangbuild から使う

`runtime/env/x1native_slfs.env` は、`x1native.env` にディスクの設定を加えた環境ファイルです。主な部分は次のとおりです。

```yaml
defines:
  X1NATIVE: 1
  SLFS: 1
output: bin
disk:
  format: d88
  tool: slfs-pack
  main_name: "SLFSMAIN"
  main_load: "$1000"
  main_exec: "$1000"
  volume: "SLFS DEMO"
libraries:
  - ... (x1native.env と同じ。ただし libx1native_tape.yml の代わりに libx1native_slfs.yml を使う)
```

**注意:** 環境ファイルにはほかの環境ファイルを取り込む機能がないため、`x1native_slfs.env` の `libraries` は `x1native.env` と手で合わせています。`x1native.env` を変更したら、`x1native_slfs.env` も合わせて変更してください。

ビルドの例:

```sh
slangbuild --emit disk -E x1native_slfs examples/X1NATIVE_SLFS/SLFSDEMO.SL -o SLFSDEMO \
  --slfs-add GREETING:examples/X1NATIVE_SLFS/assets/GREETING.TXT \
  --slfs-add NUMBERS:examples/X1NATIVE_SLFS/assets/NUMBERS.BIN
# ディレクトリを指定してまとめて追加することもできる
# (サブディレクトリは見ない。各ファイルの名前は、ファイル名を 11 文字に切り詰めたもの)
slangbuild --emit disk -E x1native_slfs examples/X1NATIVE_SLFS/SLFSDEMO.SL -o SLFSDEMO \
  --slfs-add examples/X1NATIVE_SLFS/assets/
```

### IPL の起動名 (`main_name`)

環境ファイルの `disk.main_name` は、ブートセクタの FileName (+01 の 13 バイト。下の「ブートセクタ」を参照) に入る名前で、IPL が起動するプログラムの名前になります。
slangbuild では、次の順に決まります (上ほど優先されます)。

1. `--disk-main-name <name>`。`--emit disk` で、`disk.tool` が `slfs-pack` か `hufs-pack` の環境ファイルを使うときだけ指定できます。それ以外のツールの環境で指定するとエラーになります。
2. 入力した SL ファイルの先頭のコメント (1 行目から続く `//` の行) にある `// disk-main-name: <name>`。複数ある場合は最初の行を使い、前後の空白は除きます。
   hubasic2sl は、BASIC のファイル名をここに書き出します ([HUBASIC.md](HUBASIC.md) を参照)。
3. 環境ファイルの `disk.main_name`
4. どれも指定がなければ `SLFSMAIN`

```sh
slangbuild --emit disk -E x1native_slfs GAME.SL -o GAME --disk-main-name "MY GAME"
```

名前は ASCII の表示可能な文字 (0x20〜0x7E) で 1〜13 文字です。空の場合、14 文字以上の場合、ASCII 以外の文字を含む場合は、slangbuild はエラーで停止します (`--tape-name` と同じく、黙って切り詰めることはしません)。
大文字と小文字は、書いたとおりに格納されます。2 のコメントは slfs-pack か hufs-pack でディスクを作成するときだけ読み、`--emit bin` / `--emit tape` や、それ以外のツールでディスクを作成するときには使いません。

slfs-pack を単体で使う場合は、`slfs-pack pack --main-name <name>` で同じ欄を指定します (デフォルトは `SLFSMAIN`)。ただし、slfs-pack は名前を検査せず、14 文字以上は切り詰め、ASCII 以外の文字は `?` に置き換えます。

環境ファイルのほかの値 (`volume` など) もまとめて変えたい場合は、環境ファイルをコピーして使えます。コピーした環境ファイルは `<dir>/env/<別の名前>.env` に置き、`-L <dir> -E <別の名前>` で指定します。カレントディレクトリの `runtime/env/` が `-L` より先に探されるため、名前は元の `x1native_slfs` とは別にしてください。

```sh
mkdir -p mygame/env && sed 's/"SLFSMAIN"/"MYGAME"/' runtime/env/x1native_slfs.env > mygame/env/mygame.env
slangbuild --emit disk -L mygame -E mygame GAME.SL -o GAME
```

コピーした環境ファイルも、元の `x1native_slfs.env` の `libraries` が変わったら、合わせて変更する必要があります (上の「注意」と同じです)。

### slfs-pack を単体で使う

```sh
slfs-pack pack    -o <out.d88> --main <main.bin> [--add <spec>] [options]
slfs-pack list    <d88>                                          # アセットの一覧
slfs-pack info    <d88>                                          # ブートセクタとスーパーブロックの詳細
slfs-pack extract <d88> <name|id> -o <out>                       # アセットを 1 つ取り出す
slfs-pack extract-main <d88> -o <out.bin>                        # 本体を取り出す
slfs-pack extract-save <d88> [--offset N] [--count N] -o <out>   # セーブ領域をそのまま取り出す
```

#### pack (ディスクイメージの作成)

```sh
slfs-pack pack -o output.d88 --main main.bin \
  --add NAME:path/to/file \
  --add path/to/dir/ \
  --main-load 0x1000 --main-exec 0x1000 \
  --main-name "MYGAME" \
  --volume "MYGAME"
```

#### list / info (内容の確認)

```sh
slfs-pack list game.d88
#   ID  filename     type  start_sec  byte_size
#    0  GREETING.TX  $00            9         17
#    1  NUMBERS.BIN  $00           10        256

slfs-pack info game.d88
# === boot header (sector 0) === / === SLFS superblock (sector 1) ===
```

#### extract (デバッグ・修復・セーブデータのバックアップ)

```sh
slfs-pack extract game.d88 0           -o asset0.bin           # ID で指定
slfs-pack extract game.d88 NUMBERS.BIN -o numbers.bin          # 名前で指定
slfs-pack extract-main game.d88 -o main.bin                    # 本体を取り出す
slfs-pack extract-save game.d88 -o save_full.bin               # セーブ領域の全体
slfs-pack extract-save game.d88 --offset 0 --count 2 -o slot1.bin  # 特定のスロット
```

`extract-save` は、セーブ領域をそのまま取り出します。スロットの区切りはアプリケーション側で解釈してください。`--offset`・`--count` は、`FS_SAVE_R` / `FS_SAVE_W` の offset_sec・count_sec と同じ単位です。

## 制限

- ディスクは 2D (2 面 × 40 トラック × 16 セクタ × 256 バイト = 320KB) だけです。2HD には対応していません。
- ID は 8 ビットなので、アセットは最大 256 ファイルです。
- バイト数のフィールドは 16 ビットなので、1 ファイルの大きさは最大 65535 バイトです。0 バイトのファイルと、上限を超えるファイルは slfs-pack がエラーにします。
- セーブ領域は `FS_SAVE_R` / `FS_SAVE_W` で読み書きできます。使い方はアプリケーション側で管理します。
- 名前でファイルを探す関数 (`FS_OPEN`) はありません。ID を数値で書きたくない場合は、生成されたヘッダ (`#INCLUDE <stem>.assets.inc`) を使うと、アセットの名前をコンパイル時に ID に変換できます。
- 読み込み先には、セクタ単位に切り上げたサイズの領域が必要です。最後のセクタの余りの部分も書き込まれるため、呼び出す側で領域を確保してください。

## ディスクの形式

### 全体の構成 (2D 320KB)

```
予約領域 (論理セクタ 0 〜 data_area_start_sector - 1):
  セクタ 0: ブートセクタ (Hu-BASIC の IPL ヘッダ 32 バイト。残りは 0。X1 の IPL ROM が読み込む)
  セクタ 1: SLFS のスーパーブロック ("SLFS" のマジックと各フィールド)
  セクタ 2〜: ディレクトリ (16 バイトのエントリが 1 セクタに 16 個)
  セクタ M〜: プログラムの本体 (slfs-pack が data_area_start_sector の手前に配置する)

データ領域 (data_area_start_sector から save_area_start_sector - 1 まで): アセットを、ファイル名の順に連続して配置する (読み込み専用)

セーブ領域 (save_area_start_sector から save_sector_count セクタ分): FS_SAVE_R / FS_SAVE_W で読み書きする空き領域。使い方はアプリケーション側で管理する
```

### ブートセクタ (セクタ 0、Hu-BASIC の IPL ヘッダ)

X1 の IPL ROM (X1_compatible_rom など) は、起動時にセクタ 0 を `$FE00` に読み込み、ヘッダを解釈して、プログラムの本体を `LoadAddress` に連続して読み込みます。その後、IPL ROM を切り離して `ExecuteAddress` にジャンプします。そのため、ブートローダの Z80 のコードは必要ありません。

| オフセット | サイズ | 名前 | 説明 |
|---|---|---|---|
| +00 | 1 | BootFlag | $01 = 起動可能 |
| +01 | 13 | FileName | ASCII。空白で埋める |
| +0E | 3 | Extension | "Sys" を推奨 |
| +11 | 1 | Password | $20 = なし |
| +12 | 2 | DataSize | プログラムの本体のバイト数 (リトルエンディアン) |
| +14 | 2 | LoadAddress | リトルエンディアン。デフォルトは $1000 |
| +16 | 2 | ExecuteAddress | リトルエンディアン。デフォルトは $1000 |
| +18 | 5 | Date | 0 でよい |
| +1D | 3 | DiskOffset | 論理セクタ 0 の先頭を基準にした、プログラムの本体の開始位置 (開始の論理セクタ番号 × 256 バイト、リトルエンディアン)。D88 ファイルの中でのオフセットではない |

### スーパーブロック (セクタ 1、256 バイト)

| オフセット | サイズ | 名前 | 説明 |
|---|---|---|---|
| +00 | 4 | Magic | "SLFS" |
| +04 | 1 | Version | 1 |
| +05 | 1 | Sides | 2 (2D のみ) |
| +06 | 1 | Tracks | 40 |
| +07 | 1 | SectorsPerTrack | 16 |
| +08 | 2 | DirStartSector | 論理セクタ番号 (リトルエンディアン) |
| +0A | 2 | DirEntryCount | リトルエンディアン |
| +0C | 2 | DataAreaStartSector | リトルエンディアン |
| +0E | 2 | SaveAreaStartSector | リトルエンディアン |
| +10 | 2 | SaveSectorCount | リトルエンディアン |
| +12 | 16 | VolumeName | ASCII。空白で埋める |
| +22 | 0xDE | Reserved | 0 で埋める |

### ディレクトリエントリ (16 バイト、1 セクタに 16 個)

| オフセット | サイズ | 名前 | 説明 |
|---|---|---|---|
| +00 | 11 | FileName | ASCII。空白で埋める (8.3 形式でも自由な形式でもよい。11 文字を超える部分は切り詰める) |
| +0B | 1 | Type | 0 = raw データ。1 以上は予約 |
| +0C | 2 | StartSector | 論理セクタ番号 (リトルエンディアン) |
| +0E | 2 | ByteSize | リトルエンディアン。範囲は 1〜65535 (0 と 64KB 以上は slfs-pack がエラーにする) |

- エントリは、ファイル名 (11 バイトに正規化したもの) の昇順に並んでいます。slfs-pack がこの順に並べます。
- ID は、並べ替えたディレクトリエントリの番号です。SLANG の `FS_READ_BY_ID(id, buf)` の id は 8 ビットなので、範囲は 0〜255 です。

## 内部の情報

### 設計の方針

- 読み込み専用のアセットと小さなセーブ領域、最大 256 ファイルという単純な構成にしています。libmag や libm8a と互換にすると、ランタイムが大きくなるためです。
- 起動に必要なのは Hu-BASIC の IPL と互換のブートセクタだけで、その後ろは独自のファイルシステムです。
- プログラムのローダにはしません。ロードアドレスや実行アドレスなどのプログラムの属性はディレクトリエントリに持たず、アセットのファイルシステムとしてだけ使います。

### 実装

- `runtime/libx1native_slfs.asm` (FDC の制御、`FS_READ_BY_ID`、X1FDC_WORK)
- `runtime/env/x1native_slfs.env`
- `src/SLANGCompiler.SlfsPack/` (slfs-pack のライブラリと単体のコマンド。C#、net10.0)
- `src/SLANGCompiler.Build/DiskImageBuilder.cs` (slfs-pack を使う場合の処理。ライブラリを直接呼び出す)
- `examples/X1NATIVE_SLFS/` (SLFSDEMO.SL と assets/)

### 今後の拡張 (現在は未対応)

- 名前でファイルを探す `FS_OPEN` と、低レベルの読み込み関数 `FS_READ`
- 圧縮したアセットの展開、物理的なトラック・セクタを指定する関数、2HD
- 環境ファイルにほかの環境ファイルを取り込む機能 (`x1native_slfs.env` と `x1native.env` を手で合わせなくてよくする)

### 出典・仕様

- Issue #212: 仕様の決定
- X1 互換 IPL ROM: https://github.com/meister68k/X1_compatible_rom (CC0)。FDC のルーチンとブートセクタの仕様のもとにしています。
- MB8877A のデータシート: FDC のコマンドとステータスのビットの配置

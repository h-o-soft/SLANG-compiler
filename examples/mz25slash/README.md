# slash用サンプル

slash上で動く外部コマンドと、4000H開始のアプリケーションの例です。
SLANGクロスコンパイラとAILZ80ASMをインストールし、このフォルダでビルドしてください。

## 最小の外部コマンド：hello.sl

```sh
slangbuild -E mz25slash6 hello.sl -o hello
```

`hello.obj`をMZのOBJ属性でコピーし、`./hello`で実行します。
`slash/APP.LIB`が引数と標準出力を準備し、`MAIN()`を呼びます。
`MAIN()`から0を返すと正常終了し、標準出力を閉じてslashへ戻ります。
`MAIN()`で`STD_START`を再度呼ぶ必要はありません。`PRINT`はリダイレクトにも対応します。

### ABIを明示してビルドする

| プロファイル | 開始アドレス | 実行ファイルの上限（末尾16バイトを含む） |
| --- | --- | --- |
| `mz25slash6` | 6000H | 8192バイト |
| `mz25slash7` | 6000H | 16384バイト |

ABI7でビルドする場合は、明示的に`-E mz25slash7`を指定します。
上限を超えた場合はエラーになり、自動でABIを切り替えることはありません。
WORKはE000Hから始まり、4096バイト以内です。末尾の識別情報で992バイトのスタックを予約します。
この2つのプロファイルではORG・WORKの変更やオーバーレイは扱いません。
実行側のslashも、選択したABIに対応している必要があります。

## 引数表示：ARGDEMO.SL

```sh
slangbuild -E mz25slash6 ARGDEMO.SL -o argdemo
```

slashで次のように実行します。

```text
./argdemo one "two words"
./argdemo one > args.log
```

`ARGC`と各`ARGV`を表示します。プログラム名も`ARGV[0]`として個数に含まれます。
文字列ポインタをそのまま`PRINT`するとアドレスの数値表示になるため、
終端0の文字列表示には`MSX$()`を使います。独自の1文字出力ルーチンや環境変数用LIBは不要です。

## 図形描画のIOCS呼出し：IOCSDEMO.SL

```sh
slangbuild -E mz25slash6 IOCSDEMO.SL -o iocsdemo
```

`./iocsdemo`で640×200・16色の画面を初期化し、BOXを1回呼んで長方形を描きます。
既存のグラフィック画像は消去します。キー待ちはせず、描画した画像を残してslashへ戻ります。

ソースの日本語コメントでは、RST18H直後のサービス番号、BOXに渡す低位作業域の表、
グラフィックIOCSがメモリ窓を切り替える間に必要な低位スタックを説明しています。
純正グラフィックIOCSを使う例であり、ROMなしで動く描画実装ではありません。

## 4000H開始のアプリケーション：native.sl

```sh
slangbuild -E mz25slash native.sl -o native
```

`slash/NATIVE_APP.LIB`を使い、4000H開始・slashAPP形式のプログラムを生成します。
引数にはA4パケットを使います（6000H外部コマンドはA2/A3）。
表示はIOCS経由で、シェルの標準出力リダイレクトには対応しません。
親のスタックとIX/IYを保存し、FF00Hを上端とする1024バイトの専用スタックを使って、
`MAIN()`の戻り値をslashへ返します。

WORKの既定値はE000Hです。必要に応じて明示変更でき、コード・WORK・スタックの重なりは
ビルド時に検査します。オーバーレイは自動管理しません。

## ビルドと転送について

ABIの末尾識別情報はコンパイラがASMへ出力し、アセンブラが直接実行ファイルを生成します。
アプリのビルドにPython・Rubyによる前処理や、完成バイナリへの末尾追加は不要です。

配布ZIPの展開先を`SLANG_HOME`に設定し、その`bin`へPATHを通します。

```sh
export SLANG_HOME="/path/to/SLANG"
export PATH="$SLANG_HOME/bin:$PATH"
```

必要に応じて通常の`-I`・`-L`指定も使えます。

OBJを転送するときは、元の正確なファイル長とMZのOBJ属性を保ってください。
これらはアプリ向けプロファイルです。slash本体・カーネル・常駐ドライバの構築や、
BASICディスクを基にした起動ディスクの生成は別の手順です。

## PCG：PCGDEMO.SL

`slangbuild -E mz25slash6 PCGDEMO.SL -o pcgdemo`でビルドします。
80桁25行・8x8へ文字画面を初期化し、独自PCGを1文字表示します。
文字コード40Hを更新し、表示後は通常文字属性へ戻します。画面とPCGパターンは残ります。

描画・PCGの共通処理は`include/mz25iocs/`です。`include/slash/`側は
slashの起動・IOCS例外保護へ接続する薄い入口で、処理本体を重複させていません。

## 音源ドライバ：SOUNDEMO.SL

```sh
slangbuild -E mz25slash6 SOUNDEMO.SL -o soundemo
```

slashで先に`drvsnd`を実行して音源ドライバを登録し、`./soundemo`を起動します。
未登録の場合は説明を表示します。再生中のBGMがあれば停止せず、実行を断ります。
待機中のドライバに読み込まれていた曲データは、このジングルへ置き換えます。
演奏完了を待って戻り、Escで途中停止できます。ドライバ自体は登録したまま残します。

`JINGLE.ZMS`は短いオリジナルのMMLソース、`JINGLE.MSQ`は変換済みデータです。
SOUNDEMOには同じデータを埋め込んでいるため、実行時のファイル読込みや、
利用者側でのMMLコンパイラの導入は不要です。MMLを書き換えた場合の再変換は
別のMMLプロジェクトで行います。これらのサンプルと独自ジングルには本リポジトリの
ライセンスを適用し、市販曲やROM由来の曲データは含めていません。

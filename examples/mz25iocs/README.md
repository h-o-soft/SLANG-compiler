# MZ-2500 IOCS版テスト

`mz25iocs`プロファイルでBASIC起動環境のIOCSを使うテストを集約しています。
slashやそのカーネルは不要です。純正IOCSと、BASIC側で準備する実行環境は必要です。

| ソース | 内容 |
| --- | --- |
| MZ25IOCS.SL | 以前からある入力・表示テスト。ソース内容は変更せず移動 |
| IOCSDEMO.SL | 共通GRAPHIC.LIBで画面初期化・消去・BOX描画 |
| PCGDEMO.SL | 共通PCG.LIBで8x8パターンを定義して表示 |

```sh
slangbuild -E mz25iocs MZ25IOCS.SL -o iocstest
slangbuild -E mz25iocs IOCSDEMO.SL -o iocsdemo
slangbuild -E mz25iocs PCGDEMO.SL -o pcgdemo
```

通常のビルド出力は`.bin`です。既定のロード・実行アドレスは8000Hです。
MZのディスクへ取り込む場合はOBJ属性とロード・実行アドレス8000Hを指定し、正確なファイル長を保持して、
BASIC環境の実行手順に従って起動してください。起動ディスクにする場合の`--emit disk`は
元からあるプロファイル設定を使います。

描画・PCG・文字画面の処理は`include/mz25iocs/`をslash版と共用します。
この環境では`mz25iocs/CALL.LIB`、slash版では`slash/IOCS_CALL.LIB`を選びます。
前者はIOCSの通常エラー出口へ委ね、後者はslashの例外保護でエラー番号を戻します。
再入や割込みからの呼出しは対象外です。CC0Hの引数表と1000HのPCG転送域を使います。

IOCSDEMOは既存のグラフィック画像を、PCGDEMOは既存の文字画面を消去します。
PCGDEMOは文字モードを80桁25行・8x8へ設定し、文字コード40HのPCGを更新します。

## 実行用BASICコード付きディスク

`slangbuild -E mz25iocs IOCSDEMO.SL -o IOCSDEMO --emit disk`で、プログラム`PROG`と
実行用BASICを収録したD88を生成できます。起動用のBASIC本体は含みません。
カレントデバイスに`PROG`がある前提で、実行用BASICは次のように起動します。

```text
LOAD "J8000.bas"
RUN
```

ローダーは画面を消去し、`CLEAR &H8000`、`BLOAD "PROG",&H8000`、`CALL &H8000`を行います。

BASIC V2.0Bの私有SDL環境で、修正版のBOX表示、BASICへの復帰、PCG表示の残存を確認済みです。
BASIC用CALL.LIBは親スタックをそのまま使います。以前の固定1FF0Hへの切替は、
BASICの戻り先を上書きしたため除去しました。

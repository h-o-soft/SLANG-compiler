# MZ-2500 IOCS共通ラッパー

描画・文字画面・PCGの処理本体です。MAGIC用`GRAPH.LIB`とは別物です。
既存のローカルIOCSラッパーを基に、引数表をIOCSの低位作業域へ移す処理を共通化しています。

## 環境の選択

- slash外部コマンド：`slash/APP.LIB`と`slash/GRAPHIC.LIB`または`slash/PCG.LIB`。
- BASIC起動のIOCS版：`mz25iocs/CALL.LIB`と`mz25iocs/GRAPHIC.LIB`または`mz25iocs/PCG.LIB`。

前者は`IOCS_TRY`でエラーを捕捉し、非0のIOCSエラー番号を返します。
後者は正常復帰時に0を返し、IOCSエラーは元のBASIC側エラー出口へ渡します。
BASICアダプターはslashのカーネルや固定部を使いません。
ライブラリをincludeするだけでは、BASICやslashの起動処理は追加しません。

## 公開関数

| LIB | 関数 | 内容 |
| --- | --- | --- |
| IOCS.LIB | IOCS_LOCATE(X,Y) | 0始まりの文字座標へ移動 |
| IOCS.LIB | IOCS_TCLR() | 文字画面の消去 |
| IOCS.LIB | IOCS_SETTCOLOR(COLOR,ATR) | 以後の文字色・属性 |
| IOCS.LIB | IOCS_CRT1C(CH) | IOCSへ直接1文字表示。標準出力を通さない |
| IOCS.LIB | IOCS_TEXT80() | 通常スクロール・80桁25行・8x8へ初期化 |
| GRAPHIC.LIB | IOCS_GINIT(W,H,C) | 320/640×200/400、16色の初期化 |
| GRAPHIC.LIB | IOCS_CLS(C) | 現在の描画ページを指定色で消去 |
| GRAPHIC.LIB | IOCS_BOX(X1,Y1,X2,Y2,C,M) | BOX。M=0/1枠線、2/3塗りつぶし（奇数はパターン） |
| GRAPHIC.LIB | IOCS_LINE(X1,Y1,X2,Y2,C) | 実線 |
| GRAPHIC.LIB | IOCS_PSET(X,Y,C) | 点 |
| GRAPHIC.LIB | IOCS_SCREEN_RAW(FN,VALUE) | IOCSのページ・プレーン制御へ値を渡す |
| PCG.LIB | IOCS_SPCG8(CH,SEL,DATA) | 文字コード0..255。SEL=1/2/3は青/赤/緑、DATAは8バイト |

この追加分はIOCS全サービスの網羅を目的としません。実数FNCや従来の全ラッパーを
無条件に収録したものでもありません。SLI_とIOCS_ENV_CALLは内部用です。

## 制約

前景の直列呼出し専用です。割込み・再入には対応しません。
CC0H～CDFHを引数表、1000H～1007HをPCG転送域に使います。
slash版は1FF0H以下の専用一時スタックを使い、BASIC版は親の低位スタックをそのまま使います。
これらを同時に使う別の処理と併用しないでください。
slash版の呼出し保護コードは6000H～7FFFHへ置く前提です。
画面・パレット・PCGの変更内容は自動保存・復元しません。
グラフィックIOCSとBASIC/IOCS実行環境は別途必要で、ROMデータは同梱しません。

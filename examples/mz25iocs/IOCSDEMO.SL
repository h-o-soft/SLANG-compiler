// MZ-2500 IOCS版用：IOCSラッパーで画面を初期化し、BOXを1回呼ぶ最小の描画例。
#include "mz25iocs/CALL.LIB"
#include "mz25iocs/GRAPHIC.LIB"

MAIN()
{
    // 以前のグラフィック画像は消える。終了後は長方形を残す。
    IF (IOCS_GINIT(640,200,16)!=0) { RETURN 1; }
    IF (IOCS_CLS(0)!=0) { RETURN 1; }
    // 左上(80,40)・右下(560,160)、色7、枠線のみ(M=0)。
    RETURN IOCS_BOX(80,40,560,160,7,0);
}

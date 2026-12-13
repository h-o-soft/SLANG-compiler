// MZ-2500 IOCS版用：8x8のオリジナルPCGを定義し、IOCSで1文字表示する。
#include "mz25iocs/CALL.LIB"
#include "mz25iocs/PCG.LIB"

VAR BYTE FACE[7]={$3C,$42,$A5,$81,$A5,$99,$42,$3C};
VAR WORD RESULT;

MAIN()
{
    // PCGの高さに合わせて80桁25行・8x8へ変更する。元の文字画面は消去する。
    IF (IOCS_TEXT80()!=0) { RETURN 1; }
    IF (IOCS_TCLR()!=0) { RETURN 1; }
    // 文字コード40Hを青・赤・緑の3面へ同じパターンで定義する。
    IF (IOCS_SPCG8($40,1,FACE)!=0) { RETURN 1; }
    IF (IOCS_SPCG8($40,2,FACE)!=0) { RETURN 1; }
    IF (IOCS_SPCG8($40,3,FACE)!=0) { RETURN 1; }
    PRINT("PCG sample: ");
    IOCS_SETTCOLOR(7,$10);
    RESULT=IOCS_CRT1C($40);
    // 呼出し元へ戻る前に通常文字属性へ戻す。定義したPCGパターンは残す。
    IOCS_SETTCOLOR(7,0);
    PRINT(/);
    RETURN RESULT;
}

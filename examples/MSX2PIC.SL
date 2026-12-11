// SCREEN 5 の絵のファイル (BASIC の BSAVE "PIC.SC5",&H0,&H69FF,S の形) を VDP_BLOAD で読んで表示する例 (msx2・msxlsx)
//   slangbuild examples/MSX2PIC.SL -E msx2
// VDP_BLOAD は、ファイルを開いて、BSAVE の頭に書かれた番地へ、指定したページに読み、閉じる。
// 絵の全体をプログラムに入れずに済む。キーを押すと終わる

VAR R;

MAIN()
{
    MSX_SCREEN(5);
    R = VDP_BLOAD(0, "PIC.SC5", 0);    // ファイルの番号 0 で開いて、ページ 0 へ
    IF R <> 0 THEN {
        MSX_SCREEN(0);
        PRINT("PIC.SC5 ERROR ", R, /);   // 1 = 開けない、2 = BSAVE の形でない、3 = 途中で読めない
        RETURN;
    }
    WHILE INKEY(0) == 0 DO { }
}

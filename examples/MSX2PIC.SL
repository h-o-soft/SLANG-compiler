// SCREEN 5 の絵のファイル (BASIC の BSAVE "PIC.SC5",&H0,&H69FF,S の形) を読んで表示する例 (msx2・msxlsx)
//   slangbuild examples/MSX2PIC.SL -E msx2
// ファイルの頭の 7 バイト (BSAVE の印・番地) を飛ばし、32 行 (4096 バイト) ずつ読んで VDP_PUT で送る。
// 絵の全体 (27136 バイト) をプログラムに入れずに済む。キーを押すと終わる

ARRAY BYTE BUF[4095];
VAR Y, N;

MAIN()
{
    IF FOPEN(0, "PIC.SC5", 1) <> 0 THEN {
        PRINT("PIC.SC5 NOT FOUND", /);
        RETURN;
    }
    N = FREAD(0, BUF, 7);          // BSAVE の頭
    IF N <> 7 THEN {
        FCLOSE(0);
        PRINT("PIC.SC5 IS NOT A PICTURE", /);
        RETURN;
    }
    MSX_SCREEN(5);
    VDP_CLS(0, 0);
    Y = 0;
    WHILE Y < 212 DO {
        N = FREAD(0, BUF, 4096);   // 32 行 (1 行 = 128 バイト)。読めなかったときは $FFFF
        IF N == $FFFF THEN N = 0;
        IF N < 128 THEN {
            Y = 212;               // ファイルが終わった・読めなかった
        } ELSE {
            VDP_PUT(0, Y, 256, N / 128, BUF);
            Y = Y + 32;
        }
    }
    FCLOSE(0);
    WHILE INKEY(0) == 0 DO { }
}

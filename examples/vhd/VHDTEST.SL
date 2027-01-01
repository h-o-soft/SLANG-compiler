// VHDPC.LIB と X1TV.LIB のサンプル
//
// ビデオディスクの映像の上に、ページ番号と状態を重ねて表示する。
//   1〜5: 決めたページへサーチ    S: 重ね方を切り替える    Q: 終わる
//
// build: slangbuild -E x1native_slfs -I include examples/vhd/VHDTEST.SL -o VHDTEST --emit disk --disk-main-name VHDTEST

#INCLUDE VHDPC.LIB
#INCLUDE X1TV.LIB

ARRAY WORD TARGET[] = { %0, %1000, %5000, %20000, %53999 };   // % を付けないと 1 バイトになる
VAR K, E, DARK;

VSYNC_PROC()
{
}

MAIN()
{
  TV_WIDTH(40);
  E = VHD_INIT();
  IF E == 1 { PRINT("VO-20PS NOT FOUND", /); RETURN; }
  IF E == 2 { PRINT("PROGRAM TOO LARGE", /); RETURN; }

  DARK = 0;
  TV_MODE(TV_SUPER);
  VHD_SEND("H01\N");             // コンピューターからの操作を有効にする
  LOCATE(0, 0);  PRINT("1-5:SEARCH  S:DARK  Q:QUIT");
  GO(1);

  LOOP {
    VSYNC(1);
    E = VHD_POLL();
    IF E == VHD_PAGE  { LOCATE(0, 23); PRINT("PAGE ", DECI$(VHD_NOW())); }
    IF E == VHD_READY THEN MESSAGE("PLAY     ");
    IF E == VHD_FAIL  THEN MESSAGE("FAILED   ");
    IF E == VHD_LOST  THEN MESSAGE("NO ANSWER");

    K = INKEY(0);
    IF K >= '1' && K <= '5' THEN GO(K - '1');
    IF K == 'S' || K == 's' {
      DARK = 1 - DARK;
      IF DARK THEN TV_MODE(TV_SUPERDARK); ELSE TV_MODE(TV_SUPER);
      WHILE INKEY(0) K = 0;      // 離すまで待つ
    }
    IF K == 'Q' || K == 'q' THEN EXIT;
  }

  VHD_SEND("S\N");               // 一時停止
  TV_MODE(TV_COMPUTER);
}

GO(N)
{
  IF VHD_SEARCH(TARGET[N]) THEN MESSAGE("SEND ERR ");
  ELSE MESSAGE("SEARCH   ");
}

MESSAGE(S)
{
  LOCATE(12, 23);
  PRINT(MSX$(S));
}

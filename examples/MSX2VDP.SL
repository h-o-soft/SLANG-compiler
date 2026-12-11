// MSX2 の VDP で SCREEN 5 に描く例 (msx2・msxlsx・msxrom で組める。MSX2 以降で動く)
//   slangbuild examples/MSX2VDP.SL -E msx2
// 枠・線・塗った四角を描き、ページ 1 に描いた模様を透明つきで写し、縦にスクロールする。キーを押すと終わる

VAR I, Y, T;

MAIN()
{
    MSX_SCREEN(5);

    // パレット: 1 は黒 (背景。色 0 は透明で、周りの色が見える)、2〜8 は赤から黄、9〜15 は青から水色
    VDP_PALETTE(1, 0, 0, 0);
    FOR I = 2 TO 8 { VDP_PALETTE(I, 7, I - 1, 0); }
    FOR I = 9 TO 15 { VDP_PALETTE(I, 0, I - 8, 7); }

    VDP_CLS(0, 1);

    // 縦にスクロールすると、見える 212 行の下の 212〜255 行も画面に入ってくる。ページ 0 のこの行には
    // BIOS のスプライトの表があるので VDP_CLS は消さない。この例はスプライトを使わないので、スプライトを
    // 消して (R#8 の SPD)、この行も背景の色で塗る (msx2・msxlsx では、終わるときランタイムが R#8 を始まりの値に戻す)
    VDP_WAIT();
    SET_VDP_REG(8, MEM[$FFE7] OR 2);
    VDP_BFILL(0, 212, 255, 255, 1);

    // 内へ縮む枠
    FOR I = 0 TO 13 {
        VDP_BOX(I * 8, I * 7, 255 - I * 8, 211 - I * 7, I + 2);
    }

    // 真ん中から放射する線 (画面の外へはみ出す線は、画面の中だけ描く)
    FOR I = 0 TO 16 {
        VDP_LINE(128, 106, I * 20 - 32, -20, 15);
        VDP_LINE(128, 106, I * 20 - 32, 231, 9);
    }

    // ページ 1 に模様を描く (色 0 は透明として写さない)
    VDP_CLS(1, 0);
    FOR I = 0 TO 7 {
        VDP_BFILL(I * 4, 256 + I * 4, 63 - I * 4, 256 + 63 - I * 4, I AND 1 ? 0 : 2 + I);
    }

    // ページ 1 の模様を、色 0 を写さない形 (TIMP) で 4 か所に写す
    VDP_LOGOP(8);
    VDP_COPY(0, 256, 64, 64, 16, 16);
    VDP_COPY(0, 256, 64, 64, 176, 16);
    VDP_COPY(0, 256, 64, 64, 16, 132);
    VDP_COPY(0, 256, 64, 64, 176, 132);
    VDP_LOGOP(0);

    // 縦にスクロール (1 コマに 1 行)。キーを押すと終わる
    Y = 0;
    WHILE INKEY(0) == 0 DO {
        T = MEMW[$FC9E];
        WHILE MEMW[$FC9E] == T DO { }
        Y++;
        VDP_VSCROLL(Y);
    }
    // 終わるとき、ランタイムが画面のモード・パレット・スクロールを戻す (msx2・msxlsx)
}

// slash用：drvsndで登録した音源ドライバに、短いジングルを渡して再生する。
// JINGLE.ZMSの変換済みデータを埋め込むため、実行時にファイル読込みは行わない。
#include "slash/APP.LIB"
#include "slash/SOUND.LIB"

VAR BYTE DATA[];

MAIN()
VAR WORD RESULT;
{
    // ドライバの登録は利用者が先に行う。実行中のBGMを勝手に止めない。
    RESULT=SND_VERSION();
    IF (SND_ERROR!=0) { PRINT("Run drvsnd first: ",HEX4$(RESULT),/); RETURN 1; }
    RESULT=SND_STATUS();
    IF (SND_ERROR!=0) { RETURN 1; }
    IF (RESULT!=0) { PRINT("Sound driver is busy",/); RETURN 1; }
    // 既存の曲データはこのジングルに置き換わる。ドライバ自体は登録したまま残す。
    DATA=JINGLE_ADDRESS();
    RESULT=SND_LOAD(DATA,120);
    IF (SND_ERROR!=0) { PRINT("Sound load error ",HEX4$(RESULT),/); RETURN 1; }
    RESULT=SND_PLAY();
    IF (SND_ERROR!=0) { RETURN 1; }
    PRINT("Playing jingle; ESC stops",/);
    WHILE SND_STATUS()!=0 {
        IF (SND_ERROR!=0) { RETURN 1; }
        IF (INKEY(0)==27) { SND_STOP(); RETURN 0; }
        // 音源の割込みを動かしたまま、次の割込みまで待つ。
        #ASM
        EI
        HALT
        #END
    }
    IF (SND_ERROR!=0) { RETURN 1; }
    RETURN 0;
}

// slash用：曲をドライバが読めるコード側へ埋め込み、先頭アドレスを返す。
JINGLE_ADDRESS()
{
    #ASM
    LD HL,JINGLE_DATA
    LD (_HL),HL
    JP JINGLE_END
JINGLE_DATA:
    DB $4D,$53,$51,$00,$02,$08,$2F,$00,$00,$00,$00,$00
    DB $78,$00,$32,$00,$28,$00,$B0,$07,$30,$01,$40,$1E
    DB $50,$1F,$60,$00,$70,$00,$80,$0F,$90,$00,$38,$01
    DB $48,$7F,$58,$1F,$68,$00,$78,$00,$88,$0F,$98,$00
    DB $34,$01,$44,$7F,$54,$1F,$64,$00,$74,$00,$84,$0F
    DB $94,$00,$3C,$01,$4C,$7F,$5C,$1F,$6C,$00,$7C,$00
    DB $8C,$0F,$9C,$00,$A4,$22,$A0,$69,$28,$F0,$E0,$0A
    DB $28,$00,$A4,$23,$A0,$0A,$28,$F0,$E0,$0B,$28,$00
    DB $A4,$23,$A0,$9D,$28,$F0,$E0,$0A,$28,$00,$A4,$2A
    DB $A0,$69,$28,$F0,$E0,$15,$28,$00,$E0,$0B,$FF,$00
JINGLE_END:
    #END
    RETURN ^HL;
}

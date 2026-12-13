// slash用：コマンド行の引数を表示するサンプル。
// APP.LIBが起動時にARGCとARGVを準備するので、MAINではそのまま参照できる。
#include "slash/APP.LIB"

VAR WORD I;
VAR BYTE TEXT[];

MAIN()
{
    // ARGCは引数の個数。ARGV[0]のプログラム名も1個として数える。
    PRINT("ARGC=", ARGC,/);
    FOR I = 0 TO ARGC - 1 {
        // ARGV[I]は終端0の文字列へのポインタ。BYTE配列ポインタへ代入して表示する。
        TEXT = ARGV[I];
        // MSX$は終端0の文字列を表示する指定。TEXTだけではアドレスを数値表示する。
        PRINT("ARGV[", I, "]=[", MSX$(TEXT), "]",/);
    }
    // 0を返すと正常終了。APP.LIBが標準出力を閉じてslashへ戻る。
    RETURN 0;
}

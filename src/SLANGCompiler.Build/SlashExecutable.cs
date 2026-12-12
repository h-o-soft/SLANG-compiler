namespace SLANGCompiler.Build;

/// <summary>アセンブル済みslash実行ファイルを検査する。バイナリの変更は行わない。</summary>
public static class SlashExecutable
{
    // slash用：選択ABI・識別情報・WORK容量を検査し、正常ならnull、異常なら説明を返す。
    public static string? Validate(byte[] bytes, int abi, int flags = 2)
    {

        // slash用：4000Hアプリの識別情報を検査する。WORKとスタックの重なりは標準の領域検査へ任せる。
        if (abi == 1)
        {
            if (bytes.Length is < 16 or > 49152) return "slashAPP size must be 16..49152 bytes.";
            int appFooter = bytes.Length - 16;
            if (System.Text.Encoding.ASCII.GetString(bytes, appFooter, 8) != "slashAPP" || bytes[appFooter + 8] != 1 || flags != 0 || bytes[appFooter + 9] != 0)
                return "slashAPP footer is missing or does not match the native profile.";
            if (bytes[appFooter + 10] != 0 || bytes[appFooter + 11] != 0x40 || bytes.AsSpan(appFooter + 12, 4).IndexOfAnyExcept((byte)0) >= 0)
                return "slashAPP requires entry $4000 and zero reserved footer words.";
            return null;
        }

        if (abi is not (6 or 7)) return "slash ABI must be explicitly selected as 6 or 7.";
        int limit = abi == 6 ? 8192 : 16384;
        if (bytes.Length > limit)
            return $"slash ABI{abi}: {bytes.Length} bytes exceeds {limit} bytes."
                + (abi == 6 ? " Select -E mz25slash7 explicitly for a larger command." : " Reduce code size.");
        if (bytes.Length < 16) return "slash executable is shorter than its ABI footer.";

        // slash用：末尾16バイトの識別情報を、選択したABIと照合する。
        int p = bytes.Length - 16;
        if (System.Text.Encoding.ASCII.GetString(bytes, p, 8) != "slashCMD" || bytes[p + 8] != abi || bytes[p + 9] != flags)
            return "slash ABI footer is missing, misplaced or does not match the selected profile.";

        // slash用：16ビット値はZ80のリトルエンディアンで読み、WORKとスタックの規約を確認する。
        int word(int offset) => bytes[p + offset] | bytes[p + offset + 1] << 8;
        if (word(10) != 0xE000 || word(12) < 1 || word(12) > 4096 || word(14) != 992)
            return "slash requires WORK at E000h, 1..4096 WORK bytes and a 992-byte stack.";
        return null;
    }
}

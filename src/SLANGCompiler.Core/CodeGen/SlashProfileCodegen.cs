using SLANGCompiler.IR;
using SLANGCompiler.Runtime;

namespace SLANGCompiler.CodeGen;

// slash用：専用プロファイルの制約と識別情報をまとめ、通常のコード生成から分離する。
internal static class SlashProfileCodegen
{

    // slash用：明示された形式の配置と入口だけを検査する。他の環境には何もしない。
    public static void Validate(EnvironmentConfig? env, IrModule module, DiagnosticBag? diagnostics)
    {
        if (env?.SlashAbi is not int abi) return;
        if (abi == 1)
        {
            if (module.OrgAddress != 0x4000)
                diagnostics?.Error("slashAPP requires ORG $4000.", default);
        }
        else if (module.OrgAddress != 0x6000 || module.WorkAddress != 0xE000)
            diagnostics?.Error("slash profiles require ORG $6000 and WORK $E000.", default);
        if (module.Overlays.Count != 0)
            diagnostics?.Error("slash profiles do not support #MODULE overlays.", default);
        if (!module.Functions.Any(f => f.Name.Equals(env.SlashEntryFunction, StringComparison.OrdinalIgnoreCase)))
            diagnostics?.Error(abi == 1 ? "slash entry function is missing. Include slash/NATIVE_APP.LIB." : "slash entry function is missing. Include slash/APP.LIB.", default);
    }

    // slash用：既存形式に合わせた16バイトをASMへ出力し、バイナリの後加工を不要にする。
    public static void EmitFooter(Z80Emitter emitter, EnvironmentConfig? env)
    {
        if (env?.SlashAbi is not int abi) return;
        emitter.Label("__SLASH_FOOTER");
        if (abi == 1)
        {
            emitter.Raw("DB \"slashAPP\"");
            emitter.Raw($"DB 1,{env.SlashFlags}");
            emitter.Raw("DW __CODE__,0,0");
        }
        else
        {
            emitter.Raw("DB \"slashCMD\"");
            emitter.Raw($"DB {abi},{env.SlashFlags}");
            emitter.Raw("DW __WORK__,__WORKEND__-__WORK__,992");
        }
    }
}

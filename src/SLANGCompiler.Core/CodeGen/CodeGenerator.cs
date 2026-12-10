using System.Text;
using SLANGCompiler.IR;
using SLANGCompiler.Runtime;

namespace SLANGCompiler.CodeGen;

/// <summary>
/// IR → Z80 アセンブリのコード生成器。
/// レジスタ使用規約:
///   HL = 主演算レジスタ / 戻り値
///   DE = 第2演算レジスタ / 引数
///   BC = 第3レジスタ / ループカウンタ
///   SP = スタックポインタ
///   IX = ローカル変数ベースポインタ
///
/// 一時変数はスタックにspillする簡易方式。
/// </summary>
public class CodeGenerator
{
    private readonly IrModule _module;
    private readonly Runtime.RuntimeManager? _runtimeManager;
    private readonly Runtime.EnvironmentConfig? _envConfig;
    private readonly DiagnosticBag? _diagnostics;
    private Z80Emitter _e;  // メイン or オーバーレイのエミッタ（切替可能）
    private readonly Z80Emitter _mainEmitter;
    private string _currentFuncExitLabel = "_EXIT";
    private int _currentFuncLocalSize;
    private readonly HashSet<string> _calledFunctions = new(StringComparer.OrdinalIgnoreCase);
    private int _genLabelCount;

    // ランタイム集約 plan (PrepareRuntimePlan で確定)。null なら従来挙動 (= 全関数 Local
    // 等価) にフォールバックする。GenerateAll 経由なら必ず確定する。
    private RuntimePlan? _runtimePlan;

    /// <summary>GenerateAll 完了後に得られる runtime 集約 plan。
    /// CLI 側 (.inc 生成等) で shared runtime 関数のラベルを引くために露出。null の場合は
    /// runtime manager がない (= test 単独 Generate 等)。</summary>
    public RuntimePlan? RuntimePlan => _runtimePlan;

    // PrepareRuntimePlan の dry-run で集めた per-target の called functions。
    // PR-B2 で main / overlay それぞれに Exports / Imports セクションを emit するときに
    // 参照する (= ユーザー関数の cross-reference 判定)。null は未収集状態。
    private HashSet<string>? _mainCalledFunctions;

    // トップレベルの #ASM の `; @calls 名前,名前` の行で求めたランタイム (GlobalAsmDeclaredCalls で 1 度だけ読む)
    private HashSet<string>? _globalAsmCalls;
    private Dictionary<int, HashSet<string>>? _overlayCalledFunctions;
    private bool IsCodeReadonly => _envConfig?.CodeReadonly == true;

    public CodeGenerator(IrModule module, Runtime.RuntimeManager? runtimeManager = null,
        Runtime.EnvironmentConfig? envConfig = null, DiagnosticBag? diagnostics = null)
    {
        _module = module;
        _runtimeManager = runtimeManager;
        _envConfig = envConfig;
        _diagnostics = diagnostics;
        _mainEmitter = new Z80Emitter();
        _e = _mainEmitter;
    }

    /// <summary>
    /// オーバーレイモジュール付きの場合、(メインASM, [(モジュール名, ASM)]...) を返す
    /// </summary>
    public (string MainAsm, List<(string Name, string Asm)> Overlays) GenerateAll()
    {
        // Phase 1 (collect): main + 全 overlay の関数本体を temp emit して
        // _calledFunctions を per-target で集計し、RuntimePlanner で plan を確定する。
        // 本番出力 (Phase 2) は plan 経由で main resident / overlay local / EXTERN を
        // 振り分ける。
        PrepareRuntimePlan();

        var mainAsm = Generate();
        var overlays = new List<(string, string)>();

        foreach (var overlay in _module.Overlays)
        {
            overlays.Add(($"_m{overlay.Index}", GenerateOverlay(overlay)));
        }

        return (mainAsm, overlays);
    }

    /// <summary>
    /// 関数本体を全 target で dry-run emit して呼び出し集合を集計し、
    /// RuntimePlanner.Build() で _runtimePlan を確定する。
    ///
    /// 副作用: 一時 emitter / _calledFunctions を退避→復元し、出力には影響しない。
    /// 関数本体は本番 (Generate / GenerateOverlay 内) で再度 emit される (= 二重 emit)
    /// が、決定論的なので結果は同一。
    /// </summary>
    private void PrepareRuntimePlan()
    {
        if (_runtimeManager == null) return;

        var savedEmitter = _e;
        var savedCalled = new HashSet<string>(_calledFunctions, StringComparer.OrdinalIgnoreCase);

        // main の calls 収集
        _calledFunctions.Clear();
        _e = new Z80Emitter();
        foreach (var f in _module.Functions) EmitFunction(f);
        var mainCalled = new HashSet<string>(_calledFunctions, StringComparer.OrdinalIgnoreCase);

        // address symbol deps (CONST 式等で参照される runtime ラベル)
        foreach (var dep in _module.AddressSymbolDeps)
            if (_runtimeManager.Functions.ContainsKey(dep)) mainCalled.Add(dep);

        // 各 overlay の calls 収集
        var overlayCalled = new Dictionary<int, HashSet<string>>();
        foreach (var overlay in _module.Overlays)
        {
            _calledFunctions.Clear();
            _e = new Z80Emitter();
            foreach (var f in overlay.Functions) EmitFunction(f);
            overlayCalled[overlay.Index] = new HashSet<string>(_calledFunctions, StringComparer.OrdinalIgnoreCase);
        }

        // 状態復元
        _e = savedEmitter;
        _calledFunctions.Clear();
        foreach (var n in savedCalled) _calledFunctions.Add(n);

        // SLANGINIT は環境にあれば main inline 候補 (= 既存 GetAndExclude 相当)
        var inlineNames = _runtimeManager.Functions.ContainsKey("SLANGINIT")
            ? new[] { "SLANGINIT" }
            : Array.Empty<string>();

        // トップレベルの #ASM の `; @calls` は、本体の SLANG から呼んだのと同じに扱う (ユーザー関数の取り込みには使わない)
        var mainRuntimeCalled = new HashSet<string>(mainCalled, StringComparer.OrdinalIgnoreCase);
        mainRuntimeCalled.UnionWith(GlobalAsmDeclaredCalls(mainCalled));

        _runtimePlan = RuntimePlanner.Build(mainRuntimeCalled, _module.Overlays,
            overlayCalled, _runtimeManager, inlineNames);

        // PR-B2: per-target called functions を保持し、Exports/Imports セクション emit
        // で再利用する
        _mainCalledFunctions = mainCalled;
        _overlayCalledFunctions = overlayCalled;
    }

    private string GenerateOverlay(OverlayModule overlay)
    {
        // エミッタをオーバーレイ用に切り替え
        var savedEmitter = _e;
        var savedCalled = new HashSet<string>(_calledFunctions);
        _calledFunctions.Clear();
        _e = new Z80Emitter();

        _e.Comment($"=== Overlay Module {overlay.Index} ===");
        _e.Instruction("ORG", $"${overlay.OrgAddress:X4}");
        _e.Blank();

        // モジュール内の関数（コンパイラ生成コードのみ最適化）
        var overlayFuncEmitter = new Z80Emitter();
        var overlayMainEmitter = _e;
        _e = overlayFuncEmitter;
        foreach (var func in overlay.Functions)
        {
            EmitFunction(func);
            _e.Blank();
        }
        _e = overlayMainEmitter;
        overlayFuncEmitter.OptimizeWith(new PeepholeOptimizer());
        _e.AppendFrom(overlayFuncEmitter);

        // モジュール内で使われた文字列（メイン部StringTableから該当分を抽出）
        // 現在は全文字列がメイン部に入るので、オーバーレイからはメイン部の文字列を参照
        // TODO: オーバーレイ固有の文字列テーブル分離

        // ランタイム関数の結合（このモジュール固有の呼び出しのみ解決）
        if (_runtimeManager != null)
        {
            var userFuncs = new HashSet<string>(overlay.Functions.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            // メイン部のユーザー関数も除外対象に加える
            foreach (var f in _module.Functions)
                userFuncs.Add(f.Name);

            // plan があれば overlay 用 local 集合を採用 (shared promoted は extern に分離済み)、
            // ない場合は従来の依存解決にフォールバック。
            var overlayRuntime = _runtimePlan != null
                ? _runtimePlan.GetOverlayOutputFunctions(overlay.Index).ToList()
                : _runtimeManager.ResolveForNames(_calledFunctions, userFuncs).ToList();
            if (overlayRuntime.Count > 0)
            {
                _e.Blank();
                _e.Comment("=== Runtime Functions ===");
                string? currentNamespace = null;
                foreach (var func in overlayRuntime)
                {
                    var ns = func.LibName;
                    if (ns != currentNamespace)
                    {
                        if (ns != null)
                            _e.Raw($"[{ns}]");
                        else if (currentNamespace != null)
                            _e.Raw("[NAME_SPACE_DEFAULT]");
                        currentNamespace = ns;
                    }
                    _e.Label(func.Name);
                    EmitRuntimeCode(func.Code, currentNamespace);
                    _e.Blank();
                }
                if (currentNamespace != null)
                    _e.Raw("[NAME_SPACE_DEFAULT]");
            }
        }

        // モジュール専用ワークエリア: __WORK_M<Index>__ に VAR/ARRAY を連続配置。
        // WorkAddress 指定時は ORG を吐いて絶対位置固定、未指定なら overlay コード末尾。
        if (overlay.LocalVars.Count > 0)
        {
            _e.Blank();
            _e.Comment($"=== Overlay {overlay.Index} Private Work Area ===");
            if (overlay.WorkAddress.HasValue)
            {
                _e.Instruction("ORG", $"${overlay.WorkAddress.Value:X4}");
                _e.Blank();
            }
            var workLabel = $"__WORK_M{overlay.Index}__";
            _e.Label(workLabel);
            int offset = 0;
            foreach (var v in overlay.LocalVars)
            {
                _e.Raw($"{v.AsmLabel} EQU ({workLabel} + {offset})");
                offset += v.ByteSize;
            }
            _e.Raw($"__WORKEND_M{overlay.Index}__ EQU ({workLabel} + {offset})");
        }

        // PAGE のあるモジュールの終わり (排他。slangbuild が窓に収まるかを調べる)。私有のワークがあればその終わり、無ければコードの終わり
        if (overlay.Page != null)
        {
            if (overlay.LocalVars.Count > 0)
                _e.Raw($"__M{overlay.Index}_END__ EQU __WORKEND_M{overlay.Index}__");
            else
                _e.Label($"__M{overlay.Index}_END__");
        }

        // PR-B2: User function cross-reference セクション (Exports + Imports)
        EmitFunctionCrossRefs(overlay.Index);

        // 共有 runtime 関数: shared promoted な main resident 関数を overlay 側から
        // EXTERN 参照する。AILZ80ASM には EXTERN がないため、現状はコメント形式で出力し、
        // PR-B (二段アセンブル toolchain) で main の .sym を読んで `<name> EQU $XXXX`
        // を本ファイル先頭に注入する形で実シンボル解決される予定。
        var externNames = _runtimePlan?.GetOverlayExternNames(overlay.Index).ToList()
                          ?? new List<string>();
        if (externNames.Count > 0)
        {
            _e.Blank();
            _e.Comment("=== Shared Runtime References (resolved via two-stage assembly) ===");
            foreach (var name in externNames)
            {
                // namespace 付き表記もコメントに残す (PR-B での EQU 注入時に役立つ)
                var ns = _runtimeManager?.Functions.TryGetValue(name, out var func) == true
                    ? func!.LibName
                    : null;
                var nsHint = ns != null ? $"  ; [{ns}].{name}" : "";
                _e.Raw($"; EXTERN {name}{nsHint}");
            }
        }

        // 共有シンボル: メイン部のグローバル変数をEQUまたはEXTERN宣言
        _e.Blank();
        _e.Comment("=== Shared Symbols (from main) ===");
        foreach (var gv in _module.GlobalVars)
        {
            if (gv.FixedAddress.HasValue)
                _e.Raw($"{gv.AsmLabel}\tEQU\t${gv.FixedAddress.Value:X4}");
            else if (gv.FixedAddressLabel != null)
                _e.Raw($"{gv.AsmLabel}\tEQU\t{gv.FixedAddressLabel}");
            else
                _e.Raw($"; EXTERN {gv.AsmLabel}  ; address resolved at link time");
        }
        // 本体で決まるほかの名前: レジスタの置き場 (^HL・GETREG() など)、ラベルの式 (VAR X:LABEL など) の中の名前、
        // 本体の #ASM のラベル。このモジュールがここまでに行の頭で決めた名前 (関数・ランタイムの写し・変数・GOTO のラベル・
        // #ASM のラベルなど) と、大域の変数 (上で書いた) と、モジュールの関数 (上の User Function References で借りる) は除く
        var definedHere = new HashSet<string>(
            AsmLineLabels(_e.ToAssembly().Split('\n')), StringComparer.OrdinalIgnoreCase);
        definedHere.UnionWith(_module.GlobalVars.Select(v => v.AsmLabel));
        definedHere.UnionWith(_module.Overlays.SelectMany(o => o.Functions).Select(f => f.Name));
        var borrowed = SystemRegisterWorks.Select(w => w.Label).Append("_A")
            .Concat(_module.AddressSymbolDeps.OrderBy(n => n, StringComparer.OrdinalIgnoreCase))
            .Concat(AsmLineLabels(_module.GlobalData
                .Where(i => i.Op == IrOp.InlineAsm && i.Dest.Kind == IrOperandKind.AsmString)
                .SelectMany(i => i.Dest.Name!.Split('\n'))))
            .Where(n => !definedHere.Contains(n))
            .Distinct(StringComparer.OrdinalIgnoreCase);
        foreach (var name in borrowed)
            _e.Raw($"; EXTERN {name}");

        // 文字列テーブル参照（メイン部の文字列ラベルをEXTERN）
        if (_module.StringTable.Count > 0)
        {
            _e.Comment("=== String references (from main) ===");
            foreach (var label in _module.StringTable.Keys)
                _e.Raw($"; EXTERN {label}");
        }

        // Issue #209 fix: Shared Work Labels — overlay local copy runtime function が
        // 参照する main 側 sWORK BSS sym (sXYADR / AT_WIDTH 等) を EXTERN 宣言する。
        // EmitWorkArea で GetMainAllocatedWorksFunctions 経由で main __WORK__ に
        // allocate + main.sym に EQU 出力 → ここで EXTERN 宣言 → 2 段アセンブル
        // (OverlayImportsBuilder / PrelinkPlan) で main.sym 経由解決される。
        // 既存 overlay.Works は OverlayModule に未定義のため O = ∅ (= union だけで simpler)。
        var overlayLocalWorksFuncs = _runtimePlan?.GetOverlayWorksFunctions(overlay.Index).ToList()
                                     ?? new List<RuntimeFunction>();
        var sharedWorkLabels = overlayLocalWorksFuncs
            .SelectMany(f => f.Works!)
            .Select(w => w.Label)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(l => l, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (sharedWorkLabels.Count > 0)
        {
            _e.Blank();
            _e.Comment("=== Shared Work Labels (from main, for local copy runtime functions) ===");
            foreach (var label in sharedWorkLabels)
                _e.Raw($"; EXTERN {label}");
        }

        var result = _e.ToAssembly();

        // エミッタを復元
        _e = savedEmitter;
        _calledFunctions.Clear();
        foreach (var name in savedCalled) _calledFunctions.Add(name);

        return result;
    }

    public string Generate()
    {
        // === Phase 1: 関数本体の生成（_calledFunctions収集） ===
        var funcEmitter = new Z80Emitter();
        var savedEmitter = _e;
        _e = funcEmitter;

        foreach (var func in _module.Functions)
        {
            EmitFunction(func);
            _e.Blank();
        }

        _e = savedEmitter;

        // === Phase 2: ランタイム使用関数の確定 ===
        // _runtimePlan がある場合 (= GenerateAll 経由) は plan に集約済みなので MarkUsed
        // は不要。Generate() 単体呼び出し (test 等) で plan が null なら従来パスで MarkUsed
        // する (既存挙動互換)。
        if (_runtimeManager != null && _runtimePlan == null)
        {
            var userFuncs = new HashSet<string>(_module.Functions.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
            foreach (var name in _calledFunctions)
            {
                if (!userFuncs.Contains(name))
                    _runtimeManager.MarkUsed(name);
            }
            foreach (var dep in _module.AddressSymbolDeps)
            {
                if (_runtimeManager.Functions.ContainsKey(dep))
                    _runtimeManager.MarkUsed(dep);
            }
            foreach (var name in GlobalAsmDeclaredCalls(_calledFunctions))
                _runtimeManager.MarkUsed(name);
        }

        // === Phase 3: ORG + ENV_TYPE/OS_TYPE ===
        if (_module.OrgAddress.HasValue)
        {
            _e.Instruction("ORG", $"${_module.OrgAddress.Value:X4}");
        }
        // コードの始まり (slangbuild の置き場の検査が使う。終わりは SLANG_PROG_END)。env に置き場の範囲のあるときだけ。
        // run_org のある env では、実行部の頭 (SLANGINIT の後ろの ORG の所) に置く
        if (_envConfig?.AreaEnd != null && _envConfig.RunOrg == null)
            _e.Label("__CODE__");

        if (_envConfig != null)
        {
            _e.Raw($"ENV_TYPE EQU {_envConfig.EnvType} ");
            _e.Raw($"OS_TYPE EQU {_envConfig.OsType}");

            // スタックの初めの番地 (env に stack_top のあるときだけ)。ソースの CONST __STACKTOP が優先
            if (_envConfig.StackTop.HasValue)
            {
                if (_envConfig.StackFixed && (_module.StackTop != null || _module.StackTopInvalid))
                    _diagnostics?.Error("CONST __STACKTOP is not supported in this environment (the stack is the one the OS or BIOS gives)", _module.StackTopSpan);
                else if (_module.StackTopInvalid)
                    _diagnostics?.Error("CONST __STACKTOP must be a number from 0 to 65535", _module.StackTopSpan);
                _e.Raw($"__STACKTOP EQU ${(_envConfig.StackFixed ? _envConfig.StackTop.Value : _module.StackTop ?? _envConfig.StackTop.Value):X4}");
            }

            // 0000H〜1FFFH に置くページ (env に lowram のあるときで、CONST __LOWRAM が 18〜222 のときだけ)
            if (_envConfig.LowRam && _module.LowRam > 0)
                _e.Raw($"__LOWRAM EQU {_module.LowRam}");
        }

        // === Phase 4: エントリポイント生成 ===
        if (_runtimeManager?.Functions.ContainsKey("SLANGINIT") == true)
        {
            // SLANGINIT を inline 展開し、通常 runtime 出力からは除外する
            // (plan が確定していれば MainInlineFunctions 経由、そうでなければ既存パス)
            var slanginit = _runtimePlan?.GetInlineFunction("SLANGINIT");
            var code = slanginit?.Code ?? _runtimeManager.GetAndExclude("SLANGINIT");
            if (code != null)
            {
                var callinitReplacement = BuildCallInitializerCode();
                code = code.Replace("<<CALLINITIALIZER>>", callinitReplacement);
                // 行単位でSLANGINITを処理し、CALL MAIN直前にグローバル初期化を挿入
                foreach (var line in code.Split('\n'))
                {
                    var tokens = line.Trim().Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                    if (tokens.Length >= 2
                        && tokens[0].Equals("CALL", StringComparison.OrdinalIgnoreCase)
                        && tokens[1].Equals("MAIN", StringComparison.OrdinalIgnoreCase))
                    {
                        // run_org のある env では、写す前の所 (始まりの部分) を小さく保つため、
                        // 大域の変数の初期化は実行部に置いて呼ぶ (EmitRunOrgSplit の後ろ)
                        if (_envConfig?.RunOrg != null)
                        {
                            if (_module.GlobalData.Count > 0)
                                _e.Instruction("CALL", "__GLOBALINIT");
                        }
                        else
                            EmitGlobalInit();
                    }
                    if (!string.IsNullOrWhiteSpace(line))
                        _e.Raw(line);
                }
            }
            EmitRunOrgSplit();
        }
        else
        {
            // フォールバック: SLANGINITなし環境
            _e.Comment("=== Entry Point ===");
            // WORK ZERO CLEAR
            _e.Instruction("XOR", "A");
            _e.Instruction("LD", "HL,__WORK__");
            _e.Instruction("LD", "DE,__WORK__+1");
            _e.Instruction("LD", "BC,__WORKEND__-__WORK__-1");
            _e.Instruction("LD", "(HL),A");
            _e.Instruction("LDIR");
            // ROM環境: テンプレートコピー (WORK ZERO CLEAR後)
            if (IsCodeReadonly && HasInitDataArrays())
            {
                _e.Instruction("LD", "HL,__INIT_TEMPLATE");
                _e.Instruction("LD", "DE,__WORK__");
                _e.Instruction("LD", "BC,__INIT_TEMPLATE_END-__INIT_TEMPLATE");
                _e.Instruction("LDIR");
            }
            if (HasRuntimeInitializers())
                _e.Instruction("CALL", "RUNTIME_INIT");
            _e.Instruction("LD", "IY,__IYWORK");
            EmitGlobalInit();
            _e.Instruction("CALL", "MAIN");
            _e.Instruction("RET");
        }
        _e.Blank();

        // === Phase 5: 関数本体を挿入（コンパイラ生成コードのみ最適化） ===
        funcEmitter.OptimizeWith(new PeepholeOptimizer());
        _e.AppendFrom(funcEmitter);

        // === Phase 5.5: トップレベルのインラインASM（#ASMブロック） ===
        EmitGlobalPlainAsm();

        // === Phase 6: 文字列テーブル ===
        if (_module.StringTable.Count > 0)
        {
            _e.Blank();
            _e.Comment("=== String Table ===");
            foreach (var (label, text) in _module.StringTable)
            {
                _e.Label(label);
                EmitStringData(text);
            }
        }

        // === Phase 7: 初期値付きグローバル変数 ===
        // アドレス固定変数: EQUで定義
        foreach (var gv in _module.GlobalVars.Where(v => v.FixedAddress.HasValue || v.FixedAddressLabel != null))
        {
            if (gv.FixedAddress.HasValue)
                _e.Raw($"{gv.AsmLabel}\tEQU\t${gv.FixedAddress!.Value:X4}");
            else
                _e.Raw($"{gv.AsmLabel}\tEQU\t{gv.FixedAddressLabel}");
            if (IsCodeReadonly && gv.HasInitializer)
            {
                _diagnostics?.Error(
                    $"Fixed-address array '{gv.Name}' with initializer is not supported in code_readonly environment",
                    default);
            }
        }

        // CodeConst: 常にコード領域に直接配置（ROM/RAM問わず）
        foreach (var gv in _module.GlobalVars.Where(v => v.StorageKind == VarStorageKind.CodeConst))
        {
            _e.Label(gv.AsmLabel);
            EmitInitialItems(gv.InitialItems!);
        }

        // InitArray: RAM/ROM分岐
        var initArrays = _module.GlobalVars
            .Where(v => v.StorageKind == VarStorageKind.InitArray && !v.FixedAddress.HasValue && v.FixedAddressLabel == null).ToList();

        if (IsCodeReadonly)
        {
            if (initArrays.Count > 0)
            {
                _e.Label("__INIT_TEMPLATE");
                foreach (var gv in initArrays)
                {
                    _e.Comment(gv.AsmLabel);
                    EmitInitialItems(gv.InitialItems!);
                }
                _e.Label("__INIT_TEMPLATE_END");
            }
        }
        else
        {
            foreach (var gv in initArrays)
            {
                _e.Label(gv.AsmLabel);
                EmitInitialItems(gv.InitialItems!);
            }
        }

        // === Phase 8: ランタイム関数出力 + RUNTIME_INIT ===
        if (_runtimeManager != null)
        {
            // RUNTIME_INIT（常に出力）
            EmitRuntimeInit();

            // plan があれば main resident 集合 (alias 正規化 + inline 除外済み) を採用、
            // ない場合は従来の使用済み集合 + exclude フィルタにフォールバック。
            var outputFuncs = _runtimePlan != null
                ? _runtimePlan.GetMainOutputFunctions().ToList()
                : _runtimeManager.GetOutputFunctions().ToList();
            if (outputFuncs.Count > 0)
            {
                _e.Blank();
                _e.Comment("=== Runtime Functions ===");
                string? currentNamespace = null;
                foreach (var func in outputFuncs)
                {
                    // namespace切り替え
                    var ns = func.LibName;
                    if (ns != currentNamespace)
                    {
                        if (ns != null)
                            _e.Raw($"[{ns}]");
                        else if (currentNamespace != null)
                            _e.Raw("[NAME_SPACE_DEFAULT]");
                        currentNamespace = ns;
                    }
                    _e.Label(func.Name);
                    EmitRuntimeCode(func.Code, currentNamespace);
                    _e.Blank();
                }
                // namespaceが開いたままなら戻す
                if (currentNamespace != null)
                    _e.Raw("[NAME_SPACE_DEFAULT]");
            }
        }

        // PR-B2: User function cross-reference セクション (Exports + Imports)
        // slangbuild prelink モードがこのセクションを読んで全 target 間の関数
        // アドレス解決を行う。AILZ80ASM 的にはコメントなので影響なし。
        EmitFunctionCrossRefs(overlayIndex: null);

        // #MODULE のページの表 (ZXN_MODULE を使うときだけ。直接の呼び出し・#ASM の CALL・番地の参照のどれで入っても)。
        // モジュールごとに NextReg の番号 (50H + 窓) とページ。PAGE の無いモジュールがあればエラー
        // (module_pages のある env で、ランタイムの ZXN_MODULE のときだけ。利用者が同じ名前の関数を書いたなら、それは表を引かない)
        if (_envConfig?.ModulePages == true && _runtimePlan != null && _runtimePlan.MainResidentFunctions.Contains("ZXN_MODULE")
            && _runtimeManager?.Functions.ContainsKey("ZXN_MODULE") == true
            && !_module.Functions.Concat(_module.Overlays.SelectMany(o => o.Functions))
                .Any(f => string.Equals(f.Name, "ZXN_MODULE", StringComparison.OrdinalIgnoreCase)))
        {
            _e.Label("__MODTBL");
            foreach (var o in _module.Overlays)
            {
                if (o.Page == null)
                    _diagnostics?.Error($"ZXN_MODULE needs PAGE on every #MODULE (#MODULE {o.Index} has none)", o.Span);
                else
                    _e.Raw($"DB ${0x50 + (o.OrgAddress >> 13):X2},{o.Page}");
            }
        }

        // プログラム末尾マーカー
        _e.Label("SLANG_PROG_END");

        // === Phase 9: __WORK__集約レイアウト ===
        EmitWorkArea();

        return _e.ToAssembly();
    }

    /// <summary>
    /// コンパイラ生成グローバル変数初期化コード (VAR X=42等)
    /// </summary>
    private void EmitGlobalInit()
    {
        int? pendingConstVal = null;
        (int Mantissa, int Exponent)? pendingFloat = null;
        foreach (var inst in _module.GlobalData)
        {
            if (inst.Op == IrOp.LoadConst && inst.Src1.Kind == IrOperandKind.Immediate)
            {
                pendingConstVal = (int)(inst.Src1.ImmediateValue & 0xFFFF);
                pendingFloat = null;
            }
            else if (inst.Op == IrOp.LoadFloatConst)
            {
                pendingFloat = ((int)inst.Src1.ImmediateValue & 0xFFFF, (int)inst.Src2.ImmediateValue & 0xFF);
                pendingConstVal = null;
            }
            else if (inst.Op == IrOp.StoreVar && inst.DataSize == 3 && pendingFloat is var (m, e))
            {
                // FLOAT: 仮数を HL、指数を A で書く
                _e.Instruction("LD", $"HL,${m:X4}");
                _e.Instruction("LD", $"({AsmLabel(inst.Dest.Name!)}),HL");
                _e.Instruction("LD", $"A,${e:X2}");
                _e.Instruction("LD", $"({AsmLabel(inst.Dest.Name!)}+2),A");
                pendingFloat = null;
            }
            else if (inst.Op == IrOp.StoreVar && pendingConstVal.HasValue)
            {
                if (inst.DataSize == 1)
                {
                    // BYTE は 1 バイトだけ書く (2 バイト書くと、隣 (固定アドレスならその番地の次) を壊す)
                    _e.Instruction("LD", $"A,${pendingConstVal.Value & 0xFF:X2}");
                    _e.Instruction("LD", $"({AsmLabel(inst.Dest.Name!)}),A");
                }
                else
                {
                    _e.Instruction("LD", $"HL,${pendingConstVal.Value:X4}");
                    _e.Instruction("LD", $"({AsmLabel(inst.Dest.Name!)}),HL");
                }
                pendingConstVal = null;
            }
            else
            {
                pendingConstVal = null;
                pendingFloat = null;
            }
        }
    }

    // #ASM の行の頭で決めるラベル (`名前:` と `名前 EQU`。前の空白はよい)。AILZ80ASM の書き方を全部は追わない (拾えない書き方はアセンブルのエラーのまま)
    private static readonly System.Text.RegularExpressions.Regex AsmLineLabel =
        new(@"^\s*([A-Za-z_][A-Za-z0-9_]*)(?::|\s+EQU\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    private static IEnumerable<string> AsmLineLabels(IEnumerable<string> lines) =>
        lines.Select(line => AsmLineLabel.Match(line))
             .Where(m => m.Success)
             .Select(m => m.Groups[1].Value);

    private static readonly System.Text.RegularExpressions.Regex GlobalAsmCallsLine =
        new(@"^\s*;\s*@calls\s+(.+?)\s*$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>
    /// トップレベルの #ASM の `; @calls 名前,名前` の行から、入れるランタイムの名前を読む (ライブラリが求めるもの)。
    /// 行の頭が `;` のものだけ (行の途中の注釈は読まない)。関数の中の #ASM は読まない。
    /// 次の名前は警告を出して無視する (前と同じただの注釈になる): ランタイムに無い名前 (名前空間つきも)、
    /// DeclaredCallProblem に当たるもの (入口・差し替え用の版・利用者の関数と同じラベル・ZXN_MODULE)。
    /// 名前そのものが利用者の関数と同じなら、エラーにする (無視すると、#ASM の CALL が黙って利用者の関数を呼ぶ)。
    /// </summary>
    /// <param name="mainCalled">本体が呼ぶ名前 (本体から見えるモジュールの関数を知るため)</param>
    private HashSet<string> GlobalAsmDeclaredCalls(IReadOnlySet<string> mainCalled)
    {
        if (_globalAsmCalls != null) return _globalAsmCalls;
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        _globalAsmCalls = result;
        if (_runtimeManager == null) return result;

        // 本体の ASM に出る利用者の関数: 本体の関数と、本体が呼ぶモジュールの関数 (ランタイムは本体に入るので、ここだけ見る)
        var userFuncs = new HashSet<string>(_module.Functions.Select(f => f.Name), StringComparer.OrdinalIgnoreCase);
        foreach (var f in _module.Overlays.SelectMany(o => o.Functions))
            if (mainCalled.Contains(f.Name)) userFuncs.Add(f.Name);
        foreach (var inst in _module.GlobalData)
        {
            if (inst.Op != IrOp.InlineAsm || inst.Dest.Kind != IrOperandKind.AsmString) continue;
            foreach (var line in inst.Dest.Name!.Split('\n'))
            {
                var m = GlobalAsmCallsLine.Match(line.TrimEnd('\r'));
                if (!m.Success) continue;
                foreach (var part in m.Groups[1].Value.Split(','))
                {
                    var name = part.Trim();
                    if (name.Length == 0) continue;
                    if (!_runtimeManager.Functions.ContainsKey(name))
                    {
                        _diagnostics?.Warning($"; @calls {name} is ignored: not a runtime function", inst.Span);
                        continue;
                    }
                    var entryFunc = _runtimeManager.Functions[name];
                    var entry = entryFunc.Name;   // 別名なら正規名 (ランタイムの入口のラベル)
                    // @lib の関数は名前空間の中に出る (#ASM からは 名前空間.名前 で呼ぶ) ので、利用者の関数とは当たらない
                    var userEntry = entryFunc.LibName != null ? null
                        : userFuncs.Contains(name) ? name : userFuncs.Contains(entry) ? entry : null;
                    if (userEntry != null)
                    {
                        // 無視すると、この #ASM の CALL が黙って利用者の関数を呼ぶので、エラーにする
                        _diagnostics?.Error($"; @calls {name}: {userEntry} is a user function, so the #ASM CALL would not reach the runtime function", inst.Span);
                        continue;
                    }
                    var reason = DeclaredCallProblem(name, userFuncs);
                    if (reason != null)
                    {
                        _diagnostics?.Warning($"; @calls {name} is ignored: {reason}", inst.Span);
                        continue;
                    }
                    result.Add(name);
                }
            }
        }
        return result;
    }

    private static readonly System.Text.RegularExpressions.Regex RuntimeLabelLine =
        new(@"^\s*([A-Za-z_][A-Za-z0-9_]*)(?::|\s+EQU\b)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    /// <summary>ランタイムの本体が決めるラベル (`名前:` と `名前 EQU`。`.` で始まるローカルのラベルは除く)</summary>
    private static IEnumerable<string> RuntimeBodyLabels(string code)
    {
        foreach (var line in code.Split('\n'))
        {
            var m = RuntimeLabelLine.Match(line);
            if (m.Success) yield return m.Groups[1].Value;
        }
    }

    /// <summary>
    /// `; @calls name` で入れると困るなら、その理由 (警告の文)。name と、別名を解き @calls をたどった先の関数を全部見る:
    /// プログラムの入口 (SLANGINIT と、<<CALLINITIALIZER>> を持つ入口の型)、差し替え用の版 (名前__版)、
    /// 出すラベル (関数名・名前_INITIALIZE・@works・本体と初期化の中のラベル。@lib の関数は名前空間の中に出るものを除く) が
    /// 利用者の関数と同じ名前のもの、ZXN_MODULE
    /// </summary>
    private string? DeclaredCallProblem(string name, HashSet<string> userFuncs)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var stack = new Stack<string>();
        stack.Push(name);
        var reached = false;
        while (stack.Count > 0)
        {
            if (!_runtimeManager!.Functions.TryGetValue(stack.Pop(), out var f)) continue;
            if (!seen.Add(f.Name)) continue;
            if (f.Name.Equals("SLANGINIT", StringComparison.OrdinalIgnoreCase) || f.Code.Contains("<<CALLINITIALIZER>>"))
                return $"{f.Name} is the program's startup code, not a routine";
            var cut = f.Name.LastIndexOf("__", StringComparison.Ordinal);
            if (cut > 0 && _runtimeManager.Functions.TryGetValue(f.Name[..cut], out var baseFunc) && baseFunc != f)
                return $"{f.Name} is a replacement version of {baseFunc.Name}";
            var labels = new List<string>();
            if (!string.IsNullOrEmpty(f.InitCode))
            {
                // 初期化 (入口と中のラベル) は、@lib の関数でも名前空間の外に出る
                labels.Add($"{f.Name}_INITIALIZE");
                labels.AddRange(RuntimeBodyLabels(f.InitCode));
            }
            if (f.LibName == null)
            {
                // @lib の関数の名前・ワーク・本体の中のラベルは、名前空間の中に出るので当たらない
                labels.Add(f.Name);
                if (f.Works != null) labels.AddRange(f.Works.Select(w => w.Label));
                labels.AddRange(RuntimeBodyLabels(f.Code));
            }
            var clash = labels.FirstOrDefault(userFuncs.Contains);
            if (clash != null)
                return $"needs {clash}, which is a user function";
            if (f.Name.Equals("ZXN_MODULE", StringComparison.OrdinalIgnoreCase))
                reached = true;
            for (int i = f.Dependencies.Count - 1; i >= 0; i--) stack.Push(f.Dependencies[i]);
        }
        return reached ? "reaches ZXN_MODULE; call ZXN_MODULE(n) from SLANG" : null;
    }

    /// <summary>トップレベルのインラインASM（#ASMブロック）を出力</summary>
    private void EmitGlobalPlainAsm()
    {
        foreach (var inst in _module.GlobalData)
        {
            if (inst.Op == IrOp.InlineAsm && inst.Dest.Kind == IrOperandKind.AsmString)
            {
                foreach (var line in inst.Dest.Name!.Split('\n'))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        _e.Raw(line);
                }
            }
        }
    }

    /// <summary>ランタイムコードを出力（namespace内なら!LABEL→NAME_SPACE_DEFAULT.LABEL変換）</summary>
    private void EmitRuntimeCode(string code, string? currentNamespace)
    {
        foreach (var line in code.Split('\n'))
        {
            if (!string.IsNullOrWhiteSpace(line))
            {
                var outLine = line;
                if (currentNamespace != null)
                {
                    // 名前空間あり: !FUNC → NAME_SPACE_DEFAULT.FUNC
                    outLine = System.Text.RegularExpressions.Regex.Replace(
                        outLine, @"!\s*(\w+)", "NAME_SPACE_DEFAULT.$1");
                }
                else
                {
                    // 名前空間なし: !FUNC → FUNC（SLANG関数ラベル直接参照）
                    outLine = System.Text.RegularExpressions.Regex.Replace(
                        outLine, @"!\s*(\w+)", "$1");
                }
                _e.Raw(outLine);
            }
        }
    }

    /// <summary>InitArray（テンプレートコピー対象）が存在するか</summary>
    private bool HasInitDataArrays() =>
        _module.GlobalVars.Any(v => v.StorageKind == VarStorageKind.InitArray && !v.FixedAddress.HasValue && v.FixedAddressLabel == null);

    /// <summary>InitialItems（DB/DW混在）を出力</summary>
    private void EmitInitialItems(List<InitItem> items)
    {
        // 連続するDB値をまとめて出力
        var byteRun = new List<byte>();
        foreach (var item in items)
        {
            if (item.ByteValue.HasValue)
            {
                byteRun.Add(item.ByteValue.Value);
            }
            else
            {
                // DWの前にバイト列をflush
                if (byteRun.Count > 0)
                {
                    _e.Raw($"\tDB\t{string.Join(",", byteRun.Select(b => $"${b:X2}"))}");
                    byteRun.Clear();
                }
                _e.Raw($"\tDW\t{QualifyAsmExpr(item.AsmExpr!)}");
            }
        }
        if (byteRun.Count > 0)
            _e.Raw($"\tDB\t{string.Join(",", byteRun.Select(b => $"${b:X2}"))}");
    }

    /// <summary>
    /// env に run_org があれば、SLANGINIT の後ろを run_org で動く形にする。`SLANG_INIT_END` は SLANGINIT の終わり
    /// (COM の中の実行部の頭)。ORG の 2 つ目はファイルの中の位置で、実行部は SLANGINIT のすぐ後ろに続けて書かれる。
    /// 走るとき SLANGINIT が、SLANG_INIT_END〜 を run_org〜SLANG_PROG_END へ写す
    /// </summary>
    private void EmitRunOrgSplit()
    {
        if (_envConfig?.RunOrg is not int runOrg)
            return;
        var org = _module.OrgAddress ?? _envConfig.DefaultOrg;
        _e.Label("SLANG_INIT_END");
        // 始まりの部分が写し先 (run_org〜) に重なると、写すときにまだ動かしていない所を壊す。アセンブルで止める
        _e.Raw($"#IF SLANG_INIT_END > ${runOrg:X4}");
        _e.Raw($"#ERROR \"the start of the program (SLANG_INIT_END) runs past ${runOrg:X4}\"");
        _e.Raw("#ENDIF");
        _e.Instruction("ORG", $"${runOrg:X4},SLANG_INIT_END-${org:X4}");
        if (_envConfig.AreaEnd != null)
            _e.Label("__CODE__");
        // 大域の変数の初期化 (SLANGINIT が写した後、MAIN の前に呼ぶ)
        if (_module.GlobalData.Count > 0)
        {
            _e.Label("__GLOBALINIT");
            EmitGlobalInit();
            _e.Instruction("RET");
        }
    }

    /// <summary><<CALLINITIALIZER>>の置換コードを生成</summary>
    private string BuildCallInitializerCode()
    {
        var sb = new System.Text.StringBuilder();
        if (IsCodeReadonly && HasInitDataArrays())
        {
            sb.AppendLine(" LD HL,__INIT_TEMPLATE");
            sb.AppendLine(" LD DE,__WORK__");
            sb.AppendLine(" LD BC,__INIT_TEMPLATE_END-__INIT_TEMPLATE");
            sb.AppendLine(" LDIR");
        }
        sb.AppendLine(" CALL RUNTIME_INIT");
        return sb.ToString();
    }

    /// <summary>
    /// RUNTIME_INIT関数の出力（常に出力、初期化対象0件でもRETのみ）
    /// </summary>
    private void EmitRuntimeInit()
    {
        _e.Blank();
        _e.Label("RUNTIME_INIT");
        // plan があれば main resident + inline 両方の InitCode を集約 (shared promoted
        // 関数の @init_code が main RUNTIME_INIT に乗ることを保証)。
        var initFuncs = GetInitFunctions();
        foreach (var func in initFuncs)
        {
            if (!string.IsNullOrEmpty(func.InitCode))
                _e.Instruction("CALL", $"{func.Name}_INITIALIZE");
        }
        _e.Instruction("RET");

        // 各initializer本体
        foreach (var func in initFuncs)
        {
            if (!string.IsNullOrEmpty(func.InitCode))
            {
                _e.Blank();
                _e.Label($"{func.Name}_INITIALIZE");
                foreach (var line in func.InitCode.Split('\n'))
                {
                    if (!string.IsNullOrWhiteSpace(line))
                        _e.Raw(line);
                }
            }
        }
    }

    /// <summary>
    /// RUNTIME_INIT 対象の関数集合を返す。plan があれば plan 経由 (shared promoted を
    /// 含む)、ない場合は従来の使用済み集合。
    /// </summary>
    private List<RuntimeFunction> GetInitFunctions()
    {
        if (_runtimeManager == null) return new List<RuntimeFunction>();
        if (_runtimePlan != null)
            return _runtimePlan.GetMainInitFunctions().ToList();
        return _runtimeManager.GetUsedFunctions().ToList();
    }

    /// <summary>
    /// RUNTIME_INITが必要かどうか
    /// </summary>
    private bool HasRuntimeInitializers()
    {
        if (_runtimeManager == null) return false;
        // plan があれば plan 経由で判定 (shared promoted 関数の InitCode も含む)
        if (_runtimePlan != null)
            return _runtimePlan.GetMainInitFunctions().Any();
        return _runtimeManager.GetUsedFunctions().Any(f => !string.IsNullOrEmpty(f.InitCode));
    }

    /// <summary>
    /// PR-B2: User function cross-reference セクションを emit する。
    ///
    /// - Exports セクション: 自分が定義する SLANG 関数を `; FUNC <name>` 形式で列挙
    ///   (driver は ここから export set を抽出して全 sym union 衝突を回避)
    /// - Imports セクション: 自分が呼ぶ他 target の SLANG 関数を `; EXTERN <name>` 形式
    ///   (driver はここを起点に prelink Pass 1/3 で extern を $0000 → 実アドレス
    ///   に解決する)
    ///
    /// runtime 関数 / local label / private symbol は対象外 (= driver の export
    /// 集合に入らないので名前衝突も起きない)。
    /// </summary>
    /// <param name="overlayIndex">main を emit 中なら null、overlay i を emit 中なら i</param>
    private void EmitFunctionCrossRefs(int? overlayIndex)
    {
        // 自分が定義する関数 + 自分が呼んだ関数 (per-target) を取り出す
        IEnumerable<string> myFunctions;
        HashSet<string>? myCalled;
        if (overlayIndex.HasValue)
        {
            var overlay = _module.Overlays[overlayIndex.Value];
            myFunctions = overlay.Functions.Select(f => f.Name);
            myCalled = _overlayCalledFunctions != null
                && _overlayCalledFunctions.TryGetValue(overlayIndex.Value, out var oc)
                ? oc : null;
        }
        else
        {
            myFunctions = _module.Functions.Select(f => f.Name);
            myCalled = _mainCalledFunctions;
        }

        // === Exported User Functions === (常に出す、空でも driver が認識できるよう)
        var exports = myFunctions.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (exports.Count > 0)
        {
            _e.Blank();
            _e.Comment("=== Exported User Functions ===");
            foreach (var name in exports)
                _e.Raw($"; FUNC {name}");
        }

        // 「他 target の関数 → どこに定義されているか」マップを作る (Imports 用)
        if (myCalled == null) return;
        var otherFunctionsByLocation = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (overlayIndex.HasValue)
        {
            // overlay の場合: main + 他 overlay が定義する関数を imports 候補に
            foreach (var f in _module.Functions)
                otherFunctionsByLocation[f.Name] = "main";
            foreach (var ov in _module.Overlays)
            {
                if (ov.Index == overlayIndex.Value) continue;
                foreach (var f in ov.Functions)
                    otherFunctionsByLocation[f.Name] = $"overlay {ov.Index}";
            }
        }
        else
        {
            // main の場合: 全 overlay が定義する関数を imports 候補に
            foreach (var ov in _module.Overlays)
                foreach (var f in ov.Functions)
                    otherFunctionsByLocation[f.Name] = $"overlay {ov.Index}";
        }

        // === User Function References ===
        var imports = myCalled
            .Where(name => otherFunctionsByLocation.ContainsKey(name))
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .ToList();
        if (imports.Count > 0)
        {
            _e.Blank();
            _e.Comment("=== User Function References ===");
            foreach (var name in imports)
                _e.Raw($"; EXTERN {name}  ; defined in {otherFunctionsByLocation[name]}");
        }
    }

    // システムレジスタワーク変数の定義（旧実装準拠の順序）
    // _AF は 3 バイト: [F, A, 0]。^A (_A = _AF + 1) を語で読み書きしても上位は 3 バイト目に当たり、
    // ^A が A だけになる (A の後ろが _CARRY だと、^A に CARRY が混ざり、^A への代入で ^CARRY が壊れる)。
    // 3 バイト目はプログラムのはじめに 0 で、GETREG が 0 に書き直す (^A へ代入した値の上位バイトを、次の GETREG の後に残さない)。
    private static readonly (string Label, int Size)[] SystemRegisterWorks =
    {
        ("_BC", 2), ("_DE", 2), ("_HL", 2), ("_IX", 2), ("_IY", 2),
        ("_AF", 3), ("_CARRY", 2), ("_ZERO", 2), ("_SP", 2),
    };

    /// <summary>
    /// __WORK__集約レイアウトの出力
    /// </summary>
    private void EmitWorkArea()
    {
        _e.Blank();
        _e.Comment("; Variables (works)");

        // WORK指定時は別ORGを出力
        if (_module.WorkAddress.HasValue)
        {
            _e.Instruction("ORG", $"${_module.WorkAddress.Value:X4}");
            _e.Blank();
        }

        _e.Label("__WORK__");
        int workOffset = 0;

        // ROM環境: InitArray(初期値付き配列)を__WORK__先頭に連続配置
        if (IsCodeReadonly)
        {
            foreach (var gv in _module.GlobalVars.Where(v => v.StorageKind == VarStorageKind.InitArray && !v.FixedAddress.HasValue && v.FixedAddressLabel == null))
            {
                _e.Raw($"{gv.AsmLabel} EQU (__WORK__ + {workOffset})");
                workOffset += gv.ByteSize;
            }
        }

        // Bss変数（固定アドレスなし、初期値なし）→ EQU
        foreach (var gv in _module.GlobalVars.Where(v => !v.FixedAddress.HasValue && v.FixedAddressLabel == null && v.StorageKind == VarStorageKind.Bss))
        {
            _e.Raw($"{gv.AsmLabel} EQU (__WORK__ + {workOffset})");
            workOffset += gv.ByteSize;
        }

        // 3. システムレジスタワーク（_BC, _DE, _HL, _IX, _IY, _AF, _CARRY, _ZERO, _SP）
        int afOffset = 0;
        foreach (var (label, size) in SystemRegisterWorks)
        {
            if (label == "_AF") afOffset = workOffset;
            _e.Raw($"{label} EQU (__WORK__ + {workOffset})");
            workOffset += size;
        }
        // _A = _AF + 1 (エイリアス。上位バイトは _AF の 3 バイト目)
        _e.Raw($"_A EQU (_AF + 1)");

        // 4. ランタイムworks変数（アライン対応: 2プール方式）
        // アラインなしブロック → __WORK__ + offset (従来通り)
        // アライン付きブロック → __WORK_ALIGNED_<N>__ + offset (EQU仮想ベース)
        if (_runtimeManager != null)
        {
            // Step 1: 旧実装互換のラベル単位dedupe（フラット化）
            // plan があれば main resident + inline 両方の @works を集約 (shared promoted
            // 関数の作業変数も main __WORK__ に確保することを保証)。
            var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var flatItems = new List<(string Label, int Size, string? LibName, int Alignment)>();
            var worksSourceFuncs = _runtimePlan != null
                ? _runtimePlan.GetMainAllocatedWorksFunctions()
                : _runtimeManager.GetUsedFunctions();

            foreach (var func in worksSourceFuncs)
            {
                if (func.Works == null || func.Works.Count == 0) continue;
                foreach (var (label, size) in func.Works)
                {
                    if (seenLabels.Add(label))
                        flatItems.Add((label, size, func.LibName, func.WorksAlignment));
                }
            }

            // Step 2: LibName + Alignment でグループ化してブロックに
            var blocks = new List<WorkAreaPacker.PlacedBlock>();
            WorkAreaPacker.PlacedBlock? currentBlock = null;
            foreach (var (label, size, libName, alignment) in flatItems)
            {
                if (currentBlock == null
                    || currentBlock.LibName != libName
                    || currentBlock.Alignment != alignment)
                {
                    currentBlock = new WorkAreaPacker.PlacedBlock
                    {
                        LibName = libName,
                        Alignment = alignment,
                    };
                    blocks.Add(currentBlock);
                }
                currentBlock.Items.Add((label, size));
            }

            // Step 3: アラインなし/アライン付きに分離
            // __IYWORK は __WORK__ 側専用ブロック（相対配置の align 256 で十分、
            // ld h, label >> 8 型の絶対ページアライン依存はない）
            var unalignedBlocks = blocks.Where(b => b.Alignment <= 1).ToList();
            var alignedBlocks = blocks.Where(b => b.Alignment > 1).ToList();

            // __IYWORK をアラインなし側に追加
            unalignedBlocks.Add(new WorkAreaPacker.PlacedBlock
            {
                Items = new List<(string, int)> { ("__IYWORK", 256) },
                Alignment = 256,
            });

            // @works_align の 2 の冪バリデーション
            if (_diagnostics != null)
            {
                foreach (int align in alignedBlocks.Select(b => b.Alignment).Distinct())
                {
                    if ((align & (align - 1)) != 0)
                        _diagnostics.Error($"@works_align {align} must be a power of 2", default);
                }
                if (_diagnostics.HasErrors) return;
            }

            // Step 4a: __WORK__ 側 (アラインなしブロック + __IYWORK) を配置
            var packer1 = new WorkAreaPacker();
            var (placed1, totalSize1) = packer1.Pack(unalignedBlocks, workOffset);
            EmitWorksEqu(placed1, "__WORK__");
            workOffset = totalSize1;

            // Step 4b: アライン付きブロック → EQU 仮想ベース方式で絶対アライン
            if (alignedBlocks.Count > 0)
            {
                // 降順ソート: 大きいアライン値を先に配置してパディング削減
                var sortedGroups = alignedBlocks
                    .GroupBy(b => b.Alignment)
                    .OrderByDescending(g => g.Key)
                    .ToList();

                string prevEnd = $"__WORK__ + {workOffset}";

                foreach (var alignGroup in sortedGroups)
                {
                    int align = alignGroup.Key;
                    string alignedBase = $"__WORK_ALIGNED_{align}__";
                    int mask = ~(align - 1) & 0xFFFF;

                    // 仮想ベース EQU: ビットマスクで切り上げ
                    _e.Raw($"{alignedBase} EQU (({prevEnd} + ${align - 1:X4}) & ${mask:X4})");

                    // このグループ内のブロックを baseOffset=0 で配置
                    var groupBlocks = alignGroup.ToList();
                    var packer2 = new WorkAreaPacker();
                    var (placed2, totalSize2) = packer2.Pack(groupBlocks, baseOffset: 0);
                    EmitWorksEqu(placed2, alignedBase);

                    prevEnd = $"{alignedBase} + {totalSize2}";
                }

                // WORKEND: アライン付き領域の終端
                _e.Raw($"WORKEND EQU ({prevEnd})");
                _e.Blank();
                _e.Raw($"__WORKEND__ EQU ({prevEnd})");
            }
            else
            {
                // アライン付きブロックなし → 従来通り
                _e.Raw($"WORKEND EQU (__WORK__ + {workOffset})");
                _e.Blank();
                _e.Raw($"__WORKEND__ EQU (__WORK__ + {workOffset})");
            }
        }
        else
        {
            // ランタイムなし → __IYWORKだけ配置
            _e.Raw($"__IYWORK EQU (__WORK__ + {workOffset})");
            workOffset += 256;

            _e.Raw($"WORKEND EQU (__WORK__ + {workOffset})");
            _e.Blank();
            _e.Raw($"__WORKEND__ EQU (__WORK__ + {workOffset})");
        }
    }

    /// <summary>
    /// WorkAreaPacker の配置結果を EQU として出力する。
    /// workRef は __WORK__ または __WORK_ALIGNED_N__ のようなベースラベル名。
    /// </summary>
    private void EmitWorksEqu(List<WorkAreaPacker.PlacedBlock> placed, string workRef)
    {
        string? currentNs = null;
        foreach (var block in placed)
        {
            // namespace切替
            if (block.LibName != currentNs)
            {
                if (block.LibName != null)
                    _e.Raw($"[{block.LibName}]");
                else if (currentNs != null)
                    _e.Raw("[NAME_SPACE_DEFAULT]");
                currentNs = block.LibName;
            }
            var actualRef = currentNs != null ? $"NAME_SPACE_DEFAULT.{workRef}" : workRef;

            // ブロック内の各変数をEQU出力
            int itemOffset = block.Offset;
            foreach (var (label, size) in block.Items)
            {
                _e.Raw($"{label} EQU ({actualRef} + {itemOffset})");
                itemOffset += size;
            }
        }
        if (currentNs != null)
            _e.Raw("[NAME_SPACE_DEFAULT]");
    }

    private void EmitStringData(string text)
    {
        // StringEncoderで統一的にShift-JIS変換 (" と \ はバイトで出す)
        var dbArgs = StringEncoder.ToAsmDbArgs(text, _diagnostics);
        _e.Raw($"\tDB\t{dbArgs},0");
    }

    private void EmitGlobalData(IrInstruction inst)
    {
        switch (inst.Op)
        {
            case IrOp.Comment:
                _e.Comment(inst.Dest.Name ?? "");
                break;
            case IrOp.StoreVar:
                // Global variable initialization - we'll handle this differently
                // For now, emit as a comment
                _e.Comment($"global init: {inst.Dest.Name} = {inst.Src1}");
                break;
            default:
                _e.Comment($"global: {inst}");
                break;
        }
    }

    private void EmitFunction(IrFunction func)
    {
        _currentFunction = func;
        _e.Label(func.Name);

        // レジスタ直接ロード最適化付きスタックマシン:
        //
        // 二項演算 BinOp(t_dest, t_src1, t_src2) で、
        // t_src1 と t_src2 の生成命令が両方とも「単純ロード」(LoadVar/LoadConst/LoadLocal/LoadAddr)
        // の場合、PUSH/POP を省いて直接 HL/DE にロードする。
        //
        // 例: Z = X + Y
        //   最適化前: LD HL,(X) → PUSH HL → LD HL,(Y) → POP DE → EX → ADD
        //   最適化後: LD HL,(X) → LD DE,(Y) → ADD HL,DE
        //
        // 複雑な部分式はスタック経由のまま。

        var insts = func.Instructions;

        // Pass 1: 各tempの生成命令マップと、直接ロード最適化対象の特定
        var tempDef = new Dictionary<int, int>();
        for (int i = 0; i < insts.Count; i++)
        {
            if (insts[i].Dest.Kind == IrOperandKind.Temp)
                tempDef[insts[i].Dest.TempIndex] = i;
        }

        // 直接ロード最適化: 二項演算の両src が単純ロードなら、
        // 元のLoad命令をスキップし、演算時にHL/DEに直接ロードする
        var skipEmit = new HashSet<int>();
        var directBinaryOps = new HashSet<int>(); // 両src単純ロード
        var halfDirectOps = new HashSet<int>();  // src2のみ単純ロード
        var reverseHalfDirectOps = new HashSet<int>(); // src1のみ単純ロード（可換演算のみ）

        // 直接ロードにできるのは、その値を読む命令が 1 つだけのとき。ほかでも読む値 (式の値としての代入
        // C = (A = 5) + X の 5、?: の側の値など) のロードを飛ばすと、もう一方の読み手が値を受け取れない
        var readCount = new Dictionary<int, int>();
        foreach (var r in insts)
            foreach (var t in ReadTemps(r))
                readCount[t] = readCount.GetValueOrDefault(t) + 1;
        bool Sole(bool simple, IrOperand src) => simple && readCount.GetValueOrDefault(src.TempIndex) == 1;

        for (int i = 0; i < insts.Count; i++)
        {
            var inst = insts[i];
            if (IsBinaryOp(inst.Op)
                && inst.Src1.Kind == IrOperandKind.Temp
                && inst.Src2.Kind == IrOperandKind.Temp
                && tempDef.TryGetValue(inst.Src1.TempIndex, out int s1)
                && tempDef.TryGetValue(inst.Src2.TempIndex, out int s2))
            {
                if (Sole(IsSimpleLoad(insts[s1]), inst.Src1) && Sole(IsSimpleLoad(insts[s2]), inst.Src2))
                {
                    // 両方単純ロード → HL/DE直接ロード
                    skipEmit.Add(s1);
                    skipEmit.Add(s2);
                    directBinaryOps.Add(i);
                }
                else if (Sole(IsSimpleLoad(insts[s2]), inst.Src2) && !Sole(IsSimpleLoad(insts[s1]), inst.Src1))
                {
                    // src2のみ単純ロード → src1はHLに残っている、src2をDE直接ロード
                    skipEmit.Add(s2);
                    halfDirectOps.Add(i);
                }
                else if (Sole(IsSimpleLoad(insts[s1]), inst.Src1) && !Sole(IsSimpleLoad(insts[s2]), inst.Src2)
                         && IsCommutativeOp(inst.Op))
                {
                    // src1のみ単純ロード + 可換演算 → src2がHL、src1をDE直接ロード
                    // PUSH/POP回避: src1はskip、演算時にDE直接ロード
                    skipEmit.Add(s1);
                    reverseHalfDirectOps.Add(i);
                }
                // FLOAT版: src2が単純FLOATロード → CDE直接ロード (PUSH/POP回避)
                else if (inst.DataSize == 3 && Sole(IsSimpleFloatLoad(insts[s2]), inst.Src2) && !Sole(IsSimpleFloatLoad(insts[s1]), inst.Src1))
                {
                    skipEmit.Add(s2);
                    halfDirectOps.Add(i);
                }
                // FLOAT版: src1が単純FLOATロード + 可換演算(Add/Mul) → 左右入替でCDE直接ロード
                else if (inst.DataSize == 3 && Sole(IsSimpleFloatLoad(insts[s1]), inst.Src1) && !Sole(IsSimpleFloatLoad(insts[s2]), inst.Src2)
                         && IsCommutativeOp(inst.Op))
                {
                    skipEmit.Add(s1);
                    reverseHalfDirectOps.Add(i);
                }
            }
        }

        // 比較+JumpIfZero融合: CmpXx → JumpIfZero を直接条件分岐に変換
        // CmpEq t5 t3 t4 → JumpIfZero label t5 を
        // SBC HL,DE → JP NZ,label に融合（0/1変換不要）
        var fusedCompareJumps = new Dictionary<int, int>(); // compareIdx → jumpIdx
        for (int i = 0; i < insts.Count - 1; i++)
        {
            if (IsCompareOp(insts[i].Op) && insts[i].Dest.Kind == IrOperandKind.Temp)
            {
                int cmpTemp = insts[i].Dest.TempIndex;
                // 次の命令(skipを飛ばして)がJumpIfZero/JumpIfNonZeroでこのtempを参照するか
                for (int j = i + 1; j < insts.Count; j++)
                {
                    if (skipEmit.Contains(j)) continue;
                    if ((insts[j].Op == IrOp.JumpIfZero || insts[j].Op == IrOp.JumpIfNonZero)
                        && insts[j].Src1.Kind == IrOperandKind.Temp
                        && insts[j].Src1.TempIndex == cmpTemp)
                    {
                        fusedCompareJumps[i] = j;
                        skipEmit.Add(j);
                        break;
                    }
                    // このtempが他で使われるなら融合不可
                    if (UsesTemp(insts[j], cmpTemp)) break;
                }
            }
        }

        // IndirStore/MemStore の値を直接DEロード: PUSH/POP回避
        // パターン: LoadConst/LoadVar t_val → ... → IndirStore addr, t_val
        // t_valのPUSHを省き、ストア直前にDE直接ロード
        var indirStoreDirectValue = new Dictionary<int, int>(); // storeIdx → valueDefIdx
        for (int i = 0; i < insts.Count; i++)
        {
            var inst = insts[i];
            if ((inst.Op is IrOp.IndirStore or IrOp.MemStore)
                && inst.Src1.Kind == IrOperandKind.Temp
                && tempDef.TryGetValue(inst.Src1.TempIndex, out int valDefIdx))
            {
                var valDef = insts[valDefIdx];
                if (IsSimpleLoad(valDef) && !skipEmit.Contains(valDefIdx))
                {
                    // 値tempがこのストア以外で使われないか確認
                    int valTemp = inst.Src1.TempIndex;
                    bool onlyUsedHere = true;
                    for (int j = 0; j < insts.Count; j++)
                    {
                        if (j == i || j == valDefIdx) continue; // ストア自身と定義命令は除外
                        if (skipEmit.Contains(j)) continue;
                        if (UsesTemp(insts[j], valTemp)) { onlyUsedHere = false; break; }
                    }
                    if (onlyUsedHere)
                    {
                        indirStoreDirectValue[i] = valDefIdx;
                        skipEmit.Add(valDefIdx);
                    }
                }
            }
        }

        // StoreLocal即値最適化: LoadConst → StoreLocal で定数を直接(IY+d),imm
        var storeLocalDirectConst = new Dictionary<int, int>(); // storeIdx → constDefIdx
        for (int i = 0; i < insts.Count; i++)
        {
            var inst = insts[i];
            if (inst.Op == IrOp.StoreLocal
                && inst.Src1.Kind == IrOperandKind.Temp
                && tempDef.TryGetValue(inst.Src1.TempIndex, out int cDefIdx))
            {
                var cDef = insts[cDefIdx];
                if (cDef.Op == IrOp.LoadConst && cDef.Src1.Kind == IrOperandKind.Immediate
                    && !skipEmit.Contains(cDefIdx))
                {
                    int valTemp = inst.Src1.TempIndex;
                    bool onlyUsedHere = true;
                    for (int j = 0; j < insts.Count; j++)
                    {
                        if (j == i || j == cDefIdx) continue;
                        if (UsesTemp(insts[j], valTemp)) { onlyUsedHere = false; break; }
                    }
                    if (onlyUsedHere)
                    {
                        storeLocalDirectConst[i] = cDefIdx;
                        skipEmit.Add(cDefIdx);
                    }
                }
            }
        }

        // MACHINE呼び出し直接レジスタロード最適化（2パス方式）
        // パス1: 候補検出（skipEmit未変更）
        var machineDirectCandidates = new Dictionary<int, (List<int> argDefs, List<int> pushIdxs)>();
        for (int i = 0; i < insts.Count; i++)
        {
            var inst = insts[i];
            if (inst.Op != IrOp.Call || inst.Src2.Kind != IrOperandKind.Immediate || inst.ArgSizes != null) continue;
            int argCount = (int)inst.Src2.ImmediateValue;
            if (argCount < 1 || argCount > 3) continue;

            var argDefs = new List<int>();
            var pushIdxs = new List<int>();
            int pos = i - 1;
            bool allSimple = true;
            for (int a = argCount - 1; a >= 0; a--)
            {
                while (pos >= 0 && skipEmit.Contains(pos)) pos--;
                if (pos < 0 || insts[pos].Op != IrOp.PushArg) { allSimple = false; break; }
                pushIdxs.Insert(0, pos);
                pos--;

                while (pos >= 0 && skipEmit.Contains(pos)) pos--;
                if (pos < 0 || !IsSimpleLoad(insts[pos])) { allSimple = false; break; }

                // tempが対応PushArg以外で使われていないか確認
                int loadTemp = insts[pos].Dest.TempIndex;
                bool onlyUsedByPush = true;
                for (int j = 0; j < insts.Count; j++)
                {
                    if (j == pos || j == pushIdxs[0]) continue; // defと対応PushArgは除外
                    if (UsesTemp(insts[j], loadTemp)) { onlyUsedByPush = false; break; }
                }
                if (!onlyUsedByPush) { allSimple = false; break; }

                argDefs.Insert(0, pos);
                pos--;
            }
            if (allSimple && argDefs.Count == argCount)
                machineDirectCandidates[i] = (argDefs, pushIdxs);
        }

        // パス2: 確定した候補のみskipEmitに追加
        var machineDirectArgs = new Dictionary<int, List<int>>();
        foreach (var (callIdx, (argDefs, pushIdxs)) in machineDirectCandidates)
        {
            machineDirectArgs[callIdx] = argDefs;
            foreach (var idx in argDefs) skipEmit.Add(idx);
            foreach (var idx in pushIdxs) skipEmit.Add(idx);
        }

        // NeedsPushAfterで参照するためフィールドにセット
        _currentDirectBinaryOps = directBinaryOps;
        _currentHalfDirectOps = halfDirectOps;
        _currentReverseHalfDirectOps = reverseHalfDirectOps;
        _currentIndirStoreDirectValue = indirStoreDirectValue;
        _currentSkipEmit = skipEmit;

        // Pass 2: 出力
        for (int i = 0; i < insts.Count; i++)
        {
            if (skipEmit.Contains(i)) continue;

            var inst = insts[i];

            if (directBinaryOps.Contains(i) && inst.DataSize != 3)
            {
                var s1 = insts[tempDef[inst.Src1.TempIndex]];
                var s2 = insts[tempDef[inst.Src2.TempIndex]];

                // 融合比較+ジャンプ: 比較してフラグから直接分岐
                if (fusedCompareJumps.TryGetValue(i, out int jumpIdx))
                {
                    var jumpInst = insts[jumpIdx];
                    var label = jumpInst.Dest.Name!;
                    bool jumpOnTrue = jumpInst.Op == IrOp.JumpIfNonZero;
                    EmitInstruction(s1);
                    EmitLoadToDE(s2);
                    EmitFusedCompareJump(inst, label, jumpOnTrue);
                    continue;
                }

                // 定数同士の二項演算: コンパイル時計算
                if (s1.Op == IrOp.LoadConst && s2.Op == IrOp.LoadConst
                    && s1.Src1.Kind == IrOperandKind.Immediate && s2.Src1.Kind == IrOperandKind.Immediate)
                {
                    int v1 = (int)(s1.Src1.ImmediateValue & 0xFFFF);
                    int v2 = (int)(s2.Src1.ImmediateValue & 0xFFFF);
                    int? result = inst.Op switch
                    {
                        IrOp.Add => (v1 + v2) & 0xFFFF,
                        IrOp.Sub => (v1 - v2) & 0xFFFF,
                        IrOp.Mul or IrOp.SMul => (v1 * v2) & 0xFFFF,
                        IrOp.And => v1 & v2,
                        IrOp.Or => v1 | v2,
                        IrOp.Xor => v1 ^ v2,
                        IrOp.Shl => (v1 << (v2 & 15)) & 0xFFFF,   // 回数は実行時 (LSHIFTHLDE) と同じく下 4 ビット
                        IrOp.Shr => v1 >> (v2 & 15),
                        _ => null,
                    };
                    if (result.HasValue)
                    {
                        _e.Instruction("LD", $"HL,${result.Value:X4}");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                }

                // LoadAddr + LoadConst のAdd → LD HL,label+offset (コンパイル時アドレス計算)
                if (inst.Op == IrOp.Add)
                {
                    IrInstruction? addrInst = null, constInst = null;
                    if (s1.Op == IrOp.LoadAddr && s2.Op == IrOp.LoadConst && s2.Src1.Kind == IrOperandKind.Immediate)
                    { addrInst = s1; constInst = s2; }
                    else if (s2.Op == IrOp.LoadAddr && s1.Op == IrOp.LoadConst && s1.Src1.Kind == IrOperandKind.Immediate)
                    { addrInst = s2; constInst = s1; }

                    if (addrInst != null && constInst != null)
                    {
                        int offset = (int)(constInst.Src1.ImmediateValue & 0xFFFF);
                        var label = AsmLabel(addrInst.Src1.Name!);
                        if (offset == 0)
                            _e.Instruction("LD", $"HL,{label}");
                        else
                            _e.Instruction("LD", $"HL,{label}+{offset}");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                }

                // 同一オペランドのAdd → ADD HL,HL (×2パターン)
                if (inst.Op == IrOp.Add && inst.Src1.TempIndex == inst.Src2.TempIndex)
                {
                    EmitInstruction(s1);
                    _e.Instruction("ADD", "HL,HL");
                    if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                        _e.Instruction("PUSH", "HL");
                    continue;
                }

                // 同一変数のAdd → LD HL + ADD HL,HL (両方同じ変数)
                if (inst.Op == IrOp.Add
                    && s1.Op == s2.Op && s1.Op is IrOp.LoadVar or IrOp.LoadLocal or IrOp.LoadConst
                    && s1.Src1.Equals(s2.Src1))
                {
                    EmitInstruction(s1);
                    _e.Instruction("ADD", "HL,HL");
                    if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                        _e.Instruction("PUSH", "HL");
                    continue;
                }

                // INC/DEC最適化: x+1 → INC HL, x-1 → DEC HL
                if ((inst.Op == IrOp.Add || inst.Op == IrOp.Sub)
                    && s2.Op == IrOp.LoadConst && s2.Src1.Kind == IrOperandKind.Immediate)
                {
                    int constVal = (int)(s2.Src1.ImmediateValue & 0xFFFF);
                    if (constVal == 0) // +0/-0 は何もしない
                    {
                        EmitInstruction(s1);
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                    if (constVal == 1)
                    {
                        EmitInstruction(s1);
                        _e.Instruction(inst.Op == IrOp.Add ? "INC" : "DEC", "HL");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                    if (constVal == 2)
                    {
                        EmitInstruction(s1);
                        _e.Instruction(inst.Op == IrOp.Add ? "INC" : "DEC", "HL");
                        _e.Instruction(inst.Op == IrOp.Add ? "INC" : "DEC", "HL");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                }

                // 定数乗算最適化（旧コンパイラ互換）
                if (inst.Op == IrOp.Mul
                    && s2.Op == IrOp.LoadConst && s2.Src1.Kind == IrOperandKind.Immediate)
                {
                    int cv = (int)(s2.Src1.ImmediateValue & 0xFFFF);
                    if (cv == 0) { _e.Instruction("LD", "HL,$0000"); }
                    else if (cv == 1) { EmitInstruction(s1); }
                    else if (EmitConstMul(cv, () => EmitInstruction(s1)))
                    { /* handled */ }
                    else goto noConstMul;
                    if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                        _e.Instruction("PUSH", "HL");
                    continue;
                    noConstMul:;
                }

                // 定数MOD最適化: 2のべき乗 → AND (n-1)
                if (inst.Op == IrOp.Mod
                    && s2.Op == IrOp.LoadConst && s2.Src1.Kind == IrOperandKind.Immediate)
                {
                    int cv = (int)(s2.Src1.ImmediateValue & 0xFFFF);
                    if (cv > 0 && (cv & (cv - 1)) == 0)
                    {
                        EmitInstruction(s1);
                        _e.Instruction("LD", $"DE,${cv - 1:X4}");
                        CallRuntime("ANDHLDE");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                }

                // 通常の直接ロード最適化
                EmitInstruction(s1);
                // 同一変数/定数: LD D,H; LD E,L で1バイト節約（WORD変数のみ）
                if (s1.Op == s2.Op && s1.DataSize == 2
                    && s1.Op is IrOp.LoadVar or IrOp.LoadConst or IrOp.LoadLocal
                    && s1.Src1.Kind == s2.Src1.Kind
                    && ((s1.Src1.Kind == IrOperandKind.Label && s1.Src1.Name == s2.Src1.Name)
                        || (s1.Src1.Kind == IrOperandKind.Immediate && s1.Src1.ImmediateValue == s2.Src1.ImmediateValue)))
                {
                    _e.Instruction("LD", "D,H");
                    _e.Instruction("LD", "E,L");
                }
                else
                    EmitLoadToDE(s2);
                EmitBinaryDirect(inst);
                if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                    _e.Instruction("PUSH", "HL");
                continue;
            }

            // src2のみ単純ロード: src1の結果がHL、src2をDE直接ロード
            if (halfDirectOps.Contains(i) && inst.DataSize != 3)
            {
                var s2Inst = insts[tempDef[inst.Src2.TempIndex]];

                if (fusedCompareJumps.TryGetValue(i, out int hJumpIdx))
                {
                    var jumpInst = insts[hJumpIdx];
                    bool jumpOnTrue = jumpInst.Op == IrOp.JumpIfNonZero;
                    EmitLoadToDE(s2Inst);
                    EmitFusedCompareJump(inst, jumpInst.Dest.Name!, jumpOnTrue);
                    continue;
                }

                // 定数加減算最適化
                if ((inst.Op == IrOp.Add || inst.Op == IrOp.Sub)
                    && s2Inst.Op == IrOp.LoadConst && s2Inst.Src1.Kind == IrOperandKind.Immediate)
                {
                    int cv = (int)(s2Inst.Src1.ImmediateValue & 0xFFFF);
                    if (cv == 0) // +0/-0 は何もしない
                    {
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                    if (cv == 1)
                    {
                        _e.Instruction(inst.Op == IrOp.Add ? "INC" : "DEC", "HL");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                    if (cv == 2)
                    {
                        _e.Instruction(inst.Op == IrOp.Add ? "INC" : "DEC", "HL");
                        _e.Instruction(inst.Op == IrOp.Add ? "INC" : "DEC", "HL");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                }

                // 定数乗算最適化（halfDirect経路）
                if (inst.Op == IrOp.Mul
                    && s2Inst.Op == IrOp.LoadConst && s2Inst.Src1.Kind == IrOperandKind.Immediate)
                {
                    int cv = (int)(s2Inst.Src1.ImmediateValue & 0xFFFF);
                    if (cv == 0) { _e.Instruction("LD", "HL,$0000"); }
                    else if (cv == 1) { /* HLそのまま */ }
                    else if (EmitConstMul(cv)) { /* handled */ }
                    else goto noHalfConstMul;
                    if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                        _e.Instruction("PUSH", "HL");
                    continue;
                    noHalfConstMul:;
                }

                // 定数MOD最適化（halfDirect経路）
                if (inst.Op == IrOp.Mod
                    && s2Inst.Op == IrOp.LoadConst && s2Inst.Src1.Kind == IrOperandKind.Immediate)
                {
                    int cv = (int)(s2Inst.Src1.ImmediateValue & 0xFFFF);
                    if (cv > 0 && (cv & (cv - 1)) == 0)
                    {
                        _e.Instruction("LD", $"DE,${cv - 1:X4}");
                        CallRuntime("ANDHLDE");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                }

                EmitLoadToDE(s2Inst);
                EmitBinaryDirect(inst);
                if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                    _e.Instruction("PUSH", "HL");
                continue;
            }

            // FLOAT halfDirectOps: src1がAHLに残っている、src2をCDEに直接ロード
            if (halfDirectOps.Contains(i) && inst.DataSize == 3)
            {
                var s2Inst = insts[tempDef[inst.Src2.TempIndex]];

                // 融合比較ジャンプ: CmpXx + JumpIfZero/NonZero → 直接条件ジャンプ
                if (fusedCompareJumps.TryGetValue(i, out int fhJumpIdx))
                {
                    var jumpInst = insts[fhJumpIdx];
                    bool jumpOnTrue = jumpInst.Op == IrOp.JumpIfNonZero;
                    EmitFloatSrc2ToCDE(s2Inst);
                    EmitFusedCompareJump(inst, jumpInst.Dest.Name!, jumpOnTrue);
                    continue;
                }

                EmitFloatSrc2ToCDE(s2Inst);
                EmitBinaryDirect(inst);
                if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                    EmitPushValue(PushSize(inst));
                continue;
            }

            // FLOAT reverseHalfDirectOps: src2がAHLに残っている、src1をCDEに直接ロード（可換演算のみ: Add/Mul/CmpEq/CmpNeq）
            if (reverseHalfDirectOps.Contains(i) && inst.DataSize == 3)
            {
                var s1Inst = insts[tempDef[inst.Src1.TempIndex]];

                // 融合比較ジャンプ: CmpXx + JumpIfZero/NonZero → 直接条件ジャンプ
                if (fusedCompareJumps.TryGetValue(i, out int frJumpIdx))
                {
                    var jumpInst = insts[frJumpIdx];
                    bool jumpOnTrue = jumpInst.Op == IrOp.JumpIfNonZero;
                    EmitFloatSrc2ToCDE(s1Inst);
                    EmitFusedCompareJump(inst, jumpInst.Dest.Name!, jumpOnTrue);
                    continue;
                }

                EmitFloatSrc2ToCDE(s1Inst);
                EmitBinaryDirect(inst);
                if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                    EmitPushValue(PushSize(inst));
                continue;
            }

            // src1のみ単純ロード（可換演算）: src2結果がHL、src1をDE直接ロード
            if (reverseHalfDirectOps.Contains(i) && inst.DataSize != 3)
            {
                var s1Inst = insts[tempDef[inst.Src1.TempIndex]];

                // 融合比較+ジャンプ（reverseHalfDirect経路）
                if (fusedCompareJumps.TryGetValue(i, out int rJumpIdx))
                {
                    var jumpInst = insts[rJumpIdx];
                    bool jumpOnTrue = jumpInst.Op == IrOp.JumpIfNonZero;
                    EmitLoadToDE(s1Inst);
                    EmitFusedCompareJump(inst, jumpInst.Dest.Name!, jumpOnTrue);
                    continue;
                }

                // 定数加算最適化（reverseHalfDirect経路: src1が定数）
                if ((inst.Op == IrOp.Add)
                    && s1Inst.Op == IrOp.LoadConst && s1Inst.Src1.Kind == IrOperandKind.Immediate)
                {
                    int cv = (int)(s1Inst.Src1.ImmediateValue & 0xFFFF);
                    if (cv == 0) // +0 は何もしない
                    {
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                    if (cv == 1)
                    {
                        _e.Instruction("INC", "HL");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                    if (cv == 2)
                    {
                        _e.Instruction("INC", "HL");
                        _e.Instruction("INC", "HL");
                        if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                            _e.Instruction("PUSH", "HL");
                        continue;
                    }
                }

                // 定数乗算最適化（reverseHalfDirect経路: src1が定数）
                if (inst.Op == IrOp.Mul
                    && s1Inst.Op == IrOp.LoadConst && s1Inst.Src1.Kind == IrOperandKind.Immediate)
                {
                    int cv = (int)(s1Inst.Src1.ImmediateValue & 0xFFFF);
                    if (cv == 0) { _e.Instruction("LD", "HL,$0000"); }
                    else if (cv == 1) { /* HLそのまま */ }
                    else if (EmitConstMul(cv)) { /* handled */ }
                    else goto noReverseConstMul;
                    if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                        _e.Instruction("PUSH", "HL");
                    continue;
                    noReverseConstMul:;
                }

                EmitLoadToDE(s1Inst);
                EmitBinaryDirect(inst);
                if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                    _e.Instruction("PUSH", "HL");
                continue;
            }

            // 非直接ロードだが融合比較ジャンプの場合
            if (fusedCompareJumps.TryGetValue(i, out int jumpIdx2))
            {
                var jumpInst = insts[jumpIdx2];
                var label = jumpInst.Dest.Name!;
                bool jumpOnTrue = jumpInst.Op == IrOp.JumpIfNonZero;
                if (inst.DataSize == 3)
                {
                    // FLOAT: EmitPopToDE で AHL/CDE セットアップ
                    EmitPopToDE(inst.DataSize);
                }
                else
                {
                    // 整数: POP DE → EX DE,HL
                    _e.Instruction("POP", "DE");
                    _e.Instruction("EX", "DE,HL");
                }
                EmitFusedCompareJump(inst, label, jumpOnTrue);
                continue;
            }

            // IndirStore/MemStore 直接値ロード最適化
            if (indirStoreDirectValue.TryGetValue(i, out int valDefIdx2))
            {
                bool isByte = inst.DataSize == 1;
                // HL = address (既に計算済み)
                EmitLoadToDE(insts[valDefIdx2]);
                if (isByte)
                    _e.Instruction("LD", "(HL),E");
                else
                {
                    _e.Instruction("LD", "(HL),E");
                    _e.Instruction("INC", "HL");
                    _e.Instruction("LD", "(HL),D");
                }
                continue;
            }

            // MACHINE呼び出し直接レジスタロード最適化
            if (machineDirectArgs.TryGetValue(i, out var argDefIdxs))
            {
                int argCount = (int)inst.Src2.ImmediateValue;
                // arg1 → HL
                EmitLoadToHL(insts[argDefIdxs[0]]);
                if (argCount >= 2)
                    EmitLoadToDE(insts[argDefIdxs[1]]);
                if (argCount >= 3)
                    EmitLoadToBC(insts[argDefIdxs[2]]);
                // callLabel解決（EmitCallと同じロジック）
                var funcName = inst.Src1.Name ?? inst.Src1.ToString();
                _calledFunctions.Add(funcName);
                var isRuntimeOrExpr = _runtimeManager?.Functions.ContainsKey(funcName) == true
                    || funcName.Contains('+') || funcName.Contains('-');
                var callLabel = isRuntimeOrExpr ? QualifyAsmExpr(funcName) : funcName;
                _e.Instruction("CALL", callLabel);

                // 戻り値のPUSH判定
                if (inst.Dest.Kind == IrOperandKind.Temp && NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                    EmitPushValue(PushSize(inst));
                continue;
            }

            // 書いた値を式の値として使う: 直前のメモリへの書き込みは値を DE (FLOAT は A:DE) に残し、HL は番地なので
            // HL に戻す。StoreVar・StoreLocal・PortOut の後は、値はもう HL にある
            if (inst.Op == IrOp.StoredValue)
            {
                var prev = PreviousEmitted(insts, i);
                if (prev?.Op is IrOp.IndirStore or IrOp.ArrayStore or IrOp.MemStore)
                    _e.Instruction("EX", "DE,HL");
                if (NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                    EmitPushValue(PushSize(inst));
                continue;
            }

            // StoreLocal即値最適化: LD (IY+d),imm 直接ストア
            if (storeLocalDirectConst.TryGetValue(i, out int constDefIdx))
            {
                int offset = (int)inst.Dest.ImmediateValue;
                int val = (int)(insts[constDefIdx].Src1.ImmediateValue & 0xFFFF);
                if (inst.DataSize == 1)
                {
                    _e.Instruction("LD", $"(IY+${offset:X2}),${val & 0xFF:X2}");
                }
                else
                {
                    _e.Instruction("LD", $"(IY+${offset:X2}),${val & 0xFF:X2}");
                    _e.Instruction("LD", $"(IY+${offset + 1:X2}),${(val >> 8) & 0xFF:X2}");
                }
                continue;
            }

            EmitInstruction(inst);

            // PUSH挿入判定
            if (inst.Dest.Kind == IrOperandKind.Temp && !skipEmit.Contains(i))
            {
                if (NeedsPushAfter(insts, i, inst.Dest.TempIndex))
                    EmitPushValue(PushSize(inst));
            }

        }
        _currentFunction = null;
    }

    /// <summary>i の直前に出す命令 (飛ばす命令は除く)</summary>
    private IrInstruction? PreviousEmitted(List<IrInstruction> insts, int i)
    {
        for (int j = i - 1; j >= 0; j--)
            if (!_currentSkipEmit.Contains(j)) return insts[j];
        return null;
    }

    /// <summary>命令が読む temp (同じ temp は 1 回)。書き込み・出力の Dest は番地、Return・PushArg の Dest は値</summary>
    private static IEnumerable<int> ReadTemps(IrInstruction inst)
    {
        var set = new HashSet<int>();
        if (inst.Src1.Kind == IrOperandKind.Temp) set.Add(inst.Src1.TempIndex);
        if (inst.Src2.Kind == IrOperandKind.Temp) set.Add(inst.Src2.TempIndex);
        if (inst.Dest.Kind == IrOperandKind.Temp && DestIsRead(inst.Op)) set.Add(inst.Dest.TempIndex);
        if (inst.ImplicitSrc.Kind == IrOperandKind.Temp) set.Add(inst.ImplicitSrc.TempIndex);
        return set;
    }

    private static bool DestIsRead(IrOp op) => op is IrOp.IndirStore or IrOp.MemStore or IrOp.ArrayStore
        or IrOp.PortOut or IrOp.Return or IrOp.PushArg;

    /// <summary>単純ロード命令かどうか（整数用、FLOATは対象外）</summary>
    private static bool IsSimpleLoad(IrInstruction inst) =>
        inst.DataSize != 3 && inst.Op is
        IrOp.LoadVar or IrOp.LoadConst or IrOp.LoadLocal or IrOp.LoadAddr;

    /// <summary>FLOAT単純ロード命令かどうか（LoadFloatConst/LoadVar dataSize:3）</summary>
    /// <remarks>LoadLocal(ローカルFLOAT)は対象外。IY+offsetの3バイトアクセスが複雑なため。</remarks>
    private static bool IsSimpleFloatLoad(IrInstruction inst) =>
        inst.DataSize == 3 && inst.Op is IrOp.LoadFloatConst or IrOp.LoadVar;

    /// <summary>ロード命令をDEレジスタ版で出力</summary>
    private void EmitLoadToDE(IrInstruction inst)
    {
        switch (inst.Op)
        {
            case IrOp.LoadConst:
                if (inst.Src1.Kind == IrOperandKind.AsmString)
                    _e.Instruction("LD", "DE,0 ; string placeholder");
                else
                {
                    int val = (int)(inst.Src1.ImmediateValue & 0xFFFF);
                    _e.Instruction("LD", $"DE,${val:X4}");
                }
                break;
            case IrOp.LoadVar:
                if (inst.DataSize == 1)
                {
                    _e.Instruction("LD", $"A,({AsmLabel(inst.Src1.Name!)})");
                    _e.Instruction("LD", "E,A");
                    _e.Instruction("LD", "D,$00");
                }
                else
                    _e.Instruction("LD", $"DE,({AsmLabel(inst.Src1.Name!)})");
                break;
            case IrOp.LoadLocal:
                int offset = (int)inst.Src1.ImmediateValue;
                if (inst.DataSize == 1)
                {
                    _e.Instruction("LD", $"E,(IY+${offset:X2})");
                    _e.Instruction("LD", "D,$00");
                }
                else
                {
                    _e.Instruction("LD", $"E,(IY+${offset:X2})");
                    _e.Instruction("LD", $"D,(IY+${offset + 1:X2})");
                }
                break;
            case IrOp.LoadAddr:
            {
                var addrName = inst.Src1.Kind == IrOperandKind.Symbol ? AsmLabel(inst.Src1.Name!) : inst.Src1.Name!;
                _e.Instruction("LD", $"DE,{addrName}");
                break;
            }
        }
    }

    /// <summary>ロード命令をHLレジスタ版で出力（MACHINE引数用、BYTE時も16bit即値）</summary>
    private void EmitLoadToHL(IrInstruction inst)
    {
        switch (inst.Op)
        {
            case IrOp.LoadConst:
            {
                int val = (int)(inst.Src1.ImmediateValue & 0xFFFF);
                _e.Instruction("LD", $"HL,${val:X4}");
                break;
            }
            case IrOp.LoadVar:
                if (inst.DataSize == 1)
                {
                    _e.Instruction("LD", $"A,({AsmLabel(inst.Src1.Name!)})");
                    _e.Instruction("LD", "L,A");
                    _e.Instruction("LD", "H,$00");
                }
                else
                    _e.Instruction("LD", $"HL,({AsmLabel(inst.Src1.Name!)})");
                break;
            case IrOp.LoadLocal:
            {
                int offset = (int)inst.Src1.ImmediateValue;
                if (inst.DataSize == 1)
                {
                    _e.Instruction("LD", $"L,(IY+${offset:X2})");
                    _e.Instruction("LD", "H,$00");
                }
                else
                {
                    _e.Instruction("LD", $"L,(IY+${offset:X2})");
                    _e.Instruction("LD", $"H,(IY+${offset + 1:X2})");
                }
                break;
            }
            case IrOp.LoadAddr:
            {
                var addrName = inst.Src1.Kind == IrOperandKind.Symbol ? AsmLabel(inst.Src1.Name!) : inst.Src1.Name!;
                _e.Instruction("LD", $"HL,{addrName}");
                break;
            }
            case IrOp.LoadFloatConst:
            {
                int hlVal = (int)(inst.Src1.ImmediateValue & 0xFFFF);
                int aVal = (int)(inst.Src2.ImmediateValue & 0xFF);
                _e.Instruction("LD", $"HL,${hlVal:X4}");
                _e.Instruction("LD", $"A,${aVal:X2}");
                break;
            }
        }
    }

    /// <summary>ロード命令をBCレジスタ版で出力（MACHINE引数用）</summary>
    private void EmitLoadToBC(IrInstruction inst)
    {
        switch (inst.Op)
        {
            case IrOp.LoadConst:
            {
                int val = (int)(inst.Src1.ImmediateValue & 0xFFFF);
                _e.Instruction("LD", $"BC,${val:X4}");
                break;
            }
            case IrOp.LoadVar:
                if (inst.DataSize == 1)
                {
                    _e.Instruction("LD", $"A,({AsmLabel(inst.Src1.Name!)})");
                    _e.Instruction("LD", "C,A");
                    _e.Instruction("LD", "B,$00");
                }
                else
                    _e.Instruction("LD", $"BC,({AsmLabel(inst.Src1.Name!)})");
                break;
            case IrOp.LoadLocal:
            {
                int offset = (int)inst.Src1.ImmediateValue;
                if (inst.DataSize == 1)
                {
                    _e.Instruction("LD", $"C,(IY+${offset:X2})");
                    _e.Instruction("LD", "B,$00");
                }
                else
                {
                    _e.Instruction("LD", $"C,(IY+${offset:X2})");
                    _e.Instruction("LD", $"B,(IY+${offset + 1:X2})");
                }
                break;
            }
            case IrOp.LoadAddr:
            {
                var addrName = inst.Src1.Kind == IrOperandKind.Symbol ? AsmLabel(inst.Src1.Name!) : inst.Src1.Name!;
                _e.Instruction("LD", $"BC,{addrName}");
                break;
            }
        }
    }

    /// <summary>
    /// 比較+分岐の融合: 比較結果を0/1にせず、フラグから直接JP。
    /// HL=src1, DE=src2 がセット済み。JumpIfZero→条件が偽なら分岐。
    /// </summary>
    /// <summary>
    /// 比較+ジャンプ融合。HL=src1, DE=src2セット済み。
    /// jumpOnTrue=false (JumpIfZero): 条件偽でlabelへジャンプ
    /// jumpOnTrue=true (JumpIfNonZero): 条件真でlabelへジャンプ
    /// </summary>
    /// <summary>定数乗算をインラインで生成。HLに値がある前提。対応外ならfalse。</summary>
    private bool EmitConstMul(int constVal, Action? emitSrc = null)
    {
        switch (constVal)
        {
            case 2:
                emitSrc?.Invoke();
                _e.Instruction("ADD", "HL,HL");
                return true;
            case 3:
                emitSrc?.Invoke();
                _e.Instruction("LD", "D,H"); _e.Instruction("LD", "E,L");
                _e.Instruction("ADD", "HL,HL");
                _e.Instruction("ADD", "HL,DE");
                return true;
            case 4:
                emitSrc?.Invoke();
                _e.Instruction("ADD", "HL,HL"); _e.Instruction("ADD", "HL,HL");
                return true;
            case 5:
                emitSrc?.Invoke();
                _e.Instruction("LD", "D,H"); _e.Instruction("LD", "E,L");
                _e.Instruction("ADD", "HL,HL"); _e.Instruction("ADD", "HL,HL");
                _e.Instruction("ADD", "HL,DE");
                return true;
            case 6:
                emitSrc?.Invoke();
                _e.Instruction("ADD", "HL,HL");
                _e.Instruction("LD", "D,H"); _e.Instruction("LD", "E,L");
                _e.Instruction("ADD", "HL,HL");
                _e.Instruction("ADD", "HL,DE");
                return true;
            case 8:
                emitSrc?.Invoke();
                _e.Instruction("ADD", "HL,HL"); _e.Instruction("ADD", "HL,HL"); _e.Instruction("ADD", "HL,HL");
                return true;
            default:
                return false;
        }
    }

    private void EmitFusedCompareJump(IrInstruction cmpInst, string label, bool jumpOnTrue = false)
    {
        // FLOAT比較: f24cmpを呼んでフラグから直接JP
        // f24cmp: C=AHL<CDE, Z=AHL==CDE, NC=AHL>=CDE
        if (cmpInst.DataSize == 3)
        {
            CallRuntime("f24cmp");
            switch (cmpInst.Op)
            {
                case IrOp.CmpEq:
                    _e.Instruction("JP", $"{(jumpOnTrue ? "Z" : "NZ")},{label}");
                    break;
                case IrOp.CmpNeq:
                    _e.Instruction("JP", $"{(jumpOnTrue ? "NZ" : "Z")},{label}");
                    break;
                case IrOp.CmpLt: // AHL < CDE → C flag
                    _e.Instruction("JP", $"{(jumpOnTrue ? "C" : "NC")},{label}");
                    break;
                case IrOp.CmpGe: // AHL >= CDE → NC flag
                    _e.Instruction("JP", $"{(jumpOnTrue ? "NC" : "C")},{label}");
                    break;
                case IrOp.CmpGt: // AHL > CDE → NC and NZ
                    if (jumpOnTrue)
                    {
                        // trueで飛ぶ: C(less)ならスキップ、Z(equal)ならスキップ、残り(greater)で飛ぶ
                        var skipGt = $"_SC{_genLabelCount++}";
                        _e.Instruction("JP", $"C,{skipGt}");
                        _e.Instruction("JP", $"NZ,{label}");
                        _e.Label(skipGt);
                    }
                    else
                    {
                        // falseで飛ぶ: C(less)で飛ぶ、Z(equal)で飛ぶ
                        _e.Instruction("JP", $"C,{label}");
                        _e.Instruction("JP", $"Z,{label}");
                    }
                    break;
                case IrOp.CmpLe: // AHL <= CDE → C or Z
                    if (jumpOnTrue)
                    {
                        // trueで飛ぶ: C(less)で飛ぶ、Z(equal)で飛ぶ
                        _e.Instruction("JP", $"C,{label}");
                        _e.Instruction("JP", $"Z,{label}");
                    }
                    else
                    {
                        // falseで飛ぶ: C(less)ならスキップ、Z(equal)ならスキップ、残り(greater)で飛ぶ
                        var skipLe = $"_SC{_genLabelCount++}";
                        _e.Instruction("JP", $"C,{skipLe}");
                        _e.Instruction("JP", $"NZ,{label}");
                        _e.Label(skipLe);
                    }
                    break;
                default:
                    // 未対応: 値化にフォールバック
                    EmitBinaryDirect(cmpInst);
                    _e.Instruction("LD", "A,H");
                    _e.Instruction("OR", "L");
                    _e.Instruction("JP", $"{(jumpOnTrue ? "NZ" : "Z")},{label}");
                    break;
            }
            return;
        }

        // jumpOnTrue=false: CmpEq→「等しくなければ飛ぶ」= JP NZ
        // jumpOnTrue=true:  CmpEq→「等しければ飛ぶ」= JP Z
        switch (cmpInst.Op)
        {
            case IrOp.CmpEq:
                _e.Instruction("OR", "A");
                _e.Instruction("SBC", "HL,DE");
                _e.Instruction("JP", $"{(jumpOnTrue ? "Z" : "NZ")},{label}");
                break;
            case IrOp.CmpNeq:
                _e.Instruction("OR", "A");
                _e.Instruction("SBC", "HL,DE");
                _e.Instruction("JP", $"{(jumpOnTrue ? "NZ" : "Z")},{label}");
                break;
            case IrOp.CmpLt:
                _e.Instruction("OR", "A");
                _e.Instruction("SBC", "HL,DE");
                _e.Instruction("JP", $"{(jumpOnTrue ? "C" : "NC")},{label}");
                break;
            case IrOp.CmpGe:
                _e.Instruction("OR", "A");
                _e.Instruction("SBC", "HL,DE");
                _e.Instruction("JP", $"{(jumpOnTrue ? "NC" : "C")},{label}");
                break;
            case IrOp.CmpGt:
                // src1 > src2 → EX DE,HL; SBC HL,DE
                _e.Instruction("EX", "DE,HL");
                _e.Instruction("OR", "A");
                _e.Instruction("SBC", "HL,DE");
                _e.Instruction("JP", $"{(jumpOnTrue ? "C" : "NC")},{label}");
                break;
            case IrOp.CmpLe:
                // src1 <= src2 → EX DE,HL; SBC HL,DE
                _e.Instruction("EX", "DE,HL");
                _e.Instruction("OR", "A");
                _e.Instruction("SBC", "HL,DE");
                _e.Instruction("JP", $"{(jumpOnTrue ? "NC" : "C")},{label}");
                break;

            // 符号付き比較
            case IrOp.CmpSLt:
                EmitSignedFusedJump(label, lessThan: true, jumpOnTrue);
                break;
            case IrOp.CmpSGe:
                EmitSignedFusedJump(label, lessThan: false, jumpOnTrue);
                break;
            case IrOp.CmpSGt:
                _e.Instruction("EX", "DE,HL");
                EmitSignedFusedJump(label, lessThan: true, jumpOnTrue);
                break;
            case IrOp.CmpSLe:
                _e.Instruction("EX", "DE,HL");
                EmitSignedFusedJump(label, lessThan: false, jumpOnTrue);
                break;

            default:
                EmitBinaryDirect(cmpInst);
                _e.Instruction("LD", "A,H");
                _e.Instruction("OR", "L");
                _e.Instruction("JP", $"{(jumpOnTrue ? "NZ" : "Z")},{label}");
                break;
        }
    }

    /// <summary>
    /// 符号付き比較+ジャンプ融合。HL=src1, DE=src2セット済み。
    /// lessThan=true: src1 &lt; src2でなければlabelへ（CmpSLt + JumpIfZero）
    /// lessThan=false: src1 &gt;= src2でなければlabelへ（CmpSGe + JumpIfZero）
    /// </summary>
    /// <summary>
    /// 符号付き比較+ジャンプ融合。
    /// jumpOnTrue=false: 条件偽でlabelへ / jumpOnTrue=true: 条件真でlabelへ
    /// </summary>
    private void EmitSignedFusedJump(string label, bool lessThan, bool jumpOnTrue = false)
    {
        // jumpOnFalse(JumpIfZero): lessThan=true → HL>=DEならlabelへ
        // jumpOnTrue(JumpIfNonZero): lessThan=true → HL<DEならlabelへ
        // effectiveLessThan: 実際に「less thanでジャンプ」するかどうか
        bool jumpIfLess = lessThan == jumpOnTrue;

        var sameSign = $"_SC{_genLabelCount++}";
        _e.Instruction("LD", "A,H");
        _e.Instruction("XOR", "D");
        _e.Instruction("JP", $"P,{sameSign}");
        // 異符号: HLのbit7で判定
        _e.Instruction("BIT", "7,H");
        if (jumpIfLess)
            _e.Instruction("JP", $"NZ,{label}"); // HL負→HL<DE→jump
        else
            _e.Instruction("JP", $"Z,{label}");  // HL正→HL>=DE→jump
        var done = $"_SC{_genLabelCount++}";
        _e.Instruction("JP", done);
        _e.Label(sameSign);
        _e.Instruction("OR", "A");
        _e.Instruction("SBC", "HL,DE");
        if (jumpIfLess)
            _e.Instruction("JP", $"C,{label}");  // carry→HL<DE→jump
        else
            _e.Instruction("JP", $"NC,{label}"); // not carry→HL>=DE→jump
        _e.Label(done);
    }

    /// <summary>
    /// 二項演算をHL/DE直接で出力（POP不要）。
    /// 呼び出し時点で HL=src1, DE=src2 がセット済み。
    /// </summary>
    private void EmitBinaryDirect(IrInstruction inst)
    {
        // FLOAT判定: DataSize==3 の場合はf24ランタイムを使用
        bool isFloat = inst.DataSize == 3;

        switch (inst.Op)
        {
            // 算術
            case IrOp.Add:
                if (isFloat) CallRuntime("f24add");
                else _e.Instruction("ADD", "HL,DE");
                break;
            case IrOp.Sub:
                if (isFloat) CallRuntime("f24sub");
                else { _e.Instruction("OR", "A"); _e.Instruction("SBC", "HL,DE"); }
                break;
            case IrOp.Mul or IrOp.SMul:
                if (isFloat) CallRuntime("f24mul");
                else CallRuntime("MULHLDE");
                break;
            case IrOp.Div or IrOp.SDiv:
                if (isFloat) CallRuntime("f24div");
                else CallRuntime(inst.Op == IrOp.SDiv ? "SDIVHLDE" : "DIVHLDE");
                break;
            case IrOp.Mod: CallRuntime("MODHLDE"); break;
            case IrOp.SMod: CallRuntime("SMODHLDE"); break;

            // ビット演算
            case IrOp.And:
                _e.Instruction("LD", "A,H"); _e.Instruction("AND", "D"); _e.Instruction("LD", "H,A");
                _e.Instruction("LD", "A,L"); _e.Instruction("AND", "E"); _e.Instruction("LD", "L,A");
                break;
            case IrOp.Or:
                _e.Instruction("LD", "A,H"); _e.Instruction("OR", "D"); _e.Instruction("LD", "H,A");
                _e.Instruction("LD", "A,L"); _e.Instruction("OR", "E"); _e.Instruction("LD", "L,A");
                break;
            case IrOp.Xor:
                _e.Instruction("LD", "A,H"); _e.Instruction("XOR", "D"); _e.Instruction("LD", "H,A");
                _e.Instruction("LD", "A,L"); _e.Instruction("XOR", "E"); _e.Instruction("LD", "L,A");
                break;

            // シフト
            case IrOp.Shl: CallRuntime("LSHIFTHLDE"); break;
            case IrOp.Shr: CallRuntime("RSHIFTHLDE"); break;
            case IrOp.SShl: CallRuntime("LSHIFTHLDE"); break;
            case IrOp.SShr: CallRuntime("SRSHIFTHLDE"); break;

            // 比較
            // FLOAT: f24cmpを呼んでフラグで判定 (Z=等、C=小)
            case IrOp.CmpEq:
                if (isFloat) { CallRuntime("f24cmp"); }
                else { _e.Instruction("OR", "A"); _e.Instruction("SBC", "HL,DE"); }
                _e.Instruction("LD", "HL,$0000"); _e.Instruction("JR", "NZ,$+3"); _e.Instruction("INC", "HL");
                break;
            case IrOp.CmpNeq:
                if (isFloat) { CallRuntime("f24cmp"); }
                else { _e.Instruction("OR", "A"); _e.Instruction("SBC", "HL,DE"); }
                _e.Instruction("LD", "HL,$0000"); _e.Instruction("JR", "Z,$+3"); _e.Instruction("INC", "HL");
                break;
            case IrOp.CmpLt:
                // src1 < src2 → C=true
                if (isFloat) { CallRuntime("f24cmp"); }
                else { _e.Instruction("OR", "A"); _e.Instruction("SBC", "HL,DE"); }
                _e.Instruction("LD", "HL,$0000"); _e.Instruction("JR", "NC,$+3"); _e.Instruction("INC", "HL");
                break;
            case IrOp.CmpGe:
                // src1 >= src2 → NC=true
                if (isFloat) { CallRuntime("f24cmp"); }
                else { _e.Instruction("OR", "A"); _e.Instruction("SBC", "HL,DE"); }
                _e.Instruction("LD", "HL,$0000"); _e.Instruction("JR", "C,$+3"); _e.Instruction("INC", "HL");
                break;
            case IrOp.CmpGt:
                // src1 > src2 → swap and use C
                if (isFloat)
                {
                    _e.Instruction("EX", "DE,HL");
                    _e.Instruction("LD", "B,A"); _e.Instruction("LD", "A,C"); _e.Instruction("LD", "C,B");
                    CallRuntime("f24cmp");
                }
                else
                {
                    _e.Instruction("EX", "DE,HL"); _e.Instruction("OR", "A"); _e.Instruction("SBC", "HL,DE");
                }
                _e.Instruction("LD", "HL,$0000"); _e.Instruction("JR", "NC,$+3"); _e.Instruction("INC", "HL");
                break;
            case IrOp.CmpLe:
                // src1 <= src2 → swap and check C
                if (isFloat)
                {
                    _e.Instruction("EX", "DE,HL");
                    _e.Instruction("LD", "B,A"); _e.Instruction("LD", "A,C"); _e.Instruction("LD", "C,B");
                    CallRuntime("f24cmp");
                }
                else
                {
                    _e.Instruction("EX", "DE,HL"); _e.Instruction("OR", "A"); _e.Instruction("SBC", "HL,DE");
                }
                _e.Instruction("LD", "HL,$0000"); _e.Instruction("JR", "C,$+3"); _e.Instruction("INC", "HL");
                break;

            // 符号付き比較
            case IrOp.CmpSLt: CallRuntime("OPSLTHLDE"); break;
            case IrOp.CmpSGt: CallRuntime("OPSGTHLDE"); break;
            case IrOp.CmpSLe: CallRuntime("OPSLEHLDE"); break;
            case IrOp.CmpSGe: CallRuntime("OPSGEHLDE"); break;

            // 論理
            case IrOp.LogAnd:
                _e.Instruction("LD", "A,H"); _e.Instruction("OR", "L");
                _e.Instruction("LD", "HL,$0000"); _e.Instruction("JR", "Z,$+7");
                _e.Instruction("LD", "A,D"); _e.Instruction("OR", "E");
                _e.Instruction("JR", "Z,$+3"); _e.Instruction("INC", "HL");
                break;
            case IrOp.LogOr:
                _e.Instruction("LD", "A,H"); _e.Instruction("OR", "L");
                _e.Instruction("OR", "D"); _e.Instruction("OR", "E");
                _e.Instruction("LD", "HL,$0000"); _e.Instruction("JR", "Z,$+3"); _e.Instruction("INC", "HL");
                break;

            default:
                _e.Comment($"unsupported direct: {inst.Op}");
                break;
        }
    }

    /// <summary>
    /// destTempが後続の二項演算等のsrc1として使われ、
    /// その演算のsrc2が別のtemp（=HLを使う）場合にPUSHが必要。
    /// </summary>
    // 最適化パスの結果（NeedsPushAfterで参照）
    private HashSet<int> _currentDirectBinaryOps = new();
    private HashSet<int> _currentHalfDirectOps = new();
    private HashSet<int> _currentReverseHalfDirectOps = new();
    private Dictionary<int, int> _currentIndirStoreDirectValue = new();
    private HashSet<int> _currentSkipEmit = new();

    private bool NeedsPushAfter(List<IrInstruction> insts, int currentIdx, int destTemp)
    {
        for (int j = currentIdx + 1; j < insts.Count; j++)
        {
            if (_currentSkipEmit.Contains(j)) continue; // スキップされる命令は無視

            var next = insts[j];

            // この temp が src1 で、src2 が別の temp → PUSH 必要
            if (next.Src1.Kind == IrOperandKind.Temp && next.Src1.TempIndex == destTemp)
            {
                // directBinaryOps/halfDirectOps/reverseHalfDirectOps → 直接ロードされるのでPUSH不要
                if (_currentDirectBinaryOps.Contains(j) || _currentHalfDirectOps.Contains(j)
                    || _currentReverseHalfDirectOps.Contains(j))
                    return false;

                // 二項演算でsrc2もtempなら
                if (IsBinaryOp(next.Op) && next.Src2.Kind == IrOperandKind.Temp)
                    return true;

                // IndirStore/MemStore/PortOut: Src1=value, Dest=addr
                // addrが別tempならvalue退避が必要（ただしindirStoreDirectValueで直接ロードする場合は不要）
                if (next.Op is IrOp.IndirStore or IrOp.MemStore or IrOp.PortOut
                    && next.Dest.Kind == IrOperandKind.Temp && next.Dest.TempIndex != destTemp)
                {
                    if (_currentIndirStoreDirectValue.ContainsKey(j))
                        return false; // 直接DEロードするのでPUSH不要
                    return true;
                }

                // ArrayStore: Dest=base, Src1=value, Src2=index → 全部tempの場合PUSH要
                if (next.Op == IrOp.ArrayStore && next.Src2.Kind == IrOperandKind.Temp)
                    return true;

                // StoreVar/StoreLocal: HLの値を書き出すだけでHLを破壊しない
                // → tempがその後さらに使われるかスキャンを続行
                if (next.Op is IrOp.StoreVar or IrOp.StoreLocal)
                    continue;

                return false; // その他: 使われるが、PUSH不要
            }

            // この temp が src2 として使われる → 直前のsrc1がPUSHされるべき → ここではPUSH不要
            if (next.Src2.Kind == IrOperandKind.Temp && next.Src2.TempIndex == destTemp)
                return false;

            // Dest として使われる（上書き）→ もう使われない
            if (next.Dest.Kind == IrOperandKind.Temp && next.Dest.TempIndex == destTemp)
                return false;
        }
        return false;
    }

    private static bool IsBinaryOp(IrOp op) => op switch
    {
        IrOp.Add or IrOp.Sub or IrOp.Mul or IrOp.Div or IrOp.Mod
        or IrOp.SMul or IrOp.SDiv or IrOp.SMod
        or IrOp.And or IrOp.Or or IrOp.Xor
        or IrOp.Shl or IrOp.Shr or IrOp.SShl or IrOp.SShr
        or IrOp.CmpEq or IrOp.CmpNeq or IrOp.CmpLt or IrOp.CmpGt or IrOp.CmpLe or IrOp.CmpGe
        or IrOp.CmpSLt or IrOp.CmpSGt or IrOp.CmpSLe or IrOp.CmpSGe
        or IrOp.LogAnd or IrOp.LogOr => true,
        _ => false,
    };

    private static bool IsCommutativeOp(IrOp op) => op is
        IrOp.Add or IrOp.Mul or IrOp.SMul
        or IrOp.And or IrOp.Or or IrOp.Xor
        or IrOp.CmpEq or IrOp.CmpNeq
        or IrOp.LogAnd or IrOp.LogOr;

    private static bool IsCompareOp(IrOp op) => op is
        IrOp.CmpEq or IrOp.CmpNeq or IrOp.CmpLt or IrOp.CmpGt or IrOp.CmpLe or IrOp.CmpGe
        or IrOp.CmpSLt or IrOp.CmpSGt or IrOp.CmpSLe or IrOp.CmpSGe;

    private static bool UsesTemp(IrInstruction inst, int tempIdx)
    {
        return (inst.Src1.Kind == IrOperandKind.Temp && inst.Src1.TempIndex == tempIdx)
            || (inst.Src2.Kind == IrOperandKind.Temp && inst.Src2.TempIndex == tempIdx)
            || (inst.Dest.Kind == IrOperandKind.Temp && inst.Dest.TempIndex == tempIdx)
            // 型の変換の呼び出しは、変える値を HL で暗に読む (それを読む所とみなさないと、値のロードを飛ばしてしまう)
            || (inst.ImplicitSrc.Kind == IrOperandKind.Temp && inst.ImplicitSrc.TempIndex == tempIdx);
    }

    private void EmitInstruction(IrInstruction inst)
    {
        switch (inst.Op)
        {
            case IrOp.FuncBegin:
                EmitFuncBegin(inst);
                break;
            case IrOp.FuncEnd:
                EmitFuncEnd();
                break;

            case IrOp.LoadConst:
                EmitLoadConst(inst);
                break;
            case IrOp.LoadFloatConst:
                EmitLoadFloatConst(inst);
                break;
            case IrOp.LoadVar:
                EmitLoadVar(inst);
                break;
            case IrOp.StoreVar:
                EmitStoreVar(inst);
                break;
            case IrOp.LoadLocal:
                EmitLoadLocal(inst);
                break;
            case IrOp.StoreLocal:
                EmitStoreLocal(inst);
                break;
            case IrOp.LoadAddr:
                EmitLoadAddr(inst);
                break;

            case IrOp.Add: EmitArith(inst, "ADD"); break;
            case IrOp.Sub: EmitArith(inst, "SUB"); break;
            case IrOp.Mul: EmitMul(inst); break;
            case IrOp.Div: EmitDiv(inst, signed: false); break;
            case IrOp.Mod: EmitMod(inst, signed: false); break;
            case IrOp.SMul: EmitMul(inst); break;
            case IrOp.SDiv: EmitDiv(inst, signed: true); break;
            case IrOp.SMod: EmitMod(inst, signed: true); break;
            case IrOp.Neg: EmitNeg(inst); break;

            case IrOp.And: EmitBitwise(inst, "AND"); break;
            case IrOp.Or: EmitBitwise(inst, "OR"); break;
            case IrOp.Xor: EmitBitwise(inst, "XOR"); break;
            case IrOp.Not: EmitCpl(inst); break;
            case IrOp.Shl: EmitShift(inst, left: true); break;
            case IrOp.Shr: EmitShift(inst, left: false); break;

            case IrOp.CmpEq: EmitCompare(inst, "Z"); break;
            case IrOp.CmpNeq: EmitCompare(inst, "NZ"); break;
            case IrOp.CmpLt: EmitCompare(inst, "C"); break;
            case IrOp.CmpGe: EmitCompare(inst, "NC"); break;
            case IrOp.CmpGt: EmitCompareGt(inst); break;
            case IrOp.CmpLe: EmitCompareLe(inst); break;
            case IrOp.CmpSLt: EmitSignedCompare(inst, "LT"); break;
            case IrOp.CmpSGt: EmitSignedCompare(inst, "GT"); break;
            case IrOp.CmpSLe: EmitSignedCompare(inst, "LE"); break;
            case IrOp.CmpSGe: EmitSignedCompare(inst, "GE"); break;

            case IrOp.LogAnd: EmitLogAnd(inst); break;
            case IrOp.LogOr: EmitLogOr(inst); break;
            case IrOp.LogNot: EmitLogNot(inst); break;

            case IrOp.High: EmitHighLow(inst, high: true); break;
            case IrOp.Low: EmitHighLow(inst, high: false); break;

            case IrOp.ArrayLoad: EmitArrayLoad(inst); break;
            case IrOp.ArrayStore: EmitArrayStore(inst); break;
            case IrOp.MemLoad: EmitMemLoad(inst); break;
            case IrOp.MemStore: EmitMemStore(inst); break;
            case IrOp.IndirLoad: EmitIndirLoad(inst); break;
            case IrOp.IndirStore: EmitIndirStore(inst); break;
            case IrOp.PortIn: EmitPortIn(inst); break;
            case IrOp.PortOut: EmitPortOut(inst); break;

            case IrOp.Label:
                _e.Label(inst.Dest.Name ?? "");
                break;
            case IrOp.Jump:
                _e.Instruction("JP", inst.Dest.Name);
                break;
            case IrOp.JumpIfZero:
                // src1 has the condition value (in HL after eval)
                _e.Comment($"if {inst.Src1} == 0 goto {inst.Dest.Name}");
                _e.Instruction("LD", "A,H");
                _e.Instruction("OR", "L");
                _e.Instruction("JP", $"Z,{inst.Dest.Name}");
                break;
            case IrOp.JumpIfNonZero:
                _e.Comment($"if {inst.Src1} != 0 goto {inst.Dest.Name}");
                _e.Instruction("LD", "A,H");
                _e.Instruction("OR", "L");
                _e.Instruction("JP", $"NZ,{inst.Dest.Name}");
                break;

            case IrOp.Call:
                EmitCall(inst);
                break;
            case IrOp.Return:
                if (inst.Dest.Kind != IrOperandKind.None)
                {
                    _e.Comment(inst.DataSize == 3 ? "return value in AHL" : "return value in HL");
                }
                _e.Instruction("JP", _currentFuncExitLabel);
                break;

            case IrOp.PushArg:
                EmitPushValue(PushSize(inst));
                break;

            case IrOp.InlineAsm:
                // Dest=temp: Src1にASMコード。Dest=asm: DestにASMコード
                var asmCode = inst.Dest.Kind == IrOperandKind.Temp
                    ? inst.Src1.Name
                    : inst.Dest.Name;
                if (asmCode != null)
                {
                    _e.Raw(asmCode);
                    // InlineAsm内のCALL命令を_calledFunctionsに登録
                    foreach (var line in asmCode.Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.StartsWith("CALL\t") || trimmed.StartsWith("CALL "))
                        {
                            var funcName = trimmed[5..].Trim().Split(';')[0].Trim();
                            if (!string.IsNullOrEmpty(funcName))
                                _calledFunctions.Add(funcName);
                        }
                    }
                }
                break;

            case IrOp.Comment:
                _e.Comment(inst.Dest.Name ?? "");
                break;

            case IrOp.DefByte:
                _e.Raw($"\tDB\t${inst.Dest.ImmediateValue & 0xFF:X2}");
                break;
            case IrOp.DefWord:
                if (inst.Dest.Kind == IrOperandKind.Label)
                    _e.Raw($"\tDW\t{inst.Dest.Name}");
                else
                    _e.Raw($"\tDW\t${inst.Dest.ImmediateValue & 0xFFFF:X4}");
                break;
            case IrOp.DefString:
                if (inst.Dest.Name != null)
                {
                    var dbArgs = StringEncoder.ToAsmDbArgs(inst.Dest.Name, _diagnostics);
                    _e.Raw($"\tDB\t{dbArgs}");
                }
                break;

            case IrOp.Nop:
            case IrOp.JoinValue:   // 値は HL にある。積むかどうかは呼び出し側 (NeedsPushAfter) が決める
                break;

            default:
                _e.Comment($"TODO: {inst}");
                break;
        }
    }

    // ==== Instruction emission ====

    private void EmitFuncBegin(IrInstruction inst)
    {
        var funcName = inst.Dest.Name ?? "UNKNOWN";
        _currentFuncExitLabel = $"_{funcName}_EXIT";

        // ローカル変数のサイズ: IR生成時に計算済みの値を優先、フォールバックでStoreLocal走査
        _currentFuncLocalSize = (_currentFunction?.LocalSize > 0)
            ? _currentFunction.LocalSize
            : ComputeLocalSize(inst);

        _e.Comment($"function {funcName}");
        if (_currentFuncLocalSize > 0)
        {
            // ローカル変数あり → IY退避＆フレーム調整
            _e.Instruction("PUSH", "IY");
            _e.Instruction("LD", $"BC,${_currentFuncLocalSize:X4}");
            _e.Instruction("ADD", "IY,BC");
        }
        // LocalSize == 0: IYフレーム不要 → PUSH IY省略
        // (IY非破壊は既存runtime/MACHINE群の前提に依存)
    }

    private void EmitFuncEnd()
    {
        _e.Label(_currentFuncExitLabel);
        if (_currentFuncLocalSize > 0)
            _e.Instruction("POP", "IY");
        _e.Instruction("RET");
    }

    /// <summary>
    /// 関数内のローカル変数合計サイズを計算（StoreLocal命令のオフセットから推定）
    /// </summary>
    private int ComputeLocalSize(IrInstruction funcBeginInst)
    {
        // 現在の関数のIR命令を走査して、最小のIYオフセット（$70未満）を見つける
        if (_currentFunction == null) return 0;

        int minOffset = 0x70;
        foreach (var inst in _currentFunction.Instructions)
        {
            if (inst.Op == IrOp.StoreLocal || inst.Op == IrOp.LoadLocal)
            {
                var offset = inst.Op == IrOp.StoreLocal
                    ? (int)inst.Dest.ImmediateValue
                    : (int)inst.Src1.ImmediateValue;
                if (offset < 0x70 && offset < minOffset)
                    minOffset = offset;
            }
        }
        return 0x70 - minOffset;
    }

    // 現在処理中の関数IR
    private IrFunction? _currentFunction;

    private void EmitLoadConst(IrInstruction inst)
    {
        if (inst.Src1.Kind == IrOperandKind.AsmString)
        {
            // String constant - load address of string data
            _e.Comment($"load string {inst.Src1.Name}");
            // TODO: proper string table lookup
            _e.Instruction("LD", $"HL,0 ; string placeholder");
        }
        else
        {
            int val = (int)(inst.Src1.ImmediateValue & 0xFFFF);
            if (inst.DataSize == 1)
            {
                _e.Instruction("LD", $"A,${val & 0xFF:X2}");
            }
            else
            {
                _e.Instruction("LD", $"HL,${val:X4}");
            }
        }
    }

    /// <summary>FLOAT即値をAHLにロード</summary>
    private void EmitLoadFloatConst(IrInstruction inst)
    {
        int hlVal = (int)(inst.Src1.ImmediateValue & 0xFFFF);
        int aVal = (int)(inst.Src2.ImmediateValue & 0xFF);
        _e.Instruction("LD", $"HL,${hlVal:X4}");
        _e.Instruction("LD", $"A,${aVal:X2}");
    }

    /// <summary>
    /// FLOAT src2 を CDE にロード。src1 が AHL に生きている前提。
    /// 即値(LoadFloatConst)の場合は A を壊さず LD DE,imm / LD C,imm。
    /// メモリ(LoadVar)の場合は EX AF,AF' で A を一時退避して CDE をロード。
    /// AF' は compiler 管理下で一時退避専用に使用する。
    /// ※ ローカルFLOAT変数(LoadLocal)は対象外（IY+offset の3バイトアクセスが複雑なため）
    /// </summary>
    private void EmitFloatSrc2ToCDE(IrInstruction inst)
    {
        switch (inst.Op)
        {
            case IrOp.LoadFloatConst:
            {
                int hlVal = (int)(inst.Src1.ImmediateValue & 0xFFFF);
                int aVal = (int)(inst.Src2.ImmediateValue & 0xFF);
                _e.Instruction("LD", $"DE,${hlVal:X4}");
                _e.Instruction("LD", $"C,${aVal:X2}");
                break;
            }
            case IrOp.LoadVar:
            {
                var label = AsmLabel(inst.Src1.Name!);
                _e.Instruction("EX", "AF,AF'");
                _e.Instruction("LD", $"A,({label}+2)");
                _e.Instruction("LD", "C,A");
                _e.Instruction("LD", $"DE,({label})");
                _e.Instruction("EX", "AF,AF'");
                break;
            }
        }
    }

    /// <summary>
    /// IR命令のシンボル名をそのまま返す。
    /// IrGenerator側でResolveAsmLabel()によりAsmLabelが解決済み。
    /// </summary>
    private static string AsmLabel(string name) => name;

    private void EmitLoadVar(IrInstruction inst)
    {
        var label = AsmLabel(inst.Src1.Name!);
        if (inst.DataSize == 1)
        {
            _e.Instruction("LD", $"A,({label})");
            _e.Instruction("LD", "L,A");
            _e.Instruction("LD", "H,$00");
        }
        else
        {
            _e.Instruction("LD", $"HL,({label})");
            if (inst.DataSize == 3)
                _e.Instruction("LD", $"A,({label}+2)");
        }
    }

    private void EmitStoreVar(IrInstruction inst)
    {
        var label = AsmLabel(inst.Dest.Name!);
        if (inst.DataSize == 1)
        {
            _e.Instruction("LD", "A,L");
            _e.Instruction("LD", $"({label}),A");
        }
        else
        {
            _e.Instruction("LD", $"({label}),HL");
            if (inst.DataSize == 3)
                _e.Instruction("LD", $"({label}+2),A");
        }
    }

    private void EmitLoadLocal(IrInstruction inst)
    {
        int offset = (int)inst.Src1.ImmediateValue;
        if (inst.DataSize == 1)
        {
            _e.Instruction("LD", $"L,(IY+${offset:X2})");
            _e.Instruction("LD", "H,$00");
        }
        else
        {
            _e.Instruction("LD", $"L,(IY+${offset:X2})");
            _e.Instruction("LD", $"H,(IY+${offset + 1:X2})");
            if (inst.DataSize == 3) // FLOAT: 3バイト目
                _e.Instruction("LD", $"A,(IY+${offset + 2:X2})");
        }
    }

    private void EmitStoreLocal(IrInstruction inst)
    {
        int offset = (int)inst.Dest.ImmediateValue;
        if (inst.DataSize == 1)
        {
            // BYTE: L → (IY+offset)
            _e.Instruction("LD", $"(IY+${offset:X2}),L");
        }
        else
        {
            _e.Instruction("LD", $"(IY+${offset:X2}),L");
            _e.Instruction("LD", $"(IY+${offset + 1:X2}),H");
            if (inst.DataSize == 3) // FLOAT: 3バイト目
                _e.Instruction("LD", $"(IY+${offset + 2:X2}),A");
        }
    }

    private void EmitLoadAddr(IrInstruction inst)
    {
        var name = inst.Src1.Name!;
        // Symbol(変数名)はプレフィックス付き、Label(文字列等)はそのまま
        var label = inst.Src1.Kind == IrOperandKind.Symbol ? AsmLabel(name) : name;
        _e.Instruction("LD", $"HL,{label}");
        // ランタイムラベル参照の場合、リンク対象に追加
        if (inst.Src1.Kind == IrOperandKind.Symbol)
            _calledFunctions.Add(name);
    }

    // 二項演算: スタック上にsrc1(PUSH済み)、HLにsrc2
    // → POP DE(=src1) → EX DE,HL → HL=src1, DE=src2 → 演算

    private void EmitArith(IrInstruction inst, string op)
    {
        EmitPopToDE(inst.DataSize);
        if (inst.DataSize == 3)
            CallRuntime(op == "ADD" ? "f24add" : "f24sub");
        else if (op == "ADD")
            _e.Instruction("ADD", "HL,DE");
        else
        {
            _e.Instruction("OR", "A");
            _e.Instruction("SBC", "HL,DE");
        }
    }

    private void EmitMul(IrInstruction inst)
    {
        EmitPopToDE(inst.DataSize);
        if (inst.DataSize == 3) CallRuntime("f24mul");
        else CallRuntime("MULHLDE");
    }

    private void EmitDiv(IrInstruction inst, bool signed)
    {
        EmitPopToDE(inst.DataSize);
        if (inst.DataSize == 3) CallRuntime("f24div");
        else CallRuntime(signed ? "SDIVHLDE" : "DIVHLDE");
    }

    private void EmitMod(IrInstruction inst, bool signed)
    {
        _e.Instruction("POP", "DE");
        _e.Instruction("EX", "DE,HL");
        CallRuntime(signed ? "SMODHLDE" : "MODHLDE");
    }

    private void EmitNeg(IrInstruction inst)
    {
        if (inst.DataSize == 3)
        {
            // FLOAT (f24): 符号ビット (Aレジスタの bit7) を反転
            _e.Instruction("XOR", "$80");
            return;
        }
        // HL = -HL
        _e.Instruction("LD", "A,H");
        _e.Instruction("CPL");
        _e.Instruction("LD", "H,A");
        _e.Instruction("LD", "A,L");
        _e.Instruction("CPL");
        _e.Instruction("LD", "L,A");
        _e.Instruction("INC", "HL");
    }

    private void EmitBitwise(IrInstruction inst, string op)
    {
        // src1(stack) op src2(HL)
        _e.Instruction("POP", "DE");
        _e.Instruction("LD", "A,D");
        _e.Instruction(op, "H");
        _e.Instruction("LD", "H,A");
        _e.Instruction("LD", "A,E");
        _e.Instruction(op, "L");
        _e.Instruction("LD", "L,A");
    }

    private void EmitCpl(IrInstruction inst)
    {
        _e.Instruction("LD", "A,H");
        _e.Instruction("CPL");
        _e.Instruction("LD", "H,A");
        _e.Instruction("LD", "A,L");
        _e.Instruction("CPL");
        _e.Instruction("LD", "L,A");
    }

    private void EmitShift(IrInstruction inst, bool left)
    {
        // src1(stack)をHLに, src2(HL)をDEに → CALL SHL/SHR
        _e.Instruction("POP", "DE");
        _e.Instruction("EX", "DE,HL"); // HL=src1(被シフト値), DE=src2(シフト量)
        CallRuntime(left ? "LSHIFTHLDE" : "RSHIFTHLDE");
    }

    private static readonly Dictionary<string, string> InvertCond = new()
    {
        ["Z"] = "NZ", ["NZ"] = "Z", ["C"] = "NC", ["NC"] = "C",
    };

    private void EmitCompare(IrInstruction inst, string trueCond)
    {
        EmitPopToDE(inst.DataSize);
        if (inst.DataSize == 3)
            CallRuntime("f24cmp");
        else
        {
            _e.Instruction("OR", "A");
            _e.Instruction("SBC", "HL,DE");
        }
        _e.Instruction("LD", "HL,$0000");
        _e.Instruction("JR", $"{InvertCond[trueCond]},$+3"); // false時にINCスキップ
        _e.Instruction("INC", "HL");
    }

    private void EmitCompareGt(IrInstruction inst)
    {
        // src1 > src2 → swap and use C
        EmitPopToDE(inst.DataSize);
        // After EmitPopToDE: HL=src1, DE=src2 (for FLOAT: AHL=src1, CDE=src2)
        // Need: src2 - src1, so swap
        _e.Instruction("EX", "DE,HL");
        if (inst.DataSize == 3)
        {
            // FLOAT: swap A and C too
            _e.Instruction("LD", "B,A"); _e.Instruction("LD", "A,C"); _e.Instruction("LD", "C,B");
            CallRuntime("f24cmp");
        }
        else
        {
            _e.Instruction("OR", "A");
            _e.Instruction("SBC", "HL,DE");
        }
        _e.Instruction("LD", "HL,$0000");
        _e.Instruction("JR", "NC,$+3");
        _e.Instruction("INC", "HL");
    }

    private void EmitCompareLe(IrInstruction inst)
    {
        // src1 <= src2 → !(src1 > src2)
        EmitCompareGt(inst);
        _e.Instruction("LD", "A,L");
        _e.Instruction("XOR", "$01");
        _e.Instruction("LD", "L,A");
    }

    private static readonly Dictionary<string, string> SignedCompareRuntimeNames = new()
    {
        ["LT"] = "OPSLTHLDE",
        ["GT"] = "OPSGTHLDE",
        ["LE"] = "OPSLEHLDE",
        ["GE"] = "OPSGEHLDE",
    };

    private void EmitSignedCompare(IrInstruction inst, string kind)
    {
        _e.Instruction("POP", "DE");
        _e.Instruction("EX", "DE,HL");
        CallRuntime(SignedCompareRuntimeNames[kind]);
    }

    private void EmitLogAnd(IrInstruction inst)
    {
        // (src1 != 0) && (src2 != 0)
        // DE=src1(stack), HL=src2
        _e.Instruction("POP", "DE");
        // src1をチェック
        _e.Instruction("LD", "A,D");
        _e.Instruction("OR", "E");
        _e.Instruction("LD", "D,H");  // save src2
        _e.Instruction("LD", "E,L");
        _e.Instruction("LD", "HL,$0000");
        _e.Instruction("JR", "Z,$+7"); // src1==0 → false
        // src2をチェック
        _e.Instruction("LD", "A,D");
        _e.Instruction("OR", "E");
        _e.Instruction("JR", "Z,$+3"); // src2==0 → false
        _e.Instruction("INC", "HL");
    }

    private void EmitLogOr(IrInstruction inst)
    {
        // (src1 != 0) || (src2 != 0)
        _e.Instruction("POP", "DE");
        _e.Instruction("LD", "A,H");
        _e.Instruction("OR", "L");
        _e.Instruction("OR", "D");
        _e.Instruction("OR", "E");
        _e.Instruction("LD", "HL,$0000");
        _e.Instruction("JR", "Z,$+3");
        _e.Instruction("INC", "HL");
    }

    private void EmitLogNot(IrInstruction inst)
    {
        _e.Instruction("LD", "A,H");
        _e.Instruction("OR", "L");
        _e.Instruction("LD", "HL,$0001");
        _e.Instruction("JR", "Z,$+3");
        _e.Instruction("DEC", "HL");
    }

    private void EmitHighLow(IrInstruction inst, bool high)
    {
        if (high)
        {
            _e.Instruction("LD", "L,H");
            _e.Instruction("LD", "H,$00");
        }
        else
        {
            _e.Instruction("LD", "H,$00");
        }
    }

    // ==== Array Access Z80 Code Generation ====
    //
    // 元実装に準拠したZ80パターン:
    //   WORD配列ロード: base + index*2 → LD E,(HL) / INC HL / LD D,(HL) / EX DE,HL
    //   BYTE配列ロード: base + index*1 → LD L,(HL) / LD H,0
    //   スケーリング: ×1=nop, ×2=ADD HL,HL, ×4=ADD HL,HL×2

    private void EmitArrayLoad(IrInstruction inst)
    {
        // Src1=base(スタック上), Src2=index(HL), DataSize=要素サイズ
        bool isByte = inst.DataSize == 1;

        _e.Comment($"array load [{(isByte ? "BYTE" : "WORD")}]");
        // 現在: HL=index, スタック上にbase
        // index * scale
        if (!isByte)
            _e.Instruction("ADD", "HL,HL"); // ×2 for WORD

        // base + scaled_index
        _e.Instruction("POP", "DE");  // DE = base address
        _e.Instruction("ADD", "HL,DE"); // HL = final address

        // Dereference
        if (isByte)
        {
            _e.Instruction("LD", "L,(HL)");
            _e.Instruction("LD", "H,$00");
        }
        else
        {
            _e.Instruction("LD", "E,(HL)");
            _e.Instruction("INC", "HL");
            _e.Instruction("LD", "D,(HL)");
            _e.Instruction("EX", "DE,HL");
        }
    }

    private void EmitArrayStore(IrInstruction inst)
    {
        // Dest=base, Src1=value(HL), Src2=index
        // 呼ばれる時点: HL=index (最後に評価された値)
        // その前にvalue, baseがスタック上にある
        bool isByte = inst.DataSize == 1;

        _e.Comment($"array store [{(isByte ? "BYTE" : "WORD")}]");

        // HL=index → scale
        if (!isByte)
            _e.Instruction("ADD", "HL,HL");

        // base + scaled_index
        _e.Instruction("POP", "DE"); // DE = base
        _e.Instruction("ADD", "HL,DE"); // HL = address

        // value → store
        _e.Instruction("POP", "DE"); // DE = value
        if (isByte)
        {
            _e.Instruction("LD", "(HL),E");
        }
        else
        {
            _e.Instruction("LD", "(HL),E");
            _e.Instruction("INC", "HL");
            _e.Instruction("LD", "(HL),D");
        }
    }

    // ==== MEM/MEMW Direct Memory Access ====

    private void EmitMemLoad(IrInstruction inst)
    {
        // HL = address, DataSize = 1(MEM) or 2(MEMW)
        bool isByte = inst.DataSize == 1;

        if (isByte)
        {
            // MEM[addr]: LD L,(HL) / LD H,0
            _e.Instruction("LD", "L,(HL)");
            _e.Instruction("LD", "H,$00");
        }
        else
        {
            // MEMW[addr]: LD E,(HL) / INC HL / LD D,(HL) / EX DE,HL
            _e.Instruction("LD", "E,(HL)");
            _e.Instruction("INC", "HL");
            _e.Instruction("LD", "D,(HL)");
            _e.Instruction("EX", "DE,HL");
        }
    }

    private void EmitMemStore(IrInstruction inst)
    {
        // IR: MemStore dest=addr, src1=value
        // 実行順: value→PUSH, addr→HL, MemStore: POP DE→DE=value, HL=addr
        bool isByte = inst.DataSize == 1;

        _e.Instruction("POP", "DE"); // DE = value, HL = addr

        if (isByte)
        {
            _e.Instruction("LD", "(HL),E");
        }
        else
        {
            _e.Instruction("LD", "(HL),E");
            _e.Instruction("INC", "HL");
            _e.Instruction("LD", "(HL),D");
        }
    }

    // ==== Indirect Variable Dereference ====

    private void EmitIndirLoad(IrInstruction inst)
    {
        // HL = *HL (dataSize=1: byte, =2: word, =3: float f24→AHL)
        bool isByte = inst.DataSize == 1;
        bool isFloat = inst.DataSize == 3;
        if (isByte)
        {
            _e.Instruction("LD", "L,(HL)");
            _e.Instruction("LD", "H,$00");
        }
        else if (isFloat)
        {
            _e.Instruction("LD", "E,(HL)");
            _e.Instruction("INC", "HL");
            _e.Instruction("LD", "D,(HL)");
            _e.Instruction("INC", "HL");
            _e.Instruction("LD", "A,(HL)");
            _e.Instruction("EX", "DE,HL");
        }
        else
        {
            _e.Instruction("LD", "E,(HL)");
            _e.Instruction("INC", "HL");
            _e.Instruction("LD", "D,(HL)");
            _e.Instruction("EX", "DE,HL");
        }
    }

    private void EmitIndirStore(IrInstruction inst)
    {
        // HL=addr (最後に評価された値), スタック上にvalue
        // dataSize=3: PUSH AF + PUSH HL の順で積まれている → POP DE, POP AF の順で復元
        bool isByte = inst.DataSize == 1;
        bool isFloat = inst.DataSize == 3;
        _e.Instruction("POP", "DE");
        if (isFloat) _e.Instruction("POP", "AF");
        if (isByte)
        {
            _e.Instruction("LD", "(HL),E");
        }
        else
        {
            _e.Instruction("LD", "(HL),E");
            _e.Instruction("INC", "HL");
            _e.Instruction("LD", "(HL),D");
            if (isFloat)
            {
                _e.Instruction("INC", "HL");
                _e.Instruction("LD", "(HL),A");
            }
        }
    }

    // ==== PORT I/O ====

    private void EmitPortIn(IrInstruction inst)
    {
        // HL = port address → read from port
        bool isByte = inst.DataSize == 1;
        _e.Instruction("LD", "B,H");
        _e.Instruction("LD", "C,L");
        if (isByte)
        {
            _e.Instruction("IN", "L,(C)");
            _e.Instruction("LD", "H,$00");
        }
        else
        {
            _e.Instruction("IN", "L,(C)");
            _e.Instruction("INC", "BC");
            _e.Instruction("IN", "H,(C)");
        }
    }

    private void EmitPortOut(IrInstruction inst)
    {
        // IR: PortOut dest=addr, src1=value
        // 実行順: value→PUSH, addr→HL
        // POP DE → DE=value, HL=addr
        bool isByte = inst.DataSize == 1;
        _e.Instruction("POP", "DE"); // DE = value, HL = addr
        _e.Instruction("LD", "B,H");
        _e.Instruction("LD", "C,L"); // BC = addr (port)
        _e.Instruction("EX", "DE,HL"); // HL = value
        if (isByte)
        {
            _e.Instruction("OUT", "(C),L");
        }
        else
        {
            _e.Instruction("OUT", "(C),L");
            _e.Instruction("INC", "BC");
            _e.Instruction("OUT", "(C),H");
        }
    }

    /// <summary>FLOAT対応のPUSH: DataSize==3ならPUSH AF(上位byte)も追加</summary>
    /// <summary>
    /// 命令の結果を積む大きさ。比較の命令の大きさは辺の大きさ (FLOAT の比較は 3) だが、結果は 0/1 の整数なので 2
    /// </summary>
    private static int PushSize(IrInstruction inst) => IsCompareOp(inst.Op) ? 2 : inst.DataSize;

    private void EmitPushValue(int dataSize = 2)
    {
        if (dataSize == 3) _e.Instruction("PUSH", "AF");
        _e.Instruction("PUSH", "HL");
    }

    /// <summary>FLOAT対応のPOP: スタックからsrc1を復元し、現在のHL+Aをsrc2としてDE+Cに移動</summary>
    private void EmitPopToDE(int dataSize = 2)
    {
        if (dataSize == 3)
        {
            // src2(現在): AHL → CDE に移動
            _e.Instruction("LD", "C,A");     // src2 high → C
            _e.Instruction("EX", "DE,HL");   // src2 low → DE
            // src1: スタックから復元 → AHL
            _e.Instruction("POP", "HL");     // src1 low
            _e.Instruction("POP", "AF");     // src1 high → A (PUSHした順の逆)
        }
        else
        {
            _e.Instruction("POP", "DE");
            _e.Instruction("EX", "DE,HL");   // HL=src1, DE=src2
        }
    }

    /// <summary>ランタイム関数をCALLし、_calledFunctionsにも追加する</summary>
    private void CallRuntime(string name)
    {
        _calledFunctions.Add(name);
        _e.Instruction("CALL", QualifyAsmExpr(name));
    }

    /// <summary>ランタイム関数名を解決（エイリアス→実名、namespace修飾）</summary>
    private string QualifyRuntimeName(string name)
    {
        if (_runtimeManager != null
            && _runtimeManager.Functions.TryGetValue(name, out var func))
        {
            // エイリアス解決: BIT→RBIT
            var resolved = func.Name;
            if (func.LibName != null)
                return $"{func.LibName}.{resolved}";
            return resolved;
        }
        return name;
    }

    /// <summary>アセンブラ式文字列内のランタイムラベルをnamespace修飾・エイリアス解決する</summary>
    private string QualifyAsmExpr(string expr)
    {
        if (_runtimeManager == null) return expr;
        foreach (var func in _runtimeManager.Functions)
        {
            var name = func.Key;
            var resolved = func.Value.Name;
            // namespace修飾もエイリアス解決も不要ならスキップ
            if (func.Value.LibName == null && name == resolved) continue;
            int idx = expr.IndexOf(name, StringComparison.OrdinalIgnoreCase);
            if (idx < 0) continue;
            bool startOk = idx == 0 || !char.IsLetterOrDigit(expr[idx - 1]) && expr[idx - 1] != '_';
            bool endOk = idx + name.Length >= expr.Length
                || !char.IsLetterOrDigit(expr[idx + name.Length]) && expr[idx + name.Length] != '_';
            if (startOk && endOk)
            {
                var target = func.Value.LibName != null
                    ? $"{func.Value.LibName}.{resolved}"
                    : resolved;
                expr = expr.Substring(0, idx) + target + expr.Substring(idx + name.Length);
            }
        }
        return expr;
    }

    private void EmitCall(IrInstruction inst)
    {
        var funcName = inst.Src1.Name ?? inst.Src1.ToString();
        _calledFunctions.Add(funcName);
        // ランタイム関数またはアドレス式（SOROBAN+$14等）の場合のみalias解決・namespace修飾
        // ユーザー定義の単純関数名との衝突を避けるため、ランタイムに存在するかアドレス式かで判定
        var isRuntimeOrExpr = _runtimeManager?.Functions.ContainsKey(funcName) == true
            || funcName.Contains('+') || funcName.Contains('-');
        var callLabel = isRuntimeOrExpr ? QualifyAsmExpr(funcName) : funcName;
        int callArgMode = (int)inst.Src2.ImmediateValue;

        if (callArgMode < 0)
        {
            // ユーザー関数: POP → IY+$70〜 に逆順で格納。
            // ArgSizes が指定されていれば各引数のサイズ(2=WORD, 3=FLOAT)に応じて処理。
            // null の場合は従来通り全WORD扱い (互換性維持)。
            int userArgCount = -callArgMode;
            int[] sizes = inst.ArgSizes ?? Enumerable.Repeat(2, userArgCount).ToArray();

            // caller側の各引数格納オフセット:
            //   receiver 側は argOff_i = 0x70 - paramTotal + Σ_{j<i} sizes[j]
            //   caller 側は ADD IY,BC 前なので offset_i = 0x70 + Σ_{j<i} sizes[j]
            int[] offsets = new int[userArgCount];
            int acc = 0x70;
            for (int i = 0; i < userArgCount; i++) { offsets[i] = acc; acc += sizes[i]; }

            // スタック先頭 = 最後の引数なので後ろから POP
            for (int i = userArgCount - 1; i >= 0; i--)
            {
                int sz = sizes[i];
                int off = offsets[i];
                if (sz == 3)
                {
                    // FLOAT: PushArg は PUSH AF; PUSH HL の順 → POP HL; POP AF の順
                    _e.Instruction("POP", "HL");
                    _e.Instruction("LD", $"(IY+${off:X2}),L");
                    _e.Instruction("LD", $"(IY+${off + 1:X2}),H");
                    _e.Instruction("POP", "AF");
                    _e.Instruction("LD", $"(IY+${off + 2:X2}),A");
                }
                else  // WORD (または BYTE を WORD として扱う)
                {
                    _e.Instruction("POP", "HL");
                    _e.Instruction("LD", $"(IY+${off:X2}),L");
                    _e.Instruction("LD", $"(IY+${off + 1:X2}),H");
                }
            }
        }
        else if (callArgMode > 0)
        {
            // MACHINE関数: スタック上の引数をレジスタに移す
            // 引数はPushArgで逆順にスタックに積まれている
            // 仕様: 1個→HL, 2個→HL,DE, 3個→HL,DE,BC
            switch (callArgMode)
            {
                case 1:
                    _e.Instruction("POP", "HL");
                    break;
                case 2 when inst.ArgSizes is [3, 3]:
                    // FLOAT の引数 2 つ (FPOW・FLOGY): 積んだ順 (PUSH AF; PUSH HL) の逆に、y を CDE、x を AHL に戻す
                    _e.Instruction("POP", "DE");
                    _e.Instruction("POP", "AF");
                    _e.Instruction("LD", "C,A");
                    _e.Instruction("POP", "HL");
                    _e.Instruction("POP", "AF");
                    break;
                case 2:
                    _e.Instruction("POP", "DE");
                    _e.Instruction("POP", "HL");
                    break;
                case 3:
                    _e.Instruction("POP", "BC");
                    _e.Instruction("POP", "DE");
                    _e.Instruction("POP", "HL");
                    break;
                default:
                    // 4個以上: スタック渡し（そのまま、CALL後に復帰）
                    break;
            }
        }

        _e.Instruction("CALL", callLabel);

        // 4引数以上: calleeクリーンアップでなければcaller側でSP復帰
        if (callArgMode >= 4)
        {
            bool calleeCleanup = _runtimeManager != null
                && _runtimeManager.Functions.TryGetValue(funcName, out var rtFunc)
                && rtFunc.CalleeCleanup;
            if (!calleeCleanup)
            {
                int stackSize = callArgMode * 2;
                _e.Instruction("EX", "DE,HL");
                _e.Instruction("LD", $"HL,{stackSize}");
                _e.Instruction("ADD", "HL,SP");
                _e.Instruction("LD", "SP,HL");
                _e.Instruction("EX", "DE,HL");
            }
        }
    }
}

using System.Runtime.InteropServices;

namespace SLANGCompiler.Build;

/// <summary>
/// slangc / AILZ80ASM の実行ファイルパスを決定論的に解決する。
///
/// - cwd 基準ではなく `AppContext.BaseDirectory` を起点にする (壊れにくさ優先)
/// - 配布スクリプト (publish.sh / Makefile.dist) では `--asm` / `--slangc` を
///   明示指定して再現性を担保する想定。本クラスのフォールバックは開発時 +
///   緊急時の救済として位置付ける
/// </summary>
public class ToolResolver
{
    /// <summary>
    /// setupenv で取ってくる道具 (AILZ80ASM・ndc・HuDisk) が無いときの案内。配布 zip から入れた人と、開発の木の人の両方に向ける
    /// </summary>
    public const string SetupHint =
        "If you installed from a release zip: run setupenv in the extracted folder "
        + "(./setupenv.sh on Linux/macOS, setupenv.bat on Windows), then run install again. "
        + "In a source tree: make setup-tools.";

    private static bool IsWindows => RuntimeInformation.IsOSPlatform(OSPlatform.Windows);
    private static string ExeSuffix => IsWindows ? ".exe" : "";

    private readonly string _baseDir;

    public ToolResolver(string? baseDir = null)
    {
        _baseDir = baseDir ?? AppContext.BaseDirectory;
    }

    /// <summary>
    /// slangc 実行ファイルを解決して返す。
    /// 解決順:
    /// 1) cliOverride (--slangc 引数)
    /// 2) bundled: {baseDir}/slangc(.exe), {baseDir}/bin/slangc(.exe)
    /// 3) dev publish: repo root を辿って
    ///    src/SLANGCompiler.CLI/bin/(Release|Debug)/net10.0/&lt;RID&gt;/publish/slangc(.exe)
    ///    が見つかればそれ (= dev 環境で publish 済みの最新 slangc を PATH 上の
    ///    旧版より優先)
    /// 4) PATH 上の slangc (= 配布版を OS にインストールしたケース)
    /// どれにも無ければ FileNotFoundException (開発の木では、slangc を publish するか --slangc で指す)
    /// </summary>
    public ResolvedTool ResolveSlangc(string? cliOverride)
    {
        var name = $"slangc{ExeSuffix}";

        // 1) cliOverride / 2) bundled (PATH 検索なしバージョン)
        if (!string.IsNullOrEmpty(cliOverride) && File.Exists(cliOverride))
            return new ResolvedTool(cliOverride, ResolutionKind.DirectExe);
        var direct = Path.Combine(_baseDir, name);
        if (File.Exists(direct)) return new ResolvedTool(direct, ResolutionKind.DirectExe);
        var binDir = Path.Combine(_baseDir, "bin", name);
        if (File.Exists(binDir)) return new ResolvedTool(binDir, ResolutionKind.DirectExe);

        // 3) dev publish 物 (= dev 環境で `dotnet publish` 済みの最新 slangc)
        //    PATH 上の旧版に上書きされないよう、PATH 検索より前に挿入する
        var devPublish = LocateDevPublishedSlangc(name);
        if (devPublish != null) return new ResolvedTool(devPublish, ResolutionKind.DirectExe);

        // 4) PATH
        var onPath = FindOnPath(name);
        if (onPath != null) return new ResolvedTool(onPath, ResolutionKind.DirectExe);

        throw new FileNotFoundException(
            "slangc not found. Tried: --slangc, bundled bin, dev publish, PATH. "
            + "Specify --slangc <path>, or publish it in the source tree: "
            + "dotnet publish src/SLANGCompiler.CLI -c Release -r <rid> --self-contained true /p:PublishSingleFile=true");
    }

    /// <summary>
    /// dev 環境想定: repo root を起点に slangc の publish 物を探す。
    /// <c>src/SLANGCompiler.CLI/bin/(Release|Debug)/net10.0/&lt;RID&gt;/publish/slangc(.exe)</c>
    /// 配布物の `<root>/bin/slangc` パターンには触れない (= 通常解決順 2 が拾う想定)。
    ///
    /// **RID 選択** (Codex 指摘): 全 RID 走査で更新時刻最新を選ぶと、複数 RID 用に
    /// publish 物が並んでいる環境 (macOS で osx-arm64 + linux-x64 等) で OS の異なる
    /// バイナリを拾って exec format error になる。現在 OS の RID 候補リストを
    /// 順序付きで保持し、その範囲内でだけ「同一 RID で Release/Debug 両方ある場合は
    /// 更新時刻最新」で絞る。
    /// </summary>
    private string? LocateDevPublishedSlangc(string name)
    {
        var binRoot = LocateRepoDir("src/SLANGCompiler.CLI/bin");
        if (binRoot == null) return null;

        foreach (var rid in GetCurrentOsRidCandidates())
        {
            string? newest = null;
            DateTime newestTime = DateTime.MinValue;
            foreach (var config in new[] { "Release", "Debug" })
            {
                var candidate = Path.Combine(binRoot, config, "net10.0", rid, "publish", name);
                if (!File.Exists(candidate)) continue;
                var t = File.GetLastWriteTimeUtc(candidate);
                if (t > newestTime)
                {
                    newest = candidate;
                    newestTime = t;
                }
            }
            if (newest != null) return newest;
        }
        return null;
    }

    /// <summary>
    /// 現在 OS で実行可能な RID の候補リストを優先順で返す。
    /// 1 番目は `OS-arch` の正確一致、2 番目以降は同 OS の他 arch (= Rosetta 等の
    /// 互換実行を想定)。OS が違うものは含めない。
    /// </summary>
    private static IReadOnlyList<string> GetCurrentOsRidCandidates()
    {
        var archStr = RuntimeInformation.OSArchitecture switch
        {
            Architecture.X64   => "x64",
            Architecture.Arm64 => "arm64",
            Architecture.X86   => "x86",
            var other          => other.ToString().ToLowerInvariant(),
        };

        string[] family;
        string osPrefix;
        if (OperatingSystem.IsMacOS())
        {
            osPrefix = "osx";
            family = new[] { "osx-arm64", "osx-x64" };
        }
        else if (OperatingSystem.IsLinux())
        {
            osPrefix = "linux";
            family = new[] { "linux-x64", "linux-arm64", "linux-musl-x64" };
        }
        else if (OperatingSystem.IsWindows())
        {
            osPrefix = "win";
            family = new[] { "win-x64", "win-arm64", "win-x86" };
        }
        else
        {
            return Array.Empty<string>();
        }

        var primary = $"{osPrefix}-{archStr}";
        var ordered = new List<string> { primary };
        foreach (var rid in family)
            if (rid != primary) ordered.Add(rid);
        return ordered;
    }

    /// <summary>
    /// ROM ディスクの道具 (DISK ROM Lite・似非DOS) の置き場 (romdisk/)。$SLANG_ROMDISK_DIR → {baseDir}/tools/romdisk →
    /// {baseDir}/../tools/romdisk → install dir (tools/romdisk) → repo root の tools/romdisk。どれも無ければ、最初の候補を返す
    /// (中身が無ければ RomDiskBuilder.LoadTools が「SLANG に入っている物なので入れ直す」の文で止める)
    /// </summary>
    public string ResolveRomDiskDir()
    {
        var env = Environment.GetEnvironmentVariable("SLANG_ROMDISK_DIR");
        if (!string.IsNullOrEmpty(env)) return env;
        var candidates = new List<string> { Path.Combine(_baseDir, "tools", "romdisk"), Path.Combine(_baseDir, "..", "tools", "romdisk") };
        candidates.AddRange(GetInstallToolDirs().Select(d => Path.Combine(d, "romdisk")));
        foreach (var c in candidates)
            if (File.Exists(Path.Combine(c, "dosformsx.dsk"))) return Path.GetFullPath(c);
        return LocateRepoDir(Path.Combine("tools", "romdisk")) ?? Path.GetFullPath(candidates[0]);
    }

    /// <summary>repo root を辿って指定相対ディレクトリを探す (LocateRepoFile の dir 版)</summary>
    private string? LocateRepoDir(string relPath)
    {
        var dir = new DirectoryInfo(_baseDir);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relPath);
            if (Directory.Exists(candidate)) return candidate;
        }
        return null;
    }

    /// <summary>
    /// AILZ80ASM 実行ファイルを解決。
    /// 解決順:
    /// 1) cliOverride (--asm)
    /// 2) AILZ80ASM_PATH 環境変数
    /// 3) PATH 上の AILZ80ASM
    /// 4) {baseDir}/tools/AILZ80ASM(.exe)
    /// 5) repo root 基準 tools/AILZ80ASM(.exe) (dev fallback)
    /// </summary>
    public ResolvedTool ResolveAilz80Asm(string? cliOverride)
    {
        if (!string.IsNullOrEmpty(cliOverride) && File.Exists(cliOverride))
            return new ResolvedTool(cliOverride, ResolutionKind.DirectExe);

        var envPath = Environment.GetEnvironmentVariable("AILZ80ASM_PATH");
        if (!string.IsNullOrEmpty(envPath) && File.Exists(envPath))
            return new ResolvedTool(envPath, ResolutionKind.DirectExe);

        var name = $"AILZ80ASM{ExeSuffix}";
        var onPath = FindOnPath(name);
        if (onPath != null) return new ResolvedTool(onPath, ResolutionKind.DirectExe);

        // 配布物レイアウト:
        //   <root>/bin/slangbuild       (= AppContext.BaseDirectory)
        //   <root>/tools/AILZ80ASM      (1 つ上)
        // 開発時の publish 直下レイアウト (= bin/Release/<rid>/publish/slangbuild + tools/) も
        // 念のためサポートするため両方を探す。
        var bundledSibling = Path.Combine(_baseDir, "tools", name);
        if (File.Exists(bundledSibling)) return new ResolvedTool(bundledSibling, ResolutionKind.DirectExe);
        var bundledParent = Path.Combine(_baseDir, "..", "tools", name);
        if (File.Exists(bundledParent))
            return new ResolvedTool(Path.GetFullPath(bundledParent), ResolutionKind.DirectExe);

        // install dir (~/.config/SLANG/tools/, $SLANG_HOME/tools/) — make install 後の経路
        // (Phase 2 で追加: setup-tools → install で AILZ80ASM が install dir 配下に
        //  入るが、それを slangbuild から見つけられないと「AILZ80ASM not found」エラー)
        foreach (var installDir in GetInstallToolDirs())
        {
            var p = Path.Combine(installDir, name);
            if (File.Exists(p)) return new ResolvedTool(p, ResolutionKind.DirectExe);
        }

        var repoTools = LocateRepoFile($"tools/{name}");
        if (repoTools != null) return new ResolvedTool(repoTools, ResolutionKind.DirectExe);

        throw new FileNotFoundException(
            "AILZ80ASM not found. Tried: --asm, $AILZ80ASM_PATH, PATH, bundled "
            + "{baseDir}/tools, {baseDir}/../tools, install dir tools/, and repo root. "
            + SetupHint + " Or specify --asm <path> explicitly.");
    }

    /// <summary>
    /// ndc (d88 disk image 操作ツール) を解決。`--emit disk` で必要。
    /// 解決順 (環境変数を bundled より優先 = ユーザー override が一番強い):
    /// 1) cliOverride (--ndc)
    /// 2) NDC_PATH 環境変数
    /// 3) {baseDir}/tools/ndc(.exe) (= 配布物同梱)
    /// 4) {baseDir}/../tools/ndc(.exe) (= dev publish レイアウト)
    /// 5) PATH 上の ndc
    /// 6) repo root 基準 tools/ndc(.exe) (dev fallback)
    /// </summary>
    public ResolvedTool ResolveNdc(string? cliOverride)
    {
        if (!string.IsNullOrEmpty(cliOverride) && File.Exists(cliOverride))
            return new ResolvedTool(cliOverride, ResolutionKind.DirectExe);

        var envPath = Environment.GetEnvironmentVariable("NDC_PATH");
        if (!string.IsNullOrEmpty(envPath) && File.Exists(envPath))
            return new ResolvedTool(envPath, ResolutionKind.DirectExe);

        var name = $"ndc{ExeSuffix}";

        var bundledSibling = Path.Combine(_baseDir, "tools", name);
        if (File.Exists(bundledSibling)) return new ResolvedTool(bundledSibling, ResolutionKind.DirectExe);
        var bundledParent = Path.Combine(_baseDir, "..", "tools", name);
        if (File.Exists(bundledParent))
            return new ResolvedTool(Path.GetFullPath(bundledParent), ResolutionKind.DirectExe);

        // install dir (~/.config/SLANG/tools/, $SLANG_HOME/tools/) — make install 後の経路
        foreach (var installDir in GetInstallToolDirs())
        {
            var p = Path.Combine(installDir, name);
            if (File.Exists(p)) return new ResolvedTool(p, ResolutionKind.DirectExe);
        }

        var onPath = FindOnPath(name);
        if (onPath != null) return new ResolvedTool(onPath, ResolutionKind.DirectExe);

        var repoTools = LocateRepoFile($"tools/{name}");
        if (repoTools != null) return new ResolvedTool(repoTools, ResolutionKind.DirectExe);

        throw new FileNotFoundException(
            "ndc not found. Tried: --ndc, $NDC_PATH, bundled "
            + "{baseDir}/tools, {baseDir}/../tools, install dir tools/, PATH, and repo root. "
            + SetupHint + " Or specify --ndc <path> explicitly.");
    }

    /// <summary>
    /// HuDisk (S-OS HuBASIC 系 .dsk/.d88 操作ツール) を解決。`--emit disk` の
    /// tool: hudisk 経路で必要 (sos / sosx1 等)。
    ///
    /// 配布物の HuDisk は ho-ogino/HuDisk fork (= ASCII 書き込み可能版) の
    /// .NET assembly (HuDisk.exe)。Windows では .exe を直接実行できるが
    /// Linux/macOS では mono 必須 → 後者では <see cref="ResolutionKind.MonoRun"/>
    /// として返す (= setupenv.sh も同等の前提で mono 必須チェック済)。
    ///
    /// 解決順 (ndc とほぼ同じ、bundled に install dir も含める):
    /// 1) cliOverride (--hudisk)
    /// 2) HUDISK_PATH 環境変数
    /// 3) {baseDir}/tools/HuDisk(.exe)
    /// 4) {baseDir}/../tools/HuDisk(.exe)
    /// 5) install dir (= ~/.config/SLANG/tools/HuDisk(.exe), $SLANG_HOME/tools/...)
    /// 6) PATH 上の HuDisk
    /// 7) repo root 基準 tools/HuDisk(.exe) (dev fallback)
    /// </summary>
    public ResolvedTool ResolveHudisk(string? cliOverride)
    {
        // HuDisk は Windows: 直接 .exe、Linux/macOS: mono 経由が正解。
        // 両方を見て、見つかった path を OS 判定で kind 振り分け。
        // 配布の HuDisk.exe は .NET assembly なので拡張子は OS 問わず .exe
        // (setupenv が curl で .exe を取得する)。よってここでは ".exe" 固定で探索。
        const string assemblyName = "HuDisk.exe";
        // 念のため Windows native (= 拡張子なしの HuDisk) も後方互換で探索
        var fallbackName = $"HuDisk{ExeSuffix}";

        if (!string.IsNullOrEmpty(cliOverride) && File.Exists(cliOverride))
            return MakeHudiskResolved(cliOverride);

        var envPath = Environment.GetEnvironmentVariable("HUDISK_PATH");
        if (!string.IsNullOrEmpty(envPath) && File.Exists(envPath))
            return MakeHudiskResolved(envPath);

        foreach (var name in new[] { assemblyName, fallbackName })
        {
            var bundledSibling = Path.Combine(_baseDir, "tools", name);
            if (File.Exists(bundledSibling))
                return MakeHudiskResolved(bundledSibling);
            var bundledParent = Path.Combine(_baseDir, "..", "tools", name);
            if (File.Exists(bundledParent))
                return MakeHudiskResolved(Path.GetFullPath(bundledParent));

            // install dir (~/.config/SLANG/tools/, $SLANG_HOME/tools/)
            foreach (var installDir in GetInstallToolDirs())
            {
                var p = Path.Combine(installDir, name);
                if (File.Exists(p)) return MakeHudiskResolved(p);
            }

            var onPath = FindOnPath(name);
            if (onPath != null) return MakeHudiskResolved(onPath);

            var repoTools = LocateRepoFile($"tools/{name}");
            if (repoTools != null) return MakeHudiskResolved(repoTools);
        }

        throw new FileNotFoundException(
            "HuDisk not found. Tried: --hudisk, $HUDISK_PATH, bundled "
            + "{baseDir}/tools, {baseDir}/../tools, install dir tools/, PATH, and repo root. "
            + SetupHint + " Or specify --hudisk <path> explicitly.");
    }

    /// <summary>
    /// HuDisk path を ResolvedTool に包む。.exe 拡張子を持ち non-Windows なら
    /// MonoRun 扱い (= mono &lt;exe&gt; で起動)、それ以外は DirectExe。
    /// </summary>
    private ResolvedTool MakeHudiskResolved(string hudiskPath)
    {
        var ext = Path.GetExtension(hudiskPath);
        bool isDotnetAssembly = string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase);
        if (isDotnetAssembly && !IsWindows)
        {
            // mono が無いと結局起動失敗するので、ここで早期発見させる
            var mono = FindOnPath("mono");
            if (mono == null)
                throw new FileNotFoundException(
                    $"HuDisk found at {hudiskPath} but `mono` not on PATH. "
                    + "Install mono (Linux/macOS) or specify a native HuDisk via --hudisk.");
            return new ResolvedTool(mono, ResolutionKind.MonoRun, hudiskPath);
        }
        return new ResolvedTool(hudiskPath, ResolutionKind.DirectExe);
    }

    /// <summary>
    /// udostool (Bookworm's Library 公開の汎用ディスクルーチン用 .NET assembly) を解決。
    /// `--emit disk` の tool: udostool 経路で必要 (pc88mk2sr 等)。
    ///
    /// HuDisk と同じ .NET assembly (.exe) のため、Windows は直接実行、
    /// Linux/macOS は mono 経由起動。<see cref="MakeHudiskResolved"/> と同じ
    /// MonoRun pattern。
    ///
    /// TODO (次 PR): MakeHudiskResolved / MakeUdostoolResolved の共通ロジックを
    /// MakeMonoExeResolved(string exePath, string toolNameForError) に統合する。
    ///
    /// 解決順 (ndc / HuDisk と同じ):
    /// 1) cliOverride (--udostool)
    /// 2) UDOSTOOL_PATH 環境変数
    /// 3) {baseDir}/tools/udostool.exe
    /// 4) {baseDir}/../tools/udostool.exe
    /// 5) install dir (~/.config/SLANG/tools/udostool.exe, $SLANG_HOME/tools/...)
    /// 6) PATH 上の udostool.exe
    /// 7) repo root 基準 tools/udostool.exe (dev fallback)
    /// </summary>
    public ResolvedTool ResolveUdostool(string? cliOverride)
    {
        const string assemblyName = "udostool.exe";

        if (!string.IsNullOrEmpty(cliOverride) && File.Exists(cliOverride))
            return MakeUdostoolResolved(cliOverride);

        var envPath = Environment.GetEnvironmentVariable("UDOSTOOL_PATH");
        if (!string.IsNullOrEmpty(envPath) && File.Exists(envPath))
            return MakeUdostoolResolved(envPath);

        var bundledSibling = Path.Combine(_baseDir, "tools", assemblyName);
        if (File.Exists(bundledSibling))
            return MakeUdostoolResolved(bundledSibling);
        var bundledParent = Path.Combine(_baseDir, "..", "tools", assemblyName);
        if (File.Exists(bundledParent))
            return MakeUdostoolResolved(Path.GetFullPath(bundledParent));

        foreach (var installDir in GetInstallToolDirs())
        {
            var p = Path.Combine(installDir, assemblyName);
            if (File.Exists(p)) return MakeUdostoolResolved(p);
        }

        var onPath = FindOnPath(assemblyName);
        if (onPath != null) return MakeUdostoolResolved(onPath);

        var repoTools = LocateRepoFile($"tools/{assemblyName}");
        if (repoTools != null) return MakeUdostoolResolved(repoTools);

        throw new FileNotFoundException(
            "udostool not found. Tried: --udostool, $UDOSTOOL_PATH, bundled "
            + "{baseDir}/tools, {baseDir}/../tools, install dir tools/, PATH, and repo root. "
            + "udostool.exe is shipped in tools/ — re-extract the distribution if missing, "
            + "or specify --udostool <path> explicitly.");
    }

    /// <summary>
    /// udostool path を ResolvedTool に包む。MakeHudiskResolved と同じ
    /// MonoRun pattern (= 次 PR で MakeMonoExeResolved に共通化予定)。
    /// </summary>
    private ResolvedTool MakeUdostoolResolved(string udostoolPath)
    {
        var ext = Path.GetExtension(udostoolPath);
        bool isDotnetAssembly = string.Equals(ext, ".exe", StringComparison.OrdinalIgnoreCase);
        if (isDotnetAssembly && !IsWindows)
        {
            var mono = FindOnPath("mono");
            if (mono == null)
                throw new FileNotFoundException(
                    $"udostool found at {udostoolPath} but `mono` not on PATH. "
                    + "Install mono (Linux/macOS) or specify a native udostool via --udostool.");
            return new ResolvedTool(mono, ResolutionKind.MonoRun, udostoolPath);
        }
        return new ResolvedTool(udostoolPath, ResolutionKind.DirectExe);
    }

    /// <summary>
    /// mzd88 (MZ-2500 D88 image 操作ツール、issaUt/mz2500-tools の C 実装) を解決。
    /// `--emit disk` の tool: mzd88 経路で必要 (mz25iocs 等)。
    ///
    /// mzd88 は単純な native 実行ファイル (= .NET assembly ではない) のため
    /// MonoRun 不要。<see cref="ResolveNdc"/> と同パターンで解決する。
    ///
    /// **dev 環境 vs 配布物の file 名**:
    /// - repo の tools/ には platform 別 file 名で commit (= mzd88-osx-arm64 /
    ///   mzd88-osx-x64 / mzd88-linux-x64 / mzd88-win-x64.exe)。配布時 publish.sh
    ///   が現在 OS 用の binary を選んで `mzd88(.exe)` にリネームコピーする。
    /// - 配布物環境では `tools/mzd88(.exe)` (= リネーム済) のみ存在
    /// - dev 環境では `tools/mzd88-{platform}` のみ存在 (= リネーム前)
    /// 両環境で動かすため、`mzd88(.exe)` と `mzd88-{currentRid}(.exe)` の
    /// 両方を順番に探す。
    ///
    /// 解決順 (ndc と同じ + platform suffix fallback):
    /// 1) cliOverride (--mzd88)
    /// 2) MZD88_PATH 環境変数
    /// 3) {baseDir}/tools/mzd88(.exe) → mzd88-{rid}(.exe) (= 配布物同梱 / dev)
    /// 4) {baseDir}/../tools/... (= dev publish レイアウト)
    /// 5) install dir (= ~/.config/SLANG/tools/...)
    /// 6) PATH 上の mzd88
    /// 7) repo root 基準 tools/... (dev fallback)
    /// </summary>
    public ResolvedTool ResolveMzd88(string? cliOverride)
    {
        if (!string.IsNullOrEmpty(cliOverride) && File.Exists(cliOverride))
            return new ResolvedTool(cliOverride, ResolutionKind.DirectExe);

        var envPath = Environment.GetEnvironmentVariable("MZD88_PATH");
        if (!string.IsNullOrEmpty(envPath) && File.Exists(envPath))
            return new ResolvedTool(envPath, ResolutionKind.DirectExe);

        // 候補 file 名: mzd88(.exe) と mzd88-{rid}(.exe) を順次探す。
        // 配布物 (publish.sh で rename 済) では mzd88、dev 環境では mzd88-{rid}。
        var names = GetMzd88CandidateNames();

        foreach (var name in names)
        {
            var bundledSibling = Path.Combine(_baseDir, "tools", name);
            if (File.Exists(bundledSibling)) return new ResolvedTool(bundledSibling, ResolutionKind.DirectExe);
            var bundledParent = Path.Combine(_baseDir, "..", "tools", name);
            if (File.Exists(bundledParent))
                return new ResolvedTool(Path.GetFullPath(bundledParent), ResolutionKind.DirectExe);

            // install dir (~/.config/SLANG/tools/, $SLANG_HOME/tools/)
            foreach (var installDir in GetInstallToolDirs())
            {
                var p = Path.Combine(installDir, name);
                if (File.Exists(p)) return new ResolvedTool(p, ResolutionKind.DirectExe);
            }

            var onPath = FindOnPath(name);
            if (onPath != null) return new ResolvedTool(onPath, ResolutionKind.DirectExe);

            var repoTools = LocateRepoFile($"tools/{name}");
            if (repoTools != null) return new ResolvedTool(repoTools, ResolutionKind.DirectExe);
        }

        throw new FileNotFoundException(
            "mzd88 not found. Tried: --mzd88, $MZD88_PATH, bundled "
            + "{baseDir}/tools, {baseDir}/../tools, install dir tools/, PATH, and repo root "
            + $"(searched names: {string.Join(", ", names)}). "
            + "mzd88 comes with SLANG (tools/mzd88): reinstall SLANG from the release zip, "
            + "or specify --mzd88 <path> explicitly.");
    }

    /// <summary>
    /// mzd88 の探索 file 名候補を優先順で返す。
    /// 配布物では `mzd88(.exe)` (= publish.sh で rename 済)、dev 環境では
    /// `mzd88-{rid}(.exe)` を見つけたい (= repo に platform 別 file 名で commit
    /// されているため)。
    /// </summary>
    private static IReadOnlyList<string> GetMzd88CandidateNames()
    {
        var candidates = new List<string> { $"mzd88{ExeSuffix}" };
        foreach (var rid in GetCurrentOsRidCandidates())
        {
            candidates.Add($"mzd88-{rid}{ExeSuffix}");
        }
        return candidates;
    }

    /// <summary>
    /// install dir (= make install で配置される) 配下の tools/ を返す。
    /// SLANG_HOME → ~/.config/SLANG の順、存在するもののみ。
    /// </summary>
    private static IEnumerable<string> GetInstallToolDirs()
    {
        var slangHome = Environment.GetEnvironmentVariable("SLANG_HOME");
        if (!string.IsNullOrEmpty(slangHome))
        {
            var p = Path.Combine(slangHome, "tools");
            if (Directory.Exists(p)) yield return p;
        }
        var configTools = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".config", "SLANG", "tools");
        if (Directory.Exists(configTools)) yield return configTools;
    }

    private string? ResolveExecutable(string? cliOverride, string fileName, bool includeBundledTools)
    {
        if (!string.IsNullOrEmpty(cliOverride) && File.Exists(cliOverride))
            return cliOverride;

        // bundled (slangc は build dir 直下、AILZ80ASM は tools/ 配下に置く慣習)
        var direct = Path.Combine(_baseDir, fileName);
        if (File.Exists(direct)) return direct;
        var binDir = Path.Combine(_baseDir, "bin", fileName);
        if (File.Exists(binDir)) return binDir;

        if (includeBundledTools)
        {
            var tools = Path.Combine(_baseDir, "tools", fileName);
            if (File.Exists(tools)) return tools;
        }

        return FindOnPath(fileName);
    }

    private static string? FindOnPath(string fileName)
    {
        var path = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrEmpty(path)) return null;
        foreach (var dir in path.Split(Path.PathSeparator))
        {
            if (string.IsNullOrEmpty(dir)) continue;
            try
            {
                var candidate = Path.Combine(dir, fileName);
                if (File.Exists(candidate)) return candidate;
            }
            catch { /* invalid path entry */ }
        }
        return null;
    }

    /// <summary>
    /// dev 環境用: AppContext.BaseDirectory を起点に上位を辿って repo root を
    /// 推定し、相対パスのファイルを探す。bin/Release/net10.0 配下から実行されている
    /// 想定で、最大 7 階層上まで探索。
    /// </summary>
    private string? LocateRepoFile(string relPath)
    {
        var dir = new DirectoryInfo(_baseDir);
        for (int i = 0; i < 8 && dir != null; i++, dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, relPath);
            if (File.Exists(candidate)) return candidate;
        }
        return null;
    }
}

public enum ResolutionKind
{
    /// <summary>実行ファイルを直接 spawn (slangc / AILZ80ASM / Windows の HuDisk.exe)</summary>
    DirectExe,
    /// <summary>mono &lt;assembly.exe&gt; 経由 (Linux/macOS の HuDisk.exe 用)</summary>
    MonoRun,
}

/// <summary>
/// 解決結果。Kind ごとに Path の意味が異なる:
/// - DirectExe: 実行ファイル絶対パス (= そのまま spawn)
/// - MonoRun: mono の絶対パス、ProjectPath は mono に渡す .NET assembly (.exe)
/// </summary>
public record ResolvedTool(string Path, ResolutionKind Kind, string? ProjectPath = null);

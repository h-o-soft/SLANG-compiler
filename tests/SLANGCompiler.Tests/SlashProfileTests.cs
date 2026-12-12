using SLANGCompiler.Build;
using SLANGCompiler.Runtime;
using SLANGCompiler.Compilation;
using Xunit;

namespace SLANGCompiler.Tests;

// slash用：公開プロファイルと実行形式の契約を検証する。
public class SlashProfileTests
{
    // slash用：SDKがslashディレクトリへ配置され、旧接頭辞付きファイルが重複しないことを確認する。
    [Fact]
    public void SdkFilesAreScopedToSlashDirectory()
    {
        var include = Path.Combine(TestTools.RepoRoot(), "include");
        foreach (var name in new[] { "APP.LIB", "ARGS.LIB", "STDIO.LIB", "IOCS_TRY.LIB", "DRIVER_CALLS.INC", "ERROR_REPORT.INC", "STDIO_ID.INC" })
            Assert.True(File.Exists(Path.Combine(include, "slash", name)), name);
        Assert.False(File.Exists(Path.Combine(include, "SLASH.LIB")));
        Assert.False(File.Exists(Path.Combine(include, "SLASH_ARGS.LIB")));
    }

    // slash用：標準出力対応とネイティブ形式のフラグを混同しないことを確認する。
    [Fact]
    public void NativeFooterFlagsAreExplicit()
    {
        var bytes = Executable(512, 7);
        bytes[^7] = 0;
        Assert.Null(SlashExecutable.Validate(bytes, 7, 0));
        Assert.NotNull(SlashExecutable.Validate(bytes, 7, 2));
    }

    // slash用：起動入口とABI識別情報がASMとして生成されることを確認する。
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void CompilerEmitsFooterAndStartupInAssembly(int abi)
    {
        var root = TestTools.RepoRoot();
        var paths = new PathResolver(new() { Path.Combine(root, "include") }, new() { Path.Combine(root, "runtime") });
        var env = EnvironmentLoader.Load(Path.Combine(root, "runtime", "env", $"mz25slash{abi}.env"));
        var diag = new DiagnosticBag();
        using var log = new StringWriter();
        var result = SlangCompilation.CompileFile(Path.Combine(root, "examples", "mz25slash", "hello.sl"), env, paths, diag, log);
        Assert.True(result.Ok, log.ToString());
        Assert.Contains("CALL\tSLASH_ENTRY", result.MainAsm);
        Assert.Contains($"DB {abi},2", result.MainAsm);
        Assert.Contains("DW __WORK__,__WORKEND__-__WORK__,992", result.MainAsm);
        Assert.True(result.MainAsm!.IndexOf("__SLASH_FOOTER:") < result.MainAsm.IndexOf("SLANG_PROG_END:"));
    }

    // slash用：非対応の配置と入口不足をアセンブル前に拒否することを確認する。
    [Theory]
    [InlineData("ORG $7000; WORK $E000; MAIN() { RETURN 0; }", "ORG $6000")]
    [InlineData("ORG $6000; WORK $D000; MAIN() { RETURN 0; }", "WORK $E000")]
    [InlineData("MAIN() { RETURN 0; }", "Include slash/APP.LIB")]
    public void UnsupportedSourceFailsBeforeAssembly(string source, string expected)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, source);
            var root = TestTools.RepoRoot();
            var env = EnvironmentLoader.Load(Path.Combine(root, "runtime", "env", "mz25slash6.env"));
            var paths = new PathResolver(new(), new() { Path.Combine(root, "runtime") });
            using var log = new StringWriter();
            var result = SlangCompilation.CompileFile(path, env, paths, new DiagnosticBag(), log);
            Assert.False(result.Ok);
            Assert.Contains(expected, log.ToString());
        }
        finally { File.Delete(path); }
    }


    // slash用：試験用の実行ファイルと末尾16バイトの識別情報を作る。
    private static byte[] Executable(int length, int abi, int work = 256)
    {
        var bytes = new byte[length];
        var p = length - 16;
        System.Text.Encoding.ASCII.GetBytes("slashCMD").CopyTo(bytes, p);
        bytes[p + 8] = (byte)abi;
        bytes[p + 9] = 2;
        bytes[p + 10] = 0;
        bytes[p + 11] = 0xE0;
        bytes[p + 12] = (byte)work;
        bytes[p + 13] = (byte)(work >> 8);
        bytes[p + 14] = 0xE0;
        bytes[p + 15] = 3;
        return bytes;
    }

    // slash用：ABI識別情報を含めた容量上限を確認する。
    [Theory]
    [InlineData(6, 8192)]
    [InlineData(7, 16384)]
    public void ExactLimitIncludesFooter(int abi, int limit)
    {
        Assert.Null(SlashExecutable.Validate(Executable(limit, abi), abi));
        Assert.Contains($"{limit + 1} bytes exceeds {limit}", SlashExecutable.Validate(Executable(limit + 1, abi), abi));
    }

    // slash用：容量超過時にABIを自動変更しないことを確認する。
    [Fact]
    public void DoesNotUpgradeAbi()
    {
        Assert.Contains("Select -E mz25slash7 explicitly", SlashExecutable.Validate(Executable(8193, 6), 6));
        Assert.NotNull(SlashExecutable.Validate(Executable(8192, 7), 6));
    }

    // slash用：WORK領域の許容範囲を確認する。
    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(4096, true)]
    [InlineData(4097, false)]
    public void WorkLimits(int work, bool valid) =>
        Assert.Equal(valid, SlashExecutable.Validate(Executable(512, 6, work), 6) == null);

    // slash用：envファイルで指定したABI番号と入口名を読み取れることを確認する。
    [Theory]
    [InlineData(6)]
    [InlineData(7)]
    public void EnvironmentSelectsAbiExplicitly(int abi)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $"default_org: '$6000'\ndefault_work: '$E000'\nslash_abi: {abi}\nslash_entry_function: SLASH_ENTRY\n");
            var env = EnvironmentLoader.Load(path);
            Assert.Equal(abi, env.SlashAbi);
            Assert.Equal("SLASH_ENTRY", env.SlashEntryFunction);
        }
        finally { File.Delete(path); }
    }
// slash用：4000Hアプリの設定と専用入口が、コマンドと混ざらないことを確認する。
[Fact]
public void NativeApplicationProfileCompiles()
{
    var root = TestTools.RepoRoot();
    var env = EnvironmentLoader.Load(Path.Combine(root, "runtime", "env", "mz25slash.env"));
    Assert.Equal(1, env.SlashAbi);
    Assert.Equal(0x4000, env.DefaultOrg);
    Assert.Equal(0, env.SlashFlags);
    var paths = new PathResolver(new() { Path.Combine(root, "include") }, new() { Path.Combine(root, "runtime") });
    using var log = new StringWriter();
    var result = SlangCompilation.CompileFile(Path.Combine(root, "examples", "mz25slash", "native.sl"), env, paths, new DiagnosticBag(), log);
    Assert.True(result.Ok, log.ToString());
    Assert.Contains("DB \"slashAPP\"", result.MainAsm);
    Assert.Contains("DB 1,0", result.MainAsm);
    Assert.Contains("DW __CODE__,0,0", result.MainAsm);
    Assert.Contains("CALL\tSLASH_ENTRY", result.MainAsm);
    Assert.DoesNotContain("DB \"slashCMD\"", result.MainAsm);
}

// slash用：アプリの起動番地・予約値・形式の取り違えを実行ファイル検査で拒否する。
[Theory]
[InlineData("good", true)]
[InlineData("origin", false)]
[InlineData("reserved", false)]
[InlineData("flags", false)]
[InlineData("magic", false)]
public void NativeApplicationFooterValidation(string change, bool valid)
{
    var bytes = new byte[512];
    int p = bytes.Length - 16;
    System.Text.Encoding.ASCII.GetBytes("slashAPP").CopyTo(bytes, p);
    bytes[p + 8] = 1;
    bytes[p + 11] = 0x40;
    if (change == "origin") bytes[p + 11] = 0x60;
    if (change == "reserved") bytes[p + 12] = 1;
    if (change == "flags") bytes[p + 9] = 2;
    if (change == "magic") bytes[p] = 0;
    Assert.Equal(valid, SlashExecutable.Validate(bytes, 1, 0) == null);
    Assert.NotNull(SlashExecutable.Validate(bytes, 6));
}

    // slash用：専用設定も旧汎用名も、ABIを指定していない環境の入口を変えない。
    [Theory]
    [InlineData("entry_function")]
    [InlineData("slash_entry_function")]
    public void NonSlashEnvironmentKeepsMainEntry(string key)
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, $"default_org: '$8000'\n{key}: OTHER_ENTRY\n");
            var env = EnvironmentLoader.Load(path);
            Assert.Null(env.SlashAbi);
            Assert.Equal("MAIN", env.SlashEntryFunction);
        }
        finally { File.Delete(path); }
    }

}

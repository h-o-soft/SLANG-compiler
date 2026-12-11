using System.Security.Cryptography;
using System.Text.RegularExpressions;
using SLANGCompiler.Build;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// 同梱する MSX の ROM ディスクの道具 (tools/romdisk: Tablacus DISK ROM Lite・似非DOS for MSX)。
/// リポジトリと配布 zip に入れるので、ファイルが欠けていない・書き換わっていない (THIRD_PARTY_NOTICES.md の SHA-256 と同じ)・
/// ライセンスの文があることを確かめる。開発の木では、slangbuild がこの道具を見つける
/// </summary>
public class BundledRomDiskToolsTests
{
    private static readonly string Repo = TestTools.RepoRoot();
    private static readonly string Dir = Path.Combine(Repo, "tools", "romdisk");

    private static readonly string[] Files =
    {
        "DISKROM64K.BIN", "DISKROM64K32.BIN", "td24kb.dsk", "dosformsx.dsk",
        "LICENSE-TablacusDiskRomLite.txt", "LICENSE-dosformsx.txt",
    };

    /// <summary>THIRD_PARTY_NOTICES.md の表の行 `| … | `tools/romdisk/名前` | `SHA-256` | … |` から、名前 → SHA-256</summary>
    private static Dictionary<string, string> NoticeHashes()
    {
        var text = File.ReadAllText(Path.Combine(Repo, "THIRD_PARTY_NOTICES.md"));
        var map = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(text, @"`tools/romdisk/([^`]+)`\s*\|\s*`([0-9a-f]{64})`"))
            map[m.Groups[1].Value] = m.Groups[2].Value;
        return map;
    }

    [Fact]
    public void Files_MatchNoticeHashes()
    {
        var hashes = NoticeHashes();
        Assert.Equal(Files.OrderBy(f => f), hashes.Keys.OrderBy(f => f));
        foreach (var f in Files)
        {
            var path = Path.Combine(Dir, f);
            Assert.True(File.Exists(path), $"{f} が tools/romdisk に無い");
            var sum = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
            Assert.True(sum == hashes[f], $"{f} の SHA-256 が THIRD_PARTY_NOTICES.md と違う ({sum})");
        }
    }

    [Theory]
    [InlineData("LICENSE-TablacusDiskRomLite.txt", "Copyright (c) 2023 Gaku")]
    [InlineData("LICENSE-dosformsx.txt", "Copyright (c) 2022 Gaku")]
    public void Licenses_AreMitWithCopyright(string file, string copyright)
    {
        var text = File.ReadAllText(Path.Combine(Dir, file));
        Assert.StartsWith("MIT License", text);
        Assert.Contains(copyright, text);
        Assert.Contains("Permission is hereby granted, free of charge", text);
    }

    /// <summary>開発の木 (slangbuild の所 = リポジトリ) では、同梱の tools/romdisk を見つけて読める</summary>
    [Fact]
    public void SourceTree_FindsAndLoadsBundledTools()
    {
        Assert.True(string.IsNullOrEmpty(Environment.GetEnvironmentVariable("SLANG_ROMDISK_DIR")),
            "SLANG_ROMDISK_DIR が決まっていると、この試験は意味が無い");
        var dir = new ToolResolver(Repo).ResolveRomDiskDir();
        Assert.Equal(Path.GetFullPath(Dir), Path.GetFullPath(dir));
        var t = RomDiskBuilder.LoadTools(dir);
        Assert.Equal(8192, t.DiskRom64K.Length);
        Assert.Equal(737280, t.DosDisk.Length);
        Assert.Contains("Tablacus DISK ROM Lite", t.Licenses);
    }

    /// <summary>setupenv で取る道具 (AILZ80ASM・ndc・HuDisk) が無いときの案内は、zip から入れた人と開発の木の人の両方に向ける</summary>
    [Fact]
    public void SetupHint_NamesBothWays()
    {
        Assert.Contains("./setupenv.sh", ToolResolver.SetupHint);
        Assert.Contains("setupenv.bat", ToolResolver.SetupHint);
        Assert.Contains("install again", ToolResolver.SetupHint);
        Assert.Contains("make setup-tools", ToolResolver.SetupHint);
    }
}

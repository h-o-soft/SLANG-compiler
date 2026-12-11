using System.Text;
using SLANGCompiler.Build;
using Xunit;

namespace SLANGCompiler.Tests;

/// <summary>
/// MSX の ROM ディスク (slangbuild --emit romdisk) の組み立て。本物の DISK ROM Lite・似非DOS は使わず、
/// 同じ形 (BPB) の像を試験の中で作って使う
/// </summary>
public class RomDiskBuilderTests
{
    /// <summary>DISK ROM Lite の td24kb.dsk と同じ BPB (256 バイト/セクタ、96 セクタ、FAT 1、ルート 16)</summary>
    internal static byte[] Small24KSector()
    {
        var s = new byte[256];
        new byte[] { 0xEB, 0xFE, 0x90 }.CopyTo(s, 0);
        Encoding.ASCII.GetBytes("TD24    ").CopyTo(s, 3);
        void W16(int a, int v) { s[a] = (byte)v; s[a + 1] = (byte)(v >> 8); }
        W16(0x0B, 256); s[0x0D] = 1; W16(0x0E, 1); s[0x10] = 1; W16(0x11, 16); W16(0x13, 96); s[0x15] = 0xF0; W16(0x16, 1);
        W16(0x18, 16); W16(0x1A, 2);
        s[0x1E] = 0xC9;
        return s;
    }

    /// <summary>似非DOS の 720KB のディスクと同じ BPB (512・2・1・2・112・1440・F9H・3)</summary>
    internal static byte[] Dd720KSector()
    {
        var s = new byte[512];
        new byte[] { 0xEB, 0xFE, 0x90 }.CopyTo(s, 0);
        Encoding.ASCII.GetBytes("DOS     ").CopyTo(s, 3);
        void W16(int a, int v) { s[a] = (byte)v; s[a + 1] = (byte)(v >> 8); }
        W16(0x0B, 512); s[0x0D] = 2; W16(0x0E, 1); s[0x10] = 2; W16(0x11, 112); W16(0x13, 1440); s[0x15] = 0xF9; W16(0x16, 3);
        W16(0x18, 9); W16(0x1A, 2);
        return s;
    }

    internal static readonly byte[] FakeBoot = Enumerable.Range(0, 0x54).Select(i => (byte)(0x10 + i)).ToArray();

    /// <summary>似非DOS のディスクのまね (DOS.SYS・COMMAND.COM と、ブートのコード)</summary>
    internal static byte[] FakeDosDisk() => RomDiskBuilder.BuildImage(Dd720KSector(), FakeBoot, new List<(string, byte[])>
    {
        ("COMMAND.COM", Enumerable.Repeat((byte)0xCC, 4869).ToArray()),
        ("DOS.SYS", Enumerable.Repeat((byte)0xD5, 1690).ToArray()),
    });

    /// <summary>DISK ROM Lite・似非DOS の置き場のまね</summary>
    internal static string FakeToolsDir(string dir)
    {
        Directory.CreateDirectory(dir);
        File.WriteAllBytes(Path.Combine(dir, "DISKROM64K.BIN"), Enumerable.Repeat((byte)0x08, 8192).ToArray());
        File.WriteAllBytes(Path.Combine(dir, "DISKROM64K32.BIN"), Enumerable.Repeat((byte)0x32, 8192).ToArray());
        var small = new byte[24576];
        Small24KSector().CopyTo(small, 0);
        File.WriteAllBytes(Path.Combine(dir, "td24kb.dsk"), small);
        File.WriteAllBytes(Path.Combine(dir, "dosformsx.dsk"), FakeDosDisk());
        File.WriteAllText(Path.Combine(dir, "LICENSE-TablacusDiskRomLite.txt"), "MIT License (DISK ROM Lite)\n");
        File.WriteAllText(Path.Combine(dir, "LICENSE-dosformsx.txt"), "MIT License (dosformsx)\n");
        return dir;
    }

    private static byte[] Bytes(int n, int seed) => Enumerable.Range(0, n).Select(i => (byte)(i * 7 + seed)).ToArray();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Image_FilesComeBackTheSame(bool small)
    {
        var cluster = small ? 256 : 1024;
        var files = new List<(string, byte[])>
        {
            ("EMPTY.DAT", Array.Empty<byte>()),
            ("ONE", Bytes(1, 1)),
            ("EXACT.BIN", Bytes(cluster, 2)),
            ("PLUS1.BIN", Bytes(cluster + 1, 3)),
            ("MANY.BIN", Bytes(cluster * 5 + 17, 4)),
        };
        var image = RomDiskBuilder.BuildImage(small ? Small24KSector() : Dd720KSector(), FakeBoot, files);
        Assert.Equal(small ? 24576 : 737280, image.Length);
        var back = RomDiskBuilder.ReadFiles(image);
        Assert.Equal(files.Count, back.Count);
        foreach (var (name, data) in files)
            Assert.Equal(data, back[name]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Image_FatHeadAndCopies(bool small)
    {
        var image = RomDiskBuilder.BuildImage(small ? Small24KSector() : Dd720KSector(), FakeBoot,
            new List<(string, byte[])> { ("A.BIN", Bytes(3000, 1)) });
        var g = RomDiskBuilder.ReadBpb(image);
        int fat = g.Reserved * g.BytesPerSector;
        Assert.Equal(g.Media, image[fat]);          // FAT の頭はメディアの値と FFH FFH
        Assert.Equal(0xFF, image[fat + 1]);
        Assert.Equal(0xFF, image[fat + 2]);
        for (int f = 1; f < g.Fats; f++)
            Assert.Equal(image.AsSpan(fat, g.SectorsPerFat * g.BytesPerSector).ToArray(),
                         image.AsSpan(fat + f * g.SectorsPerFat * g.BytesPerSector, g.SectorsPerFat * g.BytesPerSector).ToArray());
    }

    [Fact]
    public void Image_BpbAndBootCode()
    {
        var image = RomDiskBuilder.BuildImage(Small24KSector(), FakeBoot, new List<(string, byte[])>());
        Assert.Equal(Small24KSector()[..0x1E], image[..0x1E]);
        Assert.Equal(FakeBoot, image[0x1E..(0x1E + FakeBoot.Length)]);
        var tooLong = new byte[256 - 0x1E + 1];
        var e = Assert.Throws<RomDiskException>(() => RomDiskBuilder.BuildImage(Small24KSector(), tooLong, new List<(string, byte[])>()));
        Assert.Contains("boot code", e.Message);
    }

    [Fact]
    public void Image_DataThatDoesNotFit_Stops()
    {
        // 24KB の形: データのクラスタは 96 - 4 = 92 (23552 バイト)
        var ok = RomDiskBuilder.BuildImage(Small24KSector(), FakeBoot, new List<(string, byte[])> { ("A.BIN", Bytes(23552, 1)) });
        Assert.Equal(Bytes(23552, 1), RomDiskBuilder.ReadFiles(ok)["A.BIN"]);
        var e = Assert.Throws<RomDiskException>(() =>
            RomDiskBuilder.BuildImage(Small24KSector(), FakeBoot, new List<(string, byte[])> { ("A.BIN", Bytes(23553, 1)) }));
        Assert.Contains("do not fit", e.Message);
        Assert.Throws<RomDiskException>(() =>
            RomDiskBuilder.BuildImage(Dd720KSector(), FakeBoot, new List<(string, byte[])> { ("A.BIN", Bytes(737280, 1)) }));
    }

    [Fact]
    public void Image_TooManyFiles_Stops()
    {
        var files = Enumerable.Range(0, 17).Select(i => ($"F{i}.BIN", new byte[1])).ToList();
        var e = Assert.Throws<RomDiskException>(() => RomDiskBuilder.BuildImage(Small24KSector(), FakeBoot, files));
        Assert.Contains("too many files", e.Message);
        Assert.NotNull(RomDiskBuilder.BuildImage(Small24KSector(), FakeBoot, files.Take(16).ToList()));
    }

    [Theory]
    [InlineData("hello.com", "HELLO.COM")]
    [InlineData("DATA", "DATA")]
    [InlineData("ABCDEFGH.TXT", "ABCDEFGH.TXT")]
    public void DosName_Ok(string input, string expect) => Assert.Equal(expect, RomDiskBuilder.ToDosName(input));

    [Theory]
    [InlineData("ABCDEFGHI.TXT")]
    [InlineData("A.TEXT")]
    [InlineData("A.B.C")]
    [InlineData(".TXT")]
    [InlineData("A B.TXT")]
    [InlineData("A*.TXT")]
    public void DosName_Refused(string input) => Assert.Throws<RomDiskException>(() => RomDiskBuilder.ToDosName(input));

    [Fact]
    public void Image_SameNameTwice_Stops()
    {
        Assert.Throws<RomDiskException>(() => RomDiskBuilder.BuildImage(Small24KSector(), FakeBoot,
            new List<(string, byte[])> { ("A.BIN", new byte[1]), ("A.BIN", new byte[2]) }));
    }

    [Theory]
    [InlineData(RomDiskBuilder.RomType.Bank8K, 0x08, 8192 + 737280)]
    [InlineData(RomDiskBuilder.RomType.Bank16K, 0x32, 8192 + 737280)]
    [InlineData(RomDiskBuilder.RomType.Plain32K, 0x32, 32768)]
    public void Rom_HeadAndDisk(RomDiskBuilder.RomType type, byte head, int size)
    {
        var dir = FakeToolsDir(Path.Combine(Path.GetTempPath(), "slang_romdisk_" + Guid.NewGuid().ToString("N")));
        try
        {
            var tools = RomDiskBuilder.LoadTools(dir);
            var com = Bytes(1000, 9);
            var rom = RomDiskBuilder.BuildRom(tools, type, com, new List<(string, byte[])> { ("DATA.TXT", Bytes(15, 3)) });
            Assert.Equal(size, rom.Length);
            Assert.All(rom[..8192], b => Assert.Equal(head, b));
            var files = RomDiskBuilder.ReadFiles(rom[8192..]);
            // 主の COM は AUTOEXEC.COM の名前で入る (似非DOS が起動するとそのまま走る)。AUTOEXEC.BAT は無い
            Assert.Equal(new[] { "DOS.SYS", "COMMAND.COM", "AUTOEXEC.COM", "DATA.TXT" }, files.Keys);
            Assert.Equal(com, files["AUTOEXEC.COM"]);
            Assert.Equal(Enumerable.Repeat((byte)0xD5, 1690).ToArray(), files["DOS.SYS"]);
            // ブートのコードは似非DOS のディスクの物
            Assert.Equal(FakeBoot, rom[(8192 + 0x1E)..(8192 + 0x1E + FakeBoot.Length)]);
            Assert.Contains("DISK ROM Lite", tools.Licenses);
            Assert.Contains("dosformsx", tools.Licenses);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Theory]
    [InlineData("AUTOEXEC.COM")]
    [InlineData("AUTOEXEC.BAT")]
    [InlineData("COMMAND.COM")]
    [InlineData("DOS.SYS")]
    public void Rom_NameUsedByTheDisk_Stops(string name)
    {
        var dir = FakeToolsDir(Path.Combine(Path.GetTempPath(), "slang_romdisk_" + Guid.NewGuid().ToString("N")));
        try
        {
            var tools = RomDiskBuilder.LoadTools(dir);
            var e = Assert.Throws<RomDiskException>(() => RomDiskBuilder.BuildRom(tools, RomDiskBuilder.RomType.Bank8K, new byte[1],
                new List<(string, byte[])> { ("A.DAT", new byte[1]), (name, new byte[1]) }));
            Assert.Contains(name, e.Message);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Tools_Missing_SaysTheyComeWithSlang()
    {
        var dir = Path.Combine(Path.GetTempPath(), "slang_romdisk_none_" + Guid.NewGuid().ToString("N"));
        var e = Assert.Throws<RomDiskException>(() => RomDiskBuilder.LoadTools(dir));
        Assert.Contains("come with SLANG in tools/romdisk", e.Message);
        Assert.Contains("SLANG_ROMDISK_DIR", e.Message);
    }

    [Theory]
    [InlineData("8k", RomDiskBuilder.RomType.Bank8K)]
    [InlineData("16K", RomDiskBuilder.RomType.Bank16K)]
    [InlineData("32k", RomDiskBuilder.RomType.Plain32K)]
    public void RomType_Parse(string s, RomDiskBuilder.RomType t) => Assert.Equal(t, RomDiskBuilder.ParseRomType(s));
}

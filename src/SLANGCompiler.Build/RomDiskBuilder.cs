using System.Text;

namespace SLANGCompiler.Build;

/// <summary>組めないとき (入りきらない・名前が違う・道具が無い) の理由</summary>
public class RomDiskException : Exception
{
    public RomDiskException(string message) : base(message) { }
}

/// <summary>
/// MSX の ROM ディスク (slangbuild --emit romdisk)。COM とファイルを FAT12 のディスクのイメージに入れ、
/// DISK ROM Lite (64KB 対応版、8KB) の後ろにつないで ROM の像にする。ディスクからは似非DOS が起動し、
/// 主の COM は AUTOEXEC.COM の名前で入れ、似非DOS が起動するとそのまま走る。外の道具は使わない
/// </summary>
public static class RomDiskBuilder
{
    /// <summary>ROM の形。8k = 8K バンクのメガ ROM、16k = 16K バンク、32k = 普通の 32KB</summary>
    public enum RomType { Bank8K, Bank16K, Plain32K }

    public static RomType ParseRomType(string s) => s.ToLowerInvariant() switch
    {
        "8k" => RomType.Bank8K,
        "16k" => RomType.Bank16K,
        "32k" => RomType.Plain32K,
        _ => throw new RomDiskException($"--rom-type must be 8k, 16k or 32k (got: {s})"),
    };

    /// <summary>ブートセクタの BPB (FAT12)</summary>
    public sealed record Geometry(int BytesPerSector, int SectorsPerCluster, int Reserved, int Fats,
                                  int RootEntries, int TotalSectors, int Media, int SectorsPerFat)
    {
        public int RootSectors => (RootEntries * 32 + BytesPerSector - 1) / BytesPerSector;
        public int FirstRootSector => Reserved + Fats * SectorsPerFat;
        public int FirstDataSector => FirstRootSector + RootSectors;
        public int ClusterBytes => BytesPerSector * SectorsPerCluster;
        public int DataClusters => (TotalSectors - FirstDataSector) / SectorsPerCluster;
        public int ImageBytes => TotalSectors * BytesPerSector;
    }

    /// <summary>像の頭の BPB を読む (像の全体があることも確かめる)</summary>
    public static Geometry ReadBpb(byte[] image)
    {
        var g = ParseBpb(image);
        if (g.ImageBytes > image.Length) throw new RomDiskException("disk image is shorter than its boot sector says");
        return g;
    }

    /// <summary>ブートセクタだけから BPB を読む</summary>
    private static Geometry ParseBpb(byte[] sector)
    {
        if (sector.Length < 0x20) throw new RomDiskException("disk image is too small for a boot sector");
        int U16(int a) => sector[a] | sector[a + 1] << 8;
        var g = new Geometry(U16(0x0B), sector[0x0D], U16(0x0E), sector[0x10], U16(0x11), U16(0x13), sector[0x15], U16(0x16));
        if (g.BytesPerSector is not (128 or 256 or 512 or 1024) || g.SectorsPerCluster == 0 || g.Fats == 0
            || g.SectorsPerFat == 0 || g.TotalSectors <= g.FirstDataSector)
            throw new RomDiskException("disk image has no FAT12 boot sector this builder understands");
        return g;
    }

    private static int FatEntry(byte[] fat, int n)
    {
        int off = n * 3 / 2;
        int v = fat[off] | fat[off + 1] << 8;
        return (n & 1) != 0 ? v >> 4 : v & 0xFFF;
    }

    private static void SetFatEntry(byte[] fat, int n, int value)
    {
        int off = n * 3 / 2;
        if ((n & 1) != 0)
        {
            fat[off] = (byte)((fat[off] & 0x0F) | (value << 4 & 0xF0));
            fat[off + 1] = (byte)(value >> 4);
        }
        else
        {
            fat[off] = (byte)value;
            fat[off + 1] = (byte)((fat[off + 1] & 0xF0) | (value >> 8 & 0x0F));
        }
    }

    /// <summary>ルートのファイルを名前 (`NAME.EXT`) で読み出す (フォルダ・ボリュームの名前は飛ばす)</summary>
    public static Dictionary<string, byte[]> ReadFiles(byte[] image)
    {
        var g = ReadBpb(image);
        var fat = image.AsSpan(g.Reserved * g.BytesPerSector, g.SectorsPerFat * g.BytesPerSector).ToArray();
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        int root = g.FirstRootSector * g.BytesPerSector;
        for (int i = 0; i < g.RootEntries; i++)
        {
            int e = root + i * 32;
            if (image[e] == 0) break;
            if (image[e] == 0xE5 || (image[e + 11] & 0x18) != 0) continue;
            var name = Encoding.ASCII.GetString(image, e, 8).TrimEnd();
            var ext = Encoding.ASCII.GetString(image, e + 8, 3).TrimEnd();
            int cluster = image[e + 26] | image[e + 27] << 8;
            int size = image[e + 28] | image[e + 29] << 8 | image[e + 30] << 16 | image[e + 31] << 24;
            var data = new byte[size];
            int got = 0;
            for (int guard = 0; got < size; guard++)
            {
                if (cluster < 2 || cluster >= 0xFF8 || guard > g.DataClusters)
                    throw new RomDiskException($"broken FAT chain in {name}.{ext}");
                int at = (g.FirstDataSector + (cluster - 2) * g.SectorsPerCluster) * g.BytesPerSector;
                int n = Math.Min(g.ClusterBytes, size - got);
                Array.Copy(image, at, data, got, n);
                got += n;
                cluster = FatEntry(fat, cluster);
            }
            files[ext == "" ? name : $"{name}.{ext}"] = data;
        }
        return files;
    }

    /// <summary>DOS の名前 (8.3、大文字)。入らない・使えない字があれば止める</summary>
    public static string ToDosName(string fileName)
    {
        var name = fileName.ToUpperInvariant();
        var parts = name.Split('.');
        bool ok = parts.Length is 1 or 2 && parts[0].Length is >= 1 and <= 8 && (parts.Length == 1 || parts[1].Length <= 3)
                  && name.All(c => c is >= '!' and <= '~' && "\"*+,/:;<=>?[\\]|".IndexOf(c) < 0);
        if (!ok) throw new RomDiskException($"'{fileName}' is not a DOS file name (8.3: up to 8 letters, '.', up to 3 letters)");
        return parts.Length == 1 || parts[1] == "" ? parts[0] : name;
    }

    /// <summary>
    /// ディスクの像を組む。bpbSector: 形を決める BPB を持つセクタ (先頭 1EH バイトを使う)。
    /// bootCode: ブートのコード (像の 1EH から置く)。files: 入れる順に (名前は 8.3)
    /// </summary>
    public static byte[] BuildImage(byte[] bpbSector, byte[] bootCode, IList<(string Name, byte[] Data)> files)
    {
        var g = ParseBpb(Pad(bpbSector, 0x20));
        if (0x1E + bootCode.Length > g.BytesPerSector)
            throw new RomDiskException($"boot code ({bootCode.Length} bytes) does not fit in a {g.BytesPerSector}-byte boot sector");
        if (files.Count > g.RootEntries)
            throw new RomDiskException($"too many files for the disk: {files.Count} (the root holds {g.RootEntries})");
        var dup = files.GroupBy(f => f.Name).FirstOrDefault(x => x.Count() > 1);
        if (dup != null) throw new RomDiskException($"the same file name twice: {dup.Key}");
        int need = files.Sum(f => Math.Max(1, (f.Data.Length + g.ClusterBytes - 1) / g.ClusterBytes));
        int fatEntries = g.SectorsPerFat * g.BytesPerSector * 2 / 3;
        int capacity = Math.Min(g.DataClusters, fatEntries - 2);
        if (need > capacity)
            throw new RomDiskException(
                $"files do not fit on the disk: {need * g.ClusterBytes} bytes in clusters, the disk holds {capacity * g.ClusterBytes} "
                + $"({string.Join(", ", files.Select(f => $"{f.Name} {f.Data.Length}"))})");

        var image = new byte[g.ImageBytes];
        Array.Copy(bpbSector, image, Math.Min(0x1E, bpbSector.Length));
        Array.Copy(bootCode, 0, image, 0x1E, bootCode.Length);
        var fat = new byte[g.SectorsPerFat * g.BytesPerSector];
        SetFatEntry(fat, 0, 0xF00 | g.Media);
        SetFatEntry(fat, 1, 0xFFF);
        int root = g.FirstRootSector * g.BytesPerSector;
        const int Date = ((2026 - 1980) << 9) | (1 << 5) | 1;   // 決まった日付 (出力が毎回同じになるように)
        int cluster = 2;
        for (int i = 0; i < files.Count; i++)
        {
            var (name, data) = files[i];
            var parts = name.Split('.');
            int e = root + i * 32;
            Encoding.ASCII.GetBytes(parts[0].PadRight(8)).CopyTo(image, e);
            Encoding.ASCII.GetBytes((parts.Length > 1 ? parts[1] : "").PadRight(3)).CopyTo(image, e + 8);
            image[e + 11] = 0x20;   // アーカイブ
            image[e + 24] = Date & 0xFF; image[e + 25] = Date >> 8;
            int clusters = Math.Max(1, (data.Length + g.ClusterBytes - 1) / g.ClusterBytes);
            image[e + 26] = (byte)cluster; image[e + 27] = (byte)(cluster >> 8);
            image[e + 28] = (byte)data.Length; image[e + 29] = (byte)(data.Length >> 8);
            image[e + 30] = (byte)(data.Length >> 16); image[e + 31] = (byte)(data.Length >> 24);
            for (int k = 0; k < clusters; k++)
                SetFatEntry(fat, cluster + k, k < clusters - 1 ? cluster + k + 1 : 0xFFF);
            Array.Copy(data, 0, image, (g.FirstDataSector + (cluster - 2) * g.SectorsPerCluster) * g.BytesPerSector, data.Length);
            cluster += clusters;
        }
        for (int f = 0; f < g.Fats; f++)
            fat.CopyTo(image, (g.Reserved + f * g.SectorsPerFat) * g.BytesPerSector);
        return image;
    }

    private static byte[] Pad(byte[] b, int n) => b.Length >= n ? b : b.Concat(new byte[n - b.Length]).ToArray();

    /// <summary>似非DOS のディスクのブートのコード (1EH〜、後ろの 0 は落とす。55AAH の印は除く)</summary>
    public static byte[] BootCode(byte[] dosDisk)
    {
        var g = ReadBpb(dosDisk);
        int end = Math.Min(g.BytesPerSector, 0x1FE);
        while (end > 0x1E && dosDisk[end - 1] == 0) end--;
        return dosDisk.AsSpan(0x1E, end - 0x1E).ToArray();
    }

    /// <summary>道具の置き場 (tools/romdisk) の中身</summary>
    public sealed record Tools(byte[] DiskRom64K, byte[] DiskRom64K32, byte[] Small24KDisk, byte[] DosDisk, string Licenses);

    public static readonly string[] ToolFiles = { "DISKROM64K.BIN", "DISKROM64K32.BIN", "td24kb.dsk", "dosformsx.dsk" };

    /// <summary>道具が無いときの案内 (道具は SLANG に入っている: リポジトリと配布 zip の tools/romdisk)</summary>
    public const string BundledHint =
        "They come with SLANG in tools/romdisk: reinstall SLANG from the release zip, or set SLANG_ROMDISK_DIR.";

    public static Tools LoadTools(string dir)
    {
        var missing = ToolFiles.Where(f => !File.Exists(Path.Combine(dir, f))).ToList();
        if (missing.Count > 0)
            throw new RomDiskException($"ROM disk tools not found in {dir} ({string.Join(", ", missing)}). {BundledHint}");
        byte[] Rd(string f) => File.ReadAllBytes(Path.Combine(dir, f));
        var lic = new StringBuilder();
        foreach (var (file, title) in new[] { ("LICENSE-TablacusDiskRomLite.txt", "Tablacus DISK ROM Lite"), ("LICENSE-dosformsx.txt", "dosformsx (pseudo DOS for MSX)") })
        {
            var p = Path.Combine(dir, file);
            if (!File.Exists(p)) throw new RomDiskException($"{file} not found in {dir}. {BundledHint}");
            lic.Append($"== {title} ==\n").Append(File.ReadAllText(p).TrimEnd()).Append("\n\n");
        }
        var t = new Tools(Rd("DISKROM64K.BIN"), Rd("DISKROM64K32.BIN"), Rd("td24kb.dsk"), Rd("dosformsx.dsk"), lic.ToString());
        if (t.DiskRom64K.Length != 8192 || t.DiskRom64K32.Length != 8192)
            throw new RomDiskException($"DISKROM64K.BIN / DISKROM64K32.BIN in {dir} must be 8192 bytes");
        return t;
    }

    /// <summary>
    /// ROM の像を組む。mainCom は主の COM、files はオーバーレイ・足すファイル (名前は 8.3 に直してあること)。
    /// 似非DOS の DOS.SYS・COMMAND.COM と、主の COM (AUTOEXEC.COM の名前。似非DOS は起動するとそのまま走らせる) を頭に置く。
    /// AUTOEXEC.BAT も、どちらが走るか紛らわしいので files に入れさせない
    /// </summary>
    public static byte[] BuildRom(Tools tools, RomType type, byte[] mainCom, IList<(string Name, byte[] Data)> files)
    {
        var dos = ReadFiles(tools.DosDisk);
        foreach (var f in new[] { "DOS.SYS", "COMMAND.COM" })
            if (!dos.ContainsKey(f)) throw new RomDiskException($"{f} not found on dosformsx.dsk");
        var all = new List<(string, byte[])>
        {
            ("DOS.SYS", dos["DOS.SYS"]),
            ("COMMAND.COM", dos["COMMAND.COM"]),
            ("AUTOEXEC.COM", mainCom),
        };
        foreach (var f in files)
        {
            if (all.Any(a => a.Item1 == f.Name) || f.Name == "AUTOEXEC.BAT")
                throw new RomDiskException($"{f.Name} is used by the ROM disk itself (pick another name)");
            all.Add(f);
        }
        var boot = BootCode(tools.DosDisk);
        byte[] image = type == RomType.Plain32K
            ? BuildImage(tools.Small24KDisk.AsSpan(0, ReadBpb(tools.Small24KDisk).BytesPerSector).ToArray(), boot, all)
            : BuildImage(tools.DosDisk.AsSpan(0, ReadBpb(tools.DosDisk).BytesPerSector).ToArray(), boot, all);
        var head = type == RomType.Bank8K ? tools.DiskRom64K : tools.DiskRom64K32;
        var rom = head.Concat(image).ToArray();
        if (type == RomType.Plain32K && rom.Length != 32768)
            throw new RomDiskException($"the 32k ROM came out {rom.Length} bytes (td24kb.dsk must be 24576 bytes)");
        return rom;
    }
}

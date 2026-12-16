using System.Buffers.Binary;
using System.Text;
using PSysExplorer.Core.Disk;
using PSysExplorer.Core.Volumes;
using Xunit.Abstractions;

namespace PSysExplorer.Tests;

public class DiskImageTests(ITestOutputHelper output)
{
    private static TestVolume Sample(int blocks, bool duplicate = false) =>
        new TestVolume(blocks, duplicate: duplicate)
            .Add("MAIN.CODE", 2, TestVolume.Code())
            .Add("X.DATA", 5, [.. Enumerable.Range(0, 20000).Select(i => (byte)(i / 7))]);

    private static Volume CheckSample(byte[] image)
    {
        var volume = Assert.Single(DiskImageFile.FindVolumes(image));
        Assert.Equal(TestVolume.Code(), volume.ReadFile(volume.Directory.Files[0]));
        Assert.Equal(unchecked((byte)(19999 / 7)), volume.ReadFile(volume.Directory.Files[1])[^1]);
        return volume;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Finds_a_volume_in_the_middle_of_a_disk(bool duplicate)
    {
        var volume = CheckSample([.. new byte[368640], .. Sample(200, duplicate).Bytes]);
        Assert.Equal(368640, Assert.IsType<LinearImage>(volume.Image).BaseOffset);
    }

    [Fact]
    public void Leaves_out_an_old_directory_whose_files_are_gone()
    {
        var old = Sample(200).Bytes;
        Array.Clear(old, 6 * 512, old.Length - 6 * 512);
        CheckSample([.. new byte[4096], .. old, .. Sample(200).Bytes]);
    }

    [Fact]
    public void Puts_the_largest_volume_first()
    {
        byte[] template = new TestVolume(17, "SMALL").Add("DUMMY.DATA", 5, new byte[512]).Bytes;
        var volumes = DiskImageFile.FindVolumes([.. new byte[4096], .. template, .. Sample(200).Bytes]);
        Assert.Equal(["TEST", "SMALL"], volumes.Select(v => v.Directory.Name));
    }

    [Fact]
    public void Tells_the_two_320_KB_layouts_apart()
    {
        // The code file comes after the first track, which is the same in both layouts
        byte[] linear = new TestVolume(640).Add("FIRST.DATA", 5, new byte[4096]).Add("MAIN.CODE", 2, TestVolume.Code()).Bytes;
        Assert.IsType<LinearImage>(Assert.Single(DiskImageFile.FindVolumes(linear)).Image);

        var tracks = new byte[linear.Length];
        for (int t = 0; t < 80; t++)
            Array.Copy(linear, t * 4096, tracks, (t < 40 ? t * 2 : (79 - t) * 2 + 1) * 4096, 4096);
        var volume = Assert.Single(DiskImageFile.FindVolumes(tracks));
        Assert.IsType<TrackImage>(volume.Image);
        Assert.Equal(TestVolume.Code(), volume.ReadFile(volume.Directory.Files[1]));
    }

    [Fact]
    public void Layouts_that_nothing_tells_apart_are_uncertain()
    {
        var volume = Assert.Single(DiskImageFile.FindVolumes(new TestVolume(640).Add("A.DATA", 5, new byte[9000]).Bytes));
        Assert.True(volume.IsLayoutUncertain);
        Assert.Throws<InvalidDataException>(() => volume.Delete(volume.Directory.Files));
        // Only one layout is known for this size
        Assert.False(Assert.Single(DiskImageFile.FindVolumes(new TestVolume(650).Add("A.DATA", 5, new byte[9000]).Bytes)).IsLayoutUncertain);
    }

    [Fact]
    public void D88_tracks_that_lie_over_each_other_are_not_accepted()
    {
        byte[] disk = D88("X", new byte[8192]);
        for (int t = 0; t < 164; t++)
            BinaryPrimitives.WriteInt32LittleEndian(disk.AsSpan(0x20 + t * 4), 0x2B0);
        Assert.Null(D88Disk.TryParse(disk));
    }

    [Fact]
    public void Reads_Apple_II_images_in_both_sector_orders()
    {
        byte[] linear = Sample(280).Bytes;
        Assert.IsType<LinearImage>(CheckSample(linear).Image);

        int[] order = [0, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 15];
        var dos = new byte[linear.Length];
        for (int s = 0; s < 560; s++)
            Array.Copy(linear, s * 256, dos, (s / 16 * 16 + order[s % 16]) * 256, 256);
        Assert.IsType<AppleDosOrderImage>(CheckSample(dos).Image);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void Reads_WOZ_images(int version)
    {
        var volume = CheckSample(Woz(Sample(280).Bytes, version));
        Assert.IsType<WozImage>(volume.Image);
        Assert.True(volume.IsWriteProtected);
        Assert.Throws<InvalidDataException>(() => volume.Delete(volume.Directory.Files));
        Assert.Equal(Sample(280).Bytes, volume.Image.ReadBlocks(0, 280));
    }

    [Fact]
    public void A_damaged_WOZ_sector_is_reported()
    {
        // Block 9 is in X.DATA; its first half is physical sector 4 of track 1
        var volume = Assert.Single(DiskImageFile.FindVolumes(Woz(Sample(280).Bytes, 2, damagedTrack: 1, damagedSector: 4)));
        Assert.Equal([9], Enumerable.Range(0, 280).Where(b => !volume.Image.CanRead(b)));
        Assert.Equal(TestVolume.Code(), volume.ReadFile(volume.Directory.Files[0]));
        Assert.Contains("block 9", Assert.Throws<InvalidDataException>(() => volume.ReadFile(volume.Directory.Files[1])).Message);
        Assert.Equal(BlockUse.Missing, BlockMap.Create(volume)[9].Use);
    }

    [Fact]
    public void Broken_WOZ_files_do_not_crash()
    {
        byte[] woz = Woz(Sample(280).Bytes, 2);
        var random = new Random(1);
        for (int i = 0; i < 200; i++)
        {
            byte[] broken = woz[..random.Next(woz.Length)];
            for (int n = 0; n < 20 && broken.Length > 12; n++)
                broken[random.Next(12, Math.Min(broken.Length, 1536))] = (byte)random.Next(256);
            DiskImageFile.FindVolumes(broken);
        }
    }

    [Fact]
    public void Reads_every_disk_of_a_D88_file()
    {
        byte[] disk = D88("ONE", [.. new byte[8192], .. Sample(200).Bytes]);
        var volumes = DiskImageFile.FindVolumes([.. disk, .. disk]);
        Assert.Equal(["Disk 1 \"ONE\"", "Disk 2 \"ONE\""], volumes.Select(v => v.DiskLabel!));
        Assert.All(volumes, v => Assert.Equal(TestVolume.Code(), v.ReadFile(v.Directory.Files[0])));
    }

    [Fact]
    public void Other_files_have_no_volume()
    {
        Assert.Empty(DiskImageFile.FindVolumes([]));
        Assert.Empty(DiskImageFile.FindVolumes(new byte[143360]));
        var random = new byte[368640];
        new Random(1).NextBytes(random);
        Assert.Empty(DiskImageFile.FindVolumes(random));
    }

    /// <summary>16 sectors of 256 bytes a track, stored in reverse order.</summary>
    private static byte[] D88(string name, byte[] data)
    {
        int tracks = (data.Length + 4095) / 4096;
        Array.Resize(ref data, tracks * 4096);
        var d = new byte[0x2B0 + tracks * 16 * 272];
        Encoding.ASCII.GetBytes(name).CopyTo(d, 0);
        BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(0x1C), d.Length);
        for (int t = 0; t < tracks; t++)
        {
            int track = 0x2B0 + t * 16 * 272;
            BinaryPrimitives.WriteInt32LittleEndian(d.AsSpan(0x20 + t * 4), track);
            for (int s = 0; s < 16; s++)
            {
                int o = track + (15 - s) * 272;
                d[o + 2] = (byte)(s + 1);
                d[o + 4] = 16;
                d[o + 15] = 1;
                Array.Copy(data, t * 4096 + s * 256, d, o + 16, 256);
            }
        }
        return d;
    }

    /// <summary>A WOZ image of 280 blocks. Every track starts in the middle of a sector and of a byte.</summary>
    private static byte[] Woz(byte[] data, int version, int damagedTrack = -1, int damagedSector = -1)
    {
        const string sixBits = "96979A9B9D9E9FA6A7ABACADAEAFB2B3B4B5B6B7B9BABBBCBDBEBFCBCDCECFD3D6D7D9DADBDCDDDEDFE5E6E7E9EAEBECEDEEEFF2F3F4F5F6F7F9FAFBFCFDFEFF";
        byte[] diskBytes = Convert.FromHexString(sixBits);
        int entrySize = version == 1 ? 6656 : 13 * 512;
        int first = version == 1 ? 256 : 1536;
        var file = new byte[first + 35 * entrySize];
        Encoding.ASCII.GetBytes($"WOZ{version}").CopyTo(file, 0);
        new byte[] { 0xFF, 0x0A, 0x0D, 0x0A }.CopyTo(file, 4);
        Chunk(12, "INFO", 60);
        file[20] = (byte)version;
        file[21] = 1;
        Chunk(80, "TMAP", 160);
        file.AsSpan(88, 160).Fill(0xFF);
        Chunk(248, "TRKS", file.Length - 256);

        for (int t = 0; t < 35; t++)
        {
            file[88 + t * 4] = (byte)t;
            var bits = new List<bool>();
            for (int s = 0; s < 16; s++)
            {
                for (int i = 0; i < 10; i++) // FF and two 0 bits, which bring the reader into step
                {
                    Put(0xFF);
                    bits.AddRange([false, false]);
                }
                Put(0xD5, 0xAA, 0x96);
                foreach (int v in (int[])[254, t, s, 254 ^ t ^ s])
                    Put((byte)(v >> 1 | 0xAA), (byte)(v | 0xAA));
                Put(0xDE, 0xAA, 0xEB);
                for (int i = 0; i < 5; i++)
                {
                    Put(0xFF);
                    bits.AddRange([false, false]);
                }

                // The ProDOS order: the sectors of the blocks are 0, 2, 4, ... 14, 1, 3, ... 15
                var sector = data.AsSpan((t * 16 + s / 2 + s % 2 * 8) * 256, 256);
                var values = new int[343];
                for (int i = 0; i < 256; i++)
                {
                    values[i % 86] |= ((sector[i] & 1) << 1 | sector[i] >> 1 & 1) << (i / 86 * 2);
                    values[86 + i] = sector[i] >> 2;
                }
                Put(0xD5, 0xAA, 0xAD);
                for (int i = 0; i < 343; i++)
                {
                    int value = values[i] ^ (i > 0 ? values[i - 1] : 0);
                    if (t == damagedTrack && s == damagedSector && i == 100)
                        value ^= 1;
                    Put(diskBytes[value]);
                }
                Put(0xDE, 0xAA, 0xEB);
            }

            int start = first + t * entrySize;
            for (int i = 0; i < bits.Count; i++)
                if (bits[(i + 1003) % bits.Count])
                    file[start + i / 8] |= (byte)(0x80 >> i % 8);
            if (version == 1)
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(start + 6648), (ushort)bits.Count);
            else
            {
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(256 + t * 8), (ushort)(start / 512));
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(256 + t * 8 + 2), 13);
                BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(256 + t * 8 + 4), bits.Count);
            }

            void Put(params byte[] values)
            {
                foreach (byte b in values)
                    for (int i = 7; i >= 0; i--)
                        bits.Add((b >> i & 1) != 0);
            }
        }
        return file;

        void Chunk(int offset, string name, int size)
        {
            Encoding.ASCII.GetBytes(name).CopyTo(file, offset);
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(offset + 4), size);
        }
    }

    /// <summary>Opens every image in the media folder. The listing goes to the test output, to check by eye.</summary>
    [MediaFact]
    public void Opens_the_media()
    {
        string[] types = [".dsk", ".po", ".do", ".d88", ".fdi", ".img", ".woz"];
        var problems = new List<string>();
        foreach (string path in Directory.EnumerateFiles(TestMedia.Root!, "*", SearchOption.AllDirectories)
            .Where(f => types.Contains(Path.GetExtension(f).ToLowerInvariant())))
        {
            string name = Path.GetFileName(path);
            var volumes = DiskImageFile.FindVolumes(File.ReadAllBytes(path));
            if (volumes.Count == 0)
                problems.Add($"{name}: no volume");
            if (volumes.Any(v => v.IsLayoutUncertain))
                problems.Add($"{name}: uncertain layout");
            foreach (var v in volumes)
            {
                output.WriteLine($"{name} | {v.DiskLabel} | {v.Image.FormatName} | {v.Directory.Name} {v.Directory.Date:yyyy-MM-dd} | {v.Directory.BlockCount} blocks, {v.FreeBlocks} free | code {v.CodeFileScore()}");
                foreach (var f in v.Directory.Files)
                {
                    output.WriteLine($"    {f.Name,-15} {f.Kind,-8} {f.Size,7} {f.Date:yyyy-MM-dd} {f.FirstBlock}-{f.EndBlock - 1}");
                    // A file that fills up the rest of the disk may go on past the end of a short image
                    if (f.EndBlock > v.Image.BlockCount && f != v.Directory.Files[^1])
                        problems.Add($"{name}: {f.Name} is cut off");
                }
            }
        }
        output.WriteLine(string.Join("\n", problems));
        Assert.DoesNotContain(problems, p => p.Contains("cut off") || p.Contains("uncertain"));
    }
}

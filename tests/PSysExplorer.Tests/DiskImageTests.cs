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

    /// <summary>Opens every image in the media folder. The listing goes to the test output, to check by eye.</summary>
    [MediaFact]
    public void Opens_the_media()
    {
        string[] types = [".dsk", ".po", ".do", ".d88", ".fdi", ".img"];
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

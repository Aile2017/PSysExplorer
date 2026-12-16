using PSysExplorer.Core.Disk;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer.Tests;

public class VolumeTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reads_the_directory_in_both_byte_orders(bool bigEndian)
    {
        int date = 3 | (14 << 4) | (87 << 9); // 14 March 1987
        var image = new TestVolume(300, "DISK1", bigEndian).Add("A.DATA", 5, new byte[700], date).Add("B.DATA", 5, new byte[512]);
        var volume = Assert.Single(DiskImageFile.FindVolumes(image.Bytes));
        var d = volume.Directory;
        Assert.Equal(bigEndian, d.IsBigEndian);
        Assert.Equal("DISK1", d.Name);
        Assert.Equal(300 - 6 - 3, volume.FreeBlocks);
        Assert.Equal(new FileEntry("A.DATA", FileKind.Data, 6, 8, 188, new DateOnly(1987, 3, 14)), d.Files[0]);
        Assert.Equal(700, volume.ReadFile(d.Files[0]).Length);
        Assert.Equal(512, d.Files[1].Size);
        Assert.Null(d.Files[1].Date);
    }

    [Fact]
    public void Overlapping_files_are_not_a_directory()
    {
        var image = new TestVolume(100).Add("A", 5, new byte[1024]).Add("B", 5, new byte[512]);
        image.Bytes[1024 + 52] = 7;
        Assert.Null(VolumeDirectory.TryParse(image.Bytes.AsSpan(1024, 2048)));
    }

    [Fact]
    public void A_file_past_the_end_of_the_image_is_an_error()
    {
        var image = new TestVolume(100).Add("A", 5, new byte[5120]);
        var volume = Assert.Single(DiskImageFile.FindVolumes(image.Bytes[..(10 * 512)]));
        Assert.Throws<InvalidDataException>(() => volume.ReadFile(volume.Directory.Files[0]));
    }

    [Fact]
    public void Text_is_expanded()
    {
        var file = new byte[3072];
        "HEADING"u8.CopyTo(file);
        "BEGIN\r\u0010$X;\r"u8.CopyTo(file.AsSpan(1024));
        "END.\r"u8.CopyTo(file.AsSpan(2048));
        Assert.Equal("BEGIN\r\n    X;\r\nEND.\r\n", TextFile.Decode(file));
    }

    [Theory]
    [InlineData("A/B.TEXT", true, "A_B.TEXT.txt")]
    [InlineData("A/B.TEXT", false, "A_B.TEXT")]
    [InlineData("..\\X", true, ".._X")]
    [InlineData("..", true, "_")]
    [InlineData("CON.CODE", true, "_CON.CODE")]
    public void Names_are_safe_on_Windows(string name, bool convert, string expected) =>
        Assert.Equal(expected, FileExtractor.WindowsName(new FileEntry(name, FileKind.Data, 6, 7, 512, null), convert));

    [Fact]
    public void Extracting_never_overwrites()
    {
        string folder = Directory.CreateTempSubdirectory("psys-test").FullName;
        try
        {
            var image = new TestVolume(100).Add("A.DATA", 5, [1, 2, 3]);
            var volume = Assert.Single(DiskImageFile.FindVolumes(image.Bytes));
            string first = FileExtractor.Extract(volume, volume.Directory.Files[0], folder, true);
            string second = FileExtractor.Extract(volume, volume.Directory.Files[0], folder, true);
            Assert.Equal(("A.DATA", "A (2).DATA"), (Path.GetFileName(first), Path.GetFileName(second)));
            Assert.Equal([1, 2, 3], File.ReadAllBytes(second));
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Hex_dump_has_the_address_bytes_and_characters() =>
        Assert.Equal("000000  41 00                                             A.\r\n", HexDump.Format([0x41, 0]));
}

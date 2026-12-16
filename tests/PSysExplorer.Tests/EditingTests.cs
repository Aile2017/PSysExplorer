using PSysExplorer.Core.Disk;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer.Tests;

public sealed class EditingTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("psys-test").FullName;

    public void Dispose() => Directory.Delete(_folder, true);

    private DiskImageFile Open(byte[] bytes, string name = "test.vol")
    {
        string path = Path.Combine(_folder, name);
        File.WriteAllBytes(path, bytes);
        var image = DiskImageFile.Open(path);
        image.IsEditable = true;
        return image;
    }

    private static byte[] Filled(int length, byte value)
    {
        var bytes = new byte[length];
        Array.Fill(bytes, value);
        return bytes;
    }

    private static string Layout(Volume v) => string.Join(" ", v.Directory.Files.Select(f => $"{f.Name}:{f.FirstBlock}-{f.EndBlock - 1}"));

    private static TestVolume ThreeFiles(bool bigEndian = false, bool duplicate = false) =>
        new TestVolume(30, "VOL", bigEndian, duplicate).Add("A", 5, Filled(1000, 1)).Add("B", 5, Filled(1500, 2)).Add("C", 5, Filled(600, 3));

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void Adds_deletes_renames_and_krunches(bool bigEndian, bool duplicate)
    {
        var image = Open(ThreeFiles(bigEndian, duplicate).Bytes);
        var v = image.Volumes[0];
        int s = v.Directory.EndBlock;
        image.Change(() => v.Delete([v.Find("A")!]));
        image.Change(() => v.Add("NEW.CODE", FileKind.Code, Filled(700, 9), new DateOnly(2026, 12, 16), false));
        image.Change(() => v.Rename(v.Find("C")!, "C.DATA"));
        image.Change(() => v.Delete([v.Find("B")!]));
        Assert.Equal($"NEW.CODE:{s}-{s + 1} C.DATA:{s + 5}-{s + 6}", Layout(v));
        image.Change(v.Krunch);

        var again = DiskImageFile.Open(image.FilePath).Volumes[0];
        Assert.Equal($"NEW.CODE:{s}-{s + 1} C.DATA:{s + 2}-{s + 3}", Layout(again));
        Assert.Equal(new DateOnly(2026, 12, 16), again.Directory.Files[0].Date);
        Assert.Equal(Filled(700, 9), again.ReadFile(again.Directory.Files[0]));
        Assert.Equal(Filled(600, 3), again.ReadFile(again.Directory.Files[1]));
        if (duplicate)
            Assert.Equal(again.Image.ReadBlocks(2, 4), again.Image.ReadBlocks(6, 4));
        Assert.Single(Directory.GetFiles(_folder, "*.bak_*"));
        Assert.Equal(2, Directory.GetFiles(_folder).Length);
    }

    [Fact]
    public void The_backup_is_the_original()
    {
        byte[] original = ThreeFiles().Bytes;
        var image = Open([.. original]);
        image.Change(() => image.Volumes[0].Delete([image.Volumes[0].Find("A")!]));
        Assert.Equal(original, File.ReadAllBytes(Directory.GetFiles(_folder, "*.bak_*").Single()));
    }

    [Fact]
    public void Krunch_leaves_bad_blocks_where_they_are()
    {
        var image = Open(new TestVolume(30).Add("A", 5, Filled(512, 1)).Add("X.BAD", 1, Filled(512, 0)).Add("C", 5, Filled(512, 3)).Bytes);
        var v = image.Volumes[0];
        image.Change(() => v.Delete([v.Find("A")!]));
        image.Change(v.Krunch);
        Assert.Equal("X.BAD:7-7 C:8-8", Layout(v));
    }

    [Fact]
    public void A_file_needs_free_blocks_in_one_piece()
    {
        // 22 blocks for files: 2 + 3 + 2 used, 15 free
        var image = Open(new TestVolume(28).Add("A", 5, Filled(5120, 1)).Add("B", 5, Filled(512, 2)).Add("C", 5, Filled(5120, 3)).Bytes);
        var v = image.Volumes[0];
        image.Change(() => v.Delete([v.Find("A")!]));
        Assert.Equal(11, v.FreeBlocks);
        Assert.Contains("Krunch", Assert.Throws<InvalidDataException>(() => v.Add("D", FileKind.Data, Filled(5632, 4), null, false)).Message);
        Assert.Contains("Not enough", Assert.Throws<InvalidDataException>(() => v.Add("D", FileKind.Data, Filled(6144, 4), null, false)).Message);
        image.Change(v.Krunch);
        image.Change(() => v.Add("D", FileKind.Data, Filled(5632, 4), null, false));
        Assert.Equal(0, v.FreeBlocks);
    }

    [Fact]
    public void Replacing_can_use_the_space_of_the_old_file()
    {
        var image = Open(new TestVolume(16).Add("A", 5, Filled(5120, 1)).Bytes);
        var v = image.Volumes[0];
        Assert.Throws<InvalidDataException>(() => v.Add("a", FileKind.Data, Filled(5000, 2), null, false));
        image.Change(() => v.Add("A", FileKind.Data, Filled(5000, 2), null, true));
        Assert.Equal(Filled(5000, 2), v.ReadFile(Assert.Single(v.Directory.Files)));
    }

    [Fact]
    public void A_replaced_file_stays_in_its_place_if_it_fits()
    {
        var image = Open(ThreeFiles().Bytes); // A:6-7 B:8-10 C:11-12
        var v = image.Volumes[0];
        image.Change(() => v.Delete([v.Find("A")!]));
        image.Change(() => v.Add("B", FileKind.Data, Filled(600, 4), null, true));
        Assert.Equal("B:8-9 C:11-12", Layout(v));
        image.Change(() => v.Add("B", FileKind.Data, Filled(2000, 5), null, true));
        Assert.Equal("B:6-9 C:11-12", Layout(v));
        Assert.Equal(Filled(2000, 5), v.ReadFile(v.Find("B")!));
        Assert.Equal(Filled(600, 3), v.ReadFile(v.Find("C")!));
    }

    [Fact]
    public void Blocks_that_the_image_does_not_have_are_not_free()
    {
        var bytes = ThreeFiles().Bytes[..(20 * 512)];
        Assert.Equal(20 - 6 - 7, Open(bytes).Volumes[0].FreeBlocks);
    }

    [Fact]
    public void The_directory_holds_77_files()
    {
        var image = Open(new TestVolume(200).Bytes);
        var v = image.Volumes[0];
        image.Change(() =>
        {
            for (int i = 0; i < 77; i++)
                v.Add($"F{i}", FileKind.Data, [1], null, false);
        });
        Assert.Throws<InvalidDataException>(() => v.Add("LAST", FileKind.Data, [1], null, false));
        Assert.Equal(77, DiskImageFile.Open(image.FilePath).Volumes[0].Directory.Files.Count);
    }

    [Fact]
    public void A_failed_change_leaves_everything_as_it_was()
    {
        var image = Open(ThreeFiles().Bytes);
        var v = image.Volumes[0];
        string layout = Layout(v);
        Assert.Throws<IOException>(() => image.Change(() =>
        {
            v.Delete([v.Find("A")!]);
            throw new IOException();
        }));
        Assert.Equal(layout, Layout(v));

        // Another program has written to the file
        byte[] other = File.ReadAllBytes(image.FilePath);
        other[^1] ^= 1;
        File.WriteAllBytes(image.FilePath, other);
        Assert.Throws<IOException>(() => image.Change(() => v.Delete([v.Find("A")!])));
        Assert.Equal(layout, Layout(v));
        Assert.Equal(other, File.ReadAllBytes(image.FilePath));
    }

    [Fact]
    public void Images_are_read_only_until_editing_is_allowed()
    {
        var image = Open(ThreeFiles().Bytes);
        image.IsEditable = false;
        Assert.Throws<InvalidOperationException>(() => image.Change(() => { }));
    }

    [Fact]
    public void A_change_that_would_make_the_format_unclear_is_refused()
    {
        // Only the code file shows that side 1 is in reverse order
        byte[] linear = new TestVolume(640).Add("FIRST.DATA", 5, new byte[4096]).Add("MAIN.CODE", 2, TestVolume.Code()).Bytes;
        var tracks = new byte[linear.Length];
        for (int t = 0; t < 80; t++)
            Array.Copy(linear, t * 4096, tracks, (t < 40 ? t * 2 : (79 - t) * 2 + 1) * 4096, 4096);
        var image = Open(tracks);
        var v = image.Volumes[0];
        Assert.Throws<InvalidDataException>(() => image.Change(() => v.Delete([v.Find("MAIN.CODE")!])));
        Assert.Equal(2, v.Directory.Files.Count);
        Assert.Equal(tracks, File.ReadAllBytes(image.FilePath));
    }

    [Fact]
    public void The_last_file_of_a_volume_inside_a_disk_can_be_deleted()
    {
        var image = Open([.. new byte[4096], .. new TestVolume(30).Add("A", 5, [1]).Bytes]);
        image.Change(() => image.Volumes[0].Delete(image.Volumes[0].Directory.Files));
        Assert.Empty(DiskImageFile.Open(image.FilePath).Volumes[0].Directory.Files);
    }

    [Fact]
    public void Overwriting_changes_only_the_file()
    {
        var image = Open(ThreeFiles().Bytes);
        var v = image.Volumes[0];
        byte[] before = File.ReadAllBytes(image.FilePath);
        before[8 * 512 + 100] = 77;
        image.Change(() =>
        {
            byte[] b = v.ReadFile(v.Find("B")!);
            b[100] = 77;
            v.Overwrite(v.Find("B")!, b);
        });
        Assert.Equal(before, File.ReadAllBytes(image.FilePath));
    }

    [Theory]
    [InlineData("abc.text", "ABC.TEXT")]
    [InlineData("a long file name.text", "ALONGFILEN.TEXT")]
    [InlineData("日本", "FILE")]
    [InlineData("A$B:C", "ABC")]
    public void Suggests_names_that_are_allowed(string name, string expected)
    {
        Assert.Equal(expected, Volume.SuggestName(name));
        Assert.True(Volume.IsValidName(expected));
        Assert.False(Volume.IsValidName(name));
    }

    [Fact]
    public void Text_goes_there_and_back()
    {
        string text = string.Concat(Enumerable.Range(0, 200).Select(i => new string(' ', i % 40) + $"LINE {i}\r\n"));
        byte[] file = TextFile.Encode(text);
        Assert.Equal(0, file.Length % 1024);
        Assert.Equal(text, TextFile.Decode(file));
        Assert.Throws<InvalidDataException>(() => TextFile.Encode("日本"));
        Assert.Throws<InvalidDataException>(() => TextFile.Encode(new string('A', 1024)));
    }

    [Fact]
    public void Windows_text_files_become_TEXT_files()
    {
        string path = Path.Combine(_folder, "a.txt");
        File.WriteAllText(path, "HELLO\n");
        var converted = FileImporter.Read(path, true);
        Assert.Equal(("A.TEXT", FileKind.Text, 2048), (converted.Name, converted.Kind, converted.Contents.Length));
        var raw = FileImporter.Read(path, false);
        Assert.Equal(("A.TXT", FileKind.Data, 6), (raw.Name, raw.Kind, raw.Contents.Length));
    }

    [Fact]
    public void Files_that_are_too_large_are_not_read()
    {
        string path = Path.Combine(_folder, "large.txt");
        using (var file = File.Create(path))
            file.SetLength(65535 * 512 + 1);
        Assert.Throws<InvalidDataException>(() => FileImporter.Read(path, true));
        Assert.Throws<InvalidDataException>(() => FileImporter.Read(path, false));
    }

    [Theory]
    [InlineData("A.CODE", FileKind.Code)]
    [InlineData("A.TEXT", FileKind.Text)]
    [InlineData("CODE", FileKind.Data)]
    public void The_name_decides_the_type(string name, FileKind kind) => Assert.Equal(kind, FileImporter.KindOf(name));

    /// <summary>
    /// On a copy of every real image: writes back each file and adds and deletes one where there is room.
    /// Writing back must not change a byte, which shows that the writing matches the reading in every format.
    /// </summary>
    [MediaFact]
    public void Edits_copies_of_the_media()
    {
        int edited = 0;
        foreach (string path in Directory.EnumerateFiles(TestMedia.Root!, "*", SearchOption.AllDirectories))
        {
            if (new FileInfo(path).Length > 2_000_000 || !new[] { ".dsk", ".d88", ".fdi", ".img" }.Contains(Path.GetExtension(path).ToLowerInvariant()))
                continue;
            byte[] original = File.ReadAllBytes(path);
            if (DiskImageFile.FindVolumes(original).Count == 0)
                continue;
            var image = Open(original, Path.GetFileName(path));
            foreach (var v in image.Volumes.Where(v => !v.IsWriteProtected))
            {
                byte[] before = File.ReadAllBytes(image.FilePath);
                image.Change(() =>
                {
                    foreach (var f in v.Directory.Files.Where(f => f.EndBlock <= v.Image.BlockCount))
                        v.Overwrite(f, v.ReadFile(f));
                });
                Assert.Equal(before, File.ReadAllBytes(image.FilePath));
                if (v.FreeBlocks < 3)
                    continue;
                var files = v.Directory.Files.ToDictionary(f => f.Name, f => f.EndBlock <= v.Image.BlockCount ? v.ReadFile(f) : null);
                image.Change(() => v.Add("ADDED.DATA", FileKind.Data, Filled(513, 7), null, false));
                if (v.Directory.Files.All(f => f.EndBlock <= v.Image.BlockCount))
                    image.Change(v.Krunch);
                var again = DiskImageFile.Open(image.FilePath).Volumes.Single(x => x.Find("ADDED.DATA") != null);
                Assert.Equal(Filled(513, 7), again.ReadFile(again.Find("ADDED.DATA")!));
                foreach (var (name, contents) in files)
                    if (contents != null)
                        Assert.Equal(contents, again.ReadFile(again.Find(name)!));
                edited++;
            }
        }
        Assert.True(edited > 5, $"only {edited} volumes had room");
    }
}

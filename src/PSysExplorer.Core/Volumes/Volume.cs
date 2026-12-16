using PSysExplorer.Core.Code;
using PSysExplorer.Core.Disk;

namespace PSysExplorer.Core.Volumes;

/// <summary>
/// A p-System volume in a disk image.
/// The methods that change it (in Volume.Editing.cs) are to be called inside <see cref="DiskImageFile.Change"/>.
/// </summary>
public sealed partial class Volume(IBlockImage image, VolumeDirectory directory, string? diskLabel, bool isWriteProtected = false)
{
    public IBlockImage Image { get; } = image;
    public VolumeDirectory Directory { get; private set; } = directory;

    /// <summary>Which disk it is on, in formats with several disks in one file.</summary>
    public string? DiskLabel { get; } = diskLabel;

    /// <summary>The image says that the disk is write-protected, or its format cannot be written.</summary>
    public bool IsWriteProtected { get; } = isWriteProtected || !image.CanWrite;

    /// <summary>
    /// Another way to lay out the blocks fits just as well, so the files may read wrongly.
    /// Such a volume cannot be changed, because the wrong blocks could be overwritten.
    /// </summary>
    public bool IsLayoutUncertain { get; internal set; }

    /// <summary>The end of the blocks that can be used: some volumes claim more blocks than the image has.</summary>
    private int UsableEnd => Math.Min(Directory.BlockCount, Image.BlockCount);

    public int FreeBlocks => Gaps(Directory.Files).Sum(g => g.Length);

    public static Volume? TryOpen(IBlockImage image, string? diskLabel, bool isWriteProtected = false)
    {
        if (image.BlockCount < VolumeDirectory.FirstBlock + 4)
            return null;
        var directory = VolumeDirectory.TryParse(image.ReadBlocks(VolumeDirectory.FirstBlock, 4));
        return directory == null ? null : new Volume(image, directory, diskLabel, isWriteProtected);
    }

    /// <summary>The contents of a file, without the unused end of the last block.</summary>
    /// <exception cref="InvalidDataException">The image ends before the file does, or a block is damaged.</exception>
    public byte[] ReadFile(FileEntry file)
    {
        if (file.EndBlock > Image.BlockCount)
            throw new InvalidDataException(L.F("{0} continues past the end of the disk image.", file.Name));
        for (int b = file.FirstBlock; b < file.EndBlock; b++)
            if (!Image.CanRead(b))
                throw new InvalidDataException(L.F("{0} cannot be read: block {1} is damaged in the disk image.", file.Name, b));
        return Image.ReadBlocks(file.FirstBlock, file.BlockCount)[..file.Size];
    }

    /// <summary>Whether all blocks of the file are in the image and undamaged.</summary>
    public bool CanRead(FileEntry file) => Enumerable.Range(file.FirstBlock, file.BlockCount).All(Image.CanRead);

    /// <summary>
    /// Shows whether the blocks are in the right order: a point for each code file that reads correctly and for each
    /// of its segments with procedures, minus one for each code file that does not. The segments count because
    /// the beginning of a file can be in the right place in a wrong layout.
    /// </summary>
    public int CodeFileScore()
    {
        int score = 0;
        foreach (var file in Directory.Files.Where(f => f.Kind == FileKind.Code))
        {
            var code = CanRead(file) ? CodeFile.TryParse(ReadFile(file), Directory.IsBigEndian) : null;
            score += code == null ? -1 : 1 + code.Segments.Count(s => s.Procedures.Count > 0);
        }
        return score;
    }
}

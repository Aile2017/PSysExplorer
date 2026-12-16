using PSysExplorer.Core.Disk;

namespace PSysExplorer.Core.Volumes;

/// <summary>A p-System volume in a disk image.</summary>
/// <param name="DiskLabel">Which disk it is on, in formats with several disks in one file.</param>
public sealed record Volume(IBlockImage Image, VolumeDirectory Directory, string? DiskLabel)
{
    public static Volume? TryOpen(IBlockImage image, string? diskLabel)
    {
        if (image.BlockCount < VolumeDirectory.FirstBlock + 4)
            return null;
        var directory = VolumeDirectory.TryParse(image.ReadBlocks(VolumeDirectory.FirstBlock, 4));
        return directory == null ? null : new Volume(image, directory, diskLabel);
    }

    /// <summary>The contents of a file, without the unused end of the last block.</summary>
    /// <exception cref="InvalidDataException">The image ends before the file does.</exception>
    public byte[] ReadFile(FileEntry file)
    {
        if (file.EndBlock > Image.BlockCount)
            throw new InvalidDataException(L.F("{0} continues past the end of the disk image.", file.Name));
        return Image.ReadBlocks(file.FirstBlock, file.BlockCount)[..file.Size];
    }

    /// <summary>Code files that read correctly minus those that do not: shows whether the blocks are in the right order.</summary>
    public int CodeFileScore()
    {
        int score = 0;
        foreach (var file in Directory.Files.Where(f => f.Kind == FileKind.Code))
            score += file.EndBlock <= Image.BlockCount && HasSegmentDictionary(ReadFile(file)) ? 1 : -1;
        return score;
    }

    /// <summary>
    /// Block 0 of a code file: 16 entries of (first block, length in bytes), then 16 names of 8 characters.
    /// </summary>
    private bool HasSegmentDictionary(byte[] code)
    {
        if (code.Length < 512)
            return false;
        bool any = false;
        for (int i = 0; i < 16; i++)
        {
            int block = VolumeDirectory.Word(code, i * 4, Directory.IsBigEndian);
            int length = VolumeDirectory.Word(code, i * 4 + 2, Directory.IsBigEndian);
            if (length == 0)
                continue;
            if (block != 0 && block * 512 + length > code.Length) // block 0: a data segment, which has no code
                return false;
            if (code.AsSpan(64 + i * 8, 8).IndexOfAnyExceptInRange((byte)0x20, (byte)0x7E) >= 0)
                return false;
            any |= block != 0;
        }
        return any;
    }
}

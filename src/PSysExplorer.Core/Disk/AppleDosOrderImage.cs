namespace PSysExplorer.Core.Disk;

/// <summary>
/// A 140KB Apple II image (DOS 3.3 sector order, .dsk/.do).
/// p-System block b is in track b/8, ProDOS logical sectors 2k and 2k+1 (k = b%8).
/// ProDOS logical sectors are converted to DOS 3.3 logical sectors.
/// </summary>
public sealed class AppleDosOrderImage : IBlockImage
{
    public const int ImageSize = 35 * 16 * 256;

    private static readonly int[] ProDosToDos = [0, 14, 13, 12, 11, 10, 9, 8, 7, 6, 5, 4, 3, 2, 1, 15];

    public AppleDosOrderImage(byte[] fileBytes)
    {
        if (fileBytes.Length != ImageSize)
            throw new ArgumentException(L.T("Not an Apple II 140 KB image."), nameof(fileBytes));
        FileBytes = fileBytes;
    }

    public string FormatName => L.T("Apple II (DOS 3.3 order .dsk)");
    private byte[] FileBytes { get; }
    public int BlockCount => 280;

    public void ReadBlock(int block, Span<byte> destination)
    {
        var (a, b) = SectorOffsets(block);
        FileBytes.AsSpan(a, 256).CopyTo(destination);
        FileBytes.AsSpan(b, 256).CopyTo(destination[256..]);
    }

    public void WriteBlock(int block, ReadOnlySpan<byte> source)
    {
        var (a, b) = SectorOffsets(block);
        source[..256].CopyTo(FileBytes.AsSpan(a));
        source.Slice(256, 256).CopyTo(FileBytes.AsSpan(b));
    }

    private (int, int) SectorOffsets(int block)
    {
        if (block < 0 || block >= BlockCount)
            throw new ArgumentOutOfRangeException(nameof(block));
        int track = block / 8;
        int k = block % 8;
        return ((track * 16 + ProDosToDos[2 * k]) * 256, (track * 16 + ProDosToDos[2 * k + 1]) * 256);
    }
}

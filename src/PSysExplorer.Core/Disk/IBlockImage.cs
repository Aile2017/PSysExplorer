namespace PSysExplorer.Core.Disk;

/// <summary>
/// Reads a disk image as p-System 512-byte blocks. The differences between image formats are handled here.
/// There is deliberately no way to write: the program never changes a disk image.
/// </summary>
public interface IBlockImage
{
    /// <summary>A description of the format (for the screen).</summary>
    string FormatName { get; }

    int BlockCount { get; }

    void ReadBlock(int block, Span<byte> destination);
}

public static class BlockImageExtensions
{
    public const int BlockSize = 512;

    /// <summary>Reads whole blocks.</summary>
    public static byte[] ReadBlocks(this IBlockImage image, int firstBlock, int count)
    {
        var result = new byte[count * BlockSize];
        for (int i = 0; i < count; i++)
            image.ReadBlock(firstBlock + i, result.AsSpan(i * BlockSize, BlockSize));
        return result;
    }
}

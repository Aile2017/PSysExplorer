namespace PSysExplorer.Core.Disk;

/// <summary>
/// Reads and writes a disk image as p-System 512-byte blocks. The differences between image formats are handled here.
/// Writing only changes the bytes in memory; <see cref="DiskImageFile.Change"/> saves them.
/// </summary>
public interface IBlockImage
{
    /// <summary>A description of the format (for the screen).</summary>
    string FormatName { get; }

    int BlockCount { get; }

    /// <summary>Whether blocks can be written in this format.</summary>
    bool CanWrite => true;

    /// <summary>False for a block past the end of the image, and for one that is damaged where the format can show that.</summary>
    bool CanRead(int block) => block >= 0 && block < BlockCount;

    void ReadBlock(int block, Span<byte> destination);

    void WriteBlock(int block, ReadOnlySpan<byte> source);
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

    /// <summary>Writes whole blocks. The rest of the last block is filled with zeros.</summary>
    public static void WriteBlocks(this IBlockImage image, int firstBlock, ReadOnlySpan<byte> data)
    {
        Span<byte> block = stackalloc byte[BlockSize];
        for (int done = 0; done < data.Length; done += BlockSize)
        {
            block.Clear();
            data[done..Math.Min(done + BlockSize, data.Length)].CopyTo(block);
            image.WriteBlock(firstBlock + done / BlockSize, block);
        }
    }
}

namespace PSysExplorer.Core.Disk;

/// <summary>An image whose blocks follow one another: block b is at <c>BaseOffset + b * 512</c>.</summary>
public sealed class LinearImage : IBlockImage
{
    private readonly byte[] _bytes;

    public LinearImage(byte[] bytes, int baseOffset, string formatName)
    {
        if (baseOffset < 0 || baseOffset > bytes.Length)
            throw new ArgumentOutOfRangeException(nameof(baseOffset));
        _bytes = bytes;
        BaseOffset = baseOffset;
        FormatName = formatName;
    }

    public string FormatName { get; }
    public int BaseOffset { get; }
    public int BlockCount => (_bytes.Length - BaseOffset) / BlockImageExtensions.BlockSize;

    public void ReadBlock(int block, Span<byte> destination) => Block(block).CopyTo(destination);

    public void WriteBlock(int block, ReadOnlySpan<byte> source) => source.CopyTo(Block(block));

    private Span<byte> Block(int block)
    {
        if (block < 0 || block >= BlockCount)
            throw new ArgumentOutOfRangeException(nameof(block));
        return _bytes.AsSpan(BaseOffset + block * BlockImageExtensions.BlockSize, BlockImageExtensions.BlockSize);
    }
}

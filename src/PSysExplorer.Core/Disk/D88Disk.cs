using System.Buffers.Binary;
using System.Text;

namespace PSysExplorer.Core.Disk;

/// <summary>
/// One disk in D88 format. One file can hold several disks one after another.
/// <list type="bullet">
/// <item>Header (0x2B0 bytes): +0 disk name (17), +0x1A write-protected (0x10), +0x1B media, +0x1C disk size, +0x20 table of track positions (up to 164 entries)</item>
/// <item>Sector: a 16-byte heading (C, H, R, N, +4 sectors in the track, +14 data size) followed by the data</item>
/// </list>
/// </summary>
/// <param name="Name">The disk name in the header.</param>
/// <param name="MediaName">2D, 2DD, 2HD, ...</param>
/// <param name="Sectors">The sector data in the order of the track table, and within a track in the order of the sector number R.</param>
public sealed record D88Disk(string Name, string MediaName, bool IsWriteProtected, IReadOnlyList<D88Sector> Sectors)
{
    private const int HeaderSize = 0x2B0;
    private const int TrackTable = 0x20;
    private const int MaxTracks = 164;
    private const int SectorHeaderSize = 16;

    /// <summary>The list of disks if the whole file reads as D88; null if it is not D88.</summary>
    public static IReadOnlyList<D88Disk>? TryParse(byte[] file)
    {
        var disks = new List<D88Disk>();
        int pos = 0;
        while (pos < file.Length)
        {
            if (file.Length - pos < HeaderSize)
                return null;
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(pos + 0x1C));
            if (size < HeaderSize || size > file.Length - pos)
                return null;
            var disk = ParseDisk(file.AsSpan(pos, (int)size), pos);
            if (disk == null)
                return null;
            disks.Add(disk);
            pos += (int)size;
        }
        return disks.Count > 0 ? disks : null;
    }

    private static D88Disk? ParseDisk(ReadOnlySpan<byte> disk, int diskOffset)
    {
        var sectors = new List<D88Sector>();
        int position = 0;
        uint firstTrack = HeaderSize;
        bool any = false;
        for (int t = 0; t < MaxTracks; t++)
        {
            int entry = TrackTable + t * 4;
            if (entry + 4 > firstTrack)
                break; // In formats with a shorter table the track data starts earlier
            uint offset = BinaryPrimitives.ReadUInt32LittleEndian(disk[entry..]);
            if (offset == 0)
                continue;
            if (offset < TrackTable + 4 || offset > disk.Length - SectorHeaderSize)
                return null;
            firstTrack = Math.Min(firstTrack, offset);
            any = true;

            int o = (int)offset;
            int count = BinaryPrimitives.ReadUInt16LittleEndian(disk[(o + 4)..]);
            var track = new List<(int R, int Start, int Length)>();
            for (int s = 0; s < count; s++)
            {
                if (o + SectorHeaderSize > disk.Length)
                    return null;
                int length = BinaryPrimitives.ReadUInt16LittleEndian(disk[(o + 14)..]);
                int start = o + SectorHeaderSize;
                if (length > disk.Length - start)
                    return null;
                track.Add((disk[o + 2], start, length));
                o = start + length;
            }
            // A copy-protected track may repeat a sector number: the first one is used.
            foreach (var sector in track.DistinctBy(x => x.R).OrderBy(x => x.R))
            {
                sectors.Add(new D88Sector(position, diskOffset + sector.Start, sector.Length));
                position += sector.Length;
            }
            // Only tracks that lie over each other can hold more than the whole disk
            if (position > disk.Length)
                return null;
        }
        if (!any)
            return null;

        string name = Encoding.Latin1.GetString(disk[..17]).Split('\0')[0].Trim();
        string media = disk[0x1B] switch
        {
            0x00 => "2D",
            0x10 => "2DD",
            0x20 => "2HD",
            0x30 => "1D",
            0x40 => "1DD",
            byte m => $"0x{m:X2}",
        };
        return new D88Disk(name, media, (disk[0x1A] & 0x10) != 0, sectors);
    }

    /// <summary>A copy of the sector data joined in order.</summary>
    public byte[] ReadAll(byte[] file)
    {
        var data = new byte[Sectors.Sum(s => s.Length)];
        foreach (var s in Sectors)
            Array.Copy(file, s.FileOffset, data, s.Position, s.Length);
        return data;
    }
}

/// <param name="Position">Where the sector is in the joined data.</param>
/// <param name="FileOffset">Where its data is in the file.</param>
public readonly record struct D88Sector(int Position, int FileOffset, int Length);

/// <summary>The blocks of one D88 disk. Block b is at <c>baseOffset + b * 512</c> of the joined sector data.</summary>
public sealed class D88Image : IBlockImage
{
    private readonly byte[] _file;
    private readonly IReadOnlyList<D88Sector> _sectors;
    private readonly int _baseOffset;

    public D88Image(byte[] file, D88Disk disk, int baseOffset)
    {
        _file = file;
        _sectors = [.. disk.Sectors.Where(s => s.Length > 0)];
        _baseOffset = baseOffset;
        BlockCount = (disk.Sectors.Sum(s => s.Length) - baseOffset) / BlockImageExtensions.BlockSize;
        FormatName = DiskImageFile.FormatAt($"D88 {disk.MediaName}", baseOffset);
    }

    public string FormatName { get; }
    public int BlockCount { get; }

    public void ReadBlock(int block, Span<byte> destination)
    {
        foreach (var (file, inBlock, length) in Parts(block))
            _file.AsSpan(file, length).CopyTo(destination[inBlock..]);
    }

    public void WriteBlock(int block, ReadOnlySpan<byte> source)
    {
        foreach (var (file, inBlock, length) in Parts(block))
            source.Slice(inBlock, length).CopyTo(_file.AsSpan(file));
    }

    /// <summary>The pieces of the file that make up a block.</summary>
    private List<(int File, int InBlock, int Length)> Parts(int block)
    {
        if (block < 0 || block >= BlockCount)
            throw new ArgumentOutOfRangeException(nameof(block));
        int start = _baseOffset + block * BlockImageExtensions.BlockSize, end = start + BlockImageExtensions.BlockSize;

        int low = 0, high = _sectors.Count - 1;
        while (low < high) // the last sector that starts at or before the block
        {
            int middle = (low + high + 1) / 2;
            if (_sectors[middle].Position <= start)
                low = middle;
            else
                high = middle - 1;
        }
        var parts = new List<(int, int, int)>();
        for (int position = start; position < end; low++)
        {
            var s = _sectors[low];
            int skip = position - s.Position, length = Math.Min(s.Length - skip, end - position);
            parts.Add((s.FileOffset + skip, position - start, length));
            position += length;
        }
        return parts;
    }
}

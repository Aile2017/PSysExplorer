using System.Buffers.Binary;
using System.Text;

namespace PSysExplorer.Core.Disk;

/// <summary>
/// One disk in D88 format. One file can hold several disks one after another.
/// <list type="bullet">
/// <item>Header (0x2B0 bytes): +0 disk name (17), +0x1B media, +0x1C disk size, +0x20 table of track positions (up to 164 entries)</item>
/// <item>Sector: a 16-byte heading (C, H, R, N, +4 sectors in the track, +14 data size) followed by the data</item>
/// </list>
/// </summary>
/// <param name="Name">The disk name in the header.</param>
/// <param name="MediaName">2D, 2DD, 2HD, ...</param>
/// <param name="Data">The sector data joined in the order of the track table, and within a track in the order of the sector number R.</param>
public sealed record D88Disk(string Name, string MediaName, byte[] Data)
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
            var disk = ParseDisk(file.AsSpan(pos, (int)size));
            if (disk == null)
                return null;
            disks.Add(disk);
            pos += (int)size;
        }
        return disks.Count > 0 ? disks : null;
    }

    private static D88Disk? ParseDisk(ReadOnlySpan<byte> disk)
    {
        var data = new MemoryStream();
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
                data.Write(disk.Slice(sector.Start, sector.Length));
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
        return new D88Disk(name, media, data.ToArray());
    }
}

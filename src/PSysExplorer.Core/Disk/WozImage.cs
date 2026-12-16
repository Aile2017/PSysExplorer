using System.Buffers.Binary;

namespace PSysExplorer.Core.Disk;

/// <summary>
/// A 5.25-inch Apple II disk in WOZ format (versions 1 and 2), which holds the bits of each track as the drive reads them.
/// Only 16-sector tracks are read. Such an image cannot be changed.
/// <list type="bullet">
/// <item>Header (12 bytes): "WOZ1" or "WOZ2", FF 0A 0D 0A, CRC. Then chunks: a 4-byte name, a 4-byte size and the data</item>
/// <item>INFO: +1 disk type (1 = 5.25 inch, 2 = 3.5 inch)</item>
/// <item>TMAP: for each quarter track, the number of its entry in TRKS (FF = none)</item>
/// <item>TRKS, version 1: entries of 6656 bytes, with the bits at +0 and their number at +6648</item>
/// <item>TRKS, version 2: entries of 8 bytes: first 512-byte block in the file, number of blocks, number of bits</item>
/// </list>
/// </summary>
public sealed class WozImage : IBlockImage
{
    private const int Tracks = 35;
    private const int SectorsPerTrack = 16;
    private const int SectorSize = 256;
    private const int MaxTrackBits = 1 << 17; // a real track has about 51,000

    /// <summary>The 64 disk bytes that stand for the values 0 to 63.</summary>
    private static ReadOnlySpan<byte> DiskBytes =>
    [
        0x96, 0x97, 0x9A, 0x9B, 0x9D, 0x9E, 0x9F, 0xA6, 0xA7, 0xAB, 0xAC, 0xAD, 0xAE, 0xAF, 0xB2, 0xB3,
        0xB4, 0xB5, 0xB6, 0xB7, 0xB9, 0xBA, 0xBB, 0xBC, 0xBD, 0xBE, 0xBF, 0xCB, 0xCD, 0xCE, 0xCF, 0xD3,
        0xD6, 0xD7, 0xD9, 0xDA, 0xDB, 0xDC, 0xDD, 0xDE, 0xDF, 0xE5, 0xE6, 0xE7, 0xE9, 0xEA, 0xEB, 0xEC,
        0xED, 0xEE, 0xEF, 0xF2, 0xF3, 0xF4, 0xF5, 0xF6, 0xF7, 0xF9, 0xFA, 0xFB, 0xFC, 0xFD, 0xFE, 0xFF,
    ];

    /// <summary>The sectors by track and physical sector number; null if a sector could not be read.</summary>
    private readonly byte[]?[] _sectors = new byte[Tracks * SectorsPerTrack][];

    private WozImage() { }

    public string FormatName => "Apple II WOZ";
    public int BlockCount => Tracks * SectorsPerTrack / 2;
    public bool CanWrite => false;

    public static bool IsWoz(ReadOnlySpan<byte> file) =>
        file.Length >= 12 && (file.StartsWith("WOZ1"u8) || file.StartsWith("WOZ2"u8)) && file[4..8].SequenceEqual((ReadOnlySpan<byte>)[0xFF, 0x0A, 0x0D, 0x0A]);

    /// <summary>Null if it is not the image of a 5.25-inch disk.</summary>
    public static WozImage? TryParse(byte[] file)
    {
        if (!IsWoz(file))
            return null;
        ReadOnlySpan<byte> info = default, map = default, tracks = default;
        for (int p = 12; p + 8 <= file.Length;)
        {
            var name = file.AsSpan(p, 4);
            uint size = BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(p + 4));
            p += 8;
            if (size > file.Length - p)
                break;
            var data = file.AsSpan(p, (int)size);
            if (name.SequenceEqual("INFO"u8))
                info = data;
            else if (name.SequenceEqual("TMAP"u8))
                map = data;
            else if (name.SequenceEqual("TRKS"u8))
                tracks = data;
            p += (int)size;
        }
        if (info.Length < 2 || info[1] != 1 || map.Length < Tracks * 4)
            return null;

        var image = new WozImage();
        for (int t = 0; t < Tracks; t++)
        {
            int entry = map[t * 4];
            if (entry != 0xFF)
                image.ReadTrack(t, TrackBits(file, tracks, entry, out int bits), bits);
        }
        return image;
    }

    public bool CanRead(int block)
    {
        if (block < 0 || block >= BlockCount)
            return false;
        var (a, b) = Sectors(block);
        return _sectors[a] != null && _sectors[b] != null;
    }

    /// <summary>A sector that could not be read is given as zeros.</summary>
    public void ReadBlock(int block, Span<byte> destination)
    {
        if (block < 0 || block >= BlockCount)
            throw new ArgumentOutOfRangeException(nameof(block));
        var (a, b) = Sectors(block);
        destination[..BlockImageExtensions.BlockSize].Clear();
        _sectors[a]?.CopyTo(destination);
        _sectors[b]?.CopyTo(destination[SectorSize..]);
    }

    public void WriteBlock(int block, ReadOnlySpan<byte> source) => throw new NotSupportedException();

    /// <summary>The halves of a block are two physical sectors apart; blocks 0 to 3 of a track use the even sectors, 4 to 7 the odd ones.</summary>
    private static (int, int) Sectors(int block)
    {
        int k = block % 8;
        int first = block / 8 * SectorsPerTrack + k % 4 * 4 + k / 4;
        return (first, first + 2);
    }

    private static ReadOnlySpan<byte> TrackBits(byte[] file, ReadOnlySpan<byte> tracks, int entry, out int bits)
    {
        bits = 0;
        long start, length, count;
        ReadOnlySpan<byte> source;
        if (file[3] == '1')
        {
            const int entrySize = 6656, countOffset = 6648;
            if ((entry + 1) * entrySize > tracks.Length)
                return default;
            source = tracks;
            start = entry * entrySize;
            length = 6646;
            count = BinaryPrimitives.ReadUInt16LittleEndian(tracks[((int)start + countOffset)..]);
        }
        else
        {
            if ((entry + 1) * 8 > tracks.Length)
                return default;
            var e = tracks.Slice(entry * 8, 8);
            source = file;
            start = BinaryPrimitives.ReadUInt16LittleEndian(e) * 512L;
            length = BinaryPrimitives.ReadUInt16LittleEndian(e[2..]) * 512L;
            count = BinaryPrimitives.ReadUInt32LittleEndian(e[4..]);
        }
        if (start + length > source.Length || count > length * 8 || count > MaxTrackBits)
            return default;
        bits = (int)count;
        return source.Slice((int)start, (int)length);
    }

    private void ReadTrack(int track, ReadOnlySpan<byte> data, int bits)
    {
        // Two turns of the disk, so that a sector that goes on past the end of the data is read whole.
        // As in the drive, a byte is complete when its top bit is 1.
        var bytes = new List<byte>(bits / 4);
        int value = 0;
        for (int i = 0; i < bits * 2; i++)
        {
            int bit = i % bits;
            value = value << 1 | data[bit / 8] >> (7 - bit % 8) & 1;
            if (value >= 0x80)
            {
                bytes.Add((byte)value);
                value = 0;
            }
        }

        // Address field: D5 AA 96, then volume, track, sector and checksum in two bytes each.
        // Data field: D5 AA AD, then 342 bytes and a checksum.
        ReadOnlySpan<byte> d = [.. bytes];
        int sector = -1;
        for (int p = 0; p + 3 <= d.Length; p++)
        {
            if (d[p] != 0xD5 || d[p + 1] != 0xAA)
                continue;
            if (d[p + 2] == 0x96)
            {
                sector = -1;
                if (p + 11 > d.Length)
                    break;
                int volume = Pair(d, p + 3), t = Pair(d, p + 5), s = Pair(d, p + 7);
                if ((volume ^ t ^ s) == Pair(d, p + 9) && t == track && s < SectorsPerTrack)
                    sector = s;
            }
            else if (d[p + 2] == 0xAD && sector >= 0)
            {
                if (p + 3 + 343 <= d.Length)
                    _sectors[track * SectorsPerTrack + sector] ??= DecodeData(d.Slice(p + 3, 343));
                sector = -1;
            }
        }

        static int Pair(ReadOnlySpan<byte> d, int p) => (d[p] << 1 | 1) & d[p + 1];
    }

    /// <summary>
    /// Each byte stands for 6 bits, combined by XOR with the one before. The first 86 values hold the low 2 bits of
    /// three bytes each, with the two bits swapped; the other 256 hold the high 6 bits.
    /// </summary>
    /// <returns>Null if the data is damaged.</returns>
    private static byte[]? DecodeData(ReadOnlySpan<byte> disk)
    {
        Span<byte> values = stackalloc byte[342];
        int previous = 0;
        for (int i = 0; i < 343; i++)
        {
            int six = DiskBytes.IndexOf(disk[i]);
            if (six < 0)
                return null;
            previous ^= six;
            if (i < 342)
                values[i] = (byte)previous;
        }
        if (previous != 0)
            return null;

        var sector = new byte[SectorSize];
        for (int i = 0; i < SectorSize; i++)
        {
            int low = values[i % 86] >> (i / 86 * 2);
            sector[i] = (byte)(values[86 + i] << 2 | (low & 1) << 1 | low >> 1 & 1);
        }
        return sector;
    }
}

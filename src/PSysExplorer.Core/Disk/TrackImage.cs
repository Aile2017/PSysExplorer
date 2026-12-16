namespace PSysExplorer.Core.Disk;

/// <summary>
/// A raw image stored track by track (cylinder 0 side 0, cylinder 0 side 1, cylinder 1 side 0, ...)
/// whose p-System blocks are not simply in file order. One block is one 512-byte sector.
/// Seen in images of self-booting PC disks:
/// <list type="bullet">
/// <item>320 KB (40 cylinders × 2 sides × 8 sectors): the p-System uses side 0 from cylinder 0 to 39,
/// then side 1 from cylinder 39 back to 0.</item>
/// <item>720 KB (80 × 2 × 9): the disk is formatted with 8 sectors a track (640 KB) and the image adds
/// a dummy ninth sector to every track. Tracks are in the usual order.</item>
/// </list>
/// </summary>
public sealed class TrackImage : IBlockImage
{
    private const int SectorSize = BlockImageExtensions.BlockSize;

    public const int Pc320Size = 40 * 2 * 8 * SectorSize;
    public const int Pc720Size = 80 * 2 * 9 * SectorSize;

    private readonly int _cylinders;
    private readonly int _heads;
    private readonly int _fileSectorsPerTrack;
    private readonly int _usedSectorsPerTrack;
    private readonly bool _side1Reversed;

    private TrackImage(byte[] fileBytes, int cylinders, int heads, int fileSectorsPerTrack, int usedSectorsPerTrack,
        bool side1Reversed, string formatName)
    {
        if (fileBytes.Length != cylinders * heads * fileSectorsPerTrack * SectorSize)
            throw new ArgumentException(L.T("The image size does not match the disk format."), nameof(fileBytes));
        FileBytes = fileBytes;
        _cylinders = cylinders;
        _heads = heads;
        _fileSectorsPerTrack = fileSectorsPerTrack;
        _usedSectorsPerTrack = usedSectorsPerTrack;
        _side1Reversed = side1Reversed;
        FormatName = formatName;
    }

    /// <summary>320 KB: side 1 is used from the last cylinder back to the first.</summary>
    public static TrackImage Pc320(byte[] fileBytes) =>
        new(fileBytes, 40, 2, 8, 8, side1Reversed: true, L.T("PC-DOS 320 KB (side 1 in reverse order)"));

    /// <summary>720 KB image of a disk with 8 sectors a track: the ninth sector of each track is skipped.</summary>
    public static TrackImage Pc720(byte[] fileBytes) =>
        new(fileBytes, 80, 2, 9, 8, side1Reversed: false, L.T("PC-DOS 640 KB in a 720 KB image (9th sectors unused)"));

    /// <summary>
    /// True if the ninth sector of every track of a 720 KB image is filled with one byte value,
    /// as in an image of a disk formatted with 8 sectors a track.
    /// </summary>
    public static bool HasDummyNinthSectors(byte[] fileBytes)
    {
        if (fileBytes.Length != Pc720Size)
            return false;
        for (int track = 0; track < 80 * 2; track++)
        {
            var sector = fileBytes.AsSpan((track * 9 + 8) * SectorSize, SectorSize);
            if (sector.IndexOfAnyExcept(sector[0]) >= 0)
                return false;
        }
        return true;
    }

    public string FormatName { get; }
    private byte[] FileBytes { get; }
    public int BlockCount => _cylinders * _heads * _usedSectorsPerTrack;

    public void ReadBlock(int block, Span<byte> destination) =>
        FileBytes.AsSpan(Offset(block), SectorSize).CopyTo(destination);

    public void WriteBlock(int block, ReadOnlySpan<byte> source) =>
        source[..SectorSize].CopyTo(FileBytes.AsSpan(Offset(block)));

    private int Offset(int block)
    {
        if (block < 0 || block >= BlockCount)
            throw new ArgumentOutOfRangeException(nameof(block));
        int track = block / _usedSectorsPerTrack;
        int sector = block % _usedSectorsPerTrack;
        int cylinder, head;
        if (_side1Reversed)
            (cylinder, head) = track < _cylinders ? (track, 0) : (2 * _cylinders - 1 - track, 1);
        else
            (cylinder, head) = (track / _heads, track % _heads);
        return ((cylinder * _heads + head) * _fileSectorsPerTrack + sector) * SectorSize;
    }
}

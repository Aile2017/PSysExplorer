using System.Buffers.Binary;
using System.Text;

namespace PSysExplorer.Core.Volumes;

public enum FileKind
{
    Untyped = 0,
    Bad = 1,
    Code = 2,
    Text = 3,
    Info = 4,
    Data = 5,
    Graf = 6,
    Foto = 7,
    SecureDir = 8,
}

/// <param name="EndBlock">The block after the last one.</param>
/// <param name="LastBlockBytes">The bytes used in the last block (1 to 512).</param>
/// <param name="Date">Null when the directory has no valid date.</param>
public sealed record FileEntry(string Name, FileKind Kind, int FirstBlock, int EndBlock, int LastBlockBytes, DateOnly? Date)
{
    public int BlockCount => EndBlock - FirstBlock;
    public int Size => BlockCount == 0 ? 0 : (BlockCount - 1) * 512 + LastBlockBytes;
    public bool IsText => Kind == FileKind.Text || Name.EndsWith(".TEXT", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The p-System directory (blocks 2 to 5): the volume information and up to 77 files, 26 bytes each.
/// <list type="bullet">
/// <item>Volume: +0 first block (0), +2 block after the directory (6, or 10 with a duplicate), +4 kind, +6 name (7),
/// +14 blocks, +16 number of files, +20 date</item>
/// <item>File: +0 first block, +2 block after the last, +4 kind (low 4 bits), +6 name (15), +22 bytes in the last block, +24 date</item>
/// </list>
/// Words are in the byte order of the machine that made the disk.
/// </summary>
public sealed class VolumeDirectory
{
    public const int FirstBlock = 2;
    public const int Size = 2048;
    internal const int EntrySize = 26;
    public const int MaxFiles = 77;

    private VolumeDirectory(string name, int endBlock, int blockCount, DateOnly? date, bool bigEndian, IReadOnlyList<FileEntry> files)
    {
        Name = name;
        EndBlock = endBlock;
        BlockCount = blockCount;
        Date = date;
        IsBigEndian = bigEndian;
        Files = files;
    }

    public string Name { get; }

    /// <summary>The first block after the directory (files start here).</summary>
    public int EndBlock { get; }
    public int BlockCount { get; }
    public DateOnly? Date { get; }
    public bool IsBigEndian { get; }
    public IReadOnlyList<FileEntry> Files { get; }

    public bool HasDuplicate => EndBlock == 10;

    /// <summary>Returns null unless everything reads correctly as a directory.</summary>
    public static VolumeDirectory? TryParse(ReadOnlySpan<byte> d)
    {
        if (d.Length < Size)
            return null;
        bool bigEndian = d[2] == 0;
        int end = Word(d, 2, bigEndian);
        if (Word(d, 0, bigEndian) != 0 || end is not (6 or 10) || (Word(d, 4, bigEndian) & 0x0F) != 0)
            return null;
        string? name = ReadName(d[6..], 7);
        int blocks = Word(d, 14, bigEndian);
        int count = Word(d, 16, bigEndian);
        if (name == null || count > MaxFiles || blocks < end)
            return null;

        var files = new List<FileEntry>(count);
        int previousEnd = end;
        for (int i = 1; i <= count; i++)
        {
            var e = d.Slice(i * EntrySize, EntrySize);
            int first = Word(e, 0, bigEndian);
            int next = Word(e, 2, bigEndian);
            string? fileName = ReadName(e[6..], 15);
            // Files are always in block order and never overlap
            if (fileName == null || first < previousEnd || next < first || next > blocks)
                return null;
            previousEnd = next;
            int lastBytes = Word(e, 22, bigEndian);
            files.Add(new FileEntry(fileName, (FileKind)(Word(e, 4, bigEndian) & 0x0F), first, next,
                lastBytes is >= 1 and <= 512 ? lastBytes : 512, ParseDate(Word(e, 24, bigEndian))));
        }
        return new VolumeDirectory(name, end, blocks, ParseDate(Word(d, 20, bigEndian)), bigEndian, files);
    }

    /// <summary>Month in bits 0-3, day in bits 4-8, year in bits 9-15 (years before 70 are taken as 20xx).</summary>
    public static DateOnly? ParseDate(int word)
    {
        int month = word & 0x0F, day = (word >> 4) & 0x1F, year = (word >> 9) & 0x7F;
        if (year > 99 || month is < 1 or > 12)
            return null;
        year += year < 70 ? 2000 : 1900;
        return day >= 1 && day <= DateTime.DaysInMonth(year, month) ? new DateOnly(year, month, day) : null;
    }

    /// <summary>The opposite of <see cref="ParseDate"/>; 0 (no date) when the year does not fit.</summary>
    public static int DateWord(DateOnly? date) =>
        date is { Year: >= 1970 and < 2070 } d ? d.Month | (d.Day << 4) | (d.Year % 100 << 9) : 0;

    internal static void SetWord(Span<byte> s, int offset, int value, bool bigEndian)
    {
        if (bigEndian)
            BinaryPrimitives.WriteUInt16BigEndian(s[offset..], (ushort)value);
        else
            BinaryPrimitives.WriteUInt16LittleEndian(s[offset..], (ushort)value);
    }

    internal static int Word(ReadOnlySpan<byte> s, int offset, bool bigEndian) =>
        bigEndian ? BinaryPrimitives.ReadUInt16BigEndian(s[offset..]) : BinaryPrimitives.ReadUInt16LittleEndian(s[offset..]);

    private static string? ReadName(ReadOnlySpan<byte> s, int maxLength)
    {
        int length = s[0];
        if (length < 1 || length > maxLength)
            return null;
        var name = s.Slice(1, length);
        return name.IndexOfAnyExceptInRange((byte)0x20, (byte)0x7E) < 0 ? Encoding.ASCII.GetString(name) : null;
    }
}

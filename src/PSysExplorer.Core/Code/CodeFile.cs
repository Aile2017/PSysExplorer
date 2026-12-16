using System.Text;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer.Core.Code;

/// <summary>
/// A code file of the II family (UCSD II.0 / II.1, Apple Pascal).
/// Block 0 is the segment dictionary: 16 entries of (first block, length in bytes), then 16 names of 8 characters at +64.
/// </summary>
public sealed class CodeFile
{
    private const int MaxSegments = 16;

    private CodeFile(IReadOnlyList<CodeSegment> segments) => Segments = segments;

    public IReadOnlyList<CodeSegment> Segments { get; }

    /// <summary>Returns null when block 0 is not a segment dictionary.</summary>
    public static CodeFile? TryParse(byte[] file, bool bigEndian)
    {
        if (file.Length < 512)
            return null;
        var segments = new List<CodeSegment>();
        for (int i = 0; i < MaxSegments; i++)
        {
            int block = VolumeDirectory.Word(file, i * 4, bigEndian);
            int length = VolumeDirectory.Word(file, i * 4 + 2, bigEndian);
            if (length == 0)
                continue;
            if (block != 0 && block * 512 + length > file.Length)
                return null;
            var name = file.AsSpan(64 + i * 8, 8);
            if (name.IndexOfAnyExceptInRange((byte)0x20, (byte)0x7E) >= 0)
                return null;
            // Block 0: a data segment, which has no code
            byte[] code = block == 0 ? [] : file.AsSpan(block * 512, length).ToArray();
            segments.Add(new CodeSegment(i, Encoding.ASCII.GetString(name).TrimEnd(), block, length, code, bigEndian));
        }
        return segments.Any(s => s.FirstBlock != 0) ? new CodeFile(segments) : null;
    }
}

/// <summary>
/// A segment. Its last word is (segment number, number of procedures). Before it come self-relative pointers
/// to the attribute table of each procedure, with procedure 1 just before the last word.
/// </summary>
public sealed class CodeSegment
{
    internal CodeSegment(int index, string name, int firstBlock, int length, byte[] code, bool bigEndian)
    {
        Index = index;
        Name = name;
        FirstBlock = firstBlock;
        Length = length;
        Code = code;
        IsBigEndian = bigEndian;
        Procedures = ReadProcedures();
        Number = Procedures.Count > 0 ? Word(Code.Length - 2) & 0xFF : null;
    }

    /// <summary>The place in the dictionary (from 0).</summary>
    public int Index { get; }
    public string Name { get; }

    /// <summary>The first block in the file; 0 for a data segment.</summary>
    public int FirstBlock { get; }
    public int Length { get; }
    public byte[] Code { get; }
    public bool IsBigEndian { get; }

    /// <summary>The number used by calls from other segments. Null when the procedures cannot be read.</summary>
    public int? Number { get; }

    /// <summary>
    /// The procedures that can be read. Empty when the segment is not in the known format (as in version IV).
    /// </summary>
    public IReadOnlyList<CodeProcedure> Procedures { get; }

    /// <summary>How many procedures have an attribute table that makes no sense (a damaged file).</summary>
    public int DamagedProcedures { get; private set; }

    internal int Word(int offset) => VolumeDirectory.Word(Code, offset, IsBigEndian);

    private List<CodeProcedure> ReadProcedures()
    {
        var procedures = new List<CodeProcedure>();
        int last = Code.Length - 2;
        if (last < 0 || last % 2 != 0)
            return procedures;
        int count = Word(last) >> 8;
        int dictionary = last - 2 * count;
        if (dictionary < 0)
            return procedures;
        for (int number = 1; number <= count; number++)
        {
            int pointer = last - 2 * number;
            int distance = Word(pointer);
            if (distance == 0)
                continue; // declared but not in the file
            int table = pointer - distance;
            if (table < 4 || table % 2 != 0)
            {
                DamagedProcedures++;
                continue;
            }
            int numberInTable = Word(table) & 0xFF;
            int enter = table - 2 - Word(table - 2), exit = table - 4 - Word(table - 4);
            // Procedures in machine code have the number 0, and their exit is not a place in the code
            bool native = numberInTable == 0;
            if ((!native && numberInTable != number) || enter < 0 || (!native && (table < 8 || exit < enter)))
            {
                DamagedProcedures++;
                continue;
            }
            procedures.Add(native
                ? new CodeProcedure(number, 0, enter, enter, 0, 0, table, true)
                : new CodeProcedure(number, (sbyte)(Word(table) >> 8), enter, exit, Word(table - 6), Word(table - 8), table, false));
        }
        // When most of them make no sense, it is another format and not damage
        return DamagedProcedures > procedures.Count ? [] : procedures;
    }
}

/// <param name="Enter">The first instruction, in bytes from the start of the segment.</param>
/// <param name="Exit">Where the exit code starts.</param>
/// <param name="ParameterBytes">The size of the parameters.</param>
/// <param name="DataBytes">The size of the local variables.</param>
/// <param name="AttributeTable">The position of the attribute table, which jumps backwards go through.</param>
/// <param name="IsNative">In machine code, not p-code.</param>
public sealed record CodeProcedure(int Number, int LexLevel, int Enter, int Exit, int ParameterBytes, int DataBytes, int AttributeTable, bool IsNative);

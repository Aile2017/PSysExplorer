using System.Buffers.Binary;
using System.Text;

namespace PSysExplorer.Core.Code;

/// <param name="Address">In bytes from the start of the segment.</param>
/// <param name="Targets">The addresses that the instruction can jump to.</param>
public sealed record Instruction(int Address, string Text, IReadOnlyList<int> Targets);

/// <summary>
/// Lists the p-code instructions of the II family (UCSD II.0 / II.1, Apple Pascal).
/// Operands: UB = unsigned byte, SB = signed byte, B = one byte, or two (high byte first) if bit 7 is set, W = word.
/// </summary>
public static class PCode
{
    private const int FirstOpcode = 128;

    /// <summary>Opcodes 128 to 215: the name and the operands. Those handled in the code have only the name.</summary>
    private static readonly string[] Opcodes =
    [
        "ABI", "ABR", "ADI", "ADR", "LAND", "DIF", "DVI", "DVR", // 128
        "CHK", "FLO", "FLT", "INN", "INT", "LOR", "MODI", "MPI", // 136
        "MPR", "NGI", "NGR", "LNOT", "SRS", "SBI", "SBR", "SGS", // 144
        "SQI", "SQR", "STO", "IXS", "UNI", "LDE UB B", "CSP", "LDCN", // 152
        "ADJ UB", "FJP SB", "INC B", "IND B", "IXA B", "LAO B", "LSA", "LAE UB B", // 160
        "MOV B", "LDO B", "SAS UB", "SRO B", "XJP", "RNP UB", "CIP UB", "EQU", // 168
        "GEQ", "GRT", "LDA DB B", "LDC", "LEQ", "LES", "LOD DB B", "NEQ", // 176
        "STR DB B", "UJP SB", "LDP", "STP", "LDM UB", "STM UB", "LDB", "STB", // 184
        "IXP UB UB", "RBP UB", "CBP UB", "EQUI", "GEQI", "GRTI", "LLA B", "LDCI W", // 192
        "LEQI", "LESI", "LDL B", "NEQI", "STL B", "CXP", "CLP UB", "CGP UB", // 200
        "LPA", "STE UB B", "???", "EFJ SB", "NFJ SB", "BPT B", "XIT", "NOP", // 208
    ];

    /// <summary>
    /// Standard procedures whose numbers are the same in the versions there are documents for.
    /// The others differ between versions, so only their numbers are shown.
    /// </summary>
    private static readonly Dictionary<int, string> StandardProcedures = new()
    {
        [1] = "NEW", [2] = "MOVELEFT", [3] = "MOVERIGHT", [4] = "EXIT", [7] = "IDSEARCH", [8] = "TREESEARCH",
        [9] = "TIME", [10] = "FILLCHAR", [11] = "SCAN",
    };

    /// <summary>The instructions from the entry to the end of the exit code.</summary>
    /// <param name="segmentName">Gives the name of a segment number, for calls to other segments.</param>
    /// <exception cref="InvalidDataException">The code does not read correctly.</exception>
    public static IReadOnlyList<Instruction> List(CodeSegment segment, CodeProcedure procedure, Func<int, string?>? segmentName = null)
    {
        if (procedure.IsNative)
            throw new InvalidDataException(L.T("This procedure is in machine code, not p-code."));
        var result = new List<Instruction>();
        var reader = new Reader(segment, procedure, segmentName);
        try
        {
            // The exit code ends with a return. Before it there may be more, such as closing the files of the program.
            int end = procedure.AttributeTable - 8;
            while (reader.Position < end)
            {
                var instruction = reader.Next();
                result.Add(instruction);
                if (instruction.Address >= procedure.Exit && instruction.Text.Split(' ')[0] is "RNP" or "RBP" or "XIT")
                    break;
            }
        }
        catch (Exception ex) when (ex is IndexOutOfRangeException or ArgumentOutOfRangeException)
        {
            throw new InvalidDataException(L.F("The code cannot be read from byte {0} on.", result.Count == 0 ? procedure.Enter : reader.Start));
        }
        return result;
    }

    private sealed class Reader(CodeSegment segment, CodeProcedure procedure, Func<int, string?>? segmentName)
    {
        private readonly byte[] _code = segment.Code;
        private readonly List<int> _targets = [];

        public int Position { get; private set; } = procedure.Enter;

        /// <summary>The address of the instruction being read.</summary>
        public int Start { get; private set; }

        public Instruction Next()
        {
            Start = Position;
            _targets.Clear();
            int op = UB();
            string text = op switch
            {
                < 128 => $"SLDC {op}",
                >= 248 => $"SIND {op - 248}",
                >= 232 => $"SLDO {op - 231}",
                >= 216 => $"SLDL {op - 215}",
                _ => Named(op),
            };
            return new Instruction(Start, text, [.. _targets]);
        }

        private string Named(int op)
        {
            string[] parts = Opcodes[op - FirstOpcode].Split(' ');
            string name = parts[0];
            switch (name)
            {
                case "EQU" or "GEQ" or "GRT" or "LEQ" or "LES" or "NEQ":
                    int type = UB();
                    return name + type switch
                    {
                        2 => "REAL",
                        4 => "STR",
                        6 => "BOOL",
                        8 => "POWR",
                        10 => $"BYT {B()}",
                        12 => $"WORD {B()}",
                        _ => $" type {type}",
                    };
                case "CSP":
                    int number = UB();
                    return StandardProcedures.TryGetValue(number, out string? standard) ? $"CSP {number} ({standard})" : $"CSP {number}";
                case "CXP":
                    int segmentNumber = UB(), procedureNumber = UB();
                    return $"CXP {segmentNumber} {procedureNumber}" + (segmentName?.Invoke(segmentNumber) is string s ? $" ({s})" : "");
                case "LSA":
                    return $"LSA {Quote(Bytes(UB()))}";
                case "LPA":
                    return $"LPA {Convert.ToHexString(Bytes(UB()))}";
                case "LDC":
                    int count = UB();
                    Align();
                    return "LDC " + string.Join(" ", Enumerable.Range(0, count).Select(_ => W().ToString("X4")));
                case "XJP":
                    return CaseJump();
            }
            var text = new StringBuilder(name);
            foreach (string kind in parts.AsSpan(1))
                text.Append(' ').Append(kind switch
                {
                    "UB" => UB().ToString(),
                    "DB" => $"^{UB()}", // how many procedures out
                    "B" => B().ToString(),
                    "W" => ((short)LowFirst()).ToString(),
                    _ => Jump().ToString(),
                });
            return text.ToString();
        }

        /// <summary>Minimum, maximum, a UJP for other values, then a table of self-relative distances back.</summary>
        private string CaseJump()
        {
            Align();
            int low = (short)W(), high = (short)W();
            UB(); // the UJP opcode
            int other = Jump();
            var cases = new List<string>();
            for (int value = low; value <= high; value++)
            {
                int at = Position, target = at - W();
                // Values without a case of their own point to the UJP
                if (target == at - 2 * (value - low) - 2)
                    continue;
                _targets.Add(target);
                cases.Add($"{value}:{target}");
            }
            return $"XJP {low}..{high} [{string.Join(" ", cases)}] else {other}";
        }

        /// <summary>
        /// A signed byte: the distance forward, or, if negative, the place of a self-relative pointer
        /// in the jump table, which lies before the attribute table.
        /// </summary>
        private int Jump()
        {
            int distance = (sbyte)UB();
            int target = Position + distance;
            if (distance < 0)
            {
                int entry = procedure.AttributeTable + distance;
                target = entry - segment.Word(entry);
            }
            _targets.Add(target);
            return target;
        }

        private int UB() => _code[Position++];

        private int B()
        {
            int first = UB();
            return first < 128 ? first : (first & 0x7F) << 8 | UB();
        }

        /// <summary>A word of the machine, in aligned tables and constants.</summary>
        private int W()
        {
            int word = segment.Word(Position);
            Position += 2;
            return word;
        }

        /// <summary>A word operand: always the low byte first.</summary>
        private int LowFirst()
        {
            int word = BinaryPrimitives.ReadUInt16LittleEndian(_code.AsSpan(Position));
            Position += 2;
            return word;
        }

        private ReadOnlySpan<byte> Bytes(int count)
        {
            var bytes = _code.AsSpan(Position, count);
            Position += count;
            return bytes;
        }

        private void Align() => Position += Position % 2;
    }

    /// <summary>As in Pascal: quotes are doubled, and other than printable characters are written as #n.</summary>
    private static string Quote(ReadOnlySpan<byte> bytes)
    {
        var text = new StringBuilder();
        bool open = false;
        foreach (byte b in bytes)
        {
            bool printable = b is >= 0x20 and <= 0x7E;
            if (printable != open)
            {
                text.Append('\'');
                open = printable;
            }
            text.Append(!printable ? $"#{b}" : b == '\'' ? "''" : ((char)b).ToString());
        }
        if (open)
            text.Append('\'');
        return text.Length == 0 ? "''" : text.ToString();
    }
}

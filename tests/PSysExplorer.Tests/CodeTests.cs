using PSysExplorer.Core.Code;
using PSysExplorer.Core.Disk;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer.Tests;

public class CodeTests
{
    /// <summary>A code file with one segment that has one procedure of the given p-code, and one jump table entry.</summary>
    private static CodeFile File(byte[] pcode, int exit, int jumpTarget)
    {
        int table = (pcode.Length + 1) / 2 * 2 + 2 + 8; // jump table entry, data size, parameter size, exit, entry
        var segment = new byte[table + 6];
        pcode.CopyTo(segment, 0);
        Word(table - 10, table - 10 - jumpTarget);
        Word(table - 8, 20);
        Word(table - 6, 4);
        Word(table - 4, table - 4 - exit);
        Word(table - 2, table - 2);
        Word(table, 1 | 2 << 8);     // procedure 1, level 2
        Word(table + 2, 2);          // pointer to the attribute table
        Word(table + 4, 7 | 1 << 8); // segment 7, one procedure
        var file = new byte[512 + segment.Length];
        file[0] = 1;
        file[2] = (byte)segment.Length;
        "MAIN    "u8.CopyTo(file.AsSpan(64));
        segment.CopyTo(file, 512);
        return CodeFile.TryParse(file, false)!;

        void Word(int at, int value) => (segment[at], segment[at + 1]) = ((byte)value, (byte)(value >> 8));
    }

    [Fact]
    public void Lists_instructions_and_jump_targets()
    {
        byte[] pcode =
        [
            5,                              // 0
            161, 2,                         // 1 forward to 5
            162, 0x81, 0x02,                // 3: two-byte operand (258); 5 is inside it on purpose
            199, 0xFE, 0xFF,                // 6
            166, 4, (byte)'I', (byte)'T', (byte)'\'', 13, // 9
            175, 10, 8,                     // 15
            205, 7, 3,                      // 18
            185, unchecked((byte)-10),      // 21 through the jump table, to 0
            158, 4,                         // 23
            173, 0,                         // 25
        ];
        var segment = Assert.Single(File(pcode, 25, 0).Segments);
        Assert.Equal(7, segment.Number);
        var procedure = Assert.Single(segment.Procedures);
        Assert.Equal((1, 2, 0, 25, 4, 20), (procedure.Number, procedure.LexLevel, procedure.Enter, procedure.Exit, procedure.ParameterBytes, procedure.DataBytes));
        var list = PCode.List(segment, procedure, n => n == 7 ? "MAIN" : null);
        Assert.Equal(
            ["0 SLDC 5", "1 FJP 5", "3 INC 258", "6 LDCI -2", "9 LSA 'IT'''#13", "15 EQUBYT 8", "18 CXP 7 3 (MAIN)", "21 UJP 0", "23 CSP 4 (EXIT)", "25 RNP 0"],
            list.Select(i => $"{i.Address} {i.Text}"));
    }

    [Fact]
    public void Lists_case_jumps()
    {
        byte[] pcode =
        [
            216,                            // 0
            172, 1, 0, 3, 0, 185, 6,        // 1: 1..3, other values to 14
            8, 0, 4, 0, 12, 0,              // 8: 1 -> 0, 2 -> the UJP at 6, 3 -> 0
            173, 0,                         // 14
        ];
        var segment = File(pcode, 14, 0).Segments[0];
        Assert.Equal("XJP 1..3 [1:0 3:0] else 14", PCode.List(segment, segment.Procedures[0])[1].Text);
    }

    [Fact]
    public void Code_that_runs_out_is_an_error()
    {
        var segment = File([166, 200, 173, 0], 2, 0).Segments[0];
        Assert.Throws<InvalidDataException>(() => PCode.List(segment, segment.Procedures[0]));
    }

    /// <summary>In real code files every procedure ends with a return, and every jump arrives at an instruction.</summary>
    [MediaFact]
    public void Reads_the_code_of_the_media()
    {
        int procedures = 0;
        var problems = new List<string>();
        foreach (string path in Directory.EnumerateFiles(TestMedia.Root!, "*", SearchOption.AllDirectories)
            .Where(f => Path.GetExtension(f).ToLowerInvariant() is ".dsk" or ".d88" or ".fdi" or ".img" or ".woz"))
        {
            foreach (var v in DiskImageFile.FindVolumes(System.IO.File.ReadAllBytes(path)))
            foreach (var f in v.Directory.Files.Where(f => f.Kind == FileKind.Code))
            foreach (var s in CodeFile.TryParse(v.ReadFile(f), v.Directory.IsBigEndian)!.Segments.Where(s => s.DamagedProcedures == 0))
            foreach (var p in s.Procedures.Where(p => !p.IsNative))
            {
                procedures++;
                var list = PCode.List(s, p);
                var addresses = list.Select(i => i.Address).ToHashSet();
                if (!addresses.Contains(p.Exit) || list[^1].Text.Split(' ')[0] is not ("RNP" or "RBP" or "XIT")
                    || list.Any(i => i.Text.StartsWith("???") || i.Targets.Any(t => !addresses.Contains(t))))
                    problems.Add($"{Path.GetFileName(path)} {f.Name} {s.Name} {p.Number}: exit {p.Exit}, ends with {list[^1].Address} {list[^1].Text}");
            }
        }
        Assert.Empty(problems);
        Assert.True(procedures > 1000, $"only {procedures} procedures");
    }
}

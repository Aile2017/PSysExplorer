using System.Text;

namespace PSysExplorer.Core.Volumes;

/// <summary>
/// The .TEXT format: a 1024-byte heading for the editor, then pages of 1024 bytes filled up with NUL.
/// A line may start with DLE and a byte of 32 + the number of spaces. Lines end with CR.
/// </summary>
public static class TextFile
{
    private const int PageSize = 1024;
    private const byte Dle = 16;

    /// <summary>The text with Windows line ends.</summary>
    public static string Decode(ReadOnlySpan<byte> file)
    {
        var text = new StringBuilder();
        for (int page = PageSize; page < file.Length; page += PageSize)
        {
            var data = file[page..Math.Min(page + PageSize, file.Length)];
            for (int i = 0; i < data.Length && data[i] != 0; i++)
            {
                if (data[i] == Dle && i + 1 < data.Length)
                    text.Append(' ', Math.Max(0, data[++i] - 32));
                else if (data[i] == '\r')
                    text.Append("\r\n");
                else
                    text.Append((char)data[i]);
            }
        }
        return text.ToString();
    }

    /// <summary>Makes a .TEXT file from ordinary text. The editor heading is left empty.</summary>
    /// <exception cref="InvalidDataException">The text has characters or lines that the format cannot hold.</exception>
    public static byte[] Encode(string text)
    {
        var file = new MemoryStream();
        file.Write(new byte[PageSize]);
        var page = new List<byte>(PageSize);
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        int count = lines[^1].Length == 0 ? lines.Length - 1 : lines.Length;
        for (int n = 0; n < count; n++)
        {
            byte[] line = EncodeLine(lines[n], n + 1);
            // A line is never divided between pages, and a page ends with at least one NUL
            if (page.Count + line.Length >= PageSize)
                EndPage();
            page.AddRange(line);
        }
        EndPage();
        return file.ToArray();

        void EndPage()
        {
            file.Write(page.ToArray());
            file.Write(new byte[PageSize - page.Count]);
            page.Clear();
        }
    }

    private static byte[] EncodeLine(string line, int number)
    {
        var bytes = new List<byte>();
        int spaces = Math.Min(line.Length - line.TrimStart(' ').Length, 255 - 32);
        if (spaces > 2)
            bytes.AddRange([Dle, (byte)(32 + spaces)]);
        else
            spaces = 0;
        foreach (char c in line.AsSpan(spaces))
        {
            if (c is '\0' or (char)Dle or > (char)0xFF)
                throw new InvalidDataException(L.F("Line {0} has a character that a .TEXT file cannot hold.", number));
            bytes.Add((byte)c);
        }
        bytes.Add((byte)'\r');
        if (bytes.Count >= PageSize)
            throw new InvalidDataException(L.F("Line {0} is too long for a .TEXT file.", number));
        return [.. bytes];
    }
}

using System.Text;

namespace PSysExplorer.Core.Volumes;

public static class HexDump
{
    private const string Digits = "0123456789ABCDEF";

    /// <summary>Lines of an address, 16 bytes and their ASCII characters.</summary>
    public static string Format(ReadOnlySpan<byte> data)
    {
        var text = new StringBuilder(data.Length / 16 * 78 + 78);
        for (int line = 0; line < data.Length; line += 16)
        {
            var row = data[line..Math.Min(line + 16, data.Length)];
            text.Append(line.ToString("X6")).Append("  ");
            for (int i = 0; i < 16; i++)
            {
                if (i == 8)
                    text.Append(' ');
                if (i < row.Length)
                    text.Append(Digits[row[i] >> 4]).Append(Digits[row[i] & 15]).Append(' ');
                else
                    text.Append("   ");
            }
            text.Append(' ');
            foreach (byte b in row)
                text.Append(b is >= 0x20 and <= 0x7E ? (char)b : '.');
            text.Append("\r\n");
        }
        return text.ToString();
    }
}

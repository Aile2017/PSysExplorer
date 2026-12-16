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
}

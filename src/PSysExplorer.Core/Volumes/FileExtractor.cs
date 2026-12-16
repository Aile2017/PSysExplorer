using System.Text;

namespace PSysExplorer.Core.Volumes;

/// <summary>Copies files from a volume to a Windows folder.</summary>
public static class FileExtractor
{
    /// <summary>The Windows file name for a p-System file. Text files that are converted get ".txt" added.</summary>
    public static string WindowsName(FileEntry file, bool convertText)
    {
        var name = new StringBuilder(file.Name);
        foreach (char c in "<>:\"/\\|?*")
            name.Replace(c, '_');
        string result = name.ToString().TrimEnd('.', ' ');
        if (result.Length == 0)
            result = "_";
        // CON, NUL, COM1, ... are devices whatever the extension
        string stem = result.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && char.IsAsciiDigit(stem[3])))
            result = "_" + result;
        return convertText && file.IsText ? result + ".txt" : result;
    }

    /// <summary>
    /// Copies the file into the folder and returns its path.
    /// A text file is converted to UTF-8 if <paramref name="convertText"/> is set; all others are copied as they are.
    /// Files already there are never overwritten: the copy gets a number, as in "NAME (2).CODE".
    /// </summary>
    public static string Extract(Volume volume, FileEntry file, string folder, bool convertText)
    {
        byte[] contents = volume.ReadFile(file);
        if (convertText && file.IsText)
            contents = Encoding.UTF8.GetBytes(TextFile.Decode(contents));
        string path = FreePath(folder, WindowsName(file, convertText));
        using (var stream = new FileStream(path, FileMode.CreateNew))
            stream.Write(contents);
        if (file.Date is DateOnly date)
            File.SetLastWriteTime(path, date.ToDateTime(TimeOnly.MinValue));
        return path;
    }

    private static string FreePath(string folder, string name)
    {
        string path = Path.Combine(folder, name);
        for (int n = 2; Path.Exists(path); n++)
            path = Path.Combine(folder, $"{Path.GetFileNameWithoutExtension(name)} ({n}){Path.GetExtension(name)}");
        return path;
    }
}

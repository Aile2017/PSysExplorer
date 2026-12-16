namespace PSysExplorer.Core.Volumes;

/// <summary>Reads Windows files to add to a volume.</summary>
public static class FileImporter
{
    /// <param name="Name">The name for the p-System. It may not be allowed there: see <see cref="Volume.IsValidName"/>.</param>
    public sealed record ImportedFile(string Name, FileKind Kind, byte[] Contents, DateOnly Date);

    /// <summary>
    /// With <paramref name="convertText"/>, files ending in .txt become .TEXT files
    /// ("A.TEXT.txt" and "A.txt" both become "A.TEXT"). Everything else is copied as it is.
    /// </summary>
    public static ImportedFile Read(string path, bool convertText)
    {
        string name = Path.GetFileName(path).ToUpperInvariant();
        byte[] contents;
        if (convertText && name.EndsWith(".TXT"))
        {
            contents = TextFile.Encode(File.ReadAllText(path));
            name = name[..^4];
            if (!name.EndsWith(".TEXT"))
                name += ".TEXT";
        }
        else
        {
            // No p-System volume is larger than 65535 blocks
            if (new FileInfo(path).Length > 65535 * 512)
                throw new InvalidDataException(L.T("The file is too large for a p-System volume."));
            contents = File.ReadAllBytes(path);
        }
        return new ImportedFile(name, KindOf(name), contents, DateOnly.FromDateTime(File.GetLastWriteTime(path)));
    }

    /// <summary>The p-System takes the type from the end of the name, and makes a data file of anything else.</summary>
    private static FileKind KindOf(string name) => Path.GetExtension(name) switch
    {
        ".CODE" => FileKind.Code,
        ".TEXT" => FileKind.Text,
        ".INFO" => FileKind.Info,
        ".GRAF" => FileKind.Graf,
        ".FOTO" => FileKind.Foto,
        ".BAD" => FileKind.Bad,
        _ => FileKind.Data,
    };
}

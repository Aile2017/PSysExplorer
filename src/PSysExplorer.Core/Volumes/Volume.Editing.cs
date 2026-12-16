using System.Text;
using PSysExplorer.Core.Disk;

namespace PSysExplorer.Core.Volumes;

/// <summary>
/// Changes to a volume. Each method checks everything first, so when it throws
/// <see cref="InvalidDataException"/> it has changed nothing.
/// </summary>
public sealed partial class Volume
{
    private const int BlockSize = BlockImageExtensions.BlockSize;
    private const int MaxNameLength = 15;

    /// <summary>Characters that mean something in p-System file names.</summary>
    private const string ReservedCharacters = "$:=?,[#*";

    public FileEntry? Find(string name) =>
        Directory.Files.FirstOrDefault(f => string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase));

    public static bool IsValidName(string name) =>
        name.Length is >= 1 and <= MaxNameLength
        && name.All(c => c is > ' ' and <= '~' && !char.IsAsciiLetterLower(c) && !ReservedCharacters.Contains(c));

    /// <summary>The nearest name that the p-System allows. Keeps the extension, which the p-System uses as the file type.</summary>
    public static string SuggestName(string name)
    {
        string clean = string.Concat(name.ToUpperInvariant().Where(c => IsValidName(c.ToString())));
        if (clean.Length > MaxNameLength)
        {
            int dot = clean.LastIndexOf('.');
            string extension = dot >= 0 && clean.Length - dot <= 6 ? clean[dot..] : "";
            clean = clean[..(MaxNameLength - extension.Length)] + extension;
        }
        return clean.Length == 0 ? "FILE" : clean;
    }

    /// <summary>Adds a file in the first free space that is large enough. A replaced file stays in its place if it fits there.</summary>
    /// <param name="replace">Whether a file of the same name may be replaced.</param>
    public void Add(string name, FileKind kind, byte[] contents, DateOnly? date, bool replace)
    {
        CheckWritable();
        if (contents.Length == 0)
            throw new InvalidDataException(L.T("The p-System cannot hold an empty file."));
        if (name.Length is 0 or > MaxNameLength)
            throw new InvalidDataException(L.T("The file name is not allowed."));
        var existing = Find(name);
        if (existing != null && !replace)
            throw new InvalidDataException(L.T("There is already a file with this name."));
        var others = Directory.Files.Where(f => f != existing).ToList();
        if (others.Count >= VolumeDirectory.MaxFiles)
            throw new InvalidDataException(L.F("The directory is full ({0} files).", VolumeDirectory.MaxFiles));

        int blocks = (contents.Length + BlockSize - 1) / BlockSize;
        var gaps = Gaps(others);
        int first = gaps.Where(g => g.Length >= blocks).Select(g => g.Start).FirstOrDefault(-1);
        if (existing != null && gaps.Any(g => g.Start <= existing.FirstBlock && existing.FirstBlock + blocks <= g.Start + g.Length))
            first = existing.FirstBlock;
        if (first < 0)
            throw new InvalidDataException(gaps.Sum(g => g.Length) >= blocks
                ? L.F("{0} blocks are needed, but the free space is divided into smaller pieces. Krunch joins them.", blocks)
                : L.F("Not enough free space: {0} blocks are needed and {1} are free.", blocks, gaps.Sum(g => g.Length)));

        var entries = RawEntries();
        if (existing != null)
            entries.RemoveAt(IndexOf(existing));
        var entry = new byte[VolumeDirectory.EntrySize];
        SetWord(entry, 0, first);
        SetWord(entry, 2, first + blocks);
        SetWord(entry, 4, (int)kind);
        SetName(entry, name);
        SetWord(entry, 22, contents.Length - (blocks - 1) * BlockSize);
        SetWord(entry, 24, VolumeDirectory.DateWord(date));
        entries.Add(entry);
        Image.WriteBlocks(first, contents);
        WriteEntries(entries);
    }

    /// <summary>Removes files from the directory. Their blocks become free but are not cleared.</summary>
    public void Delete(IEnumerable<FileEntry> files)
    {
        CheckWritable();
        var indexes = files.Select(IndexOf).ToHashSet();
        WriteEntries([.. RawEntries().Where((_, i) => !indexes.Contains(i))]);
    }

    public void Rename(FileEntry file, string newName)
    {
        CheckWritable();
        if (!IsValidName(newName))
            throw new InvalidDataException(L.T("The file name is not allowed."));
        if (Find(newName) is FileEntry other && other != file)
            throw new InvalidDataException(L.T("There is already a file with this name."));
        var entries = RawEntries();
        SetName(entries[IndexOf(file)], newName);
        WriteEntries(entries);
    }

    /// <summary>Changes the contents of a file without changing its size.</summary>
    public void Overwrite(FileEntry file, byte[] contents)
    {
        CheckWritable();
        IndexOf(file);
        if (contents.Length != file.Size)
            throw new ArgumentException("The size must stay the same.", nameof(contents));
        byte[] blocks = ReadBlocksOf(file); // what follows the end of the file in its last block is kept
        contents.CopyTo(blocks, 0);
        Image.WriteBlocks(file.FirstBlock, blocks);
    }

    /// <summary>
    /// Moves the files together so that the free space is in one piece at the end.
    /// Files that mark bad blocks stay where they are.
    /// </summary>
    public void Krunch()
    {
        CheckWritable();
        var moves = new List<(FileEntry File, int To)>();
        int next = Directory.EndBlock;
        foreach (var file in Directory.Files)
        {
            int to = file.Kind == FileKind.Bad ? file.FirstBlock : next;
            if (to != file.FirstBlock && file.EndBlock > Image.BlockCount)
                throw new InvalidDataException(L.F("{0} continues past the end of the disk image.", file.Name));
            moves.Add((file, to));
            next = to + file.BlockCount;
        }
        var entries = RawEntries();
        for (int i = 0; i < moves.Count; i++)
        {
            var (file, to) = moves[i];
            if (to == file.FirstBlock)
                continue;
            // Files only move down, in block order, so nothing that is still to be moved is overwritten
            Image.WriteBlocks(to, ReadBlocksOf(file));
            SetWord(entries[i], 0, to);
            SetWord(entries[i], 2, to + file.BlockCount);
        }
        WriteEntries(entries);
    }

    /// <summary>Reads the directory again after the image was put back.</summary>
    internal void Reload() =>
        Directory = VolumeDirectory.TryParse(Image.ReadBlocks(VolumeDirectory.FirstBlock, 4))
            ?? throw new InvalidDataException("The directory cannot be read.");

    private void CheckWritable()
    {
        if (IsWriteProtected)
            throw new InvalidDataException(L.T("This disk is write-protected."));
        if (IsLayoutUncertain)
            throw new InvalidDataException(L.T("The order of the blocks in this image is not certain, because no code file shows it. To avoid damage it cannot be changed."));
    }

    private byte[] ReadBlocksOf(FileEntry file)
    {
        if (file.EndBlock > Image.BlockCount)
            throw new InvalidDataException(L.F("{0} continues past the end of the disk image.", file.Name));
        return Image.ReadBlocks(file.FirstBlock, file.BlockCount);
    }

    private List<(int Start, int Length)> Gaps(IReadOnlyList<FileEntry> files)
    {
        var gaps = new List<(int, int)>();
        int start = Directory.EndBlock;
        foreach (var (first, end) in files.Select(f => (f.FirstBlock, f.EndBlock)).Append((UsableEnd, UsableEnd)))
        {
            int limit = Math.Min(first, UsableEnd);
            if (limit > start)
                gaps.Add((start, limit - start));
            start = Math.Max(start, end);
        }
        return gaps;
    }

    private int IndexOf(FileEntry file)
    {
        for (int i = 0; i < Directory.Files.Count; i++)
            if (Directory.Files[i] == file)
                return i;
        throw new ArgumentException("The file is not in the directory.", nameof(file));
    }

    /// <summary>The entries as they are on the disk, so that parts with no known meaning are kept.</summary>
    private List<byte[]> RawEntries()
    {
        byte[] d = Image.ReadBlocks(VolumeDirectory.FirstBlock, 4);
        return [.. Enumerable.Range(1, Directory.Files.Count).Select(i => d.AsSpan(i * VolumeDirectory.EntrySize, VolumeDirectory.EntrySize).ToArray())];
    }

    private void WriteEntries(List<byte[]> entries)
    {
        byte[] d = Image.ReadBlocks(VolumeDirectory.FirstBlock, 4);
        d.AsSpan(VolumeDirectory.EntrySize, VolumeDirectory.MaxFiles * VolumeDirectory.EntrySize).Clear();
        int i = 1;
        foreach (byte[] entry in entries.OrderBy(e => VolumeDirectory.Word(e, 0, Directory.IsBigEndian)))
            entry.CopyTo(d, i++ * VolumeDirectory.EntrySize);
        SetWord(d, 16, entries.Count);
        Image.WriteBlocks(VolumeDirectory.FirstBlock, d);
        if (Directory.HasDuplicate)
            Image.WriteBlocks(VolumeDirectory.FirstBlock + 4, d);
        Reload();
    }

    private void SetWord(byte[] s, int offset, int value) => VolumeDirectory.SetWord(s, offset, value, Directory.IsBigEndian);

    private static void SetName(byte[] entry, string name)
    {
        entry.AsSpan(6, 1 + MaxNameLength).Clear();
        entry[6] = (byte)name.Length;
        Encoding.ASCII.GetBytes(name).CopyTo(entry, 7);
    }
}

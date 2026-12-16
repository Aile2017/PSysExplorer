using System.Buffers.Binary;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer.Core.Disk;

/// <summary>
/// A disk image file and the p-System volumes found in it.
/// The format is worked out from the contents, not from the file name.
/// </summary>
public sealed class DiskImageFile
{
    /// <summary>Larger files are refused (the whole image is read into memory).</summary>
    public const long MaxFileSize = 256L * 1024 * 1024;

    private readonly byte[] _bytes;
    private bool _hasBackup;

    private DiskImageFile(string path, byte[] bytes, IReadOnlyList<Volume> volumes)
    {
        FilePath = path;
        _bytes = bytes;
        Volumes = volumes;
    }

    public string FilePath { get; }
    public IReadOnlyList<Volume> Volumes { get; }

    /// <summary>Images are opened for reading only; the user has to allow changes to each of them.</summary>
    public bool IsEditable { get; set; }

    /// <exception cref="InvalidDataException">No p-System volume was found.</exception>
    public static DiskImageFile Open(string path)
    {
        if (new FileInfo(path).Length > MaxFileSize)
            throw new InvalidDataException(L.T("The file is too large for a disk image."));
        byte[] bytes = File.ReadAllBytes(path);
        var volumes = FindVolumes(bytes);
        if (volumes.Count == 0)
            throw new InvalidDataException(L.T("No UCSD p-System volume was found in this file."));
        return new DiskImageFile(path, bytes, volumes);
    }

    /// <summary>
    /// Makes changes to the volumes and saves the image. Either everything is done or nothing is changed.
    /// Before the first change the file is copied to a backup (<c>.bak_date_time</c>).
    /// </summary>
    /// <param name="change">Calls the methods of <see cref="Volumes"/> that change them.</param>
    public void Change(Action change)
    {
        if (!IsEditable)
            throw new InvalidOperationException("The image is not open for editing.");
        byte[] before = [.. _bytes];
        try
        {
            change();
            if (_bytes.AsSpan().SequenceEqual(before))
                return;
            CheckStillRecognized();
            Save(before);
        }
        catch
        {
            before.CopyTo(_bytes, 0);
            foreach (var volume in Volumes)
                volume.Reload();
            throw;
        }
    }

    /// <summary>
    /// The format is worked out from the contents, so a change (such as deleting the only code file)
    /// could make the image open differently the next time. Such a change is refused.
    /// </summary>
    private void CheckStillRecognized()
    {
        var found = FindVolumes(_bytes);
        foreach (var v in Volumes)
        {
            if (!found.Any(f => !f.IsLayoutUncertain && f.Image.FormatName == v.Image.FormatName && f.DiskLabel == v.DiskLabel
                && f.Directory.Name == v.Directory.Name && f.Directory.Files.SequenceEqual(v.Directory.Files)))
                throw new InvalidDataException(L.F("After this change the volume {0}: could not be recognized when the image is opened again, so nothing was changed.", v.Directory.Name));
        }
    }

    private void Save(byte[] before)
    {
        if (!File.ReadAllBytes(FilePath).AsSpan().SequenceEqual(before))
            throw new IOException(L.T("The image file was changed by another program. Close the image and open it again."));
        if (!_hasBackup)
        {
            File.Copy(FilePath, $"{FilePath}.bak_{DateTime.Now:yyyyMMdd_HHmmss}");
            _hasBackup = true;
        }
        // Written to another file first, so that the image is never left half written
        string temporary = FilePath + ".tmp_" + Guid.NewGuid().ToString("N");
        try
        {
            File.WriteAllBytes(temporary, _bytes);
            File.Replace(temporary, FilePath, null);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    public static IReadOnlyList<Volume> FindVolumes(byte[] bytes)
    {
        if (WozImage.IsWoz(bytes))
            return WozImage.TryParse(bytes) is WozImage woz && Volume.TryOpen(woz, null) is Volume volume ? [volume] : [];

        var disks = D88Disk.TryParse(bytes);
        if (disks == null)
        {
            string raw = L.T("Raw image");
            return FindInDisk(bytes, Layouts(bytes), start => new LinearImage(bytes, start, FormatAt(raw, start)), null, false);
        }

        var result = new List<Volume>();
        for (int i = 0; i < disks.Count; i++)
        {
            var disk = disks[i];
            string label = disk.Name.Length > 0 ? L.F("Disk {0} \"{1}\"", i + 1, disk.Name) : L.F("Disk {0}", i + 1);
            result.AddRange(FindInDisk(disk.ReadAll(bytes), [new D88Image(bytes, disk, 0)], start => new D88Image(bytes, disk, start), label, disk.IsWriteProtected));
        }
        return result;
    }

    internal static string FormatAt(string format, int start) => start == 0 ? format : L.F("{0}, from byte {1}", format, start);

    /// <summary>The known ways to lay out the blocks, most likely first.</summary>
    private static IEnumerable<IBlockImage> Layouts(byte[] bytes)
    {
        if (TryFdiHeader(bytes, out int headerSize, out int cylinderBytes))
        {
            // PC-98 disks may count the blocks from cylinder 1
            yield return new LinearImage(bytes, headerSize + cylinderBytes, "PC-98 FDI");
            yield return new LinearImage(bytes, headerSize, "PC-98 FDI");
        }
        if (bytes.Length == AppleDosOrderImage.ImageSize)
        {
            yield return new AppleDosOrderImage(bytes);
            yield return new LinearImage(bytes, 0, L.T("Apple II (ProDOS order .po)"));
        }
        if (TrackImage.HasDummyNinthSectors(bytes))
            yield return TrackImage.Pc720(bytes);
        yield return new LinearImage(bytes, 0, L.T("Raw image"));
        if (bytes.Length == TrackImage.Pc320Size)
            yield return TrackImage.Pc320(bytes);
    }

    /// <param name="data">The contents of the disk, to look for volumes in.</param>
    /// <param name="imageAt">Makes the image for a volume found at a byte of the data.</param>
    private static IReadOnlyList<Volume> FindInDisk(byte[] data, IEnumerable<IBlockImage> layouts, Func<int, IBlockImage> imageAt, string? diskLabel, bool writeProtected)
    {
        // Two layouts can share the track that holds the directory, so the files decide between them.
        // MaxBy takes the first of equals, that is, the most likely layout.
        var candidates = layouts
            .Select(image => Volume.TryOpen(image, diskLabel, writeProtected))
            .OfType<Volume>()
            .Select(v => (Volume: v, Score: v.CodeFileScore()))
            .ToList();
        if (candidates.Count > 0)
        {
            var best = candidates.MaxBy(c => c.Score);
            best.Volume.IsLayoutUncertain = candidates.Count(c => c.Score == best.Score) > 1;
            return [best.Volume];
        }

        var found = ScanForVolumes(data, imageAt, diskLabel, writeProtected);
        // Reused disks keep old directories whose files have been overwritten. They are left out,
        // but only when there is another volume whose files do read correctly.
        if (found.Any(v => v.CodeFileScore() > 0))
            found.RemoveAll(v => v.CodeFileScore() < 0);
        // The largest first: a small one may be a template inside a program that makes disks
        return [.. found.OrderByDescending(v => v.Directory.BlockCount)];
    }

    /// <summary>Looks for directories anywhere in the data (volumes that do not start at the beginning of the disk).</summary>
    private static List<Volume> ScanForVolumes(byte[] data, Func<int, IBlockImage> imageAt, string? diskLabel, bool writeProtected)
    {
        const int directoryOffset = VolumeDirectory.FirstBlock * BlockImageExtensions.BlockSize;
        var result = new List<Volume>();
        int previousDirectory = 0;
        for (int p = directoryOffset; p + VolumeDirectory.Size <= data.Length; p++)
        {
            if (data[p] != 0 || data[p + 1] != 0)
                continue;
            var directory = VolumeDirectory.TryParse(data.AsSpan(p, VolumeDirectory.Size));
            // An empty directory is a weak sign when the place is only a guess, so the rest must be empty too
            if (directory == null || (directory.Files.Count == 0
                && data.AsSpan(p + VolumeDirectory.EntrySize, VolumeDirectory.Size - VolumeDirectory.EntrySize).ContainsAnyExcept((byte)0)))
                continue;
            // The duplicate directory (blocks 6 to 9) of the volume just found
            if (result.Count > 0 && result[^1].Directory.HasDuplicate && p - previousDirectory == VolumeDirectory.Size)
                continue;
            previousDirectory = p;
            result.Add(new Volume(imageAt(p - directoryOffset), directory, diskLabel, writeProtected));
        }
        return result;
    }

    /// <summary>FDI header: +8 header size, +12 data size, +16 sector length, +20 sectors, +24 sides, +28 cylinders.</summary>
    private static bool TryFdiHeader(byte[] bytes, out int headerSize, out int cylinderBytes)
    {
        headerSize = cylinderBytes = 0;
        if (bytes.Length < 32)
            return false;
        long Field(int offset) => BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(offset));
        long header = Field(8), data = Field(12), sectorSize = Field(16), sectors = Field(20), sides = Field(24), cylinders = Field(28);
        if (header is < 32 or > 65536 || sectorSize is 0 or > 4096 || sectors is 0 or > 64 || sides is 0 or > 2 || cylinders is 0 or > 100)
            return false;
        if (header + data != bytes.Length || sectorSize * sectors * sides * cylinders != data)
            return false;
        headerSize = (int)header;
        cylinderBytes = (int)(sectorSize * sectors * sides);
        return true;
    }
}

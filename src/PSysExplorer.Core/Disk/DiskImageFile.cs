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

    private DiskImageFile(string path, IReadOnlyList<Volume> volumes)
    {
        FilePath = path;
        Volumes = volumes;
    }

    public string FilePath { get; }
    public IReadOnlyList<Volume> Volumes { get; }

    /// <exception cref="InvalidDataException">No p-System volume was found.</exception>
    public static DiskImageFile Open(string path)
    {
        if (new FileInfo(path).Length > MaxFileSize)
            throw new InvalidDataException(L.T("The file is too large for a disk image."));
        var volumes = FindVolumes(File.ReadAllBytes(path));
        if (volumes.Count == 0)
            throw new InvalidDataException(L.T("No UCSD p-System volume was found in this file."));
        return new DiskImageFile(path, volumes);
    }

    public static IReadOnlyList<Volume> FindVolumes(byte[] bytes)
    {
        var disks = D88Disk.TryParse(bytes);
        if (disks == null)
            return FindInDisk(bytes, Layouts(bytes), L.T("Raw image"), null);

        var result = new List<Volume>();
        for (int i = 0; i < disks.Count; i++)
        {
            var disk = disks[i];
            string format = $"D88 {disk.MediaName}";
            string label = disk.Name.Length > 0 ? L.F("Disk {0} \"{1}\"", i + 1, disk.Name) : L.F("Disk {0}", i + 1);
            result.AddRange(FindInDisk(disk.Data, [new LinearImage(disk.Data, 0, format)], format, label));
        }
        return result;
    }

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

    private static IReadOnlyList<Volume> FindInDisk(byte[] data, IEnumerable<IBlockImage> layouts, string format, string? diskLabel)
    {
        // Two layouts can share the track that holds the directory, so the files decide between them.
        // MaxBy takes the first of equals, that is, the most likely layout.
        var best = layouts
            .Select(image => Volume.TryOpen(image, diskLabel))
            .OfType<Volume>()
            .MaxBy(v => v.CodeFileScore());
        if (best != null)
            return [best];

        var found = ScanForVolumes(data, format, diskLabel);
        // Reused disks keep old directories whose files have been overwritten. They are left out,
        // but only when there is another volume whose files do read correctly.
        if (found.Any(v => v.CodeFileScore() > 0))
            found.RemoveAll(v => v.CodeFileScore() < 0);
        // The largest first: a small one may be a template inside a program that makes disks
        return [.. found.OrderByDescending(v => v.Directory.BlockCount)];
    }

    /// <summary>Looks for directories anywhere in the data (volumes that do not start at the beginning of the disk).</summary>
    private static List<Volume> ScanForVolumes(byte[] data, string format, string? diskLabel)
    {
        const int directoryOffset = VolumeDirectory.FirstBlock * BlockImageExtensions.BlockSize;
        var result = new List<Volume>();
        int previousDirectory = 0;
        for (int p = directoryOffset; p + VolumeDirectory.Size <= data.Length; p++)
        {
            if (data[p] != 0 || data[p + 1] != 0)
                continue;
            var directory = VolumeDirectory.TryParse(data.AsSpan(p, VolumeDirectory.Size));
            // An empty directory is too weak a sign when the place is only a guess
            if (directory == null || directory.Files.Count == 0)
                continue;
            // The duplicate directory (blocks 6 to 9) of the volume just found
            if (result.Count > 0 && result[^1].Directory.HasDuplicate && p - previousDirectory == VolumeDirectory.Size)
                continue;
            previousDirectory = p;
            int start = p - directoryOffset;
            result.Add(new Volume(new LinearImage(data, start, L.F("{0}, from byte {1}", format, start)), directory, diskLabel));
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

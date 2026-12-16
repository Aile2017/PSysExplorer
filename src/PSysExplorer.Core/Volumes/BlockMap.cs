namespace PSysExplorer.Core.Volumes;

public enum BlockUse
{
    /// <summary>The boot blocks and the directory.</summary>
    System,
    File,
    Free,
    /// <summary>The volume says that it has the block, but the image ends before it, or it is damaged there.</summary>
    Missing,
}

/// <param name="File">The file that the block belongs to.</param>
/// <param name="FillValue">The value of all 512 bytes, when they are the same.</param>
public readonly record struct BlockInfo(BlockUse Use, FileEntry? File, byte? FillValue)
{
    /// <summary>
    /// A block of a file filled with one value other than 0. Programs that copy disks do this with sectors
    /// that they cannot read, but it can also be what the file contains.
    /// </summary>
    public bool IsSuspicious => Use == BlockUse.File && FillValue is not (null or 0);
}

public static class BlockMap
{
    /// <summary>What each block of the volume is used for.</summary>
    public static BlockInfo[] Create(Volume volume)
    {
        var directory = volume.Directory;
        var owners = new FileEntry?[directory.BlockCount];
        foreach (var file in directory.Files)
            Array.Fill(owners, file, file.FirstBlock, file.BlockCount);

        var map = new BlockInfo[directory.BlockCount];
        var bytes = new byte[512];
        for (int b = 0; b < map.Length; b++)
        {
            bool missing = !volume.Image.CanRead(b);
            byte? fill = null;
            if (!missing)
            {
                volume.Image.ReadBlock(b, bytes);
                if (!bytes.AsSpan().ContainsAnyExcept(bytes[0]))
                    fill = bytes[0];
            }
            var use = missing ? BlockUse.Missing
                : b < directory.EndBlock ? BlockUse.System
                : owners[b] != null ? BlockUse.File : BlockUse.Free;
            map[b] = new BlockInfo(use, owners[b], fill);
        }
        return map;
    }
}

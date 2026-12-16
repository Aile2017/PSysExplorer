using PSysExplorer.Core.Disk;
using PSysExplorer.Core.Volumes;

namespace PSysExplorer.Tests;

public class BlockMapTests
{
    [Fact]
    public void Tells_what_each_block_is_used_for()
    {
        var contents = new byte[1536];
        contents[0] = 1;
        Array.Fill(contents, (byte)0x21, 512, 512);
        var bytes = new TestVolume(20).Add("A", 5, contents).Bytes[..(15 * 512)];
        var map = BlockMap.Create(DiskImageFile.FindVolumes(bytes)[0]);

        Assert.Equal(20, map.Length);
        Assert.Equal("SSSSSSFFF......MMMMM", string.Concat(map.Select(b => b.Use switch
        {
            BlockUse.System => 'S', BlockUse.File => 'F', BlockUse.Free => '.', _ => 'M',
        })));
        Assert.Equal("A", map[6].File!.Name);
        Assert.Equal(new byte?[] { null, 0x21, 0 }, map[6..9].Select(b => b.FillValue));
        Assert.Equal([7], Enumerable.Range(0, 20).Where(i => map[i].IsSuspicious));
    }
}

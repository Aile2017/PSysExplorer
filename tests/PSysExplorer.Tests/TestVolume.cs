using System.Text;

namespace PSysExplorer.Tests;

/// <summary>Makes small p-System volumes (blocks in order) for the tests.</summary>
internal sealed class TestVolume
{
    private readonly bool _bigEndian;
    private readonly int _directoryEnd;
    private int _next;
    private int _files;

    public TestVolume(int blocks, string name = "TEST", bool bigEndian = false, bool duplicate = false)
    {
        Bytes = new byte[blocks * 512];
        _bigEndian = bigEndian;
        _next = _directoryEnd = duplicate ? 10 : 6;
        Word(1024 + 2, _directoryEnd);
        Name(1024 + 6, name);
        Word(1024 + 14, blocks);
    }

    public byte[] Bytes { get; }

    public TestVolume Add(string name, int kind, byte[] contents, int date = 0)
    {
        int blocks = (contents.Length + 511) / 512;
        int e = 1024 + 26 * ++_files;
        Word(e, _next);
        Word(e + 2, _next + blocks);
        Word(e + 4, kind);
        Name(e + 6, name);
        Word(e + 22, contents.Length - (blocks - 1) * 512);
        Word(e + 24, date);
        Word(1024 + 16, _files);
        contents.CopyTo(Bytes, _next * 512);
        _next += blocks;
        if (_directoryEnd == 10)
            Array.Copy(Bytes, 1024, Bytes, 3072, 2048);
        return this;
    }

    /// <summary>A code file with one segment.</summary>
    public static byte[] Code()
    {
        var code = new byte[512 + 600];
        code[0] = 1;
        code[2] = 600 & 255;
        code[3] = 600 >> 8;
        Encoding.ASCII.GetBytes("MAIN".PadRight(8)).CopyTo(code, 64);
        return code;
    }

    private void Word(int offset, int value)
    {
        Bytes[offset + (_bigEndian ? 1 : 0)] = (byte)value;
        Bytes[offset + (_bigEndian ? 0 : 1)] = (byte)(value >> 8);
    }

    private void Name(int offset, string name)
    {
        Bytes[offset] = (byte)name.Length;
        Encoding.ASCII.GetBytes(name).CopyTo(Bytes, offset + 1);
    }
}

# PSysExplorer

English | [日本語](README.ja.md)

A UCSD p-System disk image explorer (Windows / C# WinForms / .NET 10).

It opens disk images and shows the p-System volumes in them in an Explorer-like window, where you can look at the files and copy them to Windows.
It is read-only: disk images are never changed.

## Main features

- Opens several disk images at once (File → Open, drag and drop, or the command line)
- Finds the volume from the contents of the image, also when it does not start at the beginning of the disk
- File list with type, size, date and block range
- Preview as text (`.TEXT` files, with the indentation expanded) or as a hex dump
- Extracts files with File → Extract or by dragging them to a folder. `.TEXT` files are converted to ordinary text files (this can be turned off in Options)
- English and Japanese screens (follows the Windows display language)

## Supported images

| Format | Notes |
|---|---|
| Raw image | Blocks in order. The volume can start anywhere in the file |
| Apple II 140 KB | DOS 3.3 order (`.dsk`, `.do`) and ProDOS order (`.po`) |
| D88 | Also files with several disks |
| PC-98 FDI | Volumes that start at cylinder 0 or 1 |
| PC-DOS 320 KB / 640 KB | Including 320 KB disks that use side 1 in reverse order, and 640 KB disks saved as 720 KB images |

Both byte orders of the p-System directory are read. Big-endian volumes have only been tested with volumes made for the tests, not with real disks.

Not supported: Apple II `.woz` and `.nib`, Macintosh HFS disks, disks with other sector interleaving, and subsidiary volumes (`.SVOL`) inside a volume.

Files shown in gray continue past the end of the image and cannot be read.

## Building

```
dotnet run --project src/PSysExplorer -- <path to image>
dotnet test
```

To make `dist/PSysExplorer.exe` (a single file that needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)):

```
pwsh tools/publish.ps1
```

No disk images are included. To test with your own, set the environment variable `PSYSEXPLORER_MEDIA` to the folder that has them.

## License

[MIT](LICENSE)

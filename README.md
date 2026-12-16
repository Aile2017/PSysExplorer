# PSysExplorer

English | [日本語](README.ja.md)

A UCSD p-System disk image explorer (Windows / C# WinForms / .NET 10).

It opens disk images and shows the p-System volumes in them in an Explorer-like window, where you can look at the files and copy them to and from Windows and between disks.
Images are opened read-only. They can only be changed after you allow it for each image.

![PSysExplorer with the p-code of a procedure](docs/images/code.png)

## Main features

- Opens several disk images at once (File → Open, drag and drop, or the command line)
- Finds the volume from the contents of the image, also when it does not start at the beginning of the disk
- File list with type, size, date and block range
- Preview as text (`.TEXT` files, with the indentation expanded) or in hex
- Lists the segments, procedures and p-code of code files (UCSD II.0 / II.1 and Apple Pascal)
- Block map: which file uses which blocks, and where the free space is
- Extracts files with File → Extract or by dragging them to a folder. `.TEXT` files are converted to ordinary text files (this can be turned off in Options)
- Changes volumes: copy files between disks by dragging, add files from Windows, rename, delete, and Krunch (see below)
- English and Japanese screens (follows the Windows display language)

## Download

Download a zip from [Releases](https://github.com/Aile2017/PSysExplorer/releases) and run `PSysExplorer.exe` (64-bit Windows 10/11).
`PSysExplorer-<version>-win-x64.zip` runs as is; the smaller `...-runtime-required.zip` needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0).

## Code files

The Code tab lists the segments of a code file and their procedures. Selecting a procedure shows its p-code: the address in the segment, `>` where a jump arrives, and the instruction. Addresses after jumps are already worked out, `^n` means n procedures out, and all numbers are decimal except the constants of `LDC` and `LPA`.
Only standard procedures (`CSP`) whose numbers are the same in every version are named. Procedures in machine code are listed but not analyzed, and code files of version IV are not supported.

## Block map

The Block Map tab shows every block of the volume. Pointing at a block tells what it is, and clicking it selects the file.
A white square marks blocks of files whose bytes are all the same and not 00. Programs that copy disks fill sectors they cannot read in this way, so this can be a sign of a damaged image; but the file may also simply contain such data.

![The block map of a PC-DOS disk](docs/images/blockmap.png)

In this example, the two marks in the code file (blue) are sectors that apparently could not be read when the image was made. The many marks at the end are in `DERF`, a file that only fills up the disk.

## Changing an image

Select the image and choose Edit → Allow Changes to This Image. Then you can:

- Drag files from the list to another volume on the left to copy them there
- Drop Windows files on the file list, or choose Edit → Add Files. With the conversion in Options turned on, `.txt` files become `.TEXT` files
- Type over bytes in the hex view (hex digits or, after Tab, ASCII characters) and save them with Ctrl+S. Changed bytes are red, Ctrl+Z undoes, and the size of the file stays the same
- Rename (F2), delete (Del), and Krunch, which moves the files together so that the free space is in one piece

Each change is saved at once, except in the hex view. Before the first one, the image is copied to `<name>.bak_<date>_<time>` in the same folder.
A file needs free blocks in one piece, and a volume holds at most 77 files.
An image cannot be changed when the order of its blocks is not certain: some sizes have more than one layout, and only code files on the disk show which one is used.
Changes are refused when the D88 header says that the disk is write-protected, when another program has changed the image file, and when the image could no longer be recognized afterwards.

A disk that can be read here does not always work in its machine after a change: some programs expect files at fixed places.

## Supported images

| Format | Notes |
|---|---|
| Raw image | Blocks in order. The volume can start anywhere in the file |
| Apple II 140 KB | DOS 3.3 order (`.dsk`, `.do`) and ProDOS order (`.po`) |
| Apple II WOZ (`.woz`) | 5.25-inch disks with 16 sectors a track, WOZ 1 and 2. Read-only: the files can be viewed, extracted and copied to other disks, but the image cannot be changed |
| D88 | Also files with several disks |
| PC-98 FDI | Volumes that start at cylinder 0 or 1 |
| PC-DOS 320 KB / 640 KB | Including 320 KB disks that use side 1 in reverse order, and 640 KB disks saved as 720 KB images |

Both byte orders of the p-System directory are read. Big-endian volumes have only been tested with volumes made for the tests, not with real disks.

Not supported: Apple II `.nib`, 3.5-inch `.woz`, Macintosh HFS disks, disks with other sector interleaving, and subsidiary volumes (`.SVOL`) inside a volume.

Files shown in gray cannot be read, because they continue past the end of the image or, in a WOZ image, have a damaged sector.

## Building

```
dotnet run --project src/PSysExplorer -- <path to image>
dotnet test
```

To make `dist/PSysExplorer.exe` (a single file that needs the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)):

```
pwsh tools/publish.ps1
```

To make the release packages, run `pwsh tools/package/package.ps1 -Version 1.0.0`. Pushing a tag such as `v1.0.0` makes them on GitHub and publishes them as a release.

No disk images are included. To test with your own, set the environment variable `PSYSEXPLORER_MEDIA` to the folder that has them.

## License

[MIT](LICENSE). The screenshots show disks of the Wizardry games only to illustrate the tool. The copyright of the game data in them belongs to its owners, Wizardry is a trademark of its owners, and this project is not affiliated with them.

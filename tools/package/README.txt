PSysExplorer {VERSION}
====================

An explorer for UCSD p-System disk images.
It shows the files on the disks, and copies them to and from Windows
and between disks.

https://github.com/Aile2017/PSysExplorer


Supported images
----------------
  Raw images, also when the volume does not start at the beginning
  Apple II 140 KB (.dsk, .do, .po; .woz read-only)
  D88, PC-98 FDI
  PC-DOS 320 KB / 640 KB
No disk images are included.


Requirements
------------
64-bit Windows 10 or 11.
The "runtime-required" package also needs the .NET 10 Desktop Runtime:
  https://dotnet.microsoft.com/download/dotnet/10.0


How to use
----------
1. Start PSysExplorer.exe and open disk images: File -> Open,
   drag and drop them onto the window, or PSysExplorer.exe <image>.
2. Select a file to see it as text, p-code or hex. The Block Map tab
   shows which file uses which blocks.
3. File -> Extract, or drag files to a folder, to copy them to Windows.

Changing a disk
---------------
Images are opened read-only. To change one:

1. Close the emulator, or at least eject the disk, first.
2. Select the image and choose Edit -> Allow Changes to This Image.
3. Drag files from another volume or from Windows, rename (F2),
   delete (Del), Krunch, or type over bytes in the hex view (Ctrl+S saves).

Each change is saved at once, except in the hex view.
Before the first one the original file is kept next to the image as
<name>.bak_<date>_<time>.


Notes
-----
- The screen is English or Japanese, following the Windows display language.
- A disk may stop working in its machine after a change, because some
  programs expect files at fixed places. Keep your own copy of the images.
- PSysExplorer is released under the MIT License (LICENSE.txt). Use it at your own risk.

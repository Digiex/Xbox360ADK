# Native libraries

An app can call C code of its own, or a library's, through a native DLL beside its `default.xex`: a title DLL that
xsdk's `elf2xex --title-dll` makes, which the app P/Invokes by ordinal and the runtime loads the first time it's
called. `adkmedia.dll` ([Media playback](media.md), "The DLL") is one. This page covers what a library's author does so
that the DLL loads in any app: where it goes, and how to ship it so the kit can move it when its address is taken.

## Why a DLL needs to move

The console's loader doesn't relocate a XEX. It maps a DLL at the base the DLL was linked at, or fails the load with
`STATUS_CONFLICTING_ADDRESSES` (0xC0000018). A P/Invoke into it then fails with `DllNotFoundException`. The base has
to be free in every app that carries the DLL, and what's free depends on the app:

- **The host's image** starts at 0x82000000. Its size depends on the app: an AOT host with a larger JIT pool
  (`Adk360AotJitPool`, [Ahead of time](aot.md)) reaches further.
- **The app's AOT images** (`*.ni.dll`) go from the host's end. The kit lays them out around the native DLLs it finds.
- **Other native DLLs** in the same app, `adkmedia.dll` at 0x88000000 among them.
- **The system's pages**, mapped while an ADK app runs on the console: 0x8C000000, 0x8E000000 to 0x8E060000 and
  0x8F040000.

A DLL that ships its relocations beside it doesn't have to guess. When the app is built, the kit checks every
native DLL against all of the above, and moves one whose range is taken to a free range (see "What the build does",
below). A DLL without relocations stays at its base, and a build that would load it over something else stops.

## Making a movable DLL

1. **Link it for `elf2xex --title-dll`** as xsdk's guide says ("DLLs"): with xsdk's `src/xsdk_dll.ld`, or a script
   of your own that lays the DLL out the same way, at a base given with `-Wl,--defsym=xsdk_dll_base=<base>`. Export
   its functions by ordinal (`XSDK_EXPORT`, from 1, without gaps).
2. **Keep the link's relocations** in the ELF: add `-Wl,-q` (`--emit-relocs`) to the link. elf2xex leaves them out of
   the DLL, so the DLL is the same, byte for byte, with or without it.
3. **Write the relocations file** from the ELF with `xex-relocs.py`: in the kit's `tools` folder, and in the
   Adk360.Sdk NuGet package's `tools` folder. It needs only Python 3.

   ```make
   $(CC) -static -nostdlib -T $(XSDK)/src/xsdk_dll.ld -Wl,--defsym=xsdk_dll_base=0x8A000000 -Wl,-q \
       -o mylib.elf mylib.o $(LIBS)
   python3 $(XSDK)/tools/elf2xex.py --title-dll mylib.elf mylib.dll
   python3 $(ADK)/tools/xex-relocs.py mylib.elf mylib.relocs
   ```

   It prints how many relocations it kept. It stops if the link has a relocation that a move can't change (a whole
   address in the DLL kept in 16 bits or fewer, such as an absolute branch into it); compile such code
   position-independently, or keep that DLL at a fixed base.
4. **Ship the two files together, from the same link**, named `<name>.dll` and `<name>.relocs`. The relocations name
   the base and image size they were made for, and a move with a file from another build is refused. elf2xex writes
   the DLL's file name into it, so give elf2xex the name the app P/Invokes rather than renaming the file later.

The base you link at still matters: it's where the DLL stays in every app that has room there. Pick one between
0x82000000 and 0x8C000000, on 64 KB, that the apps you expect leave free: below 0x88000000 an app with a large host
takes it, and from 0x88000000 to 0x88CC0000 is `adkmedia.dll`'s.

## Bringing it into an app

The DLL and its relocations go beside `default.xex`, in the package's top folder: the kit looks for native DLLs
there only. In the app's project, or in the `.targets` file of a NuGet package that carries the library:

```xml
<ItemGroup>
  <None Include="$(MyLibDir)/mylib.dll;$(MyLibDir)/mylib.relocs"
        Link="%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest" Visible="false" />
</ItemGroup>
```

The app calls it by ordinal; the runtime finds the DLL beside `default.xex`:

```csharp
[DllImport("mylib.dll", EntryPoint = "#1")] static extern int mylib_init(int flags);
```

## What the build does

The package step (`adk360 package`, in every build), and `adk360 aot` once it has put its host in, check each
`*.dll` beside `default.xex` that is a XEX (assemblies and `*.ni.dll` images aren't). Each DLL's range, from its
headers, is checked against the host's image, the system's pages and the other DLLs:

- **Nothing in the way:** the DLL stays where it is.
- **Its range taken, with `<name>.relocs` beside it:** it moves to the highest free range below 0x8C000000, and the
  build says so:

  ```
  Adk360.Build: mylib.dll moved from 8A000000 to 8B340000: its range overlapped the host's image (default.xex)
  ```

  The moved DLL replaces the one in the package, and its `.relocs` is rewritten for the new base. The file is the
  same as a link of the DLL at that base would give. DLLs that can't move keep their bases first; the ones that can
  move go around them.
- **Its range taken, without relocations:** the build stops, naming both ranges:

  ```
  adk360: error: mylib.dll (8A000000-8A400000) overlaps the host's image (default.xex) (82000000-8A4B0000), and has no
  relocations beside it to move with: link it at another base
  ```

The AOT images are laid out after this, around the DLLs wherever they ended up. Plugins' images on the console do
the same.

## Checking a DLL moves

`adk360 rebase <dll> <relocs> <base> <out>` moves a DLL by hand. To check that a library's relocations are complete,
link it a second time at another base, with the same file name, and compare:

```sh
# in WSL: the same link at 0x8A000000 (mylib.dll) and at 0x89350000 (b/mylib.dll)
```
```powershell
adk360 rebase mylib.dll mylib.relocs 89350000 moved\mylib.dll
fc.exe /b moved\mylib.dll b\mylib.dll
```

The two files should be the same, byte for byte. The kit's own check did this for `adkmedia.dll` (moves between
0x88000000, 0x84020000 and 0x89350000) and for xsdk's test DLLs `dll_target` (imports and named exports) and
`dll_plain` (no imports). `adk360 place <package>` runs the build's check on a package folder.

## What a move changes

A move is always by whole 64 KB pages. In the DLL's image, only the words that hold an address in the image change:
a full address (`R_PPC_ADDR32`) by the move, and the high half of one (`R_PPC_ADDR16_HA` and `_HI`, from
`lis`/`addis`) by the move's high half. The low half (`R_PPC_ADDR16_LO`) and anything relative stay as they are, as
do addresses outside the image (the kernel's). Then what elf2xex wrote with the base in it: the entry point, the image
base in the XEX headers and the PE headers, the export table and its address, and the addresses in the import
records, with the digests over all of them (`msbuild/Adk360.Build/XexRebase.cs`).

A DLL that keeps addresses in some other way the link can't see (an address worked out at run time from the base it
was built for, or written into a file) would be wrong after a move: take the base from the loader, or from a symbol,
instead.

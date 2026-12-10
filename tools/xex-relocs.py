#!/usr/bin/env python3
"""xex-relocs.py <dll.elf> <out.relocs>: what adk360 needs to move a title DLL to another base, from the DLL's ELF.

For any DLL linked for xsdk's elf2xex --title-dll at a base given as the symbol xsdk_dll_base (xsdk's src/xsdk_dll.ld,
native/media/adkmedia.ld), with -Wl,-q (--emit-relocs) to keep the link's relocations in the ELF. Ship the file as
<name>.relocs beside <name>.dll, and adk360 moves the DLL when an app's host or another DLL takes its range
(msbuild/Adk360.Build/NativeDlls.cs and XexRebase.cs; docs/native-libraries.md).

The DLL moves by a multiple of 64 KB, so only the words that hold an address in the image change by the move, or its
high half: R_PPC_ADDR32 (the move), and R_PPC_ADDR16_HI and _HA (the move's high half; the low half, R_PPC_ADDR16_LO,
stays, and a move of whole 64 KB pages changes no carry into the high half). Relative relocations stay as they are, as
does any relocation whose target isn't in the image (the kernel's addresses, absolute symbols). A relocation that
would need another kind of change is an error, as the DLL couldn't be moved then.

The file: "ADKRELOC", then big-endian words: the version (1), the base the DLL was linked at, the image's size, the
count, then each relocation as its offset in the image shifted 8 bits left, or'd with its type; all of it but the
first 8 bytes compressed with zlib.
"""
import struct
import sys
import zlib

R_PPC_ADDR32, R_PPC_ADDR24, R_PPC_ADDR16, R_PPC_ADDR16_LO, R_PPC_ADDR16_HI, R_PPC_ADDR16_HA = 1, 2, 3, 4, 5, 6
R_PPC_ADDR14, R_PPC_ADDR14_BRTAKEN, R_PPC_ADDR14_BRNTAKEN = 7, 8, 9
R_PPC_UADDR32, R_PPC_UADDR16 = 24, 25
MOVED = {R_PPC_ADDR32, R_PPC_ADDR16_HI, R_PPC_ADDR16_HA, R_PPC_UADDR32}
UNCHANGED = {R_PPC_ADDR16_LO}
CANT_MOVE = {R_PPC_ADDR24, R_PPC_ADDR16, R_PPC_ADDR14, R_PPC_ADDR14_BRTAKEN, R_PPC_ADDR14_BRNTAKEN, R_PPC_UADDR16}
# Relative to the place, or to a base in the image that moves with it (small data, the section): the same after a move.
RELATIVE = {10, 11, 12, 13, 26, 32, 33, 34, 35, 36, 109}
SHF_ALLOC = 2
SHT_RELA, SHT_NOBITS, SHT_SYMTAB = 4, 8, 2
PAGE = 0x10000
BASE_SYMBOL = "xsdk_dll_base"


def fail(message):
    sys.exit(f"xex-relocs.py: {message}")


def main():
    elf_path, out_path = sys.argv[1], sys.argv[2]
    data = open(elf_path, "rb").read()
    if data[:4] != b"\x7fELF" or data[4] != 1 or data[5] != 2:
        fail("not a 32-bit big-endian ELF")
    shoff, = struct.unpack_from(">I", data, 0x20)
    shentsize, shnum, shstrndx = struct.unpack_from(">HHH", data, 0x2E)
    sections = []
    for i in range(shnum):
        name, kind, flags, address, offset, size, link, info, _, entsize = struct.unpack_from(">10I", data,
            shoff + i * shentsize)
        sections.append(dict(name=name, kind=kind, flags=flags, address=address, offset=offset, size=size, link=link,
            info=info, entsize=entsize))
    names = sections[shstrndx]
    for section in sections:
        start = names["offset"] + section["name"]
        section["name"] = data[start:data.index(b"\0", start)].decode()

    symtab = next(s for s in sections if s["kind"] == SHT_SYMTAB)
    strtab = sections[symtab["link"]]
    symbols = []
    for i in range(symtab["size"] // 16):
        name, value, _, _, _, shndx = struct.unpack_from(">IIIBBH", data, symtab["offset"] + i * 16)
        start = strtab["offset"] + name
        symbols.append((data[start:data.index(b"\0", start)].decode(), value, shndx))
    base = next((value for name, value, _ in symbols if name == BASE_SYMBOL), None)
    if base is None or base % PAGE:
        fail(f"the ELF has no {BASE_SYMBOL} on 64 KB (link with -Wl,--defsym={BASE_SYMBOL}=<base>)")
    loaded = [s for s in sections if s["flags"] & SHF_ALLOC and s["size"]]
    end = max(s["address"] + s["size"] for s in loaded)
    image_bytes = (end - base + PAGE - 1) // PAGE * PAGE

    def in_image(address):
        return base <= address < base + image_bytes

    relocations = []
    for rela in sections:
        if rela["kind"] != SHT_RELA:
            continue
        target = sections[rela["info"]]
        # Sections the image doesn't hold (.xsdk.imports, .xsdk.exports: elf2xex reads them) and debug information.
        if not target["flags"] & SHF_ALLOC or target["kind"] == SHT_NOBITS:
            continue
        for i in range(rela["size"] // 12):
            offset, info, addend = struct.unpack_from(">IIi", data, rela["offset"] + i * 12)
            kind, symbol = info & 0xFF, info >> 8
            if kind == 0:
                continue
            _, value, _ = symbols[symbol]
            place = offset
            if not in_image(place):
                fail(f"a relocation at {place:#010x}, outside the image")
            if kind in RELATIVE or kind in UNCHANGED:
                continue
            # The kernel's addresses and other absolute ones stay; one at the image's end counts as the image's.
            pointed = (value + addend) & 0xFFFFFFFF
            if not (base <= pointed <= base + image_bytes):
                continue
            if kind in MOVED:
                relocations.append((place - base) << 8 | kind)
            elif kind in CANT_MOVE:
                fail(f"relocation type {kind} at {place:#010x} holds an address in the image that a move can't change")
            else:
                fail(f"relocation type {kind} at {place:#010x} isn't known")
    relocations.sort()
    body = struct.pack(">IIII", 1, base, image_bytes, len(relocations))
    body += struct.pack(f">{len(relocations)}I", *relocations)
    open(out_path, "wb").write(b"ADKRELOC" + zlib.compress(body, 9))
    print(f"xex-relocs.py: {len(relocations)} relocations of an image of {image_bytes:#x} bytes at {base:#010x}")


if __name__ == "__main__":
    main()

/* Lays a DLL of Mono AOT images out for elf2xex --title-dll, as xsdk's src/xsdk_dll.ld does: read-only, code and
   writable data each on their own 64 KB page, from xsdk_dll_base (--defsym). The images are whole: no constructors,
   no TLS, no unwind tables of the toolchain's (Mono keeps its own in .rodata), no debug sections. Adk360.Build's nidll
   lays an image out the same way with no linker; reference_nidll.sh links with this to check it. */
OUTPUT_FORMAT("elf32-powerpc")
OUTPUT_ARCH(powerpc:common)
ENTRY(DllMain)

SECTIONS
{
	. = xsdk_dll_base + 0x1000;
	.rdata : {
		*(.rodata .rodata.* .gnu.linkonce.r.*)
		*(.sdata2 .sdata2.* .sbss2 .sbss2.*)
	}

	. = ALIGN(0x10000);
	.text : {
		*(.text .text.*)
	}

	. = ALIGN(0x10000);
	.init_array : {
		KEEP(*(.preinit_array .init_array .init_array.* .fini_array .fini_array.*))
	}
	ASSERT(SIZEOF(.init_array) == 0, "AOT images have no constructors")
	.tdata : {
		*(.tdata .tdata.* .tbss .tbss.*)
	}
	ASSERT(SIZEOF(.tdata) == 0, "AOT images have no TLS")
	.data : {
		*(.data .data.* .gnu.linkonce.d.*)
		*(.sdata .sdata.*)
	}
	.bss : {
		*(.sbss .sbss.* .bss .bss.* COMMON)
	}
	__aotdll_end = .;
	ASSERT(__aotdll_end <= xsdk_dll_limit, "the AOT DLL runs past its room: lower the base or limit")

	.xsdk.imports 0 : {
		KEEP(*(.xsdk.imports))
	}
	.xsdk.exports 0 : {
		KEEP(*(.xsdk.exports))
	}

	/DISCARD/ : {
		*(.eh_frame .debug_* .comment .note.* .gnu.attributes)
	}
}

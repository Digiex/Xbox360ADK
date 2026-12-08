/* Lays adkmedia.dll out for xsdk's elf2xex --title-dll, as xsdk's src/xsdk_dll.ld does: read-only, code and writable
   data each on their own 64 KB pages, from xsdk_dll_base (the Makefile's BASE, given with --defsym), below 0x90000000.
   Unlike xsdk_dll.ld it keeps the constructors, which adk_media_init runs (runtime.c), and allows emulated TLS, whose
   pthread keys and heap adk_media_init sets up. Nothing registers unwind frames in the DLL, so .eh_frame goes. */
OUTPUT_FORMAT("elf32-powerpc")
OUTPUT_ARCH(powerpc:common)
ENTRY(adk_media_dll_main)

SECTIONS
{
	/* elf2xex puts the PE headers and the export table in the first 4 KB. */
	. = xsdk_dll_base + 0x1000;
	.rdata : {
		*(.rodata .rodata.* .gnu.linkonce.r.*)
		*(.sdata2 .sdata2.* .sbss2 .sbss2.*)
		*(.gcc_except_table .gcc_except_table.*)
	}

	. = ALIGN(0x10000);
	.text : {
		/* Imports first: Xenia runs a tail call's target as the caller (xenia:src/xenia/cpu/ppc/ppc_scanner.cc:204). */
		*(.text.xsdk_thunk_*)
		*(.text .text.*)
	}

	. = ALIGN(0x10000);
	.preinit_array : {
		__preinit_array_start = .;
		KEEP(*(.preinit_array))
		__preinit_array_end = .;
	}
	.init_array : {
		__init_array_start = .;
		KEEP(*(SORT_BY_INIT_PRIORITY(.init_array.*)))
		KEEP(*(.init_array))
		__init_array_end = .;
	}
	.fini_array : {
		KEEP(*(SORT_BY_INIT_PRIORITY(.fini_array.*)))
		KEEP(*(.fini_array))
	}
	.tdata : {
		*(.tdata .tdata.* .gnu.linkonce.td.* .tbss .tbss.* .gnu.linkonce.tb.*)
	}
	ASSERT(SIZEOF(.tdata) == 0, "a DLL has no TLS header: native __thread variables would have no storage")
	.data : {
		*(.data .data.* .gnu.linkonce.d.*)
		*(.sdata .sdata.*)
	}
	.bss : {
		*(.sbss .sbss.* .bss .bss.* COMMON)
	}
	__adk_media_image_end = .;
	ASSERT(__adk_media_image_end <= 0x90000000, "adkmedia.dll must end below 0x90000000: lower BASE")

	.xsdk.imports 0 : {
		KEEP(*(.xsdk.imports))
	}
	/* What XSDK_EXPORT lists; elf2xex makes it the export table. */
	.xsdk.exports 0 : {
		KEEP(*(.xsdk.exports))
	}

	/DISCARD/ : {
		*(.eh_frame .comment .note.* .gnu.attributes)
	}
}

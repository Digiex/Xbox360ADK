#!/bin/bash
# build_aotdll.sh OUT.dll BASE LIMIT IMAGE.s|IMAGE.o ...: links Mono AOT images into one title DLL at BASE (hex, no 0x),
# ending below LIMIT, exporting ordinal 1: adk_aot_modules(), a null-ended list of the images' info symbols, as
# link_check.sh's xsdk_aot_modules lists them for host.c.
set -euo pipefail
out=$1; base=$2; limit=$3; shift 3
here=$(cd "$(dirname "$0")" && pwd)
G=${TOOLCHAIN:-$HOME/xsdk-gcc/bin/powerpc-xsdk-elf-}
XSDK=${XSDK:-$HOME/xsdk}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
objects=()
modules=()
for file in "$@"; do
	case "$file" in
	*.s)
		o="$work/$(basename "${file%.*}").o"
		"${G}gcc" -mcpu=cell -mcall-xsdk -fno-pic -Wa,-mregnames,-many -c -x assembler "$file" -o "$o"
		;;
	*) o=$file ;;
	esac
	objects+=("$o")
	modules+=($("${G}nm" "$o" | grep -o 'mono_aot_module_[A-Za-z0-9_]*_info' | sort -u))
done
{
	echo '#include "xsdk/export.h"'
	for module in "${modules[@]}"; do echo "extern void *$module;"; done
	echo "static void **const modules[] = {"
	for module in "${modules[@]}"; do echo "	(void **)&$module,"; done
	echo "	0};"
	echo 'void **const *adk_aot_modules(void) { return modules; }'
	echo 'int DllMain(void *module, unsigned reason, void *reserved) { (void)module; (void)reason; (void)reserved; return 1; }'
	echo 'XSDK_EXPORT(1, adk_aot_modules);'
} > "$work/aotdll.c"
"${G}gcc" -mcpu=cell -mcall-xsdk -fno-pic -O2 -I"$XSDK/include" -c "$work/aotdll.c" -o "$work/aotdll.o"
"${G}gcc" -static -nostdlib -T "$here/aotdll.ld" -Wl,--defsym=xsdk_dll_base=0x$base -Wl,--defsym=xsdk_dll_limit=0x$limit \
	-o "$work/aot.elf" "$work/aotdll.o" "${objects[@]}"
python3 "$XSDK/tools/elf2xex.py" --title-dll "$work/aot.elf" "$out"
"${G}size" -A "$work/aot.elf" | grep -E '^\.(rdata|text|data|bss) '
echo "${#modules[@]} images in $out ($(stat -c %s "$out") bytes)"

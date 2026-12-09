#!/bin/bash
# reference_nidll.sh OUT.dll BASE IMAGE.s: the title DLL Adk360.Build's nidll should write for IMAGE.s at BASE (hex, no
# 0x), made with GNU as and ld (aotdll.ld) and xsdk's elf2xex.py --title-dll, for tools/Test-NiDll.ps1 to compare. The
# entry and the export are what nidll adds: li r3, 1; blr after the image's code, and ordinal 1 the image's info symbol.
set -euo pipefail
out=$1; base=$2; image=$3
here=$(cd "$(dirname "$0")" && pwd)
G=${TOOLCHAIN:-$HOME/xsdk-gcc/bin/powerpc-xsdk-elf-}
XSDK=${XSDK:-$HOME/xsdk}
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
info=$(grep -o 'mono_aot_module_[A-Za-z0-9_]*_info' "$image" | sort -u)
[ "$(echo "$info" | wc -l)" = 1 ] || { echo "reference_nidll: $image: want one info symbol, have: $info" >&2; exit 1; }
"${G}gcc" -mcpu=cell -mcall-xsdk -fno-pic -Wa,-mregnames,-many -c -x assembler "$image" -o "$work/image.o"
cat > "$work/entry.s" <<EOF
	.text
	.globl DllMain
DllMain:
	li 3, 1
	blr
	.section .xsdk.exports, ""
	.long 1
	.long $info
EOF
"${G}gcc" -mcpu=cell -c -x assembler "$work/entry.s" -o "$work/entry.o"
"${G}gcc" -static -nostdlib -T "$here/aotdll.ld" -Wl,--defsym=xsdk_dll_base=0x$base -Wl,--defsym=xsdk_dll_limit=0x90000000 \
	-o "$work/image.elf" "$work/image.o" "$work/entry.o"
python3 "$XSDK/tools/elf2xex.py" --title-dll "$work/image.elf" "$out"

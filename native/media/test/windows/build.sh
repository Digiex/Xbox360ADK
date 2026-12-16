#!/bin/bash
# Builds adkmedia.dll for Windows (x86-64, with mingw-w64 in WSL) over FFmpeg-xenon and the pretend console, for
# MediaPlayerCheck, which runs the kit's MediaPlayer and VideoView on it.
#
#   build.sh [FFmpeg-xenon's tree] [where FFmpeg is built] [zlib's source]
set -e
src=${1:-$HOME/build/ffmpeg-xenon} out=${2:-$HOME/build/ffmpeg-win} zlib=${3:-$HOME/build/zlib-1.3.1}
here=$(cd "$(dirname "$0")" && pwd) cross=x86_64-w64-mingw32
mkdir -p "$out/zlib" "$out/lib"

if [ ! -f "$out/lib/libavformat.a" ] || [ "$(cat "$out/commit" 2>/dev/null)" != "$(git -C "$src" rev-parse HEAD)" ]; then
	cd "$out"
	cp "$zlib/zlib.h" "$zlib/zconf.h" zlib/
	for f in adler32 crc32 compress deflate inffast inflate inftrees trees uncompr zutil; do
		$cross-gcc -O2 -c "$zlib/$f.c" -o "zlib/$f.o"
	done
	rm -f lib/libz.a
	$cross-ar rcs lib/libz.a zlib/*.o
	. "$src/xsdk/components.sh"
	# shellcheck disable=SC2046
	"$src/configure" --prefix="$out" --arch=x86_64 --target-os=mingw32 --cross-prefix=$cross- \
		--enable-static --disable-shared --enable-pthreads --disable-w32threads --disable-x86asm --disable-inline-asm \
		--disable-autodetect --enable-zlib --extra-cflags="-I$out/zlib" --extra-ldflags="-L$out/lib" \
		--disable-doc --disable-debug --disable-avdevice --disable-avfilter --disable-programs \
		--disable-everything $(ffmpeg_components) --enable-swscale --enable-swresample > configure.log
	make -j"$(nproc)" > make.log 2>&1
	make install-libs install-headers > /dev/null
	git -C "$src" rev-parse HEAD > commit
fi

# Exported by ordinal, as the console's DLL; 100 stands for the host's log sink, which the kit asks __Internal for.
cd "$here/.."
{
	printf 'LIBRARY adkmedia.dll\nEXPORTS\n'
	grep -o 'XSDK_EXPORT([0-9]*, [a-z_]*)' ../adk_media.c | sed -E 's/XSDK_EXPORT\(([0-9]+), ([a-z_]+)\)/ \2 @\1/'
	echo ' adk_native_log_sink @100'
} > "$out/adkmedia.def"
echo 'void *adk_native_log_sink(void) { return 0; }' > "$out/sink.c"
mkdir -p "$here/bin"
$cross-gcc -shared -O2 -g -std=gnu17 -D__USE_MINGW_ANSI_STDIO=1 -include "$here/compat.h" -w \
	-Ihost -I.. -I"$out/include" -o "$here/bin/adkmedia.dll" ../adk_media.c host.c "$out/sink.c" "$out/adkmedia.def" \
	-static -Wl,--start-group "$out"/lib/*.a -Wl,--end-group -lws2_32 -lbcrypt -lole32 -luser32 -lpthread -lwinmm
echo "built $here/bin/adkmedia.dll"

# Builds adkmedia.dll, the kit's media playback (adk_media.c) on FFmpeg in an Xbox 360 DLL that MediaPlayer loads from
# beside default.xex the first time it's used (docs/media.md). In WSL: make, or tools\Build-MediaDll.ps1 from Windows.
# XSDK is an xsdk checkout, built (make), whose elf2xex has --title-dll; FFMPEG_OUT the out folder of
# Digiex/FFmpeg-xenon's xsdk/build_ffmpeg.sh, built from the commit in ffmpeg-xenon.commit; OUT where the DLL and
# FFmpeg's licence go.
XSDK ?= $(HOME)/xsdk
TOOLCHAIN ?= $(HOME)/xsdk-gcc/bin/powerpc-xsdk-elf-
ELF2XEX ?= $(XSDK)/tools/elf2xex.py
FFMPEG_OUT ?= $(HOME)/build/ffmpeg-xsdk
OUT ?= build
CC := $(TOOLCHAIN)gcc
BUILD := build
# Free in an ADK app on the devkit, where pages are mapped at 0x8C000000, 0x8E000000 and 0x8F040000 (XBDM's walkmem,
# docs/media.md), clear of a host image of up to 96 MB from 0x82000000; the image, about 13 MB, ends at 0x88CF0000.
# adk360 moves it elsewhere when an app's own DLLs or its host need the range, with adkmedia.relocs (tools/xex-relocs.py).
BASE := 88000000

FFMPEG_LIBS := $(FFMPEG_OUT)/lib/libavformat.a $(FFMPEG_OUT)/lib/libavcodec.a $(FFMPEG_OUT)/lib/libswscale.a \
	$(FFMPEG_OUT)/lib/libswresample.a $(FFMPEG_OUT)/lib/libavutil.a $(FFMPEG_OUT)/lib/libz.a $(FFMPEG_OUT)/lib/libh264gpu.a
OBJECTS := $(BUILD)/runtime.o $(BUILD)/adk_media.o $(BUILD)/gpu_video.o $(BUILD)/gpu_host.o

CFLAGS := -mcpu=cell -fno-pic -O2 -g -std=gnu17 -Wall -Wextra -Werror -I$(XSDK)/include -I$(FFMPEG_OUT)/include
LIBS := -Wl,--start-group $(FFMPEG_LIBS) $(XSDK)/build/libxsdk.a -lc -lm -lgcc -Wl,--end-group

all: $(OUT)/adkmedia.dll $(OUT)/adkmedia.relocs $(OUT)/COPYING.LGPLv2.1

$(OUT)/adkmedia.dll: $(BUILD)/adkmedia.elf | $(OUT)
	@grep -q -e '--title-dll' $(ELF2XEX) || { echo "$(ELF2XEX) has no --title-dll: use an xsdk with title DLLs"; exit 1; }
	python3 $(ELF2XEX) --title-dll $< $@

# What adk360 needs to move the DLL to another base: the relocations -Wl,-q keeps in the ELF.
$(OUT)/adkmedia.relocs: $(BUILD)/adkmedia.elf ../../tools/xex-relocs.py | $(OUT)
	python3 ../../tools/xex-relocs.py $< $@

$(OUT)/COPYING.LGPLv2.1: $(FFMPEG_OUT)/COPYING.LGPLv2.1 | $(OUT)
	cp $< $@

# BASE reaches adkmedia.ld, and through the ELF elf2xex, as the symbol xsdk_dll_base. -q keeps the relocations in the
# ELF (tools/xex-relocs.py); elf2xex leaves them out of the DLL.
$(BUILD)/adkmedia.elf: $(OBJECTS) $(FFMPEG_LIBS) adkmedia.ld $(XSDK)/build/libxsdk.a
	$(CC) -static -nostdlib -T adkmedia.ld -Wl,--defsym=xsdk_dll_base=0x$(BASE) -Wl,--gc-sections -Wl,-q \
		-Wl,-Map,$(BUILD)/adkmedia.map -o $@ $(OBJECTS) $(LIBS)

$(BUILD)/adk_media.o: | ffmpeg-check
$(BUILD)/%.o: %.c runtime.h gpu_video.h adk_gpu.h | $(BUILD)
	$(CC) $(CFLAGS) -ffunction-sections -fdata-sections -c $< -o $@

# FFMPEG_OUT built from the FFmpeg-xenon commit this was tested with.
ffmpeg-check:
	@tested=$$(cat ffmpeg-xenon.commit); built=$$(cat $(FFMPEG_OUT)/ffmpeg-xenon.commit 2> /dev/null | tr -d '\n'); \
	[ "$$built" = "$$tested" ] || echo "adkmedia: $(FFMPEG_OUT) was built from FFmpeg-xenon $${built:-(unknown)};" \
		"this was tested with $$tested" >&2

$(sort $(BUILD) $(OUT)):
	mkdir -p $@

clean:
	rm -rf $(BUILD)

.PHONY: all clean ffmpeg-check

# adk_media.c on a PC (Linux), over a PC build of the same FFmpeg-xenon (its xsdk/tests/build_host.sh), to try what
# needs no console: make, then run.py with an ffmpeg that can encode the test files. docs/media.md, "Trying it on a PC".
FFMPEG_HOST ?= $(HOME)/build/ffmpeg-host
BUILD ?= build
SANITIZE ?= address,undefined
CFLAGS := -O1 -g -std=gnu17 -D_GNU_SOURCE -Wall -Wextra -Wno-deprecated-declarations -fsanitize=$(SANITIZE) \
	-Ihost -I.. -I$(FFMPEG_HOST)/include
FFMPEG_LIBS := $(addprefix $(FFMPEG_HOST)/lib/lib,avformat.a avcodec.a swscale.a swresample.a avutil.a)

$(BUILD)/mediatest: mediatest.c host.c host.h ../adk_media.c $(wildcard host/xsdk/*.h) $(FFMPEG_LIBS)
	mkdir -p $(BUILD)
	$(CC) $(CFLAGS) -o $@ mediatest.c host.c ../adk_media.c $(FFMPEG_LIBS) -lz -lm -lpthread

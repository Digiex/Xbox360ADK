# Builds updater.xex, which finishes an app's update once the app has ended (updater.c): in WSL, make. XSDK is an xsdk
# checkout, built, of a version whose rename and unlink take files that are open elsewhere.
XSDK ?= $(HOME)/xsdk
TOOLCHAIN ?= $(HOME)/xsdk-gcc/bin/powerpc-xsdk-elf-
OUT ?= build
CC := $(TOOLCHAIN)gcc
CFLAGS := -mcpu=cell -fno-pic -O2 -g -std=gnu17 -Wall -Wextra -Werror -I$(XSDK)/include

all: $(OUT)/updater.xex

$(OUT)/updater.xex: $(OUT)/updater.elf
	python3 $(XSDK)/tools/elf2xex.py $< $@

$(OUT)/updater.elf: $(OUT)/updater.o $(XSDK)/build/libxsdk.a
	$(CC) $(CFLAGS) -static -nostdlib -T $(XSDK)/src/xsdk.ld -o $@ $(filter %.o,$^) \
		-Wl,--start-group $(XSDK)/build/libxsdk.a -lc -lm -lgcc -Wl,--end-group

$(OUT)/updater.o: updater.c | $(OUT)
	$(CC) $(CFLAGS) -c -o $@ $<

$(OUT):
	mkdir -p $@

clean:
	rm -rf $(OUT)

.PHONY: all clean
.DELETE_ON_ERROR:

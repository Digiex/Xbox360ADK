# Builds updater.xex, which finishes an app's update once the app has ended (updater.c): in WSL, make. XSDK is an xsdk
# checkout, built, of a version whose rename and unlink take files that are open elsewhere. tools\Build-Updater.ps1
# runs it and puts updater.xex where an app with Adk360Updater takes it.
XSDK ?= $(HOME)/xsdk
TOOLCHAIN ?= $(HOME)/xsdk-gcc/bin/powerpc-xsdk-elf-
OUT ?= build
CC := $(TOOLCHAIN)gcc
CFLAGS := -mcpu=cell -fno-pic -O2 -g -std=gnu17 -Wall -Wextra -Werror -I$(XSDK)/include
# SPLASH=1: the app's splash.raw on screen while the job is done (updater.c, show_splash). Off: the screen stays as
# it was.
ifeq ($(SPLASH),1)
CFLAGS += -DUPDATER_SPLASH
endif

all: $(OUT)/updater.xex

$(OUT)/updater.xex: $(OUT)/updater.elf
	python3 $(XSDK)/tools/elf2xex.py $< $@

$(OUT)/updater.elf: $(OUT)/updater.o $(XSDK)/build/libxsdk.a
	$(CC) $(CFLAGS) -static -nostdlib -T $(XSDK)/src/xsdk.ld -o $@ $(filter %.o,$^) \
		-Wl,--start-group $(XSDK)/build/libxsdk.a -lc -lm -lgcc -Wl,--end-group

$(OUT)/updater.o: updater.c | $(OUT)
	$(CC) $(CFLAGS) -c -o $@ $<

# The same source for the PC, which tests/updater_vectors.py runs its jobs through (make test, with python3 and the
# managed runner left out: --native only).
$(OUT)/updater-host: updater.c | $(OUT)
	cc -O1 -g -std=gnu17 -Wall -Wextra -Werror -DUPDATER_HOST -o $@ $<

host: $(OUT)/updater-host

test: $(OUT)/updater-host
	python3 ../../tests/updater_vectors.py --native $(abspath $(OUT)/updater-host)

$(OUT):
	mkdir -p $@

clean:
	rm -rf $(OUT)

.PHONY: all clean host test
.DELETE_ON_ERROR:

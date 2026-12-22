# Builds usbmouse.xex, which tries a USB mouse on the console (docs/usb-mouse.md): in WSL, make. make test runs the
# descriptor reader's checks on the PC. XSDK is an xsdk checkout, built.
XSDK ?= $(HOME)/xsdk
TOOLCHAIN ?= $(HOME)/xsdk-gcc/bin/powerpc-xsdk-elf-
OUT ?= build
CC := $(TOOLCHAIN)gcc
TRACE ?=
WARN := -std=gnu17 -Wall -Wextra -Werror
CFLAGS := -mcpu=cell -fno-pic -O2 -g $(WARN) $(TRACE) -I$(XSDK)/include
# The driver runs in DPCs, which have no floating-point or VMX registers.
DPC_CFLAGS := $(CFLAGS) -msoft-float -mno-altivec -ffreestanding -fno-tree-loop-distribute-patterns
HEADERS := hid_mouse.h usb_mouse.h

all: $(OUT)/usbmouse.xex

# The driver as assembly, for the apps' host: link_check.sh compiles the kit's native files with flags of its own, which
# would let floating point into the driver (tools\Native.ps1). Through the objects, so it's checked as they are.
asm: $(OUT)/usb_mouse.s $(OUT)/hid_mouse.s

$(OUT)/%.s: %.c $(OUT)/%.o
	$(CC) $(DPC_CFLAGS) -g0 -S -o $@ $<

$(OUT)/usbmouse.xex: $(OUT)/usbmouse.elf
	python3 $(XSDK)/tools/elf2xex.py $< $@

$(OUT)/usbmouse.elf: $(OUT)/main.o $(OUT)/usb_mouse.o $(OUT)/hid_mouse.o $(XSDK)/build/libxsdk.a
	$(CC) $(CFLAGS) -static -nostdlib -T $(XSDK)/src/xsdk.ld -o $@ $(filter %.o,$^) \
		-Wl,--start-group $(XSDK)/build/libxsdk.a -lc -lm -lgcc -Wl,--end-group

$(OUT)/main.o: main.c $(HEADERS) | $(OUT)
	$(CC) $(CFLAGS) -c -o $@ $<

# check_plugin.py fails code with a floating-point or VMX instruction. A DPC may also call nothing outside these files but
# what the kernel gives it: what's left undefined is the kernel's, or memcpy and memset called by the two functions that
# only the title's thread runs.
$(OUT)/usb_mouse.o $(OUT)/hid_mouse.o: $(OUT)/%.o: %.c $(HEADERS) | $(OUT)
	$(CC) $(DPC_CFLAGS) -c -o $@ $<
	$(TOOLCHAIN)objdump -d $@ | python3 $(XSDK)/tools/check_plugin.py
	! $(TOOLCHAIN)nm -u $@ | grep -vE ' (hid_[a-z_]+|Xex[A-Za-z]+|XboxKrnlVersion|KeDelayExecutionThread|DbgPrint|mem(cpy|set))$$'
	! $(TOOLCHAIN)objdump -dr $@ | awk '/^[0-9a-f]+ </ { f = $$2 } /REL24.*mem(cpy|set)/ { print f }' \
		| grep -vE '^<usb_mouse_(start|info)>:$$'

$(OUT)/test: test.c hid_mouse.c hid_mouse.h | $(OUT)
	gcc $(WARN) -g -fsanitize=address,undefined -fno-sanitize-recover -o $@ test.c hid_mouse.c

test: $(OUT)/test
	$(OUT)/test

$(OUT):
	mkdir -p $@

clean:
	rm -rf $(OUT)

.PHONY: all asm test clean
.DELETE_ON_ERROR:

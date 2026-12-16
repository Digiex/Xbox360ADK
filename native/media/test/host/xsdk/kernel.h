// What adk_media.c uses of xsdk's kernel.h, for the PC (native/media/test).
#ifndef XSDK_KERNEL_H
#define XSDK_KERNEL_H

#include <stdint.h>

typedef int32_t NTSTATUS;
#define STATUS_SUCCESS ((NTSTATUS)0)
#define STATUS_IO_TIMEOUT ((NTSTATUS)0xC00000B5)
#define STATUS_INVALID_HANDLE ((NTSTATUS)0xC0000008)

#endif

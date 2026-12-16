#define XSDK_EXPORT(ordinal, function) _Static_assert((ordinal) > 0, #function)

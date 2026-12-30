// The part of this system header that the headers of SDL need, for any target. The generator has no headers of a system.
#pragma once

#include <stddef.h>

extern "C" void *memcpy(void *destination, const void *source, size_t size);
extern "C" void *memmove(void *destination, const void *source, size_t size);
extern "C" void *memset(void *destination, int value, size_t size);

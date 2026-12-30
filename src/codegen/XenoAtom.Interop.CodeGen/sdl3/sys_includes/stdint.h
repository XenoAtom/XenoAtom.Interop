// The part of this system header that the headers of SDL need, for any target. The generator has no headers of a system.
#pragma once

#include <stddef.h>

typedef __INT8_TYPE__ int8_t;
typedef __UINT8_TYPE__ uint8_t;
typedef __INT16_TYPE__ int16_t;
typedef __UINT16_TYPE__ uint16_t;
typedef __INT32_TYPE__ int32_t;
typedef __UINT32_TYPE__ uint32_t;
// Not a long, that has the size of a pointer for the generator
typedef long long int64_t;
typedef unsigned long long uint64_t;
typedef __INTPTR_TYPE__ intptr_t;
typedef __UINTPTR_TYPE__ uintptr_t;

#define SIZE_MAX __SIZE_MAX__
#define INT64_C(x) __INT64_C(x)
#define UINT64_C(x) __UINT64_C(x)

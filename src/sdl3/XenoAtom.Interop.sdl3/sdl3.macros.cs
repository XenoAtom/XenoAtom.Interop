// Copyright (c) Alexandre Mutel. All rights reserved.
// Licensed under the BSD-Clause 2 license.
// See license.txt file in the project root for full license information.

namespace XenoAtom.Interop;

// The macros with parameters and the inline functions of the headers, that the native library doesn't have.
// Not here: the ones that .NET has (bytes in another order, memory barriers, assertions).
static unsafe partial class sdl3
{
    // SDL_audio.h

    /// <summary>Gets the size of a sample in bits.</summary>
    public static int SDL_AUDIO_BITSIZE(SDL_AudioFormat x) => (int)((uint)x & SDL_AUDIO_MASK_BITSIZE);

    /// <summary>Gets the size of a sample in bytes.</summary>
    public static int SDL_AUDIO_BYTESIZE(SDL_AudioFormat x) => SDL_AUDIO_BITSIZE(x) / 8;

    /// <summary>Says if a sample is a floating point number.</summary>
    public static bool SDL_AUDIO_ISFLOAT(SDL_AudioFormat x) => ((uint)x & SDL_AUDIO_MASK_FLOAT) != 0;

    /// <summary>Says if a sample has the bytes in big endian order.</summary>
    public static bool SDL_AUDIO_ISBIGENDIAN(SDL_AudioFormat x) => ((uint)x & SDL_AUDIO_MASK_BIG_ENDIAN) != 0;

    /// <summary>Says if a sample has the bytes in little endian order.</summary>
    public static bool SDL_AUDIO_ISLITTLEENDIAN(SDL_AudioFormat x) => !SDL_AUDIO_ISBIGENDIAN(x);

    /// <summary>Says if a sample has a sign.</summary>
    public static bool SDL_AUDIO_ISSIGNED(SDL_AudioFormat x) => ((uint)x & SDL_AUDIO_MASK_SIGNED) != 0;

    /// <summary>Says if a sample is an integer.</summary>
    public static bool SDL_AUDIO_ISINT(SDL_AudioFormat x) => !SDL_AUDIO_ISFLOAT(x);

    /// <summary>Says if a sample has no sign.</summary>
    public static bool SDL_AUDIO_ISUNSIGNED(SDL_AudioFormat x) => !SDL_AUDIO_ISSIGNED(x);

    /// <summary>Gets the size of a frame in bytes: one sample for each channel.</summary>
    public static int SDL_AUDIO_FRAMESIZE(in SDL_AudioSpec x) => SDL_AUDIO_BYTESIZE(x.format) * x.channels;

    // SDL_bits.h

    /// <summary>Gets the index of the most significant bit, or -1 for 0.</summary>
    public static int SDL_MostSignificantBitIndex32(uint x) => 31 - System.Numerics.BitOperations.LeadingZeroCount(x);

    /// <summary>Says if exactly one bit is set.</summary>
    public static bool SDL_HasExactlyOneBitSet32(uint x) => System.Numerics.BitOperations.IsPow2(x);

    // SDL_keycode.h

    /// <summary>Gets the key code of a key that has no character.</summary>
    public static SDL_Keycode SDL_SCANCODE_TO_KEYCODE(SDL_Scancode X) => (SDL_Keycode)X | SDL_Keycode.SDLK_SCANCODE_MASK;

    // SDL_mouse.h

    /// <summary>Gets the flag of a button, from its number: <c>SDL_BUTTON_LEFT</c> and the others.</summary>
    public static SDL_MouseButtonFlags SDL_BUTTON_MASK(int X) => (SDL_MouseButtonFlags)(1u << (X - 1));

    // SDL_pixels.h

    /// <summary>Creates a pixel format from four characters.</summary>
    public static SDL_PixelFormat SDL_DEFINE_PIXELFOURCC(byte A, byte B, byte C, byte D) => (SDL_PixelFormat)SDL_FOURCC(A, B, C, D);

    /// <summary>Creates a pixel format from its parts.</summary>
    public static SDL_PixelFormat SDL_DEFINE_PIXELFORMAT(SDL_PixelType type, uint order, SDL_PackedLayout layout, uint bits, uint bytes)
        => (SDL_PixelFormat)((1u << 28) | ((uint)type << 24) | (order << 20) | ((uint)layout << 16) | (bits << 8) | bytes);

    /// <summary>Gets the flags of a pixel format.</summary>
    public static uint SDL_PIXELFLAG(SDL_PixelFormat format) => ((uint)format >> 28) & 0x0F;

    /// <summary>Gets the type of a pixel format.</summary>
    public static SDL_PixelType SDL_PIXELTYPE(SDL_PixelFormat format) => (SDL_PixelType)(((uint)format >> 24) & 0x0F);

    /// <summary>Gets the order of a pixel format: a <see cref="SDL_BitmapOrder"/>, a <see cref="SDL_PackedOrder"/> or a <see cref="SDL_ArrayOrder"/>, as its type says.</summary>
    public static uint SDL_PIXELORDER(SDL_PixelFormat format) => ((uint)format >> 20) & 0x0F;

    /// <summary>Gets the layout of a pixel format.</summary>
    public static SDL_PackedLayout SDL_PIXELLAYOUT(SDL_PixelFormat format) => (SDL_PackedLayout)(((uint)format >> 16) & 0x0F);

    /// <summary>Gets the number of bits of a pixel, or 0 for a format from four characters.</summary>
    public static int SDL_BITSPERPIXEL(SDL_PixelFormat format) => SDL_ISPIXELFORMAT_FOURCC(format) ? 0 : (int)(((uint)format >> 8) & 0xFF);

    /// <summary>Gets the number of bytes of a pixel.</summary>
    public static int SDL_BYTESPERPIXEL(SDL_PixelFormat format)
        => !SDL_ISPIXELFORMAT_FOURCC(format) ? (int)((uint)format & 0xFF)
            : format is SDL_PixelFormat.SDL_PIXELFORMAT_YUY2 or SDL_PixelFormat.SDL_PIXELFORMAT_UYVY or SDL_PixelFormat.SDL_PIXELFORMAT_YVYU or SDL_PixelFormat.SDL_PIXELFORMAT_P010 ? 2 : 1;

    /// <summary>Says if a pixel is an index in a palette.</summary>
    public static bool SDL_ISPIXELFORMAT_INDEXED(SDL_PixelFormat format)
        => !SDL_ISPIXELFORMAT_FOURCC(format) && SDL_PIXELTYPE(format) is SDL_PixelType.SDL_PIXELTYPE_INDEX1 or SDL_PixelType.SDL_PIXELTYPE_INDEX2 or SDL_PixelType.SDL_PIXELTYPE_INDEX4 or SDL_PixelType.SDL_PIXELTYPE_INDEX8;

    /// <summary>Says if a pixel has its components in the bits of one integer.</summary>
    public static bool SDL_ISPIXELFORMAT_PACKED(SDL_PixelFormat format)
        => !SDL_ISPIXELFORMAT_FOURCC(format) && SDL_PIXELTYPE(format) is SDL_PixelType.SDL_PIXELTYPE_PACKED8 or SDL_PixelType.SDL_PIXELTYPE_PACKED16 or SDL_PixelType.SDL_PIXELTYPE_PACKED32;

    /// <summary>Says if a pixel is an array of components.</summary>
    public static bool SDL_ISPIXELFORMAT_ARRAY(SDL_PixelFormat format)
        => !SDL_ISPIXELFORMAT_FOURCC(format) && SDL_PIXELTYPE(format) is SDL_PixelType.SDL_PIXELTYPE_ARRAYU8 or SDL_PixelType.SDL_PIXELTYPE_ARRAYU16 or SDL_PixelType.SDL_PIXELTYPE_ARRAYU32 or SDL_PixelType.SDL_PIXELTYPE_ARRAYF16 or SDL_PixelType.SDL_PIXELTYPE_ARRAYF32;

    /// <summary>Says if a pixel has 10 bits for each color.</summary>
    public static bool SDL_ISPIXELFORMAT_10BIT(SDL_PixelFormat format)
        => !SDL_ISPIXELFORMAT_FOURCC(format) && SDL_PIXELTYPE(format) == SDL_PixelType.SDL_PIXELTYPE_PACKED32 && SDL_PIXELLAYOUT(format) == SDL_PackedLayout.SDL_PACKEDLAYOUT_2101010;

    /// <summary>Says if the components are floating point numbers.</summary>
    public static bool SDL_ISPIXELFORMAT_FLOAT(SDL_PixelFormat format)
        => !SDL_ISPIXELFORMAT_FOURCC(format) && SDL_PIXELTYPE(format) is SDL_PixelType.SDL_PIXELTYPE_ARRAYF16 or SDL_PixelType.SDL_PIXELTYPE_ARRAYF32;

    /// <summary>Says if a pixel has an alpha component.</summary>
    public static bool SDL_ISPIXELFORMAT_ALPHA(SDL_PixelFormat format)
        => (SDL_ISPIXELFORMAT_PACKED(format) && (SDL_PackedOrder)SDL_PIXELORDER(format) is SDL_PackedOrder.SDL_PACKEDORDER_ARGB or SDL_PackedOrder.SDL_PACKEDORDER_RGBA or SDL_PackedOrder.SDL_PACKEDORDER_ABGR or SDL_PackedOrder.SDL_PACKEDORDER_BGRA)
           || (SDL_ISPIXELFORMAT_ARRAY(format) && (SDL_ArrayOrder)SDL_PIXELORDER(format) is SDL_ArrayOrder.SDL_ARRAYORDER_ARGB or SDL_ArrayOrder.SDL_ARRAYORDER_RGBA or SDL_ArrayOrder.SDL_ARRAYORDER_ABGR or SDL_ArrayOrder.SDL_ARRAYORDER_BGRA);

    /// <summary>Says if a pixel format is made of four characters.</summary>
    public static bool SDL_ISPIXELFORMAT_FOURCC(SDL_PixelFormat format) => format != 0 && SDL_PIXELFLAG(format) != 1;

    /// <summary>Creates a color space from its parts.</summary>
    public static SDL_Colorspace SDL_DEFINE_COLORSPACE(SDL_ColorType type, SDL_ColorRange range, SDL_ColorPrimaries primaries, SDL_TransferCharacteristics transfer, SDL_MatrixCoefficients matrix, SDL_ChromaLocation chroma)
        => (SDL_Colorspace)(((uint)type << 28) | ((uint)range << 24) | ((uint)chroma << 20) | ((uint)primaries << 10) | ((uint)transfer << 5) | (uint)matrix);

    /// <summary>Gets the type of a color space.</summary>
    public static SDL_ColorType SDL_COLORSPACETYPE(SDL_Colorspace cspace) => (SDL_ColorType)(((uint)cspace >> 28) & 0x0F);

    /// <summary>Gets the range of a color space.</summary>
    public static SDL_ColorRange SDL_COLORSPACERANGE(SDL_Colorspace cspace) => (SDL_ColorRange)(((uint)cspace >> 24) & 0x0F);

    /// <summary>Gets the chroma location of a color space.</summary>
    public static SDL_ChromaLocation SDL_COLORSPACECHROMA(SDL_Colorspace cspace) => (SDL_ChromaLocation)(((uint)cspace >> 20) & 0x0F);

    /// <summary>Gets the primaries of a color space.</summary>
    public static SDL_ColorPrimaries SDL_COLORSPACEPRIMARIES(SDL_Colorspace cspace) => (SDL_ColorPrimaries)(((uint)cspace >> 10) & 0x1F);

    /// <summary>Gets the transfer characteristics of a color space.</summary>
    public static SDL_TransferCharacteristics SDL_COLORSPACETRANSFER(SDL_Colorspace cspace) => (SDL_TransferCharacteristics)(((uint)cspace >> 5) & 0x1F);

    /// <summary>Gets the matrix coefficients of a color space.</summary>
    public static SDL_MatrixCoefficients SDL_COLORSPACEMATRIX(SDL_Colorspace cspace) => (SDL_MatrixCoefficients)((uint)cspace & 0x1F);

    /// <summary>Says if a color space uses BT601, or BT470BG, matrix coefficients.</summary>
    public static bool SDL_ISCOLORSPACE_MATRIX_BT601(SDL_Colorspace cspace)
        => SDL_COLORSPACEMATRIX(cspace) is SDL_MatrixCoefficients.SDL_MATRIX_COEFFICIENTS_BT601 or SDL_MatrixCoefficients.SDL_MATRIX_COEFFICIENTS_BT470BG;

    /// <summary>Says if a color space uses BT709 matrix coefficients.</summary>
    public static bool SDL_ISCOLORSPACE_MATRIX_BT709(SDL_Colorspace cspace) => SDL_COLORSPACEMATRIX(cspace) == SDL_MatrixCoefficients.SDL_MATRIX_COEFFICIENTS_BT709;

    /// <summary>Says if a color space uses BT2020_NCL matrix coefficients.</summary>
    public static bool SDL_ISCOLORSPACE_MATRIX_BT2020_NCL(SDL_Colorspace cspace) => SDL_COLORSPACEMATRIX(cspace) == SDL_MatrixCoefficients.SDL_MATRIX_COEFFICIENTS_BT2020_NCL;

    /// <summary>Says if a color space has a limited range.</summary>
    public static bool SDL_ISCOLORSPACE_LIMITED_RANGE(SDL_Colorspace cspace) => SDL_COLORSPACERANGE(cspace) != SDL_ColorRange.SDL_COLOR_RANGE_FULL;

    /// <summary>Says if a color space has a full range.</summary>
    public static bool SDL_ISCOLORSPACE_FULL_RANGE(SDL_Colorspace cspace) => SDL_COLORSPACERANGE(cspace) == SDL_ColorRange.SDL_COLOR_RANGE_FULL;

    // SDL_rect.h

    /// <summary>Converts a rectangle to floating point numbers.</summary>
    public static void SDL_RectToFRect(SDL_Rect* rect, SDL_FRect* frect)
    {
        frect->x = rect->x;
        frect->y = rect->y;
        frect->w = rect->w;
        frect->h = rect->h;
    }

    /// <summary>Says if a point is inside a rectangle. The right and bottom edges are outside.</summary>
    public static bool SDL_PointInRect(SDL_Point* p, SDL_Rect* r)
        => p != null && r != null && p->x >= r->x && p->x < r->x + r->w && p->y >= r->y && p->y < r->y + r->h;

    /// <summary>Says if a rectangle has no area.</summary>
    public static bool SDL_RectEmpty(SDL_Rect* r) => r == null || r->w <= 0 || r->h <= 0;

    /// <summary>Says if two rectangles are equal.</summary>
    public static bool SDL_RectsEqual(SDL_Rect* a, SDL_Rect* b)
        => a != null && b != null && a->x == b->x && a->y == b->y && a->w == b->w && a->h == b->h;

    /// <summary>Says if a point is inside a rectangle. The right and bottom edges are inside.</summary>
    public static bool SDL_PointInRectFloat(SDL_FPoint* p, SDL_FRect* r)
        => p != null && r != null && p->x >= r->x && p->x <= r->x + r->w && p->y >= r->y && p->y <= r->y + r->h;

    /// <summary>Says if a rectangle can contain no point.</summary>
    public static bool SDL_RectEmptyFloat(SDL_FRect* r) => r == null || r->w < 0.0f || r->h < 0.0f;

    /// <summary>Says if two rectangles are equal, with a tolerance.</summary>
    public static bool SDL_RectsEqualEpsilon(SDL_FRect* a, SDL_FRect* b, float epsilon)
        => a != null && b != null
           && (a == b || (System.MathF.Abs(a->x - b->x) <= epsilon && System.MathF.Abs(a->y - b->y) <= epsilon && System.MathF.Abs(a->w - b->w) <= epsilon && System.MathF.Abs(a->h - b->h) <= epsilon));

    /// <summary>Says if two rectangles are equal, with the tolerance of the smallest difference around 1.</summary>
    public static bool SDL_RectsEqualFloat(SDL_FRect* a, SDL_FRect* b)
    {
        const float SDL_FLT_EPSILON = 1.1920928955078125e-07f;
        return SDL_RectsEqualEpsilon(a, b, SDL_FLT_EPSILON);
    }

    // SDL_stdinc.h

    /// <summary>Creates a number from four characters.</summary>
    public static uint SDL_FOURCC(byte A, byte B, byte C, byte D) => A | ((uint)B << 8) | ((uint)C << 16) | ((uint)D << 24);

    // SDL_surface.h

    /// <summary>Says if a surface must be locked before its pixels are read or written.</summary>
    public static bool SDL_MUSTLOCK(SDL_Surface* S) => (S->flags & SDL_SurfaceFlags.SDL_SURFACE_LOCK_NEEDED) == SDL_SurfaceFlags.SDL_SURFACE_LOCK_NEEDED;

    // SDL_timer.h

    /// <summary>Converts seconds to nanoseconds.</summary>
    public static ulong SDL_SECONDS_TO_NS(ulong S) => S * SDL_NS_PER_SECOND;

    /// <summary>Converts nanoseconds to seconds.</summary>
    public static ulong SDL_NS_TO_SECONDS(ulong NS) => NS / SDL_NS_PER_SECOND;

    /// <summary>Converts milliseconds to nanoseconds.</summary>
    public static ulong SDL_MS_TO_NS(ulong MS) => MS * SDL_NS_PER_MS;

    /// <summary>Converts nanoseconds to milliseconds.</summary>
    public static ulong SDL_NS_TO_MS(ulong NS) => NS / SDL_NS_PER_MS;

    /// <summary>Converts microseconds to nanoseconds.</summary>
    public static ulong SDL_US_TO_NS(ulong US) => US * SDL_NS_PER_US;

    /// <summary>Converts nanoseconds to microseconds.</summary>
    public static ulong SDL_NS_TO_US(ulong NS) => NS / SDL_NS_PER_US;

    // SDL_version.h

    /// <summary>Creates the number of a version: 3.4.22 is 3004022.</summary>
    public static int SDL_VERSIONNUM(int major, int minor, int patch) => major * 1000000 + minor * 1000 + patch;

    /// <summary>Gets the major version from the number of a version.</summary>
    public static int SDL_VERSIONNUM_MAJOR(int version) => version / 1000000;

    /// <summary>Gets the minor version from the number of a version.</summary>
    public static int SDL_VERSIONNUM_MINOR(int version) => version / 1000 % 1000;

    /// <summary>Gets the micro version from the number of a version.</summary>
    public static int SDL_VERSIONNUM_MICRO(int version) => version % 1000;

    /// <summary>Says if the headers of this binding have at least a version. <see cref="SDL_GetVersion"/> gives the version of the loaded library.</summary>
    public static bool SDL_VERSION_ATLEAST(int X, int Y, int Z) => SDL_VERSION >= SDL_VERSIONNUM(X, Y, Z);

    // SDL_video.h

    /// <summary>Gets the position of a window that can be anywhere on a display.</summary>
    public static int SDL_WINDOWPOS_UNDEFINED_DISPLAY(SDL_DisplayID X) => SDL_WINDOWPOS_UNDEFINED_MASK | (int)X.Value;

    /// <summary>Says if the position of a window can be anywhere.</summary>
    public static bool SDL_WINDOWPOS_ISUNDEFINED(int X) => (X & 0xFFFF0000) == SDL_WINDOWPOS_UNDEFINED_MASK;

    /// <summary>Gets the position of a window in the center of a display.</summary>
    public static int SDL_WINDOWPOS_CENTERED_DISPLAY(SDL_DisplayID X) => SDL_WINDOWPOS_CENTERED_MASK | (int)X.Value;

    /// <summary>Says if the position of a window is the center of a display.</summary>
    public static bool SDL_WINDOWPOS_ISCENTERED(int X) => (X & 0xFFFF0000) == SDL_WINDOWPOS_CENTERED_MASK;
}

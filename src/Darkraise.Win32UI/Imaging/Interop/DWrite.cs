using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Graphics.Direct2D;

namespace Darkraise.Win32UI.Imaging;

// Minimal source-generated DirectWrite surface (NFR-12: NativeAOT, zero runtime codegen). Every interface
// inherits IUnknown (QueryInterface/AddRef/Release occupy vtable slots 0-2, supplied by the generator);
// the members below are declared in EXACT dwrite.h vtable order starting at slot 3, including methods the
// font catalog never calls, because a skipped slot would corrupt the offset of every method after it.
// Methods that return HRESULT and those that return a value by-copy (UINT32/enum) are both [PreserveSig]
// so the caller checks each HRESULT explicitly and no by-copy return is mistaken for an error code.
internal static class DWrite
{
    // DWRITE_FONT_STRETCH_NORMAL — no stretch axis in the model yet, so every resolve queries the normal stretch.
    internal const int FontStretchNormal = 5;

    // DWRITE_TEXT_ALIGNMENT — LEADING/TRAILING/CENTER/JUSTIFIED (justify per doc 07 §Layout build).
    internal const int TextAlignLeading = 0;
    internal const int TextAlignTrailing = 1;
    internal const int TextAlignCenter = 2;
    internal const int TextAlignJustified = 3;

    // DWRITE_WORD_WRAPPING — WRAP for paragraph text, NO_WRAP for point text (unbounded box).
    internal const int WordWrappingWrap = 0;
    internal const int WordWrappingNoWrap = 1;

    // DWRITE_LINE_SPACING_METHOD — DEFAULT lets the font choose; UNIFORM applies an explicit line height.
    internal const int LineSpacingDefault = 0;
    internal const int LineSpacingUniform = 1;

    // DWRITE_RENDERING_MODE_NATURAL_SYMMETRIC / DWRITE_MEASURING_MODE_NATURAL (doc 07 §Glyph rasterization).
    internal const int RenderingModeNaturalSymmetric = 5;
    internal const int MeasuringModeNatural = 0;

    // DWRITE_TEXTURE_CLEARTYPE_3x1 — three subpixel coverage bytes per pixel, averaged to one scalar.
    internal const int TextureClearType3x1 = 1;
}

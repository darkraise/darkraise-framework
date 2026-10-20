namespace Darkraise.Win32UI.Graphics.Direct2D;

// DirectWrite values the imaging text backend passes as plain ints. Text alignment, word wrapping, font stretch
// and the factory type have enums in DWriteInterfaces.cs and are not repeated here.
internal static class DWriteConstants
{
    // DWRITE_LINE_SPACING_METHOD — DEFAULT lets the font choose; UNIFORM applies an explicit line height.
    internal const int LineSpacingDefault = 0;
    internal const int LineSpacingUniform = 1;

    // DWRITE_RENDERING_MODE_NATURAL_SYMMETRIC / DWRITE_MEASURING_MODE_NATURAL (doc 07 §Glyph rasterization).
    internal const int RenderingModeNaturalSymmetric = 5;
    internal const int MeasuringModeNatural = 0;

    // DWRITE_TEXTURE_CLEARTYPE_3x1 — three subpixel coverage bytes per pixel, averaged to one scalar.
    internal const int TextureClearType3x1 = 1;
}

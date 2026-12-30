namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_GLYPH_OFFSET
{
    public float AdvanceOffset,
        AscenderOffset;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DWRITE_GLYPH_RUN
{
    public IntPtr FontFace;
    public float FontEmSize;
    public uint GlyphCount;
    public ushort* GlyphIndices;
    public float* GlyphAdvances;
    public DWRITE_GLYPH_OFFSET* GlyphOffsets;
    public int IsSideways;
    public uint BidiLevel;
}

[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DWRITE_GLYPH_RUN_DESCRIPTION
{
    public char* LocaleName;
    public char* Text;
    public uint TextLength;
    public ushort* ClusterMap;
    public uint TextPosition;
}

// dwrite_2.h: one layer of a color glyph run, in a color of the font's palette or, for index 0xFFFF, the text's own.
[StructLayout(LayoutKind.Sequential)]
internal unsafe struct DWRITE_COLOR_GLYPH_RUN
{
    public DWRITE_GLYPH_RUN GlyphRun;
    public DWRITE_GLYPH_RUN_DESCRIPTION* GlyphRunDescription;
    public float BaselineOriginX,
        BaselineOriginY;
    public float Red,
        Green,
        Blue,
        Alpha;
    public ushort PaletteIndex;
}

[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_LINE_METRICS
{
    public uint Length,
        TrailingWhitespaceLength,
        NewlineLength;
    public float Height,
        Baseline;
    public int IsTrimmed;
}

// DWRITE_MATRIX: m11, m12, m21, m22, dx, dy, the same six-float layout as D2D1_MATRIX_3X2_F.
[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_MATRIX
{
    public float M11;
    public float M12;
    public float M21;
    public float M22;
    public float Dx;
    public float Dy;
}

[GeneratedComInterface]
[Guid("eaf3a2da-ecf4-4d24-b644-b34f6842024b")]
internal partial interface IDWritePixelSnapping
{
    [PreserveSig]
    int IsPixelSnappingDisabled(IntPtr context, out int disabled);

    [PreserveSig]
    int GetCurrentTransform(IntPtr context, out DWRITE_MATRIX transform);

    [PreserveSig]
    int GetPixelsPerDip(IntPtr context, out float pixelsPerDip);
}

[GeneratedComInterface]
[Guid("ef8a8135-5cc6-45fe-8825-c5a0724eb819")]
internal partial interface IDWriteTextRenderer : IDWritePixelSnapping
{
    [PreserveSig]
    int DrawGlyphRun(IntPtr context, float x, float y, int measuringMode, IntPtr run, IntPtr description, IntPtr effect);

    [PreserveSig]
    int DrawUnderline(IntPtr context, float x, float y, IntPtr underline, IntPtr effect);

    [PreserveSig]
    int DrawStrikethrough(IntPtr context, float x, float y, IntPtr strikethrough, IntPtr effect);

    [PreserveSig]
    int DrawInlineObject(IntPtr context, float x, float y, IntPtr inlineObject, int sideways, int rightToLeft, IntPtr effect);
}

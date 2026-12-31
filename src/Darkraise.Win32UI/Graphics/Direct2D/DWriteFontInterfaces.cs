namespace Darkraise.Win32UI.Graphics.Direct2D;

using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using Darkraise.Win32UI.Core;

// Font-family enumeration and glyph-run analysis for the imaging text backend. Every interface inherits IUnknown
// (slots 0-2); the members below are declared in exact dwrite.h vtable order from slot 3, because a skipped or
// reordered slot corrupts the offset of every method after it.

[GeneratedComInterface]
[Guid("da20d8ef-812a-4c43-9802-62ec4abd7add")]
internal partial interface IDWriteFontFamily
{
    // Slots 3-5 belong to the IDWriteFontList base; declared to keep the derived slots correctly offset.
    // IDWriteFont is exposed only as a raw IUnknown pointer (out nint): the catalog confirms a matching font
    // exists and releases it, never reading its properties, so no IDWriteFont interface is needed here.
    [PreserveSig]
    int GetFontCollection(
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IDWriteFontCollection>))] out IDWriteFontCollection fontCollection
    );

    [PreserveSig]
    uint GetFontCount();

    [PreserveSig]
    int GetFont(uint index, out nint font);

    [PreserveSig]
    int GetFamilyNames(
        [MarshalUsing(typeof(UniqueComInterfaceMarshaller<IDWriteLocalizedStrings>))] out IDWriteLocalizedStrings names
    );

    [PreserveSig]
    int GetFirstMatchingFont(int weight, int stretch, int style, out nint matchingFont);
}

[GeneratedComInterface(StringMarshalling = StringMarshalling.Utf16)]
[Guid("08256209-099a-4b34-b86d-c22b110e7771")]
internal partial interface IDWriteLocalizedStrings
{
    [PreserveSig]
    uint GetCount();

    [PreserveSig]
    int FindLocaleName(string localeName, out uint index, out int exists);

    [PreserveSig]
    int GetLocaleNameLength(uint index, out uint length);

    [PreserveSig]
    unsafe int GetLocaleName(uint index, char* localeName, uint size);

    [PreserveSig]
    int GetStringLength(uint index, out uint length);

    [PreserveSig]
    unsafe int GetString(uint index, char* stringBuffer, uint size);
}

// IDWriteGlyphRunAnalysis — GetAlphaTextureBounds (slot 3) then CreateAlphaTexture (slot 4) are all we call.
[GeneratedComInterface]
[Guid("7d97dbf7-e085-42d4-81e3-6a883bded118")]
internal partial interface IDWriteGlyphRunAnalysis
{
    [PreserveSig]
    int GetAlphaTextureBounds(int textureType, out RECT textureBounds); // slot 3

    [PreserveSig]
    unsafe int CreateAlphaTexture(int textureType, in RECT textureBounds, byte* alphaValues, uint bufferSize); // slot 4
}

// IDWriteFont — a family's face; the web measurer reads its design metrics. Slots 3-13 in dwrite.h order; only
// GetMetrics is called, the others keep its slot.
[GeneratedComInterface]
[Guid("acd16696-8c14-4f5d-877e-fe3fc1d32737")]
internal partial interface IDWriteFont
{
    [PreserveSig]
    int GetFontFamily(out nint fontFamily); // slot 3

    [PreserveSig]
    int GetWeight(); // slot 4

    [PreserveSig]
    int GetStretch(); // slot 5

    [PreserveSig]
    int GetStyle(); // slot 6

    [PreserveSig]
    int IsSymbolFont(); // slot 7

    [PreserveSig]
    int GetFaceNames(out nint names); // slot 8

    [PreserveSig]
    int GetInformationalStrings(int informationalStringId, out nint informationalStrings, out int exists); // slot 9

    [PreserveSig]
    int GetSimulations(); // slot 10

    [PreserveSig]
    void GetMetrics(out DWRITE_FONT_METRICS fontMetrics); // slot 11
}

// DWRITE_FONT_METRICS in design units; positions are relative to the baseline, positive up.
[StructLayout(LayoutKind.Sequential)]
internal struct DWRITE_FONT_METRICS
{
    public ushort DesignUnitsPerEm;
    public ushort Ascent;
    public ushort Descent;
    public short LineGap;
    public ushort CapHeight;
    public ushort XHeight;
    public short UnderlinePosition;
    public ushort UnderlineThickness;
    public short StrikethroughPosition;
    public ushort StrikethroughThickness;
}

namespace Darkraise.Win32UI.Graphics;

// The fontStyle the drawing contexts take: bit 0 is bold, bit 1 italic, bits 8 to 11 the stretch, and bits 16 and up the
// DirectWrite weight (100-999), which bold gives way to.
internal static class FontStyleBits
{
    // The text is a web page's, whose symbols have fonts of their own (SymbolFallback).
    internal const int PageText = 1 << 12;
}

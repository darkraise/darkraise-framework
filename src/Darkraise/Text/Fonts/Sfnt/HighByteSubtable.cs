// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cmap/format2.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Sfnt;

// Format 2: the mixed one- and two-byte codes of the East Asian encodings. A first byte picks a subheader; subheader 0
// means that the byte is a whole code by itself.
internal sealed class HighByteSubtable : CmapSubtable
{
    private const int Keys = 6;
    private const int SubHeaders = Keys + 512;
    private const int SubHeaderBytes = 8;

    private HighByteSubtable(ReadOnlyMemory<byte> data)
        : base(2, data) { }

    public override int RangeCount => 1;

    public static HighByteSubtable? Parse(ReadOnlyMemory<byte> data) =>
        data.Length < SubHeaders + SubHeaderBytes ? null : new HighByteSubtable(data);

    public override CodeRange GetRange(int index) => new(0, 0xFFFF);

    // ttf-parser sends a two-byte code whose first byte is a whole code through subheader 0 as well; fontTools and the
    // specification map no such code.
    public override int GetGlyph(int code)
    {
        if (code > 0xFFFF)
        {
            return 0;
        }

        ReadOnlySpan<byte> data = Data;
        bool isByte = code <= 0xFF;
        int low = code & 0xFF;
        int subHeader = UInt16(data, Keys + (2 * (isByte ? low : code >> 8))) / SubHeaderBytes;
        int start = SubHeaders + (SubHeaderBytes * subHeader);
        if (subHeader == 0 != isByte || start + SubHeaderBytes > data.Length)
        {
            return 0;
        }

        int index = low - UInt16(data, start);
        if (index < 0 || index >= UInt16(data, start + 2))
        {
            return 0;
        }

        int rangeOffset = start + 6;
        int glyph = GlyphAt(data, rangeOffset + UInt16(data, rangeOffset) + (2L * index));
        return glyph == 0 ? 0 : (glyph + UInt16(data, start + 4)) & 0xFFFF;
    }
}

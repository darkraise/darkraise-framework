// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cmap/format4.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Sfnt;

// Format 4: segments of 16-bit codes, sorted by their last code, whose glyphs follow a delta or an array.
internal sealed class SegmentSubtable : CmapSubtable
{
    private const int Ends = 14;

    private readonly int _count;

    private SegmentSubtable(ReadOnlyMemory<byte> data, int count)
        : base(4, data) => _count = count;

    public override int RangeCount => _count;

    private int Starts => Ends + (2 * _count) + 2;

    private int Deltas => Starts + (2 * _count);

    private int RangeOffsets => Deltas + (2 * _count);

    public static SegmentSubtable? Parse(ReadOnlyMemory<byte> data)
    {
        int count = data.Length < 8 ? 0 : UInt16(data.Span, 6) / 2;
        return count == 0 || data.Length < 16 + (8 * count) ? null : new SegmentSubtable(data, count);
    }

    public override CodeRange GetRange(int index) => new(UInt16(Data, Starts + (2 * index)), UInt16(Data, Ends + (2 * index)));

    // ttf-parser computes the glyph in a signed 16-bit number and the array position in an unsigned one, which lose the
    // glyphs past 32,767 and the arrays past 64 KiB.
    public override int GetGlyph(int code)
    {
        ReadOnlySpan<byte> data = Data;
        int index = code > 0xFFFF ? _count : FirstAtLeast(data[Ends..], 2, _count, 2, code);
        if (index == _count)
        {
            return 0;
        }

        int offset = code - UInt16(data, Starts + (2 * index));
        if (offset < 0)
        {
            return 0;
        }

        int delta = UInt16(data, Deltas + (2 * index));
        int position = RangeOffsets + (2 * index);
        int rangeOffset = UInt16(data, position);
        if (rangeOffset == 0)
        {
            return (code + delta) & 0xFFFF;
        }

        // Some fonts end with a segment whose offset is 0xFFFF, which leads nowhere.
        int glyph = rangeOffset == 0xFFFF ? 0 : GlyphAt(data, position + rangeOffset + (2L * offset));
        return glyph == 0 ? 0 : (glyph + delta) & 0xFFFF;
    }
}

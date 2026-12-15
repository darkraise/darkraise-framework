// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cmap/format12.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Sfnt;

// Formats 8, 12 and 13: groups of 32-bit codes sorted by code, whose glyphs count up from the group's first one or, in
// format 13, are all the same one. Format 8 adds a bitmap of the 16-bit values that begin a 32-bit code; its groups hold
// whole codes, so a lookup by code does not need it. ttf-parser reads no format 8.
internal sealed class GroupSubtable : CmapSubtable
{
    private const int GroupBytes = 12;
    private const int SurrogateBitmapBytes = 8_192;

    private readonly int _groups;
    private readonly int _count;

    private GroupSubtable(int format, ReadOnlyMemory<byte> data, int groups, int count)
        : base(format, data)
    {
        _groups = groups;
        _count = count;
    }

    public override int RangeCount => _count;

    public static GroupSubtable? Parse(int format, ReadOnlyMemory<byte> data)
    {
        int groups = 16 + (format == 8 ? SurrogateBitmapBytes : 0);
        if (data.Length < groups)
        {
            return null;
        }

        uint count = UInt32(data.Span, groups - 4);
        return count > (data.Length - groups) / GroupBytes ? null : new GroupSubtable(format, data, groups, (int)count);
    }

    public override CodeRange GetRange(int index)
    {
        ReadOnlySpan<byte> group = Data[(_groups + (GroupBytes * index))..];
        return new CodeRange(UInt32(group, 0), UInt32(group, 4));
    }

    public override int GetGlyph(int code)
    {
        int index = _count == 0 ? 0 : FirstAtLeast(Data[(_groups + 4)..], GroupBytes, _count, 4, code);
        if (index == _count)
        {
            return 0;
        }

        ReadOnlySpan<byte> group = Data[(_groups + (GroupBytes * index))..];
        long offset = (long)code - UInt32(group, 0);
        long glyph = UInt32(group, 8) + (Format == 13 ? 0 : offset);
        return offset < 0 || glyph > 0xFFFF ? 0 : (int)glyph;
    }
}

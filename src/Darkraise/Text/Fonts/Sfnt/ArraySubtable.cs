// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cmap/format6.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Sfnt;

// Formats 0 (a byte per byte code), 6 and 10: one run of codes with a glyph each.
internal sealed class ArraySubtable : CmapSubtable
{
    private readonly uint _first;
    private readonly int _count;
    private readonly int _glyphs;

    private ArraySubtable(int format, ReadOnlyMemory<byte> data, uint first, int count, int glyphs)
        : base(format, data)
    {
        _first = first;
        _count = count;
        _glyphs = glyphs;
    }

    public override int RangeCount => 1;

    public static ArraySubtable? Parse(int format, ReadOnlyMemory<byte> data)
    {
        ReadOnlySpan<byte> bytes = data.Span;
        switch (format)
        {
            case 0:
                return bytes.Length < 262 ? null : new ArraySubtable(format, data, 0, 256, 6);
            case 6:
                if (bytes.Length < 10 || UInt16(bytes, 8) > (bytes.Length - 10) / 2)
                {
                    return null;
                }

                int first = UInt16(bytes, 6);
                return new ArraySubtable(format, data, (uint)first, Math.Min(UInt16(bytes, 8), 0x10000 - first), 10);
            default:
                return bytes.Length < 20 || UInt32(bytes, 16) > (bytes.Length - 20) / 2
                    ? null
                    : new ArraySubtable(format, data, UInt32(bytes, 12), (int)UInt32(bytes, 16), 20);
        }
    }

    public override CodeRange GetRange(int index) => new(_first, (long)_first + _count - 1);

    public override int GetGlyph(int code)
    {
        long index = (long)code - _first;
        return index < 0 || index >= _count ? 0
            : Format == 0 ? Data[_glyphs + (int)index]
            : UInt16(Data, _glyphs + (2 * (int)index));
    }
}

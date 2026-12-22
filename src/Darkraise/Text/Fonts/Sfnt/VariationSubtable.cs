// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/cmap/format14.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Text.Fonts.Sfnt;

// Format 14: per variation selector, the characters that keep their usual glyph and those that take another one.
internal sealed class VariationSubtable : CmapSubtable
{
    private const int HeaderBytes = 10;
    private const int RecordBytes = 11;
    private const int RangeBytes = 4;
    private const int MappingBytes = 5;

    private readonly int _count;

    private VariationSubtable(ReadOnlyMemory<byte> data, int count)
        : base(14, data) => _count = count;

    public override int RangeCount => 0;

    public static VariationSubtable? Parse(ReadOnlyMemory<byte> data)
    {
        uint count = data.Length < HeaderBytes ? uint.MaxValue : UInt32(data.Span, 6);
        return count > (data.Length - HeaderBytes) / RecordBytes ? null : new VariationSubtable(data, (int)count);
    }

    public override CodeRange GetRange(int index) => throw new ArgumentOutOfRangeException(nameof(index));

    public override int GetGlyph(int code) => 0;

    // The sequence's own glyph or 0. `isDefault` is set when the character keeps its usual glyph.
    public int GetGlyph(int codePoint, int selector, out bool isDefault)
    {
        isDefault = false;
        ReadOnlySpan<byte> records = Data[HeaderBytes..];
        int index = FirstAtLeast(records, RecordBytes, _count, 3, selector);
        if (index == _count || UInt24(records, RecordBytes * index) != selector)
        {
            return 0;
        }

        ReadOnlySpan<byte> record = records[(RecordBytes * index)..];
        ReadOnlySpan<byte> ranges = List(UInt32(record, 3), RangeBytes, out int rangeCount);
        int range = FirstAtLeast(ranges, RangeBytes, rangeCount, 3, codePoint + 1) - 1;
        if (range >= 0 && codePoint - UInt24(ranges, RangeBytes * range) <= ranges[(RangeBytes * range) + 3])
        {
            isDefault = true;
            return 0;
        }

        ReadOnlySpan<byte> mappings = List(UInt32(record, 7), MappingBytes, out int mappingCount);
        int mapping = FirstAtLeast(mappings, MappingBytes, mappingCount, 3, codePoint);
        return mapping < mappingCount && UInt24(mappings, MappingBytes * mapping) == codePoint
            ? UInt16(mappings, (MappingBytes * mapping) + 3)
            : 0;
    }

    // A counted list at an offset from the subtable's start; offset 0 means there is none, and one cut short is none.
    private ReadOnlySpan<byte> List(uint offset, int entryBytes, out int count)
    {
        count = 0;
        ReadOnlySpan<byte> data = Data;
        if (offset == 0 || offset > data.Length - 4)
        {
            return [];
        }

        uint declared = UInt32(data, (int)offset);
        ReadOnlySpan<byte> entries = data[((int)offset + 4)..];
        if (declared > entries.Length / entryBytes)
        {
            return [];
        }

        count = (int)declared;
        return entries;
    }
}

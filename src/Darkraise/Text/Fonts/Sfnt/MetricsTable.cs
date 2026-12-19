// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/hmtx.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Sfnt;

// hmtx, and vmtx, which has the same layout: an advance and a side bearing for each of the first glyphs, then side
// bearings only, for glyphs that repeat the last advance.
internal sealed class MetricsTable
{
    private readonly ReadOnlyMemory<byte> _data;
    private readonly int _metrics;
    private readonly int _bearings;

    private MetricsTable(ReadOnlyMemory<byte> data, int metrics, int bearings, bool isComplete)
    {
        _data = data;
        _metrics = metrics;
        _bearings = bearings;
        IsComplete = isComplete;
    }

    // A face without hhea or hmtx: every advance and side bearing 0.
    public static MetricsTable None { get; } = new(ReadOnlyMemory<byte>.Empty, 0, 0, true);

    // Whether every glyph has a side bearing; a table cut short inside the bearings still has every advance.
    public bool IsComplete { get; }

    public static MetricsTable Parse(ReadOnlyMemory<byte> data, int metricCount, int glyphCount, string table)
    {
        if (data.Length / 4 < metricCount)
        {
            throw new MalformedFileException(
                $"The {table} table has {data.Length} bytes; its {metricCount} metrics need {4L * metricCount}."
            );
        }

        int wanted = Math.Max(0, glyphCount - metricCount);
        int held = Math.Min(wanted, (data.Length - (4 * metricCount)) / 2);
        return new MetricsTable(data, metricCount, held, held == wanted);
    }

    public int GetAdvance(int glyphId) =>
        _metrics == 0 ? 0 : BinaryPrimitives.ReadUInt16BigEndian(_data.Span[(4 * Math.Min(glyphId, _metrics - 1))..]);

    public int GetSideBearing(int glyphId) => FindSideBearing(glyphId) ?? 0;

    // Null past the end of a table cut short.
    public int? FindSideBearing(int glyphId)
    {
        if (glyphId < _metrics)
        {
            return BinaryPrimitives.ReadInt16BigEndian(_data.Span[((4 * glyphId) + 2)..]);
        }

        int index = glyphId - _metrics;
        return index < _bearings ? BinaryPrimitives.ReadInt16BigEndian(_data.Span[((4 * _metrics) + (2 * index))..]) : null;
    }
}

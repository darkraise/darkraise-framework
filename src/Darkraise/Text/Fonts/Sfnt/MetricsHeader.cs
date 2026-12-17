// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/hhea.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Sfnt;

// hhea, and vhea, which has the same layout.
internal sealed record MetricsHeader(int Ascender, int Descender, int LineGap, int MetricCount)
{
    private const int Bytes = 36;

    public static MetricsHeader Parse(ReadOnlySpan<byte> data, string table)
    {
        if (data.Length < Bytes)
        {
            throw new MalformedFileException($"The {table} table has {data.Length} bytes; it needs {Bytes}.");
        }

        var reader = new FontReader(data, $"{table} table");
        reader.Skip(4);
        int ascender = reader.ReadInt16();
        int descender = reader.ReadInt16();
        int lineGap = reader.ReadInt16();
        reader.Skip(24);
        int metrics = reader.ReadUInt16();
        return metrics > 0
            ? new MetricsHeader(ascender, descender, lineGap, metrics)
            : throw new MalformedFileException($"The {table} table declares no metrics.");
    }
}

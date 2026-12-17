// Origin: https://github.com/harfbuzz/ttf-parser/blob/v0.25.1/src/tables/os2.rs
// Version: ttf-parser 0.25.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Sfnt;

internal sealed record Os2Table
{
    private Os2Table() { }

    public required int Version { get; init; }

    public required int WeightClass { get; init; }

    public required int WidthClass { get; init; }

    public required int EmbeddingFlags { get; init; }

    public required int StrikeoutThickness { get; init; }

    public required int StrikeoutPosition { get; init; }

    public required int Selection { get; init; }

    public required int TypographicAscender { get; init; }

    public required int TypographicDescender { get; init; }

    public required int TypographicLineGap { get; init; }

    public required int WindowsAscent { get; init; }

    public required int WindowsDescent { get; init; }

    public required int? XHeight { get; init; }

    public required int? CapHeight { get; init; }

    public bool IsItalic => (Selection & 0x0001) != 0;

    public bool IsBold => (Selection & 0x0020) != 0;

    public bool UsesTypographicMetrics => Version >= 4 && (Selection & 0x0080) != 0;

    public bool IsOblique => Version >= 4 && (Selection & 0x0200) != 0;

    public static Os2Table Parse(ReadOnlySpan<byte> data)
    {
        int version = new FontReader(data, "OS/2 table").ReadUInt16();
        int needed = version switch
        {
            0 => 78,
            1 => 86,
            2 or 3 or 4 => 96,
            5 => 100,
            _ => throw new MalformedFileException($"The OS/2 table has the version {version}."),
        };
        if (data.Length < needed)
        {
            throw new MalformedFileException($"The OS/2 table has {data.Length} bytes; version {version} needs {needed}.");
        }

        int width = BinaryPrimitives.ReadUInt16BigEndian(data[6..]);
        return new Os2Table
        {
            Version = version,
            WeightClass = BinaryPrimitives.ReadUInt16BigEndian(data[4..]),
            WidthClass = width is >= 1 and <= 9 ? width : 5,
            EmbeddingFlags = BinaryPrimitives.ReadUInt16BigEndian(data[8..]),
            StrikeoutThickness = BinaryPrimitives.ReadInt16BigEndian(data[26..]),
            StrikeoutPosition = BinaryPrimitives.ReadInt16BigEndian(data[28..]),
            Selection = BinaryPrimitives.ReadUInt16BigEndian(data[62..]),
            TypographicAscender = BinaryPrimitives.ReadInt16BigEndian(data[68..]),
            TypographicDescender = BinaryPrimitives.ReadInt16BigEndian(data[70..]),
            TypographicLineGap = BinaryPrimitives.ReadInt16BigEndian(data[72..]),
            WindowsAscent = BinaryPrimitives.ReadUInt16BigEndian(data[74..]),
            WindowsDescent = BinaryPrimitives.ReadUInt16BigEndian(data[76..]),
            XHeight = version >= 2 ? BinaryPrimitives.ReadInt16BigEndian(data[86..]) : null,
            CapHeight = version >= 2 ? BinaryPrimitives.ReadInt16BigEndian(data[88..]) : null,
        };
    }
}

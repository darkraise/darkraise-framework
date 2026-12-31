// Origin: https://github.com/googlefonts/fontations/tree/main/skrifa/src/color
// Version: skrifa 0.50.0 with read-fonts 0.47.0, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Color;

// The palettes of a CPAL table.
internal sealed class CpalTable
{
    private const string Structure = "CPAL table";
    private const int ColorBytes = 4;

    private readonly ReadOnlyMemory<byte> _starts;
    private readonly ReadOnlyMemory<byte> _colors;

    private CpalTable(int entryCount, int paletteCount, ReadOnlyMemory<byte> starts, ReadOnlyMemory<byte> colors)
    {
        EntryCount = entryCount;
        PaletteCount = paletteCount;
        _starts = starts;
        _colors = colors;
    }

    public int EntryCount { get; }

    public int PaletteCount { get; }

    public static CpalTable Parse(ReadOnlyMemory<byte> data)
    {
        var reader = new FontReader(data.Span, Structure);
        reader.Skip(2);
        int entries = reader.ReadUInt16();
        int palettes = reader.ReadUInt16();
        int colors = reader.ReadUInt16();
        uint offset = reader.ReadUInt32();
        if (reader.Remaining < palettes * 2 || offset > data.Length || (data.Length - offset) / ColorBytes < colors)
        {
            throw new MalformedFileException(
                $"The CPAL table declares {palettes} palettes and {colors} colours and ends before them."
            );
        }

        return new CpalTable(
            entries,
            palettes,
            data.Slice(reader.Position, palettes * 2),
            data.Slice((int)offset, colors * ColorBytes)
        );
    }

    // Null for a colour the font does not hold. A palette it does not hold is its first.
    public (byte Red, byte Green, byte Blue, byte Alpha)? Find(int palette, int entry)
    {
        if (entry >= EntryCount || PaletteCount == 0)
        {
            return null;
        }

        int start = BinaryPrimitives.ReadUInt16BigEndian(_starts.Span[((palette < PaletteCount ? palette : 0) * 2)..]);
        int at = (start + entry) * ColorBytes;
        if (at >= _colors.Length)
        {
            return null;
        }

        ReadOnlySpan<byte> color = _colors.Span.Slice(at, ColorBytes);
        return (color[2], color[1], color[0], color[3]);
    }
}

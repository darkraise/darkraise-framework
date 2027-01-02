// Origin: https://github.com/googlefonts/fontations (skrifa/src/bitmap.rs and read-fonts/src/tables)
// Version: skrifa 0.50.0 with read-fonts 0.47.0, ported to C#; the compound bitmaps follow FreeType 2.15.0.
// Licence: MIT and the FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;

namespace Darkraise.Text.Fonts.Bitmaps;

// Apple's sbix table. Pictures other than PNG are passed over.
internal sealed class SbixTable : BitmapStrikes
{
    private const string Structure = "sbix table";
    private const uint Png = 0x706E6720; // "png "
    private const uint Duplicate = 0x64757065; // dupe
    private const int StrikeHeader = 4;
    private const int GlyphHeader = 8;

    // The place of a PNG file's width, with the height after it.
    private const int PngSize = 16;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly int[] _strikes;
    private readonly int _glyphCount;

    private SbixTable(ReadOnlyMemory<byte> data, int[] strikes, int glyphCount)
    {
        _data = data;
        _strikes = strikes;
        _glyphCount = glyphCount;
    }

    public override int Count => _strikes.Length;

    public override bool IsFromOutline => true;

    public static SbixTable Parse(ReadOnlyMemory<byte> data, int glyphCount)
    {
        var reader = new FontReader(data.Span, Structure);
        reader.Skip(4);
        uint count = reader.ReadUInt32();
        long header = StrikeHeader + ((glyphCount + 1L) * 4);
        if (count > MaxStrikes)
        {
            throw new LimitExceededException($"The {Structure} declares {count} strikes; the limit is {MaxStrikes}.");
        }

        if (count > reader.Remaining / 4)
        {
            throw new MalformedFileException($"The {Structure} declares {count} strikes and ends before them.");
        }

        int[] strikes = new int[count];
        foreach (ref int strike in strikes.AsSpan())
        {
            uint offset = reader.ReadUInt32();
            strike =
                offset + header <= data.Length
                    ? (int)offset
                    : throw new MalformedFileException($"A strike of the {Structure} lies past its {data.Length} bytes.");
        }

        return new SbixTable(data, strikes, glyphCount);
    }

    public override int GetSize(int strike) => BinaryPrimitives.ReadUInt16BigEndian(_data.Span[_strikes[strike]..]);

    protected override bool Has(int strike, int glyphId) => Get(strike, glyphId) is not null;

    public override BitmapGlyph? Get(int strike, int glyphId)
    {
        ReadOnlyMemory<byte> data = _data[_strikes[strike]..];
        // A glyph may name another whose picture it has.
        for (int names = 0; names < 4 && glyphId < _glyphCount; names++)
        {
            ReadOnlySpan<byte> offsets = data.Span[(StrikeHeader + (glyphId * 4))..];
            uint start = BinaryPrimitives.ReadUInt32BigEndian(offsets),
                end = BinaryPrimitives.ReadUInt32BigEndian(offsets[4..]);
            if (start == end)
            {
                return null;
            }

            if (end < start || end > data.Length)
            {
                throw new MalformedFileException($"The {Structure} places glyph {glyphId} from {start} to {end}.");
            }

            ReadOnlyMemory<byte> picture = data[(int)start..(int)end];
            var reader = new FontReader(picture.Span, "sbix glyph");
            int left = reader.ReadInt16(),
                bottom = reader.ReadInt16();
            uint kind = reader.ReadUInt32();
            if (kind == Duplicate)
            {
                glyphId = reader.ReadUInt16();
                continue;
            }

            if (kind != Png)
            {
                return null;
            }

            reader.Skip(PngSize);
            uint width = reader.ReadUInt32(),
                height = reader.ReadUInt32();
            if (width > ushort.MaxValue || height > ushort.MaxValue)
            {
                throw new LimitExceededException($"The picture of glyph {glyphId} has {width} by {height} pixels.");
            }

            int size = GetSize(strike);
            return new BitmapGlyph(
                BitmapGlyphKind.Png,
                picture[GlyphHeader..],
                (int)width,
                (int)height,
                left,
                bottom + (int)height,
                size,
                size
            );
        }

        return null;
    }
}

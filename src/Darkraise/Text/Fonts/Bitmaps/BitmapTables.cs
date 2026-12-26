// Origin: https://github.com/googlefonts/fontations (skrifa/src/bitmap.rs and read-fonts/src/tables)
// Version: skrifa 0.50.0 with read-fonts 0.47.0, ported to C#; the compound bitmaps follow FreeType 2.15.0.
// Licence: MIT and the FreeType Project License (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;

namespace Darkraise.Text.Fonts.Bitmaps;

// The bitmaps of a CBDT table placed by CBLC, or of EBDT placed by EBLC.
internal sealed class BitmapTables : BitmapStrikes
{
    private const string Structure = "bitmap location table";
    private const int SizeBytes = 48;
    private const int BigMetricsBytes = 8;

    // Pictures made of pictures; FreeType follows no more either.
    private const int MaxDepth = 8;
    private const int MaxParts = 256;

    // The index subtables of all strikes, which a glyph is looked for in one after the other.
    private const int MaxSubtables = 65_536;

    private readonly ReadOnlyMemory<byte> _places;
    private readonly ReadOnlyMemory<byte> _data;
    private readonly bool _isColor;

    private BitmapTables(ReadOnlyMemory<byte> places, ReadOnlyMemory<byte> data, int count, bool isColor)
    {
        _places = places;
        _data = data;
        _isColor = isColor;
        Count = count;
    }

    public override int Count { get; }

    public static BitmapTables Parse(ReadOnlyMemory<byte> places, ReadOnlyMemory<byte> data, bool isColor)
    {
        var reader = new FontReader(places.Span, Structure);
        reader.Skip(4);
        uint count = reader.ReadUInt32();
        if (count > MaxStrikes)
        {
            throw new ImageLimitExceededException($"The {Structure} declares {count} strikes; the limit is {MaxStrikes}.");
        }

        if (count > reader.Remaining / SizeBytes)
        {
            throw new MalformedFileException($"The {Structure} declares {count} strikes and ends before them.");
        }

        var tables = new BitmapTables(places, data, (int)count, isColor);
        long subtables = 0;
        for (int i = 0; i < count; i++)
        {
            subtables += BinaryPrimitives.ReadUInt32BigEndian(tables.Strike(i)[8..]);
        }

        return subtables <= MaxSubtables
            ? tables
            : throw new ImageLimitExceededException($"The {Structure} has {subtables} subtables; the limit is {MaxSubtables}.");
    }

    public override int GetSize(int strike) => Strike(strike)[45];

    protected override bool Has(int strike, int glyphId) => Locate(strike, glyphId) is not null;

    public override BitmapGlyph? Get(int strike, int glyphId)
    {
        int parts = 0;
        if (Locate(strike, glyphId) is not { } place)
        {
            return null;
        }

        ReadOnlySpan<byte> size = Strike(strike);
        int depth = size[46];
        (Metrics metrics, Form form, ReadOnlyMemory<byte> data) = Read(place, depth);
        if (form == Form.Png || (depth == 32 && form == Form.Rows))
        {
            BitmapGlyphKind kind = form == Form.Png ? BitmapGlyphKind.Png : BitmapGlyphKind.Bgra;
            return new BitmapGlyph(kind, data, metrics.Width, metrics.Height, metrics.Left, metrics.Top, size[44], size[45]);
        }

        if (depth is not (1 or 2 or 4 or 8))
        {
            return null;
        }

        byte[] coverage = new byte[metrics.Width * metrics.Height];
        Draw(new Target(coverage, metrics.Width, metrics.Height), 0, 0, strike, metrics, form, data, depth, 0, ref parts);
        return new BitmapGlyph(
            BitmapGlyphKind.Coverage,
            coverage,
            metrics.Width,
            metrics.Height,
            metrics.Left,
            metrics.Top,
            size[44],
            size[45]
        );
    }

    private void Draw(
        Target target,
        int x,
        int y,
        int strike,
        Metrics metrics,
        Form form,
        ReadOnlyMemory<byte> data,
        int depth,
        int nesting,
        ref int parts
    )
    {
        if (form is not Form.Parts)
        {
            long row = form == Form.Rows ? (metrics.Width * depth) + 7L & ~7L : metrics.Width * depth;
            Unpack(target, x, y, metrics, data.Span, depth, row);
            return;
        }

        var reader = new FontReader(data.Span, "compound bitmap");
        int count = reader.ReadUInt16();
        for (int i = 0; i < count; i++)
        {
            int glyphId = reader.ReadUInt16();
            int left = x + (sbyte)reader.ReadByte(),
                top = y + (sbyte)reader.ReadByte();
            if (nesting == MaxDepth || ++parts > MaxParts)
            {
                throw new ImageLimitExceededException(
                    $"A bitmap is made of more than {MaxParts} others or deeper than {MaxDepth}."
                );
            }

            if (Locate(strike, glyphId) is not { } place)
            {
                throw new MalformedFileException($"A bitmap is made of the one of glyph {glyphId}, which has none.");
            }

            (Metrics part, Form partForm, ReadOnlyMemory<byte> partData) = Read(place, depth);
            if (partForm != Form.Png)
            {
                Draw(target, left, top, strike, part, partForm, partData, depth, nesting + 1, ref parts);
            }
        }
    }

    private static void Unpack(Target target, int x, int y, Metrics metrics, ReadOnlySpan<byte> data, int depth, long rowBits)
    {
        int full = (1 << depth) - 1,
            scale = 255 / full;
        for (int row = Math.Max(0, -y); row < Math.Min(metrics.Height, target.Height - y); row++)
        {
            for (int column = Math.Max(0, -x); column < Math.Min(metrics.Width, target.Width - x); column++)
            {
                long bit = (row * rowBits) + (column * depth);
                int value = (data[(int)(bit >> 3)] >> (8 - depth - (int)(bit & 7))) & full;
                ref byte pixel = ref target.Coverage[((y + row) * target.Width) + x + column];
                pixel |= (byte)(value * scale);
            }
        }
    }

    private (Metrics Metrics, Form Form, ReadOnlyMemory<byte> Data) Read(Place place, int depth)
    {
        if (place.Offset + place.Length > _data.Length)
        {
            throw new MalformedFileException($"A bitmap lies past the {_data.Length} bytes of its table.");
        }

        ReadOnlyMemory<byte> data = _data.Slice((int)place.Offset, (int)place.Length);
        var reader = new FontReader(data.Span, "bitmap");
        (bool Big, Form Form) kind = place.Format switch
        {
            1 => (false, Form.Rows),
            2 => (false, Form.Packed),
            5 => (true, Form.Packed),
            6 => (true, Form.Rows),
            7 => (true, Form.Packed),
            8 => (false, Form.Parts),
            9 => (true, Form.Parts),
            17 when _isColor => (false, Form.Png),
            18 or 19 when _isColor => (true, Form.Png),
            _ => throw new MalformedFileException($"A bitmap has the format {place.Format}."),
        };
        Metrics metrics = place.Format is 5 or 19
            ? place.Metrics ?? throw new MalformedFileException("A bitmap has no metrics.")
            : Metrics.Read(ref reader, kind.Big);
        if (place.Format == 8)
        {
            reader.Skip(1);
        }

        long length = kind.Form switch
        {
            Form.Png => reader.ReadUInt32(),
            Form.Rows => (((metrics.Width * depth) + 7) / 8) * metrics.Height,
            Form.Packed => ((metrics.Width * metrics.Height * (long)depth) + 7) / 8,
            _ => reader.Remaining,
        };
        return length <= reader.Remaining
            ? (metrics, kind.Form, data.Slice(reader.Position, (int)length))
            : throw new MalformedFileException($"A bitmap needs {length} bytes and has {reader.Remaining}.");
    }

    // Where a glyph's bitmap lies; null when the strike has none.
    private Place? Locate(int strike, int glyphId)
    {
        ReadOnlySpan<byte> size = Strike(strike);
        if (
            glyphId < BinaryPrimitives.ReadUInt16BigEndian(size[40..])
            || glyphId > BinaryPrimitives.ReadUInt16BigEndian(size[42..])
        )
        {
            return null;
        }

        uint listAt = BinaryPrimitives.ReadUInt32BigEndian(size),
            count = BinaryPrimitives.ReadUInt32BigEndian(size[8..]);
        var list = new FontReader(From(listAt), Structure);
        for (uint i = 0; i < count; i++)
        {
            int first = list.ReadUInt16(),
                last = list.ReadUInt16();
            uint offset = list.ReadUInt32();
            if (glyphId >= first && glyphId <= last)
            {
                return Locate((long)listAt + offset, glyphId, glyphId - first);
            }
        }

        return null;
    }

    private Place? Locate(long at, int glyphId, int index)
    {
        ReadOnlySpan<byte> table = From(at);
        var reader = new FontReader(table, Structure);
        int kind = reader.ReadUInt16();
        int format = reader.ReadUInt16();
        uint start = reader.ReadUInt32();
        switch (kind)
        {
            case 1:
                reader = new FontReader(From(at + 8 + (index * 4L)), Structure);
                return Between(reader.ReadUInt32(), reader.ReadUInt32());
            case 3:
                reader = new FontReader(From(at + 8 + (index * 2L)), Structure);
                return Between(reader.ReadUInt16(), reader.ReadUInt16());
            case 2:
                uint each = reader.ReadUInt32();
                Metrics metrics = Metrics.Read(ref reader, isBig: true);
                return new Place(format, start + ((long)index * each), each, metrics);
            case 4:
                uint pairs = reader.ReadUInt32();
                int pair = Search(From(at + 12), pairs, 4, glyphId);
                if (pair < 0)
                {
                    return null;
                }

                reader = new FontReader(From(at + 12 + (pair * 4L)), Structure);
                reader.Skip(2);
                uint from = reader.ReadUInt16();
                reader.Skip(2);
                return Between(from, reader.ReadUInt16());
            case 5:
                uint size = reader.ReadUInt32();
                Metrics shared = Metrics.Read(ref reader, isBig: true);
                uint glyphs = reader.ReadUInt32();
                int place = Search(From(at + 12 + BigMetricsBytes + 4), glyphs, 2, glyphId);
                return place < 0 ? null : new Place(format, start + ((long)place * size), size, shared);
            default:
                throw new MalformedFileException($"The {Structure} has an index of the format {kind}.");
        }

        // Two equal offsets say that the glyph has no bitmap.
        Place? Between(uint first, uint next) =>
            next < first ? throw new MalformedFileException("A bitmap ends before it starts.")
            : next == first ? null
            : new Place(format, (long)start + first, next - first, null);
    }

    // The place of a glyph among records that start with their glyph, in order.
    private static int Search(ReadOnlySpan<byte> records, uint count, int recordBytes, int glyphId)
    {
        if (count > records.Length / recordBytes)
        {
            throw new MalformedFileException($"The {Structure} declares {count} glyphs and ends before them.");
        }

        int low = 0,
            high = (int)count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            int id = BinaryPrimitives.ReadUInt16BigEndian(records[(middle * recordBytes)..]);
            if (id == glyphId)
            {
                return middle;
            }

            (low, high) = id < glyphId ? (middle + 1, high) : (low, middle - 1);
        }

        return -1;
    }

    private ReadOnlySpan<byte> Strike(int index) => _places.Span.Slice(8 + (index * SizeBytes), SizeBytes);

    private ReadOnlySpan<byte> From(long offset) =>
        offset <= _places.Length
            ? _places.Span[(int)offset..]
            : throw new MalformedFileException($"The {Structure} names a place past its {_places.Length} bytes.");

    private enum Form
    {
        // Each row starts at a byte.
        Rows,

        // The rows follow each other bit by bit.
        Packed,
        Parts,
        Png,
    }

    private readonly record struct Place(int Format, long Offset, long Length, Metrics? Metrics);

    private readonly record struct Target(byte[] Coverage, int Width, int Height);

    private readonly record struct Metrics(int Width, int Height, int Left, int Top)
    {
        public static Metrics Read(ref FontReader reader, bool isBig)
        {
            int height = reader.ReadByte(),
                width = reader.ReadByte();
            var metrics = new Metrics(width, height, (sbyte)reader.ReadByte(), (sbyte)reader.ReadByte());
            // The advance, and the three vertical metrics.
            reader.Skip(isBig ? 4 : 1);
            return metrics;
        }
    }
}

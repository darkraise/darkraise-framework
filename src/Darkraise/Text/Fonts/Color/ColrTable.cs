// Origin: https://github.com/googlefonts/fontations/tree/main/skrifa/src/color
// Version: skrifa 0.50.0 with read-fonts 0.47.0, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.Text.Fonts.Variations;

namespace Darkraise.Text.Fonts.Color;

// The COLR table: glyphs made of the outlines of others, each filled with colours. Version 0 has a list of them, version 1 a
// graph, whose nodes are read when a glyph is drawn.
internal sealed class ColrTable
{
    private const string Structure = "COLR table";
    private const int GlyphRecordBytes = 6;
    private const int LayerRecordBytes = 4;
    private const int ClipRecordBytes = 7;

    private readonly ReadOnlyMemory<byte> _data;
    private readonly Part _glyphs;
    private readonly Part _layers;
    private readonly Part _paintedGlyphs;
    private readonly Part _paintLayers;
    private readonly Part _clips;

    private ColrTable(ReadOnlyMemory<byte> data, Part glyphs, Part layers, Part paintedGlyphs, Part paintLayers, Part clips)
    {
        _data = data;
        _glyphs = glyphs;
        _layers = layers;
        _paintedGlyphs = paintedGlyphs;
        _paintLayers = paintLayers;
        _clips = clips;
    }

    public ReadOnlySpan<byte> Data => _data.Span;

    public ItemVariationStore? Variations { get; private init; }

    public DeltaSetIndexMap? VariationRows { get; private init; }

    public static ColrTable Parse(ReadOnlyMemory<byte> data, LoadContext context)
    {
        var reader = new FontReader(data.Span, Structure);
        int version = reader.ReadUInt16();
        int glyphCount = reader.ReadUInt16();
        uint glyphs = reader.ReadUInt32();
        uint layers = reader.ReadUInt32();
        int layerCount = reader.ReadUInt16();
        Part oldGlyphs = PartAt(data, glyphs, 0, glyphCount, GlyphRecordBytes),
            oldLayers = PartAt(data, layers, 0, layerCount, LayerRecordBytes);
        if (version == 0)
        {
            return new ColrTable(data, oldGlyphs, oldLayers, default, default, default);
        }

        uint glyphList = reader.ReadUInt32();
        uint layerList = reader.ReadUInt32();
        uint clipList = reader.ReadUInt32();
        uint rows = reader.ReadUInt32();
        uint variations = reader.ReadUInt32();
        return new ColrTable(
            data,
            oldGlyphs,
            oldLayers,
            ListAt(data, glyphList, 0, GlyphRecordBytes),
            ListAt(data, layerList, 0, 4),
            // The clips' count follows a byte with their format.
            ListAt(data, clipList, 1, ClipRecordBytes)
        )
        {
            VariationRows = rows == 0 ? null : DeltaSetIndexMap.Parse(From(data, rows)),
            Variations = variations == 0 ? null : ItemVariationStore.Parse(From(data, variations), context),
        };
    }

    // Where the paint of a version 1 glyph starts.
    public int? FindPaint(int glyphId)
    {
        int low = 0,
            high = _paintedGlyphs.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ReadOnlySpan<byte> record = Record(_paintedGlyphs, middle, GlyphRecordBytes);
            int id = BinaryPrimitives.ReadUInt16BigEndian(record);
            if (id == glyphId)
            {
                return Locate(_paintedGlyphs.Base, BinaryPrimitives.ReadUInt32BigEndian(record[2..]));
            }

            (low, high) = id < glyphId ? (middle + 1, high) : (low, middle - 1);
        }

        return null;
    }

    public int GetPaintLayer(long index) =>
        index < _paintLayers.Count
            ? Locate(_paintLayers.Base, BinaryPrimitives.ReadUInt32BigEndian(Record(_paintLayers, (int)index, 4)))
            : throw new MalformedFileException($"The COLR table has {_paintLayers.Count} layers; a glyph names layer {index}.");

    // Where the box of a version 1 glyph starts.
    public int? FindClip(int glyphId)
    {
        int low = 0,
            high = _clips.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ReadOnlySpan<byte> record = Record(_clips, middle, ClipRecordBytes);
            if (BinaryPrimitives.ReadUInt16BigEndian(record) > glyphId)
            {
                high = middle - 1;
            }
            else if (BinaryPrimitives.ReadUInt16BigEndian(record[2..]) < glyphId)
            {
                low = middle + 1;
            }
            else
            {
                return Locate(_clips.Base, (uint)((record[4] << 16) | (record[5] << 8) | record[6]));
            }
        }

        return null;
    }

    // The layers of a version 0 glyph.
    public (int First, int Count)? FindLayers(int glyphId)
    {
        int low = 0,
            high = _glyphs.Count - 1;
        while (low <= high)
        {
            int middle = (low + high) / 2;
            ReadOnlySpan<byte> record = Record(_glyphs, middle, GlyphRecordBytes);
            int id = BinaryPrimitives.ReadUInt16BigEndian(record);
            if (id == glyphId)
            {
                int first = BinaryPrimitives.ReadUInt16BigEndian(record[2..]),
                    count = BinaryPrimitives.ReadUInt16BigEndian(record[4..]);
                return first + count <= _layers.Count
                    ? (first, count)
                    : throw new MalformedFileException(
                        $"The COLR table has {_layers.Count} layers; glyph {glyphId} names {count} from layer {first}."
                    );
            }

            (low, high) = id < glyphId ? (middle + 1, high) : (low, middle - 1);
        }

        return null;
    }

    public (ushort GlyphId, int Entry) GetLayer(int index)
    {
        ReadOnlySpan<byte> record = Record(_layers, index, LayerRecordBytes);
        return (BinaryPrimitives.ReadUInt16BigEndian(record), BinaryPrimitives.ReadUInt16BigEndian(record[2..]));
    }

    // A place in the table that another place names by its distance.
    public int Locate(int from, uint distance) =>
        distance <= _data.Length - from
            ? from + (int)distance
            : throw new MalformedFileException($"The {Structure} names a place past its {_data.Length} bytes.");

    private ReadOnlySpan<byte> Record(in Part part, int index, int bytes) =>
        _data.Span.Slice(part.Records + (index * bytes), bytes);

    private static ReadOnlyMemory<byte> From(ReadOnlyMemory<byte> data, uint offset) =>
        offset <= data.Length
            ? data[(int)offset..]
            : throw new MalformedFileException($"The {Structure} names a place past its {data.Length} bytes.");

    // A list with its count before the records. An offset of 0 means there is none.
    private static Part ListAt(ReadOnlyMemory<byte> data, uint offset, int skip, int recordBytes)
    {
        if (offset == 0)
        {
            return default;
        }

        var reader = new FontReader(From(data, offset).Span, Structure);
        reader.Skip(skip);
        return PartAt(data, offset, reader.Position + 4, reader.ReadUInt32(), recordBytes);
    }

    private static Part PartAt(ReadOnlyMemory<byte> data, uint offset, int header, uint count, int recordBytes)
    {
        if (count == 0)
        {
            return default;
        }

        long left = data.Length - (long)offset - header;
        return left / recordBytes >= count
            ? new Part((int)offset, (int)offset + header, (int)count)
            : throw new MalformedFileException($"The {Structure} declares {count} records and ends before them.");
    }

    private static Part PartAt(ReadOnlyMemory<byte> data, uint offset, int header, int count, int recordBytes) =>
        PartAt(data, offset, header, (uint)count, recordBytes);

    // Distances in a part count from its base.
    private readonly record struct Part(int Base, int Records, int Count);
}

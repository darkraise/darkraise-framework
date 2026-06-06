using System;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Aft;

public static class AftReader
{
    internal const uint Magic = 0x00746661u;
    internal const int HeaderSize = 28;
    internal const int RecordSize = 64;
    internal const int LayerSize = 24;

    public static AftFont Read(ReadOnlySpan<byte> data)
    {
        if (!TryRead(data, out AftFont? font))
        {
            throw new ResFormatException("aft", 0, "Input is not a recognizable AFT font.");
        }
        return font!;
    }

    public static bool TryRead(ReadOnlySpan<byte> data, out AftFont? font)
    {
        font = null;
        if (data.Length < 4 + HeaderSize)
        {
            return false;
        }

        var reader = new SpanReader(data);
        if (reader.ReadUInt32LE() != Magic)
        {
            return false;
        }

        uint version = reader.ReadUInt32LE();
        int countRec = (int)reader.ReadUInt32LE();
        int height = (int)reader.ReadUInt32LE();
        int vertSpace = (int)reader.ReadUInt32LE();
        uint unknow3 = reader.ReadUInt32LE();
        uint zero1 = reader.ReadUInt32LE();
        uint zero2 = reader.ReadUInt32LE();

        if (countRec < 0 || countRec > 0xFFFF)
        {
            return false;
        }

        long needed = (long)(4 + HeaderSize) + (long)countRec * RecordSize;
        if (needed > data.Length)
        {
            return false;
        }

        var records = new List<AftRecord>(countRec);
        for (int n = 0; n < countRec; n++)
        {
            int recOffset = 4 + HeaderSize + n * RecordSize;
            reader.Seek(recOffset);

            int ascii = (int)reader.ReadUInt32LE();
            int left = reader.ReadInt32LE();
            int cw = (int)reader.ReadUInt32LE();
            int right = reader.ReadInt32LE();

            AftLayer layer0 = ReadLayer(data, reader.Position);
            reader.Skip(LayerSize);
            AftLayer layer1 = ReadLayer(data, reader.Position);
            reader.Skip(LayerSize);

            records.Add(new AftRecord(ascii, left, cw, right, layer0, layer1));
        }

        var header = new AftHeader(version, countRec, height, vertSpace, unknow3, zero1, zero2);
        font = new AftFont(data.ToArray(), header, records);
        return true;
    }

    private static AftLayer ReadLayer(ReadOnlySpan<byte> data, int offset)
    {
        var r = new SpanReader(data);
        r.Seek(offset);
        int x = r.ReadInt32LE();
        int y = r.ReadInt32LE();
        int w = (int)r.ReadUInt32LE();
        int h = (int)r.ReadUInt32LE();
        int off = (int)r.ReadUInt32LE();
        int size = (int)r.ReadUInt32LE();

        if (x < 0)
        {
            x = 0;
        }

        byte[] payload;
        if (size <= 0 || off < 0 || (long)off + size > data.Length)
        {
            payload = Array.Empty<byte>();
        }
        else
        {
            payload = data.Slice(off, size).ToArray();
        }
        return new AftLayer(x, y, w, h, off, size, payload);
    }
}

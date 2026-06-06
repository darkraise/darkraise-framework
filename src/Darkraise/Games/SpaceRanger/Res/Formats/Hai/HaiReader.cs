using System;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

public static class HaiReader
{
    internal const uint Magic = 0x04210420u;
    internal const int HeaderSize = 52;

    public static HaiAnimation Read(ReadOnlySpan<byte> data)
    {
        if (!TryRead(data, out HaiAnimation? animation))
        {
            throw new ResFormatException("hai", 0, "Input is not a HAI animation.");
        }
        return animation!;
    }

    public static bool TryRead(ReadOnlySpan<byte> data, out HaiAnimation? animation)
    {
        animation = null;
        if (data.Length < HeaderSize)
        {
            return false;
        }

        var reader = new SpanReader(data);
        uint magic = reader.ReadUInt32LE();
        if (magic != Magic)
        {
            return false;
        }

        int width = (int)reader.ReadUInt32LE();
        int height = (int)reader.ReadUInt32LE();
        int rowBytes = (int)reader.ReadUInt32LE();
        int count = (int)reader.ReadUInt32LE();
        int frameSize = (int)reader.ReadUInt32LE();
        uint r1 = reader.ReadUInt32LE();
        uint r2 = reader.ReadUInt32LE();
        uint r3 = reader.ReadUInt32LE();
        uint r4 = reader.ReadUInt32LE();
        uint r5 = reader.ReadUInt32LE();
        uint r6 = reader.ReadUInt32LE();
        int palSize = (int)reader.ReadUInt32LE();

        if (width <= 0 || height <= 0 || count < 0 || frameSize <= 0 || palSize <= 0)
        {
            return false;
        }

        int pixSize = width * height;
        if (frameSize < pixSize + palSize)
        {
            return false;
        }

        long needed = (long)HeaderSize + (long)count * frameSize;
        if (needed > data.Length)
        {
            return false;
        }

        var frames = new List<HaiFrame>(count);
        for (int n = 0; n < count; n++)
        {
            int frameOffset = HeaderSize + n * frameSize;
            byte[] indices = data.Slice(frameOffset, pixSize).ToArray();
            byte[] palette = data.Slice(frameOffset + pixSize, palSize).ToArray();
            frames.Add(new HaiFrame(indices, palette));
        }

        var header = new HaiHeader(width, height, rowBytes, count, frameSize, r1, r2, r3, r4, r5, r6, palSize);
        animation = new HaiAnimation(data.ToArray(), header, frames);
        return true;
    }
}

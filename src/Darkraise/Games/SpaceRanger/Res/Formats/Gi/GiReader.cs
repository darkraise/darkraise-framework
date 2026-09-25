using System;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

public static class GiReader
{
    internal const uint GiMagic = 0x00006967u;
    internal const int HeaderSize = 64;
    internal const int LayerTableEntrySize = 32;

    public static GiImage Read(ReadOnlySpan<byte> data)
    {
        if (!TryRead(data, out GiImage? image))
        {
            throw new ResFormatException("gi", 0, "Input does not start with the GI magic bytes (0x6967).");
        }
        return image!;
    }

    public static bool TryRead(ReadOnlySpan<byte> data, out GiImage? image)
    {
        image = null;
        if (data.Length < HeaderSize)
        {
            return false;
        }

        var reader = new SpanReader(data);
        uint magic = reader.ReadUInt32LE();
        if (magic != GiMagic)
        {
            return false;
        }

        int version = reader.ReadInt32LE();
        int startX = reader.ReadInt32LE();
        int startY = reader.ReadInt32LE();
        int finishX = reader.ReadInt32LE();
        int finishY = reader.ReadInt32LE();
        var masks = new BitMasks(
            Red: reader.ReadUInt32LE(),
            Green: reader.ReadUInt32LE(),
            Blue: reader.ReadUInt32LE(),
            Alpha: reader.ReadUInt32LE()
        );
        int giTypeRaw = reader.ReadInt32LE();
        int countLayers = reader.ReadInt32LE();
        uint reserved1 = reader.ReadUInt32LE();
        uint reserved2 = reader.ReadUInt32LE();
        uint reserved3 = reader.ReadUInt32LE();
        uint reserved4 = reader.ReadUInt32LE();

        if (countLayers < 0 || countLayers > 0xFFFF)
        {
            throw new ResFormatException("gi", 44, $"Implausible CountLayers value: {countLayers}.");
        }

        var layers = new List<GiLayer>(countLayers);
        for (int n = 0; n < countLayers; n++)
        {
            int entryOffset = HeaderSize + n * LayerTableEntrySize;
            reader.Seek(entryOffset);

            uint seek = reader.ReadUInt32LE();
            uint size = reader.ReadUInt32LE();
            int lStartX = reader.ReadInt32LE();
            int lStartY = reader.ReadInt32LE();
            int lFinishX = reader.ReadInt32LE();
            int lFinishY = reader.ReadInt32LE();
            uint layerReserved1 = reader.ReadUInt32LE();
            uint layerReserved2 = reader.ReadUInt32LE();

            // Negative starts are real: vanilla frames can begin left of the origin. Only a magnitude no image
            // could have is treated as an uninitialised field.
            if (lStartX is > 0xFFFFFF or < -0xFFFFFF)
            {
                lStartX = 0;
            }
            if (lStartY is > 0xFFFFFF or < -0xFFFFFF)
            {
                lStartY = 0;
            }

            byte[] layerData;
            if (size == 0)
            {
                layerData = Array.Empty<byte>();
            }
            else
            {
                if (seek > int.MaxValue || size > int.MaxValue)
                {
                    throw new ResFormatException("gi", entryOffset, $"Layer {n} seek/size exceed int range.");
                }
                if ((long)seek + size > data.Length)
                {
                    throw new ResFormatException("gi", entryOffset, $"Layer {n} payload extends past end of buffer.");
                }
                layerData = data.Slice((int)seek, (int)size).ToArray();
            }

            layers.Add(
                new GiLayer(lStartX, lStartY, lFinishX, lFinishY, layerData)
                {
                    SeekOffset = (int)seek,
                    Reserved1 = layerReserved1,
                    Reserved2 = layerReserved2,
                }
            );
        }

        image = new GiImage(
            version,
            startX,
            startY,
            finishX,
            finishY,
            masks,
            (GiType)giTypeRaw,
            reserved1,
            reserved2,
            reserved3,
            reserved4,
            layers
        );
        return true;
    }
}

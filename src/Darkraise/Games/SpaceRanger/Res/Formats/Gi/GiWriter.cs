using System;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

public static class GiWriter
{
    public static byte[] Write(GiImage image)
    {
        // Compute output size: largest (layer.SeekOffset + layer.Data.Length) wins. If a layer's
        // seek is 0 (newly synthesized image), pack it after the previous layer.
        int totalSize = GiReader.HeaderSize + image.Layers.Count * GiReader.LayerTableEntrySize;
        int[] resolvedSeeks = new int[image.Layers.Count];

        for (int i = 0; i < image.Layers.Count; i++)
        {
            int seek = image.Layers[i].SeekOffset != 0 ? image.Layers[i].SeekOffset : totalSize;
            resolvedSeeks[i] = seek;
            int end = seek + image.Layers[i].Data.Length;
            if (end > totalSize)
            {
                totalSize = end;
            }
        }

        byte[] output = new byte[totalSize];
        var writer = new SpanWriter(output);

        writer.WriteUInt32LE(GiReader.GiMagic);
        writer.WriteInt32LE(image.Version);
        writer.WriteInt32LE(image.StartX);
        writer.WriteInt32LE(image.StartY);
        writer.WriteInt32LE(image.FinishX);
        writer.WriteInt32LE(image.FinishY);
        writer.WriteUInt32LE(image.Masks.Red);
        writer.WriteUInt32LE(image.Masks.Green);
        writer.WriteUInt32LE(image.Masks.Blue);
        writer.WriteUInt32LE(image.Masks.Alpha);
        writer.WriteInt32LE((int)image.Type);
        writer.WriteInt32LE(image.Layers.Count);
        writer.WriteUInt32LE(image.Reserved1);
        writer.WriteUInt32LE(image.Reserved2);
        writer.WriteUInt32LE(image.Reserved3);
        writer.WriteUInt32LE(image.Reserved4);

        for (int i = 0; i < image.Layers.Count; i++)
        {
            GiLayer layer = image.Layers[i];
            writer.Seek(GiReader.HeaderSize + i * GiReader.LayerTableEntrySize);
            writer.WriteUInt32LE((uint)resolvedSeeks[i]);
            writer.WriteUInt32LE((uint)layer.Data.Length);
            writer.WriteInt32LE(layer.StartX);
            writer.WriteInt32LE(layer.StartY);
            writer.WriteInt32LE(layer.FinishX);
            writer.WriteInt32LE(layer.FinishY);
            writer.WriteUInt32LE(layer.Reserved1);
            writer.WriteUInt32LE(layer.Reserved2);

            if (layer.Data.Length > 0)
            {
                writer.Seek(resolvedSeeks[i]);
                writer.WriteBytes(layer.Data);
            }
        }

        return output;
    }
}

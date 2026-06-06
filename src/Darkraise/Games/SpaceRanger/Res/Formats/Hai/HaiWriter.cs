using System;
using System.Collections.Generic;
using Darkraise.Games.SpaceRanger.Res.Io;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

public static class HaiWriter
{
    public static byte[] Write(HaiAnimation animation)
    {
        IReadOnlyList<HaiFrame> frames = animation.Frames;
        HaiHeader hdr = animation.Header;

        if (frames.Count == 0)
        {
            return WriteHeader(hdr, 0);
        }

        // Validate that all frames share the same frame size.
        int pixSize = hdr.Width * hdr.Height;
        int frameSize = hdr.FrameSize;
        for (int i = 0; i < frames.Count; i++)
        {
            int expected = frames[i].Indices.Length + frames[i].Palette.Length;
            if (expected != pixSize + hdr.PalSize)
            {
                throw new InvalidOperationException(
                    $"HAI frames must all share the same frame size. Frame {i} has {expected} bytes; expected {pixSize + hdr.PalSize}."
                );
            }
        }

        int totalSize = HaiReader.HeaderSize + frames.Count * frameSize;
        byte[] output = new byte[totalSize];
        var writer = new SpanWriter(output);

        // Header.
        writer.WriteUInt32LE(HaiReader.Magic);
        writer.WriteUInt32LE((uint)hdr.Width);
        writer.WriteUInt32LE((uint)hdr.Height);
        writer.WriteUInt32LE((uint)hdr.RowBytes);
        writer.WriteUInt32LE((uint)frames.Count);
        writer.WriteUInt32LE((uint)hdr.FrameSize);
        writer.WriteUInt32LE(hdr.Reserved1);
        writer.WriteUInt32LE(hdr.Reserved2);
        writer.WriteUInt32LE(hdr.Reserved3);
        writer.WriteUInt32LE(hdr.Reserved4);
        writer.WriteUInt32LE(hdr.Reserved5);
        writer.WriteUInt32LE(hdr.Reserved6);
        writer.WriteUInt32LE((uint)hdr.PalSize);

        // Frame data: indices then palette, each frame packed to frameSize bytes.
        for (int i = 0; i < frames.Count; i++)
        {
            int frameOffset = HaiReader.HeaderSize + i * frameSize;
            writer.Seek(frameOffset);
            writer.WriteBytes(frames[i].Indices);
            writer.WriteBytes(frames[i].Palette);
            // Any remaining bytes in the frame slot are already zero (array initialization).
        }

        return output;
    }

    private static byte[] WriteHeader(HaiHeader hdr, int frameCount)
    {
        int totalSize = HaiReader.HeaderSize;
        byte[] output = new byte[totalSize];
        var writer = new SpanWriter(output);
        writer.WriteUInt32LE(HaiReader.Magic);
        writer.WriteUInt32LE((uint)hdr.Width);
        writer.WriteUInt32LE((uint)hdr.Height);
        writer.WriteUInt32LE((uint)hdr.RowBytes);
        writer.WriteUInt32LE((uint)frameCount);
        writer.WriteUInt32LE((uint)hdr.FrameSize);
        writer.WriteUInt32LE(hdr.Reserved1);
        writer.WriteUInt32LE(hdr.Reserved2);
        writer.WriteUInt32LE(hdr.Reserved3);
        writer.WriteUInt32LE(hdr.Reserved4);
        writer.WriteUInt32LE(hdr.Reserved5);
        writer.WriteUInt32LE(hdr.Reserved6);
        writer.WriteUInt32LE((uint)hdr.PalSize);
        return output;
    }
}

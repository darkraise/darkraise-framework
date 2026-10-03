using System;
using System.Buffers.Binary;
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
            var empty = new byte[HaiReader.HeaderSize];
            WriteHeader(empty, hdr, 0);
            return empty;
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
        WriteHeader(output, hdr, frames.Count);
        var writer = new SpanWriter(output);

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

    /// <summary>The 52-byte header, shared with <see cref="HaiStreamWriter"/> so the eager and the streamed
    /// file cannot disagree on a field. <paramref name="head"/> must hold at least 52 bytes.</summary>
    internal static void WriteHeader(Span<byte> head, HaiHeader header, int frameCount)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(head, HaiReader.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(head[4..], (uint)header.Width);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], (uint)header.Height);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], (uint)header.RowBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(head[16..], (uint)frameCount);
        BinaryPrimitives.WriteUInt32LittleEndian(head[20..], (uint)header.FrameSize);
        BinaryPrimitives.WriteUInt32LittleEndian(head[24..], header.Reserved1);
        BinaryPrimitives.WriteUInt32LittleEndian(head[28..], header.Reserved2);
        BinaryPrimitives.WriteUInt32LittleEndian(head[32..], header.Reserved3);
        BinaryPrimitives.WriteUInt32LittleEndian(head[36..], header.Reserved4);
        BinaryPrimitives.WriteUInt32LittleEndian(head[40..], header.Reserved5);
        BinaryPrimitives.WriteUInt32LittleEndian(head[44..], header.Reserved6);
        BinaryPrimitives.WriteUInt32LittleEndian(head[48..], (uint)header.PalSize);
    }
}

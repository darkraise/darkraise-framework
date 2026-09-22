using System;
using System.Buffers.Binary;
using System.IO;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

/// <summary>
/// Writes a HAI header and frame block straight to a stream, pulling each frame's payload from a
/// <see cref="HaiSource"/> as it goes. Peak frame-payload memory is one frame, whatever the animation's
/// size; the permutation array and copy buffer are the only other allocations.
/// </summary>
public static class HaiStreamWriter
{
    /// <summary>
    /// The whole file: header, frame block, then the bytes past the counted frames copied verbatim. Some HAI
    /// files carry that tail and its meaning is unknown, so it is preserved rather than interpreted — dropping
    /// it corrupts the asset.
    /// </summary>
    public static void Write(HaiSource source, HaiEdit edit, Stream destination)
    {
        WriteFrames(source, edit, destination);
        source.CopyTrailingTo(destination);
    }

    public static void WriteFrames(HaiSource source, HaiEdit edit, Stream destination)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(destination);
        if (!edit.IsPermutationOf(source.FrameCount))
            throw new ArgumentException("A HAI edit's Order must name every source frame exactly once.", nameof(edit));

        WriteHeader(source, destination);

        var header = source.Header;
        int payload = header.Width * header.Height + header.PalSize;
        int slack = header.FrameSize - payload;
        // Bounded and reused rather than one allocation the size of the slack: an admitted HAI can still
        // declare a frame slot far larger than its payload (admission bounds pixels, palette and count, not
        // FrameSize itself), and a gigabyte of slack would otherwise be a gigabyte outside every decode
        // budget. Same chunk size as HaiSource.CopyRange, for the same reason.
        var padding = slack > 0 ? new byte[Math.Min(slack, 81_920)] : [];

        for (int output = 0; output < edit.Order.Length; output++)
        {
            if (edit.ReplacedOutputIndex == output && edit.ReplacementFrame is { } replacement)
            {
                if (replacement.Indices.Length != header.Width * header.Height || replacement.Palette.Length != header.PalSize)
                    throw new ArgumentException("A HAI replacement frame must match the animation's frame shape.", nameof(edit));
                destination.Write(replacement.Indices, 0, replacement.Indices.Length);
                destination.Write(replacement.Palette, 0, replacement.Palette.Length);
            }
            else
            {
                source.CopyFrameTo(edit.Order[output], destination);
            }

            // HaiWriter gets this free from array initialization; a sequential writer does not, and an
            // unpadded slot shifts every later frame past where the header says it is.
            int remaining = slack;
            while (remaining > 0)
            {
                int chunk = Math.Min(remaining, padding.Length);
                destination.Write(padding, 0, chunk);
                remaining -= chunk;
            }
        }
    }

    private static void WriteHeader(HaiSource source, Stream destination)
    {
        var header = source.Header;
        Span<byte> head = stackalloc byte[HaiSource.HeaderSize];
        head.Clear();
        BinaryPrimitives.WriteUInt32LittleEndian(head, HaiSource.Magic);
        BinaryPrimitives.WriteUInt32LittleEndian(head[4..], (uint)header.Width);
        BinaryPrimitives.WriteUInt32LittleEndian(head[8..], (uint)header.Height);
        BinaryPrimitives.WriteUInt32LittleEndian(head[12..], (uint)header.RowBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(head[16..], (uint)header.Count);
        BinaryPrimitives.WriteUInt32LittleEndian(head[20..], (uint)header.FrameSize);
        BinaryPrimitives.WriteUInt32LittleEndian(head[24..], header.Reserved1);
        BinaryPrimitives.WriteUInt32LittleEndian(head[28..], header.Reserved2);
        BinaryPrimitives.WriteUInt32LittleEndian(head[32..], header.Reserved3);
        BinaryPrimitives.WriteUInt32LittleEndian(head[36..], header.Reserved4);
        BinaryPrimitives.WriteUInt32LittleEndian(head[40..], header.Reserved5);
        BinaryPrimitives.WriteUInt32LittleEndian(head[44..], header.Reserved6);
        BinaryPrimitives.WriteUInt32LittleEndian(head[48..], (uint)header.PalSize);
        destination.Write(head);
    }
}

using System;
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

        var header = source.Header;
        // Every refusal is decided before the first byte: a throw after the header leaves a truncated file in
        // whatever the caller was writing to.
        if (edit.ReplacedOutputIndex is { } replacedAt)
        {
            if (replacedAt < 0 || replacedAt >= edit.Order.Length)
                throw new ArgumentException("A HAI edit's replaced frame index is outside the animation.", nameof(edit));
            if (edit.ReplacementFrame is not { } replacement)
                throw new ArgumentException("A HAI edit names a frame to replace but carries no replacement.", nameof(edit));
            if (replacement.Indices.Length != header.Width * header.Height || replacement.Palette.Length != header.PalSize)
                throw new ArgumentException("A HAI replacement frame must match the animation's frame shape.", nameof(edit));
        }
        else if (edit.ReplacementFrame is not null)
        {
            throw new ArgumentException("A HAI edit carries a replacement frame but names no frame to replace.", nameof(edit));
        }

        Span<byte> head = stackalloc byte[HaiSource.HeaderSize];
        HaiWriter.WriteHeader(head, header, header.Count);
        destination.Write(head);

        int payload = header.Width * header.Height + header.PalSize;
        int slack = header.FrameSize - payload;
        // Bounded and reused rather than one allocation the size of the slack: an admitted HAI can still
        // declare a frame slot far larger than its payload (admission bounds pixels, palette and count, not
        // FrameSize itself), and a gigabyte of slack would otherwise be a gigabyte outside every decode
        // budget. Same chunk size as HaiSource.CopyRange, for the same reason.
        var padding = slack > 0 ? new byte[Math.Min(slack, 81_920)] : [];

        for (int output = 0; output < edit.Order.Length; output++)
        {
            if (edit.ReplacedOutputIndex == output)
            {
                var frame = edit.ReplacementFrame!;
                destination.Write(frame.Indices, 0, frame.Indices.Length);
                destination.Write(frame.Palette, 0, frame.Palette.Length);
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
}

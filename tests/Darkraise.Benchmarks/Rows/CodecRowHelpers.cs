using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// What the codec rows share: the corpus as byte sources, the 8-bit check, a slot per input that keeps the last timed
// pass's output, and the checksum of that output.
internal static class CodecRowHelpers
{
    public static List<IByteSource> Sources(IReadOnlyList<byte[]> inputs)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        var sources = new List<IByteSource>(inputs.Count);
        foreach (byte[] input in inputs)
        {
            sources.Add(ByteSource.FromMemory(input));
        }

        return sources;
    }

    public static void RequireEightBit(CodecRegistry registry, IByteSource source, int index)
    {
        using PixelBuffer native = registry.DecodeToBuffer(source, target: null);
        if (native.Format.SampleType != SampleType.UInt8)
        {
            throw new InvalidDataException($"input {index}: only 8-bit samples are supported");
        }
    }

    // Replaces the slot's buffer with this pass's, so after the timed passes each slot holds the last one's output.
    public static void Keep(PixelBuffer?[] slots, int index, PixelBuffer buffer)
    {
        slots[index]?.Dispose();
        slots[index] = buffer;
    }

    // The checksum of the given buffers, each converted to RGBA 8-bit first when it is in another format.
    public static string ChecksumOf(IReadOnlyList<PixelBuffer?> buffers)
    {
        ArgumentNullException.ThrowIfNull(buffers);
        var rgba = new List<PixelBuffer>(buffers.Count);
        var converted = new List<PixelBuffer>();
        try
        {
            for (int i = 0; i < buffers.Count; i++)
            {
                PixelBuffer buffer = buffers[i] ?? throw new InvalidOperationException($"input {i} has no output to checksum");
                if (buffer.Format == PixelFormat.Rgba8)
                {
                    rgba.Add(buffer);
                    continue;
                }

                PixelBuffer copy = ToRgba8(buffer, i);
                converted.Add(copy);
                rgba.Add(copy);
            }

            return Checksum.Of(rgba);
        }
        finally
        {
            foreach (PixelBuffer buffer in converted)
            {
                buffer.Dispose();
            }
        }
    }

    // The checksum of what each encoded input decodes to; the extension is for a format the registry finds only by it.
    public static string DecodedChecksum(CodecRegistry registry, IReadOnlyList<IByteSource> sources, string? extensionHint = null)
    {
        var decoded = new List<PixelBuffer>(sources.Count);
        try
        {
            foreach (IByteSource source in sources)
            {
                decoded.Add(registry.DecodeToBuffer(source, target: PixelFormat.Rgba8, extensionHint: extensionHint));
            }

            return Checksum.Of(decoded);
        }
        finally
        {
            foreach (PixelBuffer buffer in decoded)
            {
                buffer.Dispose();
            }
        }
    }

    public static void DisposeAll<T>(IEnumerable<T?> items)
        where T : class, IDisposable
    {
        foreach (T? item in items)
        {
            item?.Dispose();
        }
    }

    private static PixelBuffer ToRgba8(PixelBuffer buffer, int index)
    {
        if (!PixelConverter.CanConvert(buffer.Format, PixelFormat.Rgba8))
        {
            throw new InvalidDataException($"input {index}: cannot checksum {buffer.Format}");
        }

        var copy = PixelBuffer.Allocate(buffer.Width, buffer.Height, PixelFormat.Rgba8);
        try
        {
            PixelConverter.ConvertRows(
                buffer.Format,
                buffer.GetPlane(0).Span,
                buffer.GetStride(0),
                PixelFormat.Rgba8,
                copy.GetPlane(0).Span,
                copy.GetStride(0),
                buffer.Width,
                buffer.Height
            );
            return copy;
        }
        catch
        {
            copy.Dispose();
            throw;
        }
    }
}

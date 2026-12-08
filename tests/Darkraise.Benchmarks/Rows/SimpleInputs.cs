using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

internal enum SimpleFormat
{
    Bmp,
    Tga,
    Pnm,
    Qoi,
}

// benchmark.simple holds each photograph as a BMP, a TGA, a PPM and a QOI, so each of its eight rows reads only the
// files of its own format, chosen by content as simple_bench chooses them.
internal static class SimpleInputs
{
    public static List<byte[]> Select(IReadOnlyList<byte[]> inputs, SimpleFormat format)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        List<byte[]> selected = [.. inputs.Where(input => FormatOf(input) == format)];
        if (selected.Count == 0)
        {
            throw new InvalidDataException($"no {Id(format)} input");
        }

        return selected;
    }

    // A BMP starts with BM, a QOI with qoif and a raw PPM with P6; a TGA has no signature, so it is every other file.
    internal static SimpleFormat FormatOf(byte[] input)
    {
        ReadOnlySpan<byte> head = input;
        if (head.StartsWith("qoif"u8))
        {
            return SimpleFormat.Qoi;
        }

        if (head.StartsWith("BM"u8))
        {
            return SimpleFormat.Bmp;
        }

        return head.StartsWith("P6"u8) ? SimpleFormat.Pnm : SimpleFormat.Tga;
    }

    // Every selected file decoded to Rgba8, as the native decoders deliver it; the checksum covers the last pass.
    public static RowResult Decode(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        SimpleFormat format,
        int warmup,
        int passes
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        string extension = Extension(format);
        List<IByteSource> sources = CodecRowHelpers.Sources(Select(inputs, format));
        var decoded = new PixelBuffer?[sources.Count];
        try
        {
            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < sources.Count; i++)
                    {
                        CodecRowHelpers.Keep(
                            decoded,
                            i,
                            registry.DecodeToBuffer(sources[i], target: PixelFormat.Rgba8, extensionHint: extension)
                        );
                    }
                }
            );
            return new RowResult(times, CodecRowHelpers.ChecksumOf(decoded), null);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(decoded);
            CodecRowHelpers.DisposeAll(sources);
        }
    }

    // Every selected file's pixels, decoded before the timed passes into the frame format the encoder stores without
    // a conversion, encoded with the row's options. The checksum covers what the last pass's files decode to, or their
    // bytes in input order when the row compares bytes.
    public static RowResult Encode(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        SimpleFormat format,
        EncoderOptions options,
        bool checksumBytes,
        int warmup,
        int passes
    )
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(options);
        string id = Id(format);
        string extension = Extension(format);
        PixelFormat frame = format is SimpleFormat.Bmp or SimpleFormat.Tga ? PixelFormat.Rgba8 : PixelFormat.Rgb8;
        List<byte[]> selected = Select(inputs, format);
        var buffers = new List<PixelBuffer>(selected.Count);
        var streams = new List<MemoryStream>(selected.Count);
        var encoded = new List<IByteSource>(selected.Count);
        try
        {
            foreach (byte[] input in selected)
            {
                using IByteSource source = ByteSource.FromMemory(input);
                buffers.Add(registry.DecodeToBuffer(source, target: frame, extensionHint: extension));
                streams.Add(new MemoryStream());
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < buffers.Count; i++)
                    {
                        streams[i].SetLength(0);
                        registry.Encode(id, [new EncodeFrame(buffers[i])], streams[i], options);
                    }
                }
            );

            long[] bytesOut = new long[streams.Count];
            var outputs = new List<ReadOnlyMemory<byte>>(streams.Count);
            for (int i = 0; i < streams.Count; i++)
            {
                bytesOut[i] = streams[i].Length;
                byte[] output = streams[i].ToArray();
                outputs.Add(output);
                encoded.Add(ByteSource.FromMemory(output));
            }

            string checksum = checksumBytes
                ? Checksum.OfBytes(outputs)
                : CodecRowHelpers.DecodedChecksum(registry, encoded, extension);
            return new RowResult(times, checksum, bytesOut);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(encoded);
            CodecRowHelpers.DisposeAll(streams);
            CodecRowHelpers.DisposeAll(buffers);
        }
    }

    private static string Id(SimpleFormat format) =>
        format switch
        {
            SimpleFormat.Bmp => "bmp",
            SimpleFormat.Tga => "tga",
            SimpleFormat.Pnm => "pnm",
            _ => "qoi",
        };

    // The registry finds a TGA only by its extension.
    private static string Extension(SimpleFormat format) => format == SimpleFormat.Pnm ? ".ppm" : "." + Id(format);
}

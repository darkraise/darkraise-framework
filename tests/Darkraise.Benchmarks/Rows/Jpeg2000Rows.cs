using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg2000;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// The first `photos` of benchmark.png's photographs (RGB 8-bit, in the order run.py passes them) as JP2 files, against
// jpeg2000_bench's OpenJPEG at the same settings on one thread. jpeg2000.encode.lossless times Jpeg2000Codec with its
// default options, one call per photograph, and checksums the last pass's files. The decode rows encode the same
// photographs before the timing, losslessly or at the ratio of the options, and time decoding those files to RGBA 8-bit:
// each side decodes its own encoder's files, so the pixels agree across the sides only where the files are lossless.
internal static class Jpeg2000Rows
{
    public const string DecodeLosslessId = "jpeg2000.decode.lossless";
    public const string DecodeLossyId = "jpeg2000.decode.lossy";
    public const string EncodeLosslessId = "jpeg2000.encode.lossless";

    public static RowResult Encode(CodecRegistry registry, IReadOnlyList<byte[]> inputs, string options, int warmup, int passes)
    {
        (Jpeg2000EncoderOptions encoderOptions, int photos) = Options(options, lossy: false);
        List<PixelBuffer> buffers = Photographs(registry, inputs, photos);
        List<MemoryStream> streams = [.. buffers.Select(_ => new MemoryStream())];
        try
        {
            var codec = new Jpeg2000Codec();
            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    for (int i = 0; i < buffers.Count; i++)
                    {
                        streams[i].SetLength(0);
                        codec.Encode([new EncodeFrame(buffers[i])], streams[i], encoderOptions, CancellationToken.None);
                    }
                }
            );
            List<ReadOnlyMemory<byte>> files =
            [
                .. streams.Select(s => new ReadOnlyMemory<byte>(s.GetBuffer(), 0, (int)s.Length)),
            ];
            return new RowResult(times, Checksum.OfBytes(files), [.. streams.Select(s => s.Length)]);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(streams);
            CodecRowHelpers.DisposeAll(buffers);
        }
    }

    public static RowResult Decode(
        CodecRegistry registry,
        IReadOnlyList<byte[]> inputs,
        string options,
        bool lossy,
        int warmup,
        int passes
    )
    {
        (Jpeg2000EncoderOptions encoderOptions, int photos) = Options(options, lossy);
        List<PixelBuffer> buffers = Photographs(registry, inputs, photos);
        var files = new List<IByteSource>(buffers.Count);
        var decoded = new List<PixelBuffer>(buffers.Count);
        try
        {
            var codec = new Jpeg2000Codec();
            foreach (PixelBuffer buffer in buffers)
            {
                using var stream = new MemoryStream();
                codec.Encode([new EncodeFrame(buffer)], stream, encoderOptions, CancellationToken.None);
                files.Add(ByteSource.FromMemory(stream.ToArray()));
            }

            double[] times = BenchProtocol.Time(
                warmup,
                passes,
                () =>
                {
                    CodecRowHelpers.DisposeAll(decoded);
                    decoded.Clear();
                    foreach (IByteSource file in files)
                        decoded.Add(registry.DecodeToBuffer(file, target: PixelFormat.Rgba8));
                }
            );
            return new RowResult(times, Checksum.Of(decoded), null);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(decoded);
            CodecRowHelpers.DisposeAll(files);
            CodecRowHelpers.DisposeAll(buffers);
        }
    }

    private static List<PixelBuffer> Photographs(CodecRegistry registry, IReadOnlyList<byte[]> inputs, int photos)
    {
        ArgumentNullException.ThrowIfNull(registry);
        ArgumentNullException.ThrowIfNull(inputs);
        if (inputs.Count < photos)
            throw new BenchUsageException($"a JPEG 2000 row encodes {photos} photographs and was given {inputs.Count} inputs");
        List<IByteSource> sources = CodecRowHelpers.Sources([.. inputs.Take(photos)]);
        var buffers = new List<PixelBuffer>(photos);
        try
        {
            for (int i = 0; i < sources.Count; i++)
            {
                CodecRowHelpers.RequireEightBit(registry, sources[i], i);
                buffers.Add(registry.DecodeToBuffer(sources[i], target: PixelFormat.Rgb8));
            }
            return buffers;
        }
        catch
        {
            CodecRowHelpers.DisposeAll(buffers);
            throw;
        }
        finally
        {
            CodecRowHelpers.DisposeAll(sources);
        }
    }

    // rows.json gives a lossless row {"photos": n} and the lossy one {"photos": n, "ratio": r}, which jpeg2000_bench
    // reads too.
    internal static (Jpeg2000EncoderOptions Options, int Photos) Options(string options, bool lossy)
    {
        using JsonDocument document = JsonDocument.Parse(options);
        JsonElement root = document.RootElement;
        int ratio = 0;
        if (
            root.ValueKind != JsonValueKind.Object
            || root.EnumerateObject().Count() != (lossy ? 2 : 1)
            || !root.TryGetProperty("photos", out JsonElement photos)
            || !photos.TryGetInt32(out int n)
            || n < 1
            || (lossy && (!root.TryGetProperty("ratio", out JsonElement given) || !given.TryGetInt32(out ratio) || ratio < 2))
        )
        {
            throw new BenchUsageException(
                lossy
                    ? "a lossy JPEG 2000 row takes the options {\"photos\": 1 or more, \"ratio\": 2 or more}"
                    : "a lossless JPEG 2000 row takes the options {\"photos\": 1 or more}"
            );
        }

        return (lossy ? new Jpeg2000EncoderOptions { CompressionRatios = [ratio] } : new Jpeg2000EncoderOptions(), n);
    }
}

using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Every input DNG from its bytes to linear camera-space rows, against LibRaw's unpacking and AHD interpolation. The rows are
// not LibRaw's (they are cropped, and the balance is divided out), so each side checksums its own.
internal static class RawDecodeRow
{
    public const string Id = "raw.dng-ahd";

    public static RowResult Run(IReadOnlyList<byte[]> inputs, int warmup, int passes)
    {
        List<IByteSource> sources = CodecRowHelpers.Sources(inputs);
        try
        {
            double[] times = BenchProtocol.Time(warmup, passes, () => sources.ForEach(source => Decode(source, new Discard())));
            using var hash = new Hash();
            sources.ForEach(source => Decode(source, hash));
            return new RowResult(times, hash.Text, null);
        }
        finally
        {
            CodecRowHelpers.DisposeAll(sources);
        }
    }

    private static void Decode(IByteSource source, IPixelSink sink) =>
        new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, sink);

    private sealed class Discard : IPixelSink
    {
        public void Begin(ImageHeader header) { }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) { }
    }

    private sealed class Hash : IPixelSink, IDisposable
    {
        private readonly IncrementalHash _hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        private int _rowBytes;

        public string Text => Convert.ToHexStringLower(_hash.GetCurrentHash().AsSpan(0, 8));

        public void Begin(ImageHeader header) => _rowBytes = header.Format.MinStride(0, header.Size.Width);

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            for (int row = 0; row < rowCount; row++)
                _hash.AppendData(rows.Slice(row * stride, _rowBytes));
        }

        public void Dispose() => _hash.Dispose();
    }
}

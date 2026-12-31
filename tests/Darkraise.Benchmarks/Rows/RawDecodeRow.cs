using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// Every input of a kind from its bytes to linear camera-space rows, against LibRaw's unpacking and interpolation. The rows
// are not LibRaw's (they are cropped, and the balance is divided out), so each side checksums its own.
internal static class RawDecodeRow
{
    public const string Id = "raw.dng-ahd";
    public const string Cr3Id = "raw.cr3";
    public const string RafId = "raw.raf";
    public const string NefId = "raw.nef";

    // Without a kind, every input.
    public static RowResult Run(IReadOnlyList<byte[]> inputs, RawInputKind? kind, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        if (kind is not null)
            inputs = Select(inputs, kind.Value);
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

    private static List<byte[]> Select(IReadOnlyList<byte[]> inputs, RawInputKind kind)
    {
        List<byte[]> selected = [.. inputs.Where(input => KindOf(input) == kind)];
        return selected.Count > 0 ? selected : throw new InvalidDataException($"no {kind.ToString().ToUpperInvariant()} input");
    }

    // The TIFF files of the corpus are Nikon's.
    private static RawInputKind KindOf(ReadOnlySpan<byte> file) =>
        file.StartsWith("FUJIFILM"u8) ? RawInputKind.Raf
        : file.Length > 12 && file[4..12].SequenceEqual("ftypcrx "u8) ? RawInputKind.Cr3
        : file.StartsWith("MM\0*"u8) || file.StartsWith("II*\0"u8) ? RawInputKind.Nef
        : throw new InvalidDataException("input is no CR3, RAF or NEF file");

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

internal enum RawInputKind
{
    Cr3,
    Raf,
    Nef,
}

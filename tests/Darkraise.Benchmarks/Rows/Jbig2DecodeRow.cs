using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.IO;

namespace Darkraise.Benchmarks;

// The JBIG2 rows each read one coding of benchmark.jbig2's pages, as pdfium_jbig2_bench does, and decode them to the
// Gray8 the codec and PDFium both give.
internal static class Jbig2DecodeRow
{
    public const string GenericId = "jbig2.generic";
    public const string SymbolId = "jbig2.symbol";
    public const string MmrId = "jbig2.mmr";

    public static RowResult Run(CodecRegistry registry, IReadOnlyList<byte[]> inputs, Jbig2InputKind kind, int warmup, int passes)
    {
        ArgumentNullException.ThrowIfNull(registry);
        List<IByteSource> sources = CodecRowHelpers.Sources(Jbig2Inputs.Select(inputs, kind));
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
                        CodecRowHelpers.Keep(decoded, i, registry.DecodeToBuffer(sources[i], target: null));
                    }
                }
            );
            return new RowResult(times, CodecRowHelpers.ChecksumOf(decoded), null);
        }
        finally
        {
            foreach (PixelBuffer? buffer in decoded)
            {
                buffer?.Dispose();
            }

            CodecRowHelpers.DisposeAll(sources);
        }
    }
}

internal enum Jbig2InputKind
{
    Generic,
    Symbol,
    Mmr,
    Other,
}

internal static class Jbig2Inputs
{
    private const int FileHeader = 13;
    private const int RegionHeader = 17;

    // Immediate regions; the type one higher says lossless.
    private const int TextRegion = 6;
    private const int GenericRegion = 38;

    public static List<byte[]> Select(IReadOnlyList<byte[]> inputs, Jbig2InputKind kind)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        List<byte[]> selected = [.. inputs.Where(input => KindOf(input) == kind)];
        if (selected.Count == 0)
        {
            throw new InvalidDataException($"no {kind.ToString().ToLowerInvariant()} JBIG2 input");
        }

        return selected;
    }

    // The coding of a sequential file by its first text or generic region segment.
    internal static Jbig2InputKind KindOf(byte[] input)
    {
        ReadOnlySpan<byte> file = input;
        if (file.Length < FileHeader || !file[..9].SequenceEqual((ReadOnlySpan<byte>)[0x97, 0x4A, 0x42, 0x32, 13, 10, 26, 10, 1]))
        {
            throw new InvalidDataException("input is not a sequential JBIG2 file with a page count");
        }

        ReadOnlySpan<byte> rest = file[FileHeader..];
        while (rest.Length >= 11)
        {
            int type = rest[4] & 0x3F;
            int references = rest[5] >> 5;
            if (BinaryPrimitives.ReadUInt32BigEndian(rest) > 256 || (rest[4] & 0x40) != 0 || references > 4)
            {
                throw new InvalidDataException("a JBIG2 segment header is not supported");
            }

            int start = 7 + references;
            if (rest.Length < start + 4)
            {
                break;
            }

            uint length = BinaryPrimitives.ReadUInt32BigEndian(rest[start..]);
            ReadOnlySpan<byte> data = rest[(start + 4)..];
            if (length > data.Length)
            {
                break;
            }

            data = data[..(int)length];
            if ((type & ~1) == TextRegion)
            {
                return Jbig2InputKind.Symbol;
            }

            if ((type & ~1) == GenericRegion && data.Length > RegionHeader)
            {
                return (data[RegionHeader] & 1) != 0 ? Jbig2InputKind.Mmr : Jbig2InputKind.Generic;
            }

            rest = rest[(start + 4 + (int)length)..];
        }

        return Jbig2InputKind.Other;
    }
}

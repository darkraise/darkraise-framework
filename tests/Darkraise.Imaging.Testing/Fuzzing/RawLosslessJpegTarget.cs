using System.Buffers;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Compression;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing.Fuzzing;

/// <summary>
/// The <c>raw-lossless-jpeg</c> target: a selector byte, then a lossless JPEG stream as camera raws store it.
/// <c>selector % 2</c> gives a difference of category 16 its own 16 bits, as DNG 1.0 files have it; <c>(selector / 2) % 2</c>
/// lends the reader its buffers, as a decode of tiles does. Every row is read into a span that ends where the row must.
/// Fails the run, beside an exception that is no typed refusal: a reader whose shape contradicts itself or passes the most
/// samples it was given, and a second reading of the stream that gives other samples or another end.
/// </summary>
/// <remarks>
/// Every sample takes at least one bit, so <see cref="MaxDataBytes"/> bounds a run's samples at 8,388,608 and
/// <see cref="MaxSamples"/> refuses nothing that could be read. The figures:
/// <list type="bullet">
/// <item><c>MaxRequest</c>, 1 MiB: the row above, at most 65,535 units of six samples of two bytes, 786,420 bytes.</item>
/// <item><c>IdentifyBudget</c> equals <c>BufferBudget</c>, 2 MiB: two readings, each with the row above and a window of
/// 64 KiB; there is no identify phase.</item>
/// <item><c>HeapCeiling</c>, 1.5 GiB: a Huffman table takes 17 bytes of the stream and 8.5 KB for its lookup, so the 61,000
/// tables that fit into the data ask for 1.05 GB in two readings, of which four at a time are held.</item>
/// </list>
/// Measured in Release on 2026-12-23: <c>seeds/fuzz-worst.ljpeg</c>, four million samples of one bit, was read twice in
/// 0.1 s, and the most tables took 0.1 s and 1,046,939,216 bytes of the heap.
/// </remarks>
public static class RawLosslessJpegTarget
{
    /// <summary>libfuzzer-dotnet's input ceiling: more data returns before the reader.</summary>
    public const int MaxDataBytes = 1_048_576;

    /// <summary>The most samples the reader is told that its caller can use.</summary>
    public const long MaxSamples = 16_777_216;

    internal static FuzzBudgets Budgets { get; } =
        new(MaxRequest: 1_048_576, IdentifyBudget: 2_097_152, BufferBudget: 2_097_152, HeapCeiling: 1_610_612_736);

    // Declared after Budgets: static properties initialize in text order.
    public static FuzzTarget Target { get; } =
        new(
            "raw-lossless-jpeg",
            ["Darkraise.Imaging.Formats.Raw"],
            [
                "src/Darkraise/Imaging/Formats/Raw/Compression/LosslessJpegReader.cs",
                "src/Darkraise/Imaging/Formats/Raw/Compression/LosslessJpegTable.cs",
                "src/Darkraise/Imaging/Formats/Raw/RawDecodeContext.cs",
                "src/Darkraise/Imaging/Codecs/CodecBuffers.cs",
                "src/Darkraise/Imaging/Codecs/DecodeLimits.cs",
                "src/Darkraise/IO/AllocationHook.cs",
                "src/Darkraise/IO/ByteSource.cs",
                "src/Darkraise/IO/IByteSource.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/RawLosslessJpegTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzTarget.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzOracle.cs",
                "tests/Darkraise.Imaging.Testing/Fuzzing/FuzzVerdict.cs",
            ],
            Budgets,
            "raw-lossless-jpeg.dict",
            false,
            Run,
            static error => error is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException
        );

    private static void Run(ReadOnlyMemory<byte> input, FuzzContext context)
    {
        if (input.IsEmpty || input.Length - 1 > MaxDataBytes)
            return;
        byte selector = input.Span[0];
        bool category16HasBits = (selector & 1) != 0;
        bool lent = (selector & 2) != 0;
        var decode = new RawDecodeContext(DecodeLimits.Default, 1, context.CancellationToken);
        using IByteSource source = ByteSource.FromMemory(input);

        (ulong Hash, Exception? End) first = Read(source, category16HasBits, lent, decode);
        (ulong Hash, Exception? End) second = Read(source, category16HasBits, !lent, decode);
        if (first.Hash != second.Hash || first.End?.Message != second.End?.Message)
        {
            throw new InvalidOperationException(
                $"Two readings differ: {first.Hash:X16} and '{first.End?.Message}', {second.Hash:X16} and '{second.End?.Message}'."
            );
        }

        if (first.End is { } end)
            throw end;
    }

    // Lent buffers are as long as those of a decode of tiles, which takes only rows as long as its own.
    private static (ulong Hash, Exception? End) Read(
        IByteSource source,
        bool category16HasBits,
        bool lent,
        RawDecodeContext context
    )
    {
        const int LongestRow = 65_535 * 6;
        byte[]? window = lent ? CodecBuffers.Rent(LosslessJpegReader.WindowBytes) : null;
        byte[]? above = lent ? CodecBuffers.Rent(LongestRow * sizeof(ushort)) : null;
        ushort[] row = ArrayPool<ushort>.Shared.Rent(LongestRow);
        ulong hash = 14695981039346656037;
        try
        {
            using LosslessJpegReader? reader = LosslessJpegReader.TryOpen(
                source,
                1,
                source.Length - 1,
                MaxSamples,
                category16HasBits,
                context,
                window,
                above
            );
            if (reader is null)
                return (hash, null);

            CheckShape(reader);
            Span<ushort> samples = row.AsSpan(0, reader.Width * reader.SamplesPerUnit);
            for (int y = 0; y < reader.Height; y++)
            {
                reader.ReadRow(samples);
                foreach (ushort sample in samples)
                    hash = (hash ^ sample) * 1099511628211;
            }

            return (hash, null);
        }
        catch (FileFormatException exception)
        {
            return (hash, exception);
        }
        finally
        {
            ArrayPool<ushort>.Shared.Return(row);
            if (above is not null)
                CodecBuffers.Return(above);
            if (window is not null)
                CodecBuffers.Return(window);
        }
    }

    private static void CheckShape(LosslessJpegReader reader)
    {
        long samples = (long)reader.Width * reader.Height * reader.SamplesPerUnit;
        if (
            reader is not { Width: > 0, Height: > 0, SamplesPerUnit: >= 1 and <= 6, LumaSamples: 1 or 2 or 4 }
            || reader.Precision is < 1 or > 16
            || samples > MaxSamples
        )
        {
            throw new InvalidOperationException(
                $"A frame of {reader.Width}x{reader.Height} units of {reader.SamplesPerUnit} samples, {reader.LumaSamples} of the first component, {reader.Precision} bits each."
            );
        }
    }
}

using System.Runtime.ExceptionServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.GoPro;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Compression;

/// <summary>Decompresses strips and tiles into a frame.</summary>
internal static class RawSegments
{
    // What a codec may need beside its pixels for each of them, coefficients and planes of floats. Only a guess at how many
    // workers the memory feeds: a codec that needs more gets it from fewer of them.
    private const int CodecBytesPerSample = 64;

    private const int Vc5 = 9;

    // Equal tiles may be stored once. But each segment starts with headers, which take a codec far longer than samples do: a
    // small file could have the same ones read tens of thousands of times.
    private const long MostSharedBytes = 16L << 20;

    /// <summary>
    /// Writes every sample of <paramref name="frame"/> in the file's own depth, so that <see cref="RawLevels"/> applies to it:
    /// integers of up to 16 bits as stored, deeper ones as the nearest floats
    /// (<see cref="RawSegmentLayout.IntegersAsFloats"/>). JPEG and JPEG XL samples, which their codecs widen to 16 bits, are
    /// brought back to 0 to 2^bits - 1, rounded to nearest, where bits is the depth of the file or of the stream, whichever is
    /// larger: a stream deeper than the file says holds the file's numbers as they are.
    /// Segments may be decoded at once, up to the context's workers; neither the frame nor a refusal depends on it.
    /// </summary>
    /// <param name="source">The file; read from several threads.</param>
    /// <param name="layout">How the segments are stored.</param>
    /// <param name="frame">The frame, float when the layout's samples are floats or integers over 16 bits.</param>
    /// <param name="context">
    /// Limits: every byte read counts against MaxInputBytes, also when segments overlap, and shared JPEG tables with each
    /// segment. Segments that share more than 16 MB, those tables included, are refused.
    /// </param>
    /// <exception cref="FileFormatException">
    /// A segment is damaged, cut short, or holds fewer samples than the layout, or a JPEG XL stream holds samples of another
    /// type than the file's: integers of up to 8 bits, integers of more, or floats. Damage inside a DCT JPEG stream that its
    /// codec recovers from is no failure.
    /// </exception>
    public static void Decode(IByteSource source, RawSegmentLayout layout, RawFrame frame, RawDecodeContext context)
    {
        if (layout.IntegersAsFloats && !frame.IsFloat)
            throw new UnsupportedFormatException($"Integers of {layout.BitsPerSample} bits need a frame of floats.");
        Check(source, layout, frame.Width, frame.Height, frame.IsFloat && !layout.IntegersAsFloats, context.Limits);
        if (layout.Compression == Vc5)
        {
            Vc5Decoder.Decode(source, layout.Offsets[0], layout.ByteCounts[0], MosaicOf(frame), frame, context);
            return;
        }

        int segments = (int)SegmentCount(layout, frame.Width, frame.Height);
        long held = RawSegmentDecoder.HeldBytes(layout, frame);
        long free = FreeBytes(frame, held, context.Limits);
        byte[]? jpegStart = null;
        if (JpegTables(layout) is { Length: > 0 } tables)
        {
            jpegStart = SharedTablesSource.Start(tables, free - held, context.CancellationToken);
            free -= jpegStart?.Length ?? 0;
        }

        CheckShared(source, layout, segments, jpegStart?.Length ?? 0);

        var decoders = new RawSegmentDecoder[Workers(layout, frame, held, free, Math.Min(context.Workers, segments))];
        int ready = 0;
        try
        {
            for (; ready < decoders.Length; ready++)
                decoders[ready] = new RawSegmentDecoder(source, layout, frame, context, jpegStart);

            // A segment refused for its worker's share of the memory may fit into a larger one, up to what a single worker
            // has. So the refusal, like the picture, is the one that decoding segment after segment gives.
            int first = 0;
            while (Run(decoders, ready, first, segments, free / ready - held, context.CancellationToken) is var (segment, reason))
            {
                if (ready == 1 || reason.SourceException is not ImageLimitExceededException)
                    reason.Throw();
                first = segment;
                for (int fewer = ready / 2; ready > fewer; )
                    decoders[--ready].Dispose();
            }
        }
        finally
        {
            for (int i = 0; i < ready; i++)
                decoders[i].Dispose();
        }
    }

    /// <summary>
    /// What <see cref="Decode"/> refuses before it reads a sample, but for its own memory: callable before a frame is rented,
    /// since a small file can declare a picture of any size.
    /// </summary>
    /// <param name="source">The file.</param>
    /// <param name="layout">How the segments are stored.</param>
    /// <param name="width">The width of the stored picture.</param>
    /// <param name="height">The height of the stored picture.</param>
    /// <param name="isFloat">Whether the file's samples are floating-point.</param>
    /// <param name="limits">MaxInputBytes counts here.</param>
    /// <exception cref="UnsupportedFormatException">
    /// The compression, or its predictor or depth, is not read, or <see cref="RawSegmentLayout.IntegersAsFloats"/> does not fit
    /// the samples.
    /// </exception>
    /// <exception cref="MalformedFileException">A segment is not whole blocks, is missing, or is not in the file.</exception>
    /// <exception cref="ImageLimitExceededException">The segments pass a limit.</exception>
    public static void Check(
        IByteSource source,
        RawSegmentLayout layout,
        int width,
        int height,
        bool isFloat,
        DecodeLimits limits
    )
    {
        CheckForm(layout, isFloat);
        if (layout.Compression == Vc5 && !IsWholePicture(layout, width, height))
        {
            throw new UnsupportedFormatException(
                $"Raw samples of TIFF compression {Vc5} are read from one segment that is the whole picture, not from segments of {layout.SegmentWidth}x{layout.SegmentHeight}."
            );
        }

        CheckSegments(source, layout, width, height, limits);
    }

    /// <summary>How many parts of <paramref name="size"/> cover <paramref name="length"/>.</summary>
    public static long Count(long length, long size) => (length + size - 1) / size;

    private static long SegmentCount(RawSegmentLayout layout, int width, int height) =>
        Count(width, layout.SegmentWidth) * Count(height, layout.SegmentHeight);

    private static void CheckForm(RawSegmentLayout layout, bool isFloat)
    {
        int bits = layout.BitsPerSample;
        bool known = layout.Compression switch
        {
            1 => true,
            52546 => isFloat || bits <= 16,
            7 or Vc5 or 34892 => !isFloat && bits <= 16,
            8 or 32946 => layout.Predictor switch
            {
                1 => true,
                2 or 34892 or 34893 => bits is 8 or 16 or 32,
                _ => isFloat,
            },
            _ => throw new UnsupportedFormatException($"Raw samples of TIFF compression {layout.Compression} are not read."),
        };
        if (!known)
        {
            throw new UnsupportedFormatException(
                $"{(isFloat ? "Floating-point" : "Integer")} samples of {bits} bits with TIFF compression {layout.Compression} and predictor {layout.Predictor} are not read."
            );
        }

        if (layout.IntegersAsFloats != (!isFloat && bits > 16))
        {
            throw new UnsupportedFormatException(
                $"Integers over 16 bits, and no other samples, are read as floats; the layout says {layout.IntegersAsFloats} for {(isFloat ? "floats" : "integers")} of {bits} bits."
            );
        }

        if (layout.SegmentWidth % layout.BlockColumns != 0 || layout.SegmentHeight % layout.BlockRows != 0)
        {
            throw new MalformedFileException(
                $"Segments of {layout.SegmentWidth}x{layout.SegmentHeight} are not whole blocks of {layout.BlockColumns}x{layout.BlockRows}."
            );
        }
    }

    private static bool IsWholePicture(RawSegmentLayout layout, int width, int height) =>
        layout.SegmentWidth >= width
        && layout.SegmentHeight >= height
        && layout is { RowInterleave: 1, ColumnInterleave: 1, BlockRows: 1, BlockColumns: 1 };

    // The pattern from the frame's corner; the facts count it from the active area's.
    private static RawMosaic MosaicOf(RawFrame frame)
    {
        if (frame is not { Channels: 1, Facts: { Mosaic: { } mosaic, ActiveArea: var active } })
            throw new UnsupportedFormatException(
                $"Raw samples of TIFF compression {Vc5} are read for a colour filter array only."
            );

        byte[] colors = new byte[mosaic.Colors.Length];
        for (int i = 0; i < colors.Length; i++)
            colors[i] = (byte)mosaic.ColorAt(i % mosaic.Columns - active.X, i / mosaic.Columns - active.Y);
        return mosaic with { Colors = colors };
    }

    private static byte[] JpegTables(RawSegmentLayout layout) =>
        layout.Compression is 7 or 34892 && layout.JpegTables is { } tables ? tables : [];

    // Every segment lies in the file; together they hold no more than a decode may read.
    private static void CheckSegments(IByteSource source, RawSegmentLayout layout, int width, int height, DecodeLimits limits)
    {
        // A tile may reach past the picture and so past the limits of its size; what its rows take is checked with the memory.
        // This only keeps the products below in range.
        if ((long)layout.SegmentWidth * layout.SegmentHeight > long.MaxValue / 1024)
        {
            throw new ImageLimitExceededException(
                $"The segments of the raw picture are {layout.SegmentWidth}x{layout.SegmentHeight}."
            );
        }

        long count = SegmentCount(layout, width, height);
        if (layout.Offsets.Length < count || layout.ByteCounts.Length < count)
        {
            throw new MalformedFileException(
                $"The raw picture takes {count} segments; the file has {layout.Offsets.Length} offsets and {layout.ByteCounts.Length} sizes."
            );
        }

        // A codec reads the shared tables again in front of each segment.
        int tables = JpegTables(layout).Length;
        long left = limits.MaxInputBytes;
        for (int i = 0; i < count; i++)
        {
            long offset = layout.Offsets[i];
            long bytes = layout.ByteCounts[i];
            if (offset < 0 || bytes <= 0 || offset > source.Length || bytes > source.Length - offset)
            {
                throw new MalformedFileException(
                    $"Segment {i} of the raw picture, {bytes} bytes at {offset}, is not in the file of {source.Length} bytes."
                );
            }

            left -= tables;
            if (bytes > left)
            {
                throw new ImageLimitExceededException(
                    $"The raw picture's segments hold more than the {limits.MaxInputBytes} bytes a decode may read."
                );
            }

            left -= bytes;
        }
    }

    private static void CheckShared(IByteSource source, RawSegmentLayout layout, int segments, int tables)
    {
        long read = 0;
        for (int i = 0; i < segments; i++)
            read += tables + layout.ByteCounts[i];
        if (read - source.Length > MostSharedBytes)
        {
            throw new ImageLimitExceededException(
                $"The raw picture's {segments} segments share their bytes: {read} would be read of a file of {source.Length}."
            );
        }
    }

    // What the workers share.
    private static long FreeBytes(RawFrame frame, long held, DecodeLimits limits)
    {
        long free = limits.MaxDecompressedBytes - (long)frame.Width * frame.Height * frame.Channels * (frame.IsFloat ? 4 : 2);
        return held <= free
            ? free
            : throw new ImageLimitExceededException(
                $"Decompressing the raw picture takes {held} bytes beside it; the limit leaves {Math.Max(free, 0)}."
            );
    }

    private static int Workers(RawSegmentLayout layout, RawFrame frame, long held, long free, int most)
    {
        long each = held;
        if (layout.Compression is 34892 or 52546)
            each += (long)layout.SegmentWidth * layout.SegmentHeight * frame.Channels * CodecBytesPerSample;
        return (int)Math.Clamp(free / each, 1, most);
    }

    // Decodes the segments from the first one given on, and gives back the one that failed, if any. They are handed out in
    // order, and a worker decodes every one it has taken: so when one fails, all before it are decoded or have failed too,
    // and the first of the failures is the same whatever the number of workers.
    private static (int Segment, ExceptionDispatchInfo Reason)? Run(
        RawSegmentDecoder[] decoders,
        int workers,
        int first,
        int segments,
        long codecBytes,
        CancellationToken cancellationToken
    )
    {
        int next = first - 1;
        int failedAt = int.MaxValue;
        ExceptionDispatchInfo? failure = null;
        var gate = new Lock();

        void Work(int worker)
        {
            while (Volatile.Read(ref failedAt) == int.MaxValue)
            {
                int segment = Interlocked.Increment(ref next);
                if (segment >= segments)
                    return;
                try
                {
                    decoders[worker].Decode(segment, codecBytes);
                }
                catch (Exception e)
                {
                    lock (gate)
                    {
                        if (segment < failedAt)
                        {
                            failure = ExceptionDispatchInfo.Capture(e);
                            Volatile.Write(ref failedAt, segment);
                        }
                    }
                }
            }
        }

        if (workers == 1)
            Work(0);
        else
            Parallel.For(0, workers, new ParallelOptions { MaxDegreeOfParallelism = workers }, Work);
        cancellationToken.ThrowIfCancellationRequested();
        return failure is null ? null : (failedAt, failure);
    }
}

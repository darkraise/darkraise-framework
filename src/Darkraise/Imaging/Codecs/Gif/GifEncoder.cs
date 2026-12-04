using System.Buffers;
using System.Numerics;
using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>
/// Writes a GIF in <see cref="GifPaletteMode.Local"/> mode (spec §5): each frame cropped to the pixels that changed,
/// with one frame of lookahead so a frame whose next frame clears a pixel is written with disposal 2.
/// </summary>
internal static class GifEncoder
{
    public static void Encode(IEnumerable<EncodeFrame> frames, Stream output, GifEncoderOptions options, CancellationToken ct)
    {
        using IEnumerator<EncodeFrame> pulled = frames.GetEnumerator();
        if (!pulled.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        EncodeFrame first = pulled.Current;
        int width = first.Buffer.Width,
            height = first.Buffer.Height;
        if (width > ushort.MaxValue || height > ushort.MaxValue)
            throw new ArgumentException("A GIF side must be 1 to 65,535 pixels.", nameof(frames));
        int pixelCount = width * height;

        // Owned copies of T(k-1) as the decoder holds it (all transparent after a disposal 2), T(k) and T(k+1): the
        // caller may reuse a buffer once the next frame is pulled.
        uint[] previousArray = ArrayPool<uint>.Shared.Rent(pixelCount),
            currentArray = ArrayPool<uint>.Shared.Rent(pixelCount),
            nextArray = ArrayPool<uint>.Shared.Rent(pixelCount);
        uint[] currentOwned = currentArray,
            nextOwned = nextArray;
        try
        {
            Span<uint> previous = previousArray.AsSpan(0, pixelCount);
            int delay = Pull(first, width, height, currentArray.AsSpan(0, pixelCount), ct);
            WriteHeader(output, width, height, options.LoopCount);
            previous.Clear();
            bool firstHasTransparent = currentArray.AsSpan(0, pixelCount).Contains(0u);

            for (int k = 0; ; k++)
            {
                Span<uint> current = currentArray.AsSpan(0, pixelCount),
                    next = nextArray.AsSpan(0, pixelCount);
                bool more = pulled.MoveNext();
                int nextDelay = more ? Pull(pulled.Current, width, height, next, ct) : 0;
                FrameKind kind =
                    k == 0 && !more ? FrameKind.Still
                    : more && GifFrameDiff.NeedsClearing(current, next) ? FrameKind.Clearing
                    : !more && firstHasTransparent ? FrameKind.LoopRestart
                    : FrameKind.Plain;
                int disposal = WriteFrame(output, k, kind, previous, current, width, height, delay, options, ct);
                if (!more)
                    break;
                if (disposal == 2)
                    previous.Clear();
                else
                    current.CopyTo(previous);
                (currentArray, nextArray) = (nextArray, currentArray);
                delay = nextDelay;
            }
            output.WriteByte(0x3B);
        }
        finally
        {
            ArrayPool<uint>.Shared.Return(previousArray);
            ArrayPool<uint>.Shared.Return(currentOwned);
            ArrayPool<uint>.Shared.Return(nextOwned);
        }
    }

    private enum FrameKind
    {
        Still,
        Plain,
        Clearing,
        LoopRestart,
    }

    // Validates a pulled frame and thresholds it into an owned copy; returns its delay in centiseconds.
    private static int Pull(EncodeFrame frames, int width, int height, Span<uint> into, CancellationToken ct)
    {
        PixelBuffer buffer = frames.Buffer;
        bool bgra = buffer.Format == PixelFormat.Bgra8;
        if (!bgra && buffer.Format != PixelFormat.Rgba8)
            throw new ArgumentException($"GIF encodes Bgra8 or Rgba8, not {buffer.Format}.", nameof(frames));
        if (buffer.Width != width || buffer.Height != height)
            throw new ArgumentException(
                $"Every frame must be {width}x{height}, not {buffer.Width}x{buffer.Height}.",
                nameof(frames)
            );
        long centiseconds = frames.Delay.Ticks / (TimeSpan.TicksPerMillisecond * 10);
        if (centiseconds is < 0 or > ushort.MaxValue)
            throw new ArgumentException($"A GIF frame delay must be 0 to {ushort.MaxValue} centiseconds.", nameof(frames));
        int red = bgra ? 2 : 0,
            blue = bgra ? 0 : 2;
        for (int y = 0; y < height; y++)
        {
            if (y % 256 == 0)
                GifCheckpoints.Check(GifCheckpoint.EncodeRows, y, ct);
            ReadOnlySpan<byte> row = buffer.GetRow(0, y);
            Span<uint> target = into.Slice(y * width, width);
            for (int x = 0; x < width; x++)
            {
                int o = x * 4;
                target[x] =
                    row[o + 3] >= 128 ? 0xFF00_0000u | ((uint)row[o + red] << 16) | ((uint)row[o + 1] << 8) | row[o + blue] : 0;
            }
        }
        return (int)centiseconds;
    }

    // Decision 8: LoopCount counts plays, 0 forever; the NETSCAPE2.0 field counts repeats after the first play, 0
    // forever, so 1 play writes no block and k >= 2 plays write k - 1.
    private static void WriteHeader(Stream output, int width, int height, int loopCount)
    {
        output.Write("GIF89a"u8);
        WriteU16(output, width);
        WriteU16(output, height);
        // No global table; the 0x70 marks 8-bit source colour depth.
        output.Write([0x70, 0, 0]);
        if (loopCount != 1)
        {
            int repeats = loopCount == 0 ? 0 : loopCount - 1;
            output.Write([0x21, 0xFF, 11]);
            output.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            output.Write([3, 1, (byte)repeats, (byte)(repeats >> 8), 0]);
        }
    }

    private readonly record struct Plan(GifRegion Region, bool SkipUnchanged, int Disposal);

    // Picks the frame's region, skipping and disposal by spec §5 and writes it; returns the disposal written.
    private static int WriteFrame(
        Stream output,
        int index,
        FrameKind kind,
        ReadOnlySpan<uint> previous,
        ReadOnlySpan<uint> frame,
        int width,
        int height,
        int delay,
        GifEncoderOptions options,
        CancellationToken ct
    )
    {
        var screen = new GifRegion(0, 0, width, height);
        Plan plan;
        GifIndexedFrame indexed;
        if (kind == FrameKind.Still)
        {
            plan = new Plan(screen, false, 2);
            indexed = Index(plan, previous, frame, width, options, needsTransparent: false, ct);
        }
        else if (index == 0)
        {
            plan = new Plan(screen, false, kind == FrameKind.Clearing ? 2 : 1);
            indexed = Index(plan, previous, frame, width, options, plan.Disposal == 2, ct);
        }
        else if (kind == FrameKind.Clearing)
        {
            plan = new Plan(GifFrameDiff.Bounds(previous, frame, width, height, withOpaque: true)!.Value, true, 2);
            indexed = Index(plan, previous, frame, width, options, needsTransparent: true, ct);
        }
        else
        {
            (plan, indexed) = PlainFrame(previous, frame, width, height, options, ct);
            if (kind == FrameKind.LoopRestart)
            {
                // The restart clears the canvas for the next loop, unless its transparent entry costs the exact path.
                var restart = new Plan(screen, true, 2);
                GifIndexedFrame restarted = Index(restart, previous, frame, width, options, needsTransparent: true, ct);
                if (restarted.Exact || !indexed.Exact)
                    (plan, indexed) = (restart, restarted);
            }
        }

        ct.ThrowIfCancellationRequested();
        bool transparent = indexed.TransparentIndex >= 0;
        output.Write([0x21, 0xF9, 4, (byte)((plan.Disposal << 2) | (transparent ? 1 : 0))]);
        WriteU16(output, delay);
        output.Write([(byte)(transparent ? indexed.TransparentIndex : 0), 0]);

        int bits = BitOperations.Log2((uint)(indexed.Table.Length / 3));
        output.WriteByte(0x2C);
        WriteU16(output, plan.Region.X);
        WriteU16(output, plan.Region.Y);
        WriteU16(output, plan.Region.Width);
        WriteU16(output, plan.Region.Height);
        output.WriteByte((byte)(0x80 | (bits - 1)));
        output.Write(indexed.Table);

        ct.ThrowIfCancellationRequested();
        int minCodeSize = indexed.MinimumCodeSize;
        output.WriteByte((byte)minCodeSize);
        var writer = new GifSubBlockWriter(output);
        var encoder = new LzwEncoder(LzwOptions.Gif(minCodeSize), writer);
        encoder.Encode(indexed.Indices);
        encoder.Finish();
        writer.Complete();
        return plan.Disposal;
    }

    // A frame with disposal 1 over its changed pixels (1x1 at the origin when none). When skipping unchanged pixels
    // is the only reason for a transparent entry and that entry costs the exact path, the unchanged pixels are drawn.
    private static (Plan, GifIndexedFrame) PlainFrame(
        ReadOnlySpan<uint> previous,
        ReadOnlySpan<uint> frame,
        int width,
        int height,
        GifEncoderOptions options,
        CancellationToken ct
    )
    {
        var plan = new Plan(
            GifFrameDiff.Bounds(previous, frame, width, height, withOpaque: false) ?? new GifRegion(0, 0, 1, 1),
            true,
            1
        );
        GifIndexedFrame indexed = Index(plan, previous, frame, width, options, needsTransparent: false, ct);
        if (indexed.Exact || !RegionOpaque(plan.Region, frame, width))
            return (plan, indexed);
        Plan drawn = plan with { SkipUnchanged = false };
        GifIndexedFrame all = Index(drawn, previous, frame, width, options, needsTransparent: false, ct);
        return all.Exact ? (drawn, all) : (plan, indexed);
    }

    private static bool RegionOpaque(GifRegion region, ReadOnlySpan<uint> frame, int width)
    {
        for (int y = region.Y; y < region.Y + region.Height; y++)
        {
            if (frame.Slice((y * width) + region.X, region.Width).Contains(0u))
                return false;
        }
        return true;
    }

    private static GifIndexedFrame Index(
        Plan plan,
        ReadOnlySpan<uint> previous,
        ReadOnlySpan<uint> frame,
        int width,
        GifEncoderOptions options,
        bool needsTransparent,
        CancellationToken ct
    )
    {
        GifRegion r = plan.Region;
        var pixels = new uint[r.Width * r.Height];
        var draw = new bool[pixels.Length];
        for (int y = 0; y < r.Height; y++)
        {
            int source = ((r.Y + y) * width) + r.X;
            frame.Slice(source, r.Width).CopyTo(pixels.AsSpan(y * r.Width, r.Width));
            for (int x = 0; x < r.Width; x++)
                draw[(y * r.Width) + x] = !plan.SkipUnchanged || frame[source + x] != previous[source + x];
        }
        return GifPaletteBuilder.Build(pixels, r.Width, r.Height, draw, needsTransparent, options, null, r.X, r.Y, ct);
    }

    private static void WriteU16(Stream output, int value)
    {
        output.WriteByte((byte)value);
        output.WriteByte((byte)(value >> 8));
    }
}

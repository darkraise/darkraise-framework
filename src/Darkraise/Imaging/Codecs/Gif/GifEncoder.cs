using System.Buffers;
using System.Numerics;
using System.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.IO.Compression;

namespace Darkraise.Imaging.Codecs.Gif;

/// <summary>
/// Writes a GIF (spec §5): each frame cropped to the pixels that changed, with one frame of lookahead so a frame whose
/// next frame clears a pixel is written with disposal 2. <see cref="GifPaletteMode.Local"/> streams with a table per
/// frame; <see cref="GifPaletteMode.Global"/> pulls every frame first and writes one table for all of them.
/// </summary>
internal static class GifEncoder
{
    public static void Encode(IEnumerable<EncodeFrame> frames, Stream output, GifEncoderOptions options, CancellationToken ct)
    {
        // A raw packet's 0x00 would end the extension early and turn the rest of the packet into blocks.
        if (options.Metadata?.Xmp is { } xmp && xmp.AsSpan().Contains((byte)0))
            throw new ArgumentException("GIF writes XMP raw, so the packet cannot contain a 0x00 byte.", nameof(options));
        if (options.Palette == GifPaletteMode.Global)
        {
            EncodeGlobal(frames, output, options, ct);
            return;
        }
        using IEnumerator<EncodeFrame> pulled = frames.GetEnumerator();
        if (!pulled.MoveNext())
            throw new ArgumentException("There is no frame to encode.", nameof(frames));
        EncodeFrame first = pulled.Current;
        (int width, int height) = Sides(first, nameof(frames));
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
            WriteHeader(output, width, height, options, null);
            previous.Clear();
            bool firstHasTransparent = currentArray.AsSpan(0, pixelCount).Contains(0u);

            for (int k = 0; ; k++)
            {
                Span<uint> current = currentArray.AsSpan(0, pixelCount),
                    next = nextArray.AsSpan(0, pixelCount);
                bool more = pulled.MoveNext();
                int nextDelay = more ? Pull(pulled.Current, width, height, next, ct) : 0;
                FrameKind kind = Kind(k, more, current, next, firstHasTransparent);
                int disposal = WriteFrame(output, k, kind, previous, current, width, height, delay, options, ct);
                if (!more)
                    break;
                Advance(previous, current, disposal);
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

    private static (int Width, int Height) Sides(EncodeFrame first, string paramName)
    {
        int width = first.Buffer.Width,
            height = first.Buffer.Height;
        if (width > ushort.MaxValue || height > ushort.MaxValue)
            throw new ArgumentException("A GIF side must be 1 to 65,535 pixels.", paramName);
        return (width, height);
    }

    private static FrameKind Kind(
        int index,
        bool more,
        ReadOnlySpan<uint> current,
        ReadOnlySpan<uint> next,
        bool firstHasTransparent
    ) =>
        index == 0 && !more ? FrameKind.Still
        : more && GifFrameDiff.NeedsClearing(current, next) ? FrameKind.Clearing
        : !more && firstHasTransparent ? FrameKind.LoopRestart
        : FrameKind.Plain;

    // T(k-1) as the decoder holds it after frame k: all transparent after a disposal 2, otherwise frame k.
    private static void Advance(Span<uint> previous, ReadOnlySpan<uint> current, int disposal)
    {
        if (disposal == 2)
            previous.Clear();
        else
            current.CopyTo(previous);
    }

    // Global mode: every frame is pulled into an owned copy before the first byte, so a frame error writes nothing. The
    // frames are planned as in Local mode, then one table is built over every frame's drawn pixels: exact when their
    // colours and a transparent entry any frame needs fit MaxColors; otherwise, when only skipped unchanged pixels need
    // that entry and drawing them keeps the colours exact, the frames draw them; otherwise the quantizer reduces the
    // summed histogram.
    private static void EncodeGlobal(
        IEnumerable<EncodeFrame> frames,
        Stream output,
        GifEncoderOptions options,
        CancellationToken ct
    )
    {
        var copies = new List<uint[]>();
        var delays = new List<int>();
        uint[]? previousArray = null;
        try
        {
            int width = 0,
                height = 0,
                pixelCount = 0;
            foreach (EncodeFrame frame in frames)
            {
                if (copies.Count == 0)
                {
                    (width, height) = Sides(frame, nameof(frames));
                    pixelCount = width * height;
                }
                uint[] copy = ArrayPool<uint>.Shared.Rent(pixelCount);
                copies.Add(copy);
                delays.Add(Pull(frame, width, height, copy.AsSpan(0, pixelCount), ct));
            }
            if (copies.Count == 0)
                throw new ArgumentException("There is no frame to encode.", nameof(frames));

            previousArray = ArrayPool<uint>.Shared.Rent(pixelCount);
            Span<uint> previous = previousArray.AsSpan(0, pixelCount);
            previous.Clear();
            var planned = new Choice[copies.Count];
            var lean = new Choice[copies.Count];
            var plannedColours = new ColourTally();
            var leanColours = new ColourTally();
            bool plannedTransparent = false,
                leanTransparent = false;
            bool firstHasTransparent = copies[0].AsSpan(0, pixelCount).Contains(0u);
            for (int k = 0; k < copies.Count; k++)
            {
                ReadOnlySpan<uint> current = copies[k].AsSpan(0, pixelCount);
                bool more = k + 1 < copies.Count;
                ReadOnlySpan<uint> next = more ? copies[k + 1].AsSpan(0, pixelCount) : default;
                (planned[k], lean[k]) = Choices(
                    k,
                    Kind(k, more, current, next, firstHasTransparent),
                    previous,
                    current,
                    width,
                    height
                );
                plannedTransparent |= Tally(planned[k], previous, current, width, plannedColours, ct);
                leanTransparent |= Tally(lean[k], previous, current, width, leanColours, ct);
                Advance(previous, current, planned[k].Plan.Disposal);
            }

            Choice[] chosen = planned;
            bool transparent = plannedTransparent;
            GifReduction shared;
            if (plannedColours.Count + (plannedTransparent ? 1 : 0) <= options.MaxColors)
            {
                shared = plannedColours.Exact();
            }
            else if (!leanTransparent && leanColours.Count <= options.MaxColors)
            {
                (chosen, transparent, shared) = (lean, false, leanColours.Exact());
            }
            else
            {
                GifColorCount[] histogram = plannedColours.Histogram();
                int entries = options.MaxColors - (plannedTransparent ? 1 : 0);
                shared =
                    options.Quantizer == GifQuantizerKind.Wu
                        ? GifWuQuantizer.Reduce(histogram, entries, ct)
                        : GifQuantizer.Reduce(histogram, entries, ct);
            }

            int used = shared.Count + (transparent ? 1 : 0);
            int bits = 1;
            while ((1 << bits) < used)
                bits++;
            var table = new byte[(1 << bits) * 3];
            shared.Palette.AsSpan(0, shared.Count * 3).CopyTo(table);
            int minCodeSize = Math.Max(2, bits);

            WriteHeader(output, width, height, options, table);
            previous.Clear();
            for (int k = 0; k < copies.Count; k++)
            {
                ReadOnlySpan<uint> current = copies[k].AsSpan(0, pixelCount);
                Choice choice = chosen[k];
                GifIndexedFrame indexed = Index(
                    choice.Plan,
                    previous,
                    current,
                    width,
                    options,
                    choice.NeedsTransparent,
                    shared,
                    ct
                );
                WriteImage(output, choice.Plan, indexed, delays[k], null, minCodeSize, ct);
                Advance(previous, current, choice.Plan.Disposal);
            }
            output.WriteByte(0x3B);
        }
        finally
        {
            foreach (uint[] copy in copies)
                ArrayPool<uint>.Shared.Return(copy);
            if (previousArray is not null)
                ArrayPool<uint>.Shared.Return(previousArray);
        }
    }

    // A frame's plan and whether its table needs a transparent entry beyond its transparent and skipped pixels.
    private readonly record struct Choice(Plan Plan, bool NeedsTransparent);

    // The plan Local mode starts from, and the plan with no skipped pixel that a plain frame falls back to when its
    // transparent entry costs the exact path (the same plan when there is none).
    private static (Choice Planned, Choice Lean) Choices(
        int index,
        FrameKind kind,
        ReadOnlySpan<uint> previous,
        ReadOnlySpan<uint> frame,
        int width,
        int height
    )
    {
        var screen = new GifRegion(0, 0, width, height);
        Choice planned;
        if (kind == FrameKind.Still)
            planned = new Choice(new Plan(screen, false, 2), false);
        else if (index == 0)
            planned = new Choice(new Plan(screen, false, kind == FrameKind.Clearing ? 2 : 1), kind == FrameKind.Clearing);
        else if (kind == FrameKind.Clearing)
            planned = new Choice(
                new Plan(GifFrameDiff.Bounds(previous, frame, width, height, withOpaque: true)!.Value, true, 2),
                true
            );
        else if (kind == FrameKind.LoopRestart)
            // Frame 0 draws a transparent pixel, so the table has the entry whatever the last frame does.
            planned = new Choice(new Plan(screen, true, 2), true);
        else
        {
            var plain = new Plan(
                GifFrameDiff.Bounds(previous, frame, width, height, withOpaque: false) ?? new GifRegion(0, 0, 1, 1),
                true,
                1
            );
            planned = new Choice(plain, false);
            if (RegionOpaque(plain.Region, frame, width))
                return (planned, new Choice(plain with { SkipUnchanged = false }, false));
        }
        return (planned, planned);
    }

    // Counts the colours a choice draws; returns whether its table needs a transparent entry.
    private static bool Tally(
        Choice choice,
        ReadOnlySpan<uint> previous,
        ReadOnlySpan<uint> frame,
        int width,
        ColourTally tally,
        CancellationToken ct
    )
    {
        bool transparent = choice.NeedsTransparent;
        GifRegion r = choice.Plan.Region;
        for (int y = 0; y < r.Height; y++)
        {
            if (y % 256 == 0)
                GifCheckpoints.Check(GifCheckpoint.EncodeRows, y, ct);
            int row = ((r.Y + y) * width) + r.X;
            for (int i = row; i < row + r.Width; i++)
            {
                uint pixel = frame[i];
                if (pixel == 0 || (choice.Plan.SkipUnchanged && pixel == previous[i]))
                    transparent = true;
                else
                    tally.Add(pixel);
            }
        }
        return transparent;
    }

    // Drawn colours in order of first appearance with their counts summed over every frame.
    private sealed class ColourTally
    {
        private readonly Dictionary<uint, int> _slotOf = [];
        private readonly List<uint> _colours = [];
        private readonly List<long> _counts = [];

        public int Count => _colours.Count;

        public void Add(uint rgb)
        {
            if (_slotOf.TryGetValue(rgb, out int slot))
            {
                _counts[slot]++;
                return;
            }
            _slotOf.Add(rgb, _colours.Count);
            _colours.Add(rgb);
            _counts.Add(1);
        }

        public GifColorCount[] Histogram()
        {
            var histogram = new GifColorCount[_colours.Count];
            for (int c = 0; c < histogram.Length; c++)
                histogram[c] = new GifColorCount(_colours[c], _counts[c]);
            return histogram;
        }

        // The exact table: every colour its own entry, in order of first appearance.
        public GifReduction Exact()
        {
            var palette = new byte[_colours.Count * 3];
            var assignment = new Dictionary<uint, byte>(_colours.Count);
            for (int c = 0; c < _colours.Count; c++)
            {
                uint rgb = _colours[c];
                palette[c * 3] = (byte)(rgb >> 16);
                palette[(c * 3) + 1] = (byte)(rgb >> 8);
                palette[(c * 3) + 2] = (byte)rgb;
                assignment.Add(rgb, (byte)c);
            }
            return new GifReduction(palette, _colours.Count, assignment);
        }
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
    private static void WriteHeader(Stream output, int width, int height, GifEncoderOptions options, byte[]? globalTable)
    {
        int loopCount = options.LoopCount;
        output.Write("GIF89a"u8);
        WriteU16(output, width);
        WriteU16(output, height);
        // The 0x70 marks 8-bit source colour depth; the background index is 0.
        int flags = globalTable is null ? 0x70 : 0xF0 | (BitOperations.Log2((uint)(globalTable.Length / 3)) - 1);
        output.Write([(byte)flags, 0, 0]);
        if (globalTable is not null)
            output.Write(globalTable);
        if (loopCount != 1)
        {
            int repeats = loopCount == 0 ? 0 : loopCount - 1;
            output.Write([0x21, 0xFF, 11]);
            output.Write(Encoding.ASCII.GetBytes("NETSCAPE2.0"));
            output.Write([3, 1, (byte)repeats, (byte)(repeats >> 8), 0]);
        }

        if (options.Metadata?.IccProfile is { Length: > 0 } icc)
        {
            WriteApplication(output, "ICCRGBG1012"u8);
            var writer = new GifSubBlockWriter(output);
            writer.Write(icc);
            writer.Complete();
        }
        if (options.Metadata?.Xmp is { Length: > 0 } xmp)
        {
            // XMP specification part 3: the packet raw, then a magic trailer of 0x01, 0xFF down to 0x00, so a reader
            // that walks the packet as sub-blocks lands on the block terminator.
            WriteApplication(output, "XMP DataXMP"u8);
            output.Write(xmp);
            output.WriteByte(1);
            for (int b = 0xFF; b >= 0; b--)
                output.WriteByte((byte)b);
            output.WriteByte(0);
        }
    }

    private static void WriteApplication(Stream output, ReadOnlySpan<byte> identifier)
    {
        output.Write([0x21, 0xFF, 11]);
        output.Write(identifier);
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
            indexed = Index(plan, previous, frame, width, options, needsTransparent: false, null, ct);
        }
        else if (index == 0)
        {
            plan = new Plan(screen, false, kind == FrameKind.Clearing ? 2 : 1);
            indexed = Index(plan, previous, frame, width, options, plan.Disposal == 2, null, ct);
        }
        else if (kind == FrameKind.Clearing)
        {
            plan = new Plan(GifFrameDiff.Bounds(previous, frame, width, height, withOpaque: true)!.Value, true, 2);
            indexed = Index(plan, previous, frame, width, options, needsTransparent: true, null, ct);
        }
        else
        {
            (plan, indexed) = PlainFrame(previous, frame, width, height, options, ct);
            if (kind == FrameKind.LoopRestart)
            {
                // The restart clears the canvas for the next loop, unless its transparent entry costs the exact path.
                var restart = new Plan(screen, true, 2);
                GifIndexedFrame restarted = Index(restart, previous, frame, width, options, needsTransparent: true, null, ct);
                if (restarted.Exact || !indexed.Exact)
                    (plan, indexed) = (restart, restarted);
            }
        }

        WriteImage(output, plan, indexed, delay, indexed.Table, indexed.MinimumCodeSize, ct);
        return plan.Disposal;
    }

    // The graphic control extension and the image, with a local table unless the frame uses the global one.
    private static void WriteImage(
        Stream output,
        Plan plan,
        GifIndexedFrame indexed,
        int delay,
        byte[]? localTable,
        int minCodeSize,
        CancellationToken ct
    )
    {
        ct.ThrowIfCancellationRequested();
        bool transparent = indexed.TransparentIndex >= 0;
        output.Write([0x21, 0xF9, 4, (byte)((plan.Disposal << 2) | (transparent ? 1 : 0))]);
        WriteU16(output, delay);
        output.Write([(byte)(transparent ? indexed.TransparentIndex : 0), 0]);

        output.WriteByte(0x2C);
        WriteU16(output, plan.Region.X);
        WriteU16(output, plan.Region.Y);
        WriteU16(output, plan.Region.Width);
        WriteU16(output, plan.Region.Height);
        if (localTable is null)
        {
            output.WriteByte(0);
        }
        else
        {
            output.WriteByte((byte)(0x80 | (BitOperations.Log2((uint)(localTable.Length / 3)) - 1)));
            output.Write(localTable);
        }

        ct.ThrowIfCancellationRequested();
        output.WriteByte((byte)minCodeSize);
        var writer = new GifSubBlockWriter(output);
        var encoder = new LzwEncoder(LzwOptions.Gif(minCodeSize), writer);
        encoder.Encode(indexed.Indices);
        encoder.Finish();
        writer.Complete();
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
        GifIndexedFrame indexed = Index(plan, previous, frame, width, options, needsTransparent: false, null, ct);
        if (indexed.Exact || !RegionOpaque(plan.Region, frame, width))
            return (plan, indexed);
        Plan drawn = plan with { SkipUnchanged = false };
        GifIndexedFrame all = Index(drawn, previous, frame, width, options, needsTransparent: false, null, ct);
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
        GifReduction? shared,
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
        return GifPaletteBuilder.Build(pixels, r.Width, r.Height, draw, needsTransparent, options, shared, r.X, r.Y, ct);
    }

    private static void WriteU16(Stream output, int value)
    {
        output.WriteByte((byte)value);
        output.WriteByte((byte)(value >> 8));
    }
}

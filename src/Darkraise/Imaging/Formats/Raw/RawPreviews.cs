using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Jpeg;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Formats.Raw.Legacy;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>Chooses and draws a preview that a camera or a converter stored in a raw file.</summary>
internal static class RawPreviews
{
    // Uncompressed rows are read together up to this many bytes, or one row when that is longer.
    private const int ReadBytes = 64 * 1024;

    // A decode that fails may cost as much as one that succeeds, and a file has room for dozens of damaged previews.
    private const int MostFailures = 4;

    // One that cannot be measured may still have unpacked its metadata first.
    private const int MostUnmeasured = 8;

    /// <summary>
    /// Draws the smallest preview at least as wide or as high as <paramref name="target"/>, so that one fitted into it is not
    /// enlarged, else the largest. The sizes are those of the streams, which a file may state wrongly or not at all. One that
    /// is damaged or passes a limit gives way to the next best, also when only its decode finds that, before the sink has begun.
    /// A stream is tried once, however many previews name it; the streams tried together hold at most
    /// <see cref="DecodeLimits.MaxInputBytes"/>, and the fourth decode that fails is the last. To measure them, the metadata of
    /// all together may take <see cref="DecodeLimits.MaxMetadataBytes"/>, and after eight that cannot be measured no more are.
    /// </summary>
    /// <returns>False when the file has none that can be read.</returns>
    /// <exception cref="ImageLimitExceededException">None could be drawn, and a limit kept one of them out.</exception>
    /// <exception cref="FileFormatException">None could be drawn, and one of them only failed in its decode.</exception>
    public static bool Draw(
        IByteSource source,
        IReadOnlyList<RawPreview> previews,
        SizeI target,
        CallerSink sink,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        var measured = new List<RawPreview>(previews.Count);
        FileFormatException? refusal = null;
        long metadata = limits.MaxMetadataBytes;
        int unmeasured = 0;
        foreach (RawPreview stored in previews.DistinctBy(Stored))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                measured.Add(Measure(source, stored, limits, ref metadata, cancellationToken));
            }
            catch (ImageLimitExceededException exception)
            {
                refusal = Graver(refusal, exception);
                unmeasured++;
            }
            catch (FileFormatException)
            {
                // A damaged preview is left out; the others are still good.
                unmeasured++;
            }

            if (unmeasured == MostUnmeasured)
                break;
        }

        long left = limits.MaxInputBytes;
        int failures = 0;
        foreach (RawPreview preview in measured.OrderBy(preview => Rank(preview, target)))
        {
            if (preview.Length > left)
            {
                refusal = Graver(
                    refusal,
                    new ImageLimitExceededException(
                        $"The camera raw file's previews hold more than the {limits.MaxInputBytes} bytes a decode may read."
                    )
                );
                continue;
            }

            left -= preview.Length;
            try
            {
                Draw(source, preview, sink, limits, cancellationToken);
                return true;
            }
            catch (FileFormatException exception) when (!sink.HasBegun && sink.Failure is null)
            {
                refusal = Graver(refusal, exception);
                if (++failures == MostFailures)
                    break;
            }
        }

        return refusal is null ? false : throw refusal;
    }

    // Two directories may name one stream; what they say of its size counts for rows only.
    private static (RawPreviewKind, long, long, int, int) Stored(RawPreview preview) =>
        preview.Kind == RawPreviewKind.Rgb8
            ? (preview.Kind, preview.Offset, preview.Length, preview.Width, preview.Height)
            : (preview.Kind, preview.Offset, preview.Length, 0, 0);

    // The first refusal, but a limit's before that of a damaged stream: a caller can raise a limit.
    private static FileFormatException Graver(FileFormatException? earlier, FileFormatException later) =>
        earlier is null || (later is ImageLimitExceededException && earlier is not ImageLimitExceededException) ? later : earlier;

    private static void Draw(
        IByteSource source,
        RawPreview preview,
        IPixelSink sink,
        DecodeLimits limits,
        CancellationToken cancellationToken
    )
    {
        var described = new DescribingSink(sink, preview);
        if (preview.Kind == RawPreviewKind.Rgb8)
        {
            DrawRows(source, preview, described, cancellationToken);
            return;
        }

        using SliceSource stream = Open(source, preview);
        CodecOf(preview.Kind).Decode(stream, new DecodeRequest { Limits = limits }, described, cancellationToken);
    }

    private static RawPreview Measure(
        IByteSource source,
        RawPreview preview,
        DecodeLimits limits,
        ref long metadata,
        CancellationToken cancellationToken
    )
    {
        if (preview.Kind != RawPreviewKind.Rgb8)
        {
            using SliceSource stream = Open(source, preview);
            ImageInfo info = CodecOf(preview.Kind)
                .Identify(stream, limits with { MaxMetadataBytes = metadata }, cancellationToken);
            metadata -= (info.IccProfile?.LongLength ?? 0) + (info.Exif?.LongLength ?? 0) + (info.Xmp?.LongLength ?? 0);
            metadata = Math.Max(metadata, 0);
            preview = preview with { Width = info.Width, Height = info.Height };
        }

        limits.CheckImage(preview.Width, preview.Height);
        return preview;
    }

    private static SliceSource Open(IByteSource source, RawPreview preview) =>
        new(preview.HasLostStart ? new JpegStartSource(source, preview.Offset) : source, preview.Offset, preview.Length);

    // Those that fill the target come first, from the smallest, then the others, from the largest.
    private static (bool IsSmaller, long Pixels) Rank(RawPreview preview, SizeI target)
    {
        long pixels = (long)preview.Width * preview.Height;
        bool fills = preview.Width >= target.Width || preview.Height >= target.Height;
        return (!fills, fills ? pixels : -pixels);
    }

    private static IImageCodec CodecOf(RawPreviewKind kind) =>
        kind == RawPreviewKind.JpegXl ? new JpegXlCodec() : new JpegCodec();

    private static void DrawRows(IByteSource source, RawPreview preview, IPixelSink sink, CancellationToken cancellationToken)
    {
        int stride = checked(preview.Width * 3);
        int together = Math.Clamp(ReadBytes / stride, 1, preview.Height);
        byte[] rows = CodecBuffers.Rent(checked(together * stride));
        try
        {
            var size = new SizeI(preview.Width, preview.Height);
            var extent = new RectI(0, 0, preview.Width, preview.Height);
            sink.Begin(new ImageHeader(size, PixelFormat.Rgb8, 1, null, extent));
            for (int y = 0; y < preview.Height; y += together)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(together, preview.Height - y);
                Span<byte> part = rows.AsSpan(0, count * stride);
                if (source.ReadAt(preview.Offset + (long)y * stride, part) < part.Length)
                    throw new MalformedFileException("The camera raw file ends inside its preview.");
                sink.WriteRows(0, y, count, part, stride);
            }
        }
        finally
        {
            CodecBuffers.Return(rows);
        }
    }

    // The raw file's orientation counts, not one a camera left in the stream's own EXIF block, and the colour space it names
    // where the stream has no profile.
    private sealed class DescribingSink(IPixelSink inner, RawPreview preview) : IFormatChoosingSink
    {
        public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available) =>
            inner is IFormatChoosingSink chooser ? chooser.ChooseFormat(native, available) : native;

        public void Begin(ImageHeader header)
        {
            header = header with { Orientation = preview.Orientation };
            if (header.IccProfile is null && header.Format.ColorModel == ColorModel.Rgb)
                header = header with { IccProfile = preview.Profile?.ToIcc().ToArray() };
            inner.Begin(header);
        }

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride) =>
            inner.WriteRows(plane, y, rowCount, rows, stride);
    }
}

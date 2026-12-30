using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw.Cameras;

/// <summary>What a maker's directories say of the sensor's picture, before a sample of it is decoded.</summary>
/// <param name="Width">The width of the stored picture.</param>
/// <param name="Height">The height of the stored picture.</param>
/// <param name="Facts">The facts of the frame.</param>
internal sealed record VendorPicture(int Width, int Height, RawFrameFacts Facts)
{
    /// <summary>
    /// The active area cut to the frame, and the crop, both in frame coordinates, as a frame's facts have them: the crop cut to
    /// the active area and counted from its corner, or the whole of it when there is none.
    /// </summary>
    /// <exception cref="MalformedFileException">The frame holds nothing of the active area.</exception>
    public static (RectI ActiveArea, RectI Crop) Place(int width, int height, RectI area, RectI? crop)
    {
        RectI active = RectI.Intersect(area, new RectI(0, 0, width, height));
        if (active.IsEmpty)
            throw new MalformedFileException($"The {width}x{height} raw picture holds nothing of its active area.");

        RectI shown = crop is { } stated ? RectI.Intersect(stated, active) : active;
        if (shown.IsEmpty)
            shown = active;
        return (active, shown with { X = shown.X - active.X, Y = shown.Y - active.Y });
    }

    /// <summary>The size of the crop, for <see cref="IRawFormatReader.ReadSize"/>.</summary>
    /// <exception cref="ImageLimitExceededException">The stored picture passes a limit.</exception>
    public SizeI Size(DecodeLimits limits)
    {
        limits.CheckImage(Width, Height);
        return new SizeI(Facts.Crop.Width, Facts.Crop.Height);
    }

    /// <summary>Rents a frame of one channel and has it filled through a window of the file, or several.</summary>
    /// <param name="source">The file.</param>
    /// <param name="stream">Where the samples are.</param>
    /// <param name="leastBits">
    /// The fewest bits the stored form spends on a sample: a stream with fewer is refused before the frame is rented, since a
    /// small file can declare a picture of any size.
    /// </param>
    /// <param name="context">The decode.</param>
    /// <param name="fill">Writes every row.</param>
    /// <exception cref="MalformedFileException">The stream is outside the file or too short.</exception>
    /// <exception cref="ImageLimitExceededException">The picture, or a window beside it, passes a limit.</exception>
    public RawFrame Decode(
        IByteSource source,
        RawStream stream,
        int leastBits,
        RawDecodeContext context,
        Action<RawFrame> fill
    ) =>
        Fill(
            source,
            stream,
            leastBits,
            context,
            frame =>
            {
                context.WorkersBeside(frame, 0, RawBitReader.WindowBytes, 1);
                fill(frame);
            }
        );

    /// <summary>Rents a frame of one channel and reads its uncompressed samples.</summary>
    /// <exception cref="MalformedFileException">The file holds fewer than half of the rows.</exception>
    /// <exception cref="ImageLimitExceededException">The picture passes a limit.</exception>
    public RawFrame Decode(IByteSource source, PackedLayout layout, RawDecodeContext context)
    {
        // PackedSamples takes a file with half of the rows.
        var stream = new RawStream(layout.Offset, source.Length, layout.BitsPerSample);
        int leastBits = layout.BitsPerSample / 2;
        return Fill(source, stream, leastBits, context, frame => PackedSamples.Decode(source, layout, frame, context));
    }

    private RawFrame Fill(IByteSource source, RawStream stream, int leastBits, RawDecodeContext context, Action<RawFrame> fill)
    {
        context.Limits.CheckImage(Width, Height);
        if (stream.Offset <= 0 || stream.Offset >= source.Length)
            throw new MalformedFileException($"The raw samples at {stream.Offset} are not in the file of {source.Length} bytes.");

        long stored = Math.Min(stream.Length, source.Length - stream.Offset);
        if (stored * 8 < (long)Width * Height * leastBits)
        {
            throw new MalformedFileException(
                $"The {Width}x{Height} raw picture has {stored} bytes of samples, too few for its stored form."
            );
        }

        RawFrame frame = RawFrame.Create(Width, Height, 1, false, Facts, context.Limits);
        try
        {
            fill(frame);
            return frame;
        }
        catch
        {
            frame.Dispose();
            throw;
        }
    }
}

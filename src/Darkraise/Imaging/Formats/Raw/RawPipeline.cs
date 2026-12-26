using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Formats.Raw.Demosaic;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Formats.Raw;

/// <summary>
/// The stages every format shares: stored samples, linear samples, three channels, the picture's own corrections, the crop.
/// </summary>
internal static class RawPipeline
{
    /// <summary>
    /// Decodes a file into linear camera-space rows; the camera's matrix, its white balance and the orientation are left to
    /// the caller. The sink's calls come in order and one at a time, but not always on the calling thread.
    /// </summary>
    /// <exception cref="FileFormatException">The file cannot be read, or passes a limit.</exception>
    public static RawCameraColor Run(IRawFormatReader reader, IByteSource source, IPixelSink sink, RawDecodeContext context)
    {
        using RawFrame frame = reader.ReadFrame(source, context);
        RawFrameFacts facts = frame.Facts;
        long held = RawLinearizer.BufferBytes(frame);
        RawPicture picture = RawLinearizer.Linearize(frame, context);
        // What the corrections hold of the file, up to a Phase One's 16 MB, is not needed for the interpolation.
        facts = frame.Facts = facts with { StoredCorrections = [], LinearCorrections = [] };
        // A SuperCCD's linear correction gives the frame's buffer back for a larger one.
        held = Math.Max(held, SampleBytes(picture));
        try
        {
            if (picture is { Mosaic: { } pattern, Channels: 1 })
            {
                if (facts.PictureCorrections.Count == 0)
                {
                    Demosaic(picture, facts, sink, context, held);
                    return facts.Color;
                }

                picture = Interpolate(picture, facts, context, held);
                held = SampleBytes(picture);
            }

            picture = RawLinearizer.Apply(picture, facts.PictureCorrections, context, held);
            Deliver(picture, facts, sink, context, held);
            return facts.Color;
        }
        finally
        {
            picture.Dispose();
        }
    }

    // Straight to the sink, without the three channels of the whole picture ever being held.
    private static void Demosaic(
        RawPicture mosaic,
        RawFrameFacts facts,
        IPixelSink sink,
        RawDecodeContext context,
        long heldBytes
    )
    {
        RectI crop = CropOf(mosaic, facts);
        int width = mosaic.Width;
        heldBytes += RawRows.HeldBytes(crop);
        Check(heldBytes, mosaic, context.Limits);
        using var rows = new RawRows(sink, crop, 3, facts.Orientation);
        RawDemosaic.Run(
            mosaic,
            Options(facts.Color),
            (y, rowCount, rgb) =>
            {
                for (int i = 0; i < rowCount; i++)
                    rows.Write(y + i, rgb.Slice(i * width * 3, width * 3));
            },
            context,
            heldBytes
        );
    }

    // The three channels of the whole picture, for the corrections that need them; the mosaic is disposed.
    private static RawPicture Interpolate(RawPicture mosaic, RawFrameFacts facts, RawDecodeContext context, long heldBytes)
    {
        int width = mosaic.Width;
        long bytes = 3 * SampleBytes(mosaic);
        Check(heldBytes + bytes, mosaic, context.Limits);
        if (bytes > Array.MaxLength)
            throw new ImageLimitExceededException($"Three channels of {width}x{mosaic.Height} samples take {bytes} bytes.");

        var picture = new RawPicture(CodecBuffers.Rent((int)bytes), 0, width * 3 * sizeof(ushort), width, mosaic.Height, 3, null);
        try
        {
            RawDemosaic.Run(
                mosaic,
                Options(facts.Color),
                (y, rowCount, rgb) =>
                {
                    for (int i = 0; i < rowCount; i++)
                        rgb.Slice(i * width * 3, width * 3).CopyTo(picture.Row(y + i));
                },
                context,
                heldBytes + bytes
            );
            mosaic.Dispose();
            return picture;
        }
        catch
        {
            picture.Dispose();
            throw;
        }
    }

    private static void Deliver(
        RawPicture picture,
        RawFrameFacts facts,
        IPixelSink sink,
        RawDecodeContext context,
        long heldBytes
    )
    {
        RectI crop = CropOf(picture, facts);
        Check(heldBytes + RawRows.HeldBytes(crop), picture, context.Limits);
        using var rows = new RawRows(sink, crop, picture.Channels, facts.Orientation);
        for (int y = crop.Y; y < crop.Bottom; y++)
        {
            context.CancellationToken.ThrowIfCancellationRequested();
            rows.Write(y, picture.Row(y));
        }
    }

    private static RectI CropOf(RawPicture picture, RawFrameFacts facts)
    {
        RectI crop = RectI.Intersect(facts.Crop, new RectI(0, 0, picture.Width, picture.Height));
        return crop.IsEmpty
            ? throw new MalformedFileException("The trimmed raw picture holds nothing of the part to show.")
            : crop;
    }

    private static long SampleBytes(RawPicture picture) =>
        (long)picture.Width * picture.Height * picture.Channels * sizeof(ushort);

    private static void Check(long heldBytes, RawPicture picture, DecodeLimits limits)
    {
        if (heldBytes > limits.MaxDecompressedBytes)
        {
            throw new ImageLimitExceededException(
                $"Decoding a raw picture of {picture.Width}x{picture.Height} holds {heldBytes} bytes; the MaxDecompressedBytes limit is {limits.MaxDecompressedBytes}."
            );
        }
    }

    // The balance the camera chose, else its daylight balance, else none: the interpolation compares colours with each other.
    private static DemosaicOptions Options(RawCameraColor color)
    {
        float[] gains =
            IsBalance(color.CamMul) ? color.CamMul[..3]
            : IsBalance(color.PreMul) ? color.PreMul[..3]
            : [1, 1, 1];
        return new DemosaicOptions(DemosaicMethod.Best, gains, color.RgbCam);

        static bool IsBalance(float[] gains) => gains.AsSpan(0, 3).IndexOfAnyExceptInRange(float.Epsilon, float.MaxValue) < 0;
    }
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.IO;

namespace Darkraise.Imaging.Serving;

internal sealed class BudgetReservation
{
    public required long Total { get; init; }

    // MemoryBudget − Total: what the decoder may charge, before its divisor.
    public required long DecoderShare { get; init; }
    public required IReadOnlyList<long> PerOutput { get; init; }
    public required IReadOnlyList<long> EncodedCaps { get; init; }

    public long EncodedCap(int output) => EncodedCaps[output];
}

// Spec section 4: every buffer a serve will hold, counted at the length actually allocated, before anything decodes.
internal static class ServeBudget
{
    // Serving's own objects: the plan, the chains' headers, the results. Not measured by the probe; a stated allowance.
    public const long ServingFixedBytes = 262_144;

    // Headers, chunk tables and trailers an encoded file carries beyond its pixels.
    public const long EncodedOverheadBytes = 65_536;

    public static BudgetReservation Reserve(ServePlan plan, ImageInfo info, long sourceLength, ServeRequest request)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(request);
        PixelFormat decoded = Interleaved(info.PixelFormat);
        long metadataBlocks = Length(info.Exif) + Length(info.Xmp) + Length(info.Iptc) + Length(info.IccProfile);

        var perOutput = new long[plan.Outputs.Count];
        var caps = new long[plan.Outputs.Count];
        DecoderAllowance allowance = ServingDecoderTable.For(info.FormatId);
        long total;
        try
        {
            // Checked throughout, and compared after each output, so a huge target is refused before its terms wrap
            // or its resampler bound rents a weight table.
            checked
            {
                long decoderRows = (long)allowance.RowMultiple * info.Width * decoded.BytesPerPixel(0);
                total = (2 * metadataBlocks) + sourceLength + allowance.FixedBytes + decoderRows + ServingFixedBytes;
                Refuse(total, request.MemoryBudget);
                foreach (OutputPlan output in plan.Outputs)
                {
                    ServeOutput request0 = request.Outputs[output.Index];
                    (perOutput[output.Index], caps[output.Index]) = OutputBytes(
                        output,
                        request0,
                        info,
                        decoded,
                        request,
                        metadataBlocks,
                        request.MemoryBudget - total
                    );
                    total += perOutput[output.Index];
                    Refuse(total, request.MemoryBudget);
                }
            }
        }
        catch (OverflowException)
        {
            total = long.MaxValue;
            Refuse(total, request.MemoryBudget);
        }

        return new BudgetReservation
        {
            Total = total,
            DecoderShare = request.MemoryBudget - total,
            PerOutput = perOutput,
            EncodedCaps = caps,
        };
    }

    private static void Refuse(long total, long budget)
    {
        if (total > budget)
        {
            throw new LimitExceededException(
                total == long.MaxValue
                    ? $"Serving needs more than the memory budget of {budget} bytes before decoding."
                    : $"Serving needs {total} bytes before decoding, above the memory budget of {budget} bytes."
            );
        }
    }

    // The working format after the colour step: the decoded format, or RGB of its sample type and alpha, whichever is
    // wider, since whether a gray source stays gray is known only once its profile is parsed.
    public static int WorkingBytesPerPixel(PixelFormat decoded)
    {
        int sampleBytes = SampleBytes(decoded);
        int rgb = (3 + (decoded.AlphaMode == AlphaMode.None ? 0 : 1)) * sampleBytes;
        return Math.Max(decoded.BytesPerPixel(0), rgb);
    }

    // The rows a decoder delivers, as the chain sees them: a planar format counted as its interleaved equivalent.
    public static PixelFormat Interleaved(PixelFormat format) =>
        format.PlaneCount == 1 ? format : new PixelFormat(format.ColorModel, format.SampleType, format.AlphaMode);

    // Frame buffers an output holds at once: one for a push encoder (PNG two, the previous frame's copy), else every
    // frame it keeps.
    public static int FramesHeld(OutputPlan output, ServeOutput serveOutput, ImageInfo info, ServeRequest request)
    {
        if (!output.Animated)
            return 1;
        int kept = Math.Min(info.FrameCount ?? request.MaxOutputFrames, request.MaxOutputFrames);
        if (!AnimatedOutput.Pushes(output.Encoder, serveOutput.Encoder))
            return kept;
        return output.Encoder is PngCodec ? Math.Min(2, kept) : 1;
    }

    private static (long Bytes, long Cap) OutputBytes(
        OutputPlan output,
        ServeOutput serveOutput,
        ImageInfo info,
        PixelFormat decoded,
        ServeRequest request,
        long metadataBlocks,
        long remaining
    )
    {
        checked
        {
            long pixels = (long)output.TargetSize.Width * output.TargetSize.Height;
            int working = WorkingBytesPerPixel(decoded);
            int framesHeld = FramesHeld(output, serveOutput, info, request);
            int framesKept = output.Animated ? Math.Min(info.FrameCount ?? request.MaxOutputFrames, request.MaxOutputFrames) : 1;

            // Target buffers are allocated exactly; the conversion copies are pooled. Their size alone past the remaining
            // budget refuses before any other term is computed, and the refusal names them. A buffered animated output keeps each frame in the
            // encode format, which can be wider than the working one.
            bool buffered = output.Animated && !AnimatedOutput.Pushes(output.Encoder, serveOutput.Encoder);
            int heldWidth = buffered ? Math.Max(working, WidestEncodeFormat(output.Encoder)) : working;
            long targets = pixels * heldWidth * framesHeld;
            if (targets > remaining)
                return (targets, 0);
            // A global-palette GIF encoder copies every frame into a pooled uint array, plus one for the previous frame;
            // the encoder row was measured in local mode, which holds neither.
            long globalCopies =
                buffered && output.Encoder is GifCodec ? (framesKept + 1) * RentedLength.Of(pixels) * sizeof(uint) : 0;
            long conversion = RentedLength.Of(pixels * WidestEncodeFormat(output.Encoder));
            long flattened = decoded.AlphaMode != AlphaMode.None ? RentedLength.Of(pixels * working) : 0;

            RectI stored = new(0, 0, info.Width, info.Height);
            RectI? region =
                serveOutput.Mode == ResizeMode.Cover
                    ? ServePlanner.CoverRegion(new SizeI(info.Width, info.Height), output.PreOrientationSize)
                    : null;
            var resample = new ResampleOptions
            {
                Filter = serveOutput.Filter,
                LinearLight = serveOutput.LinearLight,
                SourceRegion = region ?? stored,
            };
            long resampler = ResamplingSink.MemoryBound(
                new SizeI(info.Width, info.Height),
                output.PreOrientationSize,
                decoded,
                resample,
                remaining - targets
            );
            long colour = ColorConvertingSink.MemoryBound(decoded, output.PreOrientationSize.Width);

            EncoderOptions options = serveOutput.Encoder ?? new EncoderOptions();
            EncoderCost cost = ServingEncoderTable.For(serveOutput.FormatId, options);
            long codedPixels = ServingEncoderTable.CodedPixels(serveOutput.FormatId, options, output.TargetSize);
            long encoderWorking = (long)Math.Ceiling(cost.WorkingBytesPerPixel * codedPixels);
            long profile = serveOutput.Profile is { } target ? target.ToIcc().Length : 0;
            long kept = serveOutput.Metadata == Metadata.MetadataScope.None ? 0 : metadataBlocks;
            long cap =
                (long)Math.Ceiling(EncodedBytesPerPixel(output.Encoder, cost, decoded) * codedPixels * framesKept)
                + FilterBytes(output.Encoder, output.TargetSize.Height, framesKept)
                + EncodedOverheadBytes
                + kept
                + profile;
            // The stream allocates whole chunks, so its last one may run past the cap.
            long capped =
                (cap + CappedBufferStream.ChunkBytes - 1) / CappedBufferStream.ChunkBytes * CappedBufferStream.ChunkBytes;

            long bytes =
                targets + globalCopies + conversion + flattened + resampler + colour + encoderWorking + capped + kept + profile;
            return (bytes, cap);
        }
    }

    // The PNG row was measured on 8-bit RGBA noise and is that raw size times 17/16; a deeper encode format scales it,
    // since the sample depth is not an option the table is keyed by.
    private static double EncodedBytesPerPixel(IImageCodec codec, EncoderCost cost, PixelFormat decoded)
    {
        if (codec is not PngCodec)
            return cost.EncodedBytesPerPixel;
        int widest = 0;
        foreach (PixelFormat format in codec.EncodeFormats)
        {
            if (format.SampleType == decoded.SampleType)
                widest = Math.Max(widest, format.BytesPerPixel(0));
        }
        if (widest == 0)
            widest = WidestEncodeFormat(codec);
        return Math.Max(cost.EncodedBytesPerPixel, widest * 17 / 16.0);
    }

    // PNG's filter-type byte at the start of every row of every frame.
    private static long FilterBytes(IImageCodec codec, int height, int frames) => codec is PngCodec ? (long)height * frames : 0;

    private static int WidestEncodeFormat(IImageCodec codec)
    {
        int widest = 0;
        foreach (PixelFormat format in codec.EncodeFormats)
            widest = Math.Max(widest, format.PlaneCount == 1 ? format.BytesPerPixel(0) : Interleaved(format).BytesPerPixel(0));
        return widest == 0 ? 16 : widest;
    }

    private static int SampleBytes(PixelFormat format) =>
        format.SampleType switch
        {
            SampleType.UInt8 => 1,
            SampleType.Float32 => 4,
            _ => 2,
        };

    private static long Length(byte[]? block) => block?.Length ?? 0;
}

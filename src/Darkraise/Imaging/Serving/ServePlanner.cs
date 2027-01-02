using System.Globalization;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.IO;

namespace Darkraise.Imaging.Serving;

internal sealed class ServePlan
{
    public required SizeI OrientedSize { get; init; }
    public required int Orientation { get; init; }
    public required IReadOnlyList<OutputPlan> Outputs { get; init; }

    // In stored coordinates; null when some output needs the stored size.
    public required SizeI? TargetSize { get; init; }
}

internal sealed class OutputPlan
{
    public required int Index { get; init; }
    public required SizeI TargetSize { get; init; }
    public required SizeI PreOrientationSize { get; init; }
    public required IImageCodec Encoder { get; init; }
    public required bool Animated { get; init; }

    // Known only once the decoder's header gives the decoded size.
    public RectI? StoredRegion { get; set; }

    // Known only once the working format after the colour step is.
    public PixelFormat? EncodeFormat { get; set; }
}

internal static class ServePlanner
{
    public static ServePlan Plan(ImageInfo info, ServeRequest request, CodecRegistry codecs)
    {
        ArgumentNullException.ThrowIfNull(info);
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(codecs);
        int orientation = info.Orientation;
        bool transposed = orientation is >= 5 and <= 8;
        var stored = new SizeI(info.Width, info.Height);
        SizeI oriented = transposed ? Swap(stored) : stored;

        var outputs = new OutputPlan[request.Outputs.Count];
        int targetWidth = 1;
        int targetHeight = 1;
        for (int index = 0; index < outputs.Length; index++)
        {
            ServeOutput output = request.Outputs[index];
            SizeI target = output.Mode switch
            {
                ResizeMode.Fit => Fit(oriented, output.Size, output.AllowUpscale),
                ResizeMode.Cover => output.AllowUpscale
                    ? output.Size
                    : new SizeI(Math.Min(output.Size.Width, oriented.Width), Math.Min(output.Size.Height, oriented.Height)),
                _ => output.Size,
            };
            RefuseAboveFormatMaximum(index, output.FormatId, target);

            SizeI preOrientation = transposed ? Swap(target) : target;
            RectI region =
                output.Mode == ResizeMode.Cover
                    ? CoverRegion(stored, preOrientation)
                    : new RectI(0, 0, stored.Width, stored.Height);
            targetWidth = Math.Max(targetWidth, CeilingCover(preOrientation.Width, stored.Width, region.Width));
            targetHeight = Math.Max(targetHeight, CeilingCover(preOrientation.Height, stored.Height, region.Height));

            CodecCapabilities needed = CodecCapabilities.Encode | (output.Animate ? CodecCapabilities.MultiFrameEncode : 0);
            outputs[index] = new OutputPlan
            {
                Index = index,
                TargetSize = target,
                PreOrientationSize = preOrientation,
                Encoder =
                    codecs.Find(output.FormatId, needed)
                    ?? throw new ArgumentException(
                        $"Output {index} asks for '{output.FormatId}', which no codec of the registry encodes.",
                        nameof(request)
                    ),
                Animated = output.Animate && info.Animation is not null,
            };
        }

        targetWidth = Math.Min(targetWidth, stored.Width);
        targetHeight = Math.Min(targetHeight, stored.Height);
        return new ServePlan
        {
            OrientedSize = oriented,
            Orientation = orientation,
            Outputs = outputs,
            TargetSize =
                targetWidth == stored.Width && targetHeight == stored.Height ? null : new SizeI(targetWidth, targetHeight),
        };
    }

    // The centred crop of the decoded image with the target's aspect ratio, each side at least 1.
    public static RectI CoverRegion(SizeI decoded, SizeI preOrientationTarget)
    {
        long w = decoded.Width;
        long h = decoded.Height;
        long tw = preOrientationTarget.Width;
        long th = preOrientationTarget.Height;
        int width;
        int height;
        if (w * th > h * tw)
        {
            width = (int)Math.Max(1, RoundDivide(h * tw, th));
            height = decoded.Height;
        }
        else
        {
            width = decoded.Width;
            height = (int)Math.Max(1, RoundDivide(w * th, tw));
        }

        return new RectI((decoded.Width - width) / 2, (decoded.Height - height) / 2, width, height);
    }

    private static SizeI Fit(SizeI source, SizeI box, bool upscale)
    {
        long w = source.Width;
        long h = source.Height;
        if (box.Width * h <= box.Height * w)
        {
            if (!upscale && box.Width >= source.Width)
                return source;
            return new SizeI(box.Width, (int)Math.Max(1, RoundDivide(box.Width * h, w)));
        }

        if (!upscale && box.Height >= source.Height)
            return source;
        return new SizeI((int)Math.Max(1, RoundDivide(box.Height * w, h)), box.Height);
    }

    private static void RefuseAboveFormatMaximum(int index, string formatId, SizeI target)
    {
        if (ServingFormatLimits.MaxSide(formatId) is not { } max || (target.Width <= max && target.Height <= max))
            return;
        throw new LimitExceededException(
            string.Create(
                CultureInfo.InvariantCulture,
                $"Output {index} is {target.Width}x{target.Height}, above the largest side of a {formatId} file, {max:N0} pixels."
            )
        );
    }

    // The stored side whose region still holds the target's pixels: ceil(target × stored / region).
    private static int CeilingCover(int target, int stored, int region)
    {
        long product = (long)target * stored;
        return (int)Math.Min(int.MaxValue, (product + region - 1) / region);
    }

    // a / b rounded to nearest, halves away from zero, for a ≥ 0 and b > 0, without forming 2a.
    private static long RoundDivide(long a, long b)
    {
        long quotient = Math.DivRem(a, b, out long remainder);
        return remainder >= b - remainder ? quotient + 1 : quotient;
    }

    private static SizeI Swap(SizeI size) => new(size.Height, size.Width);
}

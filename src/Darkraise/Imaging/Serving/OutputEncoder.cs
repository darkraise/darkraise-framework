using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Xmp;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Serving;

// The encode step's choices for one output: the pixel format, alpha flattening, the kept metadata and the options.
internal static class OutputEncoder
{
    private const int MaxLoopCount = ushort.MaxValue;
    private static readonly TimeSpan MaxWebPDelay = TimeSpan.FromMilliseconds(16_777_215);
    private static readonly TimeSpan MaxGifDelay = TimeSpan.FromMilliseconds(ushort.MaxValue * 10L);
    private static readonly TimeSpan MaxPngDelay = TimeSpan.FromSeconds(ushort.MaxValue);
    private static readonly TimeSpan MaxAvifDelay = TimeSpan.FromMilliseconds(uint.MaxValue);

    // The first encode format with the working format's colour model and sample type, else the first with its colour
    // model, else the first listed. At each step but the last, one that keeps alpha exactly when the working pixels
    // have it and the output's file can carry it comes first, since a codec may list its opaque form before its alpha
    // form.
    public static PixelFormat ChooseFormat(IImageCodec codec, PixelFormat working, string formatId, EncoderOptions? options)
    {
        ArgumentNullException.ThrowIfNull(codec);
        ArgumentException.ThrowIfNullOrEmpty(formatId);
        IReadOnlyList<PixelFormat> formats = codec.EncodeFormats;
        if (formats.Count == 0)
            return working;
        bool wantsAlpha = working.AlphaMode != AlphaMode.None && ServingFormatLimits.CarriesAlpha(formatId, working, options);
        foreach (PixelFormat format in formats)
        {
            if (
                format.ColorModel == working.ColorModel
                && format.SampleType == working.SampleType
                && (format.AlphaMode != AlphaMode.None) == wantsAlpha
            )
            {
                return format;
            }
        }
        foreach (PixelFormat format in formats)
        {
            if (format.ColorModel == working.ColorModel && format.SampleType == working.SampleType)
                return format;
        }
        foreach (PixelFormat format in formats)
        {
            if (format.ColorModel == working.ColorModel && (format.AlphaMode != AlphaMode.None) == wantsAlpha)
                return format;
        }
        foreach (PixelFormat format in formats)
        {
            if (format.ColorModel == working.ColorModel)
                return format;
        }
        return formats[0];
    }

    // The buffer the codec encodes: the working buffer itself when its format is the encode format, else a converted
    // copy, with alpha flattened over the background first when the output's file carries none.
    public static PixelBuffer Prepare(PixelBuffer working, IImageCodec codec, ServeOutput output)
    {
        ArgumentNullException.ThrowIfNull(working);
        ArgumentNullException.ThrowIfNull(output);
        PixelFormat target = ChooseFormat(codec, working.Format, output.FormatId, output.Encoder);
        if (
            working.Format.AlphaMode != AlphaMode.None
            && !ServingFormatLimits.CarriesAlpha(output.FormatId, target, output.Encoder)
        )
            Flatten(working, output.Background);
        if (target == working.Format)
            return working;

        var converted = PixelBuffer.Allocate(working.Width, working.Height, target);
        PixelConverter.ConvertRows(
            working.Format,
            working.GetPlane(0).Span,
            working.GetStride(0),
            target,
            converted.GetPlane(0).Span,
            converted.GetStride(0),
            working.Width,
            working.Height
        );
        return converted;
    }

    // The source's blocks the scope keeps and the codec can hold, with orientation 1 written into EXIF and XMP; never
    // an ICC profile, which only the output's Profile gives.
    public static (ImageMetadata Kept, IReadOnlyList<MetadataWarning> Warnings) Metadata(
        ImageMetadata source,
        MetadataScope scope,
        IImageCodec codec
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(codec);
        var warnings = new List<MetadataWarning>();
        if (scope == MetadataScope.None)
            return (new ImageMetadata(), warnings);

        // Under All an unreadable block is kept as stored, and the rewrite below drops it with its one warning.
        ImageMetadata filtered = MetadataFilter.Filter(
            source with
            {
                IccProfile = null,
            },
            scope,
            scope == MetadataScope.All ? null : warnings
        );
        byte[]? exif = filtered.Exif is { } storedExif ? UprightExif(storedExif, warnings) : null;
        byte[]? xmp = filtered.Xmp is { } storedXmp ? UprightXmp(storedXmp, warnings) : null;
        byte[]? iptc = filtered.Iptc;

        MetadataSupport support = codec.MetadataSupport;
        string format = codec.Format.Id;
        exif = Holdable(exif, support, MetadataSupport.Exif, MetadataWarningKind.Exif, format, warnings);
        xmp = Holdable(xmp, support, MetadataSupport.Xmp, MetadataWarningKind.Xmp, format, warnings);
        iptc = Holdable(iptc, support, MetadataSupport.Iptc, MetadataWarningKind.Iptc, format, warnings);
        return (new ImageMetadata(null, exif, xmp, iptc), warnings);
    }

    // The caller's options, or the base record, with the kept metadata, the output's profile and, for an animated
    // output, its loop count clamped to the format's range.
    public static EncoderOptions Options(ServeOutput output, ImageMetadata kept, int? loopCount)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(kept);
        EncoderOptions options = output.Encoder ?? new EncoderOptions();
        if (loopCount is { } loops)
        {
            int clamped = Math.Clamp(loops, 0, MaxLoopCount);
            options = options switch
            {
                WebPEncoderOptions webp => webp with { LoopCount = clamped },
                GifEncoderOptions gif => gif with { LoopCount = clamped },
                PngEncoderOptions png => png with { LoopCount = Math.Max(0, loops) },
                AvifEncoderOptions avif => avif with { LoopCount = Math.Max(0, loops) },
                _ => output.FormatId switch
                {
                    "webp" => new WebPEncoderOptions { LoopCount = clamped },
                    "gif" => new GifEncoderOptions { LoopCount = clamped },
                    "png" => new PngEncoderOptions { LoopCount = Math.Max(0, loops) },
                    "avif" => new AvifEncoderOptions { LoopCount = Math.Max(0, loops) },
                    _ => options,
                },
            };
        }

        byte[]? icc = output.Profile?.ToIcc().ToArray();
        return options with { Metadata = kept with { IccProfile = icc } };
    }

    // A source frame's delay within the range the output's file can hold.
    public static TimeSpan Delay(string formatId, TimeSpan delay)
    {
        if (delay < TimeSpan.Zero)
            return TimeSpan.Zero;
        TimeSpan max = formatId switch
        {
            "webp" => MaxWebPDelay,
            "gif" => MaxGifDelay,
            "png" => MaxPngDelay,
            "avif" => MaxAvifDelay,
            _ => TimeSpan.MaxValue,
        };
        return delay > max ? max : delay;
    }

    private static byte[]? UprightExif(byte[] exif, List<MetadataWarning> warnings)
    {
        if (!Parses(new ImageMetadata(Exif: exif), set => set.Exif is { IsIncomplete: false }))
        {
            warnings.Add(
                Dropped(MetadataWarningKind.Exif, "The EXIF block does not parse, so its orientation cannot be set to 1.")
            );
            return null;
        }
        return ExifOrientation.Stamp(exif, 1);
    }

    private static byte[]? UprightXmp(byte[] xmp, List<MetadataWarning> warnings)
    {
        XmpPacket? packet = null;
        _ = Parses(new ImageMetadata(Xmp: xmp), set => (packet = set.Xmp) is { IsIncomplete: false });
        if (packet is not { IsIncomplete: false } parsed)
        {
            warnings.Add(
                Dropped(MetadataWarningKind.Xmp, "The XMP packet does not parse, so its orientation cannot be set to 1.")
            );
            return null;
        }
        return parsed.Set(MwgSlots.Tiff, "Orientation", XmpProperty.Simple("1")).ToBytes(padding: 0);
    }

    private static bool Parses(ImageMetadata block, Func<MetadataSet, bool> complete)
    {
        try
        {
            return complete(MetadataReader.Parse(block));
        }
        catch (FileFormatException)
        {
            return false;
        }
    }

    private static byte[]? Holdable(
        byte[]? block,
        MetadataSupport support,
        MetadataSupport needed,
        MetadataWarningKind kind,
        string formatId,
        List<MetadataWarning> warnings
    )
    {
        if (block is null || (support & needed) != 0)
            return block;
        warnings.Add(Dropped(kind, $"A {formatId} file cannot hold the {kind} block, so it was dropped."));
        return null;
    }

    private static MetadataWarning Dropped(MetadataWarningKind kind, string message) => new(kind, 0, "", message);

    // Composites straight or premultiplied alpha over the background's colour, in place; the result is opaque.
    private static void Flatten(PixelBuffer buffer, Darkraise.Imaging.Primitives.ColorRgba background)
    {
        PixelFormat format = buffer.Format;
        int channels = format.ChannelCount;
        int alpha = format.AlphaFirst ? 0 : channels - 1;
        int first = format.AlphaFirst ? 1 : 0;
        double[] colour =
            format.ColorModel == ColorModel.Gray
                ? [((0.299 * background.R) + (0.587 * background.G) + (0.114 * background.B)) / 255.0]
            : format.ChannelOrder == ChannelOrder.Bgr ? [background.B / 255.0, background.G / 255.0, background.R / 255.0]
            : [background.R / 255.0, background.G / 255.0, background.B / 255.0];
        if (colour.Length != channels - 1)
            throw new CodecUnavailableException($"Serving cannot flatten the alpha of {format} pixels.");

        bool premultiplied = format.AlphaMode == AlphaMode.Premultiplied;
        for (int y = 0; y < buffer.Height; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            switch (format.SampleType)
            {
                case SampleType.UInt8:
                    FlattenRow(row, buffer.Width, channels, alpha, first, colour, premultiplied);
                    break;
                case SampleType.UInt16:
                    FlattenRow(
                        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, ushort>(row),
                        buffer.Width,
                        channels,
                        alpha,
                        first,
                        colour,
                        premultiplied
                    );
                    break;
                case SampleType.Float16:
                    FlattenFloatRow(
                        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, Half>(row),
                        buffer.Width,
                        channels,
                        alpha,
                        first,
                        colour,
                        premultiplied
                    );
                    break;
                default:
                    FlattenFloatRow(
                        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, float>(row),
                        buffer.Width,
                        channels,
                        alpha,
                        first,
                        colour,
                        premultiplied
                    );
                    break;
            }
        }
    }

    private static void FlattenFloatRow<T>(
        Span<T> row,
        int width,
        int channels,
        int alpha,
        int first,
        double[] colour,
        bool premultiplied
    )
        where T : unmanaged, System.Numerics.IBinaryFloatingPointIeee754<T>
    {
        for (int x = 0; x < width; x++)
        {
            Span<T> pixel = row.Slice(x * channels, channels);
            double a = double.CreateTruncating(pixel[alpha]);
            a = a > 0 ? Math.Min(a, 1) : 0; // NaN is 0
            for (int c = 0; c < colour.Length; c++)
            {
                double value = double.CreateTruncating(pixel[first + c]);
                pixel[first + c] = T.CreateTruncating((premultiplied ? value : value * a) + (colour[c] * (1 - a)));
            }
            pixel[alpha] = T.One;
        }
    }

    private static void FlattenRow<T>(
        Span<T> row,
        int width,
        int channels,
        int alpha,
        int first,
        double[] colour,
        bool premultiplied
    )
        where T : unmanaged, System.Numerics.IBinaryInteger<T>
    {
        uint max = typeof(T) == typeof(byte) ? byte.MaxValue : ushort.MaxValue;
        for (int x = 0; x < width; x++)
        {
            Span<T> pixel = row.Slice(x * channels, channels);
            uint a = uint.CreateTruncating(pixel[alpha]);
            uint rest = max - a;
            for (int c = 0; c < colour.Length; c++)
            {
                uint value = uint.CreateTruncating(pixel[first + c]);
                uint back = (uint)Math.Round(colour[c] * max, MidpointRounding.AwayFromZero);
                uint mixed = premultiplied
                    ? Math.Min(max, value + (((back * rest) + (max / 2)) / max))
                    : ((value * a) + (back * rest) + (max / 2)) / max;
                pixel[first + c] = T.CreateTruncating(mixed);
            }
            pixel[alpha] = T.CreateTruncating(max);
        }
    }
}

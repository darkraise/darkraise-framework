using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color.Icc;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Color;

/// <summary>
/// Converts the rows of an image to a target colour profile before passing them on. The source profile is the
/// header's ICC profile, parsed under <see cref="ColorConversionOptions.Limits"/>. Without one, RGB and gray pixels
/// are taken as sRGB, Lab pixels as D50 Lab and CMYK pixels as
/// <see cref="ColorConversionOptions.DefaultCmykProfile"/>; CMYK pixels with neither are converted with the ink formula
/// of <see cref="PixelConverter"/>, whose result is sRGB and is converted on to the target. A profile that cannot be
/// used is set aside the same way, unless <see cref="ColorConversionOptions.StrictProfiles"/> asks for a failure.
/// </summary>
/// <remarks>
/// The inner sink's header carries the target format and the target profile's bytes (none for sRGB). With
/// <see cref="ColorConversionOptions.TargetFormat"/> null the target format has the source's sample type (16-bit for
/// an XYZ target from 8-bit pixels) and alpha mode; between two RGB-model formats it keeps the source's channel order
/// and alpha position, and otherwise its channels are in the target's own order with alpha last. A sink converts one
/// image per <see cref="Begin"/> and may begin another.
/// </remarks>
public sealed class ColorConvertingSink : IFormatChoosingSink
{
    private const int BandRows = 256;

    private readonly IPixelSink _inner;
    private readonly ColorProfile _target;
    private readonly ColorConversionOptions _options;
    private readonly CancellationToken _cancellationToken;
    private readonly Func<byte[], ColorProfile>? _parseSource;

    private bool _begun;
    private bool _passThrough;
    private int _width;
    private PixelFormat _sourceFormat;
    private PixelFormat _targetFormat;

    // Set when the rows first go through PixelConverter, whose result is sRGB: gray replicated to red, green and
    // blue, or CMYK through the ink formula. It is the target format when no transform follows.
    private PixelFormat? _srgbFormat;
    private ColorTransform? _transform;

    /// <summary>Creates a sink that converts each image it begins to <paramref name="target"/>.</summary>
    /// <param name="inner">Receives the converted rows.</param>
    /// <param name="target">The profile to convert to.</param>
    /// <param name="options">The intent, target format and profile handling; the defaults when null.</param>
    /// <exception cref="ArgumentException">
    /// <see cref="ColorConversionOptions.TargetFormat"/> does not hold the target's colour model, or
    /// <see cref="ColorConversionOptions.DefaultCmykProfile"/> is not a CMYK profile.
    /// </exception>
    /// <exception cref="NotSupportedException">The target is an XYZ profile and the target format is 8-bit.</exception>
    public ColorConvertingSink(IPixelSink inner, ColorProfile target, ColorConversionOptions? options = null)
        : this(inner, target, options, CancellationToken.None) { }

    // The token is checked once per band of at most 256 rows. A decode is cancelled through the decoder's own token,
    // so only the entry points that own the whole conversion pass one.
    internal ColorConvertingSink(
        IPixelSink inner,
        ColorProfile target,
        ColorConversionOptions? options,
        CancellationToken cancellationToken
    )
        : this(inner, target, options, parseSource: null, cancellationToken) { }

    // parseSource stands in for ColorProfile.Parse of the header's profile, so a caller converting one source through
    // several sinks parses its profile once; it throws what Parse throws.
    internal ColorConvertingSink(
        IPixelSink inner,
        ColorProfile target,
        ColorConversionOptions? options,
        Func<byte[], ColorProfile>? parseSource,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(target);
        options ??= ColorConversionOptions.Default;
        if (options.TargetFormat is { } format)
            _ = PixelCodec.Of(format, target, nameof(options));
        if (options.DefaultCmykProfile is { ColorSpace: not ColorSpaceClass.Cmyk } other)
            throw new ArgumentException($"The default CMYK profile is a {other.ColorSpace} profile.", nameof(options));
        _inner = inner;
        _target = target;
        _options = options;
        _cancellationToken = cancellationToken;
        _parseSource = parseSource;
    }

    /// <summary>
    /// What the conversion did with the profile of the image last begun; before the first image begins it reads
    /// <see cref="ColorConversionOutcome.Converted"/>, which then means nothing.
    /// </summary>
    public ColorConversionOutcome Outcome { get; private set; }

    /// <summary>
    /// Why the embedded profile of the image last begun was set aside: the parse failure's message, or the mismatch
    /// named. Null when the image had no profile or its profile was used.
    /// </summary>
    public string? IgnoredProfileReason { get; private set; }

    /// <inheritdoc />
    /// <remarks>The sink takes the image's native format, so the stored pixels are what is converted.</remarks>
    public PixelFormat ChooseFormat(PixelFormat native, IReadOnlyList<PixelFormat> available)
    {
        ArgumentNullException.ThrowIfNull(available);
        return native;
    }

    /// <inheritdoc />
    /// <exception cref="CodecUnavailableException">
    /// The header's format is planar or YCbCr, or it is a CMYK format the ink formula does not read (floating point,
    /// or with alpha) and the image has no usable profile.
    /// </exception>
    /// <exception cref="FileFormatException">
    /// With <see cref="ColorConversionOptions.StrictProfiles"/>, what <see cref="ColorProfile.Parse"/> throws for the
    /// header's profile, or <see cref="UnsupportedFormatException"/> when the profile is for another colour model
    /// than the pixels' or has no conversion from its device values.
    /// </exception>
    /// <exception cref="UnsupportedFormatException">The target has no conversion to its device values for the intent.</exception>
    public void Begin(ImageHeader header)
    {
        ArgumentNullException.ThrowIfNull(header);
        _begun = false;
        PixelFormat format = header.Format;
        if (format.Layout != Pixels.PixelLayout.Interleaved || format.ColorModel == ColorModel.YCbCr)
            throw new CodecUnavailableException($"No colour conversion from {format}: its pixels are not interleaved colour.");

        string? reason = null;
        ColorProfile? source = null;
        if (header.IccProfile is { } icc)
        {
            try
            {
                ColorProfile parsed = _parseSource is null
                    ? ColorProfile.Parse(icc, _options.Limits, _cancellationToken)
                    : _parseSource(icc);
                source = Usable(parsed, format);
            }
            catch (FileFormatException ex) when (!_options.StrictProfiles)
            {
                reason = ex.Message;
            }
        }

        ColorConversionOutcome outcome;
        bool viaSrgb = false;
        if (source is not null)
        {
            outcome = source.Id == _target.Id ? ColorConversionOutcome.AlreadyInTarget : ColorConversionOutcome.Converted;
        }
        else
        {
            switch (format.ColorModel)
            {
                case ColorModel.Cmyk:
                    source = _options.DefaultCmykProfile;
                    viaSrgb = source is null;
                    break;
                case ColorModel.Lab:
                    source = ColorProfile.LabD50;
                    break;
                case ColorModel.Gray:
                    viaSrgb = true;
                    break;
                default:
                    source = ColorProfile.SRgb;
                    break;
            }
            outcome =
                viaSrgb && format.ColorModel == ColorModel.Cmyk ? ColorConversionOutcome.FormulaCmyk
                : reason is not null ? ColorConversionOutcome.ProfileIgnored
                : ColorConversionOutcome.AssumedDefault;
        }

        PixelFormat targetFormat = _options.TargetFormat ?? DefaultTargetFormat(format, _target);
        bool targetIsSrgb = _target.Id == ColorProfileId.SRgb;
        PixelFormat? srgbFormat = null;
        ColorTransform? transform = null;
        bool passThrough = false;
        if (source is null)
        {
            PixelFormat converted = targetIsSrgb ? targetFormat : DefaultTargetFormat(format, ColorProfile.SRgb);
            if (!PixelConverter.CanConvert(format, converted))
                throw new CodecUnavailableException($"No colour conversion from {format} pixels without a usable profile.");
            srgbFormat = converted;
            if (!targetIsSrgb)
                transform = ColorTransform.Create(ColorProfile.SRgb, converted, _target, targetFormat, _options);
        }
        else if (source.Id == _target.Id && format == targetFormat)
        {
            passThrough = true;
        }
        else
        {
            transform = ColorTransform.Create(source, format, _target, targetFormat, _options);
        }

        Outcome = outcome;
        IgnoredProfileReason = reason;
        _sourceFormat = format;
        _targetFormat = targetFormat;
        _srgbFormat = srgbFormat;
        _transform = transform;
        _passThrough = passThrough;
        _width = header.Extent.Width;
        _inner.Begin(header with { Format = targetFormat, IccProfile = targetIsSrgb ? null : _target.ToIcc().ToArray() });
        _begun = true;
    }

    /// <inheritdoc />
    /// <exception cref="InvalidOperationException"><see cref="Begin"/> has not been called.</exception>
    public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
    {
        if (!_begun)
            throw new InvalidOperationException("WriteRows was called before Begin.");

        if (_passThrough)
        {
            _cancellationToken.ThrowIfCancellationRequested();
            _inner.WriteRows(plane, y, rowCount, rows, stride);
            return;
        }

        int bandRows = Math.Min(rowCount, BandRows);
        if (bandRows <= 0)
            return;
        int sourceRow = _sourceFormat.MinStride(0, _width);
        int targetStride = _targetFormat.MinStride(0, _width);
        int srgbStride = _srgbFormat is { } srgb && _transform is not null ? srgb.MinStride(0, _width) : 0;
        byte[] band = CodecBuffers.Rent(checked(targetStride * bandRows));
        byte[]? staged = srgbStride > 0 ? CodecBuffers.Rent(checked(srgbStride * bandRows)) : null;
        try
        {
            for (int done = 0; done < rowCount; done += bandRows)
            {
                _cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(bandRows, rowCount - done);
                ReadOnlySpan<byte> input = rows[(done * stride)..];
                Span<byte> output = band.AsSpan(0, targetStride * count);
                if (_srgbFormat is not { } converted)
                {
                    for (int r = 0; r < count; r++)
                        _transform!.Transform(input.Slice(r * stride, sourceRow), output.Slice(r * targetStride), _width);
                }
                else if (staged is null)
                {
                    PixelConverter.ConvertRows(_sourceFormat, input, stride, converted, output, targetStride, _width, count);
                }
                else
                {
                    Span<byte> stage = staged.AsSpan(0, srgbStride * count);
                    PixelConverter.ConvertRows(_sourceFormat, input, stride, converted, stage, srgbStride, _width, count);
                    _transform!.Transform(stage, output, _width * count);
                }
                _inner.WriteRows(plane, y + done, count, output, targetStride);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
            if (staged is not null)
                CodecBuffers.Return(staged);
        }
    }

    // Whether the profile's colour space is the one the format's samples hold.
    internal static bool Describes(ColorProfile profile, PixelFormat format) =>
        profile.ColorSpace switch
        {
            ColorSpaceClass.Gray => format.ColorModel == ColorModel.Gray,
            ColorSpaceClass.Cmyk => format.ColorModel == ColorModel.Cmyk,
            ColorSpaceClass.Lab => format.ColorModel == ColorModel.Lab,
            ColorSpaceClass.Xyz => format.ColorModel == ColorModel.Rgb && format.SampleType != SampleType.UInt8,
            _ => format.ColorModel == ColorModel.Rgb,
        };

    // The profile when the pixels can be converted from it; otherwise the failure a strict conversion reports.
    private ColorProfile Usable(ColorProfile profile, PixelFormat format)
    {
        if (!Describes(profile, format))
            throw new UnsupportedFormatException($"The embedded {profile.ColorSpace} profile does not describe {format} pixels.");
        if (!profile.CanBeSource(_options.Intent))
        {
            throw new UnsupportedFormatException(
                $"The embedded profile has no conversion from its device values for the {_options.Intent} intent."
            );
        }
        return profile;
    }

    // The bytes one image costs this sink converting rows of `width` pixels to an RGB display profile: the target band
    // and the sRGB staging band, each at most BandRows rows at its pooled length, the transform's tables (the largest,
    // a four-input fast table, is 17^4 nodes of four floats) and the sink's own objects.
    internal static long MemoryBound(PixelFormat format, int width)
    {
        int sampleBytes = format.SampleType switch
        {
            SampleType.UInt8 => 1,
            SampleType.Float32 => 4,
            _ => 2,
        };
        int rgbBytes = (3 + (format.AlphaMode == AlphaMode.None ? 0 : 1)) * sampleBytes;
        long band = RentedLength.Of((long)rgbBytes * width * BandRows);
        return (2 * band) + TransformBytes;
    }

    private const long TransformBytes = 2 * 1024 * 1024;

    private static PixelFormat DefaultTargetFormat(PixelFormat source, ColorProfile target)
    {
        ColorModel model = target.ColorSpace switch
        {
            ColorSpaceClass.Gray => ColorModel.Gray,
            ColorSpaceClass.Cmyk => ColorModel.Cmyk,
            ColorSpaceClass.Lab => ColorModel.Lab,
            _ => ColorModel.Rgb,
        };
        SampleType sample =
            target.ColorSpace == ColorSpaceClass.Xyz && source.SampleType == SampleType.UInt8
                ? SampleType.UInt16
                : source.SampleType;
        bool bothRgb = model == ColorModel.Rgb && source.ColorModel == ColorModel.Rgb;
        ChannelOrder order =
            model != ColorModel.Rgb ? ChannelOrder.None
            : bothRgb ? source.ChannelOrder
            : ChannelOrder.Rgb;
        return new PixelFormat(model, sample, source.AlphaMode, order, alphaFirst: bothRgb && source.AlphaFirst);
    }
}

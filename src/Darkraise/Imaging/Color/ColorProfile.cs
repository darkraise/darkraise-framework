using System.Buffers.Binary;
using Darkraise.Imaging.Color.Icc;
using Darkraise.IO;

namespace Darkraise.Imaging.Color;

/// <summary>The colour space of a profile's device values, or of its connection space.</summary>
public enum ColorSpaceClass : byte
{
    /// <summary>Red, green and blue.</summary>
    Rgb,

    /// <summary>One gray channel.</summary>
    Gray,

    /// <summary>Cyan, magenta, yellow and black ink.</summary>
    Cmyk,

    /// <summary>CIE L*a*b*.</summary>
    Lab,

    /// <summary>CIE XYZ.</summary>
    Xyz,
}

/// <summary>
/// A colour profile: a built-in (<see cref="SRgb"/>, <see cref="AdobeRgbCompatible"/>, <see cref="DisplayP3"/>,
/// <see cref="LabD50"/>) or an ICC v2 or v4 profile read by <see cref="Parse"/>. <see cref="ColorTransform.Create"/>
/// converts between any two.
/// </summary>
public sealed class ColorProfile
{
    // Before the built-ins below: static fields are initialised in the order they are written.
    private static readonly Version BuiltInVersion = new(4, 4, 0);

    private readonly Matrix3 _rgbToXyz;
    private readonly ToneCurveSet _trc;
    private readonly bool _hasMatrix;

    // What ToIcc returns for a profile without bytes of its own, written on first use.
    private byte[]? _written;
    private IccProfileData? _writtenData;

    // A profile given by its parts, as the matrix built-ins are: only an RGB one has the matrix and the curves.
    internal ColorProfile(
        ColorProfileId id,
        string description,
        ColorSpaceClass colorSpace,
        Matrix3 rgbToXyz,
        ReadOnlyMemory<byte> iccBytes,
        ToneCurveSet trc
    )
    {
        Id = id;
        Description = description;
        ColorSpace = colorSpace;
        IccBytes = iccBytes;
        Version = BuiltInVersion;
        ProfileClass = ProfileClass.Display;
        ConnectionSpace = ColorSpaceClass.Xyz;
        HeaderIntent = RenderingIntent.Perceptual;
        IsMatrixShaper = colorSpace == ColorSpaceClass.Rgb;
        _rgbToXyz = rgbToXyz;
        _trc = trc;
        _hasMatrix = IsMatrixShaper;
    }

    // A profile the ICC reader parsed.
    internal ColorProfile(IccProfileData data)
    {
        Data = data;
        Id = new ColorProfileId(IccReader.ContentId(data.Bytes.Span));
        Description = data.Description;
        IccBytes = data.Bytes;
        Version = new Version((int)(data.Version >> 24), (int)((data.Version >> 20) & 0xF), (int)((data.Version >> 16) & 0xF));
        ProfileClass = data.DeviceClass switch
        {
            IccSignature.InputClass => ProfileClass.Input,
            IccSignature.OutputClass => ProfileClass.Output,
            IccSignature.ColorSpaceClass => ProfileClass.ColorSpace,
            _ => ProfileClass.Display,
        };
        ColorSpace = SpaceOf(data.ColorSpace);
        ConnectionSpace = SpaceOf(data.ConnectionSpace);
        HeaderIntent =
            data.HeaderIntent <= (uint)RenderingIntent.AbsoluteColorimetric
                ? (RenderingIntent)data.HeaderIntent
                : RenderingIntent.Perceptual;
        GrayTrc = data.GrayTrc;

        // ICC stores colourants adapted to the D50 connection space; the matrix here is D65, as every built-in's is.
        IsMatrixShaper = data.Colorants is not null;
        _hasMatrix = IsMatrixShaper;
        _rgbToXyz = data.Colorants is { } colorants ? Matrix3.BradfordD50ToD65.Multiply(colorants) : Matrix3.SRgbToXyz;
        _trc = data.Trc ?? ToneCurveSet.Srgb;
    }

    // A built-in that links through tables: it is read from the bytes ToIcc returns and keeps its own id and no
    // bytes, as the matrix built-ins do.
    private ColorProfile(ColorProfileId id, byte[] written)
        : this(IccReader.Read(written, ColorProfileLimits.Default, CancellationToken.None))
    {
        Id = id;
        IccBytes = ReadOnlyMemory<byte>.Empty;
        _written = written;
    }

    /// <summary>
    /// Parses an ICC profile: version 2 or 4; an input, display, output or colour-space profile; gray, RGB, CMYK, Lab
    /// or XYZ device values; a matrix with tone curves or lookup tables. The profile keeps <paramref name="icc"/>
    /// without copying it. Bytes equal to a built-in's <see cref="ToIcc"/> give that built-in itself.
    /// </summary>
    /// <param name="icc">The profile's bytes.</param>
    /// <param name="limits">The largest profile and tag count accepted; the defaults when null.</param>
    /// <param name="cancellationToken">Checked once per tag.</param>
    /// <exception cref="LimitExceededException">The profile is over a limit; nothing was allocated for it.</exception>
    /// <exception cref="MalformedFileException">The bytes are not a profile, or a lookup table does not fit its tag.</exception>
    /// <exception cref="UnsupportedFormatException">
    /// The version, class or colour space is not one of those above, or the profile has neither its three colourants
    /// nor a lookup table.
    /// </exception>
    public static ColorProfile Parse(
        ReadOnlyMemory<byte> icc,
        ColorProfileLimits? limits = null,
        CancellationToken cancellationToken = default
    )
    {
        limits ??= ColorProfileLimits.Default;
        return BuiltInOf(icc.Span, limits) ?? new ColorProfile(IccReader.Read(icc, limits, cancellationToken));
    }

    /// <summary>
    /// The profile as ICC bytes: the bytes a parsed profile was read from, and for a built-in a version 4 profile
    /// (a display profile with its colourants and parametric curves; <see cref="LabD50"/> a colour-space profile
    /// with identity tables). A built-in's bytes are the same on every call and in every process, and
    /// <see cref="Parse"/> of them returns the built-in.
    /// </summary>
    public ReadOnlyMemory<byte> ToIcc()
    {
        if (!IccBytes.IsEmpty)
            return IccBytes;
        byte[]? written = Volatile.Read(ref _written);
        if (written is null)
        {
            written = IccWriter.Write(this);
            written = Interlocked.CompareExchange(ref _written, written, null) ?? written;
        }
        return written;
    }

    /// <summary>
    /// The profile's identity: a built-in's name, or for a parsed profile an id derived from its bytes, so two
    /// parses of the same bytes have equal ids.
    /// </summary>
    public ColorProfileId Id { get; }

    /// <summary>The profile's description: its <c>desc</c> tag for a parsed profile.</summary>
    public string Description { get; }

    /// <summary>The colour space of the profile's device values.</summary>
    public ColorSpaceClass ColorSpace { get; }

    /// <summary>The bytes a parsed profile was read from; empty for a built-in, whose bytes <see cref="ToIcc"/> writes.</summary>
    public ReadOnlyMemory<byte> IccBytes { get; } // empty for built-ins

    /// <summary>The ICC version the profile declares: 4.4 for a built-in.</summary>
    public Version Version { get; }

    /// <summary>The device class the profile declares: a display for a built-in.</summary>
    public ProfileClass ProfileClass { get; }

    /// <summary>The profile's connection space: <see cref="ColorSpaceClass.Xyz"/> or <see cref="ColorSpaceClass.Lab"/>.</summary>
    public ColorSpaceClass ConnectionSpace { get; }

    /// <summary>
    /// The rendering intent the profile's header names, which a conversion does not follow: it takes its intent from
    /// its options. A value ICC does not define reads as <see cref="RenderingIntent.Perceptual"/>.
    /// </summary>
    public RenderingIntent HeaderIntent { get; }

    /// <summary>True for an RGB profile that holds its three colourants: a matrix with tone curves.</summary>
    public bool IsMatrixShaper { get; }

    /// <summary>
    /// Whether a conversion under <paramref name="intent"/> can read pixels in this profile: it holds the intent's
    /// <c>A2B</c> table or the perceptual one, or a matrix with tone curves, or a gray curve.
    /// </summary>
    /// <param name="intent">The rendering intent of the conversion.</param>
    public bool CanBeSource(RenderingIntent intent) => IccLink.HasInputSide(this, IccLink.DataOf(this), intent);

    /// <summary>
    /// Whether a conversion under <paramref name="intent"/> can write pixels in this profile: it holds the intent's
    /// <c>B2A</c> table or the perceptual one, or a matrix with tone curves, or a gray curve.
    /// </summary>
    /// <param name="intent">The rendering intent of the conversion.</param>
    public bool CanBeTarget(RenderingIntent intent) => IccLink.HasOutputSide(this, IccLink.DataOf(this), intent);

    /// <summary>Linear RGB to XYZ relative to D65. Only a matrix profile has one.</summary>
    internal Matrix3 RgbToXyz => _hasMatrix ? _rgbToXyz : throw NoMatrix();

    // The profile's own transfer characteristic. Conversions decode with the source's and re-encode
    // with the destination's; before this existed both ends used sRGB's, which silently mis-decoded
    // every wide-gamut document on the one path that converts (ExportService).
    internal ToneCurveSet Trc => _hasMatrix ? _trc : throw NoMatrix();

    /// <summary>A gray profile's <c>kTRC</c> curve, sRGB's when the profile has none; null for any other profile.</summary>
    internal ToneCurve? GrayTrc { get; }

    // What the ICC reader parsed; null for a matrix built-in.
    internal IccProfileData? Data { get; }

    // What the ICC reader makes of ToIcc's bytes, for a profile without parsed data whose curves can be written.
    internal IccProfileData? WrittenData
    {
        get
        {
            IccProfileData? data = Volatile.Read(ref _writtenData);
            if (data is null && Data is null && IccWriter.CanWrite(this))
            {
                data = IccReader.Read(ToIcc(), ColorProfileLimits.Default, CancellationToken.None);
                Volatile.Write(ref _writtenData, data);
            }
            return data;
        }
    }

    private static ColorSpaceClass SpaceOf(uint signature) =>
        signature switch
        {
            IccSignature.Gray => ColorSpaceClass.Gray,
            IccSignature.Cmyk => ColorSpaceClass.Cmyk,
            IccSignature.Lab => ColorSpaceClass.Lab,
            IccSignature.Xyz => ColorSpaceClass.Xyz,
            _ => ColorSpaceClass.Rgb,
        };

    // The built-in whose written bytes these are, unless the limits would refuse them as they would any profile.
    private static ColorProfile? BuiltInOf(ReadOnlySpan<byte> icc, ColorProfileLimits limits)
    {
        if (icc.Length > limits.MaxProfileBytes)
            return null;
        foreach (ColorProfile builtIn in BuiltIns)
        {
            ReadOnlySpan<byte> written = builtIn.ToIcc().Span;
            if (icc.SequenceEqual(written))
                return BinaryPrimitives.ReadUInt32BigEndian(written[128..]) <= limits.MaxTags ? builtIn : null;
        }
        return null;
    }

    private static InvalidOperationException NoMatrix() =>
        new("The profile is not a matrix profile: it has no matrix and no tone curves.");

    // Canonical built-ins (canon #1): stable ids so cross-stage references and .dfp resolve. They carry
    // synthetic matrices and no ICC bytes; the ids stay byte-stable (doc 03).
    /// <summary>sRGB (IEC 61966-2-1): its primaries and its piecewise transfer function.</summary>
    public static readonly ColorProfile SRgb = new(
        ColorProfileId.SRgb,
        "sRGB IEC61966-2.1",
        ColorSpaceClass.Rgb,
        Matrix3.SRgbToXyz,
        ReadOnlyMemory<byte>.Empty,
        ToneCurveSet.Srgb
    );

    // Adobe RGB (1998) is the one built-in whose transfer function is NOT sRGB's: the specification
    // states 2 + 51/256 = 2.19921875, not the 2.2 it is usually rounded to.
    /// <summary>Adobe RGB (1998) compatible: its primaries and a gamma of 563/256.</summary>
    public static readonly ColorProfile AdobeRgbCompatible = new(
        new ColorProfileId("Adobe RGB (1998) compatible"),
        "Adobe RGB (1998) compatible",
        ColorSpaceClass.Rgb,
        // Its power curve is steep enough at black to turn the rounding of the stored colourants into 257 levels of 65535,
        // so the built-in uses what a reader of its written bytes uses.
        IccWriter.AsStored(Matrix3.AdobeRgbToXyz),
        ReadOnlyMemory<byte>.Empty,
        ToneCurveSet.Uniform(new GammaToneCurve(563f / 256f))
    );

    // Display P3 shares sRGB's transfer function and differs only in its primaries. Giving it a pure
    // gamma here would be invisible in a round trip and wrong in each single direction.
    /// <summary>Display P3: the DCI-P3 primaries with a D65 white and sRGB's transfer function.</summary>
    public static readonly ColorProfile DisplayP3 = new(
        new ColorProfileId("Display P3"),
        "Display P3",
        ColorSpaceClass.Rgb,
        Matrix3.DisplayP3ToXyz,
        ReadOnlyMemory<byte>.Empty,
        ToneCurveSet.Srgb
    );

    /// <summary>
    /// CIE L*a*b* relative to D50, the Lab of ICC's connection space: what Lab pixels without a profile are taken
    /// to be. It can be the source or the target of a conversion at every rendering intent.
    /// </summary>
    public static readonly ColorProfile LabD50 = new(new ColorProfileId("Lab D50"), IccWriter.LabD50("Lab D50"));

    // After the built-ins it lists.
    private static readonly ColorProfile[] BuiltIns = [SRgb, AdobeRgbCompatible, DisplayP3, LabD50];
}

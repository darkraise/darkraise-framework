using Darkraise.Imaging.Color.Icc;

namespace Darkraise.Imaging.Color;

public enum ColorSpaceClass : byte
{
    Rgb,
    Gray,
    Cmyk,
}

public sealed class ColorProfile
{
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
        RgbToXyz = rgbToXyz;
        IccBytes = iccBytes;
        Trc = trc;
    }

    // A profile the ICC reader parsed. Until the reader fills in the colourants and curves, the matrix members hold
    // sRGB's, as they do for every profile that is not a matrix profile.
    internal ColorProfile(IccProfileData data)
        : this(
            new ColorProfileId(IccReader.ContentId(data.Bytes.Span)),
            "Embedded ICC profile",
            data.ColorSpace switch
            {
                IccSignature.Gray => ColorSpaceClass.Gray,
                IccSignature.Cmyk => ColorSpaceClass.Cmyk,
                _ => ColorSpaceClass.Rgb,
            },
            Matrix3.SRgbToXyz,
            data.Bytes,
            ToneCurveSet.Srgb
        )
    {
        Data = data;
    }

    public ColorProfileId Id { get; }
    public string Description { get; }
    public ColorSpaceClass ColorSpace { get; }
    public ReadOnlyMemory<byte> IccBytes { get; } // empty for built-ins
    internal Matrix3 RgbToXyz { get; }

    // The profile's own transfer characteristic. Conversions decode with the source's and re-encode
    // with the destination's; before this existed both ends used sRGB's, which silently mis-decoded
    // every wide-gamut document on the one path that converts (ExportService).
    internal ToneCurveSet Trc { get; }

    // What the ICC reader parsed; null for a built-in and for a profile the older reader made.
    internal IccProfileData? Data { get; }

    // Canonical built-ins (canon #1): stable ids so cross-stage references and .dfp resolve. They carry
    // synthetic matrices and no ICC bytes; the ids stay byte-stable (doc 03).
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
    public static readonly ColorProfile AdobeRgbCompatible = new(
        new ColorProfileId("Adobe RGB (1998) compatible"),
        "Adobe RGB (1998) compatible",
        ColorSpaceClass.Rgb,
        Matrix3.AdobeRgbToXyz,
        ReadOnlyMemory<byte>.Empty,
        ToneCurveSet.Uniform(new GammaToneCurve(563f / 256f))
    );

    // Display P3 shares sRGB's transfer function and differs only in its primaries. Giving it a pure
    // gamma here would be invisible in a round trip and wrong in each single direction.
    public static readonly ColorProfile DisplayP3 = new(
        new ColorProfileId("Display P3"),
        "Display P3",
        ColorSpaceClass.Rgb,
        Matrix3.DisplayP3ToXyz,
        ReadOnlyMemory<byte>.Empty,
        ToneCurveSet.Srgb
    );
}

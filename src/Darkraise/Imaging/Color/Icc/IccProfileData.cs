namespace Darkraise.Imaging.Color.Icc;

/// <summary>The four-byte signatures of ICC.1 that the reader and the linker use.</summary>
internal static class IccSignature
{
    public const uint Acsp = 0x61637370;

    public const uint Rgb = 0x52474220;
    public const uint Gray = 0x47524159;
    public const uint Cmyk = 0x434D594B;
    public const uint Lab = 0x4C616220;
    public const uint Xyz = 0x58595A20;

    public const uint InputClass = 0x73636E72;
    public const uint DisplayClass = 0x6D6E7472;
    public const uint OutputClass = 0x70727472;
    public const uint ColorSpaceClass = 0x73706163;
    public const uint LinkClass = 0x6C696E6B;
    public const uint AbstractClass = 0x61627374;
    public const uint NamedColorClass = 0x6E6D636C;

    public const uint Description = 0x64657363;
    public const uint MediaWhitePoint = 0x77747074;
    public const uint ChromaticAdaptation = 0x63686164;
    public const uint RedColorant = 0x7258595A;
    public const uint GreenColorant = 0x6758595A;
    public const uint BlueColorant = 0x6258595A;
    public const uint RedTrc = 0x72545243;
    public const uint GreenTrc = 0x67545243;
    public const uint BlueTrc = 0x62545243;
    public const uint GrayTrc = 0x6B545243;
    public const uint A2B0 = 0x41324230;
    public const uint B2A0 = 0x42324130;

    public const uint XyzType = 0x58595A20;
    public const uint S15Fixed16ArrayType = 0x73663332;
    public const uint CurveType = 0x63757276;
    public const uint ParametricCurveType = 0x70617261;
    public const uint TextDescriptionType = 0x64657363;
    public const uint MultiLocalizedUnicodeType = 0x6D6C7563;
    public const uint Lut8Type = 0x6D667431;
    public const uint Lut16Type = 0x6D667432;
    public const uint LutAToBType = 0x6D414220;
    public const uint LutBToAType = 0x6D424120;
}

/// <summary>What <see cref="IccReader"/> read from a profile: the header fields, the tag table and the parsed tags.</summary>
internal sealed class IccProfileData
{
    /// <summary>The header and media white point of a built-in profile, which has no bytes: a v4 display profile.</summary>
    public static readonly IccProfileData BuiltIn = new()
    {
        Bytes = ReadOnlyMemory<byte>.Empty,
        Version = 0x04400000,
        DeviceClass = IccSignature.DisplayClass,
        ColorSpace = IccSignature.Rgb,
        ConnectionSpace = IccSignature.Xyz,
        HeaderIntent = 0,
        // D50 as IccWriter stores it in wtpt, so a built-in and a profile parsed from its bytes agree exactly.
        MediaWhitePoint = (0xF6D6 / 65536.0, 1.0, 0xD32D / 65536.0),
        Tags = new Dictionary<uint, (int Offset, int Size)>(),
        DeviceToPcs = new IccLut?[3],
        PcsToDevice = new IccLut?[3],
    };

    public required ReadOnlyMemory<byte> Bytes { get; init; }

    /// <summary>Header bytes 8 to 11; the major version is the first byte.</summary>
    public required uint Version { get; init; }

    public required uint DeviceClass { get; init; }

    public required uint ColorSpace { get; init; }

    public required uint ConnectionSpace { get; init; }

    public required uint HeaderIntent { get; init; }

    /// <summary>The usable tag-table entries; an entry that leaves the profile is not listed.</summary>
    public required IReadOnlyDictionary<uint, (int Offset, int Size)> Tags { get; init; }

    /// <summary>The <c>desc</c> tag's text as today's reader folds it, or the default name.</summary>
    public string Description { get; init; } = IccReader.DefaultDescription;

    public (double X, double Y, double Z)? MediaWhitePoint { get; init; }

    /// <summary>The nine values of <c>chad</c>, row by row; null where the profile has none.</summary>
    public double[]? ChromaticAdaptation { get; init; }

    /// <summary>
    /// The three colourants as columns, relative to D50 as the profile stores them; null unless an RGB profile holds
    /// all three.
    /// </summary>
    public Matrix3? Colorants { get; init; }

    /// <summary>The tone curves of an RGB profile with its colourants, sRGB's where one is missing or unreadable.</summary>
    public ToneCurveSet? Trc { get; init; }

    /// <summary>
    /// Beside <see cref="Trc"/>, per channel: the curve as the profile stores it when that is a function (a gamma or
    /// a parametric curve), and null for a table or a curve that fell back to sRGB's.
    /// </summary>
    public IccCurve?[]? TrcFunctions { get; init; }

    /// <summary>A gray profile's <c>kTRC</c>, sRGB's where it is missing or unreadable; null for any other profile.</summary>
    public ToneCurve? GrayTrc { get; init; }

    /// <summary><c>A2B0</c>, <c>A2B1</c> and <c>A2B2</c>; null where the profile has none.</summary>
    public required IccLut?[] DeviceToPcs { get; init; }

    /// <summary><c>B2A0</c>, <c>B2A1</c> and <c>B2A2</c>; null where the profile has none.</summary>
    public required IccLut?[] PcsToDevice { get; init; }

    public int MajorVersion => (int)(Version >> 24);
}

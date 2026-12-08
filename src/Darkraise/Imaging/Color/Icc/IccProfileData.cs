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

    public const uint DisplayClass = 0x6D6E7472;
    public const uint OutputClass = 0x70727472;
    public const uint LinkClass = 0x6C696E6B;
    public const uint AbstractClass = 0x61627374;
    public const uint NamedColorClass = 0x6E6D636C;

    public const uint MediaWhitePoint = 0x77747074;
    public const uint A2B0 = 0x41324230;
    public const uint B2A0 = 0x42324130;

    public const uint Lut16Type = 0x6D667432;
    public const uint XyzType = 0x58595A20;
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

    public (double X, double Y, double Z)? MediaWhitePoint { get; init; }

    /// <summary><c>A2B0</c>, <c>A2B1</c> and <c>A2B2</c>; null where the profile has none.</summary>
    public required IccLut?[] DeviceToPcs { get; init; }

    /// <summary><c>B2A0</c>, <c>B2A1</c> and <c>B2A2</c>; null where the profile has none.</summary>
    public required IccLut?[] PcsToDevice { get; init; }

    public int MajorVersion => (int)(Version >> 24);
}

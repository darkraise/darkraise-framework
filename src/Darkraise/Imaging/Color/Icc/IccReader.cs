using System.Buffers.Binary;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// Reads an ICC profile's header, tag table and tags into an <see cref="IccProfileData"/>. The profile is untrusted:
/// its size and tag count are held to the caller's limits before anything is read, every offset and size is checked
/// against the bytes, and what its tags may allocate is bounded by an <see cref="IccTableBudget"/>.
/// </summary>
internal static class IccReader
{
    internal const string DefaultDescription = "Embedded ICC profile";

    private const int HeaderBytes = 128;

    internal static IccProfileData Read(ReadOnlyMemory<byte> icc, ColorProfileLimits limits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        if (icc.Length > limits.MaxProfileBytes)
            throw new ImageLimitExceededException(
                $"The ICC profile is {icc.Length} bytes, more than the limit of {limits.MaxProfileBytes}."
            );
        if (icc.IsEmpty)
            throw new MalformedFileException("An empty buffer is not an ICC profile.");

        ReadOnlySpan<byte> bytes = icc.Span;
        if (bytes.Length < HeaderBytes + 4 || BinaryPrimitives.ReadUInt32BigEndian(bytes[36..]) != IccSignature.Acsp)
            throw new MalformedFileException("The bytes are not a readable ICC profile.");

        uint count = BinaryPrimitives.ReadUInt32BigEndian(bytes[HeaderBytes..]);
        if (count > limits.MaxTags)
            throw new ImageLimitExceededException(
                $"The ICC profile declares {count} tags, more than the limit of {limits.MaxTags}."
            );
        if (HeaderBytes + 4 + (count * 12L) > bytes.Length)
            throw new MalformedFileException("The ICC tag table runs past the end of the profile.");

        uint version = BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]);
        if (version >> 24 is not (2 or 4))
            throw new UnsupportedFormatException($"ICC version {version >> 24} profiles are not supported.");

        uint deviceClass = BinaryPrimitives.ReadUInt32BigEndian(bytes[12..]);
        if (
            deviceClass
            is not (
                IccSignature.InputClass
                or IccSignature.DisplayClass
                or IccSignature.OutputClass
                or IccSignature.ColorSpaceClass
            )
        )
            throw new UnsupportedFormatException($"ICC profile class 0x{deviceClass:X8} is not supported.");

        uint colorSpace = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
        int channels = colorSpace switch
        {
            IccSignature.Gray => 1,
            IccSignature.Rgb or IccSignature.Lab or IccSignature.Xyz => 3,
            IccSignature.Cmyk => 4,
            _ => throw new UnsupportedFormatException($"ICC colour space 0x{colorSpace:X8} is not supported."),
        };

        uint connectionSpace = BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]);
        if (connectionSpace is not (IccSignature.Xyz or IccSignature.Lab))
            throw new MalformedFileException($"0x{connectionSpace:X8} is not an ICC connection space.");

        // An entry that leaves the profile is skipped rather than fatal, so one bad tag costs that tag alone.
        long end = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(bytes), bytes.Length);
        var tags = new Dictionary<uint, (int Offset, int Size)>((int)count);
        for (int i = 0; i < count; i++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            ReadOnlySpan<byte> entry = bytes.Slice(HeaderBytes + 4 + (i * 12), 12);
            long offset = BinaryPrimitives.ReadUInt32BigEndian(entry[4..]);
            long size = BinaryPrimitives.ReadUInt32BigEndian(entry[8..]);
            if (size == 0 || offset == 0 || offset + size > end)
                continue;
            tags.TryAdd(BinaryPrimitives.ReadUInt32BigEndian(entry), ((int)offset, (int)size));
        }

        var budget = new IccTableBudget(bytes.Length);
        Matrix3? colorants = null;
        ToneCurveSet? trc = null;
        IccCurve?[]? trcFunctions = null;
        ToneCurve? grayTrc = null;
        var deviceToPcs = new IccLut?[3];
        var pcsToDevice = new IccLut?[3];

        if (colorSpace == IccSignature.Gray)
        {
            // A gray profile converts through its curve alone; its tables, if it has any, are not read.
            var curves = new Dictionary<(int Offset, int Size), (ToneCurve Sampled, IccCurve? Function)>();
            grayTrc = ReadToneCurve(bytes, tags, IccSignature.GrayTrc, curves, budget).Sampled;
        }
        else
        {
            if (colorSpace == IccSignature.Rgb)
            {
                colorants = ReadColorants(bytes, tags);
                if (colorants is not null)
                {
                    var curves = new Dictionary<(int Offset, int Size), (ToneCurve Sampled, IccCurve? Function)>();
                    var red = ReadToneCurve(bytes, tags, IccSignature.RedTrc, curves, budget);
                    var green = ReadToneCurve(bytes, tags, IccSignature.GreenTrc, curves, budget);
                    var blue = ReadToneCurve(bytes, tags, IccSignature.BlueTrc, curves, budget);
                    trc = new ToneCurveSet(red.Sampled, green.Sampled, blue.Sampled);
                    trcFunctions = [red.Function, green.Function, blue.Function];
                }
            }

            // Tags may share their data, so a table is parsed once per place in the profile.
            var parsed = new Dictionary<(int Offset, int Size), IccLut>();
            bool anyTable = false;
            for (uint i = 0; i < 3; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                deviceToPcs[i] = ReadTable(bytes, tags, IccSignature.A2B0 + i, channels, 3, true, parsed, budget);
                pcsToDevice[i] = ReadTable(bytes, tags, IccSignature.B2A0 + i, 3, channels, false, parsed, budget);
                anyTable |= deviceToPcs[i] is not null || pcsToDevice[i] is not null;
            }

            if (colorants is null && !anyTable)
                throw new UnsupportedFormatException(
                    colorSpace == IccSignature.Rgb
                        ? "The ICC profile has neither its three colorant tags nor a lookup table."
                        : "The ICC profile has no lookup table."
                );
        }

        return new IccProfileData
        {
            Bytes = icc,
            Version = version,
            DeviceClass = deviceClass,
            ColorSpace = colorSpace,
            ConnectionSpace = connectionSpace,
            HeaderIntent = BinaryPrimitives.ReadUInt32BigEndian(bytes[64..]),
            Tags = tags,
            Description = IccTags.ReadDescription(Tag(bytes, tags, IccSignature.Description)) ?? DefaultDescription,
            MediaWhitePoint = IccTags.ReadXyz(Tag(bytes, tags, IccSignature.MediaWhitePoint)),
            ChromaticAdaptation = IccTags.ReadS15Fixed16Array(Tag(bytes, tags, IccSignature.ChromaticAdaptation), 9),
            Colorants = colorants,
            Trc = trc,
            TrcFunctions = trcFunctions,
            GrayTrc = grayTrc,
            DeviceToPcs = deviceToPcs,
            PcsToDevice = pcsToDevice,
        };
    }

    private static ReadOnlySpan<byte> Tag(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int Offset, int Size)> tags,
        uint signature
    ) => tags.TryGetValue(signature, out var place) ? bytes.Slice(place.Offset, place.Size) : default;

    // The three colourants as the columns of a matrix, or null when one is missing or is not an XYZType.
    private static Matrix3? ReadColorants(ReadOnlySpan<byte> bytes, Dictionary<uint, (int Offset, int Size)> tags)
    {
        if (
            IccTags.ReadXyz(Tag(bytes, tags, IccSignature.RedColorant)) is not { } r
            || IccTags.ReadXyz(Tag(bytes, tags, IccSignature.GreenColorant)) is not { } g
            || IccTags.ReadXyz(Tag(bytes, tags, IccSignature.BlueColorant)) is not { } b
        )
            return null;
        return new Matrix3(
            (float)r.X,
            (float)g.X,
            (float)b.X,
            (float)r.Y,
            (float)g.Y,
            (float)b.Y,
            (float)r.Z,
            (float)g.Z,
            (float)b.Z
        );
    }

    // A missing or unreadable curve is sRGB's. Curve tags usually share one place, which is sampled once.
    private static (ToneCurve Sampled, IccCurve? Function) ReadToneCurve(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int Offset, int Size)> tags,
        uint signature,
        Dictionary<(int Offset, int Size), (ToneCurve Sampled, IccCurve? Function)> curves,
        IccTableBudget budget
    )
    {
        if (!tags.TryGetValue(signature, out var place))
            return (SrgbToneCurve.Instance, null);
        if (curves.TryGetValue(place, out var shared))
            return shared;

        IccCurve? curve = IccTags.ReadCurve(bytes.Slice(place.Offset, place.Size), budget);
        (ToneCurve Sampled, IccCurve? Function) result = curve is null
            ? (SrgbToneCurve.Instance, null)
            : (IccTags.ToToneCurve(curve), curve.IsFunction ? curve : null);
        curves.Add(place, result);
        return result;
    }

    private static IccLut? ReadTable(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int Offset, int Size)> tags,
        uint signature,
        int inputs,
        int outputs,
        bool deviceToPcs,
        Dictionary<(int Offset, int Size), IccLut> parsed,
        IccTableBudget budget
    )
    {
        if (!tags.TryGetValue(signature, out var place))
            return null;
        ReadOnlySpan<byte> tag = bytes.Slice(place.Offset, place.Size);
        if (!parsed.TryGetValue(place, out IccLut? shared))
        {
            IccLut? lut = IccTags.ReadLut(tag, inputs, outputs, deviceToPcs, budget);
            if (lut is not null)
                parsed.Add(place, lut);
            return lut;
        }

        // The place was read for another tag: this tag takes the table only if its type serves this side too.
        bool readable = IccTags.TypeOf(tag) switch
        {
            IccSignature.Lut8Type or IccSignature.Lut16Type => true,
            IccSignature.LutAToBType => deviceToPcs,
            IccSignature.LutBToAType => !deviceToPcs,
            _ => false,
        };
        if (!readable)
            return null;
        return shared.InputChannels == inputs && shared.OutputChannels == outputs
            ? shared
            : throw new MalformedFileException("An ICC lookup table's channels disagree with the profile's colour space.");
    }

    internal static string ContentId(ReadOnlySpan<byte> icc)
    {
        Span<byte> digest = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(icc, digest);
        return "icc:" + Convert.ToHexString(digest[..16]).ToLowerInvariant();
    }
}

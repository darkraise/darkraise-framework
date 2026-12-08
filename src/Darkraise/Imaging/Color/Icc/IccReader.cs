using System.Buffers.Binary;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>Reads an ICC profile's header, tag table and tags into an <see cref="IccProfileData"/>.</summary>
internal static class IccReader
{
    internal const int MaxTags = 100;

    private const int HeaderBytes = 128;
    private const int Lut16HeaderBytes = 52;

    internal static IccProfileData Read(ReadOnlyMemory<byte> icc, CancellationToken cancellationToken)
    {
        if (icc.IsEmpty)
            throw new MalformedFileException("An empty buffer is not an ICC profile.");

        ReadOnlySpan<byte> bytes = icc.Span;
        if (bytes.Length < HeaderBytes + 4 || BinaryPrimitives.ReadUInt32BigEndian(bytes[36..]) != IccSignature.Acsp)
            throw new MalformedFileException("The bytes are not a readable ICC profile.");

        uint count = BinaryPrimitives.ReadUInt32BigEndian(bytes[HeaderBytes..]);
        if (count > MaxTags)
            throw new ImageLimitExceededException($"The ICC profile declares {count} tags, more than the limit of {MaxTags}.");
        if (HeaderBytes + 4 + (count * 12L) > bytes.Length)
            throw new MalformedFileException("The ICC tag table runs past the end of the profile.");

        uint colorSpace = BinaryPrimitives.ReadUInt32BigEndian(bytes[16..]);
        int channels = colorSpace switch
        {
            IccSignature.Gray => 1,
            IccSignature.Rgb => 3,
            IccSignature.Cmyk => 4,
            _ => throw new UnsupportedFormatException($"ICC colour space 0x{colorSpace:X8} is not supported."),
        };

        long end = Math.Min(BinaryPrimitives.ReadUInt32BigEndian(bytes), bytes.Length);
        var tags = new Dictionary<uint, (int Offset, int Size)>();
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

        // Tags may share their data, so a table is parsed once per place in the profile.
        var parsed = new Dictionary<(int Offset, int Size), IccLut>();
        var deviceToPcs = new IccLut?[3];
        var pcsToDevice = new IccLut?[3];
        for (uint i = 0; i < 3; i++)
        {
            deviceToPcs[i] = ReadLut(bytes, tags, IccSignature.A2B0 + i, channels, 3, parsed);
            pcsToDevice[i] = ReadLut(bytes, tags, IccSignature.B2A0 + i, 3, channels, parsed);
        }

        return new IccProfileData
        {
            Bytes = icc,
            Version = BinaryPrimitives.ReadUInt32BigEndian(bytes[8..]),
            DeviceClass = BinaryPrimitives.ReadUInt32BigEndian(bytes[12..]),
            ColorSpace = colorSpace,
            ConnectionSpace = BinaryPrimitives.ReadUInt32BigEndian(bytes[20..]),
            HeaderIntent = BinaryPrimitives.ReadUInt32BigEndian(bytes[64..]),
            Tags = tags,
            MediaWhitePoint = ReadXyz(bytes, tags, IccSignature.MediaWhitePoint),
            DeviceToPcs = deviceToPcs,
            PcsToDevice = pcsToDevice,
        };
    }

    private static (double X, double Y, double Z)? ReadXyz(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int Offset, int Size)> tags,
        uint signature
    )
    {
        if (!tags.TryGetValue(signature, out var place))
            return null;
        ReadOnlySpan<byte> tag = bytes.Slice(place.Offset, place.Size);
        if (tag.Length < 20 || BinaryPrimitives.ReadUInt32BigEndian(tag) != IccSignature.XyzType)
            return null;
        return (S15Fixed16(tag[8..]), S15Fixed16(tag[12..]), S15Fixed16(tag[16..]));
    }

    private static double S15Fixed16(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadInt32BigEndian(b) / 65536.0;

    private static IccLut? ReadLut(
        ReadOnlySpan<byte> bytes,
        Dictionary<uint, (int Offset, int Size)> tags,
        uint signature,
        int inputs,
        int outputs,
        Dictionary<(int Offset, int Size), IccLut> parsed
    )
    {
        if (!tags.TryGetValue(signature, out var place))
            return null;
        if (parsed.TryGetValue(place, out IccLut? shared))
            return shared.InputChannels == inputs
                ? shared
                : throw new MalformedFileException("An ICC lookup table's channels disagree with the profile's colour space.");

        ReadOnlySpan<byte> tag = bytes.Slice(place.Offset, place.Size);
        uint type = tag.Length >= 8 ? BinaryPrimitives.ReadUInt32BigEndian(tag) : 0;
        IccLut lut = type switch
        {
            IccSignature.Lut16Type => ReadLut16(tag, inputs, outputs),
            _ => throw new UnsupportedFormatException($"ICC lookup table type 0x{type:X8} is not supported."),
        };
        parsed.Add(place, lut);
        return lut;
    }

    // lut16Type: channel counts and grid size, a 3×3 matrix, the two curve sizes, then the input curves, the grid and
    // the output curves as big-endian 16-bit words.
    private static IccLut ReadLut16(ReadOnlySpan<byte> tag, int inputs, int outputs)
    {
        if (tag.Length < Lut16HeaderBytes)
            throw new MalformedFileException("An ICC lookup table does not fit its tag.");
        if (tag[8] != inputs || tag[9] != outputs)
            throw new MalformedFileException("An ICC lookup table's channels disagree with the profile's colour space.");
        if (inputs is not (3 or 4))
            throw new UnsupportedFormatException($"ICC lookup tables over {inputs} input channels are not supported.");

        int grid = tag[10];
        int inputEntries = BinaryPrimitives.ReadUInt16BigEndian(tag[48..]);
        int outputEntries = BinaryPrimitives.ReadUInt16BigEndian(tag[50..]);
        if (grid < 2 || inputEntries == 1 || outputEntries == 1 || inputEntries > 0x7FFF || outputEntries > 0x7FFF)
            throw new MalformedFileException("An ICC lookup table declares a grid or a curve of fewer than two points.");

        long nodes = 1;
        for (int i = 0; i < inputs; i++)
            nodes *= grid;
        long words = ((long)inputs * inputEntries) + (nodes * outputs) + ((long)outputs * outputEntries);
        if (Lut16HeaderBytes + (words * 2) > tag.Length)
            throw new MalformedFileException("An ICC lookup table does not fit its tag.");

        var stages = new List<IccStage>(4);
        if (inputs == 3)
        {
            var matrix = new double[9];
            bool identity = true;
            for (int i = 0; i < 9; i++)
            {
                matrix[i] = S15Fixed16(tag[(12 + (i * 4))..]);
                identity &= Math.Abs(matrix[i] - (i % 4 == 0 ? 1.0 : 0.0)) < 1.0 / 65535.0;
            }
            if (!identity)
                stages.Add(new IccMatrixStage(matrix));
        }

        ReadOnlySpan<byte> data = tag[Lut16HeaderBytes..];
        if (inputEntries > 0)
            stages.Add(new IccTableCurves(ReadCurves(ref data, inputs, inputEntries)));

        var points = new int[inputs];
        Array.Fill(points, grid);
        stages.Add(new IccGrid(points, outputs, ReadWords(ref data, (int)(nodes * outputs)), trilinear: false));

        if (outputEntries > 0)
            stages.Add(new IccTableCurves(ReadCurves(ref data, outputs, outputEntries)));
        return new IccLut(isLut16: true, [.. stages]);
    }

    private static float[][] ReadCurves(ref ReadOnlySpan<byte> data, int channels, int entries)
    {
        var curves = new float[channels][];
        for (int i = 0; i < channels; i++)
            curves[i] = ReadWords(ref data, entries);
        return curves;
    }

    private static float[] ReadWords(ref ReadOnlySpan<byte> data, int count)
    {
        var values = new float[count];
        for (int i = 0; i < count; i++)
            values[i] = BinaryPrimitives.ReadUInt16BigEndian(data[(i * 2)..]) / 65535f;
        data = data[(count * 2)..];
        return values;
    }

    internal static string ContentId(ReadOnlySpan<byte> icc)
    {
        Span<byte> digest = stackalloc byte[32];
        System.Security.Cryptography.SHA256.HashData(icc, digest);
        return "icc:" + Convert.ToHexString(digest[..16]).ToLowerInvariant();
    }
}

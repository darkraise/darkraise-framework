using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text.Json;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using CodecPixels = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Testing;

public sealed record ResampleCase(
    string Id,
    string Source,
    ResampleFilter Filter,
    bool LinearLight,
    string Format,
    SizeI SourceSize,
    SizeI TargetSize,
    string Expected
);

public sealed record ResampleExcludedCase(string Id, string Reason);

// The resampling conformance corpus (conformance/resample) as its theory reads it: cases.json and the raw
// little-endian rows of the sources and references it names.
public sealed class ResampleCorpus
{
    private const string AssetId = "conformance.resample";

    private static ReadOnlySpan<byte> PointerPrefix => "version https://git-lfs.github.com/spec/v1"u8;

    private readonly AssetGate _gate;
    private readonly ConformanceGates _gates;

    private ResampleCorpus(
        IReadOnlyList<ResampleCase> cases,
        IReadOnlyList<ResampleExcludedCase> excluded,
        IReadOnlyDictionary<string, double> tolerances,
        AssetGate gate,
        ConformanceGates gates
    )
    {
        Cases = cases;
        Excluded = excluded;
        Tolerances = tolerances;
        _gate = gate;
        _gates = gates;
    }

    // Every case, the excluded ones included.
    public IReadOnlyList<ResampleCase> Cases { get; }

    public IReadOnlyList<ResampleExcludedCase> Excluded { get; }

    // Keyed by the depth (u8, u16, f32): levels for the integer depths.
    public IReadOnlyDictionary<string, double> Tolerances { get; }

    public static string Path(string relative) =>
        VerificationAssets.Path(System.IO.Path.Combine("conformance", "resample", relative));

    public static ResampleCorpus Load()
    {
        string path = Path("cases.json");
        ResampleCasesFile file =
            JsonSerializer.Deserialize(File.ReadAllBytes(path), ImagingTestingJsonContext.Default.ResampleCasesFile)
            ?? throw new InvalidDataException($"{path} is empty");
        if (file.SchemaVersion != 1)
            throw new InvalidDataException($"{path}: schemaVersion {file.SchemaVersion} is not 1");

        var cases = new List<ResampleCase>();
        foreach (ResampleCaseRow row in file.Cases ?? throw new InvalidDataException($"{path} has no cases"))
        {
            string id = row.Id ?? throw new InvalidDataException($"{path}: a case has no id");
            cases.Add(
                new ResampleCase(
                    id,
                    Field(row.Source, "source"),
                    Enum.TryParse(row.Filter, out ResampleFilter filter) && Enum.IsDefined(filter)
                        ? filter
                        : throw new InvalidDataException($"{path}: case {id} has the filter '{row.Filter}'"),
                    row.LinearLight ?? throw new InvalidDataException($"{path}: case {id} has no linearLight"),
                    Field(row.Format, "format"),
                    Size(row.SourceSize, "sourceSize"),
                    Size(row.TargetSize, "targetSize"),
                    Field(row.Expected, "expected")
                )
            );

            string Field(string? value, string name) =>
                value ?? throw new InvalidDataException($"{path}: case {id} has no {name}");

            SizeI Size(ResampleSizeRow? size, string name) =>
                size is { Width: > 0 and int width, Height: > 0 and int height }
                    ? new SizeI(width, height)
                    : throw new InvalidDataException($"{path}: case {id} has no usable {name}");
        }

        return new ResampleCorpus(
            cases,
            [
                .. (file.Excluded ?? []).Select(e => new ResampleExcludedCase(
                    e.Id ?? throw new InvalidDataException($"{path}: an excluded entry has no id"),
                    e.Reason ?? ""
                )),
            ],
            file.Tolerances ?? throw new InvalidDataException($"{path} has no tolerances"),
            VerificationAssets.Locate().Register.ById(AssetId).Gate,
            ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"))
        );
    }

    // The format tokens are conformance/icc's: the colour model, the depth, then p for premultiplied alpha.
    public static PixelFormat Format(string token) => IccCorpus.Format(token);

    // The tolerance key of a format's depth.
    public static string Depth(PixelFormat format) =>
        format.SampleType switch
        {
            SampleType.UInt8 => "u8",
            SampleType.UInt16 => "u16",
            SampleType.Float32 => "f32",
            _ => throw new ArgumentException($"conformance/resample has no depth for {format}", nameof(format)),
        };

    public double Tolerance(PixelFormat format) =>
        Tolerances.TryGetValue(Depth(format), out double value)
            ? value
            : throw new MissingAssetException($"conformance/resample/cases.json has no tolerance for {Depth(format)}");

    // The case's source image, in its format.
    public static CodecPixels ReadSamples(ResampleCase row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ReadImage(row.Source, row.SourceSize, Format(row.Format));
    }

    // The reference's result, in the case's format at its target size.
    public static CodecPixels ReadExpected(ResampleCase row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ReadImage(row.Expected, row.TargetSize, Format(row.Format));
    }

    // The largest difference between two images of one format and size, in the units of the format's tolerance
    // (levels for integers). A straight-alpha format is compared after premultiplying both sides, as the generator's
    // max_error does: alpha as stored, each colour as colour times alpha over the sample maximum.
    public static double MaxError(CodecPixels got, CodecPixels want)
    {
        ArgumentNullException.ThrowIfNull(got);
        ArgumentNullException.ThrowIfNull(want);
        if (got.Format != want.Format || got.Width != want.Width || got.Height != want.Height)
            throw new ArgumentException(
                $"{got.Format} {got.Width}×{got.Height} cannot be compared with {want.Format} {want.Width}×{want.Height}"
            );

        PixelFormat format = got.Format;
        int channels = format.ChannelCount;
        bool straight = format.AlphaMode == AlphaMode.Straight;
        double maximum = format.SampleType switch
        {
            SampleType.UInt8 => byte.MaxValue,
            SampleType.UInt16 => ushort.MaxValue,
            _ => 1.0,
        };
        double[] a = new double[got.Width * channels];
        double[] b = new double[got.Width * channels];
        double worst = 0;
        for (int y = 0; y < got.Height; y++)
        {
            ReadRow(got, y, a);
            ReadRow(want, y, b);
            for (int x = 0; x < a.Length; x += channels)
            for (int c = 0; c < channels; c++)
            {
                bool colour = straight && c != channels - 1;
                double scaleA = colour ? a[x + channels - 1] / maximum : 1.0;
                double scaleB = colour ? b[x + channels - 1] / maximum : 1.0;
                worst = Math.Max(worst, Math.Abs(a[x + c] * scaleA - b[x + c] * scaleB));
            }
        }
        return worst;
    }

    // Null when the case's files can be read. Otherwise the verdict its row gets: skipped when the corpus's gate is
    // not selected or its files are not fetched, failed when the selected gate lacks them.
    public ConformanceVerdict? Availability(ResampleCase row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (_gates is ConformanceGates.Unknown unknown)
            return new ConformanceVerdict.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (_gates is ConformanceGates.Only only && !only.Gates.Contains(_gate))
            return new ConformanceVerdict.Skip($"gate {ConformanceGates.GateName(_gate)} not selected");
        foreach (string file in (string[])[row.Source, row.Expected])
        {
            string path = Path(file);
            if (!File.Exists(path))
                return _gates is ConformanceGates.Only
                    ? new ConformanceVerdict.Fail($"corpus not generated: {file}")
                    : new ConformanceVerdict.Skip($"corpus not generated: {file}");
            if (IsPointer(path))
                return _gates is ConformanceGates.Only
                    ? new ConformanceVerdict.Fail($"LFS object missing: {file}")
                    : new ConformanceVerdict.Skip($"LFS object not fetched: {file}");
        }
        return null;
    }

    private static CodecPixels ReadImage(string relative, SizeI size, PixelFormat format)
    {
        byte[] bytes = File.ReadAllBytes(Path(relative));
        int rowBytes = format.MinStride(0, size.Width);
        if (bytes.Length != (long)rowBytes * size.Height)
            throw new InvalidDataException(
                $"{relative} holds {bytes.Length} bytes, not {size.Width}×{size.Height} pixels of {format}"
            );
        if (!BitConverter.IsLittleEndian)
            SwapSamples(bytes, format.SampleType);

        CodecPixels image = CodecPixels.Allocate(size.Width, size.Height, format);
        for (int y = 0; y < size.Height; y++)
            bytes.AsSpan(y * rowBytes, rowBytes).CopyTo(image.GetRow(0, y));
        return image;
    }

    private static void SwapSamples(Span<byte> bytes, SampleType sample)
    {
        if (sample == SampleType.UInt16)
        {
            Span<ushort> words = MemoryMarshal.Cast<byte, ushort>(bytes);
            BinaryPrimitives.ReverseEndianness(words, words);
        }
        else if (sample == SampleType.Float32)
        {
            Span<uint> words = MemoryMarshal.Cast<byte, uint>(bytes);
            BinaryPrimitives.ReverseEndianness(words, words);
        }
    }

    private static void ReadRow(CodecPixels image, int y, double[] values)
    {
        ReadOnlySpan<byte> row = image.GetRow(0, y)[..image.Format.MinStride(0, image.Width)];
        switch (image.Format.SampleType)
        {
            case SampleType.UInt8:
                for (int i = 0; i < values.Length; i++)
                    values[i] = row[i];
                break;
            case SampleType.UInt16:
                ReadOnlySpan<ushort> words = MemoryMarshal.Cast<byte, ushort>(row);
                for (int i = 0; i < values.Length; i++)
                    values[i] = words[i];
                break;
            case SampleType.Float32:
                ReadOnlySpan<float> floats = MemoryMarshal.Cast<byte, float>(row);
                for (int i = 0; i < values.Length; i++)
                    values[i] = floats[i];
                break;
            default:
                throw new ArgumentException($"conformance/resample has no depth for {image.Format}", nameof(image));
        }
    }

    private static bool IsPointer(string path)
    {
        Span<byte> head = stackalloc byte[PointerPrefix.Length];
        using var stream = File.OpenRead(path);
        return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length
            && head.SequenceEqual(PointerPrefix);
    }
}

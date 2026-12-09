using System.Buffers.Binary;
using System.Text.Json;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Imaging.Testing;

public sealed record IccCase(
    string Id,
    string Source,
    string Target,
    RenderingIntent Intent,
    bool BlackPointCompensation,
    string SourceFormat,
    string TargetFormat,
    string Path,
    string Samples,
    string Expected,
    string? Fast8Class = null
)
{
    // The tolerance row the case is held to: its path's, or its fast8 class's.
    public string ToleranceRow => Fast8Class is null ? Path : $"{Path}:{Fast8Class}";
}

public sealed record IccExcludedCase(string Id, string Reason);

// A profile of the hand-written malformed list and the name of the exception type ColorProfile.Parse raises for it.
public sealed record IccMalformedProfile(string File, string Exception);

// The colour conformance corpus (conformance/icc) as its theories read it: cases.json and the raw little-endian
// sample and expected files it names.
public sealed class IccCorpus
{
    private const string AssetId = "conformance.icc";

    private static ReadOnlySpan<byte> PointerPrefix => "version https://git-lfs.github.com/spec/v1"u8;

    private readonly AssetGate _gate;
    private readonly ConformanceGates _gates;

    private IccCorpus(
        IReadOnlyList<IccCase> cases,
        IReadOnlyList<IccExcludedCase> excluded,
        IReadOnlyList<IccMalformedProfile> malformed,
        IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> tolerances,
        AssetGate gate,
        ConformanceGates gates
    )
    {
        Cases = cases;
        Excluded = excluded;
        Malformed = malformed;
        Tolerances = tolerances;
        _gate = gate;
        _gates = gates;
    }

    public IReadOnlyList<IccCase> Cases { get; }

    public IReadOnlyList<IccExcludedCase> Excluded { get; }

    public IReadOnlyList<IccMalformedProfile> Malformed { get; }

    // Keyed by the case's path (precise, matrix, fast8), then by the depth (u8, u16, f32).
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, double>> Tolerances { get; }

    public static string Path(string relative) => VerificationAssets.Path(System.IO.Path.Combine("conformance", "icc", relative));

    public static IccCorpus Load()
    {
        string path = Path("cases.json");
        IccCasesFile file =
            JsonSerializer.Deserialize(File.ReadAllBytes(path), ImagingTestingJsonContext.Default.IccCasesFile)
            ?? throw new InvalidDataException($"{path} is empty");
        if (file.SchemaVersion != 1)
            throw new InvalidDataException($"{path}: schemaVersion {file.SchemaVersion} is not 1");

        var cases = new List<IccCase>();
        foreach (IccCaseRow row in file.Cases ?? throw new InvalidDataException($"{path} has no cases"))
        {
            string id = row.Id ?? throw new InvalidDataException($"{path}: a case has no id");
            cases.Add(
                new IccCase(
                    id,
                    Field(row.Source, "source"),
                    Field(row.Target, "target"),
                    Enum.TryParse(row.Intent, out RenderingIntent intent) && Enum.IsDefined(intent)
                        ? intent
                        : throw new InvalidDataException($"{path}: case {id} has the intent '{row.Intent}'"),
                    row.Bpc ?? throw new InvalidDataException($"{path}: case {id} has no bpc"),
                    Field(row.SourceFormat, "sourceFormat"),
                    Field(row.TargetFormat, "targetFormat"),
                    Field(row.Path, "path"),
                    Field(row.Samples, "samples"),
                    Field(row.Expected, "expected"),
                    row.Fast8Class
                )
            );

            string Field(string? value, string name) =>
                value ?? throw new InvalidDataException($"{path}: case {id} has no {name}");
        }

        var tolerances = new Dictionary<string, IReadOnlyDictionary<string, double>>(StringComparer.Ordinal);
        foreach (var (name, row) in file.Tolerances ?? throw new InvalidDataException($"{path} has no tolerances"))
            tolerances[name] = row;

        return new IccCorpus(
            cases,
            [
                .. (file.Excluded ?? []).Select(e => new IccExcludedCase(
                    e.Id ?? throw new InvalidDataException($"{path}: an excluded entry has no id"),
                    e.Reason ?? ""
                )),
            ],
            [
                .. (file.Malformed ?? []).Select(m => new IccMalformedProfile(
                    m.File ?? throw new InvalidDataException($"{path}: a malformed entry has no file"),
                    m.Exception ?? throw new InvalidDataException($"{path}: malformed entry {m.File} has no exception")
                )),
            ],
            tolerances,
            VerificationAssets.Locate().Register.ById(AssetId).Gate,
            ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"))
        );
    }

    public double Tolerance(string path, string depth) =>
        Tolerances.TryGetValue(path, out var row) && row.TryGetValue(depth, out double value)
            ? value
            : throw new MissingAssetException($"conformance/icc/cases.json has no tolerance for {path} at {depth}");

    // The pixel format a case names: the colour model, the depth (8, 16, f16, f32), then p for premultiplied alpha.
    public static PixelFormat Format(string token)
    {
        ArgumentNullException.ThrowIfNull(token);
        bool premultiplied = token.EndsWith('p');
        string name = premultiplied ? token[..^1] : token;
        foreach (var (model, colorModel, alpha, order) in Models)
        {
            if (!name.StartsWith(model, StringComparison.Ordinal))
                continue;
            SampleType? depth = name[model.Length..] switch
            {
                "8" => SampleType.UInt8,
                "16" => SampleType.UInt16,
                "f16" => SampleType.Float16,
                "f32" => SampleType.Float32,
                _ => null,
            };
            if (depth is null || (premultiplied && !alpha))
                break;
            return new PixelFormat(
                colorModel,
                depth.Value,
                !alpha ? AlphaMode.None
                    : premultiplied ? AlphaMode.Premultiplied
                    : AlphaMode.Straight,
                order
            );
        }
        throw new ArgumentException($"'{token}' is not a format token of conformance/icc", nameof(token));
    }

    // rgba before rgb: the longer name must be tried first.
    private static readonly (string Name, ColorModel Model, bool Alpha, ChannelOrder Order)[] Models =
    [
        ("gray", ColorModel.Gray, false, ChannelOrder.None),
        ("rgba", ColorModel.Rgb, true, ChannelOrder.Rgb),
        ("rgb", ColorModel.Rgb, false, ChannelOrder.Rgb),
        ("cmyk", ColorModel.Cmyk, false, ChannelOrder.None),
        ("lab", ColorModel.Lab, false, ChannelOrder.None),
    ];

    public static byte[] ReadFile(string relative) => File.ReadAllBytes(Path(relative));

    public static ushort[] ReadSamples(IccCase row) => ReadWords(row.Samples);

    public static ushort[] ReadExpected(IccCase row) => ReadWords(row.Expected);

    // A .f32 sample or expected file: 32-bit floats, a CMYK ink as 0 to 1.
    public static float[] ReadFloats(string relative)
    {
        byte[] bytes = File.ReadAllBytes(Path(relative));
        if (bytes.Length % 4 != 0)
            throw new InvalidDataException($"{relative} holds {bytes.Length} bytes, not whole 32-bit floats");
        var values = new float[bytes.Length / 4];
        for (int i = 0; i < values.Length; i++)
            values[i] = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i * 4));
        return values;
    }

    // Every profile under cases/profiles, as paths relative to the corpus.
    public static IReadOnlyList<string> ProfileFiles() =>
        [
            .. Directory
                .EnumerateFiles(Path(System.IO.Path.Combine("cases", "profiles")), "*.icc")
                .Select(file => "cases/profiles/" + System.IO.Path.GetFileName(file))
                .Order(StringComparer.Ordinal),
        ];

    // Null when every named file can be read. Otherwise the verdict a conformance row gets: skipped when its gate is
    // not selected or its files are not fetched, failed when the selected gate lacks them.
    public ConformanceVerdict? Availability(params string[] files)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (_gates is ConformanceGates.Unknown unknown)
            return new ConformanceVerdict.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (_gates is ConformanceGates.Only only && !only.Gates.Contains(_gate))
            return new ConformanceVerdict.Skip($"gate {ConformanceGates.GateName(_gate)} not selected");
        foreach (string file in files)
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

    public ConformanceVerdict? Availability(IccCase row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return Availability(row.Source, row.Target, row.Samples, row.Expected);
    }

    private static ushort[] ReadWords(string relative)
    {
        byte[] bytes = File.ReadAllBytes(Path(relative));
        if (bytes.Length % 2 != 0)
            throw new InvalidDataException($"{relative} holds {bytes.Length} bytes, not whole 16-bit words");
        var words = new ushort[bytes.Length / 2];
        for (int i = 0; i < words.Length; i++)
            words[i] = BinaryPrimitives.ReadUInt16LittleEndian(bytes.AsSpan(i * 2));
        return words;
    }

    private static bool IsPointer(string path)
    {
        Span<byte> head = stackalloc byte[PointerPrefix.Length];
        using var stream = File.OpenRead(path);
        return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length
            && head.SequenceEqual(PointerPrefix);
    }
}

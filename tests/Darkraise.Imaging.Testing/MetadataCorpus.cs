using System.Text.Json;

namespace Darkraise.Imaging.Testing;

// One expected warning of a read case: the module's warning kind and the exception type a strict read would throw.
public sealed record MetadataExpectedWarning(string Kind, string ExceptionType);

// What a JPEG XL read case expects from its codestream header: the orientation, the first frame's offset (null where
// the generator records none) and the SHA-256 of the stored ICC profile.
public sealed record MetadataJxlExpectation(int Orientation, long? FirstFrameOffset, string? IccSha256);

// A read case of conformance/metadata. Expected maps "<group>:<tag>" to ExifTool's reading (a JSON object with val,
// num, hex, id, fmt, or a bare value for ICC_Profile:SHA256 and MakerNotes:Vendor); Mwg maps "MWG:<tag>" to ExifTool's
// MWG composites the same way; Orientation is the expected orientation of a HEIF or AVIF case.
public sealed record MetadataReadCase(
    string Id,
    string File,
    string Container,
    IReadOnlyDictionary<string, long> Limits,
    bool Strict,
    IReadOnlyList<string> Tags,
    IReadOnlyDictionary<string, JsonElement> Expected,
    IReadOnlyList<MetadataExpectedWarning> Warnings,
    string? Exception,
    MetadataJxlExpectation? Jxl = null,
    IReadOnlyDictionary<string, JsonElement>? Mwg = null,
    int? Orientation = null
);

// A metadata read corpus as its theories read it: conformance/metadata, or conformance/metadata-raw, whose read cases
// keep ExifTool's reading in a reference file and whose rewrite cases (no file) MetadataRewriteCorpus loads.
public sealed class MetadataCorpus
{
    private static ReadOnlySpan<byte> PointerPrefix => "version https://git-lfs.github.com/spec/v1"u8;

    private readonly string _name;
    private readonly AssetGate _gate;
    private readonly ConformanceGates _gates;

    private MetadataCorpus(string name, IReadOnlyList<MetadataReadCase> cases, AssetGate gate, ConformanceGates gates)
    {
        _name = name;
        Cases = cases;
        _gate = gate;
        _gates = gates;
    }

    public IReadOnlyList<MetadataReadCase> Cases { get; }

    public static string Path(string relative) => ConformancePath(System.IO.Path.Combine("metadata", relative));

    // A path named from the conformance root, as rewrite cases name their sources ("metadata/cases/jpeg-full.jpg").
    public static string ConformancePath(string relative) =>
        VerificationAssets.Path(System.IO.Path.Combine("conformance", relative));

    // A file of this corpus, named from the corpus's own directory as a case's file is.
    public string FilePath(string relative) => ConformancePath(System.IO.Path.Combine(_name, relative));

    public static MetadataCorpus Load() => Load("metadata");

    public static MetadataCorpus Load(string name)
    {
        string path = ConformancePath(System.IO.Path.Combine(name, "cases.json"));
        using JsonDocument document = JsonDocument.Parse(System.IO.File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1)
            throw new InvalidDataException($"{path}: schemaVersion is not 1");

        var cases = new List<MetadataReadCase>();
        foreach (JsonElement row in root.GetProperty("cases").EnumerateArray())
        {
            if (!row.TryGetProperty("file", out _))
                continue;
            string id = Text(row, "id") ?? throw new InvalidDataException($"{path}: a case has no id");
            using JsonDocument? reference = Text(row, "reference") is { } file
                ? JsonDocument.Parse(System.IO.File.ReadAllBytes(ConformancePath(System.IO.Path.Combine(name, file))))
                : null;
            JsonElement values = reference?.RootElement ?? row;
            var limits = new Dictionary<string, long>(StringComparer.Ordinal);
            if (row.TryGetProperty("limits", out JsonElement limitsElement))
            {
                foreach (JsonProperty limit in limitsElement.EnumerateObject())
                    limits[limit.Name] = limit.Value.GetInt64();
            }

            var expected = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (values.TryGetProperty("expected", out JsonElement expectedElement))
            {
                foreach (JsonProperty tag in expectedElement.EnumerateObject())
                    expected[tag.Name] = tag.Value.Clone();
            }

            var mwg = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            if (values.TryGetProperty("mwg", out JsonElement mwgElement))
            {
                foreach (JsonProperty tag in mwgElement.EnumerateObject())
                    mwg[tag.Name] = tag.Value.Clone();
            }

            var warnings = new List<MetadataExpectedWarning>();
            if (row.TryGetProperty("warnings", out JsonElement warningsElement))
            {
                foreach (JsonElement warning in warningsElement.EnumerateArray())
                {
                    warnings.Add(
                        new MetadataExpectedWarning(
                            Text(warning, "kind")
                                ?? throw new InvalidDataException($"{path}: case {id} has a warning without kind"),
                            Text(warning, "exceptionType") ?? ""
                        )
                    );
                }
            }

            cases.Add(
                new MetadataReadCase(
                    id,
                    Text(row, "file") ?? throw new InvalidDataException($"{path}: case {id} has no file"),
                    Text(row, "container") ?? throw new InvalidDataException($"{path}: case {id} has no container"),
                    limits,
                    Text(row, "mode") == "strict",
                    [.. values.GetProperty("tags").EnumerateArray().Select(t => t.GetString() ?? "")],
                    expected,
                    warnings,
                    Text(row, "exception"),
                    Jxl(row),
                    mwg,
                    row.TryGetProperty("orientation", out JsonElement orientation) ? orientation.GetInt32() : null
                )
            );
        }

        return new MetadataCorpus(name, cases, Gate(name), Gates());
    }

    private static MetadataJxlExpectation? Jxl(JsonElement row)
    {
        if (!row.TryGetProperty("jxl", out JsonElement jxl) || jxl.ValueKind != JsonValueKind.Object)
            return null;
        JsonElement first = jxl.GetProperty("firstFrameOffset");
        return new MetadataJxlExpectation(
            jxl.GetProperty("orientation").GetInt32(),
            first.ValueKind == JsonValueKind.Number ? first.GetInt64() : null,
            Text(jxl, "iccSha256")
        );
    }

    public MetadataReadCase Case(string id) => Cases.Single(c => c.Id == id);

    // Null when every named file can be read. Otherwise the verdict a conformance row gets: skipped when its gate is
    // not selected or its files are not fetched, failed when the selected gate lacks them.
    public ConformanceVerdict? Availability(params string[] files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (string file in files)
        {
            if (Availability(_gate, _gates, FilePath(file), file) is { } verdict)
                return verdict;
        }
        return null;
    }

    // The same verdict for files named from the conformance root, each judged by the gate of the corpus it is in.
    public static ConformanceVerdict? SourceAvailability(params string[] files)
    {
        ArgumentNullException.ThrowIfNull(files);
        ConformanceGates gates = Gates();
        foreach (string file in files)
        {
            string corpus = file[..file.IndexOf('/', StringComparison.Ordinal)];
            if (Availability(Gate(corpus), gates, ConformancePath(file), file) is { } verdict)
                return verdict;
        }
        return null;
    }

    private static ConformanceVerdict? Availability(AssetGate gate, ConformanceGates gates, string path, string file)
    {
        if (gates is ConformanceGates.Unknown unknown)
            return new ConformanceVerdict.Fail($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
        if (gates is ConformanceGates.Only only && !only.Gates.Contains(gate))
            return new ConformanceVerdict.Skip($"gate {ConformanceGates.GateName(gate)} not selected");
        if (!System.IO.File.Exists(path))
            return gates is ConformanceGates.Only
                ? new ConformanceVerdict.Fail($"corpus not generated: {file}")
                : new ConformanceVerdict.Skip($"corpus not generated: {file}");
        if (IsPointer(path))
            return gates is ConformanceGates.Only
                ? new ConformanceVerdict.Fail($"LFS object missing: {file}")
                : new ConformanceVerdict.Skip($"LFS object not fetched: {file}");
        return null;
    }

    private static AssetGate Gate(string corpus) => VerificationAssets.Locate().Register.ById("conformance." + corpus).Gate;

    private static ConformanceGates Gates() =>
        ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static bool IsPointer(string path)
    {
        Span<byte> head = stackalloc byte[PointerPrefix.Length];
        using var stream = System.IO.File.OpenRead(path);
        return stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false) == head.Length
            && head.SequenceEqual(PointerPrefix);
    }
}

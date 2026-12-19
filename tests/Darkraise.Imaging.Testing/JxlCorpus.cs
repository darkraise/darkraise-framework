using System.Security.Cryptography;
using System.Text.Json;

namespace Darkraise.Imaging.Testing;

/// <summary>A file of a JPEG XL corpus case, or why a test skips it.</summary>
public sealed record JxlCaseFile(byte[]? Data, string? SkipReason);

/// <summary>
/// The JPEG XL decode corpora: <c>conformance/jpeg-xl</c> (gate commit, in Git LFS) and
/// <c>conformance/jpeg-xl-full</c> (gate nightly, materialized by
/// <c>generate.py jpeg-xl-full --materialize</c>, never committed). Each row's files are under
/// <c>cases/&lt;id&gt;/</c>; its <c>area</c> is the last decoder phase whose code it needs, and a row that rebuilds a
/// JPEG also names the area its pixels decode through (<c>pixelArea</c>).
/// </summary>
public sealed class JxlCorpus
{
    public const string CommitName = "jpeg-xl";
    public const string NightlyName = "jpeg-xl-full";

    public static IReadOnlyList<string> Areas { get; } =
    ["modular-core", "modular", "vardct", "filters", "colour", "features", "animation", "jbrd"];

    private static readonly Lazy<JxlCorpus> s_commit = new(() => Load(CommitName));
    private static readonly Lazy<JxlCorpus> s_nightly = new(() => Load(NightlyName));

    private readonly JsonDocument _source;
    private readonly JsonDocument _cases;

    private JxlCorpus(string name, string directory, JsonDocument source, JsonDocument cases)
    {
        Name = name;
        Directory = directory;
        _source = source;
        _cases = cases;
        Cases = cases.RootElement.GetProperty("cases").EnumerateArray().ToArray();
    }

    public string Name { get; }
    public string Directory { get; }
    public JsonElement Source => _source.RootElement;
    public IReadOnlyList<JsonElement> Cases { get; }
    public bool IsMaterialized => Name == NightlyName;

    public static JxlCorpus Commit => s_commit.Value;
    public static JxlCorpus Nightly => s_nightly.Value;
    public static IEnumerable<JxlCorpus> Both => [Commit, Nightly];

    public static JxlCorpus Load(string name)
    {
        if (name is not (CommitName or NightlyName))
            throw new ArgumentOutOfRangeException(nameof(name), name, "not a JPEG XL corpus");
        string directory = VerificationAssets.Path(Path.Combine("conformance", name));
        return new JxlCorpus(
            name,
            directory,
            JsonDocument.Parse(System.IO.File.ReadAllBytes(Path.Combine(directory, "source.json"))),
            JsonDocument.Parse(System.IO.File.ReadAllBytes(Path.Combine(directory, "cases.json")))
        );
    }

    /// <summary>The rows of both corpora a phase's theory decodes: those whose area, or whose pixels' area, is
    /// <paramref name="area"/>.</summary>
    public static IEnumerable<(JxlCorpus Corpus, JsonElement Row)> InArea(string area)
    {
        if (!Areas.Contains(area))
            throw new ArgumentOutOfRangeException(nameof(area), area, "not a JPEG XL corpus area");
        return Both.SelectMany(corpus =>
            corpus
                .Cases.Where(row =>
                    row.GetProperty("area").GetString() == area
                    || (row.TryGetProperty("pixelArea", out JsonElement pixels) && pixels.GetString() == area)
                )
                .Select(row => (corpus, row))
        );
    }

    public static (JxlCorpus Corpus, JsonElement Row) Find(string id) =>
        Both.SelectMany(corpus => corpus.Cases.Select(row => (corpus, row))).Single(entry => Id(entry.row) == id);

    public static string Id(JsonElement row) => row.GetProperty("id").GetString()!;

    public static IEnumerable<string> Features(JsonElement row) =>
        row.GetProperty("features").EnumerateArray().Select(feature => feature.GetString()!);

    public static JsonElement File(JsonElement row, string name) =>
        row.GetProperty("files").EnumerateArray().Single(entry => entry.GetProperty("name").GetString() == name);

    public string PathOf(JsonElement row, string name) => Path.Combine(Directory, "cases", Id(row), name);

    /// <summary>A case file checked against its row's SHA-256. A nightly file is skipped when the nightly gate is
    /// not selected or, with no gate named, when the corpus was not materialized; with gates named, a missing file
    /// throws <see cref="MissingAssetException"/>, as an unfetched commit file does.</summary>
    public JxlCaseFile Read(JsonElement row, string name)
    {
        string path = PathOf(row, name);
        if (IsMaterialized)
        {
            ConformanceGates gates = ConformanceGates.Parse(Environment.GetEnvironmentVariable("DARKRAISE_CONFORMANCE_GATES"));
            if (gates is ConformanceGates.Unknown unknown)
                throw new InvalidOperationException($"unknown gate {unknown.Name} in DARKRAISE_CONFORMANCE_GATES");
            if (gates is ConformanceGates.Only only && !only.Gates.Contains(AssetGate.Nightly))
                return new JxlCaseFile(null, "gate nightly not selected");
            if (!System.IO.File.Exists(path))
            {
                string missing =
                    $"corpus not generated: {NightlyName}/cases/{Id(row)}/{name} — run "
                    + $"python3 tools/conformance/generate.py {NightlyName} --materialize tests/assets/verification/conformance/{NightlyName}";
                if (gates is ConformanceGates.Only)
                    throw new MissingAssetException(missing);
                return new JxlCaseFile(null, missing);
            }
        }
        else
        {
            path = VerificationAssets.Path(Path.Combine("conformance", Name, "cases", Id(row), name));
        }

        byte[] data = System.IO.File.ReadAllBytes(path);
        string expected = File(row, name).GetProperty("sha256").GetString()!;
        string actual = Convert.ToHexStringLower(SHA256.HashData(data));
        if (actual != expected)
            throw new InvalidDataException($"{Name}/cases/{Id(row)}/{name} has sha256 {actual}, cases.json says {expected}");
        return new JxlCaseFile(data, null);
    }
}

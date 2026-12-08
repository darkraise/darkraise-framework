using System.Text.Json;

namespace Darkraise.Imaging.Testing;

// A case source.json leaves out of the manifest because the reference decodes it differently.
public sealed record SimpleExcludedCase(string Id, string Reason, IReadOnlyList<string> Groups, int? Register);

// A manifest case whose pixels the reference does not vouch for: Refusal when it refuses the file, Difference when it
// gives another answer than the owner ruled.
public sealed record SimpleGeneratorOracleCase(string Id, string? Refusal, string? Difference, string? CrossCheck, int? Register);

public sealed record SimpleCorpusSource(
    IReadOnlyList<SimpleExcludedCase> Excluded,
    IReadOnlyList<SimpleGeneratorOracleCase> GeneratorOracle,
    string? GeneratorOracleRuling
);

// The decode corpora of the simple formats (conformance/bmp, ico, tga, pnm, qoi) as their guards and tests read them.
public static class SimpleCorpus
{
    private static readonly Dictionary<string, string[]> GroupsByFormat = new(StringComparer.Ordinal)
    {
        ["bmp"] = Split(
            "h12 h16 h40 h52 h56 h64 h108 h124 d1 d2 d4 d8 d16 d24 d32 rgb rle4 rle8 rle24 bitfields alphabitfields png jpeg "
                + "topdown bottomup icc size-1x1 size-odd list-b-a list-b-b list-b-c list-b-d list-b-e list-b-f list-b-g "
                + "list-b-h list-b-j list-b-k warn-truncated warn-corrupt-rle refuse"
        ),
        ["ico"] = Split(
            "ico cur bmp-d1 bmp-d4 bmp-d8 bmp-d24 bmp-d32 png set-16-32-48-256 list-i-a list-i-b list-i-c list-i-d list-i-e "
                + "list-i-f list-i-g list-i-h warn-truncated warn-corrupt-entry refuse"
        ),
        ["tga"] = Split(
            "type1 type2 type3 type9 type10 type11 d8 d15 d16 d24 d32 map15 map16 map24 map32 origin-bl origin-br origin-tl "
                + "origin-tr list-t-a list-t-b list-t-c list-t-d list-t-e list-t-f list-t-g list-t-h warn-truncated "
                + "warn-corrupt-rle refuse"
        ),
        ["pnm"] = Split(
            "p1 p2 p3 p4 p5 p6 p7 pf-color pf-gray maxval-1 maxval-15 maxval-255 maxval-1023 maxval-65535 pam-d1 pam-d2 pam-d3 "
                + "pam-d4 list-n-a list-n-b list-n-c list-n-d list-n-e warn-truncated warn-corrupt-sample refuse"
        ),
        ["qoi"] = Split(
            "rgb rgba op-rgb op-rgba op-index op-diff op-luma op-run list-q-a list-q-b list-q-c warn-truncated refuse"
        ),
    };

    public static IReadOnlyList<string> Formats { get; } = ["bmp", "ico", "tga", "pnm", "qoi"];

    public static IReadOnlyList<string> Groups(string format) =>
        GroupsByFormat.TryGetValue(format, out var groups)
            ? groups
            : throw new ArgumentException($"{format} is not a simple format", nameof(format));

    public static string Path(string format, string relative) =>
        VerificationAssets.Path(System.IO.Path.Combine("conformance", format, relative));

    // False until the format's corpus is generated: its directory then holds source.json alone.
    public static bool HasManifest(string format) => File.Exists(Path(format, "manifest.json"));

    public static ConformanceManifest LoadManifest(string format) => ConformanceManifest.Load(Path(format, "manifest.json"));

    public static SimpleCorpusSource LoadSource(string format)
    {
        string path = Path(format, "source.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement root = document.RootElement;
        return new SimpleCorpusSource(
            [
                .. Entries(root, "excluded")
                    .Select(e => new SimpleExcludedCase(
                        Text(e, "id") ?? throw new InvalidDataException($"{path}: an excluded entry has no id"),
                        Text(e, "reason") ?? "",
                        e.TryGetProperty("groups", out var groups) && groups.ValueKind == JsonValueKind.Array
                            ? [.. groups.EnumerateArray().Select(g => g.GetString() ?? "")]
                            : [],
                        Number(e, "register")
                    )),
            ],
            [
                .. Entries(root, "generatorOracle")
                    .Select(e => new SimpleGeneratorOracleCase(
                        Text(e, "id") ?? throw new InvalidDataException($"{path}: a generatorOracle entry has no id"),
                        Text(e, "refusal"),
                        Text(e, "difference"),
                        Text(e, "crossCheck"),
                        Number(e, "register")
                    )),
            ],
            Text(root, "generatorOracleRuling")
        );
    }

    private static string[] Split(string names) => names.Split(' ');

    private static JsonElement[] Entries(JsonElement root, string name) =>
        root.TryGetProperty(name, out var entries) && entries.ValueKind == JsonValueKind.Array
            ? [.. entries.EnumerateArray()]
            : [];

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int? Number(JsonElement element, string name) =>
        element.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetInt32(out int number)
            ? number
            : null;
}

using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Tests.Shaping;

// One line of HarfBuzz's shaping tests as conformance/shaping or shaping-nightly keeps it (the README's "Unicode and
// shaping corpora"). Set, file and line are the id's parts; the font is cases/<set>/<file name of FontPath>.
internal sealed record ShapingCase(
    string Corpus,
    string Id,
    string FontPath,
    int FaceIndex,
    string? Shapers,
    string Options,
    IReadOnlyList<int> Text,
    string Expected,
    string? Glyphs,
    string? Script,
    string? Direction,
    string? Shaper,
    IReadOnlyList<string> Lookups,
    IReadOnlyList<string> Uses,
    string? Group,
    IReadOnlyList<int> Before,
    IReadOnlyList<int> After
)
{
    public string Set => Id[..Id.IndexOf('/', StringComparison.Ordinal)];

    public string File => Id[(Id.IndexOf('/', StringComparison.Ordinal) + 1)..Id.LastIndexOf('/')] + ".tests";

    public bool HasSystemFont => FontPath.StartsWith('/');

    // The font's path inside its corpus, or null for a system font.
    public string? Font => HasSystemFont ? null : $"cases/{Set}/{FontPath[(FontPath.LastIndexOf('/') + 1)..]}";
}

internal sealed record ShapingCorpusFont(string Sha256, string Licence, IReadOnlyDictionary<int, IReadOnlySet<string>?> Faces);

internal sealed record ShapingSet(
    string Corpus,
    IReadOnlyList<ShapingCase> Cases,
    IReadOnlyDictionary<string, ShapingCorpusFont> Fonts
);

internal static class ShapingCorpus
{
    public const string Commit = "shaping";
    public const string Nightly = "shaping-nightly";
    public const string Deviation = "deviation";

    // The by-design reasons in the order Derive tries them (D14).
    public static readonly string[] Reasons =
    [
        "disabled-upstream",
        "system-font",
        "dfont",
        "option-not-offered",
        "hinted-funcs",
        "extents",
        "aat",
    ];

    public static readonly string[] Groups = ["basic", "gsub", "gpos", "extended", "arabic", "indic", "use"];

    private static readonly Lazy<IReadOnlyList<ShapingSet>> LoadedSets = new(() => [Load(Commit), Load(Nightly)]);
    private static readonly Lazy<IReadOnlyDictionary<string, string>> LoadedExclusions = new(LoadExclusions);
    private static readonly Lazy<IReadOnlyDictionary<string, IReadOnlySet<string>>> LoadedDisabled = new(LoadDisabled);

    public static IReadOnlyList<ShapingSet> Sets => LoadedSets.Value;

    public static IEnumerable<ShapingCase> AllCases => Sets.SelectMany(set => set.Cases);

    // Each excluded case's reason, by id.
    public static IReadOnlyDictionary<string, string> Exclusions => LoadedExclusions.Value;

    // The .tests files HarfBuzz's meson.build disables, per set.
    public static IReadOnlyDictionary<string, IReadOnlySet<string>> DisabledUpstream => LoadedDisabled.Value;

    public static bool IsRunning(ShapingCase row) => !Exclusions.ContainsKey(row.Id);

    public static string Path(string corpus, string file) => MetadataCorpus.ConformancePath(System.IO.Path.Combine(corpus, file));

    // Skips the row, or fails it when the selected gate promises the file, unless the corpus file is here.
    public static void Require(string corpus, string file)
    {
        switch (MetadataCorpus.SourceAvailability($"{corpus}/{file}"))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }

    // The by-design reason a portable API cannot run the case, or null (shaping_generate.py's derive_exclusion).
    // tables are the face's table tags, or null when the corpus records no readable face.
    public static string? Derive(ShapingCase row, IReadOnlySet<string>? tables)
    {
        if (DisabledUpstream[row.Set].Contains(row.File) || (row.Shapers is not null && !row.Shapers.Split(',').Contains("ot")))
            return "disabled-upstream";
        if (row.HasSystemFont)
            return "system-font";
        if (row.FontPath.EndsWith(".dfont", StringComparison.OrdinalIgnoreCase))
            return "dfont";
        HbOptions options = HbOptions.Parse(row.Options);
        if (options.Value("--shaper") == "fallback" || options.Has("--not-found-variation-selector-glyph"))
            return "option-not-offered";
        if (options.Value("--font-funcs") == "ft")
            return "hinted-funcs";
        if (options.Has("--show-extents"))
            return "extents";
        if (tables is not null && AppliesAat(tables, options))
            return "aat";
        return null;
    }

    // HarfBuzz 11.4.5 shapes with morx, kerx or trak (hb-ot-shape.cc: _hb_apply_morx and the planner).
    private static bool AppliesAat(IReadOnlySet<string> tables, HbOptions options)
    {
        char direction = options.Value("--direction") is { Length: > 0 } value ? char.ToLowerInvariant(value[0]) : 'l';
        bool horizontal = direction is 'l' or 'r';
        if ((tables.Contains("morx") || tables.Contains("mort")) && (horizontal || !tables.Contains("GSUB")))
            return true;
        if (tables.Contains("kerx") && !(tables.Contains("GSUB") && tables.Contains("GPOS")))
            return true;
        return tables.Contains("trak") && tables.Contains("STAT");
    }

    public static IReadOnlySet<string>? RecordedTables(ShapingCase row)
    {
        ShapingSet set = Sets.Single(s => s.Corpus == row.Corpus);
        return
            row.Font is { } font
            && set.Fonts.TryGetValue(font, out ShapingCorpusFont? entry)
            && entry.Faces.TryGetValue(row.FaceIndex, out IReadOnlySet<string>? tables)
            ? tables
            : null;
    }

    // The table tags of one face of an sfnt file or collection, read from its table directory.
    public static IReadOnlySet<string> ReadTables(ReadOnlySpan<byte> data, int faceIndex)
    {
        int offset = 0;
        if (data[..4].SequenceEqual("ttcf"u8))
            offset = checked((int)BinaryPrimitives.ReadUInt32BigEndian(data.Slice(12 + 4 * faceIndex, 4)));
        int count = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(offset + 4, 2));
        var tags = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < count; i++)
            tags.Add(Encoding.Latin1.GetString(data.Slice(offset + 12 + 16 * i, 4)));
        return tags;
    }

    private static ShapingSet Load(string corpus)
    {
        using JsonDocument document = JsonDocument.Parse(System.IO.File.ReadAllBytes(Path(corpus, "cases.json")));
        JsonElement root = document.RootElement;
        if (root.GetProperty("schemaVersion").GetInt32() != 1)
            throw new InvalidDataException($"{corpus}/cases.json: schemaVersion is not 1");
        var fonts = new Dictionary<string, ShapingCorpusFont>(StringComparer.Ordinal);
        foreach (JsonProperty font in root.GetProperty("fonts").EnumerateObject())
        {
            var faces = new Dictionary<int, IReadOnlySet<string>?>();
            foreach (JsonProperty face in font.Value.GetProperty("faces").EnumerateObject())
                faces[int.Parse(face.Name, System.Globalization.CultureInfo.InvariantCulture)] =
                    face.Value.ValueKind == JsonValueKind.Null ? null : Strings(face.Value).ToHashSet(StringComparer.Ordinal);
            fonts[font.Name] = new ShapingCorpusFont(
                font.Value.GetProperty("sha256").GetString()!,
                font.Value.GetProperty("licence").GetString()!,
                faces
            );
        }
        var cases = new List<ShapingCase>();
        foreach (JsonElement row in root.GetProperty("cases").EnumerateArray())
        {
            cases.Add(
                new ShapingCase(
                    corpus,
                    row.GetProperty("id").GetString()!,
                    row.GetProperty("fontPath").GetString()!,
                    row.TryGetProperty("faceIndex", out JsonElement face) ? face.GetInt32() : 0,
                    Text(row, "shapers"),
                    row.GetProperty("options").GetString()!,
                    [.. row.GetProperty("text").EnumerateArray().Select(cp => cp.GetInt32())],
                    row.GetProperty("expected").GetString()!,
                    Text(row, "glyphs"),
                    Text(row, "script"),
                    Text(row, "direction"),
                    Text(row, "shaper"),
                    row.TryGetProperty("lookups", out JsonElement lookups) ? Strings(lookups) : [],
                    row.TryGetProperty("uses", out JsonElement uses) ? Strings(uses) : [],
                    Text(row, "group"),
                    Numbers(row, "before"),
                    Numbers(row, "after")
                )
            );
        }
        return new ShapingSet(corpus, cases, fonts);
    }

    private static Dictionary<string, string> LoadExclusions()
    {
        using JsonDocument document = JsonDocument.Parse(System.IO.File.ReadAllBytes(Path(Commit, "exclusions.json")));
        var exclusions = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (JsonElement row in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = row.GetProperty("id").GetString()!;
            if (!exclusions.TryAdd(id, row.GetProperty("reason").GetString()!))
                throw new InvalidDataException($"exclusions.json lists {id} twice");
        }
        return exclusions;
    }

    private static Dictionary<string, IReadOnlySet<string>> LoadDisabled()
    {
        using JsonDocument document = JsonDocument.Parse(System.IO.File.ReadAllBytes(Path(Commit, "source.json")));
        return document
            .RootElement.GetProperty("disabledUpstream")
            .EnumerateObject()
            .ToDictionary(set => set.Name, set => (IReadOnlySet<string>)Strings(set.Value).ToHashSet(StringComparer.Ordinal));
    }

    private static string? Text(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static int[] Numbers(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement values)
            ? [.. values.EnumerateArray().Select(value => value.GetInt32())]
            : [];

    private static string[] Strings(JsonElement values) => [.. values.EnumerateArray().Select(value => value.GetString()!)];
}

// A test line's hb-shape options: "--name=value", "--name value" or a flag (shaping_generate.py's parse_options).
internal sealed class HbOptions
{
    private static readonly HashSet<string> ValueOptions = new(StringComparer.Ordinal)
    {
        "--shaper",
        "--shapers",
        "--font-funcs",
        "--face-loader",
        "--features",
        "--variations",
        "--font-size",
        "--font-ptem",
        "--face-index",
        "--direction",
        "--script",
        "--language",
        "--cluster-level",
        "--unicodes-before",
        "--unicodes-after",
        "--not-found-variation-selector-glyph",
        "--not-found-glyph",
    };

    private readonly Dictionary<string, string?> _options;

    private HbOptions(Dictionary<string, string?> options) => _options = options;

    public static HbOptions Parse(string text)
    {
        var options = new Dictionary<string, string?>(StringComparer.Ordinal);
        string[] tokens = Tokens(text);
        for (int i = 0; i < tokens.Length; i++)
        {
            int eq = tokens[i].IndexOf('=', StringComparison.Ordinal);
            string name = eq < 0 ? tokens[i] : tokens[i][..eq];
            if (ValueOptions.Contains(name))
                options[name] = eq >= 0 ? tokens[i][(eq + 1)..] : tokens[++i];
            else
                options[name] = null;
        }
        return new HbOptions(options);
    }

    public bool Has(string name) => _options.ContainsKey(name);

    public string? Value(string name) => _options.GetValueOrDefault(name);

    // Whitespace-separated words, double quotes grouping and removed, as shlex reads these lines.
    private static string[] Tokens(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        bool quoted = false,
            any = false;
        foreach (char c in text)
        {
            if (c == '"')
            {
                quoted = !quoted;
                any = true;
            }
            else if (char.IsWhiteSpace(c) && !quoted)
            {
                if (any)
                    tokens.Add(current.ToString());
                current.Clear();
                any = false;
            }
            else
            {
                current.Append(c);
                any = true;
            }
        }
        if (any)
            tokens.Add(current.ToString());
        return [.. tokens];
    }
}

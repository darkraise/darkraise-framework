using System.Text.Json;

namespace Darkraise.Imaging.Testing;

public enum AssetKind
{
    Corpus,
    Golden,
    Suite,
    Session,
    Capture,
    Table,
    Checklist,
}

public enum AssetStorage
{
    Git,
    Lfs,

    // Only manifest.json and source.json are in git; CI regenerates the files the manifest names.
    Generated,
}

public enum AssetGate
{
    Commit,
    Nightly,
    Milestone,
}

public sealed record RegisteredAsset(
    string Id,
    AssetKind Kind,
    string[] RequirementIds,
    string OwningDoc,
    string PathGlob,
    AssetStorage Storage,
    AssetGate Gate,
    string? Provenance,
    string? PassCriteriaRef
);

public sealed record MissingCheckResult(bool Ok, IReadOnlyList<string> Problems);

public sealed class AssetRegister
{
    private readonly Dictionary<string, RegisteredAsset> _byId;
    public IReadOnlyCollection<RegisteredAsset> Assets => _byId.Values;

    private AssetRegister(Dictionary<string, RegisteredAsset> byId) => _byId = byId;

    public static AssetRegister Load(string path)
    {
        if (!File.Exists(path))
            throw new MissingAssetException($"register.json not found: {path}");
        var file =
            JsonSerializer.Deserialize(File.ReadAllText(path), ImagingTestingJsonContext.Default.RegisterFile)
            ?? throw new MissingAssetException($"register.json empty: {path}");
        var map = new Dictionary<string, RegisteredAsset>();
        foreach (var a in file.Assets)
            map[a.Id] = new RegisteredAsset(
                a.Id,
                Enum.Parse<AssetKind>(a.Kind, ignoreCase: true),
                a.RequirementIds,
                a.OwningDoc,
                a.PathGlob,
                Enum.Parse<AssetStorage>(a.Storage, ignoreCase: true),
                Enum.Parse<AssetGate>(a.Gate, ignoreCase: true),
                a.Provenance,
                a.PassCriteriaRef
            );
        return new AssetRegister(map);
    }

    public RegisteredAsset ById(string id) =>
        _byId.TryGetValue(id, out var a) ? a : throw new MissingAssetException($"No registered asset '{id}'.");

    // Every non-suite entry's glob must match >=1 file (NFR-13). Suites are code, validated by trait elsewhere.
    public MissingCheckResult CheckCompleteness(string assetsRoot)
    {
        var problems = new List<string>();
        foreach (var a in _byId.Values)
        {
            if (a.Kind == AssetKind.Suite)
                continue;
            int slash = a.PathGlob.LastIndexOf('/');
            string subdir = slash < 0 ? "" : a.PathGlob[..slash];
            string pattern = slash < 0 ? a.PathGlob : a.PathGlob[(slash + 1)..];
            string dir = Path.Combine(assetsRoot, subdir);
            // "**" means "anywhere under this directory" (e.g. a golden asset split across
            // inputs/ and ps-ref/ subfolders) — walk recursively instead of the immediate
            // directory only, which every other (single "*") glob still uses.
            bool any =
                Directory.Exists(dir)
                && (
                    pattern == "**"
                        ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Any()
                        : Directory.EnumerateFiles(dir, pattern).Any()
                );
            if (!any)
                problems.Add($"[{a.Id}] glob '{a.PathGlob}' matched no files under {assetsRoot}");
        }
        return new MissingCheckResult(problems.Count == 0, problems);
    }
}

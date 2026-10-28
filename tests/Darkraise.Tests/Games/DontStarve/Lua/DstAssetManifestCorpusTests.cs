namespace Darkraise.Tests.Games.DontStarve.Lua;

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Games.DontStarve.Lua;
using Darkraise.Tests.Games.DontStarve.Anim;

/// <summary>
/// Builds a manifest for every installed mod (install/mods/*) and every workshop item, read-only, to measure whether
/// Unused stays honest on real mods. The report lands in %TEMP%\dst-corpus-asset-manifest-unused-sweep.md. The IO below
/// is deliberately the test's own: it must not depend on the modder's inputs, which are built later from this finding.
/// </summary>
public partial class DstAssetManifestCorpusTests(ITestOutputHelper output)
{
    private const int MaxHitLinesPerStem = 8;

    private const int MaxListedPerMod = 25;

    [GeneratedRegex("[A-Za-z0-9_]+")]
    private static partial Regex Token();

    // A stem's category is the lowest-ranked one any of its occurrences falls in, so a real reference outranks a
    // comment or a string table that merely shares the name.
    private static readonly string[] CategoryNames =
    [
        "asset-call-names-another-path",
        "atlas-registration-names-another-path",
        "anim-build-or-bank-name",
        "path-like-string",
        "strings-table",
        "commented-out-line",
        "other",
    ];

    private static bool HasAny(string text, params string[] markers) =>
        markers.Any(m => text.Contains(m, StringComparison.Ordinal));

    private static bool IsBenign(string category) => category is "strings-table" or "commented-out-line";

    private static int Rank(string text) =>
        text.StartsWith("--", StringComparison.Ordinal) ? 5
        : HasAny(text, "Asset(") ? 0
        : HasAny(text, "AddMinimapAtlas", "RegisterInventoryItemAtlas", "RegisterScrapbookIconAtlas") ? 1
        : HasAny(text, "SetBuild", "SetBank", "AnimState") ? 2
        : HasAny(text, ".tex", ".xml", ".zip", "images/", "anim/", "sound/") ? 3
        : HasAny(text, "STRINGS.") ? 4
        : 6;

    private sealed record ModRoot(string Path, string Kind)
    {
        public string Name => System.IO.Path.GetFileName(Path);
    }

    private sealed record UnusedHit(string Path, string Category, string File, int Line, string Text);

    private sealed class ModResult(ModRoot root)
    {
        public ModRoot Root { get; } = root;

        public int LuaFiles { get; set; }

        public int LuaSkipped { get; set; }

        public int AssetFiles { get; set; }

        public Dictionary<DstManifestGroup, int> Counts { get; } = [];

        public int References { get; set; }

        public int ReferencesPaired { get; set; }

        public Dictionary<string, (int Total, int Paired)> ByCall { get; } = new(StringComparer.Ordinal);

        public int Unused => Counts.GetValueOrDefault(DstManifestGroup.Unused);

        public List<UnusedHit> Hits { get; } = [];
    }

    private sealed class GameFiles
    {
        private readonly string _data;
        private readonly HashSet<string> _bundled = new(StringComparer.OrdinalIgnoreCase);

        public GameFiles(string install)
        {
            _data = Path.Combine(install, "data");
            string bundles = Path.Combine(_data, "databundles");
            if (!Directory.Exists(bundles))
                return;
            foreach (string zip in Directory.GetFiles(bundles, "*.zip"))
            {
                using var archive = ZipFile.OpenRead(zip);
                foreach (var entry in archive.Entries)
                    _bundled.Add(entry.FullName.Replace('\\', '/'));
            }
        }

        public bool Has(string path) => _bundled.Contains(path) || ExistsUnder(_data, path);
    }

    private static bool ExistsUnder(string root, string relative)
    {
        string normalized = relative.Replace('/', Path.DirectorySeparatorChar);
        if (normalized.Contains('\0') || Path.IsPathRooted(normalized))
            return false;
        string full = Path.GetFullPath(Path.Combine(root, normalized));
        string prefix = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && File.Exists(full);
    }

    private static List<ModRoot> ModRoots(string modsFolder, string? workshop)
    {
        var roots = new List<ModRoot>();
        foreach ((string folder, string kind) in new[] { (modsFolder, "installed"), (workshop ?? "", "workshop") })
        {
            if (!Directory.Exists(folder))
                continue;
            foreach (string dir in Directory.GetDirectories(folder).Order(StringComparer.OrdinalIgnoreCase))
            {
                if (File.Exists(Path.Combine(dir, "modinfo.lua")))
                    roots.Add(new ModRoot(dir, kind));
            }
        }
        return roots;
    }

    // M6: the mod's asset files.
    private static bool IsAssetFile(string relative)
    {
        string[] parts = relative.Split('/');
        if (parts[..^1].Any(d => d.StartsWith('.')))
            return false;
        if (
            parts.Length > 1
            && (
                parts[0].Equals("exported", StringComparison.OrdinalIgnoreCase)
                || parts[0].Equals("scripts", StringComparison.OrdinalIgnoreCase)
            )
        )
            return false;
        return Path.GetExtension(relative).ToLowerInvariant() switch
        {
            ".zip" => relative.StartsWith("anim/", StringComparison.OrdinalIgnoreCase),
            ".dyn" => relative.StartsWith("anim/dynamic/", StringComparison.OrdinalIgnoreCase),
            ".xml" or ".tex" => true,
            ".fev" or ".fsb" => relative.StartsWith("sound/", StringComparison.OrdinalIgnoreCase),
            ".ksh" => relative.StartsWith("shaders/", StringComparison.OrdinalIgnoreCase),
            _ => false,
        };
    }

    private static string Relative(string root, string full) => Path.GetRelativePath(root, full).Replace('\\', '/');

    private static string? ReadShared(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var reader = new StreamReader(stream, Encoding.UTF8, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static DstAtlasTexture AtlasTextureOf(string root, string relativeXml)
    {
        try
        {
            string texture = AtlasXml
                .Parse(File.ReadAllBytes(Path.Combine(root, relativeXml)))
                .TextureFilename.Replace('\\', '/');
            int slash = relativeXml.LastIndexOf('/');
            return new DstAtlasTexture(slash < 0 ? texture : relativeXml[..(slash + 1)] + texture, null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            return new DstAtlasTexture(null, ex.Message);
        }
    }

    private static string Strip(string path) => path.StartsWith('/') ? path[1..] : path;

    private static ModResult Sweep(ModRoot root, GameFiles game)
    {
        var result = new ModResult(root);
        var luaFiles = new List<DstManifestLuaFile>();
        var lines = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        var tokens = new Dictionary<string, List<(string File, int Line)>>(StringComparer.OrdinalIgnoreCase);
        var assetFiles = new List<DstManifestAssetFile>();
        foreach (string full in Directory.EnumerateFiles(root.Path, "*", SearchOption.AllDirectories))
        {
            string relative = Relative(root.Path, full);
            if (relative.EndsWith(".lua", StringComparison.OrdinalIgnoreCase))
            {
                if (relative.Equals("modinfo.lua", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (ReadShared(full) is not { } text)
                {
                    result.LuaSkipped++;
                    continue;
                }
                luaFiles.Add(new DstManifestLuaFile(relative, DstAssetDeclarations.Collect(LuaParsedText.Parse(text))));
                string[] fileLines = text.Split('\n');
                lines[relative] = fileLines;
                for (int i = 0; i < fileLines.Length; i++)
                {
                    foreach (Match token in Token().Matches(fileLines[i]))
                    {
                        if (!tokens.TryGetValue(token.Value, out var places))
                            tokens[token.Value] = places = [];
                        if (places.Count < MaxHitLinesPerStem * 4)
                            places.Add((relative, i));
                    }
                }
            }
            else if (IsAssetFile(relative))
            {
                assetFiles.Add(new DstManifestAssetFile(relative, new FileInfo(full).LastWriteTimeUtc.Ticks));
            }
        }
        result.LuaFiles = luaFiles.Count;
        result.AssetFiles = assetFiles.Count;

        var modinfo = ReadShared(Path.Combine(root.Path, "modinfo.lua"));
        var manifest = DstAssetManifest.Build(
            new DstManifestInput(
                luaFiles,
                assetFiles,
                modinfo is null ? [] : DstAssetDeclarations.ModInfoIconPaths(LuaParsedText.Parse(modinfo)),
                (type, path) =>
                {
                    if (DstAssetDeclarations.IsNameOnly(type, path))
                        return new DstAssetResolution(DstAssetLocation.NameOnly, null);
                    string bare = Strip(path);
                    if (ExistsUnder(root.Path, bare))
                        return new DstAssetResolution(DstAssetLocation.Mod, null);
                    return new DstAssetResolution(game.Has(bare) ? DstAssetLocation.Game : DstAssetLocation.Missing, null);
                },
                xml => AtlasTextureOf(root.Path, xml),
                _ => null,
                _ => null
            )
        );
        foreach (var row in manifest.Rows)
            result.Counts[row.Group] = result.Counts.GetValueOrDefault(row.Group) + 1;

        var declared = new HashSet<string>(
            luaFiles.SelectMany(f => f.Facts.Assets).Where(a => a.Path is not null).Select(a => Strip(a.Path!)),
            StringComparer.OrdinalIgnoreCase
        );
        foreach (var reference in luaFiles.SelectMany(f => f.Facts.References))
        {
            bool paired = declared.Contains(Strip(reference.Path));
            result.References++;
            result.ReferencesPaired += paired ? 1 : 0;
            var (total, pairedCount) = result.ByCall.GetValueOrDefault(reference.Call);
            result.ByCall[reference.Call] = (total + 1, pairedCount + (paired ? 1 : 0));
        }

        foreach (var row in manifest.Rows.Where(r => r.Group == DstManifestGroup.Unused))
        {
            string stem = Path.GetFileNameWithoutExtension(row.Path);
            if (stem.Length < 3 || !tokens.TryGetValue(stem, out var places))
                continue;
            UnusedHit? best = null;
            int bestRank = int.MaxValue;
            foreach (var (file, line) in places.Take(MaxHitLinesPerStem))
            {
                string text = lines[file][line].Trim();
                int rank = Rank(text);
                if (rank < bestRank)
                {
                    bestRank = rank;
                    best = new UnusedHit(
                        row.Path,
                        CategoryNames[rank],
                        file,
                        line + 1,
                        text.Length > 140 ? text[..140] + "…" : text
                    );
                }
            }
            result.Hits.Add(best!);
        }
        return result;
    }

    private static string Report(string install, IReadOnlyList<ModResult> results)
    {
        var text = new StringBuilder();
        var culture = CultureInfo.InvariantCulture;
        int unused = results.Sum(r => r.Unused);
        int hits = results.Sum(r => r.Hits.Count);
        text.AppendLine("# Asset manifest Unused sweep (generated by DstAssetManifestCorpusTests)");
        text.AppendLine();
        text.AppendLine(
            culture,
            $"install={install} mods={results.Count} luaFiles={results.Sum(r => r.LuaFiles)} luaSkipped={results.Sum(r => r.LuaSkipped)} assetFiles={results.Sum(r => r.AssetFiles)}"
        );
        text.AppendLine();
        text.AppendLine("## Totals");
        text.AppendLine();
        foreach (var group in Enum.GetValues<DstManifestGroup>())
            text.AppendLine(culture, $"- {group}: {results.Sum(r => r.Counts.GetValueOrDefault(group))}");
        text.AppendLine();
        int unexplained = results.Sum(r => r.Hits.Count(h => !IsBenign(h.Category)));
        text.AppendLine(
            culture,
            $"STOP-RULE: {unexplained} of {unused} Unused files ({(unused == 0 ? 0 : 100.0 * unexplained / unused):0.0}%) have their stem in the mod's Lua text outside a STRINGS table or a comment (all stems in Lua: {hits}). Verdict: {(unexplained * 5 > unused ? "STOP" : "ok")}"
        );
        text.AppendLine();
        text.AppendLine("## Why the Unused files with their stem in Lua were not reached");
        text.AppendLine();
        foreach (string category in CategoryNames)
        {
            var inCategory = results
                .SelectMany(r => r.Hits.Select(h => (Mod: r.Root.Name, Hit: h)))
                .Where(x => x.Hit.Category == category)
                .ToList();
            int mods = inCategory.Select(x => x.Mod).Distinct().Count();
            text.AppendLine(
                culture,
                $"- {category}: {inCategory.Count} files in {mods} mods{(mods > 1 && !IsBenign(category) ? " SHARED" : "")}"
            );
        }
        text.AppendLine();
        text.AppendLine("## Atlas registration calls paired with an Asset() of the same path");
        text.AppendLine();
        int references = results.Sum(r => r.References);
        int paired = results.Sum(r => r.ReferencesPaired);
        text.AppendLine(culture, $"- all: {paired} of {references} ({(references == 0 ? 0 : 100.0 * paired / references):0.0}%)");
        text.AppendLine(
            culture,
            $"- PAIRING-RULE: {(references > 0 && paired * 10 >= references * 9 ? "MOVE named-but-undeclared files to Mismatched" : "keep them under OK")}"
        );
        foreach (string call in results.SelectMany(r => r.ByCall.Keys).Distinct().Order(StringComparer.Ordinal))
        {
            int total = results.Sum(r => r.ByCall.GetValueOrDefault(call).Total);
            int callPaired = results.Sum(r => r.ByCall.GetValueOrDefault(call).Paired);
            text.AppendLine(culture, $"- {call}: {callPaired} of {total}");
        }
        text.AppendLine();
        text.AppendLine("## Per mod");
        foreach (var r in results)
        {
            text.AppendLine();
            text.AppendLine(
                culture,
                $"### {r.Root.Name} ({r.Root.Kind}) lua={r.LuaFiles} files={r.AssetFiles} missing={r.Counts.GetValueOrDefault(DstManifestGroup.Missing)} mismatched={r.Counts.GetValueOrDefault(DstManifestGroup.Mismatched)} unused={r.Unused} computed={r.Counts.GetValueOrDefault(DstManifestGroup.Computed)} ok={r.Counts.GetValueOrDefault(DstManifestGroup.Ok)}"
            );
            var real = r.Hits.Where(h => !IsBenign(h.Category)).ToList();
            foreach (var hit in real.Take(MaxListedPerMod))
                text.AppendLine(culture, $"- `{hit.Path}` [{hit.Category}] {hit.File}:{hit.Line}: `{hit.Text}`");
            if (real.Count > MaxListedPerMod)
                text.AppendLine(culture, $"- … {real.Count - MaxListedPerMod} more");
            if (r.Hits.Count > real.Count)
                text.AppendLine(culture, $"- {r.Hits.Count - real.Count} more only in a STRINGS table or a comment");
        }
        return text.ToString();
    }

    [Fact]
    public void M6_TheUnusedRule_OverTheInstalledAndWorkshopMods_IsReadOnly_AndReported()
    {
        string install = DstCorpus.RequireInstall();
        string modsFolder = Path.Combine(install, "mods");
        string? workshop = DstCorpus.Workshop(install);
        var roots = ModRoots(modsFolder, workshop);
        Assert.NotEmpty(roots);
        var snapshot = DstCorpus.Snapshot(modsFolder, workshop, Path.Combine(install, "data", "databundles"));
        var game = new GameFiles(install);

        var results = roots.Select(root => Sweep(root, game)).ToList();

        string report = Report(install, results);
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "dst-corpus-asset-manifest-unused-sweep.md"), report);
        output.WriteLine(report.Split("## Per mod")[0]);
        snapshot.AssertUnchanged();
        Assert.True(results.Sum(r => r.LuaFiles) > 0, "no Lua file was read from any mod");
    }
}

namespace Darkraise.Games.DontStarve.Lua;

public enum DstAssetLocation
{
    Mod,
    Game,
    NameOnly,
    Unknown,
    Missing,
}

/// <summary>Where a declared path resolves. <paramref name="UnknownCause"/> says why the game was not checked.</summary>
public sealed record DstAssetResolution(DstAssetLocation Location, string? UnknownCause);

public enum DstManifestGroup
{
    Missing,
    Mismatched,
    Unused,
    Computed,
    Ok,
}

public enum DstManifestSeverity
{
    Error,
    Warning,
    Info,
    None,
}

public sealed record DstManifestLuaFile(string RelativePath, DstAssetFileFacts Facts);

/// <summary>An asset file of the mod; <paramref name="RelativePath"/> is its on-disk spelling.</summary>
public sealed record DstManifestAssetFile(string RelativePath, long LastWriteUtcTicks);

public sealed record DstAtlasTexture(string? TexturePath, string? Error);

public sealed record DstScmlSource(string RelativePath, long LastWriteUtcTicks);

public sealed record DstManifestInput(
    IReadOnlyList<DstManifestLuaFile> LuaFiles,
    IReadOnlyList<DstManifestAssetFile> AssetFiles,
    IReadOnlyList<string> ModInfoIconPaths,
    Func<string, string, DstAssetResolution> Resolve,
    Func<string, DstAtlasTexture> AtlasTextureOf,
    Func<string, string?> AnimZipFailureOf,
    Func<string, DstScmlSource?> ScmlSourceOf
);

public sealed record DstManifestRow(
    DstManifestGroup Group,
    DstManifestSeverity Severity,
    string? Type,
    string Path,
    string? DeclaredIn,
    int Line,
    int StartColumn,
    DstAssetLocation? Location,
    string Reason,
    int Matches
);

/// <summary>The manifest rows of a mod. <paramref name="NoDeclarationsRead"/> is true when no Lua file other than the
/// root <c>modinfo.lua</c> carries an asset fact, so its Unused rows may be files the mod does use.</summary>
public sealed record DstManifest(IReadOnlyList<DstManifestRow> Rows, bool NoDeclarationsRead = false);

/// <summary>Builds the asset manifest of a mod from what its Lua files declare and the files on disk. Pure: every
/// outside answer comes from a delegate in the input.</summary>
public static class DstAssetManifest
{
    public static DstManifest Build(DstManifestInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new DstManifest(new Builder(input).Run(), NoDeclarationsRead(input.LuaFiles));
    }

    private static bool NoDeclarationsRead(IReadOnlyList<DstManifestLuaFile> luaFiles) =>
        luaFiles
            .Where(lua => !string.Equals(lua.RelativePath, "modinfo.lua", StringComparison.OrdinalIgnoreCase))
            .All(lua =>
                lua.Facts.Assets.Count == 0
                && lua.Facts.AssetTables.Count == 0
                && lua.Facts.References.Count == 0
                && !lua.Facts.AssignsAssetsNonLiterally
            );

    private static string Bare(string path) => path.StartsWith('/') ? path[1..] : path;

    private static bool EndsWith(string path, string extension) => path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

    private static DstManifestSeverity SeverityOf(DstManifestGroup group) =>
        group switch
        {
            DstManifestGroup.Missing => DstManifestSeverity.Error,
            DstManifestGroup.Mismatched => DstManifestSeverity.Warning,
            DstManifestGroup.Unused => DstManifestSeverity.Info,
            _ => DstManifestSeverity.None,
        };

    private static string? ExpectedExtension(string type) =>
        type switch
        {
            "ANIM" or "DYNAMIC_ANIM" => ".zip",
            "ATLAS" or "ATLAS_BUILD" => ".xml",
            "IMAGE" => ".tex",
            "SOUNDPACKAGE" => ".fev",
            "SOUND" => ".fsb",
            "SHADER" => ".ksh",
            _ => null,
        };

    private static string UnusedType(string relativePath)
    {
        if (EndsWith(relativePath, ".zip"))
            return relativePath.StartsWith("anim/dynamic/", StringComparison.OrdinalIgnoreCase) ? "DYNAMIC_ANIM" : "ANIM";
        if (EndsWith(relativePath, ".xml"))
            return "ATLAS";
        if (EndsWith(relativePath, ".tex"))
            return "IMAGE";
        if (EndsWith(relativePath, ".fev"))
            return "SOUNDPACKAGE";
        if (EndsWith(relativePath, ".fsb"))
            return "SOUND";
        if (EndsWith(relativePath, ".ksh"))
            return "SHADER";
        return EndsWith(relativePath, ".dyn") ? "PKGREF" : "FILE";
    }

    private readonly record struct Site(string File, int Line, int Column);

    private sealed class Builder
    {
        private readonly DstManifestInput input;
        private readonly List<DstManifestAssetFile> files = [];
        private readonly Dictionary<string, DstManifestAssetFile> byPath = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> declared = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> used = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> named = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, Site> sites = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, DstAtlasTexture> atlases = new(StringComparer.OrdinalIgnoreCase);
        private readonly List<DstManifestRow> rows = [];

        public Builder(DstManifestInput input)
        {
            this.input = input;
            foreach (var file in input.AssetFiles)
            {
                if (byPath.TryAdd(file.RelativePath, file))
                    files.Add(file);
            }
        }

        public List<DstManifestRow> Run()
        {
            foreach (var lua in input.LuaFiles)
            {
                foreach (var declaration in lua.Facts.Assets)
                    Declare(lua.RelativePath, declaration);
            }
            NameFiles();
            UseAtlasTextures();
            AddUnused();
            return rows.OrderBy(r => r.Group)
                .ThenBy(r => r.Path, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.DeclaredIn, StringComparer.OrdinalIgnoreCase)
                .ThenBy(r => r.Line)
                .ThenBy(r => r.StartColumn)
                .ThenBy(r => r.Reason, StringComparer.Ordinal)
                .ToList();
        }

        private DstManifestAssetFile? FileOf(string path) => byPath.GetValueOrDefault(Bare(path));

        private DstAtlasTexture AtlasTextureOf(string xml)
        {
            if (!atlases.TryGetValue(xml, out var texture))
                atlases[xml] = texture = input.AtlasTextureOf(xml);
            return texture;
        }

        private void Reach(DstManifestAssetFile file, Site? site)
        {
            used.Add(file.RelativePath);
            if (site is { } s)
                sites.TryAdd(file.RelativePath, s);
        }

        private void Add(
            DstManifestGroup group,
            string? type,
            string path,
            string? declaredIn,
            int line,
            int column,
            DstAssetLocation? location,
            string reason,
            int matches = 0
        ) =>
            rows.Add(
                new DstManifestRow(group, SeverityOf(group), type, path, declaredIn, line, column, location, reason, matches)
            );

        private void Declare(string luaFile, DstAssetDeclaration d)
        {
            var site = new Site(luaFile, d.Line, d.StartColumn);
            if (d.Path is null)
            {
                DeclareComputed(luaFile, d, site);
                return;
            }

            var resolution = input.Resolve(d.Type, d.Path);
            var file = FileOf(d.Path);
            if (file is not null)
            {
                declared.Add(file.RelativePath);
                Reach(file, site);
            }

            bool missing = resolution.Location == DstAssetLocation.Missing;
            if (missing)
            {
                string reason = DstAssetDeclarations.IsSoundAsset(d.Type, d.Path)
                    ? $"Clients stop loading with \"Could not find an asset matching {d.Path}\"; dedicated servers skip sound assets."
                    : $"The game stops loading with \"Could not find an asset matching {d.Path}\" when this loads.";
                Add(DstManifestGroup.Missing, d.Type, d.Path, luaFile, d.Line, d.StartColumn, resolution.Location, reason);
            }

            var problems = Problems(d, resolution.Location, file);
            foreach (string problem in problems)
                Add(DstManifestGroup.Mismatched, d.Type, d.Path, luaFile, d.Line, d.StartColumn, resolution.Location, problem);

            if (!missing && problems.Count == 0)
            {
                string reason = resolution.Location switch
                {
                    DstAssetLocation.Mod => "In this mod",
                    DstAssetLocation.Game => "Game file",
                    DstAssetLocation.NameOnly => "Name, not a file",
                    _ => $"Game not checked ({resolution.UnknownCause})",
                };
                Add(DstManifestGroup.Ok, d.Type, d.Path, luaFile, d.Line, d.StartColumn, resolution.Location, reason);
            }
        }

        private void DeclareComputed(string luaFile, DstAssetDeclaration d, Site site)
        {
            if (d.Pattern is null)
            {
                Add(DstManifestGroup.Computed, d.Type, "", luaFile, d.Line, d.StartColumn, null, "path built in code");
                return;
            }

            int matches = 0;
            string bare = Bare(d.Pattern);
            foreach (var file in files)
            {
                if (!DstAssetDeclarations.PatternMatches(bare, file.RelativePath))
                    continue;
                matches++;
                Reach(file, site);
            }
            Add(
                DstManifestGroup.Computed,
                d.Type,
                d.Pattern,
                luaFile,
                d.Line,
                d.StartColumn,
                null,
                matches == 1 ? "matches 1 file" : $"matches {matches} files",
                matches
            );
        }

        private List<string> Problems(DstAssetDeclaration d, DstAssetLocation location, DstManifestAssetFile? file)
        {
            var problems = new List<string>();
            string bare = Bare(d.Path!);

            string? extension = ExpectedExtension(d.Type);
            if (extension is not null && !EndsWith(bare, extension))
                problems.Add($"{d.Type} expects a {extension} file.");

            if (!DstAssetDeclarations.KnownTypes.Contains(d.Type))
                problems.Add($"Unknown asset type {d.Type}; the game may ignore this asset");

            if (location != DstAssetLocation.Mod || file is null)
                return problems;

            if (d.Type is "ATLAS" or "ATLAS_BUILD" && EndsWith(bare, ".xml"))
            {
                var texture = AtlasTextureOf(file.RelativePath);
                if (texture.Error is not null)
                    problems.Add($"Atlas XML could not be read: {texture.Error}");
                else if (
                    texture.TexturePath is not null
                    && input.Resolve("IMAGE", texture.TexturePath).Location == DstAssetLocation.Missing
                )
                    problems.Add($"The atlas names {texture.TexturePath}, which is not in this mod or the game.");
            }

            if (!string.Equals(bare, file.RelativePath, StringComparison.Ordinal))
                problems.Add($"Letter case differs from {file.RelativePath}; fails on a Linux dedicated server");

            if (d.Type is "ANIM" or "DYNAMIC_ANIM" && EndsWith(bare, ".zip"))
            {
                string? failure = input.AnimZipFailureOf(file.RelativePath);
                if (failure is not null)
                    problems.Add($"The animation index could not read this zip: {failure}");

                var scml = input.ScmlSourceOf(file.RelativePath);
                if (scml is not null && file.LastWriteUtcTicks > scml.LastWriteUtcTicks)
                    problems.Add($"Edited after {scml.RelativePath}; saving the SCML rebuilds this zip and drops those edits.");
            }

            return problems;
        }

        private void NameFiles()
        {
            foreach (string icon in input.ModInfoIconPaths)
                Name(icon, new Site("modinfo.lua", 0, 0), "Named by modinfo.lua");

            foreach (var lua in input.LuaFiles)
            {
                foreach (var reference in lua.Facts.References)
                {
                    Name(
                        reference.Path,
                        new Site(lua.RelativePath, reference.Line, reference.StartColumn),
                        $"Named by {reference.Call} in {lua.RelativePath}:{reference.Line + 1}"
                    );
                }
            }

            foreach (var lua in input.LuaFiles)
            {
                foreach (string literal in lua.Facts.PathLiterals)
                {
                    if (FileOf(literal) is { } file)
                        Reach(file, null);
                }
            }
        }

        private void Name(string path, Site site, string reason)
        {
            if (FileOf(path) is not { } file)
                return;
            Reach(file, site);
            if (declared.Contains(file.RelativePath) || !named.Add(file.RelativePath))
                return;
            Add(DstManifestGroup.Ok, null, file.RelativePath, site.File, site.Line, site.Column, DstAssetLocation.Mod, reason);
        }

        private void UseAtlasTextures()
        {
            var atlasFiles = used.Where(p => EndsWith(p, ".xml")).Order(StringComparer.OrdinalIgnoreCase).ToList();
            // "Already used" means before this step: another atlas naming the same texture must not hide its row.
            var usedBefore = new HashSet<string>(used, StringComparer.OrdinalIgnoreCase);
            var rowed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string xml in atlasFiles)
            {
                if (AtlasTextureOf(xml).TexturePath is not { } texturePath || FileOf(texturePath) is not { } texture)
                    continue;
                used.Add(texture.RelativePath);
                if (
                    usedBefore.Contains(texture.RelativePath)
                    || declared.Contains(texture.RelativePath)
                    || named.Contains(texture.RelativePath)
                    || rowed.Contains(texture.RelativePath)
                )
                    continue;
                if (!sites.TryGetValue(xml, out var site))
                    continue;
                rowed.Add(texture.RelativePath);
                Add(
                    DstManifestGroup.Ok,
                    null,
                    texture.RelativePath,
                    site.File,
                    site.Line,
                    site.Column,
                    DstAssetLocation.Mod,
                    $"Used by atlas {byPath[xml].RelativePath}"
                );
            }
        }

        private void AddUnused()
        {
            foreach (var file in files)
            {
                if (used.Contains(file.RelativePath))
                    continue;
                Add(
                    DstManifestGroup.Unused,
                    UnusedType(file.RelativePath),
                    file.RelativePath,
                    null,
                    -1,
                    -1,
                    DstAssetLocation.Mod,
                    "not declared"
                );
            }
        }
    }
}

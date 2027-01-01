using System.Globalization;
using System.Text.Json;
using Darkraise.IO;

namespace Darkraise.Imaging.Testing;

public static class ConformanceManifestCheck
{
    private const string RegisterDirectory = "docs/dforge/registers/";

    private static readonly string[] RefusalTypes =
    [
        nameof(MalformedFileException),
        nameof(UnsupportedFormatException),
        nameof(LimitExceededException),
    ];

    public static IReadOnlyList<string> Check(string verificationRoot, string repositoryRoot)
    {
        ArgumentNullException.ThrowIfNull(verificationRoot);
        ArgumentNullException.ThrowIfNull(repositoryRoot);

        var problems = new List<string>();
        var register = AssetRegister.Load(Path.Combine(verificationRoot, "register.json"));
        var tolerances = ToleranceTable.Load(Path.Combine(verificationRoot, "tolerances.json"));
        string conformance = Path.Combine(verificationRoot, "conformance");
        if (!Directory.Exists(conformance))
            return problems;

        foreach (var directory in Directory.EnumerateDirectories(conformance).Order(StringComparer.Ordinal))
        {
            string manifestPath = Path.Combine(directory, "manifest.json");
            if (!File.Exists(manifestPath))
                continue;
            string format = Path.GetFileName(directory);
            string prefix = $"conformance/{format}/";
            ConformanceManifest manifest;
            try
            {
                manifest = ConformanceManifest.Load(manifestPath);
            }
            catch (Exception ex) when (ex is InvalidDataException or System.Text.Json.JsonException)
            {
                problems.Add($"{prefix}manifest.json: {ex.Message}");
                continue;
            }

            if (manifest.SchemaVersion != 1)
                problems.Add(
                    $"{prefix}manifest.json: schemaVersion is {manifest.SchemaVersion.ToString(CultureInfo.InvariantCulture)}, not 1"
                );

            var asset = register.Assets.FirstOrDefault(a => a.Id == $"conformance.{format}");
            bool generated = asset?.Storage == AssetStorage.Generated;

            var seen = new HashSet<string>(StringComparer.Ordinal);
            var named = new HashSet<string>(StringComparer.Ordinal);
            foreach (var row in manifest.Cases)
            {
                if (!seen.Add(row.Id))
                    problems.Add($"{prefix}manifest.json: duplicate id {row.Id}");
                string[] files =
                [
                    row.Input,
                    .. row.Reference is null ? [] : new[] { row.Reference },
                    .. row.Frames ?? [],
                    .. row.SubImages ?? [],
                ];
                foreach (var file in files)
                {
                    named.Add(file);
                    if (!generated && !File.Exists(Path.Combine(directory, file)))
                        problems.Add($"{prefix}manifest.json: missing file {prefix}{file}");
                }
                bool hasFrames = row.Frames is { Count: > 0 } || row.SubImages is { Count: > 0 };
                if (row.Outcome == "decode" && row.Reference is null && !hasFrames)
                    problems.Add($"{prefix}manifest.json: decode row {row.Id} has no reference");
                if (row.Outcome == "decode" && row.Reference is not null && hasFrames)
                    problems.Add($"{prefix}manifest.json: decode row {row.Id} has both reference and frames");
                if (row.Outcome == "refuse" && (row.Reference is not null || row.Frames is not null || row.SubImages is not null))
                    problems.Add($"{prefix}manifest.json: refuse row {row.Id} has a reference");
                else if (
                    row.Frames is not null
                    && row.FrameSizes is null
                    && (row.LoopCount is null || row.DelayTicks?.Count != row.Frames.Count)
                )
                    problems.Add($"{prefix}manifest.json: frames row {row.Id} lacks loopCount or delayTicks matching its frames");
                // An icon's frames carry their sizes instead of an animation.
                if (row.FrameSizes is not null && row.FrameSizes.Count != (row.Frames?.Count ?? 0))
                    problems.Add(
                        string.Create(
                            CultureInfo.InvariantCulture,
                            $"{prefix}manifest.json: frameSizes of {row.Id} has {row.FrameSizes.Count} entries for {row.Frames?.Count ?? 0} frames"
                        )
                    );
                if (row.PixelFormat is not null && !ConformancePixelFormats.TryParse(row.PixelFormat, out _))
                    problems.Add($"{prefix}manifest.json: pixelFormat {row.PixelFormat} names no pixel format");
                if (row.Exception is not null && (row.Outcome != "refuse" || !RefusalTypes.Contains(row.Exception)))
                    problems.Add($"{prefix}manifest.json: case {row.Id}: exception {row.Exception} is not a refusal's type");
                if (row.Oracle is not null && row.Oracle != "generator")
                    problems.Add($"{prefix}manifest.json: case {row.Id}: oracle must be \"generator\"");
                if (row.Pending is not null && !PendingNamesARow(row.Pending, repositoryRoot))
                    problems.Add($"{prefix}manifest.json: case {row.Id} has bad pending {row.Pending}");
            }

            var generatorCases = manifest
                .Cases.Where(c => c.Oracle == "generator")
                .Select(c => c.Id)
                .ToHashSet(StringComparer.Ordinal);
            var listed = GeneratorOracleIds(Path.Combine(directory, "source.json"));
            foreach (var id in generatorCases.Where(id => !listed.Contains(id)).Order(StringComparer.Ordinal))
                problems.Add($"{prefix}source.json: generatorOracle does not list {id}");
            foreach (var id in listed.Where(id => !generatorCases.Contains(id)).Order(StringComparer.Ordinal))
                problems.Add($"{prefix}source.json: generatorOracle lists {id}, which is no generator-oracle case");

            foreach (var sub in generated ? [] : new[] { "cases", "references" })
            {
                string subdirectory = Path.Combine(directory, sub);
                if (!Directory.Exists(subdirectory))
                    continue;
                foreach (var file in Directory.EnumerateFiles(subdirectory, "*", SearchOption.AllDirectories))
                {
                    string relative = Path.GetRelativePath(directory, file).Replace('\\', '/');
                    if (!named.Contains(relative))
                        problems.Add($"{prefix}manifest.json: unnamed file {prefix}{relative}");
                }
            }

            if (!HasDepth16Row(tolerances, manifest.ToleranceId))
                problems.Add($"{prefix}manifest.json: no depth-16 tolerance row {manifest.ToleranceId}");
            if (asset is null)
                problems.Add($"{prefix}manifest.json: no register asset conformance.{format}");
        }
        return problems;
    }

    // The ids of source.json's generatorOracle entries; none when the file or the array is absent.
    private static HashSet<string> GeneratorOracleIds(string sourcePath)
    {
        var ids = new HashSet<string>(StringComparer.Ordinal);
        if (!File.Exists(sourcePath))
            return ids;
        using var source = JsonDocument.Parse(File.ReadAllBytes(sourcePath));
        if (
            source.RootElement.ValueKind == JsonValueKind.Object
            && source.RootElement.TryGetProperty("generatorOracle", out var entries)
            && entries.ValueKind == JsonValueKind.Array
        )
            foreach (var entry in entries.EnumerateArray())
                if (entry.TryGetProperty("id", out var id) && id.GetString() is { } value)
                    ids.Add(value);
        return ids;
    }

    private static bool HasDepth16Row(ToleranceTable tolerances, string toleranceId)
    {
        int slash = toleranceId.IndexOf('/', StringComparison.Ordinal);
        return slash >= 0 && tolerances.Keys.Contains((toleranceId[..slash], toleranceId[(slash + 1)..], BitDepth.Sixteen));
    }

    // A pending mark is docs/dforge/registers/<file>.md#<n>, the file holds a table line starting "| <n> |".
    private static bool PendingNamesARow(string pending, string repositoryRoot)
    {
        int hash = pending.LastIndexOf('#');
        if (hash < 0 || !pending.StartsWith(RegisterDirectory, StringComparison.Ordinal))
            return false;
        string file = pending[..hash],
            row = pending[(hash + 1)..];
        string name = file[RegisterDirectory.Length..];
        if (
            name.Length <= ".md".Length
            || name.Contains('/', StringComparison.Ordinal)
            || name.Contains('\\', StringComparison.Ordinal)
            || !name.EndsWith(".md", StringComparison.Ordinal)
            || row.Length == 0
            || !row.All(char.IsAsciiDigit)
        )
            return false;
        string path = Path.Combine(repositoryRoot, file);
        return File.Exists(path) && File.ReadLines(path).Any(line => line.StartsWith($"| {row} |", StringComparison.Ordinal));
    }
}

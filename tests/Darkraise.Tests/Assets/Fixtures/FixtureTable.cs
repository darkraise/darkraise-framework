using System.Text.Json;

namespace Darkraise.Tests.Assets.Fixtures;

/// <summary>
/// The licence table of the committed asset fixtures: <c>fixtures.json</c> in the fixture folder names the source of
/// each file under it, and each source's origin and licence.
/// </summary>
internal static class FixtureTable
{
    public const string FileName = "fixtures.json";

    /// <summary>Every file under <paramref name="root"/> but the table, as its path under the folder with forward
    /// slashes, in ordinal order.</summary>
    public static IReadOnlyList<string> Files(string root) =>
        [
            .. Directory
                .EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Where(path => path != FileName)
                .Order(StringComparer.Ordinal),
        ];

    /// <summary>One line per file without a source that has an origin and a licence, and per entry without a file.</summary>
    public static IReadOnlyList<string> Check(string root)
    {
        using JsonDocument table = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(root, FileName)));
        JsonElement sources = table.RootElement.GetProperty("sources");
        var listed = table.RootElement.GetProperty("files").EnumerateObject().ToDictionary(f => f.Name, f => f.Value.GetString());
        IReadOnlyList<string> files = Files(root);

        List<string> problems = [];
        foreach (string file in files)
        {
            if (!listed.TryGetValue(file, out string? source))
                problems.Add($"{file}: no entry in {FileName}");
            else if (source is null || !sources.TryGetProperty(source, out JsonElement entry))
                problems.Add($"{file}: its source '{source}' is not in {FileName}");
            else
                problems.AddRange(
                    new[] { "origin", "licence" }
                        .Where(field =>
                            !entry.TryGetProperty(field, out JsonElement value) || string.IsNullOrWhiteSpace(value.GetString())
                        )
                        .Select(field => $"{file}: its source '{source}' has no {field}")
                );
        }

        problems.AddRange(listed.Keys.Except(files).Select(gone => $"{gone}: listed in {FileName} but not in the folder"));
        return problems;
    }
}

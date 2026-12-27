using System.IO.Compression;
using System.Text.Json;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Xunit;

namespace Darkraise.Tests.Epub;

/// <summary>
/// The books of epubcheck's tests get the findings epubcheck has for them, or, where <c>cases.json</c> says why, others. A
/// row is one of epubcheck's folders of tests. <c>tools/conformance/epub_generate.py</c> packs the corpus.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class EpubValidatorConformanceTests
{
    private const string Asset = "conformance.epub";
    private const string Archive = "cases/epubcheck.zip";

    private static readonly JsonElement s_cases = JsonDocument.Parse(File.ReadAllText(PathOf("cases.json"))).RootElement;
    private static readonly Dictionary<string, string> s_differences = s_cases
        .GetProperty("differences")
        .Deserialize<Dictionary<string, string>>()!;

    public static IEnumerable<TheoryDataRow<string>> Folders() =>
        s_cases
            .GetProperty("scenarios")
            .EnumerateObject()
            .Select(one => FolderOf(one.Name))
            .Distinct()
            .Select(one => new TheoryDataRow<string>(one));

    [Theory]
    [MemberData(nameof(Folders))]
    public void Books_get_the_findings_of_epubcheck(string folder)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        using JsonDocument index = JsonDocument.Parse(Read(archive, "files.json"));
        var failures = new List<string>();
        foreach (JsonProperty scenario in s_cases.GetProperty("scenarios").EnumerateObject())
        {
            if (FolderOf(scenario.Name) != folder)
                continue;
            Dictionary<string, byte[]> files = index
                .RootElement.GetProperty(scenario.Name)
                .EnumerateObject()
                .ToDictionary(one => one.Name, one => Read(archive, one.Value.GetString()!));
            string? difference = Compare(scenario.Value, Validate(scenario.Name, scenario.Value, files));
            if (difference is null == s_differences.ContainsKey(scenario.Name))
                failures.Add($"{scenario.Name}: {difference ?? "agrees now; take it out of the differences"}");
        }

        Assert.True(failures.Count == 0, string.Join("\n", failures));
    }

    [Fact]
    public void Every_difference_has_a_reason() =>
        Assert.All(
            s_differences,
            one =>
            {
                Assert.True(s_cases.GetProperty("scenarios").TryGetProperty(one.Key, out _), one.Key);
                Assert.NotEmpty(one.Value);
            }
        );

    private static EpubValidationReport Validate(string name, JsonElement scenario, Dictionary<string, byte[]> files)
    {
        if (!files.TryGetValue("", out byte[]? alone))
            return EpubValidator.ValidateFiles(files);
        if (name.EndsWith(".epub", StringComparison.OrdinalIgnoreCase))
        {
            string folder = Directory.CreateTempSubdirectory("epub-").FullName;
            try
            {
                string path = Path.Combine(folder, Path.GetFileName(name));
                File.WriteAllBytes(path, alone);
                return EpubValidator.Validate(path);
            }
            finally
            {
                Directory.Delete(folder, recursive: true);
            }
        }
        return EpubValidator.ValidateFile(
            Path.GetFileName(name),
            alone,
            scenario.TryGetProperty("isEpub2", out _),
            scenario.TryGetProperty("isNavigation", out _)
        );
    }

    private static string? Compare(JsonElement scenario, EpubValidationReport report)
    {
        Dictionary<string, int> expected = scenario.GetProperty("expected").Deserialize<Dictionary<string, int>>()!;
        Dictionary<string, int> found = report
            .Findings.GroupBy(one => $"{one.Severity.ToString().ToLowerInvariant()} {one.Id}")
            .ToDictionary(one => one.Key, one => one.Count());
        bool isOpen = scenario.TryGetProperty("isOpen", out _);
        // epubcheck's scenarios do not name every usage there is, and its counts of usages are of another granularity.
        IEnumerable<string> wrong = expected
            .Where(one =>
                !found.TryGetValue(one.Key, out int count)
                || (count != one.Value && !one.Key.StartsWith("usage", StringComparison.Ordinal))
            )
            .Select(one => $"{one.Key} {found.GetValueOrDefault(one.Key)} times and not {one.Value}")
            .Concat(
                found
                    .Where(one =>
                        !isOpen && !one.Key.StartsWith("usage", StringComparison.Ordinal) && !expected.ContainsKey(one.Key)
                    )
                    .Select(one => $"{one.Key} is too much")
            );
        string text = string.Join(", ", wrong);
        return text.Length == 0 ? null : text;
    }

    private static string FolderOf(string name) =>
        name[..name.IndexOf("/files/", StringComparison.Ordinal)]
        + (name.Contains("/files/epub/", StringComparison.Ordinal) ? "/epub" : "");

    private static string PathOf(string name) => VerificationAssets.Path("conformance/epub/" + name);

    private static byte[] Read(ZipArchive archive, string name)
    {
        ZipArchiveEntry entry = archive.GetEntry(name)!;
        byte[] bytes = new byte[entry.Length];
        using Stream stream = entry.Open();
        stream.ReadExactly(bytes);
        return bytes;
    }
}

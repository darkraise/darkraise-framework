using System.Text.Json;
using Darkraise.Imaging.Tests.Architecture;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// D13: a file is committed only under a licence that allows redistribution and commercial use, named in source.json's
// allowlist and in THIRD-PARTY-NOTICES.md's "AVIF conformance corpus" section; anything else is left out with its
// reason. File names are read from the directory, so LFS pointers serve as well as fetched files.
public sealed class AvifCorpusLicenceTests
{
    public static TheoryData<string> CommitCorpora => [.. AvifCorpus.CommitCorpora];

    [Theory]
    [MemberData(nameof(CommitCorpora))]
    public void Every_committed_file_has_a_row_and_every_row_a_file(string name)
    {
        using var corpus = AvifCorpus.Load(name);
        var rows = corpus.Cases.Select(c => c.GetProperty("file").GetString()!).ToHashSet(StringComparer.Ordinal);
        var files = Directory
            .EnumerateFiles(Path.Combine(corpus.Directory, "cases"), "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(corpus.Directory, f).Replace('\\', '/'))
            .ToHashSet(StringComparer.Ordinal);
        string[] unlisted = files.Except(rows).Order(StringComparer.Ordinal).ToArray();
        string[] absent = rows.Except(files).Order(StringComparer.Ordinal).ToArray();
        Assert.True(unlisted.Length == 0, $"{name}: committed without a licence row: {string.Join(", ", unlisted)}");
        Assert.True(absent.Length == 0, $"{name}: rows without a committed file: {string.Join(", ", absent)}");
    }

    [Theory]
    [MemberData(nameof(CommitCorpora))]
    public void Every_licence_is_allowed_and_in_the_notices(string name)
    {
        using var corpus = AvifCorpus.Load(name);
        var allowed = corpus
            .Source.GetProperty("licences")
            .EnumerateObject()
            .Select(p => p.Name)
            .ToHashSet(StringComparer.Ordinal);
        string section = NoticesSection();
        foreach (JsonElement row in corpus.Cases)
        {
            string id = row.GetProperty("id").GetString()!;
            string licence = row.GetProperty("licence").GetString() ?? "";
            Assert.True(allowed.Contains(licence), $"{name}/{id}: licence '{licence}' is not in source.json's allowlist");
        }
        foreach (string licence in allowed)
            Assert.True(
                section.Contains($"`{licence}`", StringComparison.Ordinal),
                $"THIRD-PARTY-NOTICES.md's AVIF conformance corpus section does not name `{licence}`"
            );
    }

    [Fact]
    public void Files_left_out_have_a_licence_and_a_reason()
    {
        using var corpus = AvifCorpus.Load("avif-decode");
        foreach (string list in (string[])["placedElsewhere", "excluded"])
        {
            foreach (JsonElement entry in corpus.Source.GetProperty(list).EnumerateArray())
            {
                string id = entry.GetProperty("id").GetString()!;
                Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("licence").GetString()), $"{list} {id}: no licence");
                Assert.False(string.IsNullOrWhiteSpace(entry.GetProperty("reason").GetString()), $"{list} {id}: no reason");
            }
        }
        var placed = corpus
            .Source.GetProperty("placedElsewhere")
            .EnumerateArray()
            .Select(e => e.GetProperty("id").GetString()!)
            .ToHashSet(StringComparer.Ordinal);
        using var full = AvifCorpus.Load("avif-decode-full");
        foreach (JsonElement row in full.Cases)
        {
            string id = row.GetProperty("id").GetString()!;
            Assert.True(row.TryGetProperty("fetch", out _), $"avif-decode-full/{id} has no fetch pin");
            Assert.True(placed.Contains(id), $"avif-decode-full/{id} is not in avif-decode's placedElsewhere");
        }
    }

    private static string NoticesSection()
    {
        string notices = File.ReadAllText(
                Path.Combine(ResamplingColourDocumentationTests.RepositoryRoot(), "THIRD-PARTY-NOTICES.md")
            )
            .ReplaceLineEndings("\n");
        const string heading = "\n## AVIF conformance corpus\n";
        int start = notices.IndexOf(heading, StringComparison.Ordinal);
        Assert.True(start >= 0, "THIRD-PARTY-NOTICES.md has no \"AVIF conformance corpus\" section");
        int end = notices.IndexOf("\n## ", start + heading.Length, StringComparison.Ordinal);
        return end < 0 ? notices[start..] : notices[start..end];
    }
}

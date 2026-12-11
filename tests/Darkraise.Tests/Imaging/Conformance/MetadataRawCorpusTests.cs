using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

// The nightly metadata corpus of whole camera files (conformance/metadata-raw): every raw format and the two camera
// JPEGs read as ExifTool does (A1), and the camera JPEGs' grow rewrites keep their judged bytes and maker notes (A5).
// Its cases/ are fetched by generate.py metadata-raw --materialize; until then every row skips.
[Trait("Category", "Corpus")]
public sealed class MetadataRawCorpusTests
{
    private const string Name = "metadata-raw";

    private static readonly string CasesPath = MetadataCorpus.ConformancePath($"{Name}/cases.json");

    // Loaded only once a row's files are there: the references are LFS objects, so they are read after the check.
    private static readonly Lazy<MetadataCorpus> Reads = new(() => MetadataCorpus.Load(Name));

    private static readonly Lazy<IReadOnlyList<MetadataRewriteCase>> Rewrites = new(() => MetadataRewriteCorpus.Load(CasesPath));

    // Each case's id and the files it needs, named from the conformance root.
    private static readonly Lazy<Dictionary<string, string[]>> Listed = new(() =>
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(CasesPath));
        var listed = new Dictionary<string, string[]>(StringComparer.Ordinal);
        foreach (JsonElement row in document.RootElement.GetProperty("cases").EnumerateArray())
        {
            listed[row.GetProperty("id").GetString()!] = row.TryGetProperty("source", out JsonElement source)
                ? [source.GetString()!]
                : [$"{Name}/{row.GetProperty("file").GetString()}", $"{Name}/{row.GetProperty("reference").GetString()}"];
        }

        return listed;
    });

    public static IEnumerable<TheoryDataRow<string>> Ids() =>
        Listed.Value.Keys.Order(StringComparer.Ordinal).Select(id => new TheoryDataRow<string>(id));

    [Theory]
    [MemberData(nameof(Ids))]
    public void Raw_reads_and_rewrites(string id)
    {
        switch (MetadataCorpus.SourceAvailability(Listed.Value[id]))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }

        if (Rewrites.Value.SingleOrDefault(c => c.Id == id) is { } rewrite)
        {
            MetadataRewriteConformanceTests.Check(rewrite);
            return;
        }

        MetadataReadCase row = Reads.Value.Case(id);
        using IByteSource source = ByteSource.FromFile(Reads.Value.FilePath(row.File));
        MetadataReadConformanceTests.CheckRead(row, source);
    }
}

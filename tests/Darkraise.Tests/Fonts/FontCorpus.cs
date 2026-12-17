using System.IO.Compression;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

// One face of a case: the reading it must give and where its tables differ from that reading's.
internal sealed record FontCorpusFace(
    string Reference,
    IReadOnlyDictionary<string, string> TableHashes,
    IReadOnlySet<string> AbsentTables
);

internal sealed record FontCorpusCase(
    string Id,
    string File,
    string Class,
    IReadOnlyList<FontCorpusFace> Faces,
    IReadOnlyList<string> Warnings,
    JsonElement? Expect,
    bool IsBareCff
);

// conformance/fonts as its theories read it (tests/assets/verification/conformance/README.md, Fonts corpus).
internal static class FontCorpus
{
    private static readonly Lazy<IReadOnlyList<FontCorpusCase>> Loaded = new(Load);

    public static IReadOnlyList<FontCorpusCase> Cases => Loaded.Value;

    // How far a value may be from its reading, in font units.
    public static float Tolerance(string kind)
    {
        using JsonDocument document = JsonDocument.Parse(Read("cases.json"));
        return document.RootElement.GetProperty("tolerances").GetProperty(kind).GetSingle();
    }

    public static FontCorpusCase Case(string id) => Cases.Single(c => c.Id == id);

    // Skips the test, or fails it when the selected gate promises the files, unless every file of the case is here.
    public static void Require(FontCorpusCase row)
    {
        string[] files = [row.File, .. row.Faces.Select(face => face.Reference)];
        switch (MetadataCorpus.SourceAvailability([.. files.Select(file => "fonts/" + file)]))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }

    public static FontFile LoadFont(FontCorpusCase row, CancellationToken cancellationToken) =>
        FontFile.Load(Read(row.File), new FontLoadOptions { Format = row.IsBareCff ? FontFormat.Cff : null }, cancellationToken);

    public static byte[] Read(string file) => File.ReadAllBytes(MetadataCorpus.ConformancePath("fonts/" + file));

    public static JsonDocument ReadReference(string file)
    {
        using var stream = new GZipStream(new MemoryStream(Read(file)), CompressionMode.Decompress);
        return JsonDocument.Parse(stream);
    }

    private static IReadOnlyList<FontCorpusCase> Load()
    {
        using JsonDocument document = JsonDocument.Parse(Read("cases.json"));
        return
        [
            .. document
                .RootElement.GetProperty("cases")
                .EnumerateArray()
                .Select(row => new FontCorpusCase(
                    row.GetProperty("id").GetString()!,
                    row.GetProperty("file").GetString()!,
                    row.GetProperty("class").GetString()!,
                    row.TryGetProperty("faces", out JsonElement faces) ? [.. faces.EnumerateArray().Select(Face)] : [],
                    Strings(row, "warnings"),
                    row.TryGetProperty("expect", out JsonElement expect) ? expect.Clone() : null,
                    row.TryGetProperty("format", out JsonElement format) && format.GetString() == "Cff"
                )),
        ];
    }

    private static FontCorpusFace Face(JsonElement face) =>
        new(
            face.GetProperty("reference").GetString()!,
            face.TryGetProperty("tableHashes", out JsonElement hashes)
                ? hashes.EnumerateObject().ToDictionary(hash => hash.Name, hash => hash.Value.GetString()!)
                : [],
            Strings(face, "absentTables").ToHashSet(StringComparer.Ordinal)
        );

    private static string[] Strings(JsonElement element, string name) =>
        element.TryGetProperty(name, out JsonElement values)
            ? [.. values.EnumerateArray().Select(value => value.GetString()!)]
            : [];
}

using System.IO.Compression;
using System.Text.Json;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;
using Darkraise.Imaging.Tests.Conformance;
using Xunit;
using static Darkraise.Tests.Epub.EpubValidatorConformanceTests;

namespace Darkraise.Tests.Epub;

/// <summary>The documents of epubcheck's tests, damaged ones included, as passages of text and back.</summary>
[Trait("Category", "Conformance")]
public sealed class EpubTextMapConformanceTests
{
    [Fact]
    public void Untouched_documents_keep_their_bytes()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        int count = 0;
        CheckAll(archive);
        Assert.True(count > 400, $"only {count} documents");

        void CheckAll(ZipArchive files)
        {
            foreach (ZipArchiveEntry entry in files.Entries.Where(entry => IsDocument(entry.FullName)))
            {
                byte[] document = Read(files, entry.FullName);
                Assert.True(document.AsSpan().SequenceEqual(EpubTextMap.Read(document).Apply([])), entry.FullName);
                count++;
            }

            foreach (
                ZipArchiveEntry entry in files.Entries.Where(entry => entry.FullName.EndsWith(".epub", StringComparison.Ordinal))
            )
            {
                try
                {
                    using var book = new ZipArchive(new MemoryStream(Read(files, entry.FullName)));
                    CheckAll(book);
                }
                catch (InvalidDataException) { }
            }
        }
    }

    [Fact]
    public void Changed_text_breaks_no_other_rule()
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        using ZipArchive archive = ZipFile.OpenRead(PathOf(Archive));
        using JsonDocument index = JsonDocument.Parse(Read(archive, "files.json"));
        using JsonDocument cases = JsonDocument.Parse(File.ReadAllText(PathOf("cases.json")));
        var failures = new List<string>();
        int changes = 0;
        foreach (JsonProperty scenario in cases.RootElement.GetProperty("scenarios").EnumerateObject())
        {
            Dictionary<string, byte[]> files = index
                .RootElement.GetProperty(scenario.Name)
                .EnumerateObject()
                .ToDictionary(one => one.Name, one => Read(archive, one.Value.GetString()!));
            Dictionary<string, byte[]> changed = files.ToDictionary(
                one => one.Key,
                one => IsDocument(one.Key.Length == 0 ? scenario.Name : one.Key) ? Change(one.Value) : one.Value
            );
            // An edit escapes the bare signs around it, so a finding can go away.
            List<string> added = Describe(Validate(scenario.Name, scenario.Value, changed));
            foreach (string finding in Describe(Validate(scenario.Name, scenario.Value, files)))
                added.Remove(finding);
            failures.AddRange(added.Select(finding => $"{scenario.Name}: {finding}"));
        }

        Assert.True(changes > 1000, $"only {changes} changes");
        Assert.True(failures.Count == 0, string.Join("\n", failures));

        // The second and the third character of each passage, over the tags between them.
        byte[] Change(byte[] document)
        {
            EpubTextMap map = EpubTextMap.Read(document);
            EpubTextEdit[] edits =
            [
                .. map
                    .Passages.Index()
                    .Where(one => one.Item.Text.Length > 3)
                    .Select(one => new EpubTextEdit(one.Index, 1, 2, "<&]]>")),
            ];
            changes += edits.Length;
            return map.Apply(edits);
        }

        static List<string> Describe(EpubValidationReport report) =>
            [.. report.Findings.Select(one => $"{one.Severity} {one.Id} {one.Path}")];
    }

    private static bool IsDocument(string name) => name.EndsWith(".xhtml", StringComparison.OrdinalIgnoreCase);
}

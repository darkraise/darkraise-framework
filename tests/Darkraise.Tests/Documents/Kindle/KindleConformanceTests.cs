using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Darkraise.Documents;
using Darkraise.Documents.Kindle;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Documents.Kindle;

/// <summary>
/// Two books of Project Gutenberg have the text of the EPUB files beside them in both formats, and the small books of
/// <c>tools/conformance/kindle_generate.py</c> the text and the contents it wrote into them.
/// </summary>
[Trait("Category", "Conformance")]
public sealed class KindleConformanceTests
{
    private const string Asset = "conformance.kindle";
    private const string Archive = "cases/kindle.zip";

    private static readonly JsonElement s_samples = JsonDocument
        .Parse(File.ReadAllText(PathOf("cases.json")))
        .RootElement.GetProperty("samples");

    public static IEnumerable<TheoryDataRow<string>> Samples() =>
        s_samples.EnumerateObject().Select(one => new TheoryDataRow<string>(one.Name));

    [Theory]
    [MemberData(nameof(Samples))]
    public void Books_have_the_text_they_were_made_of(string name)
    {
        CorpusGate.SkipOrFail(Asset, PathOf, Archive);
        JsonElement sample = s_samples.GetProperty(name);
        IByteSource source = ByteSource.FromMemory(Unpack(name));
        if (sample.TryGetProperty("isRefused", out _))
        {
            Assert.Throws<UnsupportedFormatException>(() => KindleBook.Open(source));
            return;
        }

        using KindleBook book = KindleBook.Open(source);

        Assert.Equal(sample.GetProperty("format").GetString(), book.Format.ToString());
        Dictionary<string, XElement> pages = book.Sections.ToDictionary(
            section => section.Path,
            section => BodyOf(book, section)
        );
        string[] texts = [.. book.Sections.Select(section => TextOf(pages[section.Path]))];
        if (sample.TryGetProperty("pages", out JsonElement expected))
        {
            Assert.Equal(expected.Deserialize<string[]>(), texts);
            Assert.Equal(sample.GetProperty("titles").Deserialize<string[]>(), TitlesOf(book.Navigation, ""));
        }
        else
        {
            // Behind the text of the EPUB they have a page with the contents.
            string text = string.Concat(texts);
            int length = sample.GetProperty("length").GetInt32();
            Assert.StartsWith("TableofContents", text[length..], StringComparison.Ordinal);
            Assert.Equal(
                sample.GetProperty("sha256").GetString(),
                Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text[..length])))
            );
            Assert.NotEmpty(book.Navigation);
        }

        AssertLinksLeadSomewhere(book, pages);
    }

    private static void AssertLinksLeadSomewhere(KindleBook book, Dictionary<string, XElement> pages)
    {
        HashSet<string> files = [.. book.Resources.Select(resource => resource.Path)];
        var links = new List<string>(PathsOf(book.Navigation));
        foreach ((string path, XElement body) in pages)
        {
            foreach (XAttribute link in body.Descendants().Attributes().Where(one => one.Name.LocalName is "href" or "src"))
            {
                if (
                    link.Value.Contains("://", StringComparison.Ordinal)
                    || link.Value.StartsWith("mailto:", StringComparison.Ordinal)
                )
                    continue;
                links.Add(new Uri(new Uri($"file:///{path}"), link.Value).ToString()["file:///".Length..]);
            }
        }

        foreach (string link in links)
        {
            string[] parts = link.Split('#');
            Assert.Contains(parts[0], files);
            if (parts.Length > 1)
                Assert.Single(pages[parts[0]].DescendantsAndSelf().Attributes("id"), id => id.Value == parts[1]);
        }
    }

    private static IEnumerable<string> PathsOf(IReadOnlyList<BookNavigationItem> items) =>
        items.SelectMany(item =>
            PathsOf(item.Children).Prepend(item.Fragment is null ? item.Path! : $"{item.Path}#{item.Fragment}")
        );

    private static IEnumerable<string> TitlesOf(IReadOnlyList<BookNavigationItem> items, string indent) =>
        items.SelectMany(item => TitlesOf(item.Children, indent + " ").Prepend(indent + item.Title));

    private static XElement BodyOf(KindleBook book, BookSection section)
    {
        using var reader = XmlReader.Create(
            new MemoryStream(book.ReadResource(section.Path)),
            new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore }
        );
        XElement root = XDocument.Load(reader, LoadOptions.PreserveWhitespace).Root!;
        return root.Element(root.Name.Namespace + "body")!;
    }

    private static string TextOf(XElement body) => string.Concat(body.Value.Where(letter => !char.IsWhiteSpace(letter)));

    private static byte[] Unpack(string name)
    {
        using ZipArchive corpus = ZipFile.OpenRead(PathOf(Archive));
        using Stream stream = corpus.GetEntry(name)!.Open();
        using var bytes = new MemoryStream();
        stream.CopyTo(bytes);
        return bytes.ToArray();
    }

    private static string PathOf(string file) => VerificationAssets.Path($"conformance/kindle/{file}");
}

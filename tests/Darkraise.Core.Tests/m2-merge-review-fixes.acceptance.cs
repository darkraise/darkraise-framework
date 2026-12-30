using System.Globalization;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Serialization;
using Darkraise.DependencyInjection;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Format;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;
using Darkraise.Net;
using Darkraise.Net.Models;
using Darkraise.Net.ProxyProviders;
using Darkraise.Settings;
using Darkraise.Tests.Documents.Epub;
using Darkraise.Tests.Jobs;
using Darkraise.Tests.Jobs.Server;
using Darkraise.Tests.Text.Html;
using Darkraise.Text.Html;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;
using Darkraise.Text.Html.Serialization;
using Darkraise.Text.Html.XPath;
using Darkraise.Text.Html.XPath.Expressions;

namespace Darkraise.Tests;

// Acceptance tests of the M2 merge-review fixes design (A1 to A26 and A30 to A36), written from the spec's Acceptance
// section. The statements A27 to A29 and A37 are read at the final review and have no test.

internal static class M2MergeReviewSupport
{
    public static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    // Every node of the tree under root, root first, in document order; an element's attributes follow it.
    public static List<HtmlNode> Walk(HtmlNode root)
    {
        var all = new List<HtmlNode>();
        var stack = new Stack<HtmlNode>();
        stack.Push(root);
        while (stack.Count > 0)
        {
            var node = stack.Pop();
            all.Add(node);
            if (node is HtmlElement element)
            {
                all.AddRange(element.Attributes);
            }

            for (var child = node.LastChild; child is not null; child = child.PreviousSibling)
            {
                stack.Push(child);
            }
        }

        return all;
    }

    public static List<HtmlElement> ElementsNamed(HtmlNode root, string name) =>
        [.. Walk(root).OfType<HtmlElement>().Where(e => e.LocalName == name)];

    public static void AssertSameNodes(IReadOnlyList<HtmlNode> actual, IReadOnlyList<HtmlNode> expected)
    {
        Assert.Equal(expected.Count, actual.Count);
        for (var i = 0; i < expected.Count; i++)
        {
            Assert.Same(expected[i], actual[i]);
        }
    }

    public static IReadOnlyList<HtmlNode> Evaluate(string xpath, HtmlNode context, XPathDocumentOrder order) =>
        (IReadOnlyList<HtmlNode>)XPathParser.Parse(xpath).Evaluate(new XPathEvaluationContext(context, 1, 1, null, order));

    // A table of 1,000 rows, each with two cells holding one link each.
    public static HtmlDocument LinkTable() =>
        HtmlParser.Parse(
            "<table>"
                + string.Concat(
                    Enumerable
                        .Range(0, 1000)
                        .Select(i => $"<tr><td><a href=\"#{i}a\"></a></td><td><a href=\"#{i}b\"></a></td></tr>")
                )
                + "</table>"
        );
}

public sealed class M2MergeReviewAcceptanceXPathTests
{
    [Fact]
    public void a1_a_relative_query_from_one_row_numbers_only_that_row()
    {
        var doc = M2MergeReviewSupport.LinkTable();
        var rows = M2MergeReviewSupport.ElementsNamed(doc, "tr");
        Assert.Equal(1000, rows.Count);
        var row = rows[499];
        var order = new XPathDocumentOrder();

        var result = M2MergeReviewSupport.Evaluate("td/a", row, order);

        var links = M2MergeReviewSupport.ElementsNamed(row, "a");
        Assert.Equal(2, links.Count);
        M2MergeReviewSupport.AssertSameNodes(result, links);
        Assert.InRange(order.NumberedNodes, 0, M2MergeReviewSupport.Walk(row).Count);
    }

    [Fact]
    public void a2_document_order_of_unions_reverse_axes_and_two_trees_is_unchanged()
    {
        var doc = HtmlParser.Parse("<div><a href='1'><b></b></a><c></c><a href='2'></a></div>");
        string Describe(HtmlNode node) =>
            node switch
            {
                HtmlAttribute attribute => "@" + attribute.Name + "=" + attribute.Value,
                HtmlElement element when element.GetAttribute("href") is { Length: > 0 } href => element.LocalName + "#" + href,
                HtmlElement element => element.LocalName,
                _ => node.GetType().Name,
            };

        Assert.Equal(["html", "body", "div", "c"], doc.SelectNodes("//c/ancestor-or-self::*").Select(Describe));
        Assert.Equal(["a#1", "c", "a#2"], doc.SelectNodes("//c | //a").Select(Describe));
        Assert.Equal(["a#1", "@href=1", "b", "a#2", "@href=2"], doc.SelectNodes("//a | //a/@href | //b").Select(Describe));
        Assert.Equal(["html", "body", "div", "a#1"], doc.SelectNodes("//b/ancestor::* | //c/ancestor::*").Select(Describe));
        Assert.Equal(["head", "a#1", "b"], doc.SelectNodes("//c/preceding::*").Select(Describe));
        Assert.Equal(["b"], doc.SelectNodes("//c/preceding::*[1]").Select(Describe));

        var a1 = M2MergeReviewSupport.ElementsNamed(doc, "a")[0];
        var a2 = M2MergeReviewSupport.ElementsNamed(doc, "a")[1];
        var b = M2MergeReviewSupport.ElementsNamed(doc, "b")[0];
        var href = a1.GetAttributeNode("href")!;
        var x = new HtmlElement("x");
        var y = (HtmlElement)x.AppendChild(new HtmlElement("y"));

        var sorted = new XPathDocumentOrder().Sort([a2, href, y, x, b, a1, a1]);

        M2MergeReviewSupport.AssertSameNodes(sorted, [a1, href, b, a2, x, y]);
    }

    [Fact]
    public void a30_a_document_query_numbers_each_node_at_most_once()
    {
        var doc = M2MergeReviewSupport.LinkTable();
        var order = new XPathDocumentOrder();

        var result = M2MergeReviewSupport.Evaluate("//tr/td/a", doc, order);

        Assert.Equal(2000, result.Count);
        M2MergeReviewSupport.AssertSameNodes(result, M2MergeReviewSupport.ElementsNamed(doc, "a"));
        Assert.InRange(order.NumberedNodes, 0, M2MergeReviewSupport.Walk(doc).Count);
    }

    [Fact]
    public void a35_a_chain_of_20000_nested_elements_costs_linear_work()
    {
        const int depth = 20_000;
        var doc = new HtmlDocument();
        var divs = new HtmlElement[depth];
        divs[depth - 1] = doc.CreateElement("div");
        for (var i = depth - 2; i >= 0; i--)
        {
            divs[i] = doc.CreateElement("div");
            divs[i].AppendChild(divs[i + 1]);
        }

        doc.AppendChild(divs[0]);
        var order = new XPathDocumentOrder();

        var result = M2MergeReviewSupport.Evaluate("//div/div", doc, order);

        M2MergeReviewSupport.AssertSameNodes(result, divs[1..]);
        Assert.InRange(order.NumberedNodes + order.AncestorSteps, 0, 4 * M2MergeReviewSupport.Walk(doc).Count);
    }

    [Fact]
    public void a36_a_predicate_query_numbers_each_node_at_most_twice()
    {
        var doc = M2MergeReviewSupport.LinkTable();
        var order = new XPathDocumentOrder();

        var result = M2MergeReviewSupport.Evaluate("//tr[td/a]/td", doc, order);

        Assert.Equal(2000, result.Count);
        M2MergeReviewSupport.AssertSameNodes(result, M2MergeReviewSupport.ElementsNamed(doc, "td"));
        Assert.InRange(order.NumberedNodes, 0, 2 * M2MergeReviewSupport.Walk(doc).Count);
    }
}

public sealed class M2MergeReviewAcceptanceEpubTests
{
    private const string NcxNamespace = "http://www.daisy.org/z3986/2005/ncx/";

    private static string Nest(int levels) =>
        string.Concat(Enumerable.Repeat("<x>", levels)) + string.Concat(Enumerable.Repeat("</x>", levels));

    private static string NavXml(string toc, string bodyTail = "") =>
        "<html xmlns=\"http://www.w3.org/1999/xhtml\" xmlns:epub=\"http://www.idpf.org/2007/ops\">"
        + "<head><title>Contents</title></head><body><nav epub:type=\"toc\">"
        + toc
        + "</nav>"
        + bodyTail
        + "</body></html>";

    private static string NcxXml(string navPoints, string rootTail = "") =>
        $"<ncx xmlns=\"{NcxNamespace}\" version=\"2005-1\"><head /><docTitle><text>T</text></docTitle><navMap>"
        + navPoints
        + "</navMap>"
        + rootTail
        + "</ncx>";

    // navPoints nested one inside the other; the deepest element, a label's text, sits at level 4 + levels.
    private static string NavPoints(int levels)
    {
        var builder = new StringBuilder();
        for (var i = 0; i < levels; i++)
        {
            builder.Append(
                CultureInfo.InvariantCulture,
                $"<navPoint id=\"n{i}\"><navLabel><text>L{i}</text></navLabel><content src=\"chapter.xhtml\" />"
            );
        }

        for (var i = 0; i < levels; i++)
        {
            builder.Append("</navPoint>");
        }

        return builder.ToString();
    }

    private const string SingleNavPoint =
        "<navPoint id=\"n\"><navLabel><text>L</text></navLabel><content src=\"chapter.xhtml\" /></navPoint>";

    private static byte[] WithNav(string navXml) =>
        EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                "</manifest>",
                "<item id=\"nav\" href=\"nav.xhtml\" media-type=\"application/xhtml+xml\" properties=\"nav\" /></manifest>"
            ),
            addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/nav.xhtml", navXml)
        );

    private static byte[] WithNcx(string ncxXml) =>
        EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                "</manifest>",
                "<item id=\"ncx\" href=\"toc.ncx\" media-type=\"application/x-dtbncx+xml\" /></manifest>"
            ),
            addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/toc.ncx", ncxXml)
        );

    private static byte[] ZerosOf(long length) =>
        EpubPackageFixture.Create(archive =>
        {
            using var stream = archive.CreateEntry("OEBPS/zeros.bin").Open();
            var block = new byte[1024 * 1024];
            for (var written = 0L; written < length; written += block.Length)
            {
                stream.Write(block, 0, (int)Math.Min(block.Length, length - written));
            }
        });

    // Flips the first byte of an entry's deflate data so the entry cannot be inflated.
    private static byte[] CorruptEntry(byte[] zip, string entryName)
    {
        var name = Encoding.ASCII.GetBytes(entryName);
        for (var offset = 0; offset + 30 < zip.Length; offset++)
        {
            if (
                zip[offset] == 0x50
                && zip[offset + 1] == 0x4B
                && zip[offset + 2] == 0x03
                && zip[offset + 3] == 0x04
                && zip.AsSpan(offset + 30).StartsWith(name)
            )
            {
                var nameLength = zip[offset + 26] | (zip[offset + 27] << 8);
                var extraLength = zip[offset + 28] | (zip[offset + 29] << 8);
                zip[offset + 30 + nameLength + extraLength] = 0xFF;
                return zip;
            }
        }

        throw new InvalidOperationException($"No local header for {entryName}.");
    }

    [Fact]
    public void a3_make_copy_keeps_a_file_read_with_a_raised_ratio_limit()
    {
        var writer = new EpubWriter();
        writer.SetTitle("T");
        writer.AddChapter("One", "<html><body>text</body></html>");
        writer.AddFile("zeros.bin", new byte[1024 * 1024], EpubContentType.FontTruetype);
        var bytes = writer.Write();
        Assert.Throws<EpubParseException>(() => EpubReader.Read(bytes));
        var book = EpubReader.Read(bytes, options: new EpubPackageOptions(MaxCompressionRatio: 100_000));

        var copy = EpubWriter.MakeCopy(book);

        var zeros = Assert.Single(copy.Resources.All, file => file.Href.EndsWith("zeros.bin", StringComparison.Ordinal));
        Assert.Equal(1_048_576, zeros.Content.Length);
    }

    [Theory]
    [InlineData("container")]
    [InlineData("opf")]
    [InlineData("nav")]
    [InlineData("ncx")]
    public void a4_xml_257_levels_deep_is_refused(string document)
    {
        var bytes = document switch
        {
            "container" => EpubPackageFixture.CreateWithPackageDocuments(
                containerXml: EpubPackageFixture.DefaultContainerXml.Replace("</container>", Nest(256) + "</container>")
            ),
            "opf" => EpubPackageFixture.CreateWithPackageDocuments(
                opfXml: EpubPackageFixture.DefaultOpfXml.Replace("</package>", Nest(256) + "</package>")
            ),
            "nav" => WithNav(NavXml("<ol><li><a href=\"chapter.xhtml\">Start</a></li></ol>", Nest(255))),
            _ => WithNcx(NcxXml(NavPoints(1), Nest(256))),
        };

        Assert.Throws<EpubParseException>(() => EpubReader.Read(bytes));
    }

    [Fact]
    public void a4_an_ncx_whose_deepest_element_is_at_level_256_reads_every_level()
    {
        var book = EpubReader.Read(WithNcx(NcxXml(NavPoints(252))));

        var depth = 0;
        for (var chapters = book.TableOfContents; chapters.Count > 0; chapters = Assert.Single(chapters).SubChapters)
        {
            depth++;
        }

        Assert.Equal(252, depth);
    }

    [Fact]
    public void a4_tables_of_contents_100000_levels_deep_are_refused_and_the_process_survives()
    {
        const int levels = 100_000;
        var nav = new StringBuilder();
        for (var i = 0; i < levels; i++)
        {
            nav.Append("<ol><li><a />");
        }

        for (var i = 0; i < levels; i++)
        {
            nav.Append("</li></ol>");
        }

        Assert.Throws<EpubParseException>(() => EpubReader.Read(WithNav(NavXml(nav.ToString()))));
        Assert.Throws<EpubParseException>(() => EpubReader.Read(WithNcx(NcxXml(NavPoints(levels)))));
    }

    public static TheoryData<string> InvalidBooks =>
        new()
        {
            "not a zip archive",
            "corrupt deflate entry",
            "malformed container",
            "malformed opf",
            "malformed nav",
            "malformed ncx",
            "shared href in the reading order",
            "shared href of the cover image",
            "two toc navs",
            "navPoint without content src",
            "nav anchor with an empty href",
            "opf without a version",
            "non-numeric playOrder",
            "playOrder 99999999999",
            "unknown pageTarget type",
        };

    [Theory]
    [MemberData(nameof(InvalidBooks))]
    public void a5_an_invalid_book_throws_EpubParseException(string book)
    {
        var navPointWith = (string attributes) => SingleNavPoint.Replace("id=\"n\"", "id=\"n\" " + attributes);
        var originalExceptionExpected = true;
        byte[] bytes;
        switch (book)
        {
            case "not a zip archive":
                bytes = Encoding.ASCII.GetBytes("this is not a zip archive");
                break;
            case "corrupt deflate entry":
                bytes = CorruptEntry(EpubPackageFixture.Create(), "OEBPS/content.opf");
                break;
            case "malformed container":
                bytes = EpubPackageFixture.CreateWithPackageDocuments(containerXml: "<container");
                break;
            case "malformed opf":
                bytes = EpubPackageFixture.CreateWithPackageDocuments(opfXml: "<package version=\"3.0\"");
                break;
            case "malformed nav":
                bytes = WithNav("<html><body><nav>");
                break;
            case "malformed ncx":
                bytes = WithNcx("<ncx><navMap>");
                break;
            case "shared href in the reading order":
                originalExceptionExpected = false;
                bytes = EpubPackageFixture.CreateWithPackageDocuments(
                    opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                        "</manifest>",
                        "<item id=\"again\" href=\"chapter.xhtml\" media-type=\"application/xhtml+xml\" /></manifest>"
                    )
                );
                break;
            case "shared href of the cover image":
                originalExceptionExpected = false;
                bytes = EpubPackageFixture.CreateWithPackageDocuments(
                    opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                        "</manifest>",
                        "<item id=\"cover\" href=\"cover.png\" media-type=\"image/png\" properties=\"cover-image\" />"
                            + "<item id=\"again\" href=\"cover.png\" media-type=\"image/png\" /></manifest>"
                    ),
                    addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/cover.png", [1, 2, 3])
                );
                break;
            case "two toc navs":
                originalExceptionExpected = false;
                bytes = WithNav(
                    NavXml("<ol><li><a href=\"chapter.xhtml\">A</a></li></ol>")
                        .Replace(
                            "</body>",
                            "<nav epub:type=\"toc\"><ol><li><a href=\"chapter.xhtml\">B</a></li></ol></nav></body>"
                        )
                );
                break;
            case "navPoint without content src":
                originalExceptionExpected = false;
                bytes = WithNcx(NcxXml("<navPoint id=\"n\"><navLabel><text>L</text></navLabel><content /></navPoint>"));
                break;
            case "nav anchor with an empty href":
                originalExceptionExpected = false;
                bytes = WithNav(NavXml("<ol><li><a href=\"\">A</a></li></ol>"));
                break;
            case "opf without a version":
                originalExceptionExpected = false;
                bytes = EpubPackageFixture.CreateWithPackageDocuments(
                    opfXml: EpubPackageFixture.DefaultOpfXml.Replace("version=\"3.0\" ", "")
                );
                break;
            case "non-numeric playOrder":
                bytes = WithNcx(NcxXml(navPointWith("playOrder=\"x\"")));
                break;
            case "playOrder 99999999999":
                bytes = WithNcx(NcxXml(navPointWith("playOrder=\"99999999999\"")));
                break;
            default:
                originalExceptionExpected = false;
                bytes = WithNcx(
                    NcxXml(
                        SingleNavPoint,
                        "<pageList><pageTarget id=\"p\" type=\"bogus\" value=\"1\"><navLabel><text>1</text></navLabel>"
                            + "<content src=\"chapter.xhtml\" /></pageTarget></pageList>"
                    )
                );
                break;
        }

        var exception = Assert.Throws<EpubParseException>(() => EpubReader.Read(bytes));

        if (originalExceptionExpected)
        {
            Assert.NotNull(exception.InnerException);
        }
    }

    [Fact]
    public void a6_caller_errors_are_not_wrapped()
    {
        var bytes = EpubPackageFixture.Create();
        EpubPackageOptions[] outOfRange =
        [
            new(MaxEntries: 0),
            new(MaxEntries: -1),
            new(MaxEntryBytes: 0),
            new(MaxEntryBytes: -1),
            new(MaxExpandedBytes: 0),
            new(MaxExpandedBytes: -1),
            new(MaxCompressionRatio: 0),
            new(MaxCompressionRatio: -1),
        ];

        foreach (var options in outOfRange)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => EpubReader.Read(bytes, options: options));
            Assert.Throws<ArgumentOutOfRangeException>(() =>
                EpubPackage.Open(new MemoryStream(bytes), leaveOpen: false, options)
            );
        }

        var package = EpubPackage.Open(new MemoryStream(bytes), leaveOpen: false);
        package.Dispose();
        Assert.Throws<ObjectDisposedException>(() => package.ReadItem("OEBPS/chapter.xhtml"));
    }

    [Fact]
    public void a7_the_default_size_limits_are_64_MiB_per_entry_and_512_MiB_in_all()
    {
        Assert.Equal(64L * 1024 * 1024, new EpubPackageOptions().MaxEntryBytes);
        Assert.Equal(512L * 1024 * 1024, new EpubPackageOptions().MaxExpandedBytes);

        var refused = Assert.Throws<EpubParseException>(() => EpubReader.Read(ZerosOf(64L * 1024 * 1024 + 1)));
        Assert.Contains("size limit", refused.Message, StringComparison.OrdinalIgnoreCase);

        var book = EpubReader.Read(
            ZerosOf(64L * 1024 * 1024),
            options: new EpubPackageOptions(MaxCompressionRatio: double.MaxValue)
        );
        Assert.Equal("Lazy Book", book.Title);
    }

    [Fact]
    public void a31_a_style_sheet_declared_under_two_ids_reads_as_before()
    {
        var bytes = EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: EpubPackageFixture.DefaultOpfXml.Replace(
                "</manifest>",
                "<item id=\"s1\" href=\"style.css\" media-type=\"text/css\" />"
                    + "<item id=\"s2\" href=\"style.css\" media-type=\"text/css\" /></manifest>"
            ),
            addEntries: archive => EpubPackageFixture.Write(archive, "OEBPS/style.css", "body { margin: 0; }")
        );

        var book = EpubReader.Read(bytes);

        Assert.Equal("Lazy Book", book.Title);
        Assert.Equal(2, book.Resources.Css.Count);
        Assert.All(book.Resources.Css, css => Assert.Equal("style.css", css.Href));
        Assert.All(book.Resources.Css, css => Assert.Equal(19, css.Content.Length));
        Assert.Single(book.Resources.Html);
    }
}

public sealed class M2MergeReviewAcceptanceJobsOptionsTests
{
    public static TheoryData<long> RefusedTimeouts =>
        new() { 0, -1, TimeSpan.FromMilliseconds(-2).Ticks, TimeSpan.MinValue.Ticks };

    [Theory]
    [MemberData(nameof(RefusedTimeouts))]
    public void a8_a_zero_or_negative_abandoned_job_timeout_is_refused_and_changes_nothing(long refusedTicks)
    {
        var options = new JobsOptions { AbandonedJobTimeout = TimeSpan.FromMinutes(7) };

        Assert.Throws<ArgumentOutOfRangeException>(() => options.AbandonedJobTimeout = TimeSpan.FromTicks(refusedTicks));

        Assert.Equal(TimeSpan.FromMinutes(7), options.AbandonedJobTimeout);
        options.AbandonedJobTimeout = Timeout.InfiniteTimeSpan;
        Assert.Equal(Timeout.InfiniteTimeSpan, options.AbandonedJobTimeout);
    }

    public static TheoryData<string, long> RefusedIntervals
    {
        get
        {
            var data = new TheoryData<string, long>();
            foreach (var property in new[] { "MaintenanceInterval", "AbandonedJobSweepInterval" })
            {
                foreach (
                    var ticks in new[]
                    {
                        0,
                        1,
                        -1,
                        TimeSpan.FromMilliseconds(-2).Ticks,
                        TimeSpan.FromMilliseconds(4_294_967_295).Ticks,
                    }
                )
                {
                    data.Add(property, ticks);
                }
            }

            return data;
        }
    }

    [Theory]
    [MemberData(nameof(RefusedIntervals))]
    public void a11_an_unusable_maintenance_interval_is_refused_and_changes_nothing(string property, long refusedTicks)
    {
        var options = new JobsOptions();
        Action<TimeSpan> set =
            property == "MaintenanceInterval"
                ? value => options.MaintenanceInterval = value
                : value => options.AbandonedJobSweepInterval = value;
        Func<TimeSpan> get =
            property == "MaintenanceInterval" ? () => options.MaintenanceInterval : () => options.AbandonedJobSweepInterval;
        set(TimeSpan.FromMinutes(7));

        Assert.Throws<ArgumentOutOfRangeException>(() => set(TimeSpan.FromTicks(refusedTicks)));

        Assert.Equal(TimeSpan.FromMinutes(7), get());
        foreach (
            var accepted in new[]
            {
                Timeout.InfiniteTimeSpan,
                TimeSpan.FromMilliseconds(1),
                TimeSpan.FromMilliseconds(4_294_967_294),
            }
        )
        {
            set(accepted);
            Assert.Equal(accepted, get());
        }
    }
}

// The executor, the sweep and the client on a manual clock; nothing here waits on the wall clock.
public sealed class M2MergeReviewAcceptanceJobExecutorTests : IDisposable
{
    private static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise_m2mr_executor_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly ManualClock _clock = new();
    private readonly FileJobStorage _storage;
    private readonly RenewalProbeStorage _probe;
    private readonly JobsOptions _options = new()
    {
        MaxRetries = 3,
        JobTimeout = TimeSpan.FromMinutes(5),
        AbandonedJobTimeout = TimeSpan.FromHours(1),
    };
    private readonly JobsRecordingLogger _logger = new();
    private readonly JobCancellationSignal _signal = new();
    private readonly Bodies _bodies = new();
    private readonly JobClient _client;
    private int _renewals;

    public M2MergeReviewAcceptanceJobExecutorTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _directory }, null, _clock);
        _probe = new RenewalProbeStorage(_storage);
        _client = new JobClient(_probe, _options, _signal);
    }

    public void Dispose()
    {
        _storage.Dispose();
        try
        {
            Directory.Delete(_directory, true);
        }
        catch { }
    }

    public sealed class Body(bool observesToken)
    {
        private int _runs;

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken Token { get; private set; }
        public int Runs => Volatile.Read(ref _runs);

        public async Task RunAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _runs);
            Token = cancellationToken;
            Started.TrySetResult();
            if (observesToken)
                await Release.Task.WaitAsync(cancellationToken);
            else
                await Release.Task;
        }
    }

    public sealed class Bodies
    {
        private readonly System.Collections.Concurrent.ConcurrentQueue<Body> _queue = new();

        public Body Add(bool observesToken)
        {
            var body = new Body(observesToken);
            _queue.Enqueue(body);
            return body;
        }

        public Body Next() => _queue.TryDequeue(out var body) ? body : throw new InvalidOperationException("No body queued.");
    }

    public sealed class QueuedJob(Bodies bodies) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default) =>
            bodies.Next().RunAsync(cancellationToken);
    }

    private DateTime Now => _clock.GetUtcNow().UtcDateTime;

    private JobExecutor Executor()
    {
        var container = new ServiceContainer();
        container.AddSingleton(_bodies);
        container.AddJobs().UseStorage(_probe).AddJob<QueuedJob>();
        return new JobExecutor(
            container,
            _probe,
            _options,
            _logger,
            container.GetRequiredService<JobRegistry>(),
            _signal,
            _clock
        );
    }

    private async Task<JobRecord> EnqueueAndFetchAsync()
    {
        var id = await _client.EnqueueAsync<QueuedJob>();
        var fetched = await _probe.FetchNextJobAsync("server");
        Assert.NotNull(fetched);
        Assert.Equal(id, fetched.Id);
        return fetched;
    }

    private async Task<JobRecord> StoredAsync(string id)
    {
        var stored = await _storage.GetJobAsync(id);
        Assert.NotNull(stored);
        return stored;
    }

    [Fact]
    public async Task a9_an_infinite_timeout_sweeps_nothing_and_renews_nothing()
    {
        _options.AbandonedJobTimeout = Timeout.InfiniteTimeSpan;
        var renewals = 0;
        _probe.OnRenew = (job, now, cancellationToken) =>
        {
            Interlocked.Increment(ref renewals);
            return _storage.RenewClaimAsync(job, now, cancellationToken);
        };
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task.WaitAsync(M2MergeReviewSupport.Bound);
        var maintenance = new MaintenanceTask(_probe, _options, _logger, _clock);

        for (var day = 0; day < 30; day++)
        {
            _clock.Advance(TimeSpan.FromDays(1));
            await maintenance.SweepAbandonedJobsAsync(Now, CancellationToken.None);
        }

        Assert.Equal(0, renewals);
        var stored = await StoredAsync(job.Id);
        Assert.Equal(JobState.Processing, stored.State);
        Assert.Equal(job.ClaimId, stored.ClaimId);
        Assert.Null(await _storage.FetchNextJobAsync("server-2"));
        body.Release.SetResult();
        await run.WaitAsync(M2MergeReviewSupport.Bound);
        Assert.Equal(1, body.Runs);
        Assert.Equal(JobState.Succeeded, (await StoredAsync(job.Id)).State);
    }

    [Fact]
    public async Task a10_a_maximal_timeout_sweeps_without_calling_the_store()
    {
        var claimed = await EnqueueAndFetchAsync();
        _clock.Advance(TimeSpan.FromDays(400));
        var probe = new RenewalProbeStorage(_storage);
        _options.AbandonedJobTimeout = TimeSpan.MaxValue;

        await new MaintenanceTask(probe, _options, _logger, _clock).SweepAbandonedJobsAsync(Now, CancellationToken.None);

        Assert.Equal(0, probe.Calls);
        Assert.Equal(JobState.Processing, (await StoredAsync(claimed.Id)).State);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Level is LogLevel.Error or LogLevel.Warning);
    }

    [Fact]
    public async Task a11_maintenance_with_both_intervals_infinite_calls_no_store_method()
    {
        var control = new RenewalProbeStorage(_storage);
        var controlOptions = new JobsOptions
        {
            MaintenanceInterval = TimeSpan.FromMilliseconds(1),
            AbandonedJobSweepInterval = TimeSpan.FromMilliseconds(1),
        };
        var controlTask = new MaintenanceTask(control, controlOptions, _logger, _clock);
        using (var controlCts = new CancellationTokenSource())
        {
            controlTask.Start(controlCts.Token);
            var waited = System.Diagnostics.Stopwatch.StartNew();
            while (control.Calls == 0 && waited.Elapsed < TimeSpan.FromSeconds(30))
                await Task.Delay(1);
            await controlCts.CancelAsync();
            await controlTask.WaitAsync().WaitAsync(M2MergeReviewSupport.Bound);
        }
        Assert.True(control.Calls > 0);

        var probe = new RenewalProbeStorage(_storage);
        var options = new JobsOptions
        {
            MaintenanceInterval = Timeout.InfiniteTimeSpan,
            AbandonedJobSweepInterval = Timeout.InfiniteTimeSpan,
        };
        var task = new MaintenanceTask(probe, options, _logger, _clock);
        using var cts = new CancellationTokenSource();

        task.Start(cts.Token);
        await Task.Delay(200);
        await cts.CancelAsync();
        await task.WaitAsync().WaitAsync(M2MergeReviewSupport.Bound);

        Assert.Equal(0, probe.Calls);
    }

    [Fact]
    public async Task a16_deleting_a_running_job_cancels_its_local_body_at_once()
    {
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task.WaitAsync(M2MergeReviewSupport.Bound);

        Assert.True(await _client.DeleteAsync(job.Id));
        Assert.True(body.Token.IsCancellationRequested);
        await run.WaitAsync(M2MergeReviewSupport.Bound);

        Assert.Equal(JobState.Deleted, (await StoredAsync(job.Id)).State);
        Assert.Contains((LogLevel.Information, $"Job {job.Id} stopped after being deleted"), _logger.Entries);
        Assert.Empty(_logger.Warnings);
        Assert.DoesNotContain(_logger.Entries, entry => entry.Message == $"Job {job.Id} cancelled by request");
    }

    [Fact]
    public async Task a17_a_lost_claim_is_warned_once_when_the_describing_read_throws()
    {
        _probe.OnRenew = (_, _, _) => Task.FromResult(false);
        var body = _bodies.Add(observesToken: true);
        var job = await EnqueueAndFetchAsync();
        var run = Executor().ExecuteAsync(job, CancellationToken.None);
        await body.Started.Task.WaitAsync(M2MergeReviewSupport.Bound);
        _probe.OnGet = _ => throw new IOException("disk");

        await _clock.AdvanceWhenArmedAsync(Interval);
        await _probe.RenewalCompleted(++_renewals).WaitAsync(M2MergeReviewSupport.Bound);
        await run.WaitAsync(M2MergeReviewSupport.Bound);

        Assert.Single(_logger.Warnings, warning => warning.StartsWith($"Job {job.Id} lost its claim", StringComparison.Ordinal));
        Assert.DoesNotContain(
            _logger.Entries,
            entry => entry.Level == LogLevel.Error && entry.Message.StartsWith($"Job {job.Id} failed", StringComparison.Ordinal)
        );
    }
}

public sealed class M2MergeReviewAcceptanceJobStorageTests : IDisposable
{
    private readonly List<string> _directories = [];
    private readonly List<FileJobStorage> _stores = [];

    public void Dispose()
    {
        foreach (var store in _stores)
        {
            store.Dispose();
        }

        foreach (var directory in _directories)
        {
            try
            {
                Directory.Delete(directory, true);
            }
            catch { }
        }
    }

    private string NewDirectory()
    {
        var directory = Path.Combine(Path.GetTempPath(), "darkraise_m2mr_storage_" + Guid.NewGuid().ToString("N")[..8]);
        _directories.Add(directory);
        return directory;
    }

    private FileJobStorage Open(string directory, JobsRecordingLogger? logger = null)
    {
        var store = new FileJobStorage(new FileStorageOptions { Directory = directory }, logger ?? new JobsRecordingLogger());
        _stores.Add(store);
        return store;
    }

    private static JobRecord Job(string id, JobState state = JobState.Enqueued) =>
        new()
        {
            Id = id,
            JobTypeName = "TestJob, TestAssembly",
            State = state,
            CreatedAt = DateTime.UtcNow,
            MaxRetries = 3,
        };

    private static JobHistoryEntry Entry(string reason) =>
        new()
        {
            State = JobState.Processing,
            Timestamp = DateTime.UtcNow,
            Reason = reason,
        };

    private static string[] HistoryFilesOf(string directory, string id) =>
        Directory.GetFiles(Path.Combine(directory, "history"), id + ".json*");

    [Fact]
    public async Task a20_purging_a_job_deletes_its_corrupted_copies_with_its_history_files()
    {
        var directory = NewDirectory();
        var store = Open(directory);
        var old = Job("old", JobState.Succeeded);
        old.CompletedAt = DateTime.UtcNow.AddDays(-1);
        await store.CreateJobAsync(old);
        await store.CreateJobAsync(Job("other"));
        await store.AddHistoryEntryAsync("old", Entry("one"));
        await store.AddHistoryEntryAsync("old", Entry("two"));
        var history = Path.Combine(directory, "history");
        var path = Path.Combine(history, "old.json");
        Assert.True(File.Exists(path));
        Assert.True(File.Exists(path + ".bak"));
        await File.WriteAllTextAsync(path + ".tmp", "leftover");
        await File.WriteAllTextAsync(path + ".corrupted-0123456789abcdef", "junk");
        await File.WriteAllTextAsync(path + ".bak.corrupted-fedcba9876543210", "junk");
        var survivor = Path.Combine(history, "other.json.corrupted-0123456789abcdef");
        await File.WriteAllTextAsync(survivor, "junk");

        Assert.Equal(1, await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow));

        Assert.Empty(HistoryFilesOf(directory, "old"));
        Assert.True(File.Exists(survivor));
        Assert.Null(await store.GetJobAsync("old"));
        Assert.NotNull(await store.GetJobAsync("other"));
    }

    [Fact]
    public async Task a21_a_history_file_that_cannot_be_deleted_keeps_the_record_until_a_later_purge()
    {
        var directory = NewDirectory();
        var logger = new JobsRecordingLogger();
        var store = Open(directory, logger);
        await store.CreateJobAsync(Job("kept", JobState.Deleted));
        await store.AddHistoryEntryAsync("kept", Entry("one"));
        await store.AddHistoryEntryAsync("kept", Entry("two"));
        var path = Path.Combine(directory, "history", "kept.json");
        store.DeleteFileForTest = file =>
        {
            if (file == path + ".bak")
                throw new IOException("locked");
            File.Delete(file);
        };

        Assert.Equal(0, await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow));

        Assert.NotNull(await store.GetJobAsync("kept"));
        Assert.Equal(["one", "two"], (await store.GetJobHistoryAsync("kept")).Select(entry => entry.Reason));
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("kept", warning);
        Assert.Contains("kept.json.bak", warning);

        store.DeleteFileForTest = null;
        Assert.Equal(1, await store.PurgeJobsAsync(DateTime.UtcNow, DateTime.UtcNow));

        Assert.Null(await store.GetJobAsync("kept"));
        Assert.Empty(HistoryFilesOf(directory, "kept"));
    }

    [Fact]
    public async Task a22_the_restore_warning_says_the_last_change_may_be_lost()
    {
        var directory = NewDirectory();
        var logger = new JobsRecordingLogger();
        var store = Open(directory, logger);
        await store.CreateJobAsync(Job("first"));
        await store.CreateJobAsync(Job("second"));
        var path = Path.Combine(directory, "jobs.json");
        File.Delete(path);

        var ids = (await store.GetJobsByStateAsync(JobState.Enqueued)).Select(job => job.Id).Order();

        Assert.Contains("first", ids);
        var warning = Assert.Single(logger.Warnings, text => text.Contains(path, StringComparison.Ordinal));
        Assert.Contains("last change", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("may be lost", warning, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Nothing acknowledged is lost", warning, StringComparison.OrdinalIgnoreCase);
    }
}

public sealed class M2MergeReviewAcceptanceJobServerTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise_m2mr_server_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly ManualClock _clock = new();
    private readonly FileJobStorage _storage;
    private readonly RenewalProbeStorage _probe;
    private readonly JobsRecordingLogger _logger = new();
    private readonly Gates _gates = new();
    private readonly JobsOptions _options = new()
    {
        WorkerCount = 2,
        PollingInterval = TimeSpan.FromMilliseconds(10),
        ShutdownTimeout = TimeSpan.FromSeconds(30),
        AbandonedJobTimeout = TimeSpan.FromHours(1),
        AbandonedJobSweepInterval = TimeSpan.FromDays(1),
        ServerName = "server",
    };
    private readonly ServiceContainer _container = new();
    private readonly JobRegistry _registry;
    private readonly JobClient _client;

    public M2MergeReviewAcceptanceJobServerTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _directory }, null, _clock);
        _probe = new RenewalProbeStorage(_storage);
        _container.AddSingleton(_gates);
        _container.AddJobs().UseStorage(_probe).AddJob<IgnoringJob>().AddJob<QuickJob>();
        _registry = _container.GetRequiredService<JobRegistry>();
        _client = new JobClient(_probe, _options, null, _registry);
    }

    public void Dispose()
    {
        _gates.Release.TrySetResult();
        _storage.Dispose();
        try
        {
            Directory.Delete(_directory, true);
        }
        catch { }
    }

    public sealed class Gates
    {
        private readonly object _lock = new();
        private readonly Dictionary<int, TaskCompletionSource> _started = [];
        private int _count;

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource QuickStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void SignalStarted()
        {
            lock (_lock)
                Signal(++_count).TrySetResult();
        }

        public Task Started(int count)
        {
            lock (_lock)
                return Signal(count).Task;
        }

        private TaskCompletionSource Signal(int count)
        {
            if (!_started.TryGetValue(count, out var signal))
            {
                signal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
                _started[count] = signal;
            }

            return signal;
        }
    }

    public sealed class IgnoringJob(Gates gates) : IJob
    {
        public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            gates.SignalStarted();
            await gates.Release.Task;
        }
    }

    public sealed class QuickJob(Gates gates) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            gates.QuickStarted.TrySetResult();
            return Task.CompletedTask;
        }
    }

    private JobServer Server() => new(_probe, _container, _options, _logger, null, _registry, _clock);

    // The clock carries the running job's renewal timer and the stop's timeout, so wait for the count the test names.
    private async Task WaitForArmedAsync(int count)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        while (_clock.Armed < count)
        {
            if (waited.Elapsed > TimeSpan.FromSeconds(10))
                throw new TimeoutException($"Expected {count} armed timers, found {_clock.Armed}.");
            await Task.Delay(1);
        }
    }

    // Starts the server under a token, runs a job that ignores cancellation, and cancels the token.
    private async Task<(JobServer Server, string JobId)> CancelledStartAsync()
    {
        var server = Server();
        using var start = new CancellationTokenSource();
        await server.StartAsync(start.Token);
        var id = await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(M2MergeReviewSupport.Bound);
        await WaitForArmedAsync(1);
        await start.CancelAsync();
        return (server, id);
    }

    [Fact]
    public async Task a23_stop_after_a_cancelled_start_token_waits_and_a_later_start_runs_new_jobs()
    {
        var (server, id) = await CancelledStartAsync();

        var stop = server.StopAsync();
        await WaitForArmedAsync(2);
        Assert.False(stop.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(29));
        Assert.False(stop.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(1));
        await stop.WaitAsync(M2MergeReviewSupport.Bound);
        Assert.Equal(JobState.Processing, (await _storage.GetJobAsync(id))!.State);

        await server.StartAsync();
        await _client.EnqueueAsync<QuickJob>();
        await _gates.QuickStarted.Task.WaitAsync(M2MergeReviewSupport.Bound);
        Assert.True(server.IsRunning);
        await server.StopAsync().WaitAsync(M2MergeReviewSupport.Bound);
    }

    [Fact]
    public async Task a33_two_concurrent_stops_after_a_cancelled_start_token_both_complete_and_stop_once()
    {
        var (server, _) = await CancelledStartAsync();

        var first = server.StopAsync();
        var second = server.StopAsync();
        await WaitForArmedAsync(2);
        _clock.Advance(TimeSpan.FromSeconds(30));
        await first.WaitAsync(M2MergeReviewSupport.Bound);
        await second.WaitAsync(M2MergeReviewSupport.Bound);

        Assert.True(first.IsCompletedSuccessfully);
        Assert.True(second.IsCompletedSuccessfully);
        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("stopping"));
        Assert.Single(_logger.Entries, entry => entry.Level == LogLevel.Information && entry.Message.Contains("stopped"));
    }

    [Fact]
    public async Task a33_a_start_after_the_start_token_was_cancelled_throws()
    {
        var (server, _) = await CancelledStartAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await server.StartAsync());

        var stop = server.StopAsync();
        await WaitForArmedAsync(2);
        _clock.Advance(TimeSpan.FromSeconds(30));
        await stop.WaitAsync(M2MergeReviewSupport.Bound);
    }

    [Fact]
    public async Task a33_a_start_while_a_stop_waits_on_a_blocked_body_throws()
    {
        var server = Server();
        await server.StartAsync();
        await _client.EnqueueAsync<IgnoringJob>();
        await _gates.Started(1).WaitAsync(M2MergeReviewSupport.Bound);
        await WaitForArmedAsync(1);

        var stop = server.StopAsync();
        await WaitForArmedAsync(2);
        Assert.False(stop.IsCompleted);

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await server.StartAsync());

        _clock.Advance(TimeSpan.FromSeconds(30));
        await stop.WaitAsync(M2MergeReviewSupport.Bound);
    }
}

public sealed class M2MergeReviewAcceptanceHtmlTests
{
    private static readonly string[] RawNames = ["xmp", "script", "style"];
    private static readonly string[] EndTagTerminators = ["\t", "\n", "\f", "\r", " ", "/", ">"];

    private sealed record HtmlPin(
        string Source,
        string Default,
        string Indented,
        string Tabs,
        string BodyOuter,
        string BodyInner,
        string BodyIndented
    );

    private static (HtmlDocument Doc, HtmlElement Element) RawElementInBody(string name)
    {
        var doc = HtmlParser.Parse("<body></body>");
        var element = doc.CreateElement(name);
        doc.Body!.AppendChild(element);
        return (doc, element);
    }

    private static IEnumerable<string> CasesOf(string name) =>
        [name, name.ToUpperInvariant(), string.Concat(name.Select((c, i) => i % 2 == 0 ? char.ToUpperInvariant(c) : c))];

    public static TheoryData<string, string> NamesAndTerminators()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in RawNames)
        {
            foreach (var terminator in EndTagTerminators)
            {
                data.Add(name, terminator);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(NamesAndTerminators))]
    public void a12_one_text_node_holding_the_end_tag_is_refused_by_every_path_but_ToString(string name, string terminator)
    {
        foreach (var spelled in CasesOf(name))
        {
            var (doc, element) = RawElementInBody(name);
            element.AppendChild(doc.CreateTextNode($"x</{spelled}{terminator}<b>y</b>"));

            var paths = HtmlSerialisationPaths.Deferred(doc, element).Where(path => !path.IsToString).ToList();

            Assert.True(paths.Count >= 20);
            foreach (var path in paths)
            {
                Assert.Throws<HtmlDomException>(() => path.Write());
            }
        }
    }

    public static TheoryData<string, string> SplitShapes()
    {
        var data = new TheoryData<string, string>();
        foreach (var name in RawNames)
        {
            data.Add(name, "two adjacent text nodes");
            data.Add(name, "comment child");
            data.Add(name, "nested element of the same name");
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(SplitShapes))]
    public void a12_a_split_end_tag_is_refused_by_the_document_element_and_inner_paths(string name, string shape)
    {
        foreach (var terminator in shape == "nested element of the same name" ? [">"] : EndTagTerminators)
        {
            foreach (var spelled in CasesOf(name))
            {
                var (doc, element) = RawElementInBody(name);
                switch (shape)
                {
                    case "two adjacent text nodes":
                        element.AppendChild(doc.CreateTextNode("a</" + spelled[..2]));
                        element.AppendChild(doc.CreateTextNode(spelled[2..] + terminator + "b"));
                        break;
                    case "comment child":
                        element.AppendChild(doc.CreateComment($"</{spelled}{terminator}"));
                        break;
                    default:
                        element.AppendChild(doc.CreateElement(spelled));
                        break;
                }

                var paths = HtmlSerialisationPaths
                    .Deferred(doc, element)
                    .Where(path => path.IsWholeElement && !path.IsToString)
                    .ToList();

                Assert.True(paths.Count >= 15);
                foreach (var path in paths)
                {
                    Assert.Throws<HtmlDomException>(() => path.Write());
                }
            }
        }
    }

    [Fact]
    public void a13_raw_text_with_another_character_after_the_name_is_written_unchanged()
    {
        foreach (var name in RawNames)
        {
            var source = $"a = \"</{name}x>\"; b = '</{name}'";
            var (doc, element) = RawElementInBody(name);
            element.AppendChild(doc.CreateTextNode(source));

            foreach (var result in HtmlSerialisationPaths.All(element))
            {
                if (result.Kind is MarkupKind.Document or MarkupKind.Element)
                {
                    Assert.Contains($"<{name}>{source}</{name}>", result.Markup);
                }
                else
                {
                    Assert.Equal(source, result.Markup);
                }
            }
        }
    }

    [Fact]
    public void a13_parsed_documents_with_raw_text_serialise_unchanged()
    {
        string[] documents =
        [
            "<html><head><script>if (a < b && c > d) { x = \"</scriptx\"; }</script><style>p > a { color: red }</style></head><body></body></html>",
            "<html><head></head><body><xmp><b>x</b> </xmpx</xmp><script>var s = '</style>';</script></body></html>",
            "<html><head><style>a::before { content: \"</stylex\" }</style></head><body><script></script></body></html>",
        ];

        foreach (var markup in documents)
        {
            var doc = HtmlParser.Parse(markup);

            Assert.Equal(markup, HtmlWriter.Write(doc));
            Assert.Equal(markup, doc.ToHtml());
            Assert.Equal(markup, doc.OuterHtml);
            Assert.Equal(markup, doc.ToString());
        }
    }

    [Fact]
    public void a14_a_document_100000_levels_deep_is_written_by_every_path()
    {
        const int depth = 100_000;
        var doc = HtmlParser.Parse("<body></body>");
        var body = doc.Body!;
        body.AppendChild(DivChainBottomUp(doc, depth));

        using var stream = new MemoryStream();
        doc.Save(stream);
        string[] outputs =
        [
            doc.ToHtml(),
            doc.OuterHtml,
            doc.InnerHtml,
            body.OuterHtml,
            body.InnerHtml,
            Encoding.UTF8.GetString(stream.ToArray()),
        ];

        foreach (var output in outputs)
        {
            Assert.Equal(depth, Occurrences(output, "<div>"));
            Assert.Equal(depth, Occurrences(output, "</div>"));
        }
    }

    [Fact]
    public void a14_indented_output_of_a_document_5000_levels_deep_is_bounded()
    {
        var doc = HtmlParser.Parse("<body></body>");
        doc.Body!.AppendChild(DivChainBottomUp(doc, 5_000));

        var output = HtmlWriter.Write(doc, new HtmlWriterOptions { Indent = true });

        Assert.InRange(output.Length, 10_000, 41_120_000);
        Assert.Contains("\n", output);
    }

    private static HtmlElement DivChainBottomUp(HtmlDocument doc, int count)
    {
        var inner = doc.CreateElement("div");
        for (var i = 1; i < count; i++)
        {
            var parent = doc.CreateElement("div");
            parent.AppendChild(inner);
            inner = parent;
        }

        return inner;
    }

    private static int Occurrences(string text, string value)
    {
        var count = 0;
        for (
            var at = text.IndexOf(value, StringComparison.Ordinal);
            at >= 0;
            at = text.IndexOf(value, at + value.Length, StringComparison.Ordinal)
        )
        {
            count++;
        }

        return count;
    }

    // Expected outputs of the writer before the change, for documents with indentation, raw text and mixed content.
    private static readonly HtmlPin[] Pins =
    [
        new(
            Source: "<!DOCTYPE html><html><head><title>T</title><style>p > a { color: red }</style></head><body><div id=\"a\" class=\"x y\"><p>Hello <b>bold</b> &amp; &lt;tag&gt;</p><ul><li>One</li><li>Two</li></ul><br><img src=\"i.png\"><script>if (a < b && c > d) { x = \"</scriptx\"; }</script><!-- note --><pre>  keep  </pre></div></body></html>",
            Default: "<!DOCTYPE html><html><head><title>T</title><style>p > a { color: red }</style></head><body><div id=\"a\" class=\"x y\"><p>Hello <b>bold</b> &amp; &lt;tag&gt;</p><ul><li>One</li><li>Two</li></ul><br><img src=\"i.png\"><script>if (a < b && c > d) { x = \"</scriptx\"; }</script><!-- note --><pre>  keep  </pre></div></body></html>",
            Indented: "<!DOCTYPE html>\n<html>\n    <head>\n        <title>T</title>\n        <style>p > a { color: red }</style>\n    </head>\n    <body>\n        <div id=\"a\" class=\"x y\">\n            <p>\nHello \n                <b>bold</b>\n &amp; &lt;tag&gt;\n            </p>\n            <ul>\n                <li>One</li>\n                <li>Two</li>\n            </ul>\n            <br>\n            <img src=\"i.png\">\n            <script>if (a < b && c > d) { x = \"</scriptx\"; }</script>\n            <!-- note -->\n            <pre>  keep  </pre>\n        </div>\n    </body>\n</html>",
            Tabs: "<!DOCTYPE html>\r\n<html>\r\n\t\t<head>\r\n\t\t\t\t<title>T</title>\r\n\t\t\t\t<style>p > a { color: red }</style>\r\n\t\t</head>\r\n\t\t<body>\r\n\t\t\t\t<div id=\"a\" class=\"x y\">\r\n\t\t\t\t\t\t<p>\r\nHello \r\n\t\t\t\t\t\t\t\t<b>bold</b>\r\n &amp; &lt;tag&gt;\r\n\t\t\t\t\t\t</p>\r\n\t\t\t\t\t\t<ul>\r\n\t\t\t\t\t\t\t\t<li>One</li>\r\n\t\t\t\t\t\t\t\t<li>Two</li>\r\n\t\t\t\t\t\t</ul>\r\n\t\t\t\t\t\t<br>\r\n\t\t\t\t\t\t<img src=\"i.png\">\r\n\t\t\t\t\t\t<script>if (a < b && c > d) { x = \"</scriptx\"; }</script>\r\n\t\t\t\t\t\t<!-- note -->\r\n\t\t\t\t\t\t<pre>  keep  </pre>\r\n\t\t\t\t</div>\r\n\t\t</body>\r\n</html>",
            BodyOuter: "<body><div id=\"a\" class=\"x y\"><p>Hello <b>bold</b> &amp; &lt;tag&gt;</p><ul><li>One</li><li>Two</li></ul><br><img src=\"i.png\"><script>if (a < b && c > d) { x = \"</scriptx\"; }</script><!-- note --><pre>  keep  </pre></div></body>",
            BodyInner: "<div id=\"a\" class=\"x y\"><p>Hello <b>bold</b> &amp; &lt;tag&gt;</p><ul><li>One</li><li>Two</li></ul><br><img src=\"i.png\"><script>if (a < b && c > d) { x = \"</scriptx\"; }</script><!-- note --><pre>  keep  </pre></div>",
            BodyIndented: "<body>\n    <div id=\"a\" class=\"x y\">\n        <p>\nHello \n            <b>bold</b>\n &amp; &lt;tag&gt;\n        </p>\n        <ul>\n            <li>One</li>\n            <li>Two</li>\n        </ul>\n        <br>\n        <img src=\"i.png\">\n        <script>if (a < b && c > d) { x = \"</scriptx\"; }</script>\n        <!-- note -->\n        <pre>  keep  </pre>\n    </div>\n</body>"
        ),
        new(
            Source: "<div><section><h1>Title</h1><p>one</p><p>two<span>s</span></p></section><table><tr><td>1</td><td>2</td></tr></table><textarea>  raw\n text </textarea><xmp><b>x</b> </xmpx</xmp></div>",
            Default: "<html><head></head><body><div><section><h1>Title</h1><p>one</p><p>two<span>s</span></p></section><table><tbody><tr><td>1</td><td>2</td></tr></tbody></table><textarea>  raw\n text </textarea><xmp><b>x</b> </xmpx</xmp></div></body></html>",
            Indented: "<html>\n    <head></head>\n    <body>\n        <div>\n            <section>\n                <h1>Title</h1>\n                <p>one</p>\n                <p>\ntwo\n                    <span>s</span>\n                </p>\n            </section>\n            <table>\n                <tbody>\n                    <tr>\n                        <td>1</td>\n                        <td>2</td>\n                    </tr>\n                </tbody>\n            </table>\n            <textarea>  raw\n text </textarea>\n            <xmp><b>x</b> </xmpx</xmp>\n        </div>\n    </body>\n</html>",
            Tabs: "<html>\r\n\t\t<head></head>\r\n\t\t<body>\r\n\t\t\t\t<div>\r\n\t\t\t\t\t\t<section>\r\n\t\t\t\t\t\t\t\t<h1>Title</h1>\r\n\t\t\t\t\t\t\t\t<p>one</p>\r\n\t\t\t\t\t\t\t\t<p>\r\ntwo\r\n\t\t\t\t\t\t\t\t\t\t<span>s</span>\r\n\t\t\t\t\t\t\t\t</p>\r\n\t\t\t\t\t\t</section>\r\n\t\t\t\t\t\t<table>\r\n\t\t\t\t\t\t\t\t<tbody>\r\n\t\t\t\t\t\t\t\t\t\t<tr>\r\n\t\t\t\t\t\t\t\t\t\t\t\t<td>1</td>\r\n\t\t\t\t\t\t\t\t\t\t\t\t<td>2</td>\r\n\t\t\t\t\t\t\t\t\t\t</tr>\r\n\t\t\t\t\t\t\t\t</tbody>\r\n\t\t\t\t\t\t</table>\r\n\t\t\t\t\t\t<textarea>  raw\n text </textarea>\r\n\t\t\t\t\t\t<xmp><b>x</b> </xmpx</xmp>\r\n\t\t\t\t</div>\r\n\t\t</body>\r\n</html>",
            BodyOuter: "<body><div><section><h1>Title</h1><p>one</p><p>two<span>s</span></p></section><table><tbody><tr><td>1</td><td>2</td></tr></tbody></table><textarea>  raw\n text </textarea><xmp><b>x</b> </xmpx</xmp></div></body>",
            BodyInner: "<div><section><h1>Title</h1><p>one</p><p>two<span>s</span></p></section><table><tbody><tr><td>1</td><td>2</td></tr></tbody></table><textarea>  raw\n text </textarea><xmp><b>x</b> </xmpx</xmp></div>",
            BodyIndented: "<body>\n    <div>\n        <section>\n            <h1>Title</h1>\n            <p>one</p>\n            <p>\ntwo\n                <span>s</span>\n            </p>\n        </section>\n        <table>\n            <tbody>\n                <tr>\n                    <td>1</td>\n                    <td>2</td>\n                </tr>\n            </tbody>\n        </table>\n        <textarea>  raw\n text </textarea>\n        <xmp><b>x</b> </xmpx</xmp>\n    </div>\n</body>"
        ),
        new(
            Source: "<p>Text only</p>",
            Default: "<html><head></head><body><p>Text only</p></body></html>",
            Indented: "<html>\n    <head></head>\n    <body>\n        <p>Text only</p>\n    </body>\n</html>",
            Tabs: "<html>\r\n\t\t<head></head>\r\n\t\t<body>\r\n\t\t\t\t<p>Text only</p>\r\n\t\t</body>\r\n</html>",
            BodyOuter: "<body><p>Text only</p></body>",
            BodyInner: "<p>Text only</p>",
            BodyIndented: "<body>\n    <p>Text only</p>\n</body>"
        ),
        new(
            Source: "<div><div><div><span>deep</span></div></div><p>after</p></div>",
            Default: "<html><head></head><body><div><div><div><span>deep</span></div></div><p>after</p></div></body></html>",
            Indented: "<html>\n    <head></head>\n    <body>\n        <div>\n            <div>\n                <div>\n                    <span>deep</span>\n                </div>\n            </div>\n            <p>after</p>\n        </div>\n    </body>\n</html>",
            Tabs: "<html>\r\n\t\t<head></head>\r\n\t\t<body>\r\n\t\t\t\t<div>\r\n\t\t\t\t\t\t<div>\r\n\t\t\t\t\t\t\t\t<div>\r\n\t\t\t\t\t\t\t\t\t\t<span>deep</span>\r\n\t\t\t\t\t\t\t\t</div>\r\n\t\t\t\t\t\t</div>\r\n\t\t\t\t\t\t<p>after</p>\r\n\t\t\t\t</div>\r\n\t\t</body>\r\n</html>",
            BodyOuter: "<body><div><div><div><span>deep</span></div></div><p>after</p></div></body>",
            BodyInner: "<div><div><div><span>deep</span></div></div><p>after</p></div>",
            BodyIndented: "<body>\n    <div>\n        <div>\n            <div>\n                <span>deep</span>\n            </div>\n        </div>\n        <p>after</p>\n    </div>\n</body>"
        ),
    ];

    [Fact]
    public void a15_the_writer_output_is_byte_identical_to_the_output_before_the_change()
    {
        foreach (var pin in Pins)
        {
            var doc = HtmlParser.Parse(pin.Source);
            var body = doc.Body!;
            var indented = new HtmlWriterOptions { Indent = true, NewLine = "\n" };
            var tabs = new HtmlWriterOptions
            {
                Indent = true,
                IndentChar = '\t',
                IndentSize = 2,
                NewLine = "\r\n",
            };

            Assert.Equal(pin.Default, HtmlWriter.Write(doc));
            Assert.Equal(pin.Default, HtmlWriter.WriteAsync(doc).GetAwaiter().GetResult());
            Assert.Equal(pin.Default, ToText(writer => HtmlWriter.WriteTo(doc, writer)));
            Assert.Equal(pin.Default, ToText(writer => HtmlWriter.WriteToAsync(doc, writer).GetAwaiter().GetResult()));
            Assert.Equal(pin.Default, doc.ToHtml());
            Assert.Equal(pin.Default, doc.OuterHtml);
            Assert.Equal(pin.Default, doc.InnerHtml);
            Assert.Equal(pin.Default, doc.ToString());
            using (var stream = new MemoryStream())
            {
                doc.Save(stream);
                Assert.Equal(pin.Default, doc.Encoding.GetString(stream.ToArray()).TrimStart('\uFEFF'));
            }

            Assert.Equal(pin.Indented, HtmlWriter.Write(doc, indented));
            Assert.Equal(pin.Indented, HtmlWriter.WriteAsync(doc, indented).GetAwaiter().GetResult());
            Assert.Equal(pin.Indented, ToText(writer => HtmlWriter.WriteTo(doc, writer, indented)));
            Assert.Equal(pin.Tabs, HtmlWriter.Write(doc, tabs));

            Assert.Equal(pin.BodyOuter, body.OuterHtml);
            Assert.Equal(pin.BodyOuter, body.ToString());
            Assert.Equal(pin.BodyOuter, HtmlWriter.Write(body));
            Assert.Equal(pin.BodyInner, body.InnerHtml);
            Assert.Equal(pin.BodyIndented, HtmlWriter.Write(body, indented));
        }
    }

    [Theory]
    [InlineData("xmp")]
    [InlineData("script")]
    [InlineData("style")]
    public void a32_ToString_of_refused_raw_text_does_not_throw_and_escapes_it(string name)
    {
        var (doc, element) = RawElementInBody(name);
        element.AppendChild(doc.CreateTextNode($"a</{name}>b"));

        var ofDocument = doc.ToString();
        var ofElement = element.ToString();

        Assert.Contains($"a&lt;/{name}&gt;b", ofDocument);
        Assert.Contains($"a&lt;/{name}&gt;b", ofElement);
        Assert.StartsWith($"<{name}>", ofElement);
        Assert.Throws<HtmlDomException>(() => element.OuterHtml);
    }

    private static string ToText(Action<TextWriter> write)
    {
        using var writer = new StringWriter();
        write(writer);
        return writer.ToString();
    }
}

public sealed class M2MergeReviewAcceptanceDependencyInjectionTests
{
    private sealed class Tracked : IDisposable
    {
        public bool IsDisposed { get; private set; }

        public void Dispose() => IsDisposed = true;
    }

    private static void Register(ServiceContainer container, string lifetime, Func<IServiceResolver, Tracked> factory)
    {
        if (lifetime == "scoped")
            container.AddScoped(factory);
        else if (lifetime == "transient")
            container.AddTransient(factory);
        else
            container.AddSingleton(factory);
    }

    [Theory]
    [InlineData("scoped")]
    [InlineData("singleton")]
    public void a18_a_resolve_past_the_disposed_check_after_dispose_throws_and_runs_the_factory_once(string lifetime)
    {
        var container = new ServiceContainer();
        var calls = 0;
        Tracked? first = null;
        using var entered = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        Tracked Factory()
        {
            var instance = new Tracked();
            if (Interlocked.Increment(ref calls) == 1)
            {
                first = instance;
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(10));
            }

            return instance;
        }

        Register(container, lifetime, _ => Factory());
        var descriptor = container.GetDescriptor(typeof(Tracked))!;
        var scope = lifetime == "scoped" ? (ServiceScope)container.CreateScope() : null;
        IServiceResolver resolver = scope is null ? container : scope;
        Exception? blockedFailure = null;
        Exception? waitingFailure = null;
        var blocked = new Thread(() =>
        {
            try
            {
                resolver.GetRequiredService<Tracked>();
            }
            catch (Exception ex)
            {
                blockedFailure = ex;
            }
        });
        blocked.Start();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));
        var waiting = new Thread(() =>
        {
            try
            {
                resolver.GetRequiredService<Tracked>();
            }
            catch (Exception ex)
            {
                waitingFailure = ex;
            }
        });
        waiting.Start();
        Assert.True(SpinWait.SpinUntil(() => (waiting.ThreadState & ThreadState.WaitSleepJoin) != 0, TimeSpan.FromSeconds(10)));

        if (scope is null)
            container.Dispose();
        else
            scope.Dispose();
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = scope is null ? container.ResolveDescriptor(descriptor, null) : scope.GetOrCreate(descriptor, Factory);
        });
        gate.Set();
        Assert.True(blocked.Join(TimeSpan.FromSeconds(10)));
        Assert.True(waiting.Join(TimeSpan.FromSeconds(10)));

        Assert.Equal(1, calls);
        Assert.IsType<ObjectDisposedException>(blockedFailure);
        Assert.IsType<ObjectDisposedException>(waitingFailure);
        Assert.True(first!.IsDisposed);
        container.Dispose();
    }

    [Theory]
    [InlineData("scoped")]
    [InlineData("transient")]
    [InlineData("singleton")]
    public void a19_an_instance_whose_factory_returns_after_dispose_is_disposed_and_not_cached(string lifetime)
    {
        var container = new ServiceContainer();
        Tracked? built = null;
        using var entered = new ManualResetEventSlim();
        using var gate = new ManualResetEventSlim();
        Register(
            container,
            lifetime,
            _ =>
            {
                built = new Tracked();
                entered.Set();
                gate.Wait(TimeSpan.FromSeconds(10));
                return built;
            }
        );
        var scope = lifetime == "singleton" ? null : (ServiceScope)container.CreateScope();
        IServiceResolver resolver = scope is null ? container : scope;
        Exception? failure = null;
        var resolving = new Thread(() =>
        {
            try
            {
                resolver.GetRequiredService<Tracked>();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        resolving.Start();
        Assert.True(entered.Wait(TimeSpan.FromSeconds(10)));

        if (scope is null)
            container.Dispose();
        else
            scope.Dispose();
        gate.Set();
        Assert.True(resolving.Join(TimeSpan.FromSeconds(10)));

        Assert.IsType<ObjectDisposedException>(failure);
        Assert.True(built!.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = resolver.GetRequiredService<Tracked>();
        });
        container.Dispose();
    }

    [Theory]
    [InlineData("scoped")]
    [InlineData("transient")]
    [InlineData("singleton")]
    public void a19_an_instance_whose_tracker_is_drained_before_it_is_tracked_is_disposed_and_not_cached(string lifetime)
    {
        var container = new ServiceContainer();
        Tracked? built = null;
        Register(container, lifetime, _ => built = new Tracked());
        var scope = lifetime == "singleton" ? null : (ServiceScope)container.CreateScope();
        var drained = false;
        void DrainOnce()
        {
            if (drained)
                return;
            drained = true;
            if (scope is null)
                container.Dispose();
            else
                scope.Dispose();
        }

        if (scope is null)
            container.BeforeTrackForTest = DrainOnce;
        else
            scope.BeforeTrackForTest = DrainOnce;
        IServiceResolver resolver = scope is null ? container : scope;

        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = resolver.GetRequiredService<Tracked>();
        });

        Assert.True(built!.IsDisposed);
        Assert.Throws<ObjectDisposedException>(() =>
        {
            _ = resolver.GetRequiredService<Tracked>();
        });
        container.Dispose();
    }
}

public sealed class M2MergeReviewAcceptanceNetTests
{
    private const int SixteenMiB = 16 * 1024 * 1024;
    private const string ListUrl = "http://proxies.test/list";

    private sealed class RespondingHandler(Func<HttpResponseMessage> respond) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(respond());
    }

    // A body that reports no length, as a chunked response does.
    private sealed class UnknownLengthContent(byte[] bytes) : HttpContent
    {
        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            stream.WriteAsync(bytes).AsTask();

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    private sealed class StalledStream : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken).ConfigureAwait(false);
            return 0;
        }

        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
            ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

        public override void Flush() { }

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    private static byte[] Letters(int length)
    {
        var bytes = new byte[length];
        Array.Fill(bytes, (byte)'a');
        return bytes;
    }

    [Theory]
    [InlineData(SixteenMiB + 1, true)]
    [InlineData(SixteenMiB + 1, false)]
    [InlineData(SixteenMiB, true)]
    [InlineData(SixteenMiB, false)]
    public async Task a24_a_body_over_16_MiB_is_a_failed_fetch_and_16_MiB_is_returned(int length, bool declaresLength)
    {
        var bytes = Letters(length);
        using var client = new HttpClient(
            new RespondingHandler(() =>
                new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = declaresLength ? new ByteArrayContent(bytes) : new UnknownLengthContent(bytes),
                }
            )
        );

        var body = await HttpProxyProviderBase
            .FetchStringAsync(client, ListUrl, CancellationToken.None)
            .WaitAsync(M2MergeReviewSupport.Bound);

        if (length > SixteenMiB)
        {
            Assert.Null(body);
        }
        else
        {
            Assert.NotNull(body);
            Assert.Equal(SixteenMiB, body.Length);
        }
    }

    [Fact]
    public async Task a34_a_body_that_never_completes_ends_at_the_client_timeout_and_a_cancelled_caller_still_throws()
    {
        using var client = new HttpClient(
            new RespondingHandler(() =>
                new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new StalledStream()) }
            )
        )
        {
            Timeout = TimeSpan.FromMilliseconds(150),
        };

        var body = await HttpProxyProviderBase
            .FetchStringAsync(client, ListUrl, CancellationToken.None)
            .WaitAsync(M2MergeReviewSupport.Bound);

        Assert.Null(body);

        using var caller = new CancellationTokenSource(TimeSpan.FromMilliseconds(20));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            HttpProxyProviderBase.FetchStringAsync(client, ListUrl, caller.Token).WaitAsync(M2MergeReviewSupport.Bound)
        );
    }

    [Fact]
    public async Task a25_a_live_provider_returning_only_zero_hosts_fails_like_a_dead_one()
    {
        var name = "m2mr-zero-hosts-" + Guid.NewGuid().ToString("N");
        ProxyProviderRegistry.Register(new ZeroHostsProvider(name), name);
        try
        {
            var logger = new RecordingLogger();
            using var service = new ProxyService(new AlivePinger(), new RecordingLoggerFactory(logger));

            await Assert.ThrowsAsync<InvalidOperationException>(() => service.GetNewProxyAsync());

            Assert.Contains(
                logger.Messages,
                message =>
                    message.Contains(name, StringComparison.Ordinal)
                    && message.Contains("only 0.0.0.0 hosts", StringComparison.Ordinal)
            );
        }
        finally
        {
            ProxyProviderRegistry.Unregister(name);
        }
    }

    private sealed class ZeroHostsProvider(string name) : IProxyProvider
    {
        public string Name => name;

        public Task<GetProxiesResult> GetProxiesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(
                new GetProxiesResult
                {
                    IsProviderAlive = true,
                    Proxies =
                    [
                        new ProxyModel { Host = "0.0.0.0", Port = 8080 },
                        new ProxyModel { Host = "0.0.0.0", Port = 3128 },
                    ],
                }
            );
    }

    private sealed class AlivePinger : IPinger
    {
        public int Ping(string host, int attempts = 3, int timeout = NetConstants.PingDefaultTimeout) => 1;

        public Task<int> PingAsync(
            string host,
            int attempts = 3,
            int timeout = NetConstants.PingDefaultTimeout,
            CancellationToken cancellationToken = default
        ) => Task.FromResult(1);
    }

    private sealed class RecordingLoggerFactory(RecordingLogger logger) : ISimpleLoggerFactory
    {
        public ISimpleLogger CreateLogger(string categoryName) => logger;

        public ISimpleLogger<T> CreateLogger<T>() => new Typed<T>(logger);

        private sealed class Typed<T>(RecordingLogger inner) : ISimpleLogger<T>
        {
            public string CategoryName => inner.CategoryName;

            public bool IsEnabled(LogLevel level) => true;

            public void Log(LogLevel level, string message, Exception? exception = null) => inner.Log(level, message, exception);

            public void Log(
                LogLevel level,
                string message,
                IReadOnlyList<LogEventProperty> properties,
                Exception? exception = null
            ) => inner.Log(level, message, exception);

            public void Log(LogEvent logEvent) => inner.Log(logEvent);
        }
    }

    private sealed class RecordingLogger : ISimpleLogger
    {
        private readonly Lock _gate = new();
        private readonly List<string> _messages = [];

        public string CategoryName => "m2mr";

        public IReadOnlyList<string> Messages
        {
            get
            {
                lock (_gate)
                    return [.. _messages];
            }
        }

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            lock (_gate)
                _messages.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) => Log(logEvent.Level, logEvent.RenderedMessage);
    }
}

internal sealed class M2MergeReviewPrefs
{
    public string Name { get; set; } = "";
}

[JsonSerializable(typeof(M2MergeReviewPrefs))]
internal sealed partial class M2MergeReviewJsonContext : JsonSerializerContext;

public sealed class M2MergeReviewAcceptanceSettingsTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise_m2mr_settings_" + Guid.NewGuid().ToString("N")[..8]
    );

    public M2MergeReviewAcceptanceSettingsTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, true);
        }
        catch { }
    }

    private sealed class WarningLogger : ISimpleLogger
    {
        private readonly List<string> _warnings = [];

        public string CategoryName => "m2mr";

        public string[] Warnings
        {
            get
            {
                lock (_warnings)
                    return [.. _warnings];
            }
        }

        public bool IsEnabled(LogLevel level) => true;

        public void Log(LogLevel level, string message, Exception? exception = null)
        {
            if (level != LogLevel.Warning)
                return;
            lock (_warnings)
                _warnings.Add(message);
        }

        public void Log(
            LogLevel level,
            string message,
            IReadOnlyList<LogEventProperty> properties,
            Exception? exception = null
        ) => Log(level, message, exception);

        public void Log(LogEvent logEvent) { }
    }

    [Fact]
    public void a26_the_warning_for_a_first_read_that_fails_says_every_save_is_refused_until_the_next_start()
    {
        var path = Path.Combine(_directory, "settings.json");
        File.WriteAllText(path, "{\"prefs\":{\"Name\":\"old\"}}");
        var logger = new WarningLogger();
        var store = new SettingsStore(
            new SettingsOptions { FilePath = path, TypeInfoResolver = M2MergeReviewJsonContext.Default },
            logger
        );
        var reads = 0;
        store.ReadForTest = _ =>
        {
            reads++;
            throw new IOException("unreadable");
        };

        var prefs = store.Section<M2MergeReviewPrefs>("prefs");

        Assert.Equal("", prefs.Settings.Name);
        Assert.True(reads >= 2);
        var warning = Assert.Single(logger.Warnings);
        Assert.Contains("defaults", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("every save", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("refus", warning, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("until the next start", warning, StringComparison.OrdinalIgnoreCase);
    }
}

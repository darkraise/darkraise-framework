using System.Diagnostics;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;
using Darkraise.DependencyInjection;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Format;
using Darkraise.Jobs;
using Darkraise.Jobs.Client;
using Darkraise.Jobs.Server;
using Darkraise.Jobs.Storage;
using Darkraise.Logging;
using Darkraise.Tests.Documents.Epub;
using Darkraise.Tests.Jobs;
using Darkraise.Tests.Jobs.Server;
using Darkraise.Text.Html.Core;
using Darkraise.Text.Html.Parsing;

namespace Darkraise.Tests;

// Acceptance tests of the M2 review residuals design (A1 to A19), written from the spec's Acceptance section.
// A20 and A21 are read at the final review and have no test. A14 and A15 are shown red by the QA mutation run.

internal static class M2ReviewResidualsSupport
{
    public static readonly TimeSpan Bound = TimeSpan.FromSeconds(30);

    public static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";

    public static string OpfXml(string metas = "", string items = "") =>
        $"""
            <?xml version="1.0" encoding="utf-8"?>
            <package version="3.0" unique-identifier="book-id" xmlns="http://www.idpf.org/2007/opf">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="book-id">urn:uuid:acceptance-book</dc:identifier>
                <dc:title>Acceptance</dc:title>
                <dc:language>en</dc:language>
                {metas}
              </metadata>
              <manifest>
                <item id="chapter" href="chapter.xhtml" media-type="application/xhtml+xml" />
                {items}
              </manifest>
              <spine>
                <itemref idref="chapter" />
              </spine>
            </package>
            """;

    // A package whose root file is OEBPS/content.opf, with each file written under OEBPS/.
    public static byte[] Package(string opfXml, params (string Path, byte[] Content)[] files) =>
        EpubPackageFixture.CreateWithPackageDocuments(
            opfXml: opfXml,
            addEntries: archive =>
            {
                foreach (var (path, content) in files)
                    EpubPackageFixture.Write(archive, "OEBPS/" + path, content);
            }
        );

    public static byte[] EntryBytes(byte[] zip, string path)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var entry = archive.GetEntry(path) ?? throw new InvalidOperationException($"No entry {path}.");
        using var stream = entry.Open();
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    public static List<string> EntryNames(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        return [.. archive.Entries.Select(entry => entry.FullName).Order(StringComparer.Ordinal)];
    }

    public static XDocument OpfOf(byte[] zip, string path) => XDocument.Parse(Encoding.UTF8.GetString(EntryBytes(zip, path)));

    public static List<XElement> ManifestItems(XDocument opf) => [.. opf.Descendants(Opf + "manifest").Elements(Opf + "item")];

    public static EpubBook OpenBook() => EpubReader.Read(EpubPackageFixture.Create());
}

public sealed class M2ReviewResidualsEpubAddFileTests
{
    private static readonly byte[] Bytes = [10, 20, 30, 40, 50];

    [Fact]
    public void a1_a_file_with_a_media_type_is_listed_in_the_manifest_and_reads_back_with_its_bytes_and_type()
    {
        var writer = new EpubWriter();
        writer.AddChapter("One", "<html xmlns=\"http://www.w3.org/1999/xhtml\"><body>One</body></html>");

        writer.AddFile("audio/track.mp3", Bytes, "audio/mpeg");
        var written = writer.Write();

        var opf = M2ReviewResidualsSupport.OpfOf(written, "EPUB/package.opf");
        var item = Assert.Single(
            M2ReviewResidualsSupport.ManifestItems(opf),
            e => (string?)e.Attribute("href") == "audio/track.mp3"
        );
        Assert.Equal("audio/mpeg", (string?)item.Attribute("media-type"));

        var book = EpubReader.Read(written);
        var file = Assert.Single(book.Resources.All, f => f.Href == "audio/track.mp3");
        Assert.Equal("audio/mpeg", file.MimeType);
        Assert.Equal(Bytes, file.Content);
    }

    [Fact]
    public void a2_a_css_media_type_files_the_resource_as_css_in_any_ascii_case_and_is_written_as_given()
    {
        var book = M2ReviewResidualsSupport.OpenBook();
        var writer = new EpubWriter(book);

        writer.AddFile("styles/extra.css", Bytes, "text/css");
        writer.AddFile("styles/upper.css", Bytes, "Text/CSS");

        var lower = Assert.Single(book.Resources.Css, f => f.Href == "styles/extra.css");
        var upper = Assert.Single(book.Resources.Css, f => f.Href == "styles/upper.css");
        Assert.Equal(EpubContentType.Css, lower.ContentType);
        Assert.Equal(EpubContentType.Css, upper.ContentType);

        var opf = M2ReviewResidualsSupport.OpfOf(writer.Write(), "OEBPS/content.opf");
        var items = M2ReviewResidualsSupport.ManifestItems(opf);
        Assert.Equal(
            "text/css",
            (string?)Assert.Single(items, e => (string?)e.Attribute("href") == "styles/extra.css").Attribute("media-type")
        );
        Assert.Equal(
            "Text/CSS",
            (string?)Assert.Single(items, e => (string?)e.Attribute("href") == "styles/upper.css").Attribute("media-type")
        );
    }

    [Fact]
    public void a3_the_enum_overloads_refuse_Other_naming_the_media_type_overload_and_add_nothing()
    {
        var writer = new EpubWriter();
        var before = writer.Write();

        var bytesCall = Assert.Throws<ArgumentException>(() => writer.AddFile("blob.bin", Bytes, EpubContentType.Other));
        var textCall = Assert.Throws<ArgumentException>(() => writer.AddFile("blob.txt", "text", EpubContentType.Other));

        Assert.Contains("AddFile(string, byte[], string)", bytesCall.Message);
        Assert.Contains("AddFile(string, byte[], string)", textCall.Message);
        AssertSamePackageContents(before, writer.Write());
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("audio")]
    [InlineData("audio/")]
    [InlineData("/mpeg")]
    [InlineData("audio/mp/eg")]
    [InlineData("audio/ mpeg")]
    [InlineData("text/html;charset=utf-8")]
    public void a4_a_malformed_media_type_is_refused_naming_mediaType_and_adds_nothing(string mediaType)
    {
        var writer = new EpubWriter();
        var before = writer.Write();

        var thrown = Assert.Throws<ArgumentException>(() => writer.AddFile("blob.bin", Bytes, mediaType));

        Assert.Equal("mediaType", thrown.ParamName);
        AssertSamePackageContents(before, writer.Write());
    }

    [Fact]
    public void a4_a_null_media_type_throws_ArgumentNullException_and_adds_nothing()
    {
        var writer = new EpubWriter();
        var before = writer.Write();

        var thrown = Assert.Throws<ArgumentNullException>(() => writer.AddFile("blob.bin", Bytes, (string)null!));

        Assert.Equal("mediaType", thrown.ParamName);
        AssertSamePackageContents(before, writer.Write());
    }

    [Theory]
    [InlineData("application/x-dtbook+xml", "Dtbook")]
    [InlineData("text/x-oeb1-document", "Oeb1Document")]
    [InlineData("text/x-oeb1-css", "Oeb1Css")]
    public void a18_the_known_legacy_media_types_are_filed_among_the_other_resources_by_string_and_by_enum(
        string mediaType,
        string typeName
    )
    {
        var type = Enum.Parse<EpubContentType>(typeName);
        var book = M2ReviewResidualsSupport.OpenBook();
        var writer = new EpubWriter(book);

        writer.AddFile("legacy/by-string.bin", Bytes, mediaType);
        writer.AddFile("legacy/by-enum.bin", Bytes, type);
        writer.AddFile("legacy/by-text.bin", "text", type);

        foreach (var name in new[] { "legacy/by-string.bin", "legacy/by-enum.bin", "legacy/by-text.bin" })
        {
            var file = Assert.Single(book.Resources.Other, f => f.Href == name);
            Assert.Equal(mediaType, file.MimeType);
        }

        var items = M2ReviewResidualsSupport.ManifestItems(M2ReviewResidualsSupport.OpfOf(writer.Write(), "OEBPS/content.opf"));
        foreach (var name in new[] { "legacy/by-string.bin", "legacy/by-enum.bin", "legacy/by-text.bin" })
        {
            Assert.Equal(
                mediaType,
                (string?)Assert.Single(items, e => (string?)e.Attribute("href") == name).Attribute("media-type")
            );
        }
    }

    [Fact]
    public void a18_the_ncx_media_type_and_enum_are_refused_saying_the_writer_generates_the_ncx_and_add_nothing()
    {
        var writer = new EpubWriter();
        var before = writer.Write();

        var calls = new Action[]
        {
            () => writer.AddFile("toc2.ncx", Bytes, "application/x-dtbncx+xml"),
            () => writer.AddFile("toc2.ncx", Bytes, EpubContentType.DtbookNcx),
            () => writer.AddFile("toc2.ncx", "text", EpubContentType.DtbookNcx),
        };
        foreach (var call in calls)
        {
            var thrown = Assert.Throws<ArgumentException>(call);
            Assert.Contains("generates the NCX", thrown.Message);
        }

        AssertSamePackageContents(before, writer.Write());
    }

    // The written package's entry names and manifest item hrefs and media types are the same.
    private static void AssertSamePackageContents(byte[] before, byte[] after)
    {
        Assert.Equal(M2ReviewResidualsSupport.EntryNames(before), M2ReviewResidualsSupport.EntryNames(after));
        Assert.Equal(Manifest(before), Manifest(after));
    }

    private static List<string> Manifest(byte[] zip) =>
        [
            .. M2ReviewResidualsSupport
                .ManifestItems(M2ReviewResidualsSupport.OpfOf(zip, "EPUB/package.opf"))
                .Select(e => $"{(string?)e.Attribute("href")}|{(string?)e.Attribute("media-type")}")
                .Order(StringComparer.Ordinal),
        ];
}

public sealed class M2ReviewResidualsEpubMetaTests
{
    private const string CoverMeta = "<meta name=\"cover\" content=\"img\"/>";
    private const string ModifiedMeta = "<meta property=\"dcterms:modified\">2020-01-02T03:04:05Z</meta>";
    private static readonly byte[] Image = [137, 80, 78, 71, 1, 2, 3, 4];

    private static byte[] CoverMetaOnlyPackage() =>
        M2ReviewResidualsSupport.Package(
            M2ReviewResidualsSupport.OpfXml(
                metas: CoverMeta + ModifiedMeta,
                items: "<item id=\"img\" href=\"images/pic.png\" media-type=\"image/png\" />"
            ),
            ("images/pic.png", Image)
        );

    [Fact]
    public async Task a5_a_cover_meta_alone_names_the_cover_for_the_reader_and_the_probe()
    {
        var bytes = CoverMetaOnlyPackage();

        var book = EpubReader.Read(bytes);

        Assert.Equal(Image, book.CoverImage);

        var path = Path.Combine(Path.GetTempPath(), "darkraise_a5_" + Guid.NewGuid().ToString("N")[..8] + ".epub");
        await File.WriteAllBytesAsync(path, bytes);
        try
        {
            var cover = await new EpubPackageProbe().ReadCoverAsync(path, CancellationToken.None);
            Assert.NotNull(cover);
            Assert.Equal(Image, cover.Content);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void a6_a_fixed_layout_meta_in_the_content_form_gives_a_pre_paginated_rendition()
    {
        var bytes = M2ReviewResidualsSupport.Package(
            M2ReviewResidualsSupport.OpfXml(metas: "<meta name=\"fixed-layout\" content=\"true\"/>")
        );

        using var package = EpubPackage.Open(new MemoryStream(bytes), leaveOpen: false);

        Assert.Equal("pre-paginated", package.RenditionLayout);
    }

    [Fact]
    public void a7_a_resave_keeps_the_cover_meta_content_attribute_and_the_modified_meta_body()
    {
        var book = EpubReader.Read(CoverMetaOnlyPackage());

        Assert.Contains(book.Format.Opf!.Metadata.Metas, m => m.Name == "cover" && m.Text == "img");
        Assert.Contains(
            book.Format.Opf.Metadata.Metas,
            m => m.Property == "dcterms:modified" && m.Text == "2020-01-02T03:04:05Z"
        );

        var written = new EpubWriter(book).Write();

        var opf = M2ReviewResidualsSupport.OpfOf(written, "OEBPS/content.opf");
        var metas = opf.Descendants(M2ReviewResidualsSupport.Opf + "meta").ToList();
        var cover = Assert.Single(metas, m => (string?)m.Attribute("name") == "cover");
        Assert.Equal("img", (string?)cover.Attribute("content"));
        Assert.False(cover.Nodes().Any());
        var modified = Assert.Single(metas, m => (string?)m.Attribute("property") == "dcterms:modified");
        Assert.Equal("2020-01-02T03:04:05Z", modified.Value);
        Assert.Null(modified.Attribute("content"));

        var again = EpubReader.Read(written);
        Assert.Equal(Image, again.CoverImage);
    }

    [Fact]
    public void a19_the_cover_image_property_wins_and_a_replaced_cover_keeps_unique_ids_and_the_meta_named_image()
    {
        byte[] imageA = [1, 2, 3];
        byte[] imageB = [4, 5, 6];
        byte[] replacement = [7, 8, 9, 10];
        var bytes = M2ReviewResidualsSupport.Package(
            M2ReviewResidualsSupport.OpfXml(
                metas: "<meta name=\"cover\" content=\"imgA\"/>",
                items: "<item id=\"imgA\" href=\"images/a.png\" media-type=\"image/png\" />"
                    + "<item id=\"imgB\" href=\"b.png\" media-type=\"image/png\" properties=\"cover-image\" />"
            ),
            ("images/a.png", imageA),
            ("b.png", imageB)
        );
        var book = EpubReader.Read(bytes);
        Assert.Equal(imageB, book.CoverImage);

        var writer = new EpubWriter(book);
        writer.RemoveCover();
        writer.SetCover(replacement, ImageFormat.Png);
        var written = writer.Write();

        var reread = EpubReader.Read(written);
        Assert.Equal(replacement, reread.CoverImage);
        var held = Assert.Single(reread.Resources.Images, f => f.Href == "images/a.png");
        Assert.Equal(imageA, held.Content);
        var ids = M2ReviewResidualsSupport
            .ManifestItems(M2ReviewResidualsSupport.OpfOf(written, "OEBPS/content.opf"))
            .Select(e => (string?)e.Attribute("id"))
            .ToList();
        Assert.Equal(ids.Count, ids.Distinct().Count());
    }
}

public sealed class M2ReviewResidualsHtmlTests
{
    private static List<HtmlElement> ElementChildren(HtmlNode node) => [.. node.ChildNodes.OfType<HtmlElement>()];

    private static List<HtmlNode> Children(HtmlNode node) => [.. node.ChildNodes];

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("<!DOCTYPE html>")]
    [InlineData("<!-- c -->")]
    [InlineData("<title>x</title>")]
    [InlineData("<head></head>")]
    public void a8_an_input_that_ends_before_the_body_gets_a_head_and_then_a_body(string input)
    {
        var doc = HtmlParser.Parse(input);

        var html = doc.DocumentElement;
        Assert.NotNull(html);
        Assert.Equal("html", html.LocalName);
        var elements = ElementChildren(html);
        Assert.Equal(2, elements.Count);
        Assert.Equal("head", elements[0].LocalName);
        Assert.Equal("body", elements[1].LocalName);
        Assert.NotNull(doc.Body);
        Assert.Same(elements[1], doc.Body);

        if (input == "<!DOCTYPE html>")
        {
            var top = Children(doc);
            Assert.True(top.FindIndex(n => n is HtmlDocumentType) is >= 0 and var doctype && doctype < top.IndexOf(html));
        }

        if (input == "<!-- c -->")
        {
            var inside = Children(html);
            Assert.True(inside.FindIndex(n => n is HtmlComment) is 0);
            Assert.True(inside.IndexOf(elements[0]) > 0);
        }

        if (input == "<title>x</title>")
        {
            var title = Assert.Single(ElementChildren(elements[0]));
            Assert.Equal("title", title.LocalName);
            Assert.Equal("x", title.InnerText);
        }
    }

    [Theory]
    [InlineData("<title>x", "title")]
    [InlineData("<head><template>", "template")]
    [InlineData("<head><noscript>", "noscript")]
    [InlineData("<head></head><template>", "template")]
    public void a9_an_input_left_open_in_the_head_gets_a_body_that_is_a_child_of_html(string input, string inHead)
    {
        var doc = HtmlParser.Parse(input);

        var html = doc.DocumentElement;
        Assert.NotNull(html);
        var body = doc.Body;
        Assert.NotNull(body);
        Assert.Same(html, body.ParentNode);
        var head = doc.Head;
        Assert.NotNull(head);
        Assert.Same(html, head.ParentNode);
        var held = Assert.Single(ElementChildren(head));
        Assert.Equal(inHead, held.LocalName);
        if (input == "<title>x")
        {
            Assert.Equal("x", held.InnerText);
        }
    }

    [Fact]
    public void a10_an_input_that_reaches_the_body_or_a_frameset_is_parsed_as_before()
    {
        Assert.Equal("<html><head></head><body><p>a</p></body></html>", HtmlParser.Parse("<p>a</p>").ToHtml());
        Assert.Equal(
            "<html><head></head><body><table><tbody><tr><td>a</td></tr></tbody></table></body></html>",
            HtmlParser.Parse("<table><tr><td>a").ToHtml()
        );
        Assert.Null(HtmlParser.Parse("<frameset></frameset>").Body);

        var none = HtmlParser.Parse((string)null!);
        Assert.False(none.HasChildNodes);
        Assert.Equal(0, none.ChildCount);
    }
}

// The job server's start, stop and dispose on a manual clock; the poll of the loops is the only wall-clock wait.
public sealed class M2ReviewResidualsJobServerTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise_m2rr_server_" + Guid.NewGuid().ToString("N")[..8]
    );
    private readonly ManualClock _clock = new();
    private readonly FileJobStorage _storage;
    private readonly RenewalProbeStorage _probe;
    private readonly JobsRecordingLogger _logger = new();
    private readonly Bodies _bodies = new();
    private readonly JobsOptions _options = new()
    {
        WorkerCount = 2,
        PollingInterval = TimeSpan.FromMilliseconds(10),
        ShutdownTimeout = TimeSpan.FromSeconds(30),
        AbandonedJobTimeout = TimeSpan.FromHours(1),
        AbandonedJobSweepInterval = TimeSpan.FromDays(1),
        MaintenanceInterval = Timeout.InfiniteTimeSpan,
        ServerName = "server",
    };
    private readonly ServiceContainer _container = new();
    private readonly JobRegistry _registry;
    private readonly JobClient _client;
    private readonly ManualResetEventSlim _fetchRelease = new(false);
    private readonly List<JobServer> _servers = [];
    private int _fetchCalls;

    public M2ReviewResidualsJobServerTests()
    {
        _storage = new FileJobStorage(new FileStorageOptions { Directory = _directory }, null, _clock);
        _probe = new RenewalProbeStorage(_storage);
        _container.AddSingleton(_bodies);
        _container.AddJobs().UseStorage(_probe).AddJob<BlockingJob>().AddJob<CountingJob>();
        _registry = _container.GetRequiredService<JobRegistry>();
        _client = new JobClient(_probe, _options, null, _registry);
    }

    public void Dispose()
    {
        _bodies.Release.TrySetResult();
        _fetchRelease.Set();
        foreach (var server in _servers)
        {
            try
            {
                server.StopAsync().Wait(TimeSpan.FromSeconds(5));
            }
            catch { }
        }

        _storage.Dispose();
        try
        {
            Directory.Delete(_directory, true);
        }
        catch { }
    }

    public sealed class Bodies
    {
        private int _blocked;
        private int _runs;

        public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Blocked => Volatile.Read(ref _blocked);
        public int Runs => Volatile.Read(ref _runs);

        public void Block() => Interlocked.Increment(ref _blocked);

        public void Run() => Interlocked.Increment(ref _runs);
    }

    public sealed class BlockingJob(Bodies bodies) : IJob
    {
        public async Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            bodies.Block();
            await bodies.Release.Task;
        }
    }

    public sealed class CountingJob(Bodies bodies) : IJob
    {
        public Task ExecuteAsync(JobContext context, CancellationToken cancellationToken = default)
        {
            bodies.Run();
            return Task.CompletedTask;
        }
    }

    private sealed class FailingOnceScopeFactory(IServiceScopeFactory inner) : IServiceScopeFactory
    {
        private int _failed;

        public IServiceScope CreateScope()
        {
            if (Interlocked.Exchange(ref _failed, 1) == 0)
                throw new InvalidOperationException("The scope factory failed.");
            return inner.CreateScope();
        }
    }

    private JobServer Server()
    {
        var server = new JobServer(_probe, _container, _options, _logger, null, _registry, _clock);
        _servers.Add(server);
        return server;
    }

    private string StartLine => $"Job server started with {_options.WorkerCount} workers (server: {_options.ServerName})";

    private static async Task WaitUntilAsync(Func<bool> condition, string what)
    {
        var waited = Stopwatch.StartNew();
        while (!condition())
        {
            if (waited.Elapsed > M2ReviewResidualsSupport.Bound)
                throw new TimeoutException($"Timed out waiting for {what}.");
            await Task.Delay(1);
        }
    }

    private Task WaitForArmedAsync(int count) => WaitUntilAsync(() => _clock.Armed >= count, $"{count} armed timers");

    private async Task AssertNoRunFor(TimeSpan span, int expectedRuns)
    {
        await Task.Delay(span);
        Assert.Equal(expectedRuns, _bodies.Runs);
    }

    [Fact]
    public async Task a11_a_stop_during_a_start_waits_for_it_then_stops_the_server_it_started()
    {
        var server = Server();
        var stop = new StopCall();
        var completedInsideStart = false;
        server.StartingForTest = () =>
        {
            var thread = new Thread(() => stop.Task = server.StopAsync()) { IsBackground = true };
            stop.Thread = thread;
            thread.Start();
            var waited = Stopwatch.StartNew();
            while (
                waited.Elapsed < TimeSpan.FromSeconds(1)
                && stop.Task is not { IsCompleted: true }
                && (thread.ThreadState & System.Threading.ThreadState.WaitSleepJoin) == 0
            )
            {
                Thread.Sleep(1);
            }

            completedInsideStart = stop.Task is { IsCompleted: true };
        };

        await server.StartAsync();

        Assert.False(completedInsideStart);
        Assert.True(stop.Thread!.Join(M2ReviewResidualsSupport.Bound));
        var stopTask = stop.Task;
        Assert.NotNull(stopTask);
        await stopTask.WaitAsync(M2ReviewResidualsSupport.Bound);
        Assert.True(stopTask.IsCompletedSuccessfully);
        Assert.False(server.IsRunning);
    }

    private sealed class StopCall
    {
        private volatile Task? _task;

        public Thread? Thread { get; set; }

        public Task? Task
        {
            get => _task;
            set => _task = value;
        }
    }

    [Theory]
    [InlineData("registry")]
    [InlineData("log")]
    public async Task a12_a_start_that_throws_leaves_the_server_unpublished_and_a_later_start_runs_a_job_once(string failure)
    {
        JobServer server;
        if (failure == "registry")
        {
            server = new JobServer(_probe, new FailingOnceScopeFactory(_container), _options, _logger);
            _servers.Add(server);
        }
        else
        {
            server = Server();
            _logger.ThrowOnce = StartLine;
        }

        await Assert.ThrowsAsync<InvalidOperationException>(async () => await server.StartAsync());

        Assert.False(server.IsRunning);
        Assert.True(server.StopAsync().IsCompleted);
        await _client.EnqueueAsync<CountingJob>();
        await AssertNoRunFor(TimeSpan.FromMilliseconds(300), 0);

        await server.StartAsync();
        await WaitUntilAsync(() => _bodies.Runs >= 1, "the job to run");
        await AssertNoRunFor(TimeSpan.FromMilliseconds(200), 1);
        Assert.True(server.IsRunning);
    }

    [Fact]
    public async Task a13_a_second_start_on_a_running_server_is_a_completed_no_op_and_a_job_runs_once()
    {
        var server = Server();
        await server.StartAsync();

        var second = server.StartAsync();

        Assert.True(second.IsCompletedSuccessfully);
        Assert.Single(_logger.Entries, entry => entry.Message == StartLine);
        await _client.EnqueueAsync<CountingJob>();
        await WaitUntilAsync(() => _bodies.Runs >= 1, "the job to run");
        await AssertNoRunFor(TimeSpan.FromMilliseconds(200), 1);
    }

    // The control half: a 1 ms interval reaches the store, so the Infinite run's zero calls mean something.
    [Fact]
    public async Task a14_maintenance_with_infinite_intervals_calls_no_store_method_while_a_1ms_control_does()
    {
        var control = new RenewalProbeStorage(_storage);
        var controlOptions = new JobsOptions
        {
            MaintenanceInterval = TimeSpan.FromMilliseconds(1),
            AbandonedJobSweepInterval = TimeSpan.FromMilliseconds(1),
        };
        var controlTask = new MaintenanceTask(control, controlOptions, _logger);
        using (var controlCts = new CancellationTokenSource())
        {
            controlTask.Start(controlCts.Token);
            await WaitUntilAsync(() => control.Calls > 0, "the control to call the store");
            await controlCts.CancelAsync();
            await controlTask.WaitAsync().WaitAsync(M2ReviewResidualsSupport.Bound);
        }

        Assert.True(control.Calls > 0);

        var probe = new RenewalProbeStorage(_storage);
        var infinite = new JobsOptions
        {
            MaintenanceInterval = Timeout.InfiniteTimeSpan,
            AbandonedJobSweepInterval = Timeout.InfiniteTimeSpan,
        };
        var task = new MaintenanceTask(probe, infinite, _logger);
        using var cts = new CancellationTokenSource();

        task.Start(cts.Token);
        await Task.Delay(200);
        await cts.CancelAsync();
        await task.WaitAsync().WaitAsync(M2ReviewResidualsSupport.Bound);

        Assert.Equal(0, probe.Calls);
    }

    [Theory]
    [InlineData("Dispose")]
    [InlineData("DisposeAsync")]
    public async Task a16_a_start_during_a_disposal_throws_and_a_second_disposal_waits_for_the_stop(string variant)
    {
        var server = Server();
        await server.StartAsync();
        await _client.EnqueueAsync<BlockingJob>();
        await WaitUntilAsync(() => _bodies.Blocked >= 1, "the body to start");
        await WaitForArmedAsync(1);

        var first = DisposeCall(server, variant);
        await WaitForArmedAsync(2);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await server.StartAsync());
        var second = DisposeCall(server, variant);
        await Task.Delay(100);

        Assert.False(first.IsCompleted);
        Assert.False(second.IsCompleted);
        _clock.Advance(TimeSpan.FromSeconds(30));
        await first.WaitAsync(M2ReviewResidualsSupport.Bound);
        await second.WaitAsync(M2ReviewResidualsSupport.Bound);
        Assert.False(server.IsRunning);
        await Assert.ThrowsAsync<ObjectDisposedException>(async () => await server.StartAsync());
        Assert.False(server.IsRunning);
    }

    private static Task DisposeCall(JobServer server, string variant) =>
        variant == "Dispose" ? Task.Run(server.Dispose) : server.DisposeAsync().AsTask();

    [Fact]
    public async Task a17_a_fetch_that_blocks_its_thread_neither_holds_the_start_nor_blocks_the_stop()
    {
        _probe.OnFetch = () =>
        {
            Interlocked.Increment(ref _fetchCalls);
            _fetchRelease.Wait();
        };
        var server = Server();
        try
        {
            var bound = TimeSpan.FromSeconds(10);
            await Task.Run(() => server.StartAsync()).WaitAsync(bound);
            Assert.False(_fetchRelease.IsSet);
            await WaitUntilAsync(() => Volatile.Read(ref _fetchCalls) >= 1, "a worker to block in a fetch");

            var stop = await Task
                .Factory.StartNew(
                    () => server.StopAsync(),
                    CancellationToken.None,
                    TaskCreationOptions.None,
                    TaskScheduler.Default
                )
                .WaitAsync(bound);

            Assert.False(_fetchRelease.IsSet);
            Assert.False(stop.IsCompleted);
            _fetchRelease.Set();
            await stop.WaitAsync(M2ReviewResidualsSupport.Bound);
            Assert.True(stop.IsCompletedSuccessfully);
            Assert.False(server.IsRunning);
        }
        finally
        {
            _fetchRelease.Set();
        }
    }
}

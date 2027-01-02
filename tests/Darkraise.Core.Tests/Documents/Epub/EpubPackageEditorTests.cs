using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Darkraise.Documents.Epub;
using Darkraise.Documents.Epub.Validation;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubPackageEditorTests : IDisposable
{
    private readonly string _temporaryDirectory = Path.Combine(Path.GetTempPath(), $"darkraise-epub-editor-{Guid.NewGuid():N}");
    private readonly EpubPackageEditor _editor = new();
    private readonly EpubPackageProbe _probe = new();
    private readonly string _output;

    public EpubPackageEditorTests()
    {
        Directory.CreateDirectory(_temporaryDirectory);
        _output = Path.Combine(_temporaryDirectory, "output.epub");
    }

    [Fact]
    public async Task WriteMetadataAsync_updates_only_the_requested_opf_metadata()
    {
        var source = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "source.epub", title: "Before", subjects: ["Old"]);
        await EpubFixture.AddEntryAsync(source, "OPS/chapter.xhtml", "<p>unchanged</p>");
        await EpubFixture.AddEntryAsync(source, "OPS/cover.jpg", [0, 1, 2, 3, 255]);
        var sourceHash = await HashAsync(source);

        await _editor.EditAsync(source, _output, Patch(title: "After", subjects: ["New"]), Modified, CancellationToken.None);

        var result = await _probe.ProbeAsync(_output, CancellationToken.None);
        Assert.Equal("After", result.Metadata.Title);
        Assert.Equal(["New"], result.Metadata.Subjects);
        Assert.Equal("Author One", Assert.Single(result.Metadata.Creators));
        Assert.Equal("en", Assert.Single(result.Metadata.Languages));
        Assert.Equal(sourceHash, await HashAsync(source));
        Assert.Equal(await ReadEntryAsync(source, "OPS/chapter.xhtml"), await ReadEntryAsync(_output, "OPS/chapter.xhtml"));
        Assert.Equal(await ReadEntryAsync(source, "OPS/cover.jpg"), await ReadEntryAsync(_output, "OPS/cover.jpg"));
        await using var outputStream = File.OpenRead(_output);
        using var outputArchive = new ZipArchive(outputStream, ZipArchiveMode.Read, leaveOpen: false);
        var mimetype = outputArchive.Entries[0];
        Assert.Equal("mimetype", mimetype.FullName);
        Assert.Equal(mimetype.Length, mimetype.CompressedLength);
        Assert.Equal("application/epub+zip", Encoding.UTF8.GetString(await ReadEntryAsync(_output, "mimetype")));
    }

    [Fact]
    public async Task WriteMetadataAsync_updates_a_single_entry_wrapped_epub()
    {
        var source = await EpubFixture.WriteWrappedAsync(_temporaryDirectory, "wrapper.zip", "Before", ["Old"]);
        var sourceHash = await HashAsync(source);

        await _editor.EditAsync(source, _output, Patch(languages: ["fr"]), Modified, CancellationToken.None);

        await using var outputStream = File.OpenRead(_output);
        using var outputArchive = new ZipArchive(outputStream, ZipArchiveMode.Read, leaveOpen: false);
        Assert.Single(outputArchive.Entries, entry => !string.IsNullOrEmpty(entry.Name));
        Assert.Equal("book.epub", Assert.Single(outputArchive.Entries).FullName);
        Assert.Equal("fr", Assert.Single((await _probe.ProbeAsync(_output, CancellationToken.None)).Metadata.Languages));
        Assert.Equal(sourceHash, await HashAsync(source));
    }

    [Fact]
    public async Task WriteMetadataAsync_replaces_specified_values_and_clears_empty_repeatable_values()
    {
        var source = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "all-fields.epub", "Before", ["Old"]);
        var patch = new EpubPackageMetadataPatch(
            EpubPatchValue<string>.Replace("After"),
            EpubPatchValue<IReadOnlyList<string>>.Replace(["Author Two", "Author Three"]),
            EpubPatchValue<IReadOnlyList<string>>.Replace(["fr", "de"]),
            EpubPatchValue<IReadOnlyList<string>>.Replace([])
        );

        await _editor.EditAsync(source, _output, patch, Modified, CancellationToken.None);

        var result = await _probe.ProbeAsync(_output, CancellationToken.None);
        Assert.Equal("After", result.Metadata.Title);
        Assert.Equal(["Author Two", "Author Three"], result.Metadata.Creators);
        Assert.Equal(["fr", "de"], result.Metadata.Languages);
        Assert.Empty(result.Metadata.Subjects);
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_a_multi_entry_wrapper_without_writing_an_output()
    {
        var source = await EpubFixture.WriteMultiEntryWrapperAsync(_temporaryDirectory, "multi-wrapper.zip");

        await AssertFailureLeavesSourceAndNoOutputAsync(_editor, source, CancellationToken.None);
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_a_multi_entry_wrapper_when_the_configured_entry_limit_is_higher()
    {
        var source = await EpubFixture.WriteMultiEntryWrapperAsync(_temporaryDirectory, "configured-multi-wrapper.zip");
        var editor = new EpubPackageEditor(new EpubPackageProbeOptions { MaximumWrapperEntryCount = 2 });

        await AssertFailureLeavesSourceAndNoOutputAsync(editor, source, CancellationToken.None);
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_an_oversize_wrapper_without_writing_an_output()
    {
        var source = await EpubFixture.WriteWrappedAsync(_temporaryDirectory, "oversize-wrapper.zip", "Before", ["Old"]);
        var editor = new EpubPackageEditor(new EpubPackageProbeOptions { MaximumWrapperUncompressedBytes = 1 });

        await AssertFailureLeavesSourceAndNoOutputAsync(editor, source, CancellationToken.None);
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_a_compressed_entry_that_expands_past_the_editor_limit()
    {
        var source = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "compressed-bomb.epub", "Before", ["Old"]);
        await EpubFixture.AddEntryAsync(
            source,
            "OPS/bomb.bin",
            Enumerable.Repeat((byte)'A', 8192).ToArray(),
            CompressionLevel.Optimal
        );
        var editor = new EpubPackageEditor(
            new EpubPackageProbeOptions
            {
                MaximumArchiveEntryUncompressedBytes = 1024,
                MaximumArchiveUncompressedBytes = 1024 * 1024,
            }
        );

        await AssertFailureLeavesSourceAndNoOutputAsync(editor, source, CancellationToken.None);
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_transformed_aggregate_output_past_the_editor_limit()
    {
        var source = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "aggregate-limit.epub", "Before", ["Old"]);
        await EpubFixture.AddEntryAsync(source, "OPS/one.bin", new byte[1500]);
        await EpubFixture.AddEntryAsync(source, "OPS/two.bin", new byte[1500]);
        var editor = new EpubPackageEditor(
            new EpubPackageProbeOptions { MaximumArchiveEntryUncompressedBytes = 4096, MaximumArchiveUncompressedBytes = 3000 }
        );

        await AssertFailureLeavesSourceAndNoOutputAsync(editor, source, CancellationToken.None);
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_a_malformed_zip_without_writing_an_output()
    {
        var source = await EpubFixture.WriteNonZipAsync(_temporaryDirectory, "not-a-zip.epub");

        await AssertFailureLeavesSourceAndNoOutputAsync(_editor, source, CancellationToken.None);
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_a_missing_container_without_writing_an_output()
    {
        var source = await EpubFixture.WriteArchiveWithoutContainerAsync(_temporaryDirectory, "missing-container.epub");

        await AssertFailureLeavesSourceAndNoOutputAsync(_editor, source, CancellationToken.None);
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_a_missing_opf_without_writing_an_output()
    {
        var source = await EpubFixture.WriteArchiveWithMissingOpfAsync(_temporaryDirectory, "missing-opf.epub");

        await AssertFailureLeavesSourceAndNoOutputAsync(_editor, source, CancellationToken.None);
    }

    [Fact]
    public async Task WriteMetadataAsync_honors_cancellation_without_writing_an_output()
    {
        var source = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "cancelled.epub", "Before", ["Old"]);
        var sourceHash = await HashAsync(source);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _editor.EditAsync(source, _output, Patch(title: "After"), Modified, new CancellationToken(canceled: true))
        );

        Assert.False(File.Exists(_output));
        Assert.Equal(sourceHash, await HashAsync(source));
    }

    [Fact]
    public async Task EditCreator_KeepsIdAndRefines()
    {
        var source = await EpubFixture.WriteOpfAsync(
            _temporaryDirectory,
            "creator.epub",
            Epub3Opf(
                """
                <dc:creator id="c1">Author One</dc:creator>
                <meta refines="#c1" property="role" scheme="marc:relators">aut</meta>
                """
            )
        );

        await _editor.EditAsync(source, _output, Patch(creators: ["Author Two"]), Modified, CancellationToken.None);

        var metadata = await ReadMetadataAsync(_output);
        var creator = Assert.Single(metadata.Elements(Dc + "creator"));
        Assert.Equal("Author Two", creator.Value);
        Assert.Equal("c1", (string?)creator.Attribute("id"));
        var role = Assert.Single(metadata.Elements(Opf + "meta"), meta => (string?)meta.Attribute("refines") == "#c1");
        Assert.Equal("role", (string?)role.Attribute("property"));
        Assert.Equal("aut", role.Value);
    }

    [Fact]
    public async Task RemovedTarget_DropsRefinement()
    {
        var source = await EpubFixture.WriteOpfAsync(
            _temporaryDirectory,
            "two-creators.epub",
            Epub3Opf(
                """
                <dc:creator id="c1">Author One</dc:creator>
                <meta refines="#c1" property="role" scheme="marc:relators">aut</meta>
                <dc:creator id="c2">Author Two</dc:creator>
                <meta refines="#c2" property="role" scheme="marc:relators">ill</meta>
                <meta refines="#c2" property="file-as">Two, Author</meta>
                """
            )
        );

        await _editor.EditAsync(source, _output, Patch(creators: ["Author One"]), Modified, CancellationToken.None);

        var metadata = await ReadMetadataAsync(_output);
        Assert.Equal(["c1"], metadata.Elements(Dc + "creator").Select(creator => (string?)creator.Attribute("id")));
        var refined = metadata.Elements().Select(element => (string?)element.Attribute("refines")).OfType<string>().ToList();
        Assert.Equal(["#c1"], refined);
    }

    [Theory]
    [InlineData("Ann|Cid", "c1:Ann c3:Cid", "#c1=aut #c3=ill")]
    [InlineData("Cid|Ann|Bob", "c3:Cid c1:Ann c2:Bob", "#c1=aut #c2=trl #c3=ill")]
    [InlineData("Ann|Robert|Cid", "c1:Ann c2:Robert c3:Cid", "#c1=aut #c2=trl #c3=ill")]
    [InlineData("New|Ann|Bob|Cid", ":New c1:Ann c2:Bob c3:Cid", "#c1=aut #c2=trl #c3=ill")]
    public void EditedCreators_KeepTheirOwnRefinements(string creators, string expected, string roles)
    {
        var opf = XDocument.Parse(
            Epub3Opf(
                """
                <dc:creator id="c1">Ann</dc:creator>
                <dc:creator id="c2">Bob</dc:creator>
                <dc:creator id="c3">Cid</dc:creator>
                <meta refines="#c1" property="role">aut</meta>
                <meta refines="#c2" property="role">trl</meta>
                <meta refines="#c3" property="role">ill</meta>
                """
            )
        );

        EpubPackageEditor.ApplyToOpf(opf, Patch(creators: creators.Split('|')), Modified);

        var metadata = opf.Root!.Element(Opf + "metadata")!;
        Assert.Equal(
            expected,
            string.Join(
                ' ',
                metadata.Elements(Dc + "creator").Select(creator => $"{(string?)creator.Attribute("id")}:{creator.Value}")
            )
        );
        Assert.Equal(
            roles,
            string.Join(
                ' ',
                metadata
                    .Elements(Opf + "meta")
                    .Where(meta => (string?)meta.Attribute("property") == "role")
                    .Select(meta => $"{(string?)meta.Attribute("refines")}={meta.Value}")
            )
        );
    }

    [Fact]
    public async Task OebDoctype_IsEdited()
    {
        var source = await EpubFixture.WriteOpfAsync(
            _temporaryDirectory,
            "doctype.epub",
            Epub3Opf(string.Empty).Replace("<package ", OebDoctype + "<package ", StringComparison.Ordinal)
        );

        await _editor.EditAsync(source, _output, Patch(title: "After"), Modified, CancellationToken.None);

        Assert.Equal("After", Assert.Single((await ReadMetadataAsync(_output)).Elements(Dc + "title")).Value);
        Assert.Equal("After", (await _probe.ProbeAsync(_output, CancellationToken.None)).Metadata.Title);
    }

    [Fact]
    public async Task Epub2FileAs_Survives()
    {
        var source = await EpubFixture.WriteOpfAsync(
            _temporaryDirectory,
            "file-as.epub",
            """
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="2.0" unique-identifier="book-id">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/" xmlns:opf="http://www.idpf.org/2007/opf">
                <dc:title>Before</dc:title>
                <dc:creator opf:file-as="One, Author" opf:role="aut">Author One</dc:creator>
                <dc:language>en</dc:language>
                <dc:identifier id="book-id">urn:test:1</dc:identifier>
              </metadata>
              <manifest><item id="chapter" href="chapter.xhtml" media-type="application/xhtml+xml" /></manifest>
              <spine><itemref idref="chapter" /></spine>
            </package>
            """
        );

        await _editor.EditAsync(source, _output, Patch(title: "After"), Modified, CancellationToken.None);

        var metadata = await ReadMetadataAsync(_output);
        Assert.Equal("After", Assert.Single(metadata.Elements(Dc + "title")).Value);
        var creator = Assert.Single(metadata.Elements(Dc + "creator"));
        Assert.Equal("One, Author", (string?)creator.Attribute(Opf + "file-as"));
        Assert.Equal("aut", (string?)creator.Attribute(Opf + "role"));
        Assert.DoesNotContain(metadata.Elements(Opf + "meta"), meta => (string?)meta.Attribute("property") == "dcterms:modified");
    }

    [Theory]
    [InlineData("dc:title")]
    [InlineData("dc:language")]
    public async Task RemovingLastTitleOrLanguage_Refused(string element)
    {
        var source = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "required.epub", "Before", ["Old"]);
        var sourceHash = await HashAsync(source);
        var patch = element == "dc:title" ? Patch() with { Title = EpubPatchValue<string>.Replace(null) } : Patch(languages: []);

        var exception = await Assert.ThrowsAsync<EpubException>(() =>
            _editor.EditAsync(source, _output, patch, Modified, CancellationToken.None)
        );

        Assert.Contains(element, exception.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(_output));
        Assert.Equal(sourceHash, await HashAsync(source));
    }

    [Fact]
    public async Task Epub3Modified_IsWholeSecondsUtc()
    {
        var source = await EpubFixture.WriteOpfAsync(
            _temporaryDirectory,
            "modified.epub",
            Epub3Opf("""<meta property="dcterms:modified">2020-01-01T00:00:00Z</meta>""")
        );
        var modified = new DateTimeOffset(2026, 12, 3, 11, 15, 30, 789, TimeSpan.FromHours(1));

        await _editor.EditAsync(source, _output, Patch(), modified, CancellationToken.None);

        var metadata = await ReadMetadataAsync(_output);
        var stamp = Assert.Single(
            metadata.Elements(Opf + "meta"),
            meta => (string?)meta.Attribute("property") == "dcterms:modified"
        );
        Assert.Equal("2026-12-03T10:15:30Z", stamp.Value);
        Assert.Equal(
            new DateTimeOffset(2026, 12, 3, 10, 15, 30, TimeSpan.Zero),
            (await _probe.ProbeAsync(_output, CancellationToken.None)).Metadata.ModifiedUtc
        );
    }

    [Fact]
    public void ApplyToOpf_edits_a_parsed_package_document_in_place()
    {
        var opf = XDocument.Parse(Epub3Opf(string.Empty), LoadOptions.PreserveWhitespace);

        EpubPackageEditor.ApplyToOpf(opf, Patch(title: "After", subjects: ["New"]), Modified);

        var metadata = opf.Root!.Element(Opf + "metadata")!;
        Assert.Equal("After", Assert.Single(metadata.Elements(Dc + "title")).Value);
        Assert.Equal("New", Assert.Single(metadata.Elements(Dc + "subject")).Value);
        Assert.Equal("en", Assert.Single(metadata.Elements(Dc + "language")).Value);
        Assert.Equal(
            "2026-12-03T10:15:30Z",
            Assert
                .Single(metadata.Elements(Opf + "meta"), meta => (string?)meta.Attribute("property") == "dcterms:modified")
                .Value
        );
    }

    [Fact]
    public void ApplyToOpf_refuses_to_remove_the_last_title()
    {
        var opf = XDocument.Parse(Epub3Opf(string.Empty));

        var refused = Assert.Throws<EpubException>(() => EpubPackageEditor.ApplyToOpf(opf, Patch(title: " "), Modified));

        Assert.Contains("dc:title", refused.Message);
        Assert.Equal("Before", opf.Root!.Element(Opf + "metadata")!.Element(Dc + "title")!.Value);
    }

    public void Dispose()
    {
        Directory.Delete(_temporaryDirectory, recursive: true);
    }

    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Opf = "http://www.idpf.org/2007/opf";
    private const string OebDoctype =
        "<!DOCTYPE package PUBLIC \"+//ISBN 0-9673008-1-9//DTD OEB 1.2 Package//EN\" \"http://openebook.org/dtds/oeb-1.2/oebpkg12.dtd\">";
    private static readonly DateTimeOffset Modified = new(2026, 12, 3, 10, 15, 30, TimeSpan.Zero);

    private static string Epub3Opf(string metadata) =>
        $"""
            <?xml version="1.0" encoding="UTF-8"?>
            <package xmlns="http://www.idpf.org/2007/opf" version="3.0" unique-identifier="book-id">
              <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                <dc:identifier id="book-id">urn:test:1</dc:identifier>
                <dc:title>Before</dc:title>
                <dc:language>en</dc:language>
                {metadata}
              </metadata>
              <manifest><item id="chapter" href="chapter.xhtml" media-type="application/xhtml+xml" /></manifest>
              <spine><itemref idref="chapter" /></spine>
            </package>
            """;

    private static async Task<XElement> ReadMetadataAsync(string path)
    {
        using var opf = new MemoryStream(await ReadEntryAsync(path, "OPS/package.opf"));
        using var reader = System.Xml.XmlReader.Create(
            opf,
            new System.Xml.XmlReaderSettings { DtdProcessing = System.Xml.DtdProcessing.Ignore }
        );
        return XDocument.Load(reader).Root!.Element(Opf + "metadata")!;
    }

    private static EpubPackageMetadataPatch Patch(
        string? title = null,
        IReadOnlyList<string>? subjects = null,
        IReadOnlyList<string>? languages = null,
        IReadOnlyList<string>? creators = null
    ) =>
        new(
            title == null ? EpubPatchValue<string>.Unspecified() : EpubPatchValue<string>.Replace(title),
            creators == null
                ? EpubPatchValue<IReadOnlyList<string>>.Unspecified()
                : EpubPatchValue<IReadOnlyList<string>>.Replace(creators),
            languages == null
                ? EpubPatchValue<IReadOnlyList<string>>.Unspecified()
                : EpubPatchValue<IReadOnlyList<string>>.Replace(languages),
            subjects == null
                ? EpubPatchValue<IReadOnlyList<string>>.Unspecified()
                : EpubPatchValue<IReadOnlyList<string>>.Replace(subjects)
        );

    private static async Task<string> HashAsync(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }

    private static async Task<byte[]> ReadEntryAsync(string path, string entryPath)
    {
        await using var stream = File.OpenRead(path);
        using var archive = new ZipArchive(stream, ZipArchiveMode.Read, leaveOpen: false);
        var entry = archive.GetEntry(entryPath)!;
        await using var entryStream = entry.Open();
        using var result = new MemoryStream();
        await entryStream.CopyToAsync(result);
        return result.ToArray();
    }

    private async Task AssertFailureLeavesSourceAndNoOutputAsync(
        EpubPackageEditor editor,
        string source,
        CancellationToken cancellationToken
    )
    {
        var sourceHash = await HashAsync(source);

        await Assert.ThrowsAnyAsync<Exception>(() =>
            editor.EditAsync(source, _output, Patch(title: "After"), Modified, cancellationToken)
        );

        Assert.False(File.Exists(_output));
        Assert.Equal(sourceHash, await HashAsync(source));
    }

    [Fact]
    public async Task The_sample_of_the_README_changes_a_word_in_the_text_of_a_book()
    {
        string source = Path.Combine(_temporaryDirectory, "book.epub"),
            target = _output;
        var writer = new EpubWriter();
        writer.SetTitle("A book");
        writer.AddAuthor("Someone");
        writer.AddLanguage("en");
        writer.AddChapter(
            "One",
            """<html xmlns="http://www.w3.org/1999/xhtml"><head><title>T</title></head><body><p>A gr<i>ey</i> cat.</p></body></html>"""
        );
        using (FileStream file = File.Create(source))
            writer.Write(file);

        // README:begin
        var documents = new Dictionary<string, byte[]>();
        using (EpubPackage book = EpubPackage.Open(source))
        {
            foreach (string path in book.Spine.Select(item => item.AbsolutePath).Distinct())
            {
                EpubTextMap map = EpubTextMap.Read(book.ReadItem(path));
                var edits = new List<EpubTextEdit>();
                for (int i = 0; i < map.Passages.Count; i++)
                {
                    int place = map.Passages[i].Text.IndexOf("grey", StringComparison.Ordinal);
                    if (place >= 0)
                        edits.Add(new EpubTextEdit(i, place, "grey".Length, "gray"));
                }

                if (edits.Count > 0)
                    documents[path] = map.Apply(edits);
            }
        }

        OperationResult<EpubPackageEditResult> written = await new EpubPackageEditor().ReplaceDocumentsAsync(
            source,
            target,
            documents
        );
        // README:end

        Assert.True(written.Success, written.Message);
        byte[] document = Assert.Single(documents).Value;
        Assert.Equal("A gray cat.", EpubTextMap.Read(document).Passages[^1].Text);
        Assert.Equal(document, ReadAll(target)[documents.Keys.Single()]);
        Assert.Contains(
            Assert.Single(
                RepositoryFiles.Blocks(
                    "tests/Darkraise.Core.Tests/Documents/Epub/EpubPackageEditorTests.cs",
                    "// README:begin",
                    "// README:end"
                )
            ),
            RepositoryFiles.Blocks("src/Darkraise/Documents/README.md", "```csharp", "```")
        );
    }

    [Fact]
    public async Task ReplaceDocumentsAsync_changes_the_documents_and_no_other_byte()
    {
        string source = Path.Combine(_temporaryDirectory, "book.epub");
        var writer = new EpubWriter();
        writer.SetTitle("A book");
        writer.AddAuthor("Someone");
        writer.AddLanguage("en");
        writer.AddChapter("One", Page("<p>He <i>go</i> home &amp; sleeps.</p>"));
        writer.AddChapter("Two", Page("<p>All is well.</p>"));
        using (FileStream file = File.Create(source))
            writer.Write(file);
        string path;
        byte[] changed;
        using (EpubPackage book = EpubPackage.Open(source))
        {
            path = book.ReadingOrder.First(item => book.ReadText(item.AbsolutePath).Contains("He <i>")).AbsolutePath;
            EpubTextMap map = EpubTextMap.Read(book.ReadItem(path));
            changed = map.Apply([new(0, 3, 2, "goes")]);
        }

        OperationResult<EpubPackageEditResult> result = await _editor.ReplaceDocumentsAsync(
            source,
            _output,
            new Dictionary<string, byte[]> { [path] = changed }
        );

        Assert.True(result.Success, result.Message);
        Dictionary<string, byte[]> before = ReadAll(source),
            after = ReadAll(_output);
        Assert.Equal(before.Keys, after.Keys);
        Assert.All(before.Keys, name => Assert.Equal(name == path ? changed : before[name], after[name]));
        Assert.Contains("He <i>goes</i> home &amp; sleeps.", Encoding.UTF8.GetString(after[path]));
        Assert.Equal(
            EpubValidator.Validate(source).Findings.Select(finding => finding.ToString()),
            EpubValidator.Validate(_output).Findings.Select(finding => finding.ToString())
        );

        static string Page(string body) =>
            $"""<html xmlns="http://www.w3.org/1999/xhtml"><head><title>T</title></head><body>{body}</body></html>""";
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ReplaceDocumentsAsync_takes_a_path_as_it_is(bool hasOther)
    {
        string source = Path.Combine(_temporaryDirectory, "book.epub");
        await File.WriteAllBytesAsync(
            source,
            EpubPackageFixture.Create(archive =>
            {
                EpubPackageFixture.Write(archive, "OEBPS/a%2541.xhtml", [1]);
                if (hasOther)
                    EpubPackageFixture.Write(archive, "OEBPS/aA.xhtml", [2]);
            })
        );

        OperationResult<EpubPackageEditResult> result = await _editor.ReplaceDocumentsAsync(
            source,
            _output,
            new Dictionary<string, byte[]> { ["OEBPS/a%41.xhtml"] = [3] }
        );

        Assert.True(result.Success, result.Message);
        Dictionary<string, byte[]> after = ReadAll(_output);
        Assert.Equal([3], after["OEBPS/a%2541.xhtml"]);
        if (hasOther)
            Assert.Equal([2], after["OEBPS/aA.xhtml"]);
    }

    [Fact]
    public async Task ReplaceDocumentsAsync_without_documents_copies_the_book()
    {
        string source = Path.Combine(_temporaryDirectory, "book.epub");
        await File.WriteAllBytesAsync(source, EpubPackageFixture.Create());

        OperationResult<EpubPackageEditResult> result = await _editor.ReplaceDocumentsAsync(
            source,
            _output,
            new Dictionary<string, byte[]>()
        );

        Assert.True(result.Success);
        Assert.Equal(ReadAll(source), ReadAll(_output));
    }

    [Fact]
    public async Task ReplaceDocumentsAsync_reaches_into_a_wrapped_epub()
    {
        string source = Path.Combine(_temporaryDirectory, "wrapper.zip");
        using (ZipArchive wrapper = ZipFile.Open(source, ZipArchiveMode.Create))
            EpubPackageFixture.Write(wrapper, "book.epub", EpubPackageFixture.Create());

        OperationResult<EpubPackageEditResult> result = await _editor.ReplaceDocumentsAsync(
            source,
            _output,
            new Dictionary<string, byte[]> { ["OEBPS/chapter.xhtml"] = [1, 2] }
        );

        Assert.Equal(EpubPackageKind.WrappedEpub, result.Data!.PackageKind);
        using ZipArchive inner = new(new MemoryStream(ReadAll(_output)["book.epub"]));
        Assert.Equal([1, 2], ReadAll(inner)["OEBPS/chapter.xhtml"]);
    }

    [Theory]
    [InlineData("OEBPS/other.xhtml", "", "", "no file 'OEBPS/other.xhtml'")]
    [InlineData("OEBPS/chapter.xhtml", "http://www.w3.org/2001/04/xmlenc#aes128-cbc", "OEBPS/chapter.xhtml", "protected by")]
    [InlineData("OEBPS/chapter.xhtml", "http://www.w3.org/2001/04/xmlenc#aes128-cbc", "OEBPS/large-image.bin", "protected by")]
    [InlineData("OEBPS/chapter.xhtml", "http://www.idpf.org/2008/embedding", "OEBPS/chapter.xhtml", "is encrypted")]
    [InlineData("OEBPS/chapter.xhtml", "http://www.idpf.org/2008/embedding", "OEBPS/large-image.bin", null)]
    public async Task ReplaceDocumentsAsync_refuses_what_it_cannot_change(
        string path,
        string algorithm,
        string encrypted,
        string? message
    )
    {
        string source = Path.Combine(_temporaryDirectory, "book.epub");
        await File.WriteAllBytesAsync(
            source,
            EpubPackageFixture.Create(archive =>
            {
                if (algorithm.Length > 0)
                    EpubPackageFixture.Write(
                        archive,
                        "META-INF/encryption.xml",
                        EpubPackageFixture.Encrypt(algorithm, encrypted)
                    );
            })
        );

        OperationResult<EpubPackageEditResult> result = await _editor.ReplaceDocumentsAsync(
            source,
            _output,
            new Dictionary<string, byte[]> { [path] = [1] }
        );

        Assert.Equal(message is null, result.Success);
        Assert.Equal(result.Success, File.Exists(_output));
        if (message is not null)
            Assert.Contains(message, result.Message!);
    }

    [Theory]
    [InlineData("OEBPS/my page.xhtml")]
    [InlineData("OEBPS/my%20page.xhtml")]
    public async Task ReplaceDocumentsAsync_refuses_an_encrypted_file_under_both_its_names(string path)
    {
        string source = Path.Combine(_temporaryDirectory, "book.epub");
        await File.WriteAllBytesAsync(
            source,
            EpubPackageFixture.Create(archive =>
            {
                EpubPackageFixture.Write(archive, "OEBPS/my%20page.xhtml", [1]);
                EpubPackageFixture.Write(
                    archive,
                    "META-INF/encryption.xml",
                    EpubPackageFixture.Encrypt("http://www.idpf.org/2008/embedding", "OEBPS/my%20page.xhtml")
                );
            })
        );

        OperationResult<EpubPackageEditResult> result = await _editor.ReplaceDocumentsAsync(
            source,
            _output,
            new Dictionary<string, byte[]> { [path] = [2] }
        );

        Assert.False(result.Success);
        Assert.Contains("is encrypted", result.Message!);
    }

    [Fact]
    public async Task ReplaceDocumentsAsync_keeps_the_limits_of_the_editor()
    {
        string source = Path.Combine(_temporaryDirectory, "book.epub");
        await File.WriteAllBytesAsync(source, EpubPackageFixture.Create());
        var editor = new EpubPackageEditor(new EpubPackageProbeOptions { MaximumArchiveEntryUncompressedBytes = 200_000 });

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            editor.ReplaceDocumentsAsync(
                source,
                _output,
                new Dictionary<string, byte[]> { ["OEBPS/chapter.xhtml"] = new byte[200_001] }
            )
        );

        Assert.False(File.Exists(_output));
    }

    private static Dictionary<string, byte[]> ReadAll(string path)
    {
        using ZipArchive archive = ZipFile.OpenRead(path);
        return ReadAll(archive);
    }

    private static Dictionary<string, byte[]> ReadAll(ZipArchive archive) =>
        archive.Entries.ToDictionary(
            entry => entry.FullName,
            entry =>
            {
                byte[] bytes = new byte[entry.Length];
                using Stream stream = entry.Open();
                stream.ReadExactly(bytes);
                return bytes;
            }
        );

    private static class EpubFixture
    {
        public static async Task<string> WriteEpubAsync(
            string directory,
            string fileName,
            string title,
            IReadOnlyList<string> subjects
        )
        {
            var path = Path.Combine(directory, fileName);
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            WriteEntry(archive, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);
            WriteEntry(
                archive,
                "META-INF/container.xml",
                """
                <?xml version="1.0" encoding="UTF-8"?>
                <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container" version="1.0">
                  <rootfiles>
                    <rootfile full-path="OPS/package.opf" media-type="application/oebps-package+xml" />
                  </rootfiles>
                </container>
                """
            );
            WriteEntry(
                archive,
                "OPS/package.opf",
                $"""
                <?xml version="1.0" encoding="UTF-8"?>
                <package xmlns="http://www.idpf.org/2007/opf" version="2.0" unique-identifier="book-id">
                  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                    <dc:title>{title}</dc:title>
                    <dc:creator>Author One</dc:creator>
                    {string.Concat(subjects.Select(subject => $"<dc:subject>{subject}</dc:subject>"))}
                    <dc:language>en</dc:language>
                    <dc:identifier id="book-id">urn:test:1</dc:identifier>
                  </metadata>
                  <manifest><item id="chapter" href="chapter.xhtml" media-type="application/xhtml+xml" /></manifest>
                  <spine><itemref idref="chapter" /></spine>
                </package>
                """
            );
            return path;
        }

        public static async Task<string> WriteOpfAsync(string directory, string fileName, string opf)
        {
            var path = Path.Combine(directory, fileName);
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            WriteEntry(archive, "mimetype", "application/epub+zip", CompressionLevel.NoCompression);
            WriteEntry(
                archive,
                "META-INF/container.xml",
                """
                <?xml version="1.0" encoding="UTF-8"?>
                <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container" version="1.0">
                  <rootfiles>
                    <rootfile full-path="OPS/package.opf" media-type="application/oebps-package+xml" />
                  </rootfiles>
                </container>
                """
            );
            WriteEntry(archive, "OPS/package.opf", opf);
            return path;
        }

        public static async Task<string> WriteWrappedAsync(
            string directory,
            string fileName,
            string title,
            IReadOnlyList<string> subjects
        )
        {
            var innerPath = await WriteEpubAsync(directory, $"{Guid.NewGuid():N}.epub", title, subjects);
            var wrapperPath = Path.Combine(directory, fileName);
            await using var stream = new FileStream(wrapperPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            archive.CreateEntryFromFile(innerPath, "book.epub", CompressionLevel.NoCompression);
            return wrapperPath;
        }

        public static async Task<string> WriteMultiEntryWrapperAsync(string directory, string fileName)
        {
            var firstPath = await WriteEpubAsync(directory, $"{Guid.NewGuid():N}.epub", "First", ["Old"]);
            var secondPath = await WriteEpubAsync(directory, $"{Guid.NewGuid():N}.epub", "Second", ["Old"]);
            var wrapperPath = Path.Combine(directory, fileName);
            await using var stream = new FileStream(wrapperPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            archive.CreateEntryFromFile(firstPath, "first.epub", CompressionLevel.NoCompression);
            archive.CreateEntryFromFile(secondPath, "second.epub", CompressionLevel.NoCompression);
            return wrapperPath;
        }

        public static async Task<string> WriteArchiveWithoutContainerAsync(string directory, string fileName)
        {
            var path = Path.Combine(directory, fileName);
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            WriteEntry(archive, "OPS/package.opf", "<package />");
            return path;
        }

        public static async Task<string> WriteArchiveWithMissingOpfAsync(string directory, string fileName)
        {
            var path = Path.Combine(directory, fileName);
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            WriteEntry(
                archive,
                "META-INF/container.xml",
                """
                <?xml version="1.0" encoding="UTF-8"?>
                <container xmlns="urn:oasis:names:tc:opendocument:xmlns:container" version="1.0">
                  <rootfiles>
                    <rootfile full-path="OPS/missing.opf" media-type="application/oebps-package+xml" />
                  </rootfiles>
                </container>
                """
            );
            return path;
        }

        public static async Task<string> WriteNonZipAsync(string directory, string fileName)
        {
            var path = Path.Combine(directory, fileName);
            await File.WriteAllTextAsync(path, "not a zip archive", Encoding.UTF8);
            return path;
        }

        public static async Task AddEntryAsync(string path, string entryPath, string content) =>
            await AddEntryAsync(path, entryPath, Encoding.UTF8.GetBytes(content));

        public static async Task AddEntryAsync(
            string path,
            string entryPath,
            byte[] content,
            CompressionLevel compressionLevel = CompressionLevel.NoCompression
        )
        {
            await using var stream = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Update, leaveOpen: false);
            var entry = archive.CreateEntry(entryPath, compressionLevel);
            await using var entryStream = entry.Open();
            await entryStream.WriteAsync(content);
        }

        private static void WriteEntry(
            ZipArchive archive,
            string entryPath,
            string content,
            CompressionLevel compressionLevel = CompressionLevel.Optimal
        ) => WriteEntry(archive, entryPath, Encoding.UTF8.GetBytes(content), compressionLevel);

        private static void WriteEntry(
            ZipArchive archive,
            string entryPath,
            byte[] content,
            CompressionLevel compressionLevel = CompressionLevel.Optimal
        )
        {
            var entry = archive.CreateEntry(entryPath, compressionLevel);
            using var stream = entry.Open();
            stream.Write(content);
        }
    }
}

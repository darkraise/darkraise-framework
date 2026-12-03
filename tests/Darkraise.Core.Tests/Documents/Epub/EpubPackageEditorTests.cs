using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Darkraise.Documents.Epub;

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

        await _editor.WriteMetadataAsync(source, _output, Patch(title: "After", subjects: ["New"]), CancellationToken.None);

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

        await _editor.WriteMetadataAsync(source, _output, Patch(languages: ["fr"]), CancellationToken.None);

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
        var modified = new DateTimeOffset(2025, 2, 3, 4, 5, 6, TimeSpan.FromHours(7));
        var patch = new EpubPackageMetadataPatch(
            EpubPatchValue<string>.Replace("After"),
            EpubPatchValue<IReadOnlyList<string>>.Replace(["Author Two", "Author Three"]),
            EpubPatchValue<IReadOnlyList<string>>.Replace([]),
            EpubPatchValue<IReadOnlyList<string>>.Replace(["New"]),
            EpubPatchValue<DateTimeOffset>.Replace(modified)
        );

        await _editor.WriteMetadataAsync(source, _output, patch, CancellationToken.None);

        var result = await _probe.ProbeAsync(_output, CancellationToken.None);
        Assert.Equal("After", result.Metadata.Title);
        Assert.Equal(["Author Two", "Author Three"], result.Metadata.Creators);
        Assert.Empty(result.Metadata.Languages);
        Assert.Equal(["New"], result.Metadata.Subjects);
        Assert.Contains(
            "property=\"dcterms:modified\">2025-02-02T21:05:06Z",
            Encoding.UTF8.GetString(await ReadEntryAsync(_output, "OPS/package.opf"))
        );
    }

    [Fact]
    public async Task WriteMetadataAsync_rejects_an_unspecified_patch_without_writing_an_output()
    {
        var source = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "unspecified.epub", "Before", ["Old"]);
        var sourceHash = await HashAsync(source);
        var patch = new EpubPackageMetadataPatch(
            EpubPatchValue<string>.Unspecified(),
            EpubPatchValue<IReadOnlyList<string>>.Unspecified(),
            EpubPatchValue<IReadOnlyList<string>>.Unspecified(),
            EpubPatchValue<IReadOnlyList<string>>.Unspecified(),
            EpubPatchValue<DateTimeOffset>.Unspecified()
        );

        await Assert.ThrowsAsync<ArgumentException>(() =>
            _editor.WriteMetadataAsync(source, _output, patch, CancellationToken.None)
        );

        Assert.False(File.Exists(_output));
        Assert.Equal(sourceHash, await HashAsync(source));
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
            _editor.WriteMetadataAsync(source, _output, Patch(title: "After"), new CancellationToken(canceled: true))
        );

        Assert.False(File.Exists(_output));
        Assert.Equal(sourceHash, await HashAsync(source));
    }

    public void Dispose()
    {
        Directory.Delete(_temporaryDirectory, recursive: true);
    }

    private static EpubPackageMetadataPatch Patch(
        string? title = null,
        IReadOnlyList<string>? subjects = null,
        IReadOnlyList<string>? languages = null
    ) =>
        new(
            title == null ? EpubPatchValue<string>.Unspecified() : EpubPatchValue<string>.Replace(title),
            EpubPatchValue<IReadOnlyList<string>>.Unspecified(),
            languages == null
                ? EpubPatchValue<IReadOnlyList<string>>.Unspecified()
                : EpubPatchValue<IReadOnlyList<string>>.Replace(languages),
            subjects == null
                ? EpubPatchValue<IReadOnlyList<string>>.Unspecified()
                : EpubPatchValue<IReadOnlyList<string>>.Replace(subjects),
            EpubPatchValue<DateTimeOffset>.Unspecified()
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
            editor.WriteMetadataAsync(source, _output, Patch(title: "After"), cancellationToken)
        );

        Assert.False(File.Exists(_output));
        Assert.Equal(sourceHash, await HashAsync(source));
    }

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

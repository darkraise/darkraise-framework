using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Epub;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubPackageProbeTests : IDisposable
{
    private readonly string _temporaryDirectory = Path.Combine(Path.GetTempPath(), $"darkraise-epub-probe-{Guid.NewGuid():N}");

    public EpubPackageProbeTests()
    {
        Directory.CreateDirectory(_temporaryDirectory);
    }

    [Fact]
    public async Task ProbeAsync_reads_package_metadata_without_loading_resources()
    {
        var path = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "Direct title");

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageKind.Epub, result.PackageKind);
        Assert.Equal("Direct title", result.Metadata.Title);
        Assert.Equal(["Author One"], result.Metadata.Creators);
        Assert.Equal(["Horror"], result.Metadata.Subjects);
        Assert.Equal(["en"], result.Metadata.Languages);
        Assert.Equal("OPS/package.opf", result.Metadata.OpfPath);
        Assert.Equal(EpubPackageCompatibility.LegacyCompatible, result.Compatibility);
        Assert.Contains(result.StrictFindings, finding => finding.Code == "Epub2NotStrict33");
    }

    [Fact]
    public async Task ProbeAsync_reads_wrapped_epub_without_loading_resources()
    {
        var path = await EpubFixture.WriteWrappedAsync(_temporaryDirectory, "Wrapped title");

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageKind.WrappedEpub, result.PackageKind);
        Assert.Equal("Wrapped title", result.Metadata.Title);
        Assert.DoesNotContain(result.Findings, finding => finding.Code == "ArchiveUnreadable");
    }

    [Fact]
    public async Task ProbeAsync_reports_missing_modified_as_a_strict_epub_three_finding()
    {
        var path = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "Missing modified", packageVersion: "3.0");

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageCompatibility.Compatible, result.Compatibility);
        Assert.Contains(result.StrictFindings, finding => finding.Code == "MissingModifiedMetadata");
    }

    [Fact]
    public async Task ProbeAsync_exposes_the_parsed_epub_three_modified_timestamp()
    {
        var path = await EpubFixture.WriteEpubAsync(
            _temporaryDirectory,
            "Timestamped",
            packageVersion: "3.3",
            modified: "2026-08-26T18:20:30Z"
        );

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(new DateTimeOffset(2026, 8, 26, 18, 20, 30, TimeSpan.Zero), result.Metadata.ModifiedUtc);
        Assert.DoesNotContain(result.StrictFindings, finding => finding.Code == "MissingModifiedMetadata");
    }

    [Fact]
    public async Task ProbeAsync_reads_a_nonstandard_version_in_the_opf_namespace_as_legacy_epub_two()
    {
        var path = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "Version one", packageVersion: "1.0");

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageCompatibility.LegacyCompatible, result.Compatibility);
        Assert.Equal("Version one", result.Metadata.Title);
        Assert.Contains(result.CompatibilityFindings, finding => finding.Code == "LegacyEpub2");
        var finding = Assert.Single(result.StrictFindings, finding => finding.Code == "NonstandardEpubVersion");
        Assert.Contains("1.0", finding.Message);
    }

    [Fact]
    public async Task ProbeAsync_keeps_a_nonstandard_version_outside_the_opf_namespace_unreadable()
    {
        var path = await EpubFixture.WriteEpubAsync(
            _temporaryDirectory,
            "Foreign package",
            packageVersion: "1.0",
            packageNamespace: "urn:example:not-opf"
        );

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageCompatibility.Unreadable, result.Compatibility);
        Assert.Contains(result.Diagnostics, finding => finding.Code == "PackageXmlUnreadable");
    }

    [Fact]
    public async Task ProbeAsync_rejects_wrapper_with_more_than_one_non_directory_entry()
    {
        var path = await EpubFixture.WriteMultiEntryWrapperAsync(_temporaryDirectory);

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageKind.Unknown, result.PackageKind);
        Assert.Equal(EpubPackageCompatibility.Unreadable, result.Compatibility);
        Assert.Contains(result.Diagnostics, finding => finding.Code == "WrapperEntryCountExceeded");
    }

    [Theory]
    [InlineData(1, 3)]
    [InlineData(2, 2)]
    [InlineData(2, 3)]
    public async Task ProbeAsync_reads_the_first_book_of_a_wrapper_with_at_most_the_configured_entries(int books, int limit)
    {
        var path =
            books == 1
                ? await EpubFixture.WriteWrappedAsync(_temporaryDirectory, "First title")
                : await EpubFixture.WriteMultiEntryWrapperAsync(_temporaryDirectory);

        var result = await new EpubPackageProbe(new EpubPackageProbeOptions { MaximumWrapperEntryCount = limit }).ProbeAsync(
            path,
            CancellationToken.None
        );

        Assert.Equal((EpubPackageKind.WrappedEpub, "First title"), (result.PackageKind, result.Metadata.Title));
    }

    [Fact]
    public async Task ProbeAsync_takes_no_memory_for_what_a_wrapper_entry_claims()
    {
        const uint claimed = 3_000_000_000;
        var path = await EpubFixture.WriteWrappedAsync(_temporaryDirectory, "Title");
        var bytes = await File.ReadAllBytesAsync(path);
        var header = bytes.AsSpan().LastIndexOf(new byte[] { 0x50, 0x4B, 0x01, 0x02 });
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(header + 24), claimed);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(22), claimed);
        await File.WriteAllBytesAsync(path, bytes);
        var options = new EpubPackageProbeOptions { MaximumWrapperUncompressedBytes = 4L * 1024 * 1024 * 1024 };

        var result = await new EpubPackageProbe(options).ProbeAsync(path, CancellationToken.None);

        Assert.Equal((EpubPackageKind.WrappedEpub, "Title"), (result.PackageKind, result.Metadata.Title));
        Assert.Null(await new EpubPackageProbe(options).ReadCoverAsync(path, CancellationToken.None));
    }

    [Fact]
    public async Task ProbeAsync_rejects_wrapper_larger_than_the_configured_uncompressed_limit()
    {
        var path = await EpubFixture.WriteWrappedAsync(_temporaryDirectory, "Too large");

        var result = await new EpubPackageProbe(new EpubPackageProbeOptions { MaximumWrapperUncompressedBytes = 1 }).ProbeAsync(
            path,
            CancellationToken.None
        );

        Assert.Equal(EpubPackageKind.Unknown, result.PackageKind);
        Assert.Equal(EpubPackageCompatibility.Unreadable, result.Compatibility);
        Assert.Contains(result.Diagnostics, finding => finding.Code == "WrapperTooLarge");
    }

    [Fact]
    public async Task ProbeAsync_reports_missing_container_as_a_typed_finding()
    {
        var path = await EpubFixture.WriteArchiveWithoutContainerAsync(_temporaryDirectory);

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageCompatibility.Unreadable, result.Compatibility);
        Assert.Contains(result.Findings, finding => finding.Code == "ContainerMissing");
    }

    [Fact]
    public async Task ProbeAsync_reports_non_zip_file_as_a_typed_finding()
    {
        var path = await EpubFixture.WriteNonZipAsync(_temporaryDirectory);

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageCompatibility.Unreadable, result.Compatibility);
        Assert.Contains(result.Findings, finding => finding.Code == "ArchiveUnreadable");
    }

    [Fact]
    public async Task IOException_Propagates()
    {
        var path = await EpubFixture.WriteEpubAsync(_temporaryDirectory, "Locked title");
        var probe = new EpubPackageProbe();

        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Assert.ThrowsAsync<IOException>(() => probe.ProbeAsync(path, CancellationToken.None));
        }

        using var failing = new FailingReadStream(await File.ReadAllBytesAsync(path), failOnRead: 3);
        await Assert.ThrowsAsync<IOException>(() => probe.ProbeAsync(failing, CancellationToken.None));
    }

    [Fact]
    public async Task MalformedZip_StillUnreadable()
    {
        var bytes = new byte[100];
        new Random(14).NextBytes(bytes);
        var path = Path.Combine(_temporaryDirectory, "random.epub");
        await File.WriteAllBytesAsync(path, bytes);

        var result = await new EpubPackageProbe().ProbeAsync(path, CancellationToken.None);

        Assert.Equal(EpubPackageCompatibility.Unreadable, result.Compatibility);
        Assert.Contains(result.Findings, finding => finding.Code == "ArchiveUnreadable");
    }

    public void Dispose()
    {
        Directory.Delete(_temporaryDirectory, recursive: true);
    }

    private sealed class FailingReadStream(byte[] content, int failOnRead) : Stream
    {
        private readonly MemoryStream _inner = new(content, writable: false);
        private int _reads;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => _inner.Length;

        public override long Position
        {
            get => _inner.Position;
            set => _inner.Position = value;
        }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Fail();
            return _inner.Read(buffer, offset, count);
        }

        public override int Read(Span<byte> buffer)
        {
            Fail();
            return _inner.Read(buffer);
        }

        public override long Seek(long offset, SeekOrigin origin) => _inner.Seek(offset, origin);

        public override void Flush() { }

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        private void Fail()
        {
            if (++_reads == failOnRead)
            {
                throw new IOException("The device is not ready.");
            }
        }
    }

    private static class EpubFixture
    {
        public static async Task<string> WriteEpubAsync(
            string directory,
            string title,
            string packageVersion = "2.0",
            string? modified = null,
            string packageNamespace = "http://www.idpf.org/2007/opf"
        )
        {
            var path = Path.Combine(directory, $"{Guid.NewGuid():N}.epub");
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            WritePackage(archive, title, packageVersion, modified, packageNamespace);
            return path;
        }

        public static async Task<string> WriteWrappedAsync(string directory, string title)
        {
            var innerPath = await WriteEpubAsync(directory, title);
            var wrapperPath = Path.Combine(directory, $"{Guid.NewGuid():N}-wrapper.zip");
            await using var stream = new FileStream(wrapperPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            archive.CreateEntryFromFile(innerPath, "book.epub", CompressionLevel.NoCompression);
            return wrapperPath;
        }

        public static async Task<string> WriteMultiEntryWrapperAsync(string directory)
        {
            var firstPath = await WriteEpubAsync(directory, "First title");
            var secondPath = await WriteEpubAsync(directory, "Second title");
            var wrapperPath = Path.Combine(directory, $"{Guid.NewGuid():N}-multi-wrapper.zip");
            await using var stream = new FileStream(wrapperPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            archive.CreateEntryFromFile(firstPath, "first.epub", CompressionLevel.NoCompression);
            archive.CreateEntryFromFile(secondPath, "second.epub", CompressionLevel.NoCompression);
            return wrapperPath;
        }

        public static async Task<string> WriteArchiveWithoutContainerAsync(string directory)
        {
            var path = Path.Combine(directory, $"{Guid.NewGuid():N}-missing-container.epub");
            await using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            using var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: false);
            WriteEntry(archive, "OPS/package.opf", "<package />");
            return path;
        }

        public static async Task<string> WriteNonZipAsync(string directory)
        {
            var path = Path.Combine(directory, $"{Guid.NewGuid():N}-not-a-zip.epub");
            await File.WriteAllTextAsync(path, "not a zip archive", Encoding.UTF8);
            return path;
        }

        private static void WritePackage(
            ZipArchive archive,
            string title,
            string packageVersion,
            string? modified,
            string packageNamespace
        )
        {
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
                <package xmlns="{packageNamespace}" version="{packageVersion}" unique-identifier="book-id">
                  <metadata xmlns:dc="http://purl.org/dc/elements/1.1/">
                    <dc:title>{title}</dc:title>
                    <dc:creator>Author One</dc:creator>
                    <dc:subject>Horror</dc:subject>
                    <dc:language>en</dc:language>
                    <dc:identifier id="book-id">urn:test:1</dc:identifier>
                    {(
                    !string.IsNullOrWhiteSpace(modified) ? $"<meta property=\"dcterms:modified\">{modified}</meta>" : string.Empty
                )}
                  </metadata>
                  <manifest><item id="chapter" href="missing.xhtml" media-type="application/xhtml+xml" /></manifest>
                  <spine><itemref idref="chapter" /></spine>
                </package>
                """
            );
        }

        private static void WriteEntry(ZipArchive archive, string path, string content)
        {
            var entry = archive.CreateEntry(path, CompressionLevel.NoCompression);
            using var writer = new StreamWriter(entry.Open(), new UTF8Encoding(encoderShouldEmitUTF8Identifier: false));
            writer.Write(content);
        }
    }
}

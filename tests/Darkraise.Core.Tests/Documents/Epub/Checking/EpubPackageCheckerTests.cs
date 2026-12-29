using System.IO.Compression;
using Darkraise.Documents.Epub.Checking;

namespace Darkraise.Tests.Documents.Epub.Checking;

public sealed class EpubPackageCheckerTests
{
    [Fact]
    public async Task RandomBytes_ArchiveUnreadable()
    {
        var bytes = new byte[4096];
        new Random(30).NextBytes(bytes);
        using var stream = new MemoryStream(bytes);

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        var finding = Assert.Single(result.Findings);
        Assert.Equal(EpubCheckCodes.ArchiveUnreadable, finding.Code);
        Assert.Equal(EpubCheckSeverity.Error, finding.Severity);
        Assert.Equal(EpubPackageVersion.Unknown, result.PackageVersion);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(21)]
    public async Task FileTooShortForZipDirectory_ArchiveUnreadable(int length)
    {
        var path = Path.Combine(Path.GetTempPath(), $"darkraise-short-{Guid.NewGuid():N}.epub");
        await File.WriteAllBytesAsync(path, new byte[length]);
        try
        {
            var result = await new EpubPackageChecker().CheckAsync(path, new EpubCheckOptions(), CancellationToken.None);

            Assert.Equal(EpubCheckCodes.ArchiveUnreadable, Assert.Single(result.Findings).Code);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public async Task ThrowingRule_BecomesCheckerFault()
    {
        using var stream = Zip();
        var checker = new EpubPackageChecker([new ThrowingRule(), new ReportingRule(EpubCheckCodes.TitleMissing, 1)]);

        var result = await checker.CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        var fault = Assert.Single(result.Findings, finding => finding.Code == EpubCheckCodes.CheckerFault);
        Assert.Equal(EpubCheckSeverity.Error, fault.Severity);
        Assert.Equal("Boom", fault.Data["rule"]);
        Assert.Equal("InvalidOperationException", fault.Data["exception"]);
        Assert.Contains(result.Findings, finding => finding.Code == EpubCheckCodes.TitleMissing);
    }

    [Fact]
    public async Task IOException_Propagates()
    {
        // ZipArchive reports this failure, met while it reads the central directory, as InvalidDataException.
        using var stream = new FailingStream(Zip().ToArray()) { FailOnRead = 2 };
        var checker = new EpubPackageChecker([new OpeningRule(stream)]);

        await Assert.ThrowsAsync<IOException>(() => checker.CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None));
    }

    [Fact]
    public async Task IOException_InRule_Propagates()
    {
        using var stream = new FailingStream(Zip().ToArray());
        var checker = new EpubPackageChecker([new OpeningRule(stream, breakFirst: true)]);

        await Assert.ThrowsAsync<IOException>(() => checker.CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None));
    }

    [Fact]
    public async Task FindingsCappedPerCode()
    {
        using var stream = Zip();
        var checker = new EpubPackageChecker([new ReportingRule(EpubCheckCodes.DuplicateIds, 25)]);

        var result = await checker.CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.Equal(20, result.Findings.Count(finding => finding.Code == EpubCheckCodes.DuplicateIds));
        var duplicates = result.Findings.Where(finding => finding.Code == EpubCheckCodes.DuplicateIds).ToList();
        Assert.Equal("25", duplicates[0].Data["total"]);
        Assert.All(duplicates.Skip(1), finding => Assert.False(finding.Data.ContainsKey("total")));
    }

    [Fact]
    public async Task DeeplyNestedPackageDocument_IsRefused()
    {
        const int depth = 100_000;
        var opf =
            "<package xmlns=\"http://www.idpf.org/2007/opf\" version=\"3.3\">"
            + string.Concat(Enumerable.Repeat("<a>", depth))
            + string.Concat(Enumerable.Repeat("</a>", depth))
            + "</package>";
        using var stream = EpubFixtureBuilder
            .ValidEpub3()
            .WithEntry("OEBPS/content.opf", System.Text.Encoding.UTF8.GetBytes(opf), stored: true)
            .Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.Contains(result.Findings, finding => finding.Code == EpubCheckCodes.PackageXmlUnreadable);
    }

    [Fact]
    public async Task DamagedWrappedEpub_ArchiveUnreadable()
    {
        using var inner = EpubFixtureBuilder.ValidEpub3().Build();
        using var stream = new MemoryStream();
        using (
            var archive = new System.IO.Compression.ZipArchive(
                stream,
                System.IO.Compression.ZipArchiveMode.Create,
                leaveOpen: true
            )
        )
        {
            using var entry = archive.CreateEntry("b.epub").Open();
            inner.CopyTo(entry);
        }

        // Past the 30-byte local header and the 6-byte name, a reserved deflate block type.
        stream.GetBuffer().AsSpan(36, 30).Fill(0xFF);
        stream.Position = 0;

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.Equal(EpubCheckCodes.ArchiveUnreadable, Assert.Single(result.Findings).Code);
    }

    [Fact]
    public void Version_IsOne()
    {
        Assert.Equal(1, EpubPackageChecker.Version);
    }

    private static MemoryStream Zip()
    {
        var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("mimetype", CompressionLevel.NoCompression).Open());
            writer.Write("application/epub+zip");
        }

        stream.Position = 0;
        return stream;
    }

    private sealed class ThrowingRule : IEpubCheckRule
    {
        public string Name => "Boom";

        public void Run(EpubCheckContext context, CancellationToken ct) => throw new InvalidOperationException("boom");
    }

    private sealed class ReportingRule(string code, int count) : IEpubCheckRule
    {
        public string Name => "Reporting";

        public void Run(EpubCheckContext context, CancellationToken ct)
        {
            for (var index = 0; index < count; index++)
            {
                context.Report(code, EpubCheckSeverity.Warning, EpubCheckLocation.None, $"Finding {index}");
            }
        }
    }

    private sealed class OpeningRule(FailingStream stream, bool breakFirst = false) : IEpubCheckRule
    {
        public string Name => "Opening";

        public void Run(EpubCheckContext context, CancellationToken ct)
        {
            stream.Broken |= breakFirst;
            context.OpenEntry("mimetype")?.Dispose();
        }
    }

    /// <summary>A readable archive whose reads fail from a set read on, or once broken, as a failing disk would.</summary>
    private sealed class FailingStream(byte[] buffer) : MemoryStream(buffer)
    {
        private int _reads;

        public int FailOnRead { get; init; } = int.MaxValue;

        public bool Broken { get; set; }

        public override int Read(byte[] buffer, int offset, int count)
        {
            Fail();
            return base.Read(buffer, offset, count);
        }

        public override int ReadByte()
        {
            Fail();
            return base.ReadByte();
        }

        private void Fail()
        {
            if (Broken || ++_reads >= FailOnRead)
            {
                throw new IOException("The device is not ready.");
            }
        }
    }
}

using Darkraise.Documents.Epub;

namespace Darkraise.Tests.Documents.Epub;

public sealed class EpubReaderLimitsTests : IDisposable
{
    private readonly string _directory = Path.Combine(
        Path.GetTempPath(),
        "darkraise-epub-limits-" + Guid.NewGuid().ToString("N")
    );

    public EpubReaderLimitsTests()
    {
        Directory.CreateDirectory(_directory);
    }

    public void Dispose()
    {
        Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void The_default_limits_refuse_too_many_entries_and_a_high_ratio()
    {
        (byte[] Package, string Phrase)[] cases = [(Many(), "more than 10000 entries"), (Zeros(), "compression ratio limit")];

        foreach (var (package, phrase) in cases)
        {
            foreach (var read in EachOverload(package))
            {
                var exception = Assert.Throws<EpubParseException>(() => read());
                Assert.Contains(phrase, exception.Message);
            }
        }
    }

    [Fact]
    public void Each_limit_is_applied_when_options_are_passed()
    {
        var package = EpubPackageFixture.Create();
        (EpubPackageOptions Options, string Phrase)[] cases =
        [
            (new EpubPackageOptions(MaxEntries: 3), "more than 3 entries"),
            (new EpubPackageOptions(MaxEntryBytes: 1024), "per-entry size limit"),
            (new EpubPackageOptions(MaxExpandedBytes: 512), "total expanded size limit"),
            (new EpubPackageOptions(MaxCompressionRatio: 1.01), "compression ratio limit"),
        ];

        foreach (var (options, phrase) in cases)
        {
            var exception = Assert.Throws<EpubParseException>(() => EpubReader.Read(package, options: options));
            Assert.Contains(phrase, exception.Message);
        }
    }

    [Fact]
    public void Raised_limits_read_what_the_defaults_refuse()
    {
        Assert.Equal("Lazy Book", EpubReader.Read(Many(), options: new EpubPackageOptions(MaxEntries: 20_000)).Title);
        Assert.Equal("Lazy Book", EpubReader.Read(Zeros(), options: new EpubPackageOptions(MaxCompressionRatio: 100_000)).Title);

        foreach (var read in EachOverload(EpubPackageFixture.Create()))
        {
            Assert.Equal("Lazy Book", read().Title);
        }
    }

    [Fact]
    public void Invalid_options_leave_the_file_closed()
    {
        var path = WriteFile(EpubPackageFixture.Create());

        Assert.Throws<ArgumentOutOfRangeException>(() => EpubReader.Read(path, options: new EpubPackageOptions(MaxEntries: 0)));
        File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();

        Assert.Throws<ArgumentOutOfRangeException>(() => EpubPackage.Open(path, new EpubPackageOptions(MaxEntries: 0)));
        File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();
    }

    [Fact]
    public void The_default_size_limits_are_pinned()
    {
        Assert.Equal(64L << 20, new EpubPackageOptions().MaxEntryBytes);
        Assert.Equal(512L << 20, new EpubPackageOptions().MaxExpandedBytes);

        var exception = Assert.Throws<EpubParseException>(() => EpubReader.Read(ZerosOf((64L << 20) + 1)));
        Assert.Contains("per-entry size limit", exception.Message);

        var book = EpubReader.Read(ZerosOf(64L << 20), options: new EpubPackageOptions(MaxCompressionRatio: double.MaxValue));
        Assert.Equal("Lazy Book", book.Title);
    }

    private Func<EpubBook>[] EachOverload(byte[] package)
    {
        var path = WriteFile(package);
        return
        [
            () => EpubReader.Read(path),
            () => EpubReader.Read(package),
            () => EpubReader.Read(new MemoryStream(package), leaveOpen: false),
        ];
    }

    private string WriteFile(byte[] package)
    {
        var path = Path.Combine(_directory, Guid.NewGuid().ToString("N") + ".epub");
        File.WriteAllBytes(path, package);
        return path;
    }

    private static byte[] Many() =>
        EpubPackageFixture.Create(archive =>
        {
            for (var i = 0; i < 9_997; i++)
            {
                archive.CreateEntry($"OEBPS/e{i}");
            }
        });

    private static byte[] Zeros() =>
        EpubPackageFixture.Create(archive =>
        {
            using var stream = archive.CreateEntry("OEBPS/zeros.bin").Open();
            stream.Write(new byte[1024 * 1024]);
        });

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
}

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
}

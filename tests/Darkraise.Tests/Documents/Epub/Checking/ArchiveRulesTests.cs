using System.Text;
using Darkraise.Documents.Epub.Checking;

namespace Darkraise.Tests.Documents.Epub.Checking;

public sealed class ArchiveRulesTests
{
    private static readonly HashSet<string> ArchiveCodes =
    [
        EpubCheckCodes.MimetypeMissing,
        EpubCheckCodes.MimetypeNotFirst,
        EpubCheckCodes.MimetypeCompressed,
        EpubCheckCodes.MimetypeContent,
        EpubCheckCodes.BackslashEntryNames,
        EpubCheckCodes.ZipBombSuspected,
        EpubCheckCodes.EntryTooLarge,
    ];

    public static TheoryData<string, string, string> ArchiveFaults =>
        new()
        {
            { "no mimetype", EpubCheckCodes.MimetypeMissing, "mimetype" },
            { "mimetype second", EpubCheckCodes.MimetypeNotFirst, "mimetype" },
            { "mimetype deflated", EpubCheckCodes.MimetypeCompressed, "mimetype" },
            { "mimetype with a newline", EpubCheckCodes.MimetypeContent, "mimetype" },
            { "backslash entry name", EpubCheckCodes.BackslashEntryNames, @"OEBPS\ch2.xhtml" },
        };

    [Theory]
    [MemberData(nameof(ArchiveFaults))]
    public async Task EachArchiveFault_ProducesItsCode(string fault, string code, string entryPath)
    {
        var builder = EpubFixtureBuilder.ValidEpub3();
        _ = fault switch
        {
            "no mimetype" => builder.WithoutEntry("mimetype"),
            "mimetype second" => builder.WithEntryOrder("META-INF/container.xml", "mimetype"),
            "mimetype deflated" => builder.WithEntry("mimetype", Encoding.ASCII.GetBytes("application/epub+zip")),
            "mimetype with a newline" => builder.WithEntry(
                "mimetype",
                Encoding.ASCII.GetBytes("application/epub+zip\n"),
                stored: true
            ),
            _ => builder.WithEntry(@"OEBPS\ch2.xhtml", Encoding.UTF8.GetBytes("<html/>")),
        };
        using var stream = builder.Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        var finding = Assert.Single(result.Findings, finding => ArchiveCodes.Contains(finding.Code));
        Assert.Equal(code, finding.Code);
        Assert.Equal(EpubCheckSeverity.Warning, finding.Severity);
        Assert.Equal(entryPath, finding.Location.EntryPath);
        if (code == EpubCheckCodes.BackslashEntryNames)
        {
            Assert.Equal("false", finding.Data["fontsObfuscated"]);
        }
    }

    [Fact]
    public async Task DeclaredSizesPastInt64_KeepTheBounds()
    {
        const string huge = "OEBPS/huge.bin";
        using var source = EpubFixtureBuilder.ValidEpub3().Build();
        using var archive = new System.IO.Compression.ZipArchive(source);
        var entries = new List<EpubEntryInfo> { new(huge, 4, 0x6000000000000000), new("OEBPS/other.bin", 4, 0x6000000000000000) };
        var context = new EpubCheckContext(archive, entries, [], new EpubCheckOptions());

        new Darkraise.Documents.Epub.Checking.Rules.BoundsRule().Run(context, CancellationToken.None);

        Assert.Equal("total", Assert.Single(context.Findings).Data["limit"]);
        Assert.Null(context.OpenEntry(huge));
        await Task.CompletedTask;
    }

    public static TheoryData<string, string, string> Bounds =>
        new()
        {
            { "ratio", EpubCheckCodes.ZipBombSuspected, "OEBPS/bomb.xhtml" },
            { "entries", EpubCheckCodes.ZipBombSuspected, "OEBPS/ch1.xhtml" },
            { "total", EpubCheckCodes.ZipBombSuspected, "OEBPS/ch1.xhtml" },
            { "entry", EpubCheckCodes.EntryTooLarge, "OEBPS/big.xhtml" },
        };

    [Theory]
    [MemberData(nameof(Bounds))]
    public async Task Bounds_ReportedAndSkipped(string limit, string code, string flaggedEntry)
    {
        var builder = EpubFixtureBuilder.ValidEpub3();
        var options = new EpubCheckOptions();
        switch (limit)
        {
            case "ratio":
                // Zeros deflate far past 200:1.
                builder.WithEntry(flaggedEntry, new byte[1024 * 1024]);
                break;
            case "entries":
                for (var index = 0; index < 10_001; index++)
                {
                    builder.WithEntry($"OEBPS/extra/{index}.txt", [(byte)'x']);
                }

                break;
            case "total":
                options = options with { MaxTotalUncompressedBytes = 1024 * 1024 };
                builder
                    .WithEntry("OEBPS/a.bin", RandomBytes(1024 * 1024, 1))
                    .WithEntry("OEBPS/b.bin", RandomBytes(1024 * 1024, 2));
                break;
            default:
                options = options with { MaxEntryUncompressedBytes = 1024 };
                builder.WithEntry(flaggedEntry, RandomText(2048));
                break;
        }

        var reader = new ReadingRule(flaggedEntry);
        using var stream = builder.Build();

        var result = await new EpubPackageChecker([reader]).CheckAsync(stream, options, CancellationToken.None);

        var finding = Assert.Single(
            result.Findings,
            finding => finding.Code == code && finding.Data.GetValueOrDefault("limit") == limit
        );
        Assert.Equal(EpubCheckSeverity.Warning, finding.Severity);
        Assert.Contains(result.Entries, entry => entry.Name == flaggedEntry);
        Assert.True(reader.Ran);
        Assert.Null(reader.Content);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public async Task ValidFixtures_NoArchiveFindings(int version)
    {
        using var stream = (version == 2 ? EpubFixtureBuilder.ValidEpub2() : EpubFixtureBuilder.ValidEpub3()).Build();

        var result = await new EpubPackageChecker().CheckAsync(stream, new EpubCheckOptions(), CancellationToken.None);

        Assert.DoesNotContain(result.Findings, finding => ArchiveCodes.Contains(finding.Code));
    }

    private static byte[] RandomBytes(int length, int seed)
    {
        var bytes = new byte[length];
        new Random(seed).NextBytes(bytes);
        return bytes;
    }

    private static byte[] RandomText(int length)
    {
        var random = new Random(31);
        return [.. Enumerable.Range(0, length).Select(_ => (byte)random.Next('a', 'z' + 1))];
    }

    /// <summary>A content rule running after the built-in rules, recording what it could read of one entry.</summary>
    private sealed class ReadingRule(string entryName) : IEpubCheckRule
    {
        public string Name => "Reading";

        public bool Ran { get; private set; }

        public byte[]? Content { get; private set; }

        public void Run(EpubCheckContext context, CancellationToken ct)
        {
            Ran = true;
            using var stream = context.OpenEntry(entryName);
            if (stream is not null)
            {
                using var copy = new MemoryStream();
                stream.CopyTo(copy);
                Content = copy.ToArray();
            }
        }
    }
}

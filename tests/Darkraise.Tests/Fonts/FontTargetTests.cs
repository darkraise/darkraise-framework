using System.Diagnostics;
using System.Reflection;
using Darkraise.Imaging;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;

namespace Darkraise.Tests.Fonts;

/// <summary>
/// The fuzz targets of the font module: what they cover, that every font of the corpus and of their stores passes them,
/// and that the costliest ones stay inside their deadline and budgets.
/// </summary>
public sealed class FontTargetTests
{
    private const string Module = "src/Darkraise/Text/Fonts";

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("font-sfnt")]
    [InlineData("font-woff2")]
    [InlineData("font-charstrings")]
    public void Every_file_of_the_module_counts_as_the_targets_code(string id)
    {
        FuzzTarget target = Target(id);
        string module = Path.Combine(VerificationAssets.Locate().Root, "..", "..", "..", Module);
        // Making a subset is no part of reading a font, and font-subset runs it.
        string[] parts =
        [
            .. Directory.EnumerateDirectories(module).Where(folder => Path.GetFileName(folder) != "Subsetting"),
            .. Directory.EnumerateFiles(module, "*.cs"),
        ];

        Assert.Equal(
            parts.Select(part => $"{Module}/{Path.GetFileName(part)}").Order(StringComparer.Ordinal),
            target.SourcePaths.Where(path => path.StartsWith(Module, StringComparison.Ordinal)).Order(StringComparer.Ordinal)
        );
        Assert.Equal(["Darkraise.Text.Fonts"], target.InstrumentPrefixes);
        Assert.Equal($"{id}.dict", target.Dictionary);
    }

    [Theory]
    [Trait("Category", "Conformance")]
    [InlineData("font-sfnt")]
    [InlineData("font-woff2")]
    [InlineData("font-charstrings")]
    public void Every_font_of_the_corpus_passes(string id)
    {
        Assert.All(FontCorpus.Cases, FontCorpus.Require);
        using var oracle = new FuzzOracle();

        foreach (FontCorpusCase row in FontCorpus.Cases)
        {
            FuzzVerdict verdict = oracle.Evaluate(Target(id), FontCorpus.Read(row.File), FuzzOracle.TheoryDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{row.Id}: {verdict.Kind} {verdict.Message}\n{verdict.StackTrace}");
        }
    }

    // A seed the parser refuses would start a campaign nowhere.
    [Theory]
    [InlineData("font-sfnt")]
    [InlineData("font-woff2")]
    [InlineData("font-charstrings")]
    public void Every_seed_is_read_to_its_end(string id)
    {
        string[] seeds = Directory.GetFiles(Store(id, "seeds"));
        Assert.NotEmpty(seeds);
        using var oracle = new FuzzOracle();

        foreach (string seed in seeds)
        {
            FuzzVerdict verdict = oracle.Evaluate(Target(id), File.ReadAllBytes(seed), FuzzOracle.TheoryDeadline);
            Assert.True(verdict.Kind == FuzzKind.Pass && verdict.ExceptionType is null, $"{seed}: {verdict.Message}");
        }
    }

    [Theory]
    [InlineData("font-sfnt", "otf")]
    [InlineData("font-sfnt", null)]
    [InlineData("font-charstrings", "cff")]
    [InlineData("font-charstrings", null)]
    [InlineData("font-woff2", "woff2")]
    public void The_costliest_fonts_stay_inside_the_deadline_and_the_budgets(string id, string? committed)
    {
        byte[] font = (id, committed) switch
        {
            ("font-sfnt", null) => FontPeakInputs.VariableTrueType(),
            ("font-sfnt", _) => FontPeakInputs.VariableCff2(),
            ("font-charstrings", null) => FontPeakInputs.Type1(),
            ("font-charstrings", _) => FontPeakInputs.Cff(),
            _ => FontPeakInputs.Woff2(),
        };
        Assert.True(font.Length <= FontRun.MaxFileBytes, $"the font has {font.Length} bytes");
        if (committed is not null)
        {
            // Brotli may pack the same tables otherwise in another release of .NET.
            byte[] seed = File.ReadAllBytes(Store(id, Path.Combine("seeds", $"fuzz-worst.{committed}")));
            Assert.True(
                committed == "woff2" ? Table(seed, "glyf").SequenceEqual(Table(font, "glyf")) : seed.AsSpan().SequenceEqual(font),
                $"seeds/fuzz-worst.{committed} is not what FontPeakInputs writes"
            );
        }

        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(Target(id), font, FuzzOracle.TheoryDeadline);

        Assert.True(verdict.Kind == FuzzKind.Pass && verdict.ExceptionType is null, $"{verdict.Kind}: {verdict.Message}");
        // A campaign runs a Release build; a Debug one is several times slower.
        if (typeof(FontFile).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled != true)
            Assert.True(verdict.Elapsed < FuzzOracle.RunDeadline, $"the run took {verdict.Elapsed}");
        // The glyphs did take the work they are written for.
        Assert.InRange(verdict.BufferBytes, 100L << 20, Target(id).Budgets.BufferBudget);
    }

    [Fact]
    public void A_font_past_the_input_ceiling_is_not_read()
    {
        using var oracle = new FuzzOracle();
        foreach (string id in (string[])["font-sfnt", "font-woff2", "font-charstrings"])
        {
            FuzzVerdict verdict = oracle.Evaluate(Target(id), new byte[FontRun.MaxFileBytes + 1], FuzzOracle.TheoryDeadline);
            Assert.Equal((FuzzKind.Pass, null, 0), (verdict.Kind, verdict.Message, verdict.BufferBytes));
        }
    }

    // The oracle counts what the module asks for through AllocationHook.
    [Fact]
    public void A_request_past_the_budget_is_a_finding()
    {
        byte[] font = new SfntBuilder().Build();
        FuzzTarget tight = Target("font-sfnt") with
        {
            Budgets = Target("font-sfnt").Budgets with { MaxRequest = font.Length - 1 },
        };
        using var oracle = new FuzzOracle();

        FuzzVerdict verdict = oracle.Evaluate(tight, font, FuzzOracle.TheoryDeadline);

        Assert.Equal(FuzzKind.Overcap, verdict.Kind);
        Assert.True(verdict.MaxRequestBytes >= font.Length, $"The largest request was {verdict.MaxRequestBytes}.");
    }

    [Fact]
    public void Only_the_documented_refusals_are_expected()
    {
        Assert.True(FontRun.IsExpected(new MalformedFileException("")));
        Assert.True(FontRun.IsExpected(new UnsupportedFormatException("")));
        Assert.True(FontRun.IsExpected(new LimitExceededException("")));
        Assert.False(FontRun.IsExpected(new InvalidOperationException()));
    }

    [Theory]
    [InlineData("L")]
    [InlineData("Z")]
    [InlineData("MM")]
    [InlineData("ML")]
    [InlineData("MZL")]
    [InlineData("MNZ")]
    public void A_broken_outline_is_a_finding(string steps)
    {
        Assert.Throws<InvalidOperationException>(() =>
        {
            var sink = new FontRun.Sink();
            foreach (char step in steps)
                Draw(sink, step);
            sink.Check(new FontBounds(1, 2, 3, 4));
        });
    }

    [Fact]
    public void A_box_that_is_not_the_outlines_is_a_finding()
    {
        var sink = new FontRun.Sink();
        sink.Check(null);
        Assert.Throws<InvalidOperationException>(() => sink.Check(new FontBounds(0, 0, 0, 0)));
        foreach (char step in "MLZ")
            Draw(sink, step);

        sink.Check(new FontBounds(1, 2, 3, 4));
        Assert.Throws<InvalidOperationException>(() => sink.Check(new FontBounds(1, 2, 3, 5)));
        Assert.Throws<InvalidOperationException>(() => sink.Check(null));
    }

    [Fact]
    public void A_plain_Type1_font_stands_for_the_encrypted_one()
    {
        var font = new Type1Builder
        {
            Subroutines = [(0, Type1Builder.Code("5 hlineto return"))],
            Glyphs = [(".notdef", Type1Builder.Code("0 600 hsbw 0 hmoveto 0 callsubr endchar"))],
            Trailer = "",
        };

        Assert.Equal(font.Build(), FontCharstringsTarget.Encrypt(font.BuildPlain()).ToArray());
        Assert.Equal(font.Build(), FontCharstringsTarget.Encrypt(font.Build()).ToArray());
        foreach (string cut in (string[])["%!Plain", "%!Plain eexec", "%!Plain eexec\n"])
            Assert.StartsWith(
                "%!PS-AdobeFont",
                Text(FontCharstringsTarget.Encrypt(System.Text.Encoding.Latin1.GetBytes(cut))),
                StringComparison.Ordinal
            );

        static string Text(ReadOnlyMemory<byte> bytes) => System.Text.Encoding.Latin1.GetString(bytes.Span);
    }

    [Fact]
    public void An_unpacked_WOFF2_font_stands_for_the_packed_one()
    {
        var font = new Woff2Builder { Tables = Woff2Builder.Plain(new SfntBuilder().Set("GSUB", [1, 2, 3]).Build()) };
        byte[] unpacked = font.BuildUnpacked();

        ReadOnlyMemory<byte> packed = FontWoff2Target.Pack(unpacked);

        Assert.Equal([1, 2, 3], Table(packed, "GSUB"));
        Assert.Equal(font.Build(), FontWoff2Target.Pack(font.Build()).ToArray());
        Assert.Equal(unpacked[..40], FontWoff2Target.Pack(unpacked.AsMemory(0, 40)).ToArray());
        // Where the tables start, in the header.
        foreach (byte[] start in (byte[][])[SfntBuilder.Long(47), SfntBuilder.Long(unpacked.Length + 1)])
        {
            byte[] damaged = [.. unpacked[..20], .. start, .. unpacked[24..]];
            Assert.Equal(damaged, FontWoff2Target.Pack(damaged).ToArray());
        }
    }

    private static void Draw(FontRun.Sink sink, char step)
    {
        switch (step)
        {
            case 'M':
                sink.MoveTo(1, 2);
                break;
            case 'L':
                sink.LineTo(3, 4);
                break;
            case 'N':
                sink.LineTo(float.NaN, 4);
                break;
            default:
                sink.Close();
                break;
        }
    }

    private static FuzzTarget Target(string id) => FuzzTargets.Find(id) ?? throw new InvalidOperationException($"no {id}");

    private static string Store(string id, string part) => VerificationAssets.Path(Path.Combine("fuzz", id, part));

    private static byte[] Table(ReadOnlyMemory<byte> font, string tag)
    {
        Assert.True(FontFile.Read(font, cancellationToken: Token).Faces[0].TryGetTable(tag, out ReadOnlyMemory<byte> table));
        return table.ToArray();
    }
}

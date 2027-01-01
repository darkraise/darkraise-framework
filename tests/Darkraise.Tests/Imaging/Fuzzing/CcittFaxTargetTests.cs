using System.Buffers;
using System.Diagnostics;
using System.Reflection;
using System.Text.Json;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Darkraise.IO.Bits;
using Darkraise.IO.Compression;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// D17's ccitt-fax target. Its seeds are each decoded conformance/tiff fax case's first strip behind the selector of its
// coding and width, and seeds/fuzz-worst.ccitt; until its first campaign its corpus is the cases' seeds, and a
// campaign's take may replace that with the merge's units.
public sealed class CcittFaxTargetTests(ITestOutputHelper output)
{
    private static FuzzTarget CcittFax => FuzzTargets.Find("ccitt-fax") ?? throw new InvalidOperationException("no ccitt-fax");

    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "ccitt-fax", .. parts]));

    private static bool Campaigned => File.ReadLines(StorePath("campaigns.jsonl")).Any(line => line.Trim().Length > 0);

    private static FuzzVerdict Evaluate(byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(CcittFax, input, FuzzOracle.TheoryDeadline);
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget target = CcittFax;
        Assert.Equal(["Darkraise.IO"], target.InstrumentPrefixes);
        Assert.Contains("src/Darkraise/IO/Compression/CcittFaxDecoder.cs", target.SourcePaths);
        Assert.Contains("src/Darkraise/IO/Compression/CcittFaxTables.cs", target.SourcePaths);
        Assert.Equal("ccitt-fax.dict", target.Dictionary);
        Assert.False(target.SelfTest);
        Assert.True(File.Exists(StorePath("ccitt-fax.dict")));
        Assert.True(File.Exists(StorePath("seeds", "fuzz-worst.ccitt")));
        Assert.Equal(32, CcittFaxTarget.Widths.Count);
        Assert.Equal(CcittFaxTarget.Widths.Order(), CcittFaxTarget.Widths);
        Assert.Equal(CcittFaxTarget.Widths.Count, CcittFaxTarget.Widths.Distinct().Count());
    }

    public static TheoryData<string> FaxCases()
    {
        using JsonDocument manifest = JsonDocument.Parse(
            File.ReadAllBytes(VerificationAssets.Path(Path.Combine("conformance", "tiff", "manifest.json")))
        );
        TheoryData<string> ids = [];
        foreach (JsonElement row in manifest.RootElement.GetProperty("cases").EnumerateArray())
        {
            string id = row.GetProperty("id").GetString()!;
            bool fax = id.StartsWith("fax-", StringComparison.Ordinal) || id == "libtiff-testfax3-bug-513";
            if (fax && row.GetProperty("outcome").GetString() == "decode")
                ids.Add(id);
        }

        return ids;
    }

    // A seed is its case's first strip or tile behind the selector of the case's coding and width, so the target
    // decodes the lines the codec decodes, every one whole but in the cut and damaged cases; a case stored in FillOrder 2
    // has none, since the target reads bits highest first.
    [Theory]
    [MemberData(nameof(FaxCases))]
    public void Seeds_are_the_cases_first_segments(string id)
    {
        byte[] file = TiffCorpus.Input("tiff", TiffCorpus.Case("tiff", id));
        Segment first = FirstSegment(file);
        string seed = StorePath("seeds", id);
        if (first.FillOrder != 1)
        {
            Assert.False(File.Exists(seed), $"{id} is stored in FillOrder {first.FillOrder} and has a seed");
            return;
        }

        byte[] expected = [CcittFaxTarget.Selector(first.Coding, split: false, first.Width), .. first.Data];
        Assert.Equal(expected, File.ReadAllBytes(seed));
        if (!Campaigned)
            Assert.Equal(expected, File.ReadAllBytes(StorePath("corpus", id)));

        var decoder = new CcittFaxDecoder(first.Data, new CcittFaxOptions((CcittFaxCoding)first.Coding), first.Width);
        var row = new byte[(first.Width + 7) / 8];
        int broken = Enumerable.Range(0, first.Rows).Count(_ => decoder.ReadLine(row) != CcittFaxLine.Whole);
        bool damaged = id.EndsWith("-cut", StringComparison.Ordinal) || id.EndsWith("-damaged", StringComparison.Ordinal);
        Assert.True(damaged == broken > 0, $"{id}: {broken} of {first.Rows} lines are not whole");
    }

    // The widest line of a two-dimensional coding sizes the decoder's two run arrays at 131,073 entries of 4 bytes each,
    // the most any input asks for, so the budgets hold them whatever the data; a Restart reuses them.
    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void The_widest_two_dimensional_line_passes_within_budget(int coding)
    {
        FuzzVerdict verdict = Evaluate([CcittFaxTarget.Selector(coding, split: true, 65_535), .. new byte[64]]);

        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
    }

    // Every seed and corpus input passes, the worst and the damaged ones included.
    [Fact]
    public void Seeds_and_corpus_pass()
    {
        string[] seeds = Directory.GetFiles(StorePath("seeds"));
        string[] corpus =
        [
            .. Directory.EnumerateFiles(StorePath("corpus")).Where(path => !Path.GetFileName(path).StartsWith('.')),
        ];
        Assert.True(seeds.Length > 20, $"{seeds.Length} seeds");
        Assert.NotEmpty(corpus);
        foreach (string input in (string[])[.. seeds, .. corpus])
        {
            FuzzVerdict verdict = Evaluate(File.ReadAllBytes(input));
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{input}: {verdict.Kind} {verdict.Message}\n{verdict.StackTrace}");
            Assert.Null(verdict.ExceptionType);
        }
    }

    // The worst seed is WorstSeed's bytes: Group 4 lines of alternating pixels at 1,024 a line, each equal to the line
    // above after the first, in one bit a change.
    [Fact]
    public void Worst_seed_is_built_by_its_builder() =>
        Assert.Equal(WorstSeed(), File.ReadAllBytes(StorePath("seeds", "fuzz-worst.ccitt")));

    [Fact]
    public void Worst_seed_decodes_every_line_whole()
    {
        byte[] seed = File.ReadAllBytes(StorePath("seeds", "fuzz-worst.ccitt"));
        Assert.True(seed.Length - 1 <= CcittFaxTarget.MaxDataBytes, $"{seed.Length} bytes");
        var decoder = new CcittFaxDecoder(seed.AsMemory(1), new CcittFaxOptions(CcittFaxCoding.Group4), 1024);
        var row = new byte[128];
        int lines = 0;
        CcittFaxLine read;
        while ((read = decoder.ReadLine(row)) == CcittFaxLine.Whole && row.All(b => b == 0x55))
            lines++;

        Assert.Equal(WorstLines, lines);
        // The end of the facsimile block is read as one more line, short as libtiff finds it, and ends the data.
        Assert.NotEqual(CcittFaxLine.PastEnd, read);
        Assert.Equal(CcittFaxLine.PastEnd, decoder.ReadLine(row));
    }

    [Fact]
    public void Worst_seed_passes_within_budget()
    {
        var (verdict, _) = RunWorstSeed();
        Assert.True(verdict.Kind == FuzzKind.Pass, $"{verdict.Kind}: {verdict.Message}");
        Assert.Null(verdict.ExceptionType);
    }

    // libFuzzer's -timeout is 10 s and instrumentation about doubles the time, so a Release run stays under 4 s.
    [Fact]
    [Trait("Category", "Timing")]
    public void Worst_seed_runs_within_the_bound()
    {
        var (_, time) = RunWorstSeed();
        Assert.SkipWhen(
            typeof(CcittFaxDecoder).Assembly.GetCustomAttribute<DebuggableAttribute>()?.IsJITOptimizerDisabled == true,
            "The bound holds for a Release build; this is a Debug build."
        );
        Assert.True(time < TimeSpan.FromSeconds(4), $"{time.TotalMilliseconds:F0} ms");
    }

    // Every exception fails the run, a format exception included: the decoder throws none.
    [Fact]
    public void Every_exception_is_a_crash()
    {
        Assert.False(CcittFax.Expected!(new MalformedFileException("damaged")));
        Assert.False(CcittFax.Expected!(new LimitExceededException("too wide")));
    }

    private (FuzzVerdict Verdict, TimeSpan Time) RunWorstSeed()
    {
        byte[] seed = File.ReadAllBytes(StorePath("seeds", "fuzz-worst.ccitt"));
        var watch = Stopwatch.StartNew();
        FuzzVerdict verdict = Evaluate(seed);
        watch.Stop();
        output.WriteLine(
            $"{watch.Elapsed.TotalMilliseconds:F0} ms; {verdict.ExceptionType ?? "no exception"}; "
                + $"MaxRequest {verdict.MaxRequestBytes}; IdentifyBudget {verdict.IdentifyBytes}; "
                + $"BufferBudget {verdict.BufferBytes}; HeapCeiling {verdict.HeapBytes}"
        );
        return (verdict, watch.Elapsed);
    }

    // The first line in horizontal mode (a white and a black run of one), each later one in vertical mode 0 (one bit a
    // change), then the end of the facsimile block, filling the data to 1 MiB.
    private const int WorstLines = 1 + ((CcittFaxTarget.MaxDataBytes - 768 - 3) / 128);

    private static byte[] WorstSeed()
    {
        var data = new ArrayBufferWriter<byte>();
        var bits = new MsbBitWriter(data);
        for (int pair = 0; pair < 512; pair++)
        {
            bits.Write(0b001, 3);
            bits.Write(0b000111, 6);
            bits.Write(0b010, 3);
        }

        for (long change = 0; change < (WorstLines - 1) * 1024L; change++)
            bits.Write(1, 1);
        bits.Write(1, 12);
        bits.Write(1, 12);
        bits.PadToByte(false);
        bits.Flush();
        return [CcittFaxTarget.Selector(3, split: false, 1024), .. data.WrittenSpan];
    }

    private sealed record Segment(int Coding, int Width, int Rows, int FillOrder, byte[] Data);

    // The first strip or tile of a fax page, with the coding its Compression and T4Options give.
    private static Segment FirstSegment(byte[] file)
    {
        Dictionary<ushort, ulong[]> tags = TiffTags(file);
        bool tiled = tags.ContainsKey(322);
        int width = (int)tags[tiled ? (ushort)322 : (ushort)256][0];
        ulong height = tags[257][0];
        int rows = (int)(tiled ? tags[323][0] : Math.Min(height, tags.TryGetValue(278, out ulong[]? strip) ? strip[0] : height));
        ulong compression = tags[259][0];
        ulong t4 = tags.TryGetValue(292, out ulong[]? options) ? options[0] : 0;
        int coding =
            compression == 2 ? 0
            : compression == 4 ? 3
            : (t4 & 1) != 0 ? 2
            : 1;
        int fill = tags.TryGetValue(266, out ulong[]? order) ? (int)order[0] : 1;
        long offset = (long)tags[tiled ? (ushort)324 : (ushort)273][0];
        long count = (long)tags[tiled ? (ushort)325 : (ushort)279][0];
        return new Segment(coding, width, rows, fill, file.AsSpan((int)offset, (int)count).ToArray());
    }

    // IFD0's SHORT and LONG entries of a classic TIFF.
    private static Dictionary<ushort, ulong[]> TiffTags(byte[] file)
    {
        bool little = file[0] == (byte)'I';
        ulong Read(int at, int size)
        {
            ulong value = 0;
            for (int i = 0; i < size; i++)
                value |= (ulong)file[at + (little ? i : size - 1 - i)] << (8 * i);
            return value;
        }

        int ifd = (int)Read(4, 4);
        var tags = new Dictionary<ushort, ulong[]>();
        for (int entry = 0; entry < (int)Read(ifd, 2); entry++)
        {
            int at = ifd + 2 + (12 * entry);
            var tag = (ushort)Read(at, 2);
            int size = (int)Read(at + 2, 2) switch
            {
                3 => 2,
                4 => 4,
                _ => 0,
            };
            if (size == 0)
                continue;
            int count = (int)Read(at + 4, 4);
            int values = size * count <= 4 ? at + 8 : (int)Read(at + 8, 4);
            tags[tag] = [.. Enumerable.Range(0, count).Select(i => Read(values + (i * size), size))];
        }

        return tags;
    }
}

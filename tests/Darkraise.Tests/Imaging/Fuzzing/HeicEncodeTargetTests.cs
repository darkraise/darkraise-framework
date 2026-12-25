using Darkraise.Imaging.Codecs.Heic;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class HeicEncodeTargetTests(ITestOutputHelper output)
{
    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "heic-encode", .. parts]));

    private static FuzzVerdict Evaluate(FuzzTarget target, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(target, input, FuzzOracle.ReplayDeadline);
    }

    // A real IndexOutOfRangeException, as an encoder bug would raise it (CA2201 forbids constructing one).
    private static void ReadPastTheRow()
    {
        byte[] row = new byte[4];
        int x = row.Length;
        _ = row[x];
    }

    private static string[] Seeds() => [.. Directory.EnumerateFiles(StorePath("seeds")).Order(StringComparer.Ordinal)];

    private static byte[] Seed(string name) => File.ReadAllBytes(StorePath("seeds", name));

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget? target = FuzzTargets.Find("heic-encode");
        Assert.NotNull(target);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Heic", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Heif", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Serving/ServingEncoderTable.cs", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/HeicEncodeTarget.cs", target.SourcePaths);
        Assert.Equal(target.SourcePaths.Count, target.SourcePaths.Distinct().Count());
        Assert.False(target.SelfTest);
        Assert.Null(target.Dictionary);
        // The bound of the largest frame under the largest HEIC row.
        Assert.Equal(
            target.Budgets.MaxRequest,
            new[] { 49, 89, 100 }.Max(quality => HeicEncodeTarget.Bound(256, 256, new HeicEncoderOptions { Quality = quality }))
        );
        Assert.True(File.Exists(StorePath("campaigns.jsonl")));
        Assert.True(File.Exists(StorePath("corpus", ".gitkeep")));
        Assert.True(File.Exists(StorePath("repros", ".gitkeep")));

        string[] ids = [.. FuzzTargets.All.Select(t => t.Id)];
        Assert.Equal("heic-decode", ids[Array.IndexOf(ids, "heic-encode") - 1]);
    }

    [Fact]
    public void Header_chooses_the_encode()
    {
        // 40x24, Rgba16 at depth 10, the fast search, quality 77, alpha quality 12, orientation 6.
        HeicEncodeTarget.Choice choice = HeicEncodeTarget.Choose([39, 23, 5 + 6 * 2 + 18, 77, 12, 5]);
        Assert.Equal((40, 24), (choice.Width, choice.Height));
        Assert.Equal(PixelFormat.Rgba16, choice.Format);
        Assert.Equal(10, choice.BitDepth);
        Assert.True(choice.Fast);
        Assert.Equal((77, 12, 6), (choice.Quality, choice.AlphaQuality, choice.Orientation));

        HeicEncodeTarget.Choice empty = HeicEncodeTarget.Choose([]);
        Assert.Equal(
            (1, 1, PixelFormat.Gray8, 0, 0),
            (empty.Width, empty.Height, empty.Format, empty.Quality, empty.AlphaQuality)
        );
        Assert.Null(empty.BitDepth);
        Assert.Null(HeicEncodeTarget.Choose([0, 0, 0, 0, 104]).AlphaQuality);
    }

    [Fact]
    public void Every_seed_encodes_and_reads_back()
    {
        string[] seeds = Seeds();
        Assert.Equal(11, seeds.Length);
        foreach (string seed in seeds)
        {
            byte[] input = File.ReadAllBytes(seed);
            Assert.True(input.Length <= 64 * 1024, $"{seed}: {input.Length} bytes");
            FuzzVerdict verdict = Evaluate(HeicEncodeTarget.Target, input);
            output.WriteLine(
                $"{Path.GetFileName(seed)}: {verdict.Kind} {verdict.ExceptionType} max {verdict.MaxRequestBytes} "
                    + $"buffer {verdict.BufferBytes} heap {verdict.HeapBytes} in {verdict.Elapsed.TotalMilliseconds:F0} ms"
            );
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{seed}: {verdict.Kind} {verdict.Message}");
            Assert.True(verdict.ExceptionType is null, $"{seed}: {verdict.ExceptionType} {verdict.Message}");
        }
    }

    [Fact]
    public void Oracle()
    {
        byte[] any = Seed("alpha-fast-q80-a20");

        byte[] outside = (byte[])any.Clone();
        outside[3] = 101;
        FuzzVerdict refused = Evaluate(HeicEncodeTarget.Target, outside);
        Assert.Equal(FuzzKind.Pass, refused.Kind);
        Assert.Equal(typeof(ArgumentOutOfRangeException).FullName, refused.ExceptionType);

        FuzzVerdict thrown = Evaluate(HeicEncodeTarget.TargetFor((_, _, _, _) => ReadPastTheRow()), any);
        Assert.Equal(FuzzKind.Crash, thrown.Kind);
        Assert.Equal(typeof(IndexOutOfRangeException).FullName, thrown.ExceptionType);

        HeicEncodeTarget.Choice choice = HeicEncodeTarget.Choose(any);
        long bound = HeicEncodeTarget.Bound(choice.Width, choice.Height, choice.Options());
        FuzzTarget Requesting(long bytes) =>
            HeicEncodeTarget.TargetFor(
                (frame, stream, options, token) =>
                {
                    AllocationHook.Report(bytes);
                    new HeicCodec().Encode([frame], stream, options, token);
                }
            );
        Assert.Equal(FuzzKind.Pass, Evaluate(Requesting(bound), any).Kind);
        FuzzVerdict overBound = Evaluate(Requesting(bound + 1), any);
        Assert.Equal(FuzzKind.Crash, overBound.Kind);
        Assert.Contains("Bound", overBound.Message, StringComparison.Ordinal);

        FuzzVerdict slow = Evaluate(HeicEncodeTarget.TargetFor((_, _, _, _) => Thread.Sleep(TimeSpan.FromSeconds(11))), any);
        Assert.Equal(FuzzKind.Hang, slow.Kind);
    }

    // A file that does not decode, and one of another size than the frame's.
    [Fact]
    public void A_file_that_does_not_read_back_fails()
    {
        byte[] any = Seed("photo-q50");
        FuzzVerdict nothing = Evaluate(HeicEncodeTarget.TargetFor((_, _, _, _) => { }), any);
        Assert.Equal(FuzzKind.Crash, nothing.Kind);
        Assert.Contains("Read back", nothing.Message, StringComparison.Ordinal);

        FuzzVerdict other = Evaluate(
            HeicEncodeTarget.TargetFor(
                (_, stream, options, token) =>
                {
                    using var small = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(8, 8, PixelFormat.Rgb8);
                    new HeicCodec().Encode([new(small)], stream, options, token);
                }
            ),
            any
        );
        Assert.Equal(FuzzKind.Crash, other.Kind);
        Assert.Contains("Read back", other.Message, StringComparison.Ordinal);
    }

    // README "Adding a target" step 5: the peak input is noise of 256 a side in Rgba16 at quality 100.
    // The encoder leaves out an alpha that is opaque at the coded depth: 65,408 of 65,535 is 255 of 255 but 1,021 of 1,023.
    [Theory]
    [InlineData(3, new byte[] { 10, 20, 30, 255 }, true)]
    [InlineData(3, new byte[] { 10, 20, 30, 254 }, false)]
    [InlineData(11, new byte[] { 1, 2, 3, 4, 5, 6, 0x80, 0xFF }, true)]
    [InlineData(17, new byte[] { 1, 2, 3, 4, 5, 6, 0x80, 0xFF }, false)]
    public void An_opaque_alpha_may_be_left_out_and_no_other(byte format, byte[] pixel, bool opaque)
    {
        byte[] input = [0, 0, format, 50, 50, 0, .. pixel];
        Assert.Equal(FuzzKind.Pass, Evaluate(HeicEncodeTarget.Target, input).Kind);

        FuzzVerdict without = Evaluate(
            HeicEncodeTarget.TargetFor(
                (_, stream, options, token) =>
                {
                    PixelFormat opaqueFormat = options.BitDepth == 10 ? PixelFormat.Rgb16 : PixelFormat.Rgb8;
                    using var plain = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(1, 1, opaqueFormat);
                    new HeicCodec().Encode([new(plain)], stream, options, token);
                }
            ),
            input
        );
        Assert.Equal(opaque ? FuzzKind.Pass : FuzzKind.Crash, without.Kind);
    }

    [Fact]
    public void Peak_input_passes_within_budget()
    {
        byte[] peak = new byte[HeicEncodeTarget.MaxFileBytes];
        new Random(38).NextBytes(peak);
        byte[] header = [255, 255, 5 + 6 * 2, 100, 100, 0];
        header.CopyTo(peak, 0);
        HeicEncodeTarget.Choice choice = HeicEncodeTarget.Choose(peak);
        Assert.Equal((256, 256, 10, false), (choice.Width, choice.Height, choice.BitDepth, choice.Fast));

        // The 10 s deadline is the campaign's, which runs a Release build; this run takes the replay theory's deadline
        // and asserts only the budgets.
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(HeicEncodeTarget.Target, peak, FuzzOracle.TheoryDeadline);
        output.WriteLine(
            $"peak: {verdict.Kind} max {verdict.MaxRequestBytes} buffer {verdict.BufferBytes} heap {verdict.HeapBytes} "
                + $"in {verdict.Elapsed.TotalMilliseconds:F0} ms"
        );
        Assert.True(verdict.Kind == FuzzKind.Pass && verdict.ExceptionType is null, $"{verdict.Kind} {verdict.Message}");
    }

    [Theory]
    [InlineData("Quality", FuzzKind.Pass)]
    [InlineData("AlphaQuality", FuzzKind.Pass)]
    [InlineData("frames", FuzzKind.Crash)]
    [InlineData(null, FuzzKind.Crash)]
    public void Only_an_invalid_option_passes(string? parameter, FuzzKind kind)
    {
        var error = new ArgumentOutOfRangeException(parameter);
        FuzzVerdict verdict = Evaluate(HeicEncodeTarget.TargetFor((_, _, _, _) => throw error), [1, 2, 3]);
        Assert.Equal(kind, verdict.Kind);
    }

    [Theory]
    [InlineData(typeof(NotSupportedException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NullReferenceException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(ImageLimitExceededException))]
    public void Every_other_exception_fails(Type type)
    {
        var error = (Exception)Activator.CreateInstance(type, "refused")!;
        FuzzVerdict verdict = Evaluate(HeicEncodeTarget.TargetFor((_, _, _, _) => throw error), [1, 2, 3]);
        Assert.Equal(FuzzKind.Crash, verdict.Kind);
    }
}

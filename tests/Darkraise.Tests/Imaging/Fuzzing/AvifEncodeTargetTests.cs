using Darkraise.Imaging.Codecs.Avif;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class AvifEncodeTargetTests(ITestOutputHelper output)
{
    private const long MiB = 1024 * 1024;

    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "avif-encode", .. parts]));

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

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget? target = FuzzTargets.Find("avif-encode");
        Assert.NotNull(target);
        Assert.Contains("src/Darkraise/Imaging/Codecs/Avif", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Serving/ServingEncoderTable.cs", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/AvifEncodeTarget.cs", target.SourcePaths);
        Assert.False(target.SelfTest);
        Assert.Null(target.Dictionary);
        // The bound of the largest frame under the largest AVIF row (speed 6, quality 50 to 89).
        Assert.Equal((long)(91.25 * 256 * 256) + 4 * MiB, target.Budgets.MaxRequest);
        Assert.Equal(
            target.Budgets.MaxRequest,
            AvifEncodeTarget.Bound(256, 256, new AvifEncoderOptions { Quality = 89, Speed = 6 })
        );
        Assert.True(File.Exists(StorePath("campaigns.jsonl")));
        Assert.True(File.Exists(StorePath("corpus", ".gitkeep")));
        Assert.True(File.Exists(StorePath("repros", ".gitkeep")));

        string[] ids = [.. FuzzTargets.All.Select(t => t.Id)];
        Assert.Equal("serving", ids[Array.IndexOf(ids, "avif-encode") - 1]);
    }

    [Fact]
    public void Header_chooses_the_encode()
    {
        // 40x24, Rgba16 at depth 12, 4:2:2, BT.2020, limited range, lossless, quality 77, speed 9, three frames.
        AvifEncodeTarget.Choice choice = AvifEncodeTarget.Choose([39, 23, 5 + 6 * 3, 1 + 3 * 2 + 12 + 24, 77, 1 + 2 * 2]);
        Assert.Equal((40, 24), (choice.Width, choice.Height));
        Assert.Equal(Darkraise.Imaging.Pixels.PixelFormat.Rgba16, choice.Format);
        Assert.Equal(12, choice.BitDepth);
        Assert.Equal(Darkraise.Imaging.Pixels.ChromaSubsampling.Y422, choice.Subsampling);
        Assert.Equal(AvifMatrix.Bt2020Ncl, choice.Matrix);
        Assert.False(choice.FullRange);
        Assert.True(choice.Lossless);
        Assert.Equal((77, 9, 3), (choice.Quality, choice.Speed, choice.Frames));

        AvifEncodeTarget.Choice empty = AvifEncodeTarget.Choose([]);
        Assert.Equal((1, 1, 1, 0, 6), (empty.Width, empty.Height, empty.Frames, empty.Quality, empty.Speed));
        Assert.Null(empty.BitDepth);
    }

    [Fact]
    public void Oracle()
    {
        string[] seeds = Seeds();
        Assert.Equal(12, seeds.Length);
        foreach (string seed in seeds)
        {
            byte[] input = File.ReadAllBytes(seed);
            Assert.True(input.Length <= 64 * 1024, $"{seed}: {input.Length} bytes");
            FuzzVerdict verdict = Evaluate(AvifEncodeTarget.Target, input);
            output.WriteLine(
                $"{Path.GetFileName(seed)}: {verdict.Kind} {verdict.ExceptionType} max {verdict.MaxRequestBytes} "
                    + $"buffer {verdict.BufferBytes} heap {verdict.HeapBytes} in {verdict.Elapsed.TotalMilliseconds:F0} ms"
            );
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{seed}: {verdict.Kind} {verdict.Message}");
            Assert.True(verdict.ExceptionType is null, $"{seed}: {verdict.ExceptionType} {verdict.Message}");
        }

        byte[] any = File.ReadAllBytes(seeds[0]);

        byte[] outside = (byte[])any.Clone();
        outside[4] = 101;
        FuzzVerdict refused = Evaluate(AvifEncodeTarget.Target, outside);
        Assert.Equal(FuzzKind.Pass, refused.Kind);
        Assert.Equal(typeof(ArgumentOutOfRangeException).FullName, refused.ExceptionType);

        FuzzVerdict thrown = Evaluate(AvifEncodeTarget.TargetFor((_, _, _, _) => ReadPastTheRow()), any);
        Assert.Equal(FuzzKind.Crash, thrown.Kind);
        Assert.Equal(typeof(IndexOutOfRangeException).FullName, thrown.ExceptionType);

        // alpha-s9-q80: 40x40 at speed 9, quality 80, whose AVIF row works in 24.5 bytes a pixel.
        Assert.Equal("alpha-s9-q80", Path.GetFileName(seeds[0]));
        AvifEncodeTarget.Choice choice = AvifEncodeTarget.Choose(any);
        long bound = AvifEncodeTarget.Bound(choice.Width, choice.Height, choice.Options());
        Assert.Equal(24 * 40 * 40 + 40 * 40 / 2 + 4 * MiB, bound);

        FuzzVerdict atBound = Evaluate(AvifEncodeTarget.TargetFor((_, _, _, _) => AllocationHook.Report(bound)), any);
        Assert.Equal(FuzzKind.Pass, atBound.Kind);

        FuzzVerdict overBound = Evaluate(AvifEncodeTarget.TargetFor((_, _, _, _) => AllocationHook.Report(bound + 1)), any);
        Assert.Equal(FuzzKind.Crash, overBound.Kind);
        Assert.Contains("Bound", overBound.Message, StringComparison.Ordinal);

        FuzzVerdict slow = Evaluate(AvifEncodeTarget.TargetFor((_, _, _, _) => Thread.Sleep(TimeSpan.FromSeconds(11))), any);
        Assert.Equal(FuzzKind.Hang, slow.Kind);
    }

    // README "Adding a target" step 5: a peak input, three frames of 256 a side in Rgba16 at speed 6 in the band of the
    // largest AVIF row.
    [Fact]
    public void Peak_input_passes_within_budget()
    {
        byte[] peak = new byte[AvifEncodeTarget.MaxFileBytes];
        new Random(38).NextBytes(peak);
        byte[] header = [255, 255, 5 + 6 * 3, 0, 89, 2 * 2];
        header.CopyTo(peak, 0);
        AvifEncodeTarget.Choice choice = AvifEncodeTarget.Choose(peak);
        Assert.Equal((256, 256, 3, 6), (choice.Width, choice.Height, choice.Frames, choice.Speed));

        // The 10 s deadline is the campaign's, which runs a Release build (about 2 s here); a Debug build takes about 6 s,
        // so this run takes the replay theory's deadline and asserts only the budgets.
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(AvifEncodeTarget.Target, peak, FuzzOracle.TheoryDeadline);
        output.WriteLine(
            $"peak: {verdict.Kind} max {verdict.MaxRequestBytes} buffer {verdict.BufferBytes} heap {verdict.HeapBytes} "
                + $"in {verdict.Elapsed.TotalMilliseconds:F0} ms"
        );
        Assert.True(verdict.Kind == FuzzKind.Pass && verdict.ExceptionType is null, $"{verdict.Kind} {verdict.Message}");
    }

    [Theory]
    [InlineData("Quality", FuzzKind.Pass)]
    [InlineData("Speed", FuzzKind.Pass)]
    [InlineData("frames", FuzzKind.Crash)]
    [InlineData(null, FuzzKind.Crash)]
    public void Only_an_invalid_option_passes(string? parameter, FuzzKind kind)
    {
        var error = new ArgumentOutOfRangeException(parameter);
        FuzzVerdict verdict = Evaluate(AvifEncodeTarget.TargetFor((_, _, _, _) => throw error), [1, 2, 3]);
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
        FuzzVerdict verdict = Evaluate(AvifEncodeTarget.TargetFor((_, _, _, _) => throw error), [1, 2, 3]);
        Assert.Equal(FuzzKind.Crash, verdict.Kind);
    }
}

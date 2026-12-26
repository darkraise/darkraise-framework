using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Gif;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Xunit;
using PixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;
using PixelFormat = Darkraise.Imaging.Pixels.PixelFormat;

namespace Darkraise.Imaging.Tests.Fuzzing;

public sealed class ServingTargetTests(ITestOutputHelper output)
{
    private const long MiB = 1024 * 1024;

    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "serving", .. parts]));

    private static FuzzVerdict Evaluate(FuzzTarget target, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(target, input, FuzzOracle.ReplayDeadline);
    }

    // A real IndexOutOfRangeException, as a Serving bug would raise it (CA2201 forbids constructing one).
    private static void ReadPastTheRow()
    {
        byte[] row = new byte[4];
        int x = row.Length;
        _ = row[x];
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget? target = FuzzTargets.Find("serving");
        Assert.NotNull(target);
        Assert.Contains("src/Darkraise/Imaging/Serving", target.SourcePaths);
        Assert.Contains("src/Darkraise/Imaging/Codecs", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/ServingTarget.cs", target.SourcePaths);
        Assert.False(target.SelfTest);
        Assert.Equal("serving.dict", target.Dictionary);
        Assert.Equal(16 * MiB, target.Budgets.MaxRequest);
        Assert.True(File.Exists(StorePath("serving.dict")));

        string[] ids = [.. FuzzTargets.All.Select(t => t.Id)];
        Assert.Equal("jxl-header", ids[Array.IndexOf(ids, "serving") - 1]);
    }

    [Fact]
    public void Oracle_passes_seeds_and_flags_faults()
    {
        string[] seeds = [.. Directory.EnumerateFiles(StorePath("seeds")).Order(StringComparer.Ordinal)];
        string[] formats = [.. seeds.Select(seed => Path.GetFileNameWithoutExtension(seed))];
        Assert.Equal(
            ["bmp", "gif", "ico", "jpeg", "jpeg2000", "jxl-peak", "jxl", "png", "pnm", "qoi", "tga", "tiff", "webp"],
            formats
        );
        foreach (string seed in seeds)
        {
            byte[] file = File.ReadAllBytes(seed);
            Assert.True(file.Length <= 64 * 1024, $"{seed}: {file.Length} bytes");
            FuzzVerdict verdict = Evaluate(ServingTarget.Target, file);
            output.WriteLine(
                $"{Path.GetFileName(seed)}: {verdict.Kind} {verdict.ExceptionType} max {verdict.MaxRequestBytes} "
                    + $"buffer {verdict.BufferBytes} heap {verdict.HeapBytes} in {verdict.Elapsed.TotalMilliseconds:F0} ms"
            );
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{seed}: {verdict.Kind} {verdict.Message}");
            // A seed that Serving refuses under the target's budget reaches none of the encode path.
            Assert.True(verdict.ExceptionType is null, $"{seed}: {verdict.ExceptionType} {verdict.Message}");
        }

        byte[] any = File.ReadAllBytes(seeds[0]);

        FuzzVerdict thrown = Evaluate(ServingTarget.TargetFor((_, _, _) => ReadPastTheRow()), any);
        Assert.Equal(FuzzKind.Crash, thrown.Kind);
        Assert.Equal(typeof(IndexOutOfRangeException).FullName, thrown.ExceptionType);

        FuzzVerdict overcap = Evaluate(ServingTarget.TargetFor((_, _, _) => AllocationHook.Report(17 * MiB)), any);
        Assert.Equal(FuzzKind.Overcap, overcap.Kind);
        Assert.Contains("MaxRequest", overcap.Message, StringComparison.Ordinal);

        FuzzVerdict slow = Evaluate(ServingTarget.TargetFor((_, _, _) => Thread.Sleep(TimeSpan.FromSeconds(11))), any);
        Assert.Equal(FuzzKind.Hang, slow.Kind);
    }

    // README "Adding a target" step 5: the heaviest input the budget admits. A 64-frame animation of 256 a side is
    // served (near the 1 MiB input ceiling); at 512 a side the decoder's share refuses it.
    [Fact]
    public void Peak_input_passes_within_budget()
    {
        byte[] peak = AnimatedGif(256, 64);
        Assert.InRange(peak.Length, 512 * 1024, ServingTarget.MaxFileBytes);
        FuzzVerdict served = Evaluate(ServingTarget.Target, peak);
        output.WriteLine(
            $"peak: {peak.Length} bytes {served.Kind} max {served.MaxRequestBytes} buffer {served.BufferBytes} "
                + $"heap {served.HeapBytes} in {served.Elapsed.TotalMilliseconds:F0} ms"
        );
        Assert.True(served.Kind == FuzzKind.Pass && served.ExceptionType is null, $"{served.Kind} {served.Message}");

        FuzzVerdict refused = Evaluate(ServingTarget.Target, AnimatedGif(512, 64, flat: true));
        Assert.Equal(FuzzKind.Pass, refused.Kind);
        Assert.Equal(typeof(ImageLimitExceededException).FullName, refused.ExceptionType);
    }

    // D17: the costliest JPEG XL source the serve admits, three 408x408 VarDCT frames with EPF, Gaborish and photon
    // noise; a larger frame exceeds the decoder's share of the budget, and a fourth frame exceeds the limits.
    [Fact]
    public void Jpeg_xl_peak_input_passes_within_budget()
    {
        byte[] peak = File.ReadAllBytes(StorePath("seeds", "jxl-peak.jxl"));
        DecodeLimits limits = ServingTarget.Limits(peak);
        Assert.Equal((4096, 4096, 3), (limits.MaxWidth, limits.MaxHeight, limits.MaxFrames));
        using (IByteSource source = ByteSource.FromMemory(peak))
        {
            ImageInfo info = new JpegXlCodec().Identify(source, limits, CancellationToken.None);
            Assert.Equal((408, 408, 3), (info.Width, info.Height, info.FrameCount));
        }

        FuzzVerdict served = Evaluate(ServingTarget.Target, peak);
        output.WriteLine(
            $"jxl peak: {peak.Length} bytes {served.Kind} max {served.MaxRequestBytes} buffer {served.BufferBytes} "
                + $"heap {served.HeapBytes} in {served.Elapsed.TotalMilliseconds:F0} ms"
        );
        Assert.True(served.Kind == FuzzKind.Pass && served.ExceptionType is null, $"{served.Kind} {served.Message}");
        Assert.True(served.Elapsed < TimeSpan.FromSeconds(20), $"{served.Elapsed.TotalMilliseconds:F0} ms");
    }

    // D17: the costliest TIFF source the serve admits, one progressive 4:2:0 JPEG strip of 1024x1024, whose decoded
    // strip and coefficient store both come out of the decoder's share; at 2048 a side the share refuses it.
    [Fact]
    public void Tiff_peak_input_passes_within_budget()
    {
        byte[] peak = ProgressiveJpegTiff(1024);
        Assert.True(peak.Length <= ServingTarget.MaxFileBytes, $"{peak.Length} bytes");
        FuzzVerdict served = Evaluate(ServingTarget.Target, peak);
        output.WriteLine(
            $"tiff peak: {peak.Length} bytes {served.Kind} max {served.MaxRequestBytes} buffer {served.BufferBytes} "
                + $"heap {served.HeapBytes} in {served.Elapsed.TotalMilliseconds:F0} ms"
        );
        Assert.True(served.Kind == FuzzKind.Pass && served.ExceptionType is null, $"{served.Kind} {served.Message}");

        FuzzVerdict refused = Evaluate(ServingTarget.Target, ProgressiveJpegTiff(2048));
        Assert.Equal(FuzzKind.Pass, refused.Kind);
        Assert.Equal(typeof(ImageLimitExceededException).FullName, refused.ExceptionType);
    }

    private static byte[] ProgressiveJpegTiff(int side)
    {
        var file = new TiffTestFile();
        file.AddProgressiveJpegPage(side);
        return file.Build();
    }

    // Frames of a gradient that moves each frame, or of one colour each (flat), so no two frames are equal; flat frames
    // keep a large side within the input ceiling.
    private static byte[] AnimatedGif(int side, int frames, bool flat = false)
    {
        var list = new List<EncodeFrame>();
        for (int f = 0; f < frames; f++)
        {
            PixelBuffer buffer = PixelBuffer.Allocate(side, side, PixelFormat.Rgba8);
            for (int y = 0; y < side; y++)
            {
                Span<byte> row = buffer.GetRow(0, y);
                for (int x = 0; x < side; x++)
                {
                    row[x * 4] = flat ? (byte)(f * 3) : (byte)((x + f) * 255 / (side + frames));
                    row[x * 4 + 1] = flat ? (byte)(255 - f * 3) : (byte)(y * 255 / side);
                    row[x * 4 + 2] = (byte)(f * 4);
                    row[x * 4 + 3] = 255;
                }
            }
            list.Add(new EncodeFrame(buffer, TimeSpan.FromMilliseconds(40)));
        }
        using var stream = new MemoryStream();
        CodecRegistry.CreateDefault().Encode("gif", list, stream, new GifEncoderOptions());
        return stream.ToArray();
    }

    [Theory]
    [InlineData(typeof(ArgumentException), "request", FuzzKind.Pass)]
    [InlineData(typeof(ArgumentException), "frame", FuzzKind.Crash)]
    [InlineData(typeof(ArgumentOutOfRangeException), "count", FuzzKind.Crash)]
    [InlineData(typeof(NullReferenceException), null, FuzzKind.Crash)]
    [InlineData(typeof(InvalidOperationException), null, FuzzKind.Crash)]
    [InlineData(typeof(ImageLimitExceededException), null, FuzzKind.Pass)]
    [InlineData(typeof(UnsupportedFormatException), null, FuzzKind.Pass)]
    [InlineData(typeof(CodecUnavailableException), null, FuzzKind.Pass)]
    [InlineData(typeof(FileFormatException), null, FuzzKind.Pass)]
    [InlineData(typeof(IOException), null, FuzzKind.Crash)]
    [InlineData(typeof(EndOfStreamException), null, FuzzKind.Crash)]
    [InlineData(typeof(OperationCanceledException), null, FuzzKind.Pass)]
    public void Only_section_three_exceptions_pass(Type type, string? parameter, FuzzKind kind)
    {
        Exception error =
            type == typeof(ArgumentException) ? new ArgumentException("refused", parameter)
            : type == typeof(ArgumentOutOfRangeException) ? new ArgumentOutOfRangeException(parameter)
            : type == typeof(FileFormatException) ? new FileFormatException("refused")
            : (Exception)Activator.CreateInstance(type, "refused")!;
        FuzzVerdict verdict = Evaluate(ServingTarget.TargetFor((_, _, _) => throw error), [1, 2, 3]);
        Assert.Equal(kind, verdict.Kind);
    }

    [Fact]
    public void A_codec_fault_is_a_crash()
    {
        var fault = new CodecFaultException("gif", new InvalidOperationException("a push session fault"));
        FuzzVerdict verdict = Evaluate(ServingTarget.TargetFor((_, _, _) => throw fault), [1, 2, 3]);
        Assert.Equal(FuzzKind.Crash, verdict.Kind);
    }
}

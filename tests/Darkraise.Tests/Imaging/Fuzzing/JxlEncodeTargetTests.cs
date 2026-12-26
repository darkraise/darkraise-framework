using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.JpegXl;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Testing.Fuzzing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Fuzzing;

// The store's seeds/ hold the JPEGs of conformance/jpeg (jpeg-*) and of conformance/jpeg-xl-encode (encode-*), and
// pictures behind the target's header: one of each format, an animation, two of two groups and one of one pixel.
public sealed class JxlEncodeTargetTests(ITestOutputHelper output)
{
    private static string StorePath(params string[] parts) =>
        VerificationAssets.Path(Path.Combine(["fuzz", "jxl-encode", .. parts]));

    private static FuzzVerdict Evaluate(FuzzTarget target, byte[] input)
    {
        using var oracle = new FuzzOracle();
        return oracle.Evaluate(target, input, FuzzOracle.ReplayDeadline);
    }

    private static FuzzTarget WithPicture(JxlEncodeTarget.EncodePicture encode) =>
        JxlEncodeTarget.TargetFor(encode, (_, _, _, _) => throw new InvalidOperationException("no JPEG is due"));

    private static FuzzTarget WithJpeg(JxlEncodeTarget.RecompressJpeg recompress) =>
        JxlEncodeTarget.TargetFor((_, _, _, _) => throw new InvalidOperationException("no picture is due"), recompress);

    private static string[] Seeds() => [.. Directory.EnumerateFiles(StorePath("seeds")).Order(StringComparer.Ordinal)];

    private static byte[] Seed(string name) => File.ReadAllBytes(StorePath("seeds", name));

    private static byte[] Encoded(EncodeFrame frame, EncoderOptions options)
    {
        using var stream = new MemoryStream();
        new JpegXlCodec().Encode([frame], stream, options, CancellationToken.None);
        return stream.ToArray();
    }

    // A real IndexOutOfRangeException, as an encoder bug would raise it (CA2201 forbids constructing one).
    private static void ReadPastTheRow()
    {
        byte[] row = new byte[4];
        int x = row.Length;
        _ = row[x];
    }

    [Fact]
    public void Registered_with_its_store()
    {
        FuzzTarget? target = FuzzTargets.Find("jxl-encode");
        Assert.NotNull(target);
        Assert.Contains("src/Darkraise/Imaging/Codecs/JpegXl", target.SourcePaths);
        Assert.Contains("tests/Darkraise.Imaging.Testing/Fuzzing/JxlEncodeTarget.cs", target.SourcePaths);
        Assert.Equal(target.SourcePaths.Count, target.SourcePaths.Distinct().Count());
        Assert.False(target.SelfTest);
        Assert.Null(target.Dictionary);

        RegisteredAsset asset = VerificationAssets.Locate().Register.ById("fuzz.jxl-encode");
        Assert.Equal(AssetKind.Corpus, asset.Kind);
        Assert.Equal("fuzz/jxl-encode/**", asset.PathGlob);
        Assert.Equal(AssetStorage.Git, asset.Storage);
        Assert.True(File.Exists(StorePath("campaigns.jsonl")));
        Assert.True(File.Exists(StorePath("corpus", ".gitkeep")));
        Assert.True(File.Exists(StorePath("repros", ".gitkeep")));

        string[] ids = [.. FuzzTargets.All.Select(t => t.Id)];
        Assert.Equal("jxl-jbrd", ids[Array.IndexOf(ids, "jxl-encode") - 1]);
    }

    [Fact]
    public void Header_chooses_the_encode()
    {
        // 40x280, Rgba16, a second frame, effort 6, distance 3.5, orientation 6.
        JxlEncodeTarget.Choice choice = JxlEncodeTarget.Choose([39, 23, 7 + 10, 3 + 6, 35, 5 + 128]);
        Assert.Equal((40, 280, 2), (choice.Width, choice.Height, choice.Frames));
        Assert.Equal(PixelFormat.Rgba16, choice.Format);
        Assert.Equal((6, false, 3.5f, 6), (choice.Effort, choice.Lossless, choice.Distance, choice.Orientation));
        JpegXlEncoderOptions options = choice.Options();
        Assert.Equal((false, 3.5f, 6), (options.Lossless, options.Distance, options.Effort));

        JxlEncodeTarget.Choice empty = JxlEncodeTarget.Choose([]);
        Assert.Equal((1, 1, 1, PixelFormat.Gray8), (empty.Width, empty.Height, empty.Frames, empty.Format));
        Assert.Equal((3, true, 1), (empty.Effort, empty.Lossless, empty.Orientation));

        Assert.Equal(
            new JpegXlCodec().EncodeFormats.ToHashSet(),
            Enumerable.Range(0, 10).Select(i => JxlEncodeTarget.Choose([0, 0, (byte)i]).Format).ToHashSet()
        );

        // The largest picture is one frame, and three of a third of it are three.
        Assert.Equal(1, JxlEncodeTarget.Choose([254, 255, 10 * 2, 0, 0, 128]).Frames);
        Assert.Equal(3, JxlEncodeTarget.Choose([169, 255, 10 * 2, 0, 0, 0]).Frames);
    }

    [Fact]
    public void Every_seed_passes()
    {
        string[] seeds = Seeds();
        Assert.Equal(69, seeds.Length);
        Assert.Equal(55, seeds.Count(seed => File.ReadAllBytes(seed)[0] == JxlEncodeTarget.JpegMarker));
        foreach (string seed in seeds)
        {
            byte[] input = File.ReadAllBytes(seed);
            Assert.True(input.Length <= 64 * 1024, $"{seed}: {input.Length} bytes");
            FuzzVerdict verdict = Evaluate(JxlEncodeTarget.Target, input);
            output.WriteLine(
                $"{Path.GetFileName(seed)}: {verdict.Kind} {verdict.ExceptionType} max {verdict.MaxRequestBytes} "
                    + $"buffer {verdict.BufferBytes} heap {verdict.HeapBytes} in {verdict.Elapsed.TotalMilliseconds:F0} ms"
            );
            Assert.True(verdict.Kind == FuzzKind.Pass, $"{seed}: {verdict.Kind} {verdict.Message}");
            if (input[0] != JxlEncodeTarget.JpegMarker)
            {
                Assert.True(verdict.ExceptionType is null, $"{seed}: {verdict.ExceptionType} {verdict.Message}");
            }
        }
    }

    // Lossless, lossy with alpha, an animation and a JPEG, each with a wrong file in place of the encoder's.
    [Fact]
    public void A_file_that_does_not_come_back_fails()
    {
        byte[] exact = Seed("rgba16-lossless-e7");
        byte[] lossy = Seed("rgba8-lossy-e5");
        byte[] animation = Seed("rgba8-animation-lossy-e5");
        byte[] jpeg = Seed("encode-gray8.jpg");

        void Fails(FuzzTarget target, byte[] input, string message)
        {
            FuzzVerdict verdict = Evaluate(target, input);
            Assert.Equal(FuzzKind.Crash, verdict.Kind);
            Assert.Contains(message, verdict.Message, StringComparison.Ordinal);
        }

        Fails(WithPicture((_, _, _, _) => { }), exact, "Read back: MalformedFileException");
        Fails(
            WithPicture(
                (frames, stream, options, token) =>
                {
                    frames[0].Buffer.GetRow(0, 7)[20] ^= 1;
                    byte[] file = Encoded(frames[0], options);
                    frames[0].Buffer.GetRow(0, 7)[20] ^= 1;
                    stream.Write(file);
                }
            ),
            exact,
            "Read back: row 7 of frame 0 is another one."
        );
        // The bytes of a BGRA picture stored as if they were RGBA.
        Fails(
            WithPicture(
                (frames, stream, options, token) =>
                {
                    Darkraise.Imaging.Pixels.PixelBuffer bgra = frames[0].Buffer;
                    using var rgba = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(bgra.Width, bgra.Height, PixelFormat.Rgba8);
                    for (int y = 0; y < bgra.Height; y++)
                        bgra.GetRow(0, y).CopyTo(rgba.GetRow(0, y));
                    stream.Write(Encoded(new(rgba), options));
                }
            ),
            Seed("bgra8-lossless-e5"),
            "Read back: row 0 of frame 0 is another one."
        );
        Fails(
            WithPicture(
                (frames, stream, options, token) =>
                {
                    frames[0].Buffer.GetRow(0, 3)[4 * 30 + 3] ^= 1;
                    byte[] file = Encoded(frames[0], options);
                    frames[0].Buffer.GetRow(0, 3)[4 * 30 + 3] ^= 1;
                    stream.Write(file);
                }
            ),
            lossy,
            "Read back: row 3 of frame 0 is another one."
        );
        Fails(
            WithPicture((frames, stream, options, token) => stream.Write(Encoded(frames[0], options))),
            animation,
            "Read back: 1 frames of 3."
        );
        Fails(
            WithJpeg(
                (source, stream, options, token) =>
                {
                    stream.WriteByte(0);
                    return false;
                }
            ),
            jpeg,
            "A refused JPEG left 1 bytes."
        );
        Fails(
            WithJpeg(
                (_, stream, options, token) =>
                {
                    using IByteSource other = ByteSource.FromMemory(Seed("encode-photo-420.jpg"));
                    return new JpegXlCodec().TryRecompressJpeg(other, stream, options, new DecodeLimits(), token);
                }
            ),
            jpeg,
            "Read back: another JPEG than the one that went in."
        );
        Fails(
            WithJpeg(
                (_, stream, options, token) =>
                {
                    using var small = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(8, 8, PixelFormat.Rgb8);
                    stream.Write(Encoded(new(small), options));
                    return true;
                }
            ),
            jpeg,
            "Read back: the file holds no JPEG."
        );
    }

    [Fact]
    public void Oracle()
    {
        byte[] any = Seed("rgba8-lossy-e5");
        foreach ((int at, byte value) in ((int, byte)[])[(3, 6 + 5), (4, 0), (4, 200), (4, 255)])
        {
            byte[] outside = (byte[])any.Clone();
            outside[at] = value;
            FuzzVerdict refused = Evaluate(JxlEncodeTarget.Target, outside);
            Assert.Equal(FuzzKind.Pass, refused.Kind);
            Assert.Equal(typeof(ArgumentOutOfRangeException).FullName, refused.ExceptionType);
        }

        FuzzVerdict thrown = Evaluate(WithPicture((_, _, _, _) => ReadPastTheRow()), any);
        Assert.Equal(FuzzKind.Crash, thrown.Kind);
        Assert.Equal(typeof(IndexOutOfRangeException).FullName, thrown.ExceptionType);

        FuzzVerdict bad = Evaluate(WithPicture((_, _, _, _) => throw new MalformedFileException("refused")), any);
        Assert.Equal(FuzzKind.Crash, bad.Kind);
        FuzzVerdict badJpeg = Evaluate(WithJpeg((source, _, _, _) => throw new MalformedFileException("refused")), [0xFF, 0xD8]);
        Assert.Equal(FuzzKind.Pass, badJpeg.Kind);

        FuzzVerdict slow = Evaluate(WithPicture((_, _, _, _) => Thread.Sleep(TimeSpan.FromSeconds(11))), any);
        Assert.Equal(FuzzKind.Hang, slow.Kind);
    }

    // README "Adding a target" step 5: noise of the most pixels, lossless and lossy at the slowest effort, and a JPEG of
    // noise at the pixel limit. The 10 s deadline is the campaign's, which runs a Release build; these runs take the
    // replay theory's deadline and assert only the budgets.
    [Theory]
    [InlineData("lossless", 4)]
    [InlineData("lossy", 4 + 6)]
    public void Peak_pictures_pass_within_budget(string name, byte effort)
    {
        byte[] peak = new byte[JxlEncodeTarget.MaxFileBytes];
        new Random(38).NextBytes(peak);
        byte[] header = [254, 255, 7, effort, 1, 128];
        header.CopyTo(peak, 0);
        JxlEncodeTarget.Choice choice = JxlEncodeTarget.Choose(peak);
        Assert.Equal((255, 512, 1, 7), (choice.Width, choice.Height, choice.Frames, choice.Effort));

        Passes(name, peak);
    }

    [Fact]
    public void The_peak_JPEG_passes_within_budget()
    {
        using var noise = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(512, 512, PixelFormat.Rgb8);
        var random = new Random(39);
        for (int y = 0; y < noise.Height; y++)
        {
            random.NextBytes(noise.GetRow(0, y));
        }

        using var jpeg = new MemoryStream();
        new Darkraise.Imaging.Codecs.Jpeg.JpegCodec().Encode(
            [new(noise)],
            jpeg,
            new Darkraise.Imaging.Codecs.Jpeg.JpegEncoderOptions { Quality = 98, Subsampling = ChromaSubsampling.Y444 },
            CancellationToken.None
        );
        // Bytes after the image end, which the file keeps, make the length one of effort 7.
        while (jpeg.Length % 5 != 4)
        {
            jpeg.WriteByte(0);
        }

        Assert.True(jpeg.Length <= JxlEncodeTarget.MaxFileBytes, $"{jpeg.Length} bytes");
        Passes("jpeg", jpeg.ToArray());
    }

    private void Passes(string name, byte[] input)
    {
        using var oracle = new FuzzOracle();
        FuzzVerdict verdict = oracle.Evaluate(JxlEncodeTarget.Target, input, FuzzOracle.TheoryDeadline);
        output.WriteLine(
            $"{name}, {input.Length} bytes: {verdict.Kind} max {verdict.MaxRequestBytes} buffer {verdict.BufferBytes} "
                + $"heap {verdict.HeapBytes} in {verdict.Elapsed.TotalMilliseconds:F0} ms"
        );
        Assert.True(verdict.Kind == FuzzKind.Pass && verdict.ExceptionType is null, $"{verdict.Kind} {verdict.Message}");
    }

    [Theory]
    [InlineData("Distance", FuzzKind.Pass)]
    [InlineData("Effort", FuzzKind.Pass)]
    [InlineData("frames", FuzzKind.Crash)]
    [InlineData(null, FuzzKind.Crash)]
    public void Only_an_invalid_option_passes(string? parameter, FuzzKind kind)
    {
        var error = new ArgumentOutOfRangeException(parameter);
        Assert.Equal(kind, Evaluate(WithPicture((_, _, _, _) => throw error), [1, 2, 3]).Kind);
    }

    [Theory]
    [InlineData(typeof(NotSupportedException))]
    [InlineData(typeof(InvalidOperationException))]
    [InlineData(typeof(NullReferenceException))]
    [InlineData(typeof(OperationCanceledException))]
    [InlineData(typeof(ImageLimitExceededException))]
    public void Every_other_exception_of_a_picture_fails(Type type)
    {
        var error = (Exception)Activator.CreateInstance(type, "refused")!;
        Assert.Equal(FuzzKind.Crash, Evaluate(WithPicture((_, _, _, _) => throw error), [1, 2, 3]).Kind);
    }
}

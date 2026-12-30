using System.Buffers.Binary;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs;

// What holds across BMP, ICO, CUR, TGA, PNM and QOI, checked on the files of their five decode corpora through the
// default registry's codecs.
[Trait("Category", "Conformance")]
public sealed class SimpleFormatsCrossTests
{
    private const int Threads = 8;
    private const int Rounds = 16;

    private static readonly CodecRegistry Registry = CodecRegistry.CreateDefault();

    private static readonly Lazy<Dictionary<string, ConformanceManifest>> Manifests = new(() =>
        SimpleCorpus.Formats.ToDictionary(format => format, SimpleCorpus.LoadManifest, StringComparer.Ordinal)
    );

    private static ReadOnlySpan<byte> LfsPointer => "version https://git-lfs.github.com/spec/v1"u8;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static IEnumerable<TheoryDataRow<string, string>> DecodeCases() => Cases(row => row.Outcome == "decode");

    // Every manifest case that is damaged or refused, then every file of an excluded entry the corpus holds.
    public static IEnumerable<TheoryDataRow<string, string>> DamagedCases() =>
        Cases(row => row.Outcome == "refuse" || row.Warnings is { Count: > 0 })
            .Concat(
                SimpleCorpus.Formats.SelectMany(format =>
                    SimpleCorpus
                        .LoadSource(format)
                        .Excluded.SelectMany(entry =>
                            Directory.EnumerateFiles(SimpleCorpus.Path(format, "cases"), entry.Id + ".*")
                        )
                        .Order(StringComparer.Ordinal)
                        .Select(path => Row(format, Path.Combine("cases", Path.GetFileName(path))))
                )
            );

    private static IEnumerable<TheoryDataRow<string, string>> Cases(Func<ConformanceCase, bool> wanted) =>
        SimpleCorpus.Formats.SelectMany(format =>
            Manifests.Value[format].Cases.Where(wanted).Select(row => Row(format, row.Input))
        );

    private static TheoryDataRow<string, string> Row(string format, string input) =>
        new(format, input) { TestDisplayName = $"{format}/{Path.GetFileNameWithoutExtension(input)}" };

    private static byte[] Load(string format, string input)
    {
        string path = SimpleCorpus.Path(format, input);
        if (!File.Exists(path))
            Assert.Skip($"corpus not generated: {input}");
        byte[] file = File.ReadAllBytes(path);
        if (file.AsSpan().StartsWith(LfsPointer))
            Assert.Skip($"LFS object not fetched: {input}");
        return file;
    }

    // The codec the default registry holds for a corpus file: the icon corpus has both icons and cursors.
    private static IImageCodec CodecFor(string format, string input)
    {
        string id = format == "ico" && input.EndsWith(".cur", StringComparison.Ordinal) ? "cur" : format;
        return Registry.Find(id, CodecCapabilities.Decode) ?? throw new InvalidOperationException($"no decoder for {id}");
    }

    // Spec section 3's Identify paragraph and Contracts' warning codes: a warning the layout of the file gives, which
    // Identify reports too. Damage a decode meets inside compressed or plain-text pixel data is found only by decoding.
    private static bool IsStructural(ConformanceCase row, DecodeWarning warning)
    {
        bool Has(params string[] groups) => row.Groups?.Any(groups.Contains) == true;
        return warning.Code switch
        {
            "ico.truncated" or "ico.corrupt-entry" => true,
            "bmp.truncated" => !Has("rle4", "rle8", "rle24"),
            "tga.truncated" => !Has("type9", "type10", "type11"),
            "pnm.truncated" => !Has("p1", "p2", "p3"),
            _ => false,
        };
    }

    // The byte ranges Identify may read, as (start, end) pairs: spec section 3's Identify paragraph.
    private static List<(long Start, long End)> IdentifyRanges(string format, ConformanceCase row, byte[] file)
    {
        uint U32(int offset) => offset + 4 <= file.Length ? BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(offset)) : 0;
        var ranges = new List<(long, long)>();
        switch (format)
        {
            case "bmp":
                ranges.Add((0, 2048));
                // A 124-byte header's profile, whose offset counts from the header's first byte.
                if (U32(14) == 124 && U32(14 + 116) != 0)
                    ranges.Add((14 + U32(14 + 112), 14L + U32(14 + 112) + U32(14 + 116)));
                // A PNG or JPEG payload: the pixel data, which its own codec identifies.
                if (row.Groups?.Any(group => group is "png" or "jpeg") == true)
                    ranges.Add((U32(10), file.Length));
                break;
            case "ico":
                int count = file.Length >= 6 ? BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4)) : 0;
                ranges.Add((0, 6 + (16L * count)));
                for (int entry = 0; entry < count; entry++)
                    ranges.Add((U32(6 + (16 * entry) + 12), U32(6 + (16 * entry) + 12) + 40L));
                break;
            case "tga":
                ranges.Add((0, 18));
                ranges.Add((file.Length - 26, file.Length));
                break;
            case "pnm":
                ranges.Add((0, 65_536));
                break;
            case "qoi":
                ranges.Add((0, 14));
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(format), format, null);
        }
        return ranges;
    }

    [Theory]
    [MemberData(nameof(DecodeCases))]
    public void Identify_agrees_with_decode_on_every_case(string format, string input)
    {
        ConformanceCase row = Manifests.Value[format].Cases.First(c => c.Input == input);
        byte[] file = Load(format, input);
        string extension = Path.GetExtension(input);
        using IByteSource source = ByteSource.FromMemory(file);

        ImageInfo identified = Registry.Identify(source, extensionHint: extension);
        ImageInfo decoded = Registry.Decode(source, new DecodeRequest(), new MemoryPixelSink(), extension, Ct);

        Assert.NotNull(identified.FrameCount);
        Assert.Equal(
            (decoded.FormatId, decoded.Width, decoded.Height, decoded.PixelFormat, decoded.FrameCount),
            (identified.FormatId, identified.Width, identified.Height, identified.PixelFormat, identified.FrameCount)
        );
        Assert.Equal(decoded.Warnings.Where(warning => IsStructural(row, warning)), identified.Warnings);

        IImageCodec codec = CodecFor(format, input);
        Assert.Equal(codec.Format.Id, identified.FormatId);
        using var recording = new RecordingByteSource(ByteSource.FromMemory(file));
        codec.Identify(recording, DecodeLimits.Default, Ct);
        var ranges = IdentifyRanges(format, row, file);
        Assert.NotEmpty(recording.Reads);
        Assert.All(
            recording.Reads,
            read =>
                Assert.True(
                    ranges.Any(range => read.Offset >= range.Start && read.Offset + read.Count <= range.End),
                    $"Identify read {read.Count} bytes at {read.Offset}, outside {string.Join(", ", ranges)}"
                )
        );
    }

    [Theory]
    [MemberData(nameof(DamagedCases))]
    public void Damaged_and_refused_cases_fail_only_with_typed_exceptions(string format, string input)
    {
        byte[] file = Load(format, input);
        IImageCodec codec = CodecFor(format, input);

        // The codec is called directly: the registry would wrap any other exception in a FileFormatException.
        Typed(() => codec.Identify(ByteSource.FromMemory(file), DecodeLimits.Default, Ct));
        Typed(() => codec.Decode(ByteSource.FromMemory(file), new DecodeRequest(), new MemoryPixelSink(), Ct));
        Typed(() => codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), new Frames(), Ct));
    }

    private static void Typed(Action call)
    {
        try
        {
            call();
        }
        catch (Exception ex) when (ex is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException) { }
    }

    [Theory]
    [InlineData("bmp")]
    [InlineData("ico")]
    [InlineData("cur")]
    [InlineData("tga")]
    [InlineData("pnm")]
    [InlineData("qoi")]
    public void Parallel_decodes_equal_serial_decodes(string id)
    {
        IImageCodec codec = Registry.Find(id, CodecCapabilities.Decode)!;
        string format = id == "cur" ? "ico" : id;
        // The corpus holds five cursors that decode, so the eight threads take the codec's files in rotation there.
        byte[][] distinct =
        [
            .. Manifests
                .Value[format]
                .Cases.Where(row => row.Outcome == "decode" && ReferenceEquals(CodecFor(format, row.Input), codec))
                .OrderBy(row => row.Id, StringComparer.Ordinal)
                .Take(Threads)
                .Select(row => Load(format, row.Input)),
        ];
        Assert.True(distinct.Length >= (id == "cur" ? 5 : Threads), $"{id}: {distinct.Length} corpus files decode");
        byte[][] files = [.. Enumerable.Range(0, Threads).Select(thread => distinct[thread % distinct.Length])];
        byte[][][] serial = [.. files.Select(file => Pixels(codec, file))];

        var parallel = new byte[Threads][][][];
        var failures = new Exception?[Threads];
        using var start = new Barrier(Threads);
        var threads = new Thread[Threads];
        for (int index = 0; index < Threads; index++)
        {
            int thread = index;
            threads[thread] = new Thread(() =>
            {
                try
                {
                    start.SignalAndWait(Ct);
                    parallel[thread] = [.. Enumerable.Range(0, Rounds).Select(_ => Pixels(codec, files[thread]))];
                }
                catch (Exception ex)
                {
                    failures[thread] = ex;
                }
            });
            threads[thread].Start();
        }
        foreach (Thread thread in threads)
            thread.Join();

        Assert.All(failures, failure => Assert.Null(failure));
        for (int thread = 0; thread < Threads; thread++)
            Assert.All(parallel[thread], frames => Assert.Equal(serial[thread], frames));
    }

    // A caller that casts the list back to an array or a list must not be able to rewrite what Encode checks.
    [Theory]
    [InlineData("bmp")]
    [InlineData("ico")]
    [InlineData("cur")]
    [InlineData("tga")]
    [InlineData("pnm")]
    [InlineData("qoi")]
    [InlineData("tiff")]
    [InlineData("avif")]
    [InlineData("heic")]
    public void EncodeFormats_cannot_be_written_through(string id)
    {
        IImageCodec codec = Registry.Find(id, CodecCapabilities.Encode)!;

        Assert.NotEmpty(codec.EncodeFormats);
        Assert.IsNotType<PixelFormat[]>(codec.EncodeFormats);
        Assert.False(codec.EncodeFormats is IList<PixelFormat> { IsReadOnly: false });
    }

    // Every frame's pixels, in frame order.
    private static byte[][] Pixels(IImageCodec codec, byte[] file)
    {
        var frames = new Frames();
        codec.DecodeFrames(ByteSource.FromMemory(file), new DecodeRequest(), frames, default);
        Assert.NotEmpty(frames.Sinks);
        return [.. frames.Sinks.Select(sink => sink.Pixels)];
    }

    private sealed class Frames : IFrameSink
    {
        public List<MemoryPixelSink> Sinks { get; } = [];

        public IPixelSink? BeginFrame(int index, TimeSpan delay)
        {
            Sinks.Add(new MemoryPixelSink());
            return Sinks[^1];
        }
    }
}

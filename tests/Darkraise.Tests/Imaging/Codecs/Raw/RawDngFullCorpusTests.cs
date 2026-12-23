using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Formats.Raw;
using Darkraise.Imaging.Formats.Raw.Correction;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;

namespace Darkraise.Tests.Imaging.Codecs.Raw;

// The nightly corpus conformance/raw-dng-full: whole files of cameras, phones and converters, and the DNG SDK's samples. Its
// cases/ are fetched by generate.py raw-dng-full --materialize; until then every row skips.
[Trait("Category", "Corpus")]
public class RawDngFullCorpusTests(ITestOutputHelper output)
{
    private const string Name = "raw-dng-full";

    private static readonly Lazy<Dictionary<string, JsonElement>> s_cases = new(() =>
        JsonDocument
            .Parse(File.ReadAllBytes(VerificationAssets.Path($"conformance/{Name}/cases.json")))
            .RootElement.GetProperty("cases")
            .EnumerateArray()
            .ToDictionary(row => row.GetProperty("id").GetString()!, StringComparer.Ordinal)
    );

    public static TheoryData<string> Ids => [.. s_cases.Value.Keys];

    [Fact]
    public void The_corpus_lists_every_file() =>
        Assert.Equal(
            (35, 29, 34, 32),
            (
                s_cases.Value.Count,
                s_cases.Value.Values.Count(row => row.GetProperty("samples").TryGetProperty("sha256", out _)),
                s_cases.Value.Values.Count(row => row.TryGetProperty("linear", out _)),
                s_cases.Value.Values.Count(row => row.TryGetProperty("facts", out _))
            )
        );

    // The stored samples by their hash, or by probes where they are lossy; probes of the linear picture; the colours.
    [Theory]
    [MemberData(nameof(Ids))]
    public void A_camera_file_matches_its_references(string id)
    {
        JsonElement row = s_cases.Value[id];
        using IByteSource source = Open(row);
        using RawFrame frame = new DngReader().ReadFrame(source, RawCorpusCase.Context(workers: 4));

        JsonElement samples = row.GetProperty("samples");
        Assert.Equal(Shape(samples), (frame.Width, frame.Height, frame.Channels));
        Assert.Equal(samples.GetProperty("kind").GetString() == "F32", frame.IsFloat);
        double stored = WorstProbe(samples, (x, y) => frame.IsFloat ? frame.FloatRow(y)[x] : frame.Row(y)[x]);
        AssertWithin("samples", samples, stored);
        if (samples.TryGetProperty("sha256", out JsonElement hash))
            Assert.Equal(hash.GetString(), Hash(frame));

        double colours = row.TryGetProperty("facts", out JsonElement facts) ? WorstFact(id, facts, frame.Facts.Color) : 0;
        double linear = 0;
        if (row.TryGetProperty("linear", out JsonElement expected))
        {
            using RawPicture picture = RawLinearizer.Linearize(frame, RawCorpusCase.Context(workers: 4));
            Assert.Equal(Shape(expected), (picture.Width, picture.Height, picture.Channels));
            linear = WorstProbe(expected, (x, y) => picture.Row(y)[x]);
            AssertWithin("linear", expected, linear);
        }

        output.WriteLine($"{id}: samples off by {stored}, linear by {linear}, colours by {colours:G2}");
    }

    // From the file to the sink, by the public decoder.
    [Theory]
    [MemberData(nameof(Ids))]
    public void A_camera_file_decodes_to_the_size_its_reader_states(string id)
    {
        using IByteSource source = Open(s_cases.Value[id]);
        SizeI size = new DngReader().ReadSize(source, RawCorpusCase.Context());
        var sink = new CountingSink();

        new RawDecoder().DecodeCameraSpace(source, DecodeLimits.Default, sink, TestContext.Current.CancellationToken);

        Assert.Equal(size, sink.Size);
        Assert.Equal(size.Height, sink.Rows);
        // The SDK's small samples are of one colour.
        if (!id.StartsWith("sdk-", StringComparison.Ordinal))
            Assert.True(sink.IsVaried, "every pixel is the same");
    }

    private static IByteSource Open(JsonElement row)
    {
        string file = $"{Name}/{row.GetProperty("file").GetString()}";
        switch (MetadataCorpus.SourceAvailability(file))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }

        return ByteSource.FromFile(VerificationAssets.Path("conformance/" + file));
    }

    private static (int Width, int Height, int Channels) Shape(JsonElement stage) =>
        (stage.GetProperty("width").GetInt32(), stage.GetProperty("height").GetInt32(), stage.GetProperty("channels").GetInt32());

    private static string Hash(RawFrame frame)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < frame.Height; y++)
            hash.AppendData(frame.IsFloat ? MemoryMarshal.AsBytes(frame.FloatRow(y)) : MemoryMarshal.AsBytes(frame.Row(y)));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    // The samples of every channel at eight columns of six rows, row by row.
    private static double WorstProbe(JsonElement stage, Func<int, int, double> sample)
    {
        (int width, int height, int channels) = Shape(stage);
        double[] probes = Numbers(stage, "probes");
        Assert.Equal(6 * 8 * channels, probes.Length);
        double worst = 0;
        for (int i = 0; i < probes.Length; i++)
        {
            (int column, int row) = (i / channels % 8, i / channels / 8);
            int x = (2 * column + 1) * width / 16;
            int y = (2 * row + 1) * height / 12;
            worst = Math.Max(worst, Math.Abs(sample(x * channels + i % channels, y) - probes[i]));
        }

        return worst;
    }

    private static double WorstFact(string id, JsonElement facts, RawCameraColor color)
    {
        // LibRaw gives its own spelling of a camera's name, so the two are not compared.
        Assert.NotEqual("", color.Model);
        double worst = Math.Max(Worst("preMul", color.PreMul), Worst("rgbCam", color.RgbCam));
        // The scanner's file states its balance as a white point, which LibRaw does not read.
        if (id != "plustek-opticfilm-8100")
            worst = Math.Max(worst, Worst("camMul", color.CamMul));
        AssertWithin("facts", facts, worst);
        return worst;

        double Worst(string name, float[] actual)
        {
            double[] expected = Numbers(facts, name);
            Assert.Equal(expected.Length, actual.Length);
            return expected.Zip(actual, (want, got) => Math.Abs(want - got)).Max();
        }
    }

    private static double[] Numbers(JsonElement of, string name) =>
        [.. of.GetProperty(name).EnumerateArray().Select(number => number.GetDouble())];

    private static void AssertWithin(string stage, JsonElement expected, double worst) =>
        Assert.True(
            worst <= expected.GetProperty("tolerance").GetDouble(),
            $"{stage}: off by {worst}, {expected.GetProperty("tolerance")} allowed"
        );

    private sealed class CountingSink : IPixelSink
    {
        private ulong? _first;

        public SizeI Size { get; private set; }

        public int Rows { get; private set; }

        public bool IsVaried { get; private set; }

        public void Begin(ImageHeader header) => Size = header.Size;

        public void WriteRows(int plane, int y, int rowCount, ReadOnlySpan<byte> rows, int stride)
        {
            Assert.Equal(Rows, y);
            Rows += rowCount;
            ReadOnlySpan<ulong> pixels = MemoryMarshal.Cast<byte, ulong>(rows[..(Size.Width * sizeof(ulong))]);
            _first ??= pixels[0];
            IsVaried |= pixels.ContainsAnyExcept(_first.Value);
        }
    }
}

using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The AV1 decoder's planes against the references of av1-streams (dav1d's, cross-checked against libaom's when the
// corpus was generated): each shown frame's size, depth and layout, and the MD5 of its Y, U and V planes before film
// grain and with it. Every decode row is a case. Every refusal row (an inter frame, more than one spatial layer, more
// than eight frames in a temporal unit, a corrupt stream) throws its exception type.
[Trait("Category", "Conformance")]
public sealed class Av1StreamConformanceTests
{
    private const string Corpus = "av1-streams";

    // The commit rows and the nightly av1-streams-full rows (the libaom test vectors among them, owner choice 1).
    public static TheoryData<string, string> Cases() =>
        AvifCorpus.Rows(Corpus, c => c.GetProperty("expected").GetProperty("outcome").GetString() == "decode");

    [Theory]
    [MemberData(nameof(Cases))]
    public void Frames_equal_the_reference_planes(string corpusName, string id)
    {
        using var corpus = AvifCorpus.Load(corpusName);
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        byte[] file = AvifCorpus.ReadFile(corpusName, corpus, row);
        Assert.Equal(row.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(file)));

        var decoder = new Av1Decoder();
        var shown = new List<Av1DecodedFrame>();
        foreach (byte[] unit in IvfFile.Units(file))
            shown.AddRange(decoder.Decode(unit, 0, unit.Length, CancellationToken.None));

        JsonElement[] frames = [.. row.GetProperty("frames").EnumerateArray()];
        Assert.True(frames.Length == shown.Count, $"{id}: {shown.Count} frames shown, expected {frames.Length}");
        for (int i = 0; i < frames.Length; i++)
        {
            JsonElement expected = frames[i];
            Av1Picture picture = shown[i].Picture;
            string where = $"{id} frame {i}";
            Assert.Equal(expected.GetProperty("width").GetInt32(), picture.Y.Width);
            Assert.Equal(expected.GetProperty("height").GetInt32(), picture.Y.Height);
            Assert.Equal(expected.GetProperty("depth").GetInt32(), picture.Y.BitDepth);
            Assert.Equal(expected.GetProperty("layout").GetString(), Layout(picture.Layout));
            AssertPlanes(picture, expected.GetProperty("noGrain"), $"{where} without grain");
            AssertPlanes(shown[i].WithFilmGrain(CancellationToken.None), expected.GetProperty("grain"), $"{where} with grain");
        }
    }

    private static void AssertPlanes(Av1Picture picture, JsonElement planes, string where)
    {
        Assert.True(Md5(picture.Y) == planes.GetProperty("y").GetString(), $"{where}: Y differs");
        Assert.True(Md5(picture.U) == planes.GetProperty("u").GetString(), $"{where}: U differs");
        Assert.True(Md5(picture.V) == planes.GetProperty("v").GetString(), $"{where}: V differs");
    }

    public static TheoryData<string, string> Refusals() =>
        AvifCorpus.Rows(Corpus, c => c.GetProperty("expected").GetProperty("outcome").GetString() == "exception");

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Refusals_throw_the_expected_exception(string corpusName, string id)
    {
        using var corpus = AvifCorpus.Load(corpusName);
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        byte[] file = AvifCorpus.ReadFile(corpusName, corpus, row);
        Assert.Equal(row.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(file)));
        string expected = row.GetProperty("expected").GetProperty("exception").GetString()!;

        var decoder = new Av1Decoder();
        Exception? thrown = Record.Exception(() =>
        {
            foreach (byte[] unit in IvfFile.Units(file))
                decoder.Decode(unit, 0, unit.Length, CancellationToken.None);
        });

        Assert.True(thrown is not null, $"{id}: decoded, expected {expected}");
        Assert.True(thrown.GetType().Name == expected, $"{id}: {thrown.GetType().Name} ({thrown.Message}), expected {expected}");
    }

    // D3: OBUs outside the chosen operating point are dropped, and one the sequence lacks selects operating point 0, as
    // libaom's read_sequence_header_obu does. quebec's three operating points hold three, two and one spatial layers.
    [Theory]
    [InlineData(0, 1436, 730)]
    [InlineData(1, 718, 366)]
    [InlineData(2, 360, 182)]
    [InlineData(3, 1436, 730)]
    [InlineData(31, 1436, 730)]
    public void The_operating_point_selects_the_layers(int operatingPoint, int width, int height)
    {
        byte[] file = Layered();
        var decoder = new Av1Decoder(operatingPoint);

        Av1Picture picture = Assert.Single(decoder.Decode(file, 0, file.Length, CancellationToken.None)).Picture;
        Assert.Equal((width, height), (picture.Y.Width, picture.Y.Height));
        Assert.Equal((width, height), First(new Av1Decoder(operatingPoint), file));
    }

    [Theory]
    [InlineData(0, 360, 182)]
    [InlineData(1, 718, 366)]
    [InlineData(2, 1436, 730)]
    public void A_layer_can_be_chosen(int layer, int width, int height)
    {
        byte[] file = Layered();
        var decoder = new Av1Decoder { Layer = layer };

        Av1Picture picture = Assert.Single(decoder.Decode(file, 0, file.Length, CancellationToken.None)).Picture;
        Assert.Equal((width, height), (picture.Y.Width, picture.Y.Height));
        Assert.Equal((width, height), First(new Av1Decoder { Layer = layer }, file));
    }

    [Fact]
    public void A_layer_that_is_missing_is_refused()
    {
        byte[] file = Layered();
        var decoder = new Av1Decoder { Layer = 3 };

        Assert.Throws<MalformedFileException>(() => decoder.Decode(file, 0, file.Length, CancellationToken.None));
        Assert.Null(new Av1Decoder { Layer = 3 }.ReadFirstShown(file));
    }

    private static (int Width, int Height) First(Av1Decoder decoder, byte[] file)
    {
        (_, int width, int height) = decoder.ReadFirstShown(file)!.Value;
        return (width, height);
    }

    private static byte[] Layered()
    {
        using var corpus = AvifCorpus.Load(Corpus);
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == "av1avif-Xiph-quebec_3layer_op2--item-1");
        return File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
    }

    private static string Layout(Av1ChromaLayout layout) =>
        layout switch
        {
            Av1ChromaLayout.Mono => "400",
            Av1ChromaLayout.Y420 => "420",
            Av1ChromaLayout.Y422 => "422",
            _ => "444",
        };

    // avif_reference's plane MD5: the samples row by row, one byte each at 8 bits, two little-endian bytes above.
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Security",
        "CA5351:Do Not Use Broken Cryptographic Algorithms",
        Justification = "The corpus references are MD5s, as libaom's and dav1d's tools print them."
    )]
    private static string? Md5(Av1Plane? plane)
    {
        if (plane is null)
            return null;
        int bytes = plane.BitDepth > 8 ? 2 : 1;
        var data = new byte[plane.Samples.Length * bytes];
        for (int i = 0; i < plane.Samples.Length; i++)
        {
            data[i * bytes] = (byte)plane.Samples[i];
            if (bytes == 2)
                data[i * bytes + 1] = (byte)(plane.Samples[i] >> 8);
        }

        return Convert.ToHexStringLower(MD5.HashData(data));
    }
}

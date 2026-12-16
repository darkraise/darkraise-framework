using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Decoding;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The AV1 decoder's planes against the references of av1-streams (dav1d's, cross-checked against libaom's when the
// corpus was generated): each shown frame's size, depth and layout, and the MD5 of its Y, U and V planes before film
// grain. A case is a row here once every tool its blocks use is decoded; Pending names the tools a later phase adds
// and empties as they land. Every refusal row (an inter frame, more than one spatial layer, more than eight frames in a
// temporal unit, a corrupt stream) throws its exception type.
[Trait("Category", "Conformance")]
public sealed class Av1StreamConformanceTests
{
    private const string Corpus = "av1-streams";

    // Tools (uses keys) and case classes the decoder does not decode yet, with the phase of the plan that adds them.
    private static readonly Dictionary<string, int> Pending = new(StringComparer.Ordinal) { ["intrabc"] = 8, ["film-grain"] = 9 };

    public static TheoryData<string> Cases()
    {
        using var corpus = AvifCorpus.Load(Corpus);
        return [.. corpus.Cases.Where(Decoded).Select(c => c.GetProperty("id").GetString()!)];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Frames_equal_the_reference_planes(string id)
    {
        using var corpus = AvifCorpus.Load(Corpus);
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        byte[] file = File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
        Assert.Equal(row.GetProperty("sha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(file)));

        var decoder = new Av1Decoder();
        var shown = new List<Av1Picture>();
        foreach (byte[] unit in IvfFile.Units(file))
            shown.AddRange(decoder.Decode(unit, 0, unit.Length, CancellationToken.None).Select(f => f.Picture));

        JsonElement[] frames = [.. row.GetProperty("frames").EnumerateArray()];
        Assert.True(frames.Length == shown.Count, $"{id}: {shown.Count} frames shown, expected {frames.Length}");
        for (int i = 0; i < frames.Length; i++)
        {
            JsonElement expected = frames[i];
            Av1Picture picture = shown[i];
            string where = $"{id} frame {i}";
            Assert.Equal(expected.GetProperty("width").GetInt32(), picture.Y.Width);
            Assert.Equal(expected.GetProperty("height").GetInt32(), picture.Y.Height);
            Assert.Equal(expected.GetProperty("depth").GetInt32(), picture.Y.BitDepth);
            Assert.Equal(expected.GetProperty("layout").GetString(), Layout(picture.Layout));
            JsonElement planes = expected.GetProperty("noGrain");
            Assert.True(Md5(picture.Y) == planes.GetProperty("y").GetString(), $"{where}: Y differs");
            Assert.True(Md5(picture.U) == planes.GetProperty("u").GetString(), $"{where}: U differs");
            Assert.True(Md5(picture.V) == planes.GetProperty("v").GetString(), $"{where}: V differs");
        }
    }

    public static TheoryData<string> Refusals()
    {
        using var corpus = AvifCorpus.Load(Corpus);
        return
        [
            .. corpus
                .Cases.Where(c => c.GetProperty("expected").GetProperty("outcome").GetString() == "exception")
                .Select(c => c.GetProperty("id").GetString()!),
        ];
    }

    [Theory]
    [MemberData(nameof(Refusals))]
    public void Refusals_throw_the_expected_exception(string id)
    {
        using var corpus = AvifCorpus.Load(Corpus);
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        byte[] file = File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));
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

    // A decode row whose tools and classes are all decoded.
    private static bool Decoded(JsonElement row)
    {
        if (row.GetProperty("expected").GetProperty("outcome").GetString() != "decode")
            return false;
        IEnumerable<string> uses = row.TryGetProperty("uses", out JsonElement u) ? u.EnumerateObject().Select(p => p.Name) : [];
        return !uses.Concat(AvifCorpus.Classes(row)).Any(Pending.ContainsKey);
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

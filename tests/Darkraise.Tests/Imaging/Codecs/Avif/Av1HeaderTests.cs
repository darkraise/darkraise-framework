using System.Text.Json;
using System.Text.Json.Nodes;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// The OBU, sequence header and frame header readers against av1_headers.py: every av1-streams case (each avif-decode
// item and sample payload among them) reads to the record av1-vectors/av1-headers.json holds for it, and a case
// av1_headers.py refuses is malformed here too.
public sealed class Av1HeaderTests
{
    public static TheoryData<string> Cases()
    {
        using var corpus = AvifCorpus.Load("av1-streams");
        return [.. corpus.Cases.Select(c => c.GetProperty("id").GetString()!)];
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void Headers_equal_the_av1_headers_record(string id)
    {
        using var corpus = AvifCorpus.Load("av1-streams");
        JsonElement row = corpus.Cases.Single(c => c.GetProperty("id").GetString() == id);
        JsonElement vector = Av1Vectors.Load("av1-headers").Single(v => v.GetProperty("id").GetString() == id);
        Assert.Equal(row.GetProperty("sha256").GetString(), vector.GetProperty("sha256").GetString());
        byte[] file = File.ReadAllBytes(Path.Combine(corpus.Directory, row.GetProperty("file").GetString()!));

        if (vector.TryGetProperty("error", out _))
        {
            Assert.Throws<MalformedFileException>(() => Av1HeaderRecord.Read(file));
            return;
        }

        JsonNode expected = JsonNode.Parse(vector.GetProperty("record").GetRawText())!;
        JsonObject actual = Av1HeaderRecord.Read(file);
        var frames = (JsonArray)actual["frames"]!;
        if (frames.Count > 0 && frames[^1]!.AsObject().ContainsKey("inter"))
        {
            // The walk stopped at the first inter frame: compare the record up to it.
            var all = (JsonArray)expected["frames"]!;
            expected["frames"] = new JsonArray([.. all.Take(frames.Count).Select(f => f!.DeepClone())]);
            expected.AsObject().Remove("units");
            expected.AsObject().Remove("sequence_changes");
            actual.Remove("units");
        }

        string? difference = FirstDifference(expected, actual, "record");
        Assert.True(difference is null, difference);
    }

    [Fact]
    public void Every_case_has_a_record()
    {
        using var corpus = AvifCorpus.Load("av1-streams");
        string[] cases = [.. corpus.Cases.Select(c => c.GetProperty("id").GetString()!).Order(StringComparer.Ordinal)];
        string[] records =
        [
            .. Av1Vectors.Load("av1-headers").Select(v => v.GetProperty("id").GetString()!).Order(StringComparer.Ordinal),
        ];
        Assert.Equal(cases, records);
    }

    [Theory]
    [InlineData(8, (int)Av1ChromaLayout.Y420, true)]
    [InlineData(10, (int)Av1ChromaLayout.Y444, false)]
    [InlineData(12, (int)Av1ChromaLayout.Y422, true)]
    [InlineData(8, (int)Av1ChromaLayout.Mono, false)]
    public void Reads_the_encoders_sequence_header(int depth, int layout, bool still)
    {
        var settings = new Av1EncodeSettings
        {
            BitDepth = depth,
            Layout = (Av1ChromaLayout)layout,
            StillPicture = still,
        };
        byte[] obu = Av1SequenceHeader.Write(settings, new SizeI(1000, 300));
        Obu header = ObuReader.Read(obu, 0);
        Assert.Equal(ObuType.SequenceHeader, header.Type);
        Assert.Equal(obu.Length, header.End);
        SequenceHeader s = SequenceHeaderReader.Read(obu.AsSpan(header.PayloadOffset, header.PayloadLength));
        Assert.Equal(depth, s.BitDepth);
        Assert.Equal(still, s.ReducedStillPictureHeader);
        Assert.Equal((1000, 300), (s.MaxFrameWidth, s.MaxFrameHeight));
        Assert.Equal(Av1SequenceHeader.Subsampling((Av1ChromaLayout)layout), (s.SubsamplingX, s.SubsamplingY));
        Assert.Equal((Av1ChromaLayout)layout == Av1ChromaLayout.Mono, s.MonoChrome);
    }

    [Fact]
    public void Obu_rules_follow_libaom()
    {
        Assert.Throws<MalformedFileException>(() => ObuReader.Read([0x8A, 0x00], 0));
        Assert.Throws<MalformedFileException>(() => ObuReader.Read([0x32, 0x05, 0x00], 0));
        Assert.Throws<MalformedFileException>(() =>
            ObuReader.Read([0x32, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x80, 0x00], 0)
        );
        Assert.Throws<MalformedFileException>(() => ObuReader.Read([0x32, 0x80, 0x80, 0x80, 0x80, 0x10], 0));
        Assert.Throws<MalformedFileException>(() => ObuReader.Read([0x36], 0));

        Obu extended = ObuReader.Read([0x36, 0b0100_1000, 0x01, 0x00], 0);
        Assert.Equal(
            (6, 2, 1, 3, 1),
            (extended.Type, extended.TemporalId, extended.SpatialId, extended.PayloadOffset, extended.PayloadLength)
        );
        // libaom refuses an OBU without a length, which the binding to MP4 files allows for the last of a sample.
        Obu last = ObuReader.Read([0x30, 0x01, 0x02], 0);
        Assert.Equal((6, 1, 2), (last.Type, last.PayloadOffset, last.PayloadLength));
        Assert.True(ObuReader.InOperatingPoint(extended, 0));
        Assert.True(ObuReader.InOperatingPoint(extended, (1 << 2) | (1 << 9)));
        Assert.False(ObuReader.InOperatingPoint(extended, (1 << 2) | (1 << 8)));
    }

    [Fact]
    public void Sequence_header_rules_follow_libaom()
    {
        byte[] payload = EncoderSequencePayload();
        Assert.NotNull(SequenceHeaderReader.Read(payload));

        byte[] profile3 = (byte[])payload.Clone();
        profile3[0] = (byte)((profile3[0] & 0x1F) | (3 << 5));
        Assert.Throws<UnsupportedFormatException>(() => SequenceHeaderReader.Read(profile3));

        byte[] padded = [.. payload, 0x00, 0x00];
        Assert.NotNull(SequenceHeaderReader.Read(padded));
        Assert.Throws<MalformedFileException>(() => SequenceHeaderReader.Read([.. payload, 0x01]));

        byte[] noTrailingBit = (byte[])payload.Clone();
        noTrailingBit[^1] = 0;
        Assert.ThrowsAny<FileFormatException>(() => SequenceHeaderReader.Read(noTrailingBit));
        Assert.Throws<MalformedFileException>(() => SequenceHeaderReader.Read(payload.AsSpan(0, 3)));
    }

    // A reduced still picture's sequence header payload from the encoder: profile 0, 8-bit 4:2:0, 64x64.
    private static byte[] EncoderSequencePayload()
    {
        var settings = new Av1EncodeSettings
        {
            BitDepth = 8,
            Layout = Av1ChromaLayout.Y420,
            StillPicture = true,
        };
        byte[] obu = Av1SequenceHeader.Write(settings, new SizeI(64, 64));
        Obu header = ObuReader.Read(obu, 0);
        return obu.AsSpan(header.PayloadOffset, header.PayloadLength).ToArray();
    }

    // The path and values of the first difference between two records, or null when they are equal.
    private static string? FirstDifference(JsonNode? expected, JsonNode? actual, string path)
    {
        switch (expected)
        {
            case JsonObject e when actual is JsonObject a:
                foreach (string key in e.Select(p => p.Key).Union(a.Select(p => p.Key)).Order(StringComparer.Ordinal))
                {
                    if (!e.ContainsKey(key) || !a.ContainsKey(key))
                        return $"{path}.{key}: {(e.ContainsKey(key) ? "missing from" : "not in")} the reader's record";
                    string? inner = FirstDifference(e[key], a[key], $"{path}.{key}");
                    if (inner is not null)
                        return inner;
                }

                return null;
            case JsonArray e when actual is JsonArray a:
                if (e.Count != a.Count)
                    return $"{path}: {e.Count} entries expected, {a.Count} read ({a.ToJsonString()})";
                for (int i = 0; i < e.Count; i++)
                {
                    string? inner = FirstDifference(e[i], a[i], $"{path}[{i}]");
                    if (inner is not null)
                        return inner;
                }

                return null;
            default:
                string want = expected?.ToJsonString() ?? "null";
                string got = actual?.ToJsonString() ?? "null";
                return want == got ? null : $"{path}: expected {want}, read {got}";
        }
    }
}

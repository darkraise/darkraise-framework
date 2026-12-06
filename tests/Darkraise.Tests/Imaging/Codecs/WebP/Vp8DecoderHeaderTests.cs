using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

public sealed class Vp8DecoderHeaderTests
{
    private static string Corpus(string relative) => VerificationAssets.Path(Path.Combine("conformance", "webp", relative));

    private static readonly Lazy<ConformanceManifest> Manifest = new(() => ConformanceManifest.Load(Corpus("manifest.json")));

    // A simple-format still's VP8 data as libwebp's WebPDecode hands it to the VP8 decoder (DecodeInto): from the
    // payload to the end of the input, its pad byte and any later chunk included.
    private static byte[] StillData(string id)
    {
        byte[] file = File.ReadAllBytes(Corpus($"cases/{id}.webp"));
        Assert.True(file.AsSpan(12, 4).SequenceEqual("VP8 "u8), $"{id} is not a simple-format VP8 still");
        return file[20..];
    }

    private static Vp8Decoder Open(byte[] data, bool cutOff = false, DecodeLimits? limits = null)
    {
        long charged = 0;
        return new Vp8Decoder(data, cutOff, limits ?? DecodeLimits.Default, ref charged);
    }

    // Every macroblock row parsed; the segments the macroblocks use.
    private static HashSet<int> ParseAll(Vp8Decoder decoder)
    {
        var segments = new HashSet<int>();
        while (decoder.RowsParsed < decoder.Header.MacroblockHeight)
        {
            Assert.True(decoder.ParseNextRow());
            foreach (Vp8Macroblock block in decoder.Macroblocks)
                segments.Add(block.Segment);
        }
        return segments;
    }

    public static TheoryData<string> HeaderCases()
    {
        var data = new TheoryData<string>();
        foreach (var row in Manifest.Value.Cases)
            if (
                row.Id.StartsWith("lossy-seg", StringComparison.Ordinal)
                || row.Id.StartsWith("lossy-filter-", StringComparison.Ordinal)
                || row.Id.StartsWith("lossy-part", StringComparison.Ordinal)
            )
                data.Add(row.Id);
        return data;
    }

    // lossy-seg<n>: cwebp -segments n, which writes n distinct (quantiser, filter strength) sets, the unused slots
    // repeating segment 0's; a small image need not use them all (lossy-seg4's six macroblocks use segments 0, 2
    // and 3, as libwebp parses them), so every macroblock's segment is below n. lossy-filter-<kind>-s<k>: -strong or -nostrong with
    // -f 60 and -sharpness k, so filtering is on (the level is the encoder's choice from the strength). lossy-part<n>:
    // n token partitions.
    [Theory]
    [MemberData(nameof(HeaderCases))]
    public void Header_fields(string id)
    {
        Vp8FrameHeader header = Vp8Decoder.ReadHeader(StillData(id));
        if (id.StartsWith("lossy-seg", StringComparison.Ordinal))
        {
            int segments = int.Parse(id["lossy-seg".Length..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(segments > 1, header.UseSegment);
            Assert.Equal(
                segments,
                header.SegmentQuantizers.Zip(header.SegmentFilterStrengths).Take(header.UseSegment ? 4 : 1).Distinct().Count()
            );
            Assert.All(ParseAll(Open(StillData(id))), segment => Assert.InRange(segment, 0, segments - 1));
        }
        else if (id.StartsWith("lossy-filter-", StringComparison.Ordinal))
        {
            Assert.Equal(id.Contains("simple", StringComparison.Ordinal) ? 1 : 2, header.FilterType);
            Assert.Equal(id.Contains("simple", StringComparison.Ordinal), header.SimpleFilter);
            Assert.InRange(header.FilterLevel, 1, 63);
            Assert.Equal(id[^1] - '0', header.Sharpness);
        }
        else
        {
            int partitions = int.Parse(id["lossy-part".Length..], System.Globalization.CultureInfo.InvariantCulture);
            Assert.Equal(partitions, header.Partitions.Length);
            ParseAll(Open(StillData(id)));
        }
    }

    // vp8-mb0.json: webp_reference --dump-mb0 of lossy-q50-m4, libwebp's VP8MBData of each macroblock of row 0.
    [Fact]
    public void Modes_and_tokens_match_libwebp()
    {
        string fixturePath = Path.Combine("tests", "Darkraise.Tests", "Imaging", "Codecs", "WebP", "vp8-mb0.json");
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, fixturePath)))
            dir = Path.GetDirectoryName(dir);
        using JsonDocument fixture = JsonDocument.Parse(
            File.ReadAllBytes(
                Path.Combine(dir ?? throw new DirectoryNotFoundException("no tests folder above the tests"), fixturePath)
            )
        );
        JsonElement.ArrayEnumerator expected = fixture.RootElement.GetProperty("macroblocks").EnumerateArray();

        Vp8Decoder decoder = Open(StillData("lossy-q50-m4"));
        Assert.True(decoder.ParseNextRow());
        Assert.Equal(expected.Count(), decoder.Macroblocks.Length);
        int x = 0;
        foreach (JsonElement mb in expected)
        {
            Vp8Macroblock block = decoder.Macroblocks[x];
            ReadOnlySpan<byte> modes = decoder.Modes.AsSpan(16 * x, 16);
            Assert.Equal(mb.GetProperty("ySegment").GetInt32(), block.Segment);
            Assert.Equal(mb.GetProperty("isI4x4").GetBoolean(), block.IsI4x4);
            Assert.Equal(mb.GetProperty("ymode").GetInt32(), block.IsI4x4 ? Vp8Decoder.BPred : modes[0]);
            if (block.IsI4x4)
                Assert.Equal(mb.GetProperty("imodes").EnumerateArray().Select(m => (byte)m.GetInt32()), modes.ToArray());
            else
                Assert.Equal(JsonValueKind.Null, mb.GetProperty("imodes").ValueKind);
            Assert.Equal(mb.GetProperty("uvmode").GetInt32(), block.UvMode);
            Assert.Equal(mb.GetProperty("skip").GetBoolean(), block.SkipFlag);
            Assert.Equal(
                mb.GetProperty("coeffs").EnumerateArray().Select(c => (short)c.GetInt32()),
                decoder
                    .Coefficients.AsSpan(Vp8Decoder.CoefficientsPerMacroblock * x, Vp8Decoder.CoefficientsPerMacroblock)
                    .ToArray()
            );
            x++;
        }
    }

    public static TheoryData<string> EndOfDataProbes()
    {
        var data = new TheoryData<string>();
        foreach (var row in Manifest.Value.Cases)
            if (row.Id.StartsWith("r17-m-vp8-", StringComparison.Ordinal))
                data.Add(row.Id);
        return data;
    }

    // Row (m): libwebp decodes the probe or refuses it (the manifest's outcome); the decoder refuses exactly those,
    // through its header or a row's end of data. trim1-3 need bytes past the trimmed partition: the zero byte
    // VP8LoadFinalBytes feeds before eof, and the pad byte of an odd chunk.
    [Theory]
    [MemberData(nameof(EndOfDataProbes))]
    public void End_of_data_verdict(string id)
    {
        bool refused = Manifest.Value.Cases.Single(c => c.Id == id).Outcome == "refuse";
        byte[] data = StillData(id);
        if (refused)
            Assert.Throws<MalformedFileException>(() => ParseAll(Open(data)));
        else
            ParseAll(Open(data));
    }

    // The same probes cut: a cut frame stops at the row its token partition ends in, where a complete one is refused.
    [Fact]
    public void Cut_frame_stops_where_a_complete_one_is_refused()
    {
        byte[] data = StillData("r17-m-vp8-trim8");
        Vp8Decoder decoder = Open(data, cutOff: true);
        while (decoder.ParseNextRow()) { }
        Assert.InRange(decoder.RowsParsed, 0, decoder.Header.MacroblockHeight - 1);
    }

    // libwebp's end of data at the byte, which the row (m) trims do not pin: the 1-based read at whose start eof is
    // set, for zero-filled partitions of 1 to 12 bytes, measured with libwebp 1.6.0's VP8InitBitReader and VP8GetBit
    // (an empty partition is at its end before any read).
    [Theory]
    [InlineData(128, new[] { 3, 11, 19, 27, 35, 43, 51, 59, 67, 75, 83, 91 })]
    [InlineData(200, new[] { 4, 27, 49, 71, 93, 116, 138, 160, 183, 205, 227, 249 })]
    public void Reader_end_of_data_boundary(int probability, int[] endingRead)
    {
        Assert.True(new Vp8Decoder.Vp8BitReader([]).End);
        byte[] zeros = new byte[12];
        for (int length = 1; length <= endingRead.Length; length++)
        {
            var reader = new Vp8Decoder.Vp8BitReader(zeros.AsSpan(0, length));
            for (int read = 1; read < endingRead[length - 1]; read++)
                reader.GetBit(probability);
            Assert.False(reader.End, $"{length} bytes: at its end before read {endingRead[length - 1]}");
            reader.GetBit(probability);
            Assert.True(reader.End, $"{length} bytes: not at its end after read {endingRead[length - 1]}");
        }
    }

    [Fact]
    public void Refusals()
    {
        byte[] parts = StillData("lossy-part2");
        Vp8FrameHeader header = Vp8Decoder.ReadHeader(parts);
        // The first token partition's size, past the data: clipped, which leaves the last partition empty.
        byte[] pastChunk = (byte[])parts.Clone();
        int sizes = 10 + header.FirstPartitionSize;
        pastChunk[sizes] = pastChunk[sizes + 1] = pastChunk[sizes + 2] = 0xff;
        var refusal = Assert.Throws<MalformedFileException>(() => Vp8Decoder.ReadHeader(pastChunk));
        Assert.Contains("holds no data", refusal.Message, StringComparison.Ordinal);
        Assert.Throws<MalformedFileException>(() => Open(pastChunk, cutOff: true));

        byte[] inter = (byte[])parts.Clone();
        inter[0] |= 1;
        Assert.Throws<UnsupportedFormatException>(() => Vp8Decoder.ReadHeader(inter));

        byte[] version4 = (byte[])parts.Clone();
        version4[0] = (byte)((version4[0] & ~0x0e) | (4 << 1));
        Assert.Throws<UnsupportedFormatException>(() => Vp8Decoder.ReadHeader(version4));

        // Partition 0 longer than the data after the frame header.
        Assert.Throws<MalformedFileException>(() => Vp8Decoder.ReadHeader(parts.AsSpan(0, 10 + header.FirstPartitionSize - 1)));
    }

    [Fact]
    public void Constructor_counts_and_charges()
    {
        byte[] data = StillData("lossy-q50-m4");
        Vp8FrameHeader header = Vp8Decoder.ReadHeader(data);
        long needed = Vp8Decoder.WorkingBytes(header.MacroblockWidth, header.FilterType);

        int before = WebPCodec.BitstreamDecodersCreated;
        long charged = 100;
        _ = new Vp8Decoder(data, false, DecodeLimits.Default, ref charged);
        Assert.Equal(before + 1, WebPCodec.BitstreamDecodersCreated);
        Assert.Equal(100 + needed, charged);

        long full = 100;
        var limits = DecodeLimits.Default with { MaxDecompressedBytes = 100 + needed - 1 };
        Assert.Throws<ImageLimitExceededException>(() => new Vp8Decoder(data, false, limits, ref full));
        Assert.Equal(100, full);
    }
}

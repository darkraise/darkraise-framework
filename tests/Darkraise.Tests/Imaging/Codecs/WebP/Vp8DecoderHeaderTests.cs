using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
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

    // A 32x16 key frame, two 16x16 DC macroblocks, whose header sets every coefficient probability to 255, then
    // tokenBytes bytes of 0xff: each coefficient reads its longest path, so a macroblock costs several kilobytes.
    private static byte[] CostlyFrame(int tokenBytes)
    {
        var partition0 = new System.Buffers.ArrayBufferWriter<byte>();
        var encoder = new Darkraise.IO.Compression.BoolEncoder(partition0);
        encoder.WriteLiteral(0, 2); // colour space, clamp type
        encoder.WriteLiteral(0, 1); // no segments
        encoder.WriteLiteral(0, 1 + 6 + 3 + 1); // filter: complex, level 0, sharpness 0, no deltas
        encoder.WriteLiteral(0, 2); // one token partition
        encoder.WriteLiteral(10, 7); // base quantiser
        encoder.WriteLiteral(0, 5); // no quantiser deltas
        encoder.WriteLiteral(0, 1); // update_proba
        ReadOnlySpan<byte> update = Vp8Tables.CoefficientUpdateProbabilities;
        for (int i = 0; i < update.Length; i++)
        {
            encoder.WriteBool(true, update[i]);
            encoder.WriteLiteral(255, 8);
        }
        encoder.WriteLiteral(0, 1); // no skip probability
        for (int x = 0; x < 2; x++)
        {
            encoder.WriteBool(true, 145); // 16x16
            encoder.WriteBool(false, 156);
            encoder.WriteBool(false, 163); // DC_PRED
            encoder.WriteBool(false, 142); // chroma DC_PRED
        }
        encoder.Flush();
        int size = partition0.WrittenCount;
        uint tag = ((uint)size << 5) | (1 << 4);
        byte[] header = [(byte)tag, (byte)(tag >> 8), (byte)(tag >> 16), 0x9d, 0x01, 0x2a, 32, 0, 16, 0];
        return [.. header, .. partition0.WrittenSpan, .. Enumerable.Repeat((byte)0xff, tokenBytes)];
    }

    // libwebp's verdict on each, from webp_reference --incremental of the frame in a RIFF whose chunk declares 5,000
    // more bytes (checked for every size from 2,100 to 2,200 bytes): the first macroblock costs about 3.5 KB, so it
    // ends the data. Until a macroblock is parsed, idec's unread count is the token bytes plus the frame header and
    // the partition 0 bytes its reader loaded (CopyParts0Data): 2,121 bytes suspend, 2,122 pass MAX_MB_SIZE and are
    // refused (BITSTREAM_ERROR). With 6,000 the first macroblock is parsed and the second ends the data with fewer
    // than 4,096 bytes past the reader: libwebp suspends.
    [Theory]
    [InlineData(2121, false)]
    [InlineData(2122, true)]
    [InlineData(6000, false)]
    public void Cut_one_partition_frame_past_max_macroblock_size(int tokenBytes, bool refused)
    {
        Vp8Decoder decoder = Open(CostlyFrame(tokenBytes), cutOff: true);
        if (refused)
            Assert.Throws<MalformedFileException>(() => decoder.ParseNextRow());
        else
            Assert.False(decoder.ParseNextRow());
    }

    // libwebp's load position (buf - start) after a number of probability-128 reads of a zero partition, measured with
    // libwebp 1.6.0's VP8InitBitReader and VP8GetBit: chunks of 7 bytes while 8 are left, then single bytes.
    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(1, 260, 1)]
    [InlineData(5, 2, 1)]
    [InlineData(5, 9, 2)]
    [InlineData(5, 40, 5)]
    [InlineData(8, 40, 7)]
    [InlineData(8, 60, 8)]
    [InlineData(9, 60, 9)]
    [InlineData(15, 60, 14)]
    [InlineData(15, 120, 15)]
    [InlineData(16, 120, 16)]
    [InlineData(22, 120, 21)]
    [InlineData(22, 200, 22)]
    [InlineData(30, 10, 7)]
    [InlineData(30, 200, 28)]
    [InlineData(30, 260, 30)]
    public void Bytes_loaded_match_libwebp(int length, int reads, int loaded)
    {
        var reader = new Vp8Decoder.Vp8BitReader(new byte[length]);
        for (int read = 0; read < reads; read++)
            reader.GetBit(128);
        Assert.Equal(loaded, Vp8Decoder.LibWebPBytesLoaded(length, reader.LastReadStart));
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

    // A still's payload as DecodeInto hands it on, with tail bytes after the chunk: every byte read whole, or only the
    // windows FromPayload reads. Both decode the same pixels or refuse with the same message. "moved" points the first
    // token partition's size past the chunk, so the second partition starts inside the tail.
    [Theory]
    [InlineData("lossy-q50-m4", false)]
    [InlineData("lossy-part4", false)]
    [InlineData("lossy-part4", true)]
    public void A_windowed_payload_decodes_as_the_whole(string id, bool moved)
    {
        byte[] chunk = StillData(id);
        byte[] data = new byte[chunk.Length + 300_000];
        chunk.CopyTo(data, 0);
        new Random(7).NextBytes(data.AsSpan(chunk.Length));
        Vp8FrameHeader header = Vp8Decoder.ReadHeader(chunk);
        if (moved)
        {
            int sizes = 10 + header.FirstPartitionSize;
            int size = 200_000;
            (data[sizes], data[sizes + 1], data[sizes + 2]) = ((byte)size, (byte)(size >> 8), (byte)(size >> 16));
        }

        (byte[]? Pixels, string? Refusal) Decode(Func<Vp8Decoder> open)
        {
            try
            {
                Vp8Decoder decoder = open();
                byte[] rgba = new byte[decoder.Header.Width * decoder.Header.Height * 4];
                decoder.DecodeRgba(rgba, decoder.Header.Width * 4, CancellationToken.None);
                return (rgba, null);
            }
            catch (MalformedFileException e)
            {
                return (null, e.Message);
            }
        }

        long read = 0;
        var whole = Decode(() => Open(data));
        var windowed = Decode(() =>
        {
            long charged = 0;
            return Vp8Decoder.FromPayload(
                data.Length,
                (offset, count) =>
                {
                    read += count;
                    return data[offset..(offset + count)];
                },
                DecodeLimits.Default,
                ref charged
            );
        });
        Assert.Equal(whole.Refusal, windowed.Refusal);
        Assert.Equal(whole.Pixels, windowed.Pixels);
        Assert.True(read < chunk.Length + 100_000, $"{read} bytes read of {data.Length}");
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
        Assert.Throws<LimitExceededException>(() => new Vp8Decoder(data, false, limits, ref full));
        Assert.Equal(100, full);
    }
}

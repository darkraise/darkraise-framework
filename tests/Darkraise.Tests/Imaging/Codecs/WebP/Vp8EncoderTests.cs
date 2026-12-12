using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// The VP8 encoder's coding loops against libwebp: the final block of stages/<case>.vp8.json is the state
// webp_encode_reference --dump-vp8 records as VP8EncWrite starts.
public sealed class Vp8EncoderTests
{
    // The analysis's cases, plus two whose one segment leaves StatLoop's pass with no header cost, so libwebp returns
    // before finalizing the probabilities (their dumps' first pass runs on into the final one, so the analysis tests
    // leave them out).
    public static TheoryData<string> StageCases()
    {
        TheoryData<string> cases = Vp8EncoderAnalysisTests.StageCases();
        cases.Add("photo-lossy-q100-m0");
        cases.Add("size-7x3-lossy-q0-m0");
        return cases;
    }

    // The final pass's decisions and coefficient probabilities, each segment's filter level, the frame's filter
    // header, the skip probability and every partition size.
    [Theory]
    [MemberData(nameof(StageCases))]
    public void Final_stage_matches_libwebp(string id)
    {
        (JsonElement root, WebPEncodeCase row) = Vp8EncoderAnalysisTests.Fixture(id);
        JsonElement final = root.GetProperty("final");

        Vp8EncContext enc = Vp8Encoder.Code(
            Vp8EncoderAnalysisTests.Picture(row),
            row.Quality,
            row.Effort,
            CancellationToken.None
        );
        byte[] payload = Vp8Encoder.Write(enc);

        Assert.Equal(final.GetProperty("modesSha256").GetString(), ModesSha256(enc));
        Assert.Equal(final.GetProperty("probasSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(enc.Proba.Coeffs)));
        Assert.Equal(
            [.. final.GetProperty("filterLevels").EnumerateArray().Select(e => e.GetInt32())],
            enc.Dqm.Take(enc.SegmentHdr.NumSegments).Select(d => d.FStrength)
        );
        Assert.Equal(final.GetProperty("filterLevel").GetInt32(), enc.FilterHdr.Level);
        Assert.Equal(final.GetProperty("simple").GetInt32() != 0, enc.FilterHdr.Simple);
        Assert.Equal(final.GetProperty("sharpness").GetInt32(), enc.FilterHdr.Sharpness);
        Assert.Equal(final.GetProperty("skipProba").GetInt32(), enc.Proba.UseSkipProba ? enc.Proba.SkipProba : -1);
        Assert.Equal(
            [.. final.GetProperty("partitionSizes").EnumerateArray().Select(e => e.GetInt32())],
            PartitionSizes(payload, enc.NumParts)
        );
    }

    // Import checks EncodeRows as each macroblock row starts, in the analysis and in every coding pass: StatLoop then
    // the final pass for efforts 0 to 2 (effort 0's StatLoop probes at least 50 macroblocks, so all nine here), the
    // token loop's one pass for 3 to 6. A token cancelled at a check ends the encode at the next one.
    [Theory]
    [InlineData(0, 3)]
    [InlineData(2, 3)]
    [InlineData(4, 2)]
    [InlineData(6, 2)]
    public void Coding_pass_cancellation(int effort, int passes)
    {
        WebPPicture picture = WebPPicture.FromArgb(Vp8EncoderAnalysisTests.Gradient(48, 48), 48, 48, exact: false);
        var options = new WebPEncoderOptions { Effort = effort };
        var rows = new List<long>();
        WebPCheckpoints.Hook = (checkpoint, value) =>
        {
            if (checkpoint == WebPCheckpoint.EncodeRows)
                rows.Add(value);
        };
        try
        {
            Vp8Encoder.Encode(picture, options, CancellationToken.None);
            Assert.Equal(Enumerable.Repeat<long[]>([0, 16, 32], passes).SelectMany(r => r), rows);

            // The first check of the first coding pass, then (efforts 0 to 2) the first of the final pass.
            foreach (int cancelAt in effort <= 2 ? (int[])[3, 6] : [3])
            {
                using var cancellation = new CancellationTokenSource();
                int seen = 0;
                WebPCheckpoints.Hook = (checkpoint, _) =>
                {
                    if (checkpoint == WebPCheckpoint.EncodeRows && seen++ == cancelAt)
                        cancellation.Cancel();
                };
                Assert.Throws<OperationCanceledException>(() => Vp8Encoder.Encode(picture, options, cancellation.Token));
                Assert.Equal(cancelAt + 1, seen);
            }
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
    }

    // A macroblock's decision as the dump hashes it: type, uv mode, skip, segment, then its 16 intra modes row by row.
    private static string ModesSha256(Vp8EncContext enc)
    {
        var bytes = new List<byte>();
        for (int y = 0; y < enc.MbH; y++)
        {
            for (int x = 0; x < enc.MbW; x++)
            {
                Vp8MbInfo mb = enc.MbInfo[y * enc.MbW + x];
                bytes.AddRange([mb.Type, mb.UvMode, (byte)(mb.Skip ? 1 : 0), mb.Segment]);
                int preds = enc.PredsOffset + y * 4 * enc.PredsW + 4 * x;
                for (int r = 0; r < 4; r++)
                    bytes.AddRange(enc.Preds.AsSpan(preds + r * enc.PredsW, 4));
            }
        }
        return Convert.ToHexStringLower(SHA256.HashData([.. bytes]));
    }

    // Partition 0's size from the frame tag, then each token partition's: from the size table, the last to the end.
    private static int[] PartitionSizes(byte[] payload, int parts)
    {
        int size0 = (payload[0] | payload[1] << 8 | payload[2] << 16) >> 5 & 0x7ffff;
        int table = 10 + size0;
        int rest = payload.Length - table - 3 * (parts - 1);
        var sizes = new int[parts + 1];
        sizes[0] = size0;
        for (int p = 0; p < parts - 1; p++)
        {
            sizes[p + 1] = payload[table + 3 * p] | payload[table + 3 * p + 1] << 8 | payload[table + 3 * p + 2] << 16;
            rest -= sizes[p + 1];
        }
        sizes[parts] = rest;
        return sizes;
    }
}

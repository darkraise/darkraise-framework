using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Filters;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

// loopfilter.json: libaom's 4-, 6-, 8- and 14-tap loop filters across vertical and horizontal edges at every level, with
// the thresholds of each level and sharpness, at depths 8, 10 and 12; lpf-search.json: the loop filter levels libaom
// picks (from base_q_idx at speeds 6 and 9) and, for the frames it carries, the frame size and decoded SSE with CDEF
// and restoration off.
public sealed class DeblockTests
{
    private const int Frame = 128;

    public static TheoryData<int, int, int> FilterGroups
    {
        get
        {
            var data = new TheoryData<int, int, int>();
            foreach (int depth in (int[])[8, 10, 12])
            {
                foreach (int length in (int[])[4, 6, 8, 14])
                {
                    data.Add(depth, length, 0);
                    data.Add(depth, length, 1);
                }
            }

            return data;
        }
    }

    public static TheoryData<int> SearchCases => Av1Vectors.Indexes("lpf-search");

    [Theory]
    [MemberData(nameof(FilterGroups))]
    public void Filters_match_libaom(int depth, int length, int direction)
    {
        var cases = Av1Vectors
            .Load("loopfilter")
            .Where(c =>
            {
                JsonElement input = c.GetProperty("in");
                return input.GetProperty("depth").GetInt32() == depth
                    && input.GetProperty("length").GetInt32() == length
                    && input.GetProperty("dir").GetInt32() == direction;
            })
            .ToList();
        Assert.Equal(64, cases.Count);
        int changed = 0;
        foreach (JsonElement vector in cases)
        {
            JsonElement input = vector.GetProperty("in");
            JsonElement output = vector.GetProperty("out");
            int level = input.GetProperty("level").GetInt32();
            int sharpness = input.GetProperty("sharpness").GetInt32();
            (int mblim, int lim, int hevThr) = Deblock.Limits(level, sharpness);
            Assert.Equal(output.GetProperty("mblim").GetInt32(), mblim);
            Assert.Equal(output.GetProperty("lim").GetInt32(), lim);
            Assert.Equal(output.GetProperty("hev_thr").GetInt32(), hevThr);

            ushort[] samples = Samples(input);
            ushort[] expected = Samples(output);
            int across = direction == 0 ? 1 : 4;
            int along = direction == 0 ? 16 : 1;
            Deblock.Filter(samples, 8 * across, across, along, length, mblim, lim, hevThr, depth);
            Assert.True(expected.AsSpan().SequenceEqual(samples), $"level {level} sharpness {sharpness}");
            if (!expected.AsSpan().SequenceEqual(Samples(input)))
                changed++;
        }

        Assert.True(changed > 0);
    }

    // The ruled form of the level search (speeds 6 and 9 pick from base_q_idx): the levels equal libaom's, and a frame
    // the vector carries (partition.json's frames, whose partitions are within its 1%) coded with them has its size and
    // deblocked SSE within 1% of libaom's.
    [Theory]
    [MemberData(nameof(SearchCases))]
    public void Level_search_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("lpf-search")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int depth = input.GetProperty("depth").GetInt32();
        int baseQIndex = output.GetProperty("base_qindex").GetInt32();
        int[] levels = [.. output.GetProperty("filter_level").EnumerateArray().Select(e => e.GetInt32())];
        LoopFilterLevels picked = DeblockSearch.Pick(baseQIndex, depth);
        Assert.Equal(levels, new[] { picked.Luma0, picked.Luma1, picked.U, picked.V });
        Assert.Equal(output.GetProperty("sharpness").GetInt32(), picked.Sharpness);
        if (!input.TryGetProperty("y", out _))
            return;

        var picture = new Av1Picture(
            Plane(input, "y", Frame),
            Plane(input, "u", Frame / 2),
            Plane(input, "v", Frame / 2),
            Av1ChromaLayout.Y420
        );
        var settings = new Av1EncodeSettings
        {
            BaseQIndex = baseQIndex,
            Speed = input.GetProperty("speed").GetInt32(),
            CdefOff = true,
        };
        Av1EncodedFrame encoded = Av1FrameEncoder.Encode(picture, settings, CancellationToken.None);
        long sse =
            Sse(picture.Y, encoded.Reconstruction.Y)
            + Sse(picture.U!, encoded.Reconstruction.U!)
            + Sse(picture.V!, encoded.Reconstruction.V!);
        long expectedSse = output.GetProperty("sse").EnumerateArray().Sum(e => e.GetInt64());
        int expectedBytes = output.GetProperty("frame_bytes").GetInt32();
        string report = $"bytes {encoded.FrameObus.Length} vs {expectedBytes}, sse {sse} vs {expectedSse}";
        Assert.True(Math.Abs(encoded.FrameObus.Length - expectedBytes) <= expectedBytes / 100.0, report);
        Assert.True(Math.Abs(sse - expectedSse) <= expectedSse / 100.0, report);
    }

    // The ruled form of the search's token check: the deblocking pass checks the token before each superblock row, so a
    // token cancelled from the hook at row 1 stops the encode before row 2 is filtered.
    [Fact]
    public void Search_checks_the_token()
    {
        var picture = new Av1Picture(Noise(256, 0), Noise(128, 1), Noise(128, 2), Av1ChromaLayout.Y420);
        using var cancellation = new CancellationTokenSource();
        var rows = new List<int>();
        Deblock.RowHook = row =>
        {
            rows.Add(row);
            if (row == 1)
                cancellation.Cancel();
        };
        try
        {
            Assert.ThrowsAny<OperationCanceledException>(() =>
                Av1FrameEncoder.Encode(picture, new Av1EncodeSettings { BaseQIndex = 160, Speed = 9 }, cancellation.Token)
            );
        }
        finally
        {
            Deblock.RowHook = null;
        }

        Assert.Equal(new[] { 0, 1 }, rows);
    }

    private static Av1Plane Noise(int side, int salt)
    {
        var plane = new Av1Plane(side, side, 8);
        for (int i = 0; i < plane.Samples.Length; i++)
            plane.Samples[i] = (ushort)(((uint)(i * 2654435761u) ^ (uint)(salt * 40503)) >> 24);
        return plane;
    }

    private static ushort[] Samples(JsonElement element) =>
        [.. element.GetProperty("px").EnumerateArray().Select(e => (ushort)e.GetInt32())];

    private static Av1Plane Plane(JsonElement input, string name, int side)
    {
        var plane = new Av1Plane(side, side, 8);
        byte[] bytes = Convert.FromHexString(input.GetProperty(name).GetString()!);
        for (int i = 0; i < bytes.Length; i++)
            plane.Samples[i] = bytes[i];
        return plane;
    }

    private static long Sse(Av1Plane a, Av1Plane b)
    {
        long sum = 0;
        for (int i = 0; i < a.Samples.Length; i++)
            sum += (long)(a.Samples[i] - b.Samples[i]) * (a.Samples[i] - b.Samples[i]);
        return sum;
    }
}

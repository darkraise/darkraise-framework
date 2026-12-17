using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Avif.TransformTests;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

public sealed class IntraPredictorTests
{
    private const int Stride = 160;
    private const int Origin = 16 * Stride + 16;

    public static TheoryData<int> PredictionCases => Av1Vectors.Indexes("intra-pred");

    public static TheoryData<int> EdgeCases => Av1Vectors.Indexes("intra-edge");

    [Theory]
    [MemberData(nameof(PredictionCases))]
    public void Predictors_match_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("intra-pred")[index];
        JsonElement input = vector.GetProperty("in");
        int Get(string name) => input.GetProperty(name).GetInt32();
        int depth = Get("depth");
        var size = (TxSize)Get("size");
        var mode = (PredictionMode)Get("mode");
        int delta = Get("delta");
        FilterIntraMode? filter = Get("filter") == 5 ? null : (FilterIntraMode)Get("filter");
        var block = new IntraBlock
        {
            SuperblockSize = BlockSize.Block64x64,
            Size = (BlockSize)Get("bsize"),
            Partition = (PartitionType)Get("partition"),
            MiRow = Get("mi_row"),
            MiCol = Get("mi_col"),
            MiRows = Get("mi_rows"),
            MiCols = Get("mi_cols"),
            SubX = Get("ss_x"),
            SubY = Get("ss_y"),
            HaveTop = Get("have_top") != 0,
            HaveLeft = Get("have_left") != 0,
            PlaneWidth = Get("wpx"),
            PlaneHeight = Get("hpx"),
            EnableEdgeFilter = Get("edge_filter") != 0,
            EdgeFilterType = Get("edge_type"),
        };

        var random = new VectorRandom(input.GetProperty("seed").GetUInt64());
        var plane = new ushort[Stride * Stride];
        for (int i = 0; i < plane.Length; i++)
            plane[i] = (ushort)random.Next(1u << depth);
        IntraEdges edges = IntraEdge.Availability(block, size, Get("row_off"), Get("col_off"), mode, delta, filter is not null);
        IntraPredictor.Predict(mode, delta, filter, size, edges, plane, Origin, Stride, depth);

        ulong hash = Fnv.Offset;
        for (int r = 0; r < TxSizes.Height(size); r++)
        {
            for (int c = 0; c < TxSizes.Width(size); c++)
                hash = Fnv.Add(hash, plane[Origin + r * Stride + c], 2);
        }

        Assert.Equal(
            vector.GetProperty("out").GetProperty("fnv").GetString(),
            hash.ToString("x16", System.Globalization.CultureInfo.InvariantCulture)
        );
    }

    [Theory]
    [MemberData(nameof(EdgeCases))]
    public void Edges_match_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("intra-edge")[index];
        JsonElement input = vector.GetProperty("in");
        JsonElement output = vector.GetProperty("out");
        int Get(string name) => input.GetProperty(name).GetInt32();
        switch (input.GetProperty("op").GetString())
        {
            case "filter":
            {
                int sz = Get("sz");
                var random = new VectorRandom(input.GetProperty("seed").GetUInt64());
                var p = new ushort[sz];
                for (int i = 0; i < sz; i++)
                    p[i] = (ushort)random.Next(1u << Get("depth"));
                IntraEdge.Filter(p, sz, Get("strength"));
                Assert.Equal(
                    output.GetProperty("fnv").GetString(),
                    Hash(p).ToString("x16", System.Globalization.CultureInfo.InvariantCulture)
                );
                break;
            }
            case "upsample":
            {
                int sz = Get("sz");
                var random = new VectorRandom(input.GetProperty("seed").GetUInt64());
                var p = new ushort[2 * sz + 1];
                var seeded = new ushort[sz + 1];
                for (int i = 0; i < seeded.Length; i++)
                    seeded[i] = (ushort)random.Next(1u << Get("depth"));
                var buffer = new ushort[2 + 2 * 16 + 4];
                seeded.CopyTo(buffer, 1);
                IntraEdge.Upsample(buffer, 2, sz, Get("depth"));
                Array.Copy(buffer, p, p.Length);
                Assert.Equal(
                    output.GetProperty("fnv").GetString(),
                    Hash(p).ToString("x16", System.Globalization.CultureInfo.InvariantCulture)
                );
                break;
            }
            default:
            {
                int bs0 = Get("bs0");
                int bs1 = Get("bs1");
                int delta = Get("delta");
                int type = Get("type");
                Assert.Equal(output.GetProperty("strength").GetInt32(), IntraEdge.FilterStrength(bs0, bs1, delta, type));
                Assert.Equal(output.GetProperty("upsample").GetInt32() != 0, IntraEdge.UseUpsample(bs0, bs1, delta, type));
                break;
            }
        }
    }

    private static ulong Hash(ReadOnlySpan<ushort> samples)
    {
        ulong hash = Fnv.Offset;
        foreach (ushort sample in samples)
            hash = Fnv.Add(hash, sample, 2);
        return hash;
    }
}

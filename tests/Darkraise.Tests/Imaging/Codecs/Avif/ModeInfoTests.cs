using System.Globalization;
using System.Text.Json;
using Darkraise.Imaging.Codecs.Avif.Av1;
using Darkraise.Imaging.Codecs.Avif.Av1.Bitstream;
using Darkraise.Imaging.Codecs.Avif.Av1.Intra;
using Darkraise.Imaging.Codecs.Avif.Av1.Transform;
using Darkraise.Imaging.Testing;
using Xunit;
using static Darkraise.Imaging.Tests.Codecs.Avif.TransformTests;

namespace Darkraise.Imaging.Tests.Codecs.Avif;

public sealed class ModeInfoTests
{
    private const int Line = ChromaFromLuma.BufferLine;

    public static TheoryData<int> CflCases => Av1Vectors.Indexes("cfl");

    [Theory]
    [MemberData(nameof(CflCases))]
    public void Cfl_matches_libaom(int index)
    {
        JsonElement vector = Av1Vectors.Load("cfl")[index];
        JsonElement input = vector.GetProperty("in");
        int Get(string name) => input.GetProperty(name).GetInt32();
        int depth = Get("depth");
        int subX = Get("ss_x");
        int subY = Get("ss_y");
        var bsize = (BlockSize)Get("bsize");
        var lumaTx = (TxSize)Get("luma_tx");
        var chromaTx = (TxSize)Get("chroma_tx");
        Assert.Equal(chromaTx, ModeInfoWriter.ChromaTxSize(bsize, subX, subY));

        var random = new VectorRandom((ulong)input.GetProperty("seed").GetInt64());
        int rows = BlockSizes.Height(bsize) / TxSizes.Height(lumaTx);
        int cols = BlockSizes.Width(bsize) / TxSizes.Width(lumaTx);
        int storedRows = rows;
        int storedCols = cols;
        if (index % 2 == 1 && rows * cols > 1)
        {
            storedRows = 1 + (int)random.Next((uint)rows);
            storedCols = 1 + (int)random.Next((uint)cols);
        }

        Assert.Equal(Get("stored_rows"), storedRows);
        Assert.Equal(Get("stored_cols"), storedCols);
        int dc = (int)random.Next(1u << depth);
        Assert.Equal(Get("dc"), dc);
        var luma = new ushort[32 * 32];
        for (int i = 0; i < luma.Length; i++)
            luma[i] = (ushort)random.Next(1u << depth);

        var cfl = new ChromaFromLuma(subX, subY);
        int unitsHigh = TxSizes.Height(lumaTx) >> 2;
        int unitsWide = TxSizes.Width(lumaTx) >> 2;
        for (int r = 0; r < storedRows; r++)
        {
            for (int c = 0; c < storedCols; c++)
                cfl.Store(luma, (r * unitsHigh * 32 + c * unitsWide) * 4, 32, r * unitsHigh, c * unitsWide, lumaTx);
        }

        int w = TxSizes.Width(chromaTx);
        int h = TxSizes.Height(chromaTx);
        JsonElement output = vector.GetProperty("out");
        JsonElement[] predictions = [.. output.GetProperty("pred").EnumerateArray()];
        for (int alpha = -ChromaFromLuma.MaxAlpha; alpha <= ChromaFromLuma.MaxAlpha; alpha++)
        {
            var dst = new ushort[Line * Line];
            dst.AsSpan().Fill((ushort)dc);
            cfl.Predict(dst, 0, Line, chromaTx, alpha, depth);
            Assert.Equal(predictions[alpha + ChromaFromLuma.MaxAlpha].GetString(), Hash(dst, w, h, v => v));
        }

        Assert.Equal(output.GetProperty("q3").GetString(), Hash(cfl.Luma, w, h, v => v));
        Assert.Equal(output.GetProperty("ac").GetString(), Hash(cfl.Ac, w, h, v => (ushort)v));
    }

    [Fact]
    public void Cfl_alphas_code_every_sign_pair()
    {
        var jointSigns = new HashSet<int>();
        for (int u = -ChromaFromLuma.MaxAlpha; u <= ChromaFromLuma.MaxAlpha; u++)
        {
            for (int v = -ChromaFromLuma.MaxAlpha; v <= ChromaFromLuma.MaxAlpha; v++)
            {
                if (u == 0 && v == 0)
                {
                    Assert.Throws<ArgumentException>(() => ChromaFromLuma.Code(u, v));
                    continue;
                }

                (int alphaIndex, int jointSign) = ChromaFromLuma.Code(u, v);
                Assert.InRange(jointSign, 0, ChromaFromLuma.JointSigns - 1);
                Assert.Equal(u, ChromaFromLuma.Alpha(alphaIndex, jointSign, 1));
                Assert.Equal(v, ChromaFromLuma.Alpha(alphaIndex, jointSign, 2));
                jointSigns.Add(jointSign);
            }
        }

        Assert.Equal(ChromaFromLuma.JointSigns, jointSigns.Count);
    }

    // The integration half: test_avif_roundtrip decodes every mi-* case of avif_roundtrip_cases.json with dav1d and
    // libaom and compares them with the encoder's reconstruction. Here every case must encode, and the cases together
    // must drive each syntax element through every value it can take.
    [Fact]
    public void Syntax_round_trips()
    {
        string path = Path.Combine(RepositoryRoot(), "tools", "tests", "avif_roundtrip_cases.json");
        using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
        JsonElement[] cases =
        [
            .. document.RootElement.EnumerateArray().Where(c => Text(c, "id")!.StartsWith("mi-", StringComparison.Ordinal)),
        ];
        Assert.NotEmpty(cases);

        var uvModes = new HashSet<UvPredictionMode>();
        var uvDeltas = new HashSet<int>();
        var jointSigns = new HashSet<int>();
        var magnitudesU = new HashSet<int>();
        var magnitudesV = new HashSet<int>();
        var skips = new HashSet<bool>();
        var depths = new Dictionary<BlockSize, HashSet<int>>();
        var types = new Dictionary<ExtTxSet, HashSet<TxType>>();
        foreach (JsonElement row in cases)
        {
            AvifRoundTripOutput encoded = AvifRoundTrip.Encode(
                row.GetProperty("width").GetInt32(),
                row.GetProperty("height").GetInt32(),
                Text(row, "layout")!,
                row.GetProperty("qindex").GetInt32(),
                row.TryGetProperty("depth", out JsonElement d) ? d.GetInt32() : 8,
                (plane, x, y) =>
                    ((x * 4) + (y * 2) + (plane * 64)) % 256 + (int)(((uint)(x * 73856093) ^ (uint)(y * 19349663)) >> 27),
                mode: Text(row, "mode"),
                block: Text(row, "block"),
                txType: Text(row, "tx_type"),
                skip: row.TryGetProperty("skip", out JsonElement s) ? s.GetBoolean() : null,
                uvMode: Text(row, "uv_mode"),
                mixed: row.TryGetProperty("mixed", out JsonElement m) ? m.GetInt32() : null
            );
            Assert.NotEmpty(encoded.File);

            skips.Add(row.TryGetProperty("skip", out JsonElement skip) && skip.GetBoolean());
            if (Text(row, "uv_mode") is string uv)
            {
                string[] parts = uv.Split(':');
                var uvMode = Enum.Parse<UvPredictionMode>(parts[0]);
                uvModes.Add(uvMode);
                if (uvMode == UvPredictionMode.Cfl)
                {
                    int u = int.Parse(parts[1], CultureInfo.InvariantCulture);
                    int v = int.Parse(parts[2], CultureInfo.InvariantCulture);
                    jointSigns.Add(ChromaFromLuma.Code(u, v).JointSign);
                    magnitudesU.Add(Math.Abs(u));
                    magnitudesV.Add(Math.Abs(v));
                }
                else if (parts.Length == 2)
                {
                    uvDeltas.Add(int.Parse(parts[1], CultureInfo.InvariantCulture));
                }
            }

            BlockSize size = BlockSize.Block8x8;
            int depth = 0;
            if (Text(row, "block") is string block)
            {
                string[] parts = block.Split(':');
                size = Enum.Parse<BlockSize>(parts[0]);
                depth = parts.Length == 2 ? int.Parse(parts[1], CultureInfo.InvariantCulture) : 0;
                (depths.TryGetValue(size, out HashSet<int>? seen) ? seen : depths[size] = []).Add(depth);
            }

            if (Text(row, "tx_type") is string txType)
            {
                ExtTxSet set = TxSizes.IntraSet(ModeInfoWriter.LumaTxSize(size, depth));
                (types.TryGetValue(set, out HashSet<TxType>? seen) ? seen : types[set] = []).Add(Enum.Parse<TxType>(txType));
            }
        }

        Assert.Equal(Enum.GetValues<UvPredictionMode>().ToHashSet(), uvModes);
        Assert.Equal(Enumerable.Range(-3, 7).ToHashSet(), uvDeltas);
        Assert.Equal(Enumerable.Range(0, ChromaFromLuma.JointSigns).ToHashSet(), jointSigns);
        Assert.Superset(Enumerable.Range(1, ChromaFromLuma.MaxAlpha).ToHashSet(), magnitudesU);
        Assert.Superset(Enumerable.Range(1, ChromaFromLuma.MaxAlpha).ToHashSet(), magnitudesV);
        Assert.Equal([false, true], skips.Order());
        foreach ((BlockSize size, HashSet<int> seen) in depths)
            Assert.Equal(Enumerable.Range(0, ModeInfoWriter.MaxTxDepth(size) + 1).ToHashSet(), seen);
        Assert.Equal(
            Enum.GetValues<BlockSize>().Where(b => BlockSizes.Width(b) <= 64 && BlockSizes.Height(b) <= 64).ToHashSet(),
            depths.Keys.ToHashSet()
        );
        foreach (ExtTxSet set in new[] { ExtTxSet.Dtt4Idtx, ExtTxSet.Dtt4Idtx1DDct })
            Assert.Equal(Enum.GetValues<TxType>().Where(t => TxSizes.Allows(set, t)).ToHashSet(), types[set]);
    }

    private static string? Text(JsonElement row, string name) =>
        row.TryGetProperty(name, out JsonElement value) ? value.GetString() : null;

    private static string Hash<T>(ReadOnlySpan<T> samples, int w, int h, Func<T, ushort> value)
    {
        ulong hash = Fnv.Offset;
        for (int r = 0; r < h; r++)
        {
            for (int c = 0; c < w; c++)
                hash = Fnv.Add(hash, value(samples[r * Line + c]), 2);
        }

        return hash.ToString("x16", CultureInfo.InvariantCulture);
    }

    private static string Hash<T>(T[] samples, int w, int h, Func<T, ushort> value) => Hash<T>(samples.AsSpan(), w, h, value);

    private static string RepositoryRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, "Darkraise Framework.slnx")))
            dir = Path.GetDirectoryName(dir);
        return dir ?? throw new InvalidOperationException("The repository root was not found.");
    }
}

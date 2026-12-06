using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// The VP8 encoder up to its coding loops, against libwebp: stages/<case>.vp8.json is webp_encode_reference --dump-vp8
// of the case: the YUVA picture, the analysis's segments, the segment parameters and coefficient probabilities the
// first coding pass starts from, and the decisions that pass makes before its first probability refresh.
public sealed class Vp8EncoderAnalysisTests
{
    private static readonly string CorpusDirectory = VerificationAssets.Path("conformance/webp-encode");

    private static readonly Lazy<WebPEncodeCorpus> Corpus = new(() => WebPEncodeCorpus.Load(CorpusDirectory));

    public static TheoryData<string> StageCases() =>
        new("photo-lossy-q75-m4", "photo-lossy-q0-m0", "photo-lossy-q100-m6", "exact-0-lossy-q75-m4", "exact-1-lossy-q75-m4");

    [Theory]
    [MemberData(nameof(StageCases))]
    public void Yuva_matches_libwebp(string id)
    {
        (JsonElement root, WebPEncodeCase row) = Fixture(id);
        WebPPicture picture = Picture(row);

        Assert.Equal(root.GetProperty("width").GetInt32(), picture.Width);
        Assert.Equal(root.GetProperty("height").GetInt32(), picture.Height);
        Assert.Equal(root.GetProperty("yuvaSha256").GetString(), YuvaSha256(picture));
    }

    [Theory]
    [MemberData(nameof(StageCases))]
    public void Segments_match_libwebp(string id)
    {
        (JsonElement root, WebPEncodeCase row) = Fixture(id);
        Vp8EncContext enc = FirstPassStart(row, CancellationToken.None);

        Assert.Equal(root.GetProperty("segments").GetInt32(), enc.SegmentHdr.NumSegments);
        var map = new byte[enc.MbW * enc.MbH];
        for (int i = 0; i < map.Length; i++)
            map[i] = (byte)enc.MbInfo[i].Segment;
        Assert.Equal(root.GetProperty("segmentMapSha256").GetString(), Sha256(map));
        Assert.Equal(root.GetProperty("baseQuant").GetInt32(), enc.BaseQuant);
        Assert.Equal(
            [.. root.GetProperty("dq").EnumerateArray().Select(e => e.GetInt32())],
            (int[])[enc.DqY1Dc, enc.DqY2Dc, enc.DqY2Ac, enc.DqUvDc, enc.DqUvAc]
        );
        JsonElement[] expected = [.. root.GetProperty("segmentParams").EnumerateArray()];
        Assert.Equal(expected.Length, enc.SegmentHdr.NumSegments);
        for (int s = 0; s < expected.Length; s++)
            Assert.Equal(SegmentJson(expected[s]), SegmentText(enc.Dqm[s]));
    }

    [Theory]
    [MemberData(nameof(StageCases))]
    public void First_pass_modes_match_libwebp(string id)
    {
        (JsonElement root, WebPEncodeCase row) = Fixture(id);
        Vp8EncContext enc = FirstPassStart(row, CancellationToken.None);
        byte[] probas = [.. root.GetProperty("probas").EnumerateArray().Select(e => (byte)e.GetInt32())];
        Assert.Equal(enc.Proba.Coeffs.Length, probas.Length);
        probas.CopyTo(enc.Proba.Coeffs, 0);
        Vp8EncQuant.CalculateLevelCosts(enc.Proba);

        (int count, string hash) = FirstPass(enc, CancellationToken.None);

        Assert.Equal(root.GetProperty("firstPassMacroblocks").GetInt32(), count);
        Assert.Equal(root.GetProperty("firstPassModesSha256").GetString(), hash);
    }

    // Four macroblock rows: the analysis and the first coding pass each check the token as a row starts, with the
    // row's first pixel row; a token cancelled at the first check ends the analysis there.
    [Fact]
    public void Cancellation_per_macroblock_row()
    {
        uint[] argb = Gradient(64, 64);
        var rows = new List<long>();
        WebPCheckpoints.Hook = (point, value) =>
        {
            if (point == WebPCheckpoint.EncodeRows)
                rows.Add(value);
        };
        try
        {
            var enc = new Vp8EncContext(WebPPicture.FromArgb(argb, 64, 64, false), 75, 4);
            Vp8EncAnalysis.Analyze(enc, CancellationToken.None);
            Assert.Equal([0L, 16, 32, 48], rows);
            Vp8EncFrame.SetLoopParams(enc, 75);
            FirstPass(enc, CancellationToken.None);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
        Assert.Equal([0L, 16, 32, 48, 0, 16, 32, 48], rows);

        using var cts = new CancellationTokenSource();
        int seen = 0;
        WebPCheckpoints.Hook = (_, _) =>
        {
            seen++;
            cts.Cancel();
        };
        try
        {
            var enc = new Vp8EncContext(WebPPicture.FromArgb(argb, 64, 64, false), 75, 4);
            Assert.Throws<OperationCanceledException>(() => Vp8EncAnalysis.Analyze(enc, cts.Token));
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
        Assert.Equal(1, seen);
    }

    // WebPEncode's lossy path to the first coding pass: the picture, VP8EncAnalyze, then the pass's SetLoopParams at
    // the configured quality.
    private static Vp8EncContext FirstPassStart(WebPEncodeCase row, CancellationToken ct)
    {
        var enc = new Vp8EncContext(Picture(row), row.Quality, row.Effort);
        Vp8EncAnalysis.Analyze(enc, ct);
        Vp8EncFrame.SetLoopParams(enc, row.Quality);
        return enc;
    }

    // The macroblocks the first coding pass decides with its starting probabilities: StatLoop's first pass (methods 0
    // to 2: rd level none, and a quick probe over a quarter of the macroblocks, at least 50, at method 0), or the
    // token loop's first pass up to its first refresh, max(macroblocks / 8, 96) in (methods 3 to 6).
    private static (int Count, string Hash) FirstPass(Vp8EncContext enc, CancellationToken ct)
    {
        int total = enc.MbW * enc.MbH;
        int limit;
        Vp8RdLevel rdOpt;
        if (enc.Method <= 2)
        {
            limit = enc.Method == 0 ? (total > 200 ? total >> 2 : 50) : total;
            rdOpt = Vp8RdLevel.None;
        }
        else
        {
            limit = Math.Max(total >> 3, 96);
            rdOpt = enc.RdOptLevel;
        }
        var bytes = new List<byte>();
        int count = 0;
        var it = new Vp8EncIterator(enc, ct);
        do
        {
            it.Import();
            var info = new Vp8ModeScore();
            Vp8EncQuant.Decimate(it, info, rdOpt);
            Vp8EncFrame.RecordResiduals(it, info);
            Vp8MbInfo mb = enc.MbInfo[it.MbIndex];
            bytes.AddRange([(byte)mb.Type, (byte)mb.UvMode, (byte)(mb.Skip ? 1 : 0), (byte)mb.Segment]);
            for (int r = 0; r < 4; r++)
                bytes.AddRange(enc.Preds.AsSpan(it.PredsOffset + r * enc.PredsW, 4));
            count++;
            it.SaveBoundary();
        } while (it.Next() && --limit > 0);
        return (count, Sha256([.. bytes]));
    }

    private static string SegmentText(Vp8SegmentInfo m)
    {
        var matrices = new List<byte>();
        foreach (Vp8Matrix matrix in (Vp8Matrix[])[m.Y1, m.Y2, m.Uv])
        {
            foreach (uint v in matrix.Q.Select(q => (uint)q))
                AddInt32(matrices, v);
            foreach (uint v in matrix.IQ.Select(q => (uint)q))
                AddInt32(matrices, v);
            foreach (uint v in matrix.Bias)
                AddInt32(matrices, v);
            foreach (uint v in matrix.ZThresh)
                AddInt32(matrices, v);
            foreach (uint v in matrix.Sharpen.Select(q => (uint)q))
                AddInt32(matrices, v);
        }
        return string.Join(
            ' ',
            m.Quant,
            m.FStrength,
            m.MaxEdge,
            m.MinDisto,
            m.Alpha,
            m.Beta,
            m.LambdaI16,
            m.LambdaI4,
            m.LambdaUv,
            m.LambdaMode,
            0,
            m.TLambda,
            m.LambdaTrellisI16,
            m.LambdaTrellisI4,
            m.LambdaTrellisUv,
            m.I4Penalty,
            Sha256([.. matrices])
        );
    }

    private static string SegmentJson(JsonElement e) =>
        string.Join(
            ' ',
            (string[])
                [
                    .. (
                        (string[])
                            [
                                "quant",
                                "fstrength",
                                "maxEdge",
                                "minDisto",
                                "alpha",
                                "beta",
                                "lambdaI16",
                                "lambdaI4",
                                "lambdaUv",
                                "lambdaMode",
                                "lambdaTrellis",
                                "tlambda",
                                "lambdaTrellisI16",
                                "lambdaTrellisI4",
                                "lambdaTrellisUv",
                                "i4Penalty",
                            ]
                    ).Select(name => e.GetProperty(name).GetInt64().ToString(System.Globalization.CultureInfo.InvariantCulture)),
                    e.GetProperty("matricesSha256").GetString()!,
                ]
        );

    private static void AddInt32(List<byte> bytes, uint value)
    {
        Span<byte> word = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(word, value);
        bytes.AddRange(word);
    }

    private static string YuvaSha256(WebPPicture picture)
    {
        int uvWidth = (picture.Width + 1) >> 1;
        int uvHeight = (picture.Height + 1) >> 1;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (int y = 0; y < picture.Height; y++)
            hash.AppendData(picture.Y.AsSpan(y * picture.YStride, picture.Width));
        for (int y = 0; y < uvHeight; y++)
            hash.AppendData(picture.U.AsSpan(y * picture.UvStride, uvWidth));
        for (int y = 0; y < uvHeight; y++)
            hash.AppendData(picture.V.AsSpan(y * picture.UvStride, uvWidth));
        for (int y = 0; picture.A is not null && y < picture.Height; y++)
            hash.AppendData(picture.A.AsSpan(y * picture.AStride, picture.Width));
        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    internal static (JsonElement Root, WebPEncodeCase Row) Fixture(string id)
    {
        using JsonDocument fixture = JsonDocument.Parse(File.ReadAllBytes(Vp8LEncoderEntropyTests.StagePath($"{id}.vp8.json")));
        WebPEncodeCase row = Corpus.Value.Cases.Single(c => c.Id == id);
        Assert.Equal(row.Quality, fixture.RootElement.GetProperty("quality").GetInt32());
        Assert.Equal(row.Effort, fixture.RootElement.GetProperty("method").GetInt32());
        return (fixture.RootElement.Clone(), row);
    }

    internal static WebPPicture Picture(WebPEncodeCase row)
    {
        using EnginePixelBuffer buffer = WebPEncodeCorpus.ReadRgba8(
            Path.Combine(CorpusDirectory, row.Sources.Single()),
            PixelFormat.Rgba8
        );
        var argb = new uint[buffer.Width * buffer.Height];
        for (int y = 0; y < buffer.Height; y++)
        {
            ReadOnlySpan<byte> line = buffer.GetRow(0, y);
            for (int x = 0; x < buffer.Width; x++)
            {
                ReadOnlySpan<byte> p = line.Slice(4 * x, 4);
                argb[y * buffer.Width + x] = (uint)p[3] << 24 | (uint)p[0] << 16 | (uint)p[1] << 8 | p[2];
            }
        }
        return WebPPicture.FromArgb(argb, buffer.Width, buffer.Height, row.Exact);
    }

    internal static uint[] Gradient(int width, int height)
    {
        var argb = new uint[width * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
                argb[y * width + x] = 0xff000000u | (uint)(x * 4) << 16 | (uint)(y * 4) << 8 | (uint)((x + y) * 2);
        }
        return argb;
    }

    private static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Testing;
using Xunit;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// The VP8L entropy stage (EncodeImageInternal) against libwebp: stages/<case>.vp8l.json and .argb are
// webp_encode_reference --dump-vp8l of the crunch configuration libwebp keeps for the case, the .argb the image
// EncodeImageInternal receives after the transforms.
public sealed class Vp8LEncoderEntropyTests
{
    private static readonly string Stages = Path.Combine("tests", "Darkraise.Tests", "Imaging", "Codecs", "WebP", "stages");

    public static TheoryData<string> StageCases() =>
        new(
            "photo-lossless-q75-m0",
            "photo-lossless-q75-m4",
            "photo-lossless-q75-m6",
            "pal256-lossless-q75-m4",
            "size-7x3-lossless-q75-m4",
            "pal2-lossless-q75-m4",
            "pal2-lossless-q100-m6"
        );

    [Theory]
    [MemberData(nameof(StageCases))]
    public void Entropy_stage_matches_libwebp(string id)
    {
        using JsonDocument fixture = JsonDocument.Parse(File.ReadAllBytes(StagePath($"{id}.vp8l.json")));
        JsonElement root = fixture.RootElement;
        int width = root.GetProperty("width").GetInt32();
        int height = root.GetProperty("height").GetInt32();
        byte[] words = File.ReadAllBytes(StagePath($"{id}.vp8l.argb"));
        Assert.Equal(4 * width * height, words.Length);
        var argb = new uint[width * height];
        for (int i = 0; i < argb.Length; i++)
            argb[i] = BinaryPrimitives.ReadUInt32LittleEndian(words.AsSpan(4 * i));
        JsonElement[] subConfigs = [.. root.GetProperty("subConfigs").EnumerateArray()];
        Assert.Equal(3, subConfigs[0][0].GetInt32());
        Assert.True(subConfigs.Length == 1 || subConfigs[1][0].GetInt32() == 4, $"{id}: sub-configurations are not libwebp's");
        int method = root.GetProperty("method").GetInt32();
        var config = new Vp8LEntropyConfig(
            root.GetProperty("quality").GetInt32(),
            method,
            LowEffort: method == 0,
            UseCache: true,
            root.GetProperty("cacheBits").GetInt32(),
            root.GetProperty("histoBits").GetInt32(),
            TryNoCache: subConfigs[0][1].GetInt32() != 0,
            TryBoxLz77: subConfigs.Length == 2
        );

        Vp8LEntropyStage? stage = null;
        var writer = new Vp8LBitWriter(0);
        Vp8LEncoder.EntropyStageHook = s => stage = s;
        try
        {
            Vp8LEncoder.EncodeImageInternal(writer, argb, width, height, config, CancellationToken.None);
        }
        finally
        {
            Vp8LEncoder.EntropyStageHook = null;
        }

        Assert.NotNull(stage);
        Assert.Equal(root.GetProperty("cacheBitsKept").GetInt32(), stage.CacheBits);
        Assert.Equal(root.GetProperty("groups").GetInt32(), stage.Groups);
        Assert.Equal(root.GetProperty("refsSha256").GetString(), Sha256(RefsBytes(stage.Refs)));
        Assert.Equal(root.GetProperty("codeLengthsSha256").GetString(), Sha256(stage.CodeLengths));
        Assert.Equal(root.GetProperty("entropySha256").GetString(), Sha256(writer.Finish()));
    }

    public static TheoryData<int, string> RoundTripCases()
    {
        var data = new TheoryData<int, string>();
        for (int effort = 0; effort <= 6; effort++)
        {
            foreach (string image in (string[])["size-1x1", "size-7x3", "size-33x65", "photo-crop"])
                data.Add(effort, image);
        }
        return data;
    }

    // A VP8L header with no transform, then the entropy stage alone over the source image: the decoder gives the
    // image back. Each effort takes its own histogram bits; effort 5 adds the box LZ77, effort 6 the no-cache pass.
    [Theory]
    [MemberData(nameof(RoundTripCases))]
    public void Entropy_only_round_trip(int effort, string image)
    {
        (uint[] argb, int width, int height) = image == "photo-crop" ? Crop(Source("photo"), 100, 75) : Source(image);
        var config = new Vp8LEntropyConfig(
            75,
            effort,
            LowEffort: effort == 0,
            UseCache: true,
            CacheBits: 0,
            HistogramBits: Math.Clamp(7 - effort, 2, 9),
            TryNoCache: effort == 6,
            TryBoxLz77: effort == 5
        );
        var writer = new Vp8LBitWriter(0);
        writer.PutBits(0x2f, 8);
        writer.PutBits((uint)(width - 1), 14);
        writer.PutBits((uint)(height - 1), 14);
        writer.PutBits(1, 1);
        writer.PutBits(0, 3);
        writer.PutBits(0, 1);
        Vp8LEncoder.EncodeImageInternal(writer, argb, width, height, config, CancellationToken.None);
        byte[] data = writer.Finish().ToArray();

        var decoded = new uint[width * height];
        long charged = 0;
        Vp8LDecoder.Decode(
            data,
            width,
            height,
            decoded,
            Vp8LDecodeMode.Image,
            false,
            DecodeLimits.Default,
            ref charged,
            CancellationToken.None,
            out int rows
        );
        Assert.Equal(height, rows);
        Assert.Equal(argb, decoded);
    }

    // A 1,500 x 1,000 image: every pass over its rows checks the token at least every 16 rows, and every pixel search at
    // least every 1,048,576 pixels; a token cancelled at the first check ends the encode before the next one.
    [Fact]
    public void Cancellation()
    {
        const int Width = 1500;
        const int Height = 1000;
        var argb = new uint[Width * Height];
        for (int y = 0; y < Height; y++)
        {
            for (int x = 0; x < Width; x++)
                argb[y * Width + x] =
                    0xff000000u | (uint)((x / 7) & 0xff) << 16 | (uint)((y / 5) & 0xff) << 8 | (uint)((x + y) % 13);
        }
        var config = new Vp8LEntropyConfig(75, 4, false, true, 0, 3);
        var checks = new List<(WebPCheckpoint Point, long Value)>();
        WebPCheckpoints.Hook = (point, value) => checks.Add((point, value));
        try
        {
            Vp8LEncoder.EncodeImageInternal(new Vp8LBitWriter(0), argb, Width, Height, config, CancellationToken.None);
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }

        AssertCadence(checks, WebPCheckpoint.EncodeRows, 16, Height);
        AssertCadence(checks, WebPCheckpoint.EncodePixels, 1_048_576, Width * Height);

        using var cts = new CancellationTokenSource();
        int seen = 0;
        WebPCheckpoints.Hook = (_, _) =>
        {
            seen++;
            cts.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() =>
                Vp8LEncoder.EncodeImageInternal(new Vp8LBitWriter(0), argb, Width, Height, config, cts.Token)
            );
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }
        Assert.Equal(1, seen);
    }

    // The checks of one kind split into passes where the value falls back; within a pass no step passes the limit,
    // and some pass of the image's size starts at 0 and ends within one step of its end.
    private static void AssertCadence(List<(WebPCheckpoint Point, long Value)> checks, WebPCheckpoint point, long step, long size)
    {
        long[] values = [.. checks.Where(c => c.Point == point).Select(c => c.Value)];
        Assert.NotEmpty(values);
        bool covered = false;
        long start = values[0];
        for (int i = 0; i < values.Length; i++)
        {
            bool last = i + 1 == values.Length || values[i + 1] <= values[i];
            if (!last)
                Assert.True(values[i + 1] - values[i] <= step, $"{point}: {values[i]} then {values[i + 1]}");
            if (last)
            {
                covered |= start == 0 && values[i] >= size - step;
                if (i + 1 < values.Length)
                    start = values[i + 1];
            }
        }
        Assert.True(covered, $"{point}: no pass covers the {size} of the image");
    }

    internal static string StagePath(string name)
    {
        string? dir = AppContext.BaseDirectory;
        while (dir is not null && !File.Exists(Path.Combine(dir, Stages, name)))
            dir = Path.GetDirectoryName(dir);
        return Path.Combine(dir ?? throw new DirectoryNotFoundException("no tests folder above the tests"), Stages, name);
    }

    private static byte[] RefsBytes(PixOrCopy[] refs)
    {
        var bytes = new byte[12 * refs.Length];
        for (int i = 0; i < refs.Length; i++)
        {
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12 * i), (int)refs[i].Mode);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12 * i + 4), refs[i].Len);
            BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(12 * i + 8), (int)refs[i].ArgbOrDistance);
        }
        return bytes;
    }

    private static string Sha256(ReadOnlySpan<byte> bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));

    // An 8-bit PAM of the encode corpus (DEPTH 3 or 4) as 0xAARRGGBB words.
    private static (uint[] Argb, int Width, int Height) Source(string name)
    {
        byte[] file = File.ReadAllBytes(VerificationAssets.Path($"conformance/webp-encode/sources/{name}.pam"));
        int width = 0;
        int height = 0;
        int depth = 0;
        int pos = 0;
        while (true)
        {
            int end = Array.IndexOf(file, (byte)'\n', pos);
            string line = Encoding.ASCII.GetString(file, pos, end - pos);
            pos = end + 1;
            if (line == "ENDHDR")
                break;
            string[] field = line.Split(' ');
            if (field[0] == "WIDTH")
                width = int.Parse(field[1], System.Globalization.CultureInfo.InvariantCulture);
            else if (field[0] == "HEIGHT")
                height = int.Parse(field[1], System.Globalization.CultureInfo.InvariantCulture);
            else if (field[0] == "DEPTH")
                depth = int.Parse(field[1], System.Globalization.CultureInfo.InvariantCulture);
        }
        var argb = new uint[width * height];
        for (int i = 0; i < argb.Length; i++)
        {
            ReadOnlySpan<byte> p = file.AsSpan(pos + depth * i, depth);
            uint alpha = depth == 4 ? p[3] : 255u;
            argb[i] = alpha << 24 | (uint)p[0] << 16 | (uint)p[1] << 8 | p[2];
        }
        return (argb, width, height);
    }

    private static (uint[] Argb, int Width, int Height) Crop((uint[] Argb, int Width, int Height) image, int width, int height)
    {
        var argb = new uint[width * height];
        for (int y = 0; y < height; y++)
            image.Argb.AsSpan(y * image.Width, width).CopyTo(argb.AsSpan(y * width));
        return (argb, width, height);
    }

    // One histogram can take a millisecond to compare with every cluster, so each is a point to cancel at: 256 tiles that
    // differ are costed, mapped to their clusters and added to them.
    [Fact]
    public void Every_histogram_of_an_image_is_a_checkpoint()
    {
        const int Side = 64;
        const int Tiles = 16 * 16;
        var refs = new Vp8LBackwardRefs(Side * Side);
        var random = new Random(5);
        for (int i = 0; i < Side * Side; i++)
            refs.Add(PixOrCopy.CreateLiteral((uint)random.Next()));
        var symbols = new uint[Tiles];
        int checks = 0;
        WebPCheckpoints.Hook = (_, _) => checks++;
        try
        {
            Vp8LHistogram.GetHistoImageSymbols(
                Side,
                Side,
                refs,
                100,
                false,
                2,
                0,
                new Vp8LHistogramSet(Tiles, 0),
                new Vp8LHistogram(0),
                symbols,
                CancellationToken.None
            );
        }
        finally
        {
            WebPCheckpoints.Hook = null;
        }

        Assert.InRange(checks, Tiles * 2, int.MaxValue);
    }
}

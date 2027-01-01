using System.Security.Cryptography;
using Darkraise.Games.DontStarve.Anim;
using Darkraise.Games.DontStarve.Formats;
using Darkraise.Imaging;
using Darkraise.Imaging.Codecs;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Tests.Games.DontStarve;

// Acceptance tests for the game format and project defects spec (KTEX statements), written from the spec's statements.
public sealed class GameFormatProjectDefectsKtexAcceptanceTests
{
    private static readonly KtexPixelFormat[] Decodable =
    [
        KtexPixelFormat.Dxt1,
        KtexPixelFormat.Dxt3,
        KtexPixelFormat.Dxt5,
        KtexPixelFormat.Rgba,
        KtexPixelFormat.Rgb,
    ];

    // Bytes level 0 of an 8 x 8 texture needs, from the spec's table: blocks of 8 or 16 bytes, 4 or 3 bytes a pixel.
    private static int Needed8x8(KtexPixelFormat f) =>
        f switch
        {
            KtexPixelFormat.Dxt1 => 32,
            KtexPixelFormat.Dxt3 or KtexPixelFormat.Dxt5 => 64,
            KtexPixelFormat.Rgba => 256,
            KtexPixelFormat.Rgb => 192,
            _ => throw new ArgumentOutOfRangeException(nameof(f)),
        };

    private static byte[] Pixels(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = (y * w + x) * 4;
            rgba[i] = (byte)(x * 7 + y);
            rgba[i + 1] = (byte)(y * 13 + x * 3);
            rgba[i + 2] = (byte)(x ^ y);
            rgba[i + 3] = 255;
        }
        return rgba;
    }

    private static KtexFile File(KtexPixelFormat format, int w, int h, int pitch, byte[] data)
    {
        var file = new KtexFile { Header = (uint)format << 4 };
        file.Mips.Add(new KtexMip(w, h, pitch, data));
        return file;
    }

    private static KtexFile FileWithNumber(int formatNumber, int w, int h, byte[] data)
    {
        var file = new KtexFile { Header = (uint)formatNumber << 4 };
        file.Mips.Add(new KtexMip(w, h, 0, data));
        return file;
    }

    // A complete w x h texture of the format as KTEX bytes; RGB is built by hand since the encoder does not write it.
    private static byte[] CompleteBytes(KtexPixelFormat format, int w, int h)
    {
        if (format != KtexPixelFormat.Rgb)
            return KtexEncoder.Encode(Pixels(w, h), w, h, format);
        var data = new byte[w * h * 3];
        for (var i = 0; i < data.Length; i++)
            data[i] = (byte)(i * 5 + 1);
        return File(format, w, h, w * 3, data).ToBytes();
    }

    private static byte[] Truncated(byte[] complete, int dataLength)
    {
        var parsed = KtexFile.Parse(complete);
        var m = parsed.Mips[0];
        var file = new KtexFile { Header = parsed.Header };
        file.Mips.Add(new KtexMip(m.Width, m.Height, m.Pitch, m.Data[..dataLength]));
        return file.ToBytes();
    }

    private static long AllocatedBy(Action call, out Exception? thrown)
    {
        thrown = null;
        var before = GC.GetAllocatedBytesForCurrentThread();
        try
        {
            call();
        }
        catch (Exception e)
        {
            thrown = e;
        }
        return GC.GetAllocatedBytesForCurrentThread() - before;
    }

    private static long Measure(Action call, out Exception? thrown)
    {
        AllocatedBy(call, out _);
        return AllocatedBy(call, out thrown);
    }

    private static string Hex(byte[] bytes) => Convert.ToHexString(bytes).ToLowerInvariant();

    // ---------- A1 ----------

    [Fact]
    public void a1_a_complete_texture_of_each_decodable_format_decodes_through_both_decoders()
    {
        foreach (var format in Decodable)
        {
            var bytes = CompleteBytes(format, 8, 8);

            Assert.True(KtexDecoder.TryDecode(bytes, out var image), $"{format} TryDecode");
            Assert.Equal(8, image!.Width);
            Assert.Equal(8, image.Height);
            Assert.Equal(256, image.Rgba.Length);

            var decoded = KtexFile.Parse(bytes).Decode(0, KtexAlpha.Straight);
            Assert.Equal(256, decoded.Length);
            Assert.Equal(image.Rgba, decoded);
        }
    }

    // ---------- A2 ----------

    [Fact]
    public void a2_a_header_only_16384_square_dxt1_is_refused_without_allocating()
    {
        var bytes = File(KtexPixelFormat.Dxt1, 16384, 16384, 32768, []).ToBytes();

        var allocated = Measure(() => Assert.False(KtexDecoder.TryDecode(bytes, out _)), out var thrown);

        Assert.Null(thrown);
        Assert.True(allocated < 1024 * 1024, $"allocated {allocated}");
    }

    // ---------- A3 ----------

    [Fact]
    public void a3_TryDecode_admits_exactly_half_and_refuses_one_byte_fewer()
    {
        foreach (var format in Decodable)
        {
            var complete = CompleteBytes(format, 8, 8);
            var half = Needed8x8(format) / 2;

            Assert.True(KtexDecoder.TryDecode(Truncated(complete, half), out var image), $"{format} at half");
            Assert.Equal(8, image!.Width);
            Assert.Equal(8, image.Height);
            Assert.False(KtexDecoder.TryDecode(Truncated(complete, half - 1), out _), $"{format} at half - 1");
        }
    }

    // ---------- A4 ----------

    [Fact]
    public void a4_Decode_admits_exactly_half_and_throws_DstFormatException_one_byte_fewer()
    {
        foreach (var format in Decodable)
        {
            var parsed = KtexFile.Parse(CompleteBytes(format, 8, 8));
            var m = parsed.Mips[0];
            var half = Needed8x8(format) / 2;

            var atHalf = File(format, 8, 8, m.Pitch, m.Data[..half]);
            Assert.Equal(256, atHalf.Decode(0, KtexAlpha.Straight).Length);

            var below = File(format, 8, 8, m.Pitch, m.Data[..(half - 1)]);
            Assert.Throws<DstFormatException>(() => below.Decode(0, KtexAlpha.Straight));
        }
    }

    // ---------- A5 ----------

    [Fact]
    public void a5_a_65535_square_dxt1_level_with_8_bytes_is_refused_without_allocating()
    {
        var file = File(KtexPixelFormat.Dxt1, 65535, 65535, 0, new byte[8]);

        var allocated = Measure(() => file.Decode(0, KtexAlpha.Straight), out var thrown);

        Assert.IsType<DstFormatException>(thrown);
        Assert.True(allocated < 1024 * 1024, $"allocated {allocated}");
    }

    // ---------- A6 ----------

    [Fact]
    public void a6_a_complete_1024_square_dxt5_decodes_in_under_6_MiB()
    {
        var bytes = KtexEncoder.Encode(Pixels(1024, 1024), 1024, 1024, KtexPixelFormat.Dxt5);
        var file = KtexFile.Parse(bytes);
        Assert.True(KtexDecoder.TryDecode(bytes, out _));

        var viaTry = Measure(() => KtexDecoder.TryDecode(bytes, out _), out var thrown1);
        var viaDecode = Measure(() => file.Decode(0, KtexAlpha.Straight), out var thrown2);

        Assert.Null(thrown1);
        Assert.Null(thrown2);
        Assert.True(viaTry < 6L * 1024 * 1024, $"TryDecode allocated {viaTry}");
        Assert.True(viaDecode < 6L * 1024 * 1024, $"Decode allocated {viaDecode}");
    }

    // ---------- A7 ----------

    [Fact]
    public void a7_bytes_a_raw_level_needs_follow_the_pitch_and_a_zero_dimension_needs_none()
    {
        // (height - 1) * pitch + width * bpp when the pitch is larger than width * bpp.
        Assert.Equal(2L * 32 + 5 * 4, KtexPixels.BytesNeeded(KtexPixelFormat.Rgba, 5, 3, 32));
        Assert.Equal(2L * 40 + 5 * 3, KtexPixels.BytesNeeded(KtexPixelFormat.Rgb, 5, 3, 40));
        Assert.Equal(0L, KtexPixels.BytesNeeded(KtexPixelFormat.Rgba, 0, 3, 32));
        Assert.Equal(0L, KtexPixels.BytesNeeded(KtexPixelFormat.Rgb, 5, 0, 40));

        // The same rule seen through the public decoder: 84 bytes needed, so 42 is admitted and 41 refused.
        var rgba = new byte[84];
        Assert.Equal(5 * 3 * 4, File(KtexPixelFormat.Rgba, 5, 3, 32, rgba[..42]).Decode(0, KtexAlpha.Straight).Length);
        Assert.Throws<DstFormatException>(() => File(KtexPixelFormat.Rgba, 5, 3, 32, rgba[..41]).Decode(0, KtexAlpha.Straight));

        foreach (var format in Decodable)
        {
            Assert.Empty(File(format, 0, 8, 0, []).Decode(0, KtexAlpha.Straight));
            Assert.Empty(File(format, 8, 0, 0, []).Decode(0, KtexAlpha.Straight));
        }
    }

    // ---------- A26 ----------

    [Fact]
    public void a26_negative_dimensions_and_undecodable_format_numbers_are_DstFormatException()
    {
        foreach (var format in Decodable)
        {
            Assert.Throws<DstFormatException>(() => File(format, -1, 8, 64, new byte[256]).Decode(0, KtexAlpha.Straight));
            Assert.Throws<DstFormatException>(() => File(format, 8, -1, 64, new byte[256]).Decode(0, KtexAlpha.Straight));
        }

        foreach (var number in new[] { 3, 6, 7, 31 })
        {
            Assert.Throws<DstFormatException>(() => FileWithNumber(number, 8, 8, new byte[64]).Decode(0, KtexAlpha.Straight));
            Assert.Throws<DstFormatException>(() => FileWithNumber(number, -1, 8, new byte[64]).Decode(0, KtexAlpha.Straight));
            Assert.Throws<DstFormatException>(() =>
                FileWithNumber(number, 65535, 65535, new byte[8]).Decode(0, KtexAlpha.Straight)
            );
            Assert.False(KtexDecoder.TryDecode(FileWithNumber(number, 8, 8, new byte[64]).ToBytes(), out _), $"format {number}");
        }
    }

    // ---------- A30 ----------

    [Fact]
    public void a30_a_limit_one_below_the_declared_size_refuses_and_a_limit_equal_to_it_decodes()
    {
        foreach (var format in Decodable)
        {
            var bytes = CompleteBytes(format, 64, 64);
            var file = KtexFile.Parse(bytes);
            var refusing = new[]
            {
                new DecodeLimits { MaxWidth = 63 },
                new DecodeLimits { MaxHeight = 63 },
                new DecodeLimits { MaxPixels = 4_095 },
            };
            foreach (var limits in refusing)
            {
                var viaTry = Measure(() => Assert.False(KtexDecoder.TryDecode(bytes, out _, limits)), out var thrownTry);
                Assert.Null(thrownTry);
                Assert.True(viaTry < 8 * 1024, $"{format} TryDecode allocated {viaTry}");

                var viaDecode = Measure(() => file.Decode(0, KtexAlpha.Straight, limits), out var thrown);
                Assert.IsType<LimitExceededException>(thrown);
                Assert.True(viaDecode < 8 * 1024, $"{format} Decode allocated {viaDecode}");
            }

            var exact = new[]
            {
                new DecodeLimits { MaxWidth = 64 },
                new DecodeLimits { MaxHeight = 64 },
                new DecodeLimits { MaxPixels = 4_096 },
                new DecodeLimits
                {
                    MaxWidth = 64,
                    MaxHeight = 64,
                    MaxPixels = 4_096,
                },
            };
            foreach (var limits in exact)
            {
                Assert.True(KtexDecoder.TryDecode(bytes, out var image, limits), $"{format} exact limits");
                Assert.Equal(64 * 64 * 4, image!.Rgba.Length);
                Assert.Equal(64 * 64 * 4, file.Decode(0, KtexAlpha.Straight, limits).Length);
            }
        }
    }

    // ---------- A32 (KTEX half) ----------

    [Fact]
    public void a32_a_token_cancelled_before_the_call_ends_both_KTEX_decoders()
    {
        var bytes = CompleteBytes(KtexPixelFormat.Dxt5, 64, 64);
        var file = KtexFile.Parse(bytes);
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var token = cts.Token;

        var viaTry = Measure(() => KtexDecoder.TryDecode(bytes, out _, DecodeLimits.Default, token), out var thrown1);
        var viaDecode = Measure(() => file.Decode(0, KtexAlpha.Straight, DecodeLimits.Default, token), out var thrown2);

        Assert.IsAssignableFrom<OperationCanceledException>(thrown1);
        Assert.IsAssignableFrom<OperationCanceledException>(thrown2);
        Assert.True(viaTry < 8 * 1024, $"TryDecode allocated {viaTry}");
        Assert.True(viaDecode < 8 * 1024, $"Decode allocated {viaDecode}");
    }

    // ---------- A33 (KTEX half) ----------

    [Fact]
    public void a33_old_KTEX_signatures_equal_the_new_overloads_and_null_limits_throw()
    {
        var good = CompleteBytes(KtexPixelFormat.Dxt5, 8, 8);
        var bad = Truncated(good, 31);

        Assert.True(KtexDecoder.TryDecode(good, out var a));
        Assert.True(KtexDecoder.TryDecode(good, out var b, DecodeLimits.Default, CancellationToken.None));
        Assert.Equal(a!.Rgba, b!.Rgba);
        Assert.Equal(a.Format, b.Format);
        Assert.False(KtexDecoder.TryDecode(bad, out var c));
        Assert.False(KtexDecoder.TryDecode(bad, out var d, DecodeLimits.Default, CancellationToken.None));
        Assert.Null(c);
        Assert.Null(d);

        var goodFile = KtexFile.Parse(good);
        Assert.Equal(
            goodFile.Decode(0, KtexAlpha.Premultiplied),
            goodFile.Decode(0, KtexAlpha.Premultiplied, DecodeLimits.Default, CancellationToken.None)
        );
        var badFile = KtexFile.Parse(bad);
        var oldFailure = Assert.Throws<DstFormatException>(() => badFile.Decode(0, KtexAlpha.Straight));
        var newFailure = Assert.Throws<DstFormatException>(() =>
            badFile.Decode(0, KtexAlpha.Straight, DecodeLimits.Default, CancellationToken.None)
        );
        Assert.Equal(oldFailure.Message, newFailure.Message);

        Assert.Throws<ArgumentNullException>(() => KtexDecoder.TryDecode(good, out _, null!));
        Assert.Throws<ArgumentNullException>(() => goodFile.Decode(0, KtexAlpha.Straight, null!));
    }

    // ---------- A34 (KTEX half) ----------

    [Fact]
    public void a34_DstFormatException_is_a_FileFormatException()
    {
        Assert.True(typeof(FileFormatException).IsAssignableFrom(typeof(DstFormatException)));
        Assert.True(typeof(FileFormatException).IsAssignableFrom(typeof(Darkraise.Games.SpaceRanger.Res.ResFormatException)));
    }

    // ---------- A42 ----------

    // Blocks of a 16 x 16 DXT3 level (every alpha nibble 0-15 appears; the colour endpoints are in both orders), and the
    // RGBA bytes Pillow 12.3.0 decoded from the same blocks in a DDS file (top-down rows), made with
    // python3 -I gen_dxt3.py: a DDS header ('DXT3', 16 x 16) in front of the blocks, Image.open(...).convert("RGBA").tobytes().
    private const string PillowBlocks =
        "3096fc52b81e74dae7ead8670d68c31e85eb41a70d63c92f3e161587328de843da3096fc52b81e7452a6954157b20d682f85eb41a70d63c9ec6c8fc57cd7328d"
        + "85eb41a70d63c92fcce44398a1fc57b2da3096fc52b81e7409049ac3c6217cd72f85eb41a70d63c9f1ee4623eb46a1fc74da3096fc52b81e481a8342106bc621"
        + "da3096fc52b81e74c0619f453590eb462f85eb41a70d63c9f670fd805ab5106b74da3096fc52b81e3aa04d9c7fda3590c92f85eb41a70d6377bfa4c7a4ff5ab5"
        + "2f85eb41a70d63c9fbf2b4dec9247fda74da3096fc52b81e521ef1fdee49a4ffc92f85eb41a70d63a9492e1d136ec9241e74da3096fc52b86b3c00753893ee49";

    private const string PillowPixels =
        "63fbc60091c69733ef5d3966ef5d399936d0de5510c7f7885dd9c5bb10c7f7ee6363a4aa4230addd4230ad004230ad336b9e63ffa7ab7322a7ab7355c6b27b88"
        + "ef5d39ccc09168ffc091682263fbc65584e3ad115dd9c54410c7f77736d0deaa84979c66a5cb94996363a4cc84979cffa7ab73bbc6b27beec6b27b11a7ab7344"
        + "91c69788ef5d39bbef5d39ee91c6971110c7f7dd36d0de0036d0de335dd9c5664230ad226363a455a5cb9488a5cb94bb89a46b776b9e63aaa7ab73dd6b9e6300"
        + "c091684491c6977763fbc6aaef5d39dd5dd9c59910c7f7cc10c7f7ff84e3ad22a5cb94ee84979c1184979c444230ad77c6b27b33a7ab73666b9e639989a46bcc"
        + "9c081855e79a6388ce694abbce694aee427c78aac671d6dd00824a008476a73365904fffaab76d22aab76d5565904f881849424418494277425118aa184942dd"
        + "e79a6311b5383144b5383177b53831aac671d66600824a99427c78cc00824affaab76dbb216931eeefdf8c1121693144344e2600264b3433264b346642511899"
        + "b53831dd9c0818009c0818339c08186600824a228476a7558476a788c671d6bb21693177efdf8caaaab76dddaab76d00264b34cc425118ff18494222344e2655"
        + "ce694a99e79a63ccb53831ffce694a228476a7eec671d611c671d6448476a777efdf8c3365904f6665904f9965904fcc42511888184942bb264b34ee18494211"
        + "42b2ffaa42b2ffdd4d89aa0063380033781cc8ff781cc822841cef55841cef889f5d8e449f5d8e779f5d8eaa9c8a6bddbdefbd99c6f721ccc0f189ffc0f18922"
        + "633800666338009942b2ffcc586055ff841cefbb841cefee7e1cdb11781cc844a230b200a230b2339c8a6b669f5d8e99c3f45555c3f45588c3f455bbc3f455ee"
        + "4d89aa2258605555586055884d89aabb731cb577731cb5aa841cefdd731cb5009c8a6bcc9c8a6bff9f5d8e22a504d655c0f18911c0f18944c6f72177c6f721aa"
        + "586055ee42b2ff116338004442b2ff777e1cdb33781cc866781cc899841cefcca504d688a504d6bb9c8a6beea230b211c6f721ddc6f72100c3f45533c0f18966"
        + "ded7a5ffee85cb22f75dde55e6aeb88865c69144b2c28e7765c691aab2c28edd288065994a344acc18a673ff4a344a22398e5aee4c943c115f9b1e44398e5a77"
        + "f75ddebbded7a5eeee85cb11f75dde44ffbe8c0065c6913318cb9466ffbe8c99395a575528806588395a57bb18a673ee5f9b1eaa398e5add73a200004c943c33"
        + "e6aeb877e6aeb8aae6aeb8ddded7a50018cb94ccffbe8cff65c6912265c6915518a67311395a57444a344a77288065aa4c943c665f9b1e994c943ccc5f9b1eff"
        + "ee85cb33ee85cb66ded7a599e6aeb8ccb2c28e88b2c28ebbb2c28eeeb2c28e114a344add18a67300395a57334a344a6673a200224c943c55398e5a8873a200bb";

    [Fact]
    public void a42_a_DXT3_level_decodes_to_the_pixels_Pillow_gave()
    {
        var blocks = Convert.FromHexString(PillowBlocks);
        var expected = Convert.FromHexString(PillowPixels);
        var file = File(KtexPixelFormat.Dxt3, 16, 16, 64, blocks);

        var decoded = file.Decode(0, KtexAlpha.Premultiplied);

        Assert.Equal(16 * 16 * 4, decoded.Length);
        // Row order aside: KTEX stores rows bottom-up and Decode returns them top-down; Pillow read them as stored.
        var stride = 16 * 4;
        for (var y = 0; y < 16; y++)
            Assert.Equal(Hex(expected[(y * stride)..((y + 1) * stride)]), Hex(decoded[((15 - y) * stride)..((16 - y) * stride)]));
    }

    // ---------- A43 ----------

    private static byte[] AlphaPixels(int w, int h)
    {
        var rgba = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var i = (y * w + x) * 4;
            rgba[i] = 200;
            rgba[i + 1] = 120;
            rgba[i + 2] = 40;
            rgba[i + 3] = (byte)((x + y * w) * 37 % 256);
        }
        rgba[3] = 255;
        rgba[7] = 0;
        return rgba;
    }

    private static int ExpectedAlpha(int a) => a is 0 or 255 ? a : (a * 15 + 127) / 255 * 17;

    [Fact]
    public void a43_Encode_writes_DXT3_with_16_byte_blocks_and_quantises_alpha()
    {
        foreach (var (w, h, mips) in new[] { (16, 16, 1), (16, 16, 5), (10, 6, 1) })
        {
            var source = AlphaPixels(w, h);
            var bytes = KtexEncoder.Encode(source, w, h, KtexPixelFormat.Dxt3, mips);

            var file = KtexFile.Parse(bytes);
            Assert.Equal(1u, (file.Header >> 4) & 0x1F);
            Assert.Equal(KtexPixelFormat.Dxt3, file.Format);
            var expectedMips = mips == 1 ? 1 : 5;
            Assert.Equal(expectedMips, file.Mips.Count);
            foreach (var m in file.Mips)
                Assert.Equal((m.Width + 3) / 4 * ((m.Height + 3) / 4) * 16, m.Data.Length);

            Assert.True(KtexDecoder.TryDecode(bytes, out var image));
            Assert.Equal(w, image!.Width);
            Assert.Equal(h, image.Height);
            for (var i = 0; i < w * h; i++)
                Assert.Equal(ExpectedAlpha(source[i * 4 + 3]), image.Rgba[i * 4 + 3]);
        }
    }

    // ---------- A44 ----------

    [Fact]
    public void a44_DXT3_width_limit_refusals_and_the_atlas_packer()
    {
        Assert.Equal(16380, KtexEncoder.MaxWidth(KtexPixelFormat.Dxt3));
        Assert.Throws<ArgumentOutOfRangeException>(() => KtexEncoder.Encode(new byte[16381 * 4], 16381, 1, KtexPixelFormat.Dxt3));
        Assert.Throws<NotSupportedException>(() => KtexEncoder.Encode(new byte[64], 4, 4, KtexPixelFormat.Rgb));
        Assert.Throws<NotSupportedException>(() => KtexEncoder.Encode(new byte[64], 4, 4, KtexPixelFormat.Unknown));

        var page = KleiAtlasPacker.BuildPage(
            16,
            16,
            [(new AtlasRect(0, 0, 8, 8), Pixels(8, 8)), (new AtlasRect(8, 8, 8, 8), Pixels(8, 8))]
        );
        var ktex = KleiAtlasPacker.ToKtex(page, KtexPixelFormat.Dxt3);
        Assert.Equal(KtexPixelFormat.Dxt3, ktex.Format);
        var bytes = ktex.ToBytes();
        Assert.True(KtexDecoder.TryDecode(bytes, out var image));
        Assert.Equal(16, image!.Width);
        Assert.Equal(16 * 16 * 4, ktex.Decode(0, KtexAlpha.Straight).Length);
        Assert.Equal(image.Rgba, KtexFile.Parse(bytes).Decode(0, KtexAlpha.Straight));
    }

    // ---------- A45 ----------

    private static (KtexFile Original, byte[] Edited) Dxt3Page()
    {
        var original = KtexFile.Parse(KtexEncoder.Encode(AlphaPixels32(), 32, 32, KtexPixelFormat.Dxt3, 6));
        var edited = original.Decode(0, KtexAlpha.Premultiplied);
        for (var y = 4; y < 12; y++)
        for (var x = 4; x < 12; x++)
        {
            var i = (y * 32 + x) * 4;
            edited[i] = (byte)(255 - edited[i]);
            edited[i + 1] = (byte)(edited[i + 1] / 2);
            edited[i + 2] = 17;
            edited[i + 3] = 255;
        }
        return (original, edited);
    }

    private static byte[] AlphaPixels32()
    {
        var rgba = new byte[32 * 32 * 4];
        for (var y = 0; y < 32; y++)
        for (var x = 0; x < 32; x++)
        {
            var i = (y * 32 + x) * 4;
            rgba[i] = (byte)(x * 8);
            rgba[i + 1] = (byte)(y * 8);
            rgba[i + 2] = (byte)((x + y) * 4);
            rgba[i + 3] = (byte)(255 - (x + y) * 3);
        }
        return rgba;
    }

    [Fact]
    public void a45_the_DXT3_block_patcher_matches_its_two_overloads_keeps_unchanged_blocks_and_feeds_the_delta()
    {
        var (original, edited) = Dxt3Page();

        var whole = KtexBlockPatch.Apply(original, edited);
        var patched = KtexBlockPatch.Apply(original, edited, [new AtlasRect(4, 4, 8, 8)], out var changed);

        Assert.Equal(Hex(whole.ToBytes()), Hex(patched.ToBytes()));
        Assert.NotNull(changed);
        Assert.NotEqual(Hex(original.ToBytes()), Hex(patched.ToBytes()));

        // Stored rows run bottom-up: top-down block rows 1 and 2 of 8 are stored rows 6 and 5; columns 1 and 2.
        Assert.Equal([41, 42, 49, 50], changed!.Order().ToArray());

        // Level 0: every other block keeps its stored bytes.
        var changedSet = changed.ToHashSet();
        for (var b = 0; b < 64; b++)
            if (!changedSet.Contains(b))
                Assert.Equal(
                    Hex(original.Mips[0].Data[(b * 16)..((b + 1) * 16)]),
                    Hex(patched.Mips[0].Data[(b * 16)..((b + 1) * 16)])
                );

        // Lower levels: a block whose level-0 footprint holds no changed block keeps its bytes. Level 1 is 16 x 16 and level 2 is 8 x 8.
        foreach (var (level, blocksPerRow) in new[] { (1, 4), (2, 2) })
            for (var b = 0; b < blocksPerRow * blocksPerRow; b++)
            {
                int bx = b % blocksPerRow,
                    by = b / blocksPerRow;
                var touches = changedSet.Any(c => (c % 8 >> level) == bx && (c / 8 >> level) == by);
                if (!touches)
                    Assert.Equal(
                        Hex(original.Mips[level].Data[(b * 16)..((b + 1) * 16)]),
                        Hex(patched.Mips[level].Data[(b * 16)..((b + 1) * 16)])
                    );
            }

        // DecodeBlocks writes those blocks' pixels as Decode gives them.
        var buffer = original.Decode(0, KtexAlpha.Premultiplied);
        KtexBlockPatch.DecodeBlocks(patched, changed, buffer);
        Assert.Equal(Hex(patched.Decode(0, KtexAlpha.Premultiplied)), Hex(buffer));

        // The delta over the reported blocks equals the whole delta.
        var viaBlocks = KtexBlockDelta.Diff(original, patched, changed);
        var viaWhole = KtexBlockDelta.Diff(original, patched);
        Assert.Equal(viaWhole.Bytes, viaBlocks.Bytes);
        Assert.Equal(
            Hex(viaWhole.Apply(original, reverse: false).ToBytes()),
            Hex(viaBlocks.Apply(original, reverse: false).ToBytes())
        );
        Assert.Equal(Hex(patched.ToBytes()), Hex(viaBlocks.Apply(original, reverse: false).ToBytes()));
        Assert.Equal(Hex(original.ToBytes()), Hex(viaBlocks.Apply(patched, reverse: true).ToBytes()));
    }

    // ---------- A46 ----------

    [Fact]
    public void a46_the_patcher_still_refuses_format_numbers_3_and_7()
    {
        foreach (var number in new[] { 3, 7 })
        {
            var page = FileWithNumber(number, 8, 8, new byte[64]);
            Assert.Throws<NotSupportedException>(() => KtexBlockPatch.Apply(page, new byte[8 * 8 * 4]));
        }
    }

    // SHA-256 of KtexBlockPatch.Apply's input and output at 197f05692, for the page and edit of the test below.
    private static readonly Dictionary<KtexPixelFormat, (string Input, string Output)> BaseCommitPatchHashes = new()
    {
        [KtexPixelFormat.Dxt1] = (
            "df9c4675fa0585ade332f966a1fb9c00df1027b34490a3d8dffa223941709291",
            "df13df747d368cfe5bfabf2743ea3487f7eefaf944277b3dc3312a9febf1ab55"
        ),
        [KtexPixelFormat.Dxt5] = (
            "e66687994da5cecac09569991e2ba14322f16725cadeab492f8dd35caf23507a",
            "ccf7efdfd94690f972d6227811c66fa9b65d1456e29116dbafc9a47d3b97532e"
        ),
        [KtexPixelFormat.Rgba] = (
            "a548a9524bf766ec970aa20e8834d5b42ee3eb304b060eb372197f062271c15e",
            "4743bb6c1bce67b00f0ab491c229a97f0d5f0bb06975950c8407b91bfbc6ba01"
        ),
        [KtexPixelFormat.Rgb] = (
            "7573c58554422c1ba066bc7941246567cf2515971c91bf185bc75644762f19f1",
            "cd839e59b7edbf944e18eb4a761237be2e5bda79d62a6ad8abaa400a86f54a65"
        ),
    };

    [Fact]
    public void a46_the_patcher_leaves_DXT1_DXT5_RGBA_and_RGB_pages_as_a_re_encode_of_the_changed_blocks_would()
    {
        foreach (var format in new[] { KtexPixelFormat.Dxt1, KtexPixelFormat.Dxt5, KtexPixelFormat.Rgba, KtexPixelFormat.Rgb })
        {
            var original = KtexFile.Parse(CompleteBytes(format, 16, 16));
            Assert.Equal(
                BaseCommitPatchHashes[format].Input,
                Convert.ToHexString(SHA256.HashData(original.ToBytes())).ToLowerInvariant()
            );
            var same = original.Decode(0, KtexAlpha.Premultiplied);

            // No pixel changed: every byte stays.
            Assert.Equal(Hex(original.ToBytes()), Hex(KtexBlockPatch.Apply(original, same).ToBytes()));

            var edited = (byte[])same.Clone();
            for (var i = 0; i < 4 * 4; i++)
            {
                edited[i * 4] = (byte)(255 - edited[i * 4]);
                edited[i * 4 + 3] = 255;
            }
            var patched = KtexBlockPatch.Apply(original, edited);
            Assert.Equal(
                BaseCommitPatchHashes[format].Output,
                Convert.ToHexString(SHA256.HashData(patched.ToBytes())).ToLowerInvariant()
            );
            Assert.Equal(original.Header, patched.Header);
            Assert.Equal(original.Mips.Count, patched.Mips.Count);
            // Level 0 pixels of the edited first row are what the format can hold of the edit.
            var decoded = patched.Decode(0, KtexAlpha.Premultiplied);
            if (format is KtexPixelFormat.Rgba)
                Assert.Equal(Hex(edited), Hex(decoded));
            // The last pixel row (stored first) is untouched by an edit in the first top-down row.
            Assert.Equal(Hex(same[(15 * 64)..(16 * 64)]), Hex(decoded[(15 * 64)..(16 * 64)]));
        }
    }
}

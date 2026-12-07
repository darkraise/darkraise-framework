using System.Security.Cryptography;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// ALPH encoding against libwebp: stages/<case>.alpha.json is webp_encode_reference --dump-alpha of the case, the
// method and filter in the ALPH header WebPEncode wrote and the SHA-256 of that chunk's payload.
public sealed class WebPAlphaEncoderTests
{
    private const uint AlphaFlag = 0x10;

    public static TheoryData<string> AlphaCases() =>
        new(
            "alpha-lossy-q0-m4",
            "alpha-lossy-q25-m4",
            "alpha-lossy-q50-m4",
            "alpha-lossy-q75-m0",
            "alpha-lossy-q75-m4",
            "alpha-lossy-q75-m6",
            "alpha-lossy-q90-m4",
            "alpha-lossy-q100-m4"
        );

    [Theory]
    [MemberData(nameof(AlphaCases))]
    public void Payload_matches_libwebp(string id)
    {
        using JsonDocument fixture = JsonDocument.Parse(File.ReadAllBytes(Vp8LEncoderEntropyTests.StagePath($"{id}.alpha.json")));
        JsonElement root = fixture.RootElement;
        WebPEncodeCase row = Corpus.Value.Cases.Single(c => c.Id == id);
        WebPPicture picture = Vp8EncoderAnalysisTests.Picture(row);
        Assert.True(picture.HasTransparency());

        byte[] payload = WebPAlphaEncoder.Encode(
            picture.A!,
            picture.Width,
            picture.Height,
            new WebPEncoderOptions { Quality = row.Quality, Effort = row.Effort },
            CancellationToken.None
        );

        Assert.Equal(root.GetProperty("method").GetInt32(), payload[0] & 3);
        Assert.Equal(root.GetProperty("filter").GetInt32(), (payload[0] >> 2) & 3);
        Assert.Equal(root.GetProperty("payloadSha256").GetString(), Convert.ToHexStringLower(SHA256.HashData(payload)));
    }

    // A lossy still lists VP8X and ALPH only when a pixel's alpha is below 255: VP8X with only the alpha flag, then
    // ALPH, then VP8.
    [Fact]
    public void Opaque_frame_writes_no_alph()
    {
        WebPListing opaque = WebPTestReader.List(EncodeLossy(255));
        Assert.Equal(["VP8 "], opaque.Chunks.Select(c => c.FourCc));
        Assert.Equal(0u, opaque.VP8XFlags);

        WebPListing translucent = WebPTestReader.List(EncodeLossy(254));
        Assert.Equal(["VP8X", "ALPH", "VP8 "], translucent.Chunks.Select(c => c.FourCc));
        Assert.Equal(AlphaFlag, translucent.VP8XFlags);
        Assert.Equal((24, 20), (translucent.CanvasWidth, translucent.CanvasHeight));
    }

    // A 4x3 plane through each forward filter (none, horizontal, vertical, gradient), against values worked by hand (mod 256; the gradient clips its
    // prediction to 0..255), and the decoder's unfilter of a method-0 ALPH chunk gives the plane back.
    [Theory]
    [InlineData(0, new byte[] { 10, 20, 15, 40, 12, 30, 200, 0, 255, 1, 100, 90 })]
    [InlineData(1, new byte[] { 10, 10, 251, 25, 2, 18, 170, 56, 243, 2, 99, 246 })]
    [InlineData(2, new byte[] { 10, 10, 251, 25, 2, 10, 185, 216, 243, 227, 156, 90 })]
    [InlineData(3, new byte[] { 10, 10, 251, 25, 2, 8, 175, 31, 243, 2, 185, 90 })]
    public void Each_forward_filter(int filter, byte[] expected)
    {
        byte[] plane = [10, 20, 15, 40, 12, 30, 200, 0, 255, 1, 100, 90];
        var filtered = new byte[plane.Length];

        WebPAlphaEncoder.Filter(plane, 4, 3, (WebPAlphaFilter)filter, filtered);

        Assert.Equal(expected, filtered);
        byte[] alph = [(byte)(filter << 2), .. filtered];
        var decoded = new byte[plane.Length];
        long charged = 0;
        WebPAlphaDecoder.Decode(
            alph,
            4,
            3,
            decoded,
            false,
            DecodeLimits.Default,
            ref charged,
            CancellationToken.None,
            out int rows
        );
        Assert.Equal(3, rows);
        Assert.Equal(plane, decoded);
    }

    private static readonly Lazy<WebPEncodeCorpus> Corpus = new(() =>
        WebPEncodeCorpus.Load(VerificationAssets.Path("conformance/webp-encode"))
    );

    // A 24x20 lossy encode of a colour gradient, opaque except the last pixel's alpha.
    private static byte[] EncodeLossy(byte lastAlpha)
    {
        var buffer = EnginePixelBuffer.Allocate(24, 20, PixelFormat.Rgba8);
        try
        {
            for (int y = 0; y < 20; y++)
            {
                Span<byte> row = buffer.GetRow(0, y)[..(24 * 4)];
                for (int x = 0; x < 24; x++)
                {
                    row[4 * x] = (byte)(10 * x);
                    row[4 * x + 1] = (byte)(12 * y);
                    row[4 * x + 2] = (byte)(x * y);
                    row[4 * x + 3] = 255;
                }
            }
            buffer.GetRow(0, 19)[(24 * 4) - 1] = lastAlpha;
            using var output = new MemoryStream();
            new WebPCodec().Encode(
                [new EncodeFrame(buffer, TimeSpan.Zero)],
                output,
                new WebPEncoderOptions(),
                CancellationToken.None
            );
            return output.ToArray();
        }
        finally
        {
            buffer.Dispose();
        }
    }
}

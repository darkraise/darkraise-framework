using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// The spec's A18 bar: the managed encodes of benchmark.webp's 24 photographs against the corpus's libwebp files.
// benchmark.webp and benchmark.png are milestone assets no push fetches; gate 6's corpus=true dispatch runs this.
[Corpus]
public sealed class WebPSizeTargetTests
{
    private const int Photographs = 24;

    [Fact]
    public void Sizes_within_targets()
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        CodecRegistry registry = CodecRegistry.CreateDefault();
        long managedLossy = 0,
            corpusLossy = 0,
            managedLossless = 0,
            corpusLossless = 0;
        double managedSsim = 0,
            corpusSsim = 0;
        for (int k = 1; k <= Photographs; k++)
        {
            using EnginePixelBuffer source = registry.DecodeToBuffer(
                ByteSource.FromFile(VerificationAssets.Path($"benchmark/png/images/kodim{k:00}.png")),
                target: PixelFormat.Rgba8,
                cancellationToken: ct
            );

            byte[] lossy = Encode(source, lossless: false, ct);
            byte[] corpus = File.ReadAllBytes(VerificationAssets.Path($"benchmark/webp/images/kodim{k:00}-lossy.webp"));
            managedLossy += lossy.Length;
            corpusLossy += corpus.Length;
            managedSsim += Ssim(registry, source, lossy, ct);
            corpusSsim += Ssim(registry, source, corpus, ct);

            managedLossless += Encode(source, lossless: true, ct).Length;
            corpusLossless += new FileInfo(VerificationAssets.Path($"benchmark/webp/images/kodim{k:00}-lossless.webp")).Length;
        }

        Assert.True(managedLossy <= corpusLossy * 1.10, $"lossy: managed {managedLossy} bytes, libwebp {corpusLossy} bytes");
        Assert.True(
            managedSsim / Photographs >= corpusSsim / Photographs,
            $"lossy mean SSIM: managed {managedSsim / Photographs}, libwebp {corpusSsim / Photographs}"
        );
        Assert.True(
            managedLossless <= corpusLossless * 1.05,
            $"lossless: managed {managedLossless} bytes, libwebp {corpusLossless} bytes"
        );
    }

    private static byte[] Encode(EnginePixelBuffer source, bool lossless, CancellationToken ct)
    {
        using var output = new MemoryStream();
        new WebPCodec().Encode(
            [new EncodeFrame(source)],
            output,
            new WebPEncoderOptions
            {
                Lossless = lossless,
                Quality = 75,
                Effort = 4,
            },
            ct
        );
        return output.ToArray();
    }

    private static double Ssim(CodecRegistry registry, EnginePixelBuffer source, byte[] webp, CancellationToken ct)
    {
        using EnginePixelBuffer decoded = registry.DecodeToBuffer(
            ByteSource.FromMemory(webp),
            target: PixelFormat.Rgba8,
            cancellationToken: ct
        );
        return LumaSsim.Mean(source, decoded);
    }
}

public sealed class WebPSizeTargetLumaSsimTests
{
    [Fact]
    public void Luma_ssim_known_values()
    {
        using EnginePixelBuffer halves = Gray((x, _) => x < 4 ? 0 : 200);
        using EnginePixelBuffer flat = Gray((_, _) => 100);
        using EnginePixelBuffer softer = Gray((x, _) => x < 4 ? 50 : 150);
        const double c2 = 0.03 * 255 * (0.03 * 255);

        Assert.Equal(1.0, LumaSsim.Mean(halves, halves), 12);
        // One window, both means 100: SSIM = (2 cov + C2) / (var a + var b + C2), the luminance term being 1.
        // halves against flat: var 10,000 and 0, cov 0.
        Assert.Equal(c2 / (10_000 + c2), LumaSsim.Mean(halves, flat), 12);
        // halves against softer: var 10,000 and 2,500, cov 5,000.
        Assert.Equal((10_000 + c2) / (12_500 + c2), LumaSsim.Mean(halves, softer), 12);
    }

    // An 8×8 opaque grey image; R = G = B keeps BT.601 luma equal to the grey level.
    private static EnginePixelBuffer Gray(Func<int, int, int> level)
    {
        var buffer = EnginePixelBuffer.Allocate(8, 8, PixelFormat.Rgba8);
        for (int y = 0; y < 8; y++)
        {
            Span<byte> row = buffer.GetRow(0, y);
            for (int x = 0; x < 8; x++)
            {
                var v = (byte)level(x, y);
                row[(x * 4)..((x * 4) + 4)].Fill(v);
                row[(x * 4) + 3] = 255;
            }
        }
        return buffer;
    }
}

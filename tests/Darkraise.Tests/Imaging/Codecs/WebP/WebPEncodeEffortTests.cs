using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.WebP;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Tests.Codecs.WebP;

// A36's managed half: every effort, lossy and lossless, encodes the photograph as libwebp does and decodes back to the
// photograph, exactly when lossless (libwebp's decode of the same files is generate.py webp-encode:verify, Task 36).
public sealed class WebPEncodeEffortTests
{
    private static readonly string CorpusDirectory = VerificationAssets.Path("conformance/webp-encode");

    private static readonly Lazy<WebPEncodeCorpus> Corpus = new(() => WebPEncodeCorpus.Load(CorpusDirectory));

    public static TheoryData<int, bool> EffortCases()
    {
        var data = new TheoryData<int, bool>();
        for (int effort = 0; effort <= 6; effort++)
        {
            data.Add(effort, false);
            data.Add(effort, true);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(EffortCases))]
    public void Every_effort_encodes_and_decodes(int effort, bool lossless)
    {
        WebPEncodeCase row = Corpus.Value.Cases.Single(c => c.Id == $"photo-{(lossless ? "lossless" : "lossy")}-q75-m{effort}");
        Assert.Equal((75, effort, lossless), (row.Quality, row.Effort, row.Lossless));

        byte[] encoded = WebPEncodeCorpus.Encode(CorpusDirectory, row);

        Assert.Equal(File.ReadAllBytes(Path.Combine(CorpusDirectory, row.Output)), encoded);
        using EnginePixelBuffer source = WebPEncodeCorpus.ReadRgba8(
            Path.Combine(CorpusDirectory, row.Sources.Single()),
            PixelFormat.Rgba8
        );
        using IByteSource file = ByteSource.FromMemory(encoded);
        using var sink = new BufferSink();
        new WebPCodec().Decode(file, new DecodeRequest(), sink, CancellationToken.None);
        using EnginePixelBuffer decoded = sink.TakeBuffer();
        Assert.Equal((source.Width, source.Height, PixelFormat.Rgba8), (decoded.Width, decoded.Height, decoded.Format));
        byte[] expected = Pixels(source);
        byte[] actual = Pixels(decoded);
        if (lossless)
        {
            // The photograph is opaque, so exact = 0 changes no pixel: the decode is the source.
            Assert.Equal(expected, actual);
            return;
        }
        // libwebp's decode of the same bytes is the verify dispatch's; here a lossy decode must be the photograph at
        // quality 75: opaque, and at 30 dB PSNR or better over R, G and B.
        double squares = 0;
        for (int i = 0; i < expected.Length; i += 4)
        {
            Assert.Equal(255, actual[i + 3]);
            for (int c = 0; c < 3; c++)
                squares += (expected[i + c] - actual[i + c]) * (expected[i + c] - actual[i + c]);
        }
        double psnr = 10 * Math.Log10(255.0 * 255 / (squares / (3.0 * expected.Length / 4)));
        Assert.True(psnr >= 30, $"PSNR {psnr:F2} dB");
    }

    private static byte[] Pixels(EnginePixelBuffer buffer)
    {
        byte[] pixels = new byte[buffer.Width * buffer.Height * 4];
        for (int y = 0; y < buffer.Height; y++)
            buffer.GetRow(0, y).CopyTo(pixels.AsSpan(y * buffer.Width * 4));
        return pixels;
    }
}

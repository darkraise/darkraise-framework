namespace Darkraise.Tests.Games.DontStarve.Anim;

using Darkraise.Games.DontStarve.Formats;

/// <summary>The repack's resample, page build and block encoders run in parallel above a size; each must give the bytes
/// of the serial loop it replaced, which these tests keep as references.</summary>
public class ParallelEncodeTests
{
    [Theory]
    [InlineData(640, 360, 320, 180)]
    [InlineData(211, 97, 640, 360)]
    [InlineData(512, 512, 512, 512)]
    [InlineData(300, 900, 75, 450)]
    public void Resize_LargeImages_GiveTheSerialBytes(int w, int h, int nw, int nh)
    {
        byte[] rgba = KtexFileTests.Noise(w, h, 11);
        Assert.Equal(SerialResize(rgba, w, h, nw, nh), PilAntialias.Resize(rgba, w, h, nw, nh));
    }

    [Fact]
    public void BuildPage_ManyOverlappingRegions_GivesTheSerialPage()
    {
        var regions = new List<(AtlasRect Rect, byte[] StraightRgba)>();
        var random = new Random(5);
        for (int i = 0; i < 40; i++)
        {
            int rw = random.Next(1, 300),
                rh = random.Next(1, 300);
            regions.Add(
                (
                    new AtlasRect(random.Next(0, 512 - rw) & ~3, random.Next(0, 512 - rh) & ~3, rw, rh),
                    KtexFileTests.Noise(rw, rh, i)
                )
            );
        }

        var page = KleiAtlasPacker.BuildPage(512, 256, regions);
        var serial = SerialBuildPage(512, 256, regions);

        Assert.Equal(serial.Count, page.StraightLevels.Count);
        for (int l = 0; l < serial.Count; l++)
            Assert.Equal(serial[l].Rgba, page.StraightLevels[l].Rgba);
    }

    [Fact]
    public void WholeImageEncoders_LargeImages_GiveThePerBlockBytes()
    {
        const int w = 520,
            h = 260;
        byte[] rgba = KtexFileTests.Noise(w, h, 13);
        byte[] bc1 = BlockCompression.EncodeBc1(rgba, w, h),
            bc3 = BlockCompression.EncodeBc3(rgba, w, h);
        Span<byte> b8 = stackalloc byte[8],
            b16 = stackalloc byte[16];
        for (int gy = 0; gy < h / 4; gy++)
        for (int gx = 0; gx < w / 4; gx++)
        {
            int i = gy * (w / 4) + gx;
            BlockCompression.EncodeBc1Block(rgba, w, h, gx, gy, b8);
            Assert.True(b8.SequenceEqual(bc1.AsSpan(i * 8, 8)), $"DXT1 block {gx},{gy}");
            BlockCompression.EncodeBc3Block(rgba, w, h, gx, gy, b16);
            Assert.True(b16.SequenceEqual(bc3.AsSpan(i * 16, 16)), $"DXT5 block {gx},{gy}");
        }
    }

    // KleiAtlasPacker.BuildPage before it ran in parallel.
    private static List<KtexLevel> SerialBuildPage(int width, int height, List<(AtlasRect Rect, byte[] StraightRgba)> regions)
    {
        var levels = new List<KtexLevel>();
        int w = width,
            h = height,
            divisor = 1;
        while (true)
        {
            var canvas = new byte[w * h * 4];
            foreach (var (rect, rgba) in regions)
            {
                int bw = rect.Width / divisor,
                    bh = rect.Height / divisor;
                if (bw <= 0 || bh <= 0)
                    continue;
                byte[] resized = SerialResize(rgba, rect.Width, rect.Height, bw, bh);
                int x0 = rect.X / divisor,
                    y0 = rect.Y / divisor;
                for (int y = 0; y < bh && y0 + y < h; y++)
                {
                    int n = Math.Min(bw, w - x0);
                    if (n > 0)
                        Array.Copy(resized, y * bw * 4, canvas, ((y0 + y) * w + x0) * 4, n * 4);
                }
            }
            levels.Add(new KtexLevel(w, h, canvas));
            divisor <<= 1;
            if (w == 1 && h == 1)
                break;
            w = Math.Max(1, w >> 1);
            h = Math.Max(1, h >> 1);
        }
        return levels;
    }

    // PilAntialias.Resize before it ran in parallel.
    private static byte[] SerialResize(byte[] rgba, int width, int height, int newWidth, int newHeight)
    {
        if ((long)width * newHeight < (long)newWidth * height)
            return SerialStretch(SerialStretch(rgba, width, height, width, newHeight), width, newHeight, newWidth, newHeight);
        return SerialStretch(SerialStretch(rgba, width, height, newWidth, height), newWidth, height, newWidth, newHeight);
    }

    private static byte[] SerialStretch(byte[] src, int w, int h, int ow, int oh)
    {
        bool horizontal = h == oh;
        int inSize = horizontal ? w : h,
            outSize = horizontal ? ow : oh;
        float scale = (float)inSize / outSize,
            filterscale = scale,
            support = 3.0f;
        if (filterscale < 1.0f)
        {
            filterscale = 1.0f;
            support = 0.5f;
        }
        support *= filterscale;
        var k = new float[(int)support * 2 + 10];
        var dst = new byte[ow * oh * 4];
        for (int o = 0; o < outSize; o++)
        {
            float center = (float)((o + 0.5) * scale);
            float ww = 0.0f,
                ss = 1.0f / filterscale;
            float min = (float)Math.Floor(center - support);
            if (min < 0.0f)
                min = 0.0f;
            float max = (float)Math.Ceiling(center + support);
            if (max > inSize)
                max = inSize;
            int lo = (int)min,
                hi = (int)max;
            for (int i = lo; i < hi; i++)
            {
                float weight = Filter((float)((i - center + 0.5) * ss)) * ss;
                k[i - lo] = weight;
                ww = (float)((double)ww + weight);
            }
            ww = ww == 0.0f ? 1.0f : 1.0f / ww;
            int lines = horizontal ? oh : ow;
            for (int line = 0; line < lines; line++)
            for (int b = 0; b < 4; b++)
            {
                float acc = 0.0f;
                for (int i = lo; i < hi; i++)
                {
                    int s = horizontal ? (line * w + i) * 4 + b : (i * w + line) * 4 + b;
                    acc = (float)(acc + src[s] * (double)k[i - lo]);
                }
                acc = (float)((double)acc * ww + 0.5);
                int d = horizontal ? (line * ow + o) * 4 + b : (o * ow + line) * 4 + b;
                dst[d] =
                    acc < 0.5f ? (byte)0
                    : acc >= 255.0f ? (byte)255
                    : (byte)acc;
            }
        }
        return dst;
    }

    private static float Filter(float x) => -3.0f <= x && x < 3.0f ? Sinc(x) * Sinc(x / 3) : 0.0f;

    private static float Sinc(float x)
    {
        if (x == 0.0f)
            return 1.0f;
        float px = (float)(x * Math.PI);
        return (float)(Math.Sin(px) / px);
    }
}

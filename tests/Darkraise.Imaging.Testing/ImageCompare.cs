namespace Darkraise.Imaging.Testing;

public readonly record struct RectI(int X, int Y, int Width, int Height);

public readonly record struct MaskMetrics(double IoU, double MeanAbsoluteError);

public sealed record ImageDiffResult(
    bool Pass,
    double MaxDelta,
    double MeanDelta,
    double? Ssim,
    RectI WorstRegion,
    string? DiffImagePath
);

public static class ImageCompare
{
    public static ImageDiffResult Diff(
        in PixelBuffer actual,
        in PixelBuffer expected,
        in ToleranceSpec tolerance,
        string? diffDir = null
    )
    {
        if (
            actual.Width != expected.Width
            || actual.Height != expected.Height
            || actual.Channels != expected.Channels
        )
            throw new ArgumentException("Image geometry mismatch.");
        double max = 0,
            sum = 0;
        long count = 0;
        int worstX = 0,
            worstY = 0;
        for (int y = 0; y < actual.Height; y++)
        for (int x = 0; x < actual.Width; x++)
        for (int c = 0; c < actual.Channels; c++)
        {
            double d = Math.Abs(actual.SampleAt(x, y, c) - expected.SampleAt(x, y, c));
            sum += d;
            count++;
            if (d > max)
            {
                max = d;
                worstX = x;
                worstY = y;
            }
        }
        double mean = count == 0 ? 0 : sum / count;
        double? ssim = tolerance.MinSsim is null ? null : Ssim(actual, expected);
        bool pass =
            max <= tolerance.MaxPerChannelDelta
            && (tolerance.MeanDelta is null || mean <= tolerance.MeanDelta.Value)
            && (tolerance.MinSsim is null || ssim >= tolerance.MinSsim.Value);
        var worst = new RectI(
            Math.Max(0, worstX - 16),
            Math.Max(0, worstY - 16),
            Math.Min(32, actual.Width),
            Math.Min(32, actual.Height)
        );
        string? diffPath = null;
        if (!pass && diffDir is not null)
        {
            Directory.CreateDirectory(diffDir);
            diffPath = Path.Combine(diffDir, "diff.png");
            Png.Encode(Amplify(actual, expected), diffPath);
        }
        return new ImageDiffResult(pass, max, mean, ssim, worst, diffPath);
    }

    private static PixelBuffer Amplify(in PixelBuffer a, in PixelBuffer e)
    {
        var d = PixelBuffer.Allocate(a.Width, a.Height, 4, BitDepth.Eight);
        int scale = a.Depth == BitDepth.Sixteen ? 257 : 1;
        for (int y = 0; y < a.Height; y++)
        for (int x = 0; x < a.Width; x++)
        {
            int m = 0;
            for (int c = 0; c < Math.Min(a.Channels, 3); c++)
                m = Math.Max(m, Math.Abs(a.SampleAt(x, y, c) - e.SampleAt(x, y, c)) / scale);
            byte v = (byte)Math.Min(255, m * 8); // 8× amplification for visibility
            d.SetSample(x, y, 0, v);
            d.SetSample(x, y, 1, v);
            d.SetSample(x, y, 2, v);
            d.SetSample(x, y, 3, 255);
        }
        return d;
    }

    public static double Ssim(in PixelBuffer a, in PixelBuffer b)
    {
        // Rec.709 luma, 11×11 Gaussian σ=1.5, constants for the 0..255 dynamic range (doc 14 §Image metrics).
        if (a.Width != b.Width || a.Height != b.Height)
            throw new ArgumentException("Image geometry mismatch.");
        if (a.Width < 11 || a.Height < 11)
            throw new ArgumentException(
                "SSIM requires each dimension to be at least the 11×11 window size."
            );
        double[] luA = Luma(a),
            luB = Luma(b);
        double[] w = GaussianWindow(11, 1.5);
        const double c1 = 6.5025,
            c2 = 58.5225; // (0.01*255)^2, (0.03*255)^2
        double total = 0;
        int n = 0;
        for (int y = 5; y < a.Height - 5; y++)
        for (int x = 5; x < a.Width - 5; x++)
        {
            double ma = 0,
                mb = 0;
            for (int j = -5; j <= 5; j++)
            for (int i = -5; i <= 5; i++)
            {
                double g = w[(j + 5) * 11 + (i + 5)];
                ma += g * luA[(y + j) * a.Width + x + i];
                mb += g * luB[(y + j) * a.Width + x + i];
            }
            double va = 0,
                vb = 0,
                cov = 0;
            for (int j = -5; j <= 5; j++)
            for (int i = -5; i <= 5; i++)
            {
                double g = w[(j + 5) * 11 + (i + 5)];
                double da = luA[(y + j) * a.Width + x + i] - ma,
                    db = luB[(y + j) * a.Width + x + i] - mb;
                va += g * da * da;
                vb += g * db * db;
                cov += g * da * db;
            }
            total +=
                ((2 * ma * mb + c1) * (2 * cov + c2)) / ((ma * ma + mb * mb + c1) * (va + vb + c2));
            n++;
        }
        return n == 0 ? double.NaN : total / n;
    }

    private static double[] Luma(in PixelBuffer p)
    {
        var lu = new double[p.Width * p.Height];
        double s = p.Depth == BitDepth.Sixteen ? 1.0 / 257 : 1.0;
        for (int y = 0; y < p.Height; y++)
        for (int x = 0; x < p.Width; x++)
        {
            if (p.Channels == 1)
            {
                lu[y * p.Width + x] = p.SampleAt(x, y, 0) * s;
                continue;
            }
            lu[y * p.Width + x] =
                (
                    0.2126 * p.SampleAt(x, y, 0)
                    + 0.7152 * p.SampleAt(x, y, 1)
                    + 0.0722 * p.SampleAt(x, y, 2)
                ) * s;
        }
        return lu;
    }

    private static double[] GaussianWindow(int size, double sigma)
    {
        var w = new double[size * size];
        double sum = 0;
        int r = size / 2;
        for (int j = -r; j <= r; j++)
        for (int i = -r; i <= r; i++)
        {
            double g = Math.Exp(-(i * i + j * j) / (2 * sigma * sigma));
            w[(j + r) * size + (i + r)] = g;
            sum += g;
        }
        for (int k = 0; k < w.Length; k++)
            w[k] /= sum;
        return w;
    }

    public static MaskMetrics CompareMasks(in PixelBuffer actual, in PixelBuffer referenceMatte)
    {
        if (actual.Width != referenceMatte.Width || actual.Height != referenceMatte.Height)
            throw new ArgumentException("Image geometry mismatch.");
        long inter = 0,
            union = 0,
            absErr = 0,
            count = 0;
        int max = actual.Depth == BitDepth.Sixteen ? 65535 : 255;
        for (int y = 0; y < actual.Height; y++)
        for (int x = 0; x < actual.Width; x++)
        {
            int a = actual.SampleAt(x, y, 0),
                r = referenceMatte.SampleAt(x, y, 0);
            bool ba = a >= max / 2,
                br = r >= max / 2;
            if (ba && br)
                inter++;
            if (ba || br)
                union++;
            absErr += Math.Abs(a - r);
            count++;
        }
        return new MaskMetrics(
            union == 0 ? 1.0 : (double)inter / union,
            count == 0 ? 0 : (double)absErr / count / max
        );
    }

    public static double FlatRegionSigma(in PixelBuffer image, RectI flatRegion)
    {
        double sum = 0,
            sumSq = 0;
        int n = 0;
        for (int y = flatRegion.Y; y < flatRegion.Y + flatRegion.Height; y++)
        for (int x = flatRegion.X; x < flatRegion.X + flatRegion.Width; x++)
        {
            double lu =
                image.Channels == 1
                    ? image.SampleAt(x, y, 0)
                    : 0.2126 * image.SampleAt(x, y, 0)
                        + 0.7152 * image.SampleAt(x, y, 1)
                        + 0.0722 * image.SampleAt(x, y, 2);
            sum += lu;
            sumSq += lu * lu;
            n++;
        }
        return n == 0 ? 0 : Math.Sqrt(Math.Max(0, sumSq / n - (sum / n) * (sum / n)));
    }
}

using Darkraise.Imaging.Pixels;
using EnginePixelBuffer = Darkraise.Imaging.Pixels.PixelBuffer;

namespace Darkraise.Imaging.Testing;

/// <summary>
/// The SSIM of the WebP spec's A18: BT.601 luma (<c>(299 R + 587 G + 114 B) / 1000</c>, alpha ignored) over every 8×8
/// window at stride 1 with uniform weights and population statistics, K1 0.01, K2 0.03 and L 255, averaged over the
/// windows. <see cref="ImageCompare.Ssim"/> is a different measure (an 11×11 Gaussian on Rec.709 luma).
/// </summary>
public static class LumaSsim
{
    private const int Window = 8;
    private const double C1 = 0.01 * 255 * (0.01 * 255);
    private const double C2 = 0.03 * 255 * (0.03 * 255);

    public static double Mean(EnginePixelBuffer a, EnginePixelBuffer b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        if (a.Width != b.Width || a.Height != b.Height)
            throw new ArgumentException("The images differ in size.");
        if (a.Width < Window || a.Height < Window)
            throw new ArgumentException($"Each side must be at least the {Window}×{Window} window.");

        int width = a.Width,
            height = a.Height;
        double[] x = Luma(a),
            y = Luma(b);
        var xx = new double[x.Length];
        var yy = new double[x.Length];
        var xy = new double[x.Length];
        for (int i = 0; i < x.Length; i++)
        {
            xx[i] = x[i] * x[i];
            yy[i] = y[i] * y[i];
            xy[i] = x[i] * y[i];
        }

        double[] sx = BoxSums(x, width, height),
            sy = BoxSums(y, width, height),
            sxx = BoxSums(xx, width, height),
            syy = BoxSums(yy, width, height),
            sxy = BoxSums(xy, width, height);
        const double n = Window * Window;
        double total = 0;
        for (int i = 0; i < sx.Length; i++)
        {
            double mx = sx[i] / n,
                my = sy[i] / n;
            double vx = (sxx[i] / n) - (mx * mx),
                vy = (syy[i] / n) - (my * my),
                cxy = (sxy[i] / n) - (mx * my);
            total += ((2 * mx * my) + C1) * ((2 * cxy) + C2) / (((mx * mx) + (my * my) + C1) * (vx + vy + C2));
        }
        return total / sx.Length;
    }

    private static double[] Luma(EnginePixelBuffer image)
    {
        int offsetR,
            offsetB;
        if (image.Format == PixelFormat.Rgba8)
            (offsetR, offsetB) = (0, 2);
        else if (image.Format == PixelFormat.Bgra8)
            (offsetR, offsetB) = (2, 0);
        else
            throw new ArgumentException($"LumaSsim reads Rgba8 or Bgra8, not {image.Format}.");

        var luma = new double[image.Width * image.Height];
        for (int y = 0; y < image.Height; y++)
        {
            ReadOnlySpan<byte> row = image.GetRow(0, y);
            for (int x = 0; x < image.Width; x++)
            {
                int o = x * 4;
                luma[(y * image.Width) + x] = ((299 * row[o + offsetR]) + (587 * row[o + 1]) + (114 * row[o + offsetB])) / 1000.0;
            }
        }
        return luma;
    }

    // The sum of every 8×8 window, row-major over the (width - 7) × (height - 7) window origins.
    private static double[] BoxSums(double[] values, int width, int height)
    {
        int columns = width - Window + 1,
            rows = height - Window + 1;
        var horizontal = new double[columns * height];
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < columns; x++)
            {
                double sum = 0;
                for (int k = 0; k < Window; k++)
                    sum += values[(y * width) + x + k];
                horizontal[(y * columns) + x] = sum;
            }
        }

        var sums = new double[columns * rows];
        for (int y = 0; y < rows; y++)
        {
            for (int x = 0; x < columns; x++)
            {
                double sum = 0;
                for (int k = 0; k < Window; k++)
                    sum += horizontal[((y + k) * columns) + x];
                sums[(y * columns) + x] = sum;
            }
        }
        return sums;
    }
}

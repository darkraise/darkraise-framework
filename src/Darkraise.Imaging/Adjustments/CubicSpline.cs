using System.Collections.Immutable;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Adjustments;

public static class CubicSpline
{
    // Clamped natural cubic spline through unit-range points; output clamped [0,1] (doc 06 §Curves).
    public static float[] BuildLut(ImmutableArray<PointD> pts, int size)
    {
        int n = pts.Length;
        var x = new double[n];
        var y = new double[n];
        for (int i = 0; i < n; i++)
        {
            x[i] = pts[i].X;
            y[i] = pts[i].Y;
        }
        var y2 = new double[n]; // second derivatives (natural: y2[0]=y2[n-1]=0)
        var u = new double[n];
        for (int i = 1; i < n - 1; i++)
        {
            double sig = (x[i] - x[i - 1]) / (x[i + 1] - x[i - 1]);
            double p = sig * y2[i - 1] + 2.0;
            y2[i] = (sig - 1.0) / p;
            u[i] = (y[i + 1] - y[i]) / (x[i + 1] - x[i]) - (y[i] - y[i - 1]) / (x[i] - x[i - 1]);
            u[i] = (6.0 * u[i] / (x[i + 1] - x[i - 1]) - sig * u[i - 1]) / p;
        }
        for (int i = n - 2; i >= 0; i--)
            y2[i] = y2[i] * y2[i + 1] + u[i];

        var lut = new float[size];
        for (int i = 0; i < size; i++)
        {
            double xi = (double)i / (size - 1);
            xi = System.Math.Clamp(xi, x[0], x[n - 1]); // hold endpoint value flat outside knots (Photoshop behavior)
            int k = 0;
            while (k < n - 2 && x[k + 1] < xi)
                k++;
            double h = x[k + 1] - x[k];
            double a = (x[k + 1] - xi) / h,
                b = (xi - x[k]) / h;
            double v =
                a * y[k]
                + b * y[k + 1]
                + ((a * a * a - a) * y2[k] + (b * b * b - b) * y2[k + 1]) * (h * h) / 6.0;
            lut[i] = (float)System.Math.Clamp(v, 0.0, 1.0);
        }
        return lut;
    }
}

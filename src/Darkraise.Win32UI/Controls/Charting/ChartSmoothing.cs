namespace Darkraise.Win32UI.Controls.Charting;

/// <summary>
/// Fritsch–Carlson monotone cubic tangents (recharts' "monotone"): the curve
/// never overshoots the data — flat runs and local extrema get zero tangents.
/// </summary>
internal static class ChartSmoothing
{
    /// <summary>Per-point tangents (dy per unit x) for uniformly spaced points.</summary>
    public static double[] MonotoneTangents(double[] y)
    {
        int n = y.Length;
        var m = new double[n];
        if (n < 2)
            return m;

        var delta = new double[n - 1];
        for (int i = 0; i < n - 1; i++)
            delta[i] = y[i + 1] - y[i];

        m[0] = delta[0];
        m[n - 1] = delta[n - 2];
        for (int i = 1; i < n - 1; i++)
            m[i] = delta[i - 1] * delta[i] <= 0 ? 0 : (delta[i - 1] + delta[i]) / 2;

        for (int i = 0; i < n - 1; i++)
        {
            if (delta[i] == 0)
            {
                m[i] = 0;
                m[i + 1] = 0;
                continue;
            }
            double a = m[i] / delta[i];
            double b = m[i + 1] / delta[i];
            double s = a * a + b * b;
            if (s > 9)
            {
                double tau = 3 / Math.Sqrt(s);
                m[i] = tau * a * delta[i];
                m[i + 1] = tau * b * delta[i];
            }
        }
        return m;
    }
}

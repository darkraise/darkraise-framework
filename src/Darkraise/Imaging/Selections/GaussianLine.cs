using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

namespace Darkraise.Imaging.Selections;

/// <summary>
/// A Gaussian cut off at three sigma, along one line of coverage, at a cost for each pixel that does not depend on
/// sigma. The kernel is written as a short sum of cosines with a period of its own width; the window sum of each
/// cosine follows from its neighbour's by one rotation, one sample that enters and one that leaves.
/// Vectors of one width on every processor keep the order of the sums, and with it the result, the same.
/// </summary>
internal sealed class GaussianLine
{
    // The sum of the absolute differences between the kernel and its cosines: at 255 levels an eighth of one at most.
    private const double Tolerance = 1e-3;

    private readonly int _lanes;

    // One row of _lanes values for each tap, and their running sums, one row more.
    private readonly double[] _tapRe;
    private readonly double[] _tapIm;
    private readonly double[] _sumRe;
    private readonly double[] _sumIm;
    private readonly double[] _turnRe;
    private readonly double[] _turnIm;
    private readonly double[] _enterRe;
    private readonly double[] _enterIm;
    private readonly double[] _re;
    private readonly double[] _im;

    public GaussianLine(double sigma)
    {
        Radius = (int)Math.Ceiling(3 * sigma);
        int width = (2 * Radius) + 1;
        double[] weights = Weights(sigma, Radius);
        _lanes = (weights.Length + Vector128<double>.Count - 1) / Vector128<double>.Count * Vector128<double>.Count;
        _tapRe = new double[width * _lanes];
        _tapIm = new double[width * _lanes];
        _sumRe = new double[(width + 1) * _lanes];
        _sumIm = new double[(width + 1) * _lanes];
        _turnRe = new double[_lanes];
        _turnIm = new double[_lanes];
        _enterRe = new double[_lanes];
        _enterIm = new double[_lanes];
        _re = new double[_lanes];
        _im = new double[_lanes];
        for (int k = 0; k < weights.Length; k++)
        {
            double step = 2 * Math.PI * k / width;
            (_turnIm[k], _turnRe[k]) = Math.SinCos(step);
            var (sin, cos) = Math.SinCos(step * Radius);
            (_enterRe[k], _enterIm[k]) = (weights[k] * cos, weights[k] * sin);
            for (int t = 0; t < width; t++)
            {
                int at = (t * _lanes) + k;
                (sin, cos) = Math.SinCos(step * (t - Radius));
                _sumRe[at + _lanes] = _sumRe[at] + (_tapRe[at] = weights[k] * cos);
                _sumIm[at + _lanes] = _sumIm[at] + (_tapIm[at] = weights[k] * sin);
            }
        }
    }

    public int Radius { get; }

    // The weights of cos(2 pi k t / width), k = 0, 1, 2 ..., that add up to the normalised kernel.
    private static double[] Weights(double sigma, int radius)
    {
        int width = (2 * radius) + 1;
        var rest = new double[width];
        double sum = 0;
        for (int i = 0; i < width; i++)
            sum += rest[i] = Math.Exp(-((double)(i - radius) * (i - radius)) / (2 * sigma * sigma));
        for (int i = 0; i < width; i++)
            rest[i] /= sum;

        var weights = new List<double>();
        for (int k = 0; k <= radius && (k == 0 || rest.Sum(Math.Abs) > Tolerance); k++)
        {
            double step = 2 * Math.PI * k / width,
                weight = 0;
            for (int i = 0; i < width; i++)
                weight += rest[i] * Math.Cos(step * (i - radius));
            weight *= (k == 0 ? 1.0 : 2.0) / width;
            for (int i = 0; i < width; i++)
                rest[i] -= weight * Math.Cos(step * (i - radius));
            weights.Add(weight);
        }
        return [.. weights];
    }

    /// <summary>
    /// Blurs the samples of <paramref name="line"/> from <paramref name="start"/> on into <paramref name="result"/>.
    /// The line's end samples stand for everything beyond them. Not for concurrent calls.
    /// </summary>
    public void Blur(ReadOnlySpan<byte> line, int start, Span<byte> result)
    {
        var re = MemoryMarshal.Cast<double, Vector128<double>>(_re.AsSpan());
        var im = MemoryMarshal.Cast<double, Vector128<double>>(_im.AsSpan())[..re.Length];
        var turnRe = MemoryMarshal.Cast<double, Vector128<double>>(_turnRe.AsSpan())[..re.Length];
        var turnIm = MemoryMarshal.Cast<double, Vector128<double>>(_turnIm.AsSpan())[..re.Length];
        var enterRe = MemoryMarshal.Cast<double, Vector128<double>>(_enterRe.AsSpan())[..re.Length];
        var enterIm = MemoryMarshal.Cast<double, Vector128<double>>(_enterIm.AsSpan())[..re.Length];

        Start(line, start);
        int last = line.Length - 1;
        for (int i = 0; ; i++)
        {
            var sum = Vector128<double>.Zero;
            for (int v = 0; v < re.Length; v++)
                sum += re[v];
            result[i] = (byte)Math.Clamp(Vector128.Sum(sum) + 0.5, 0, 255);
            if (i + 1 == result.Length)
                return;

            int x = start + i;
            var step = Vector128.Create((double)(line[Math.Min(x + Radius + 1, last)] - line[Math.Max(x - Radius, 0)]));
            for (int v = 0; v < re.Length; v++)
            {
                var (oldRe, oldIm) = (re[v], im[v]);
                re[v] = (oldRe * turnRe[v]) + (oldIm * turnIm[v]) + (enterRe[v] * step);
                im[v] = (oldIm * turnRe[v]) - (oldRe * turnIm[v]) + (enterIm[v] * step);
            }
        }
    }

    // The window sums at the first sample, tap by tap inside the line and by the running sums beyond its ends.
    private void Start(ReadOnlySpan<byte> line, int start)
    {
        int width = (2 * Radius) + 1,
            origin = start - Radius,
            first = Math.Max(0, -origin),
            end = Math.Min(width, line.Length - origin);
        for (int k = 0; k < _lanes; k++)
        {
            int before = (first * _lanes) + k,
                after = (end * _lanes) + k,
                whole = (width * _lanes) + k;
            _re[k] = (line[0] * _sumRe[before]) + (line[^1] * (_sumRe[whole] - _sumRe[after]));
            _im[k] = (line[0] * _sumIm[before]) + (line[^1] * (_sumIm[whole] - _sumIm[after]));
        }
        for (int t = first; t < end; t++)
        {
            double sample = line[origin + t];
            if (sample == 0)
                continue;
            for (int k = 0, at = t * _lanes; k < _lanes; k++, at++)
            {
                _re[k] += sample * _tapRe[at];
                _im[k] += sample * _tapIm[at];
            }
        }
    }
}

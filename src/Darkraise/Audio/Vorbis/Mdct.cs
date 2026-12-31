namespace Darkraise.Audio.Vorbis;

// The forward MDCT matching Imdct: X[k] = scale * sum over i of x[i] * cos(2 pi / n * (i + 1/2 + n/4) * (k + 1/2)).
// The input is folded to n/2 points and goes through a DCT-IV, computed with an n/4-point complex FFT.
internal sealed class Mdct
{
    private readonly int _n;
    private readonly int _half;
    private readonly int _quarter;
    private readonly float[] _twiddleCos;
    private readonly float[] _twiddleSin;
    private readonly float[] _fftCos;
    private readonly float[] _fftSin;
    private readonly int[] _reverse;
    private readonly float[] _re;
    private readonly float[] _im;
    private readonly float[] _folded;

    public Mdct(int n)
    {
        _n = n;
        _half = n / 2;
        _quarter = n / 4;
        _twiddleCos = new float[_quarter];
        _twiddleSin = new float[_quarter];
        for (int k = 0; k < _quarter; k++)
        {
            double angle = Math.PI * (k + 0.125) / _half;
            _twiddleCos[k] = (float)Math.Cos(angle);
            _twiddleSin[k] = (float)Math.Sin(angle);
        }

        _fftCos = new float[Math.Max(1, _quarter / 2)];
        _fftSin = new float[Math.Max(1, _quarter / 2)];
        for (int j = 0; j < _quarter / 2; j++)
        {
            double angle = 2 * Math.PI * j / _quarter;
            _fftCos[j] = (float)Math.Cos(angle);
            _fftSin[j] = (float)Math.Sin(angle);
        }

        int bits = System.Numerics.BitOperations.Log2((uint)_quarter);
        _reverse = new int[_quarter];
        for (int i = 0; i < _quarter; i++)
        {
            int r = 0;
            for (int b = 0; b < bits; b++)
                r |= ((i >> b) & 1) << (bits - 1 - b);
            _reverse[i] = r;
        }

        _re = new float[_quarter];
        _im = new float[_quarter];
        _folded = new float[_half];
    }

    public void Forward(ReadOnlySpan<float> x, Span<float> output, float scale)
    {
        int l = _quarter;
        float[] f = _folded;
        // The transpose of Imdct's unfolding: (a, b, c, d) -> (-c reversed - d, a - b reversed).
        for (int j = 0; j < l; j++)
            f[j] = -x[(3 * l) - 1 - j] - x[(3 * l) + j];
        for (int j = l; j < 2 * l; j++)
            f[j] = x[j - l] - x[(3 * l) - 1 - j];
        Dct4(f, output);
        for (int k = 0; k < _half; k++)
            output[k] *= scale;
    }

    // u = DCT-IV(x) of n/2 points, as Imdct computes it.
    private void Dct4(ReadOnlySpan<float> x, Span<float> u)
    {
        int m = _half;
        int l = _quarter;
        float[] re = _re;
        float[] im = _im;
        for (int k = 0; k < l; k++)
        {
            float a = x[2 * k];
            float b = x[m - 1 - (2 * k)];
            float c = _twiddleCos[k];
            float s = _twiddleSin[k];
            int r = _reverse[k];
            re[r] = (a * c) + (b * s);
            im[r] = (b * c) - (a * s);
        }

        for (int size = 2; size <= l; size <<= 1)
        {
            int halfSize = size >> 1;
            int step = l / size;
            for (int start = 0; start < l; start += size)
            {
                for (int j = 0; j < halfSize; j++)
                {
                    float wc = _fftCos[j * step];
                    float ws = -_fftSin[j * step];
                    int p = start + j;
                    int q = p + halfSize;
                    float tr = (re[q] * wc) - (im[q] * ws);
                    float ti = (re[q] * ws) + (im[q] * wc);
                    re[q] = re[p] - tr;
                    im[q] = im[p] - ti;
                    re[p] += tr;
                    im[p] += ti;
                }
            }
        }

        for (int k = 0; k < l; k++)
        {
            float c = _twiddleCos[k];
            float s = _twiddleSin[k];
            u[2 * k] = (re[k] * c) + (im[k] * s);
            u[m - 1 - (2 * k)] = -((im[k] * c) - (re[k] * s));
        }
    }

    public int Size => _n;
}

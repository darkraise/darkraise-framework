namespace Darkraise.Audio.Vorbis;

// The inverse MDCT of the Vorbis specification, with no scale factor:
// y[i] = sum over k of x[k] * cos(2 pi / n * (i + 1/2 + n/4) * (k + 1/2)), for n outputs from n/2 inputs.
// It runs as a DCT-IV of n/2 points through an n/4-point complex FFT, then unfolds by the DCT-IV's symmetries.
internal sealed class Imdct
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
    private readonly float[] _u;

    public Imdct(int n)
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

        _fftCos = new float[_quarter / 2];
        _fftSin = new float[_quarter / 2];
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
        _u = new float[_half];
    }

    public void Inverse(ReadOnlySpan<float> x, Span<float> y)
    {
        int m = _half;
        int l = _quarter;
        float[] re = _re;
        float[] im = _im;

        // z[k] = (x[2k] + i x[m-1-2k]) * exp(-i pi (k + 1/8) / m), stored in bit-reversed order.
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

        // Forward FFT, exp(-2 pi i j k / l).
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

        // w[k] = Z[k] * exp(-i pi (k + 1/8) / m); u[2k] = Re w, u[m-1-2k] = -Im w.
        float[] u = _u;
        for (int k = 0; k < l; k++)
        {
            float c = _twiddleCos[k];
            float s = _twiddleSin[k];
            u[2 * k] = (re[k] * c) + (im[k] * s);
            u[m - 1 - (2 * k)] = -((im[k] * c) - (re[k] * s));
        }

        // y[i] = u[i + m/2] for the first quarter, then the DCT-IV's odd symmetry about m and its antiperiod 2m.
        for (int i = 0; i < l; i++)
            y[i] = u[i + l];
        for (int i = l; i < 3 * l; i++)
            y[i] = -u[(3 * l) - 1 - i];
        for (int i = 3 * l; i < _n; i++)
            y[i] = -u[i - (3 * l)];
    }
}

namespace Darkraise.Audio.Mpeg;

/// <summary>Joins the 32 bands of a channel to its sound, as minimp3 does.</summary>
internal sealed class MpegSynthesis
{
    private const int Bands = 32;
    private const int Row = 2 * Bands;
    private const int HistoryRows = 15;
    private const int BandLength = 18;

    // Everything is reckoned in 16-bit numbers.
    private const float Unit = 1f / 32768;

    private static ReadOnlySpan<int> Window =>
        [
            -1,
            26,
            -31,
            208,
            218,
            401,
            -519,
            2063,
            2000,
            4788,
            -5517,
            7134,
            5959,
            35640,
            -39336,
            74992,
            -1,
            24,
            -35,
            202,
            222,
            347,
            -581,
            2080,
            1952,
            4425,
            -5879,
            7640,
            5288,
            33791,
            -41176,
            74856,
            -1,
            21,
            -38,
            196,
            225,
            294,
            -645,
            2087,
            1893,
            4063,
            -6237,
            8092,
            4561,
            31947,
            -43006,
            74630,
            -1,
            19,
            -41,
            190,
            227,
            244,
            -711,
            2085,
            1822,
            3705,
            -6589,
            8492,
            3776,
            30112,
            -44821,
            74313,
            -1,
            17,
            -45,
            183,
            228,
            197,
            -779,
            2075,
            1739,
            3351,
            -6935,
            8840,
            2935,
            28289,
            -46617,
            73908,
            -1,
            16,
            -49,
            176,
            228,
            153,
            -848,
            2057,
            1644,
            3004,
            -7271,
            9139,
            2037,
            26482,
            -48390,
            73415,
            -2,
            14,
            -53,
            169,
            227,
            111,
            -919,
            2032,
            1535,
            2663,
            -7597,
            9389,
            1082,
            24694,
            -50137,
            72835,
            -2,
            13,
            -58,
            161,
            224,
            72,
            -991,
            2001,
            1414,
            2330,
            -7910,
            9592,
            70,
            22929,
            -51853,
            72169,
            -2,
            11,
            -63,
            154,
            221,
            36,
            -1064,
            1962,
            1280,
            2006,
            -8209,
            9750,
            -998,
            21189,
            -53534,
            71420,
            -2,
            10,
            -68,
            147,
            215,
            2,
            -1137,
            1919,
            1131,
            1692,
            -8491,
            9863,
            -2122,
            19478,
            -55178,
            70590,
            -3,
            9,
            -73,
            139,
            208,
            -29,
            -1210,
            1870,
            970,
            1388,
            -8755,
            9935,
            -3300,
            17799,
            -56778,
            69679,
            -3,
            8,
            -79,
            132,
            200,
            -57,
            -1283,
            1817,
            794,
            1095,
            -8998,
            9966,
            -4533,
            16155,
            -58333,
            68692,
            -4,
            7,
            -85,
            125,
            189,
            -83,
            -1356,
            1759,
            605,
            814,
            -9219,
            9959,
            -5818,
            14548,
            -59838,
            67629,
            -4,
            7,
            -91,
            117,
            177,
            -106,
            -1428,
            1698,
            402,
            545,
            -9416,
            9916,
            -7154,
            12980,
            -61289,
            66494,
            -5,
            6,
            -97,
            111,
            163,
            -127,
            -1498,
            1634,
            185,
            288,
            -9585,
            9838,
            -8540,
            11455,
            -62684,
            65290,
        ];

    private static ReadOnlySpan<float> Secants =>
        [
            10.19000816f,
            0.50060302f,
            0.50241929f,
            3.40760851f,
            0.50547093f,
            0.52249861f,
            2.05778098f,
            0.51544732f,
            0.56694406f,
            1.48416460f,
            0.53104258f,
            0.64682180f,
            1.16943991f,
            0.55310392f,
            0.78815460f,
            0.97256821f,
            0.58293498f,
            1.06067765f,
            0.83934963f,
            0.62250412f,
            1.72244716f,
            0.74453628f,
            0.67480832f,
            5.10114861f,
        ];

    private readonly float[] _lines = new float[(HistoryRows + BandLength) * Bands];

    internal void Reset() => Array.Clear(_lines);

    /// <summary>Makes 32 samples of each sample of all bands.</summary>
    /// <param name="samples">18 samples of each band, which are changed.</param>
    /// <param name="count">How many of them there are: 12 or 18.</param>
    /// <param name="target">Gets the sound of the channel, which stands there at every so many places.</param>
    /// <param name="step">How many.</param>
    internal void Run(Span<float> samples, int count, Span<float> target, int step)
    {
        for (int i = 0; i < count; i++)
            Transform(samples[i..]);
        for (int i = 0; i < count; i += 2)
            Join(samples[i..], target[(Bands * step * i)..], step, _lines.AsSpan(i * Bands));
        _lines.AsSpan(count * Bands, HistoryRows * Bands).CopyTo(_lines);
    }

    private static void Join(ReadOnlySpan<float> x, Span<float> target, int step, Span<float> lines)
    {
        const int Newest = HistoryRows * Bands;
        lines[Newest + 30] = x[BandLength * 16];
        lines[Newest + 31] = x[0];
        lines[Newest + 62] = x[1 + BandLength * 16];
        lines[Newest + 63] = x[1];
        JoinPair(lines[30..], out target[0], out target[16 * step]);
        JoinPair(lines[62..], out target[32 * step], out target[48 * step]);

        int next = 0;
        for (int i = 14; i >= 0; i--)
        {
            lines[Newest + 2 * i] = x[BandLength * (31 - i)];
            lines[Newest + 2 * i + 1] = x[1 + BandLength * (31 - i)];
            lines[Newest + 2 * i + 32] = x[1 + BandLength * (1 + i)];
            lines[Newest + 2 * i - 31] = x[BandLength * (1 + i)];
            float a0 = 0,
                a1 = 0,
                b0 = 0,
                b1 = 0;
            for (int k = 0; k < 8; k++)
            {
                float w0 = Window[next++],
                    w1 = Window[next++];
                int near = Newest + 2 * i - k * Bands,
                    far = Newest + 2 * i - (15 - k) * Bands;
                float z0 = lines[near],
                    z1 = lines[near + 1],
                    y0 = lines[far],
                    y1 = lines[far + 1];
                b0 += z0 * w1 + y0 * w0;
                b1 += z1 * w1 + y1 * w0;
                if ((k & 1) == 0)
                {
                    a0 += z0 * w0 - y0 * w1;
                    a1 += z1 * w0 - y1 * w1;
                }
                else
                {
                    a0 += y0 * w1 - z0 * w0;
                    a1 += y1 * w1 - z1 * w0;
                }
            }

            target[(15 - i) * step] = a0 * Unit;
            target[(17 + i) * step] = b0 * Unit;
            target[(47 - i) * step] = a1 * Unit;
            target[(49 + i) * step] = b1 * Unit;
        }
    }

    private static void JoinPair(ReadOnlySpan<float> z, out float first, out float second)
    {
        float a = (z[14 * Bands] - z[0]) * 29;
        a += (z[Bands] + z[13 * Bands]) * 213;
        a += (z[12 * Bands] - z[2 * Bands]) * 459;
        a += (z[3 * Bands] + z[11 * Bands]) * 2037;
        a += (z[10 * Bands] - z[4 * Bands]) * 5153;
        a += (z[5 * Bands] + z[9 * Bands]) * 6574;
        a += (z[8 * Bands] - z[6 * Bands]) * 37489;
        a += z[7 * Bands] * 75038;
        first = a * Unit;

        z = z[1..];
        a = z[14 * Bands] * 104;
        a += z[12 * Bands] * 1567;
        a += z[10 * Bands] * 9727;
        a += z[8 * Bands] * 64019;
        a += z[6 * Bands] * -9975;
        a += z[4 * Bands] * -45;
        a += z[2 * Bands] * 146;
        a += z[0] * -5;
        second = a * Unit;
    }

    // The cosine transform of one sample of all bands.
    private static void Transform(Span<float> y)
    {
        Span<float> all = stackalloc float[Bands];
        for (int i = 0; i < 8; i++)
        {
            float x0 = y[i * BandLength],
                x1 = y[(15 - i) * BandLength],
                x2 = y[(16 + i) * BandLength],
                x3 = y[(31 - i) * BandLength],
                t0 = x0 + x3,
                t1 = x1 + x2,
                t2 = (x1 - x2) * Secants[3 * i],
                t3 = (x0 - x3) * Secants[3 * i + 1];
            all[i] = t0 + t1;
            all[8 + i] = (t0 - t1) * Secants[3 * i + 2];
            all[16 + i] = t3 + t2;
            all[24 + i] = (t3 - t2) * Secants[3 * i + 2];
        }

        for (int i = 0; i < Bands; i += 8)
        {
            Span<float> x = all.Slice(i, 8);
            float x0 = x[0],
                x1 = x[1],
                x2 = x[2],
                x3 = x[3],
                x4 = x[4],
                x5 = x[5],
                x6 = x[6],
                x7 = x[7],
                rest = x0 - x7;
            x0 += x7;
            x7 = x1 - x6;
            x1 += x6;
            x6 = x2 - x5;
            x2 += x5;
            x5 = x3 - x4;
            x3 += x4;
            x4 = x0 - x3;
            x0 += x3;
            x3 = x1 - x2;
            x1 += x2;
            x[0] = x0 + x1;
            x[4] = (x0 - x1) * 0.70710677f;
            x5 += x6;
            x6 = (x6 + x7) * 0.70710677f;
            x7 += rest;
            x3 = (x3 + x4) * 0.70710677f;
            // Turned by an eighth of a half circle.
            x5 -= x7 * 0.198912367f;
            x7 += x5 * 0.382683432f;
            x5 -= x7 * 0.198912367f;
            x0 = rest - x6;
            rest += x6;
            x[1] = (rest + x7) * 0.50979561f;
            x[2] = (x4 + x3) * 0.54119611f;
            x[3] = (x0 - x5) * 0.60134488f;
            x[5] = (x0 + x5) * 0.89997619f;
            x[6] = (x4 - x3) * 1.30656302f;
            x[7] = (rest - x7) * 2.56291556f;
        }

        Span<float> t0s = all[..8],
            t1s = all.Slice(8, 8),
            t2s = all.Slice(16, 8),
            t3s = all.Slice(24, 8);
        for (int i = 0, at = 0; i < 7; i++, at += 4 * BandLength)
        {
            y[at] = t0s[i];
            y[at + BandLength] = t2s[i] + t3s[i] + t3s[i + 1];
            y[at + 2 * BandLength] = t1s[i] + t1s[i + 1];
            y[at + 3 * BandLength] = t2s[i + 1] + t3s[i] + t3s[i + 1];
        }

        y[28 * BandLength] = t0s[7];
        y[29 * BandLength] = t2s[7] + t3s[7];
        y[30 * BandLength] = t1s[7];
        y[31 * BandLength] = t3s[7];
    }
}

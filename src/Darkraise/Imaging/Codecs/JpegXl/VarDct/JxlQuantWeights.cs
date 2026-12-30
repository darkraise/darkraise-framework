// Origin: https://github.com/libjxl/libjxl/blob/v0.11.2/lib/jxl/quant_weights.cc
// Version: libjxl 0.11.2, ported to C#.
// Licence: BSD 3-Clause, with Google's patent grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Runtime.Intrinsics;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Codecs.JpegXl.Encoding.Simd;
using Darkraise.Imaging.Codecs.JpegXl.Modular;

namespace Darkraise.Imaging.Codecs.JpegXl.VarDct;

// QuantEncoding's modes.
internal enum JxlQuantMode
{
    Library,
    Identity,
    Dct2,
    Dct4,
    Dct4X8,
    Afv,
    Dct,
    Raw,
}

// DctQuantWeightParams: Bands distance bands per channel.
internal sealed record JxlDctQuantParams(int Bands, float[][] Values);

// QuantEncoding: one quantisation table as the frame signals it, or as the library gives it.
internal sealed record JxlQuantEncoding(
    JxlQuantMode Mode,
    JxlDctQuantParams? Params = null,
    JxlDctQuantParams? ParamsAfv4X4 = null,
    float[][]? Weights = null,
    int[]? RawTable = null,
    float RawDenominator = 0
);

// DequantMatrices: the 17 quantisation tables, decoded (Decode, DecodeDC) and computed for the strategies in use
// (EnsureComputed). A table holds the reciprocals of its weights, the dequantisation multipliers. An encoder's weights
// come from multiply-adds that round twice, as all its stages do (JxlFloat8), a decoder's from fused ones.
internal sealed class JxlQuantWeights(bool encoder = false)
{
    public const int NumQuantTables = 17;
    private const float AlmostZero = 1e-8f;

    private static readonly float[] InvDcQuantDefault = [4096.0f, 512.0f, 256.0f];

    private static ReadOnlySpan<byte> RequiredSizeX => [1, 1, 1, 1, 2, 4, 1, 1, 2, 1, 1, 8, 4, 16, 8, 32, 16];

    private static ReadOnlySpan<byte> RequiredSizeY => [1, 1, 1, 1, 2, 4, 2, 4, 4, 1, 1, 8, 8, 16, 16, 32, 32];

    // kAcStrategyToQuantTableMap.
    private static ReadOnlySpan<byte> StrategyTable =>
        [0, 1, 2, 3, 4, 5, 6, 6, 7, 7, 8, 8, 9, 9, 10, 10, 10, 10, 11, 12, 12, 13, 14, 14, 15, 16, 16];

    private static readonly JxlQuantEncoding[] Library = CreateLibrary();

    private readonly JxlQuantEncoding[] _encodings = [.. Library];
    private readonly float[]?[] _tables = new float[NumQuantTables][];
    private readonly float[]?[] _weights = new float[NumQuantTables][];

    public float[] DcQuant { get; } = [1.0f / InvDcQuantDefault[0], 1.0f / InvDcQuantDefault[1], 1.0f / InvDcQuantDefault[2]];

    public float[] InvDcQuant { get; } = [.. InvDcQuantDefault];

    public IReadOnlyList<JxlQuantEncoding> Encodings => _encodings;

    // The multipliers of strategy's table for channel c: table[offset + k] for its k-th coefficient.
    public (float[] Table, int Offset) Matrix(JxlAcStrategyType strategy, int c)
    {
        int table = StrategyTable[(int)strategy];
        float[] values = _tables[table] ?? throw new InvalidOperationException("The quantisation table is not computed.");
        return (values, c * RequiredSizeX[table] * RequiredSizeY[table] * 64);
    }

    // The weights that Matrix's table is the reciprocal of, for all three channels: InvMatrix, which only an encoder reads.
    // A reciprocal of the table would not always give them back. The array is not to be changed.
    public float[] InverseMatrix(JxlAcStrategyType strategy)
    {
        int table = StrategyTable[(int)strategy];
        return _weights[table] ??= ComputeQuantWeights(_encodings[table], table);
    }

    // DecodeDC.
    public void DecodeDc(JxlBitReader reader)
    {
        if (reader.ReadBool())
        {
            return;
        }

        var fields = JxlFields.Reading(reader);
        for (int c = 0; c < 3; c++)
        {
            DcQuant[c] = fields.F16(0) * (1.0f / 128.0f);
            if (DcQuant[c] < AlmostZero)
            {
                throw new MalformedFileException("A JPEG XL frame's DC quantisation factor is too small.");
            }

            InvDcQuant[c] = 1.0f / DcQuant[c];
        }
    }

    // Decode: every table signalled, or the library's when all are default. A raw table is a modular stream of the
    // frame (rawTable decodes one).
    public void Decode(JxlBitReader reader, Func<JxlBitReader, int, int, int, int[]> rawTable)
    {
        bool allDefault = reader.ReadBool();
        Array.Copy(Library, _encodings, NumQuantTables);
        Array.Clear(_tables);
        Array.Clear(_weights);
        if (allDefault)
        {
            return;
        }

        var fields = JxlFields.Reading(reader);
        for (int i = 0; i < NumQuantTables; i++)
        {
            int requiredSize = RequiredSizeX[i] * RequiredSizeY[i];
            var mode = (JxlQuantMode)reader.ReadBits(3);
            _encodings[i] = mode switch
            {
                JxlQuantMode.Library => Library[i],
                JxlQuantMode.Identity => new JxlQuantEncoding(mode, Weights: ReadWeights(fields, requiredSize, 3, 3)),
                JxlQuantMode.Dct2 => new JxlQuantEncoding(mode, Weights: ReadWeights(fields, requiredSize, 6, 6)),
                JxlQuantMode.Dct4X8 => ReadDct4X8(fields, requiredSize),
                JxlQuantMode.Dct4 => ReadDct4(fields, requiredSize),
                JxlQuantMode.Afv => ReadAfv(fields, requiredSize),
                JxlQuantMode.Dct => new JxlQuantEncoding(mode, ReadDctParams(fields)),
                _ => ReadRaw(fields, reader, i, rawTable),
            };
        }
    }

    // EnsureComputed: the tables of the strategies in usedAcs.
    public void EnsureComputed(uint usedAcs)
    {
        for (int s = 0; s < JxlAcStrategy.NumValidStrategies; s++)
        {
            int table = StrategyTable[s];
            if ((usedAcs & (1u << s)) != 0 && _tables[table] is null)
            {
                _tables[table] = ComputeQuantTable(_encodings[table], table);
            }
        }
    }

    private static float[][] ReadWeights(JxlFields fields, int requiredSize, int count, int scaled)
    {
        if (requiredSize != 1)
        {
            throw new MalformedFileException("A JPEG XL quantisation table's mode does not fit its size.");
        }

        var weights = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            weights[c] = new float[count];
            for (int i = 0; i < count; i++)
            {
                weights[c][i] = fields.F16(0);
                if (i < scaled && MathF.Abs(weights[c][i]) < AlmostZero)
                {
                    throw new MalformedFileException("A JPEG XL quantisation weight is too small.");
                }

                if (i < scaled)
                {
                    weights[c][i] *= 64;
                }
            }
        }

        return weights;
    }

    private static JxlQuantEncoding ReadDct4X8(JxlFields fields, int requiredSize)
    {
        if (requiredSize != 1)
        {
            throw new MalformedFileException("A JPEG XL quantisation table's mode does not fit its size.");
        }

        var multipliers = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            multipliers[c] = [fields.F16(0)];
            if (MathF.Abs(multipliers[c][0]) < AlmostZero)
            {
                throw new MalformedFileException("A JPEG XL DCT4X8 multiplier is too small.");
            }
        }

        return new JxlQuantEncoding(JxlQuantMode.Dct4X8, ReadDctParams(fields), Weights: multipliers);
    }

    private static JxlQuantEncoding ReadDct4(JxlFields fields, int requiredSize)
    {
        if (requiredSize != 1)
        {
            throw new MalformedFileException("A JPEG XL quantisation table's mode does not fit its size.");
        }

        var multipliers = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            multipliers[c] = new float[2];
            for (int i = 0; i < 2; i++)
            {
                multipliers[c][i] = fields.F16(0);
                if (MathF.Abs(multipliers[c][i]) < AlmostZero)
                {
                    throw new MalformedFileException("A JPEG XL DCT4 multiplier is too small.");
                }
            }
        }

        return new JxlQuantEncoding(JxlQuantMode.Dct4, ReadDctParams(fields), Weights: multipliers);
    }

    private static JxlQuantEncoding ReadAfv(JxlFields fields, int requiredSize)
    {
        if (requiredSize != 1)
        {
            throw new MalformedFileException("A JPEG XL quantisation table's mode does not fit its size.");
        }

        var weights = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            weights[c] = new float[9];
            for (int i = 0; i < 9; i++)
            {
                weights[c][i] = fields.F16(0);
            }

            for (int i = 0; i < 6; i++)
            {
                weights[c][i] *= 64;
            }
        }

        var params4X8 = ReadDctParams(fields);
        var params4X4 = ReadDctParams(fields);
        return new JxlQuantEncoding(JxlQuantMode.Afv, params4X8, params4X4, weights);
    }

    // DecodeDctParams.
    private static JxlDctQuantParams ReadDctParams(JxlFields fields)
    {
        int bands = (int)fields.Reader.ReadBits(4) + 1;
        var values = new float[3][];
        for (int c = 0; c < 3; c++)
        {
            values[c] = new float[bands];
            for (int i = 0; i < bands; i++)
            {
                values[c][i] = fields.F16(0);
            }

            if (values[c][0] < AlmostZero)
            {
                throw new MalformedFileException("A JPEG XL distance band seed is too small.");
            }

            values[c][0] *= 64.0f;
        }

        return new JxlDctQuantParams(bands, values);
    }

    // ModularFrameDecoder::DecodeQuantTable: the denominator, then 8 sx x 8 sy samples per channel, each above 0.
    private static JxlQuantEncoding ReadRaw(
        JxlFields fields,
        JxlBitReader reader,
        int index,
        Func<JxlBitReader, int, int, int, int[]> rawTable
    )
    {
        float denominator = fields.F16(0);
        if (denominator < AlmostZero)
        {
            throw new MalformedFileException("A JPEG XL raw quantisation table's denominator is too small.");
        }

        int[] table = rawTable(reader, 8 * RequiredSizeX[index], 8 * RequiredSizeY[index], index);
        foreach (int value in table)
        {
            if (value <= 0)
            {
                throw new MalformedFileException("A JPEG XL raw quantisation table holds a value below 1.");
            }
        }

        return new JxlQuantEncoding(JxlQuantMode.Raw, RawTable: table, RawDenominator: denominator);
    }

    private float[] ComputeQuantTable(JxlQuantEncoding encoding, int index) =>
        Array.ConvertAll(ComputeQuantWeights(encoding, index), weight => 1.0f / weight);

    // ComputeQuantTable: the weights of encoding for table index.
    private float[] ComputeQuantWeights(JxlQuantEncoding encoding, int index)
    {
        const int n = 8;
        int wrows = 8 * RequiredSizeX[index];
        int wcols = 8 * RequiredSizeY[index];
        int num = wrows * wcols;
        var weights = new float[3 * num];
        switch (encoding.Mode)
        {
            case JxlQuantMode.Identity:
                for (int c = 0; c < 3; c++)
                {
                    var id = encoding.Weights![c];
                    for (int i = 0; i < 64; i++)
                    {
                        weights[(64 * c) + i] = id[0];
                    }

                    weights[(64 * c) + 1] = id[1];
                    weights[(64 * c) + 8] = id[1];
                    weights[(64 * c) + 9] = id[2];
                }

                break;
            case JxlQuantMode.Dct2:
                Dct2Weights(encoding.Weights!, weights);
                break;
            case JxlQuantMode.Dct4:
            {
                var weights4X4 = GetQuantWeights(4, 4, encoding.Params!);
                for (int c = 0; c < 3; c++)
                {
                    for (int y = 0; y < 8; y++)
                    {
                        for (int x = 0; x < 8; x++)
                        {
                            weights[(c * num) + (y * 8) + x] = weights4X4[(c * 16) + ((y / 2) * 4) + (x / 2)];
                        }
                    }

                    var multipliers = encoding.Weights![c];
                    weights[(c * num) + 1] /= multipliers[0];
                    weights[(c * num) + n] /= multipliers[0];
                    weights[(c * num) + n + 1] /= multipliers[1];
                }

                break;
            }

            case JxlQuantMode.Dct4X8:
            {
                var weights4X8 = GetQuantWeights(4, 8, encoding.Params!);
                for (int c = 0; c < 3; c++)
                {
                    for (int y = 0; y < 8; y++)
                    {
                        for (int x = 0; x < 8; x++)
                        {
                            weights[(c * num) + (y * 8) + x] = weights4X8[(c * 32) + ((y / 2) * 8) + x];
                        }
                    }

                    weights[(c * num) + n] /= encoding.Weights![c][0];
                }

                break;
            }

            case JxlQuantMode.Dct:
                GetQuantWeights(wrows, wcols, encoding.Params!).CopyTo(weights, 0);
                break;
            case JxlQuantMode.Raw:
            {
                int[] table = encoding.RawTable!;
                if (table.Length != 3 * num)
                {
                    throw new MalformedFileException("A JPEG XL raw quantisation table has the wrong size.");
                }

                for (int i = 0; i < 3 * num; i++)
                {
                    weights[i] = 1.0f / (encoding.RawDenominator * table[i]);
                }

                break;
            }

            case JxlQuantMode.Afv:
                AfvWeights(encoding, weights, num);
                break;
            default:
                throw new InvalidOperationException("A library encoding is not computed directly.");
        }

        foreach (float weight in weights)
        {
            if (weight >= 1.0f / AlmostZero || weight < AlmostZero)
            {
                throw new MalformedFileException("A JPEG XL quantisation table holds an invalid weight.");
            }
        }

        return weights;
    }

    // GetQuantWeightsDCT2.
    private static void Dct2Weights(float[][] dct2, float[] weights)
    {
        for (int c = 0; c < 3; c++)
        {
            int start = c * 64;
            var w = dct2[c];
            weights[start] = 0xBAD;
            weights[start + 1] = weights[start + 8] = w[0];
            weights[start + 9] = w[1];
            for (int y = 0; y < 2; y++)
            {
                for (int x = 0; x < 2; x++)
                {
                    weights[start + (y * 8) + x + 2] = w[2];
                    weights[start + ((y + 2) * 8) + x] = w[2];
                }
            }

            for (int y = 0; y < 2; y++)
            {
                for (int x = 0; x < 2; x++)
                {
                    weights[start + ((y + 2) * 8) + x + 2] = w[3];
                }
            }

            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    weights[start + (y * 8) + x + 4] = w[4];
                    weights[start + ((y + 4) * 8) + x] = w[4];
                }
            }

            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    weights[start + ((y + 4) * 8) + x + 4] = w[5];
                }
            }
        }
    }

    // The AFV case of ComputeQuantTable.
    private void AfvWeights(JxlQuantEncoding encoding, float[] weights, int num)
    {
        ReadOnlySpan<float> freqs =
        [
            0xBAD,
            0xBAD,
            (float)0.8517778890324296,
            (float)5.37778436506804,
            0xBAD,
            0xBAD,
            (float)4.734747904497923,
            (float)5.449245381693219,
            (float)1.6598270267479331,
            4,
            (float)7.275749096817861,
            (float)10.423227632456525,
            (float)2.662932286148962,
            (float)7.630657783650829,
            (float)8.962388608184032,
            (float)12.97166202570235,
        ];
        var weights4X8 = GetQuantWeights(4, 8, encoding.Params!);
        var weights4X4 = GetQuantWeights(4, 4, encoding.ParamsAfv4X4!);
        const float lo = (float)0.8517778890324296;
        const float hi = 12.97166202570235f - lo + 1e-6f;
        Span<float> bands = stackalloc float[4];
        for (int c = 0; c < 3; c++)
        {
            var afv = encoding.Weights![c];
            bands[0] = afv[5];
            if (bands[0] < AlmostZero)
            {
                throw new MalformedFileException("A JPEG XL AFV band is too small.");
            }

            for (int i = 1; i < 4; i++)
            {
                bands[i] = bands[i - 1] * Mult(afv[i + 5]);
                if (bands[i] < AlmostZero)
                {
                    throw new MalformedFileException("A JPEG XL AFV band is too small.");
                }
            }

            int start = c * 64;
            weights[start] = 1;
            weights[start + 8] = afv[0];
            weights[start + 1] = afv[1];
            weights[start + 16] = afv[2];
            weights[start + 2] = afv[3];
            weights[start + 18] = afv[4];
            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    if (x < 2 && y < 2)
                    {
                        continue;
                    }

                    weights[start + (2 * y * 8) + (2 * x)] = Interpolate(freqs[(y * 4) + x] - lo, hi, bands);
                }
            }

            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 8; x++)
                {
                    if (x == 0 && y == 0)
                    {
                        continue;
                    }

                    weights[(c * num) + (((2 * y) + 1) * 8) + x] = weights4X8[(c * 32) + (y * 8) + x];
                }
            }

            for (int y = 0; y < 4; y++)
            {
                for (int x = 0; x < 4; x++)
                {
                    if (x == 0 && y == 0)
                    {
                        continue;
                    }

                    weights[(c * num) + (2 * y * 8) + (2 * x) + 1] = weights4X4[(c * 16) + (y * 4) + x];
                }
            }
        }
    }

    // Interpolate: array's value at pos of [0, max], geometrically between its entries.
    private float Interpolate(float pos, float max, ReadOnlySpan<float> array)
    {
        float scaledPos = pos * (array.Length - 1) / max;
        int idx = (int)scaledPos;
        if (idx < 0 || idx + 1 >= array.Length)
        {
            throw new MalformedFileException("A JPEG XL AFV weight falls outside its bands.");
        }

        float a = array[idx];
        float b = array[idx + 1];
        return a * FastPowf(b / a, scaledPos - idx);
    }

    private float FastPowf(float value, float exponent) =>
        encoder
            ? JxlFastMath.FastPowf(JxlFloat8.Splat(value), JxlFloat8.Splat(exponent)).Value.ToScalar()
            : JxlFastMath.FastPowf(value, exponent);

    private static float Mult(float v) => v > 0.0f ? 1.0f + v : 1.0f / (1.0f - v);

    // GetQuantWeights: rows x cols weights per channel, interpolated over the distance bands by the distance from the
    // top left corner.
    private float[] GetQuantWeights(int rows, int cols, JxlDctQuantParams parameters)
    {
        int numBands = parameters.Bands;
        var output = new float[3 * rows * cols];
        Span<float> bands = stackalloc float[17];
        for (int c = 0; c < 3; c++)
        {
            bands.Clear();
            bands[0] = parameters.Values[c][0];
            if (bands[0] < AlmostZero)
            {
                throw new MalformedFileException("A JPEG XL distance band is too small.");
            }

            for (int i = 1; i < numBands; i++)
            {
                bands[i] = bands[i - 1] * Mult(parameters.Values[c][i]);
                if (bands[i] < AlmostZero)
                {
                    throw new MalformedFileException("A JPEG XL distance band is too small.");
                }
            }

            float scale = (numBands - 1) / (JxlDctScales.Sqrt2 + 1e-6f);
            float rcpcol = scale / (cols - 1);
            float rcprow = scale / (rows - 1);
            for (int y = 0; y < rows; y++)
            {
                float dy = y * rcprow;
                float dy2 = dy * dy;
                for (int x = 0; x < cols; x++)
                {
                    float dx = x * rcpcol;
                    float scaledDistance = MathF.Sqrt(encoder ? (dx * dx) + dy2 : MathF.FusedMultiplyAdd(dx, dx, dy2));
                    float weight;
                    if (numBands == 1)
                    {
                        weight = bands[0];
                    }
                    else
                    {
                        // InterpolateVec.
                        int idx = (int)scaledDistance;
                        float frac = scaledDistance - idx;
                        float a = bands[idx];
                        float b = bands[idx + 1];
                        weight = a * FastPowf(b / a, frac);
                    }

                    output[(c * cols * rows) + (y * cols) + x] = weight;
                }
            }
        }

        return output;
    }

    // DequantMatricesLibraryDef: the default tables.
    private static JxlQuantEncoding[] CreateLibrary()
    {
        static JxlDctQuantParams P(params double[][] values) =>
            new(values[0].Length, [.. values.Select(row => row.Select(value => (float)value).ToArray())]);

        static JxlQuantEncoding Dct(params double[][] values) => new(JxlQuantMode.Dct, P(values));

        static float[][] W(params double[][] values) => [.. values.Select(row => row.Select(value => (float)value).ToArray())];

        double[] far0 = [-1.025, -0.78, -0.65012, -0.19041574084286472, -0.20819395464, -0.421064, -0.32733845535848671];
        double[] far1 =
        [
            -0.3041958212306401,
            -0.3633036457487539,
            -0.35660379990111464,
            -0.3443074455424403,
            -0.33699592683512467,
            -0.30180866526242109,
            -0.27321683125358037,
        ];
        double[] far2 = [-1.2, -1.2, -0.8, -0.7, -0.7, -0.4, -0.5];
        JxlQuantEncoding Large(double a, double b, double c) => Dct([a, .. far0], [b, .. far1], [c, .. far2]);

        var dct4X4 = P([2200.0, 0.0, 0.0, 0.0], [392.0, 0.0, 0.0, 0.0], [112.0, -0.25, -0.25, -0.5]);
        var dct4X8 = P(
            [2198.050556016380522, -0.96269623020744692, -0.76194253026666783, -0.6551140670773547],
            [764.3655248643528689, -0.92630200888366945, -0.9675229603596517, -0.27845290869168118],
            [527.107573587542228, -1.4594385811273854, -1.450082094097871593, -1.5843722511996204]
        );
        return
        [
            Dct(
                [3150.0, 0.0, -0.4, -0.4, -0.4, -2.0],
                [560.0, 0.0, -0.3, -0.3, -0.3, -0.3],
                [512.0, -2.0, -1.0, 0.0, -1.0, -2.0]
            ),
            new(JxlQuantMode.Identity, Weights: W([280.0, 3160.0, 3160.0], [60.0, 864.0, 864.0], [18.0, 200.0, 200.0])),
            new(
                JxlQuantMode.Dct2,
                Weights: W(
                    [3840.0, 2560.0, 1280.0, 640.0, 480.0, 300.0],
                    [960.0, 640.0, 320.0, 180.0, 140.0, 120.0],
                    [640.0, 320.0, 128.0, 64.0, 32.0, 16.0]
                )
            ),
            new(JxlQuantMode.Dct4, dct4X4, Weights: W([1.0, 1.0], [1.0, 1.0], [1.0, 1.0])),
            Dct(
                [
                    8996.8725711814115328,
                    -1.3000777393353804,
                    -0.49424529824571225,
                    -0.439093774457103443,
                    -0.6350101832695744,
                    -0.90177264050827612,
                    -1.6162099239887414,
                ],
                [
                    3191.48366296844234752,
                    -0.67424582104194355,
                    -0.80745813428471001,
                    -0.44925837484843441,
                    -0.35865440981033403,
                    -0.31322389111877305,
                    -0.37615025315725483,
                ],
                [
                    1157.50408145487200256,
                    -2.0531423165804414,
                    -1.4,
                    -0.50687130033378396,
                    -0.42708730624733904,
                    -1.4856834539296244,
                    -4.9209142884401604,
                ]
            ),
            Dct(
                [15718.40830982518931456, -1.025, -0.98, -0.9012, -0.4, -0.48819395464, -0.421064, -0.27],
                [
                    7305.7636810695983104,
                    -0.8041958212306401,
                    -0.7633036457487539,
                    -0.55660379990111464,
                    -0.49785304658857626,
                    -0.43699592683512467,
                    -0.40180866526242109,
                    -0.27321683125358037,
                ],
                [
                    3803.53173721215041536,
                    -3.060733579805728,
                    -2.0413270132490346,
                    -2.0235650159727417,
                    -0.5495389509954993,
                    -0.4,
                    -0.4,
                    -0.3,
                ]
            ),
            Dct(
                [7240.7734393502, -0.7, -0.7, -0.2, -0.2, -0.2, -0.5],
                [1448.15468787004, -0.5, -0.5, -0.5, -0.2, -0.2, -0.2],
                [506.854140754517, -1.4, -0.2, -0.5, -0.5, -1.5, -3.6]
            ),
            Dct(
                [
                    16283.2494710648897,
                    -1.7812845336559429,
                    -1.6309059012653515,
                    -1.0382179034313539,
                    -0.85,
                    -0.7,
                    -0.9,
                    -1.2360638576849587,
                ],
                [
                    5089.15750884921511936,
                    -0.320049391452786891,
                    -0.35362849922161446,
                    -0.30340000000000003,
                    -0.61,
                    -0.5,
                    -0.5,
                    -0.6,
                ],
                [
                    3397.77603275308720128,
                    -0.321327362693153371,
                    -0.34507619223117997,
                    -0.70340000000000003,
                    -0.9,
                    -1.0,
                    -1.0,
                    -1.1754605576265209,
                ]
            ),
            Dct(
                [13844.97076442300573, -0.97113799999999995, -0.658, -0.42026, -0.22712, -0.2206, -0.226, -0.6],
                [
                    4798.964084220744293,
                    -0.61125308982767057,
                    -0.83770786552491361,
                    -0.79014862079498627,
                    -0.2692727459704829,
                    -0.38272769465388551,
                    -0.22924222653091453,
                    -0.20719098826199578,
                ],
                [1807.236946760964614, -1.2, -1.2, -0.7, -0.7, -0.7, -0.4, -0.5]
            ),
            new(JxlQuantMode.Dct4X8, dct4X8, Weights: W([1.0], [1.0], [1.0])),
            new(
                JxlQuantMode.Afv,
                dct4X8,
                dct4X4,
                W(
                    [3072.0, 3072.0, 256.0, 256.0, 256.0, 414.0, 0.0, 0.0, 0.0],
                    [1024.0, 1024.0, 50, 50, 50, 58.0, 0.0, 0.0, 0.0],
                    [384.0, 384.0, 12.0, 12.0, 12.0, 22.0, -0.25, -0.25, -0.25]
                )
            ),
            Large(0.9 * 26629.073922049845, 0.9 * 9311.3238710010046, 0.9 * 4992.2486445538634),
            Large(0.65 * 23629.073922049845, 0.65 * 8611.3238710010046, 0.65 * 4492.2486445538634),
            Large(1.8 * 26629.073922049845, 1.8 * 9311.3238710010046, 1.8 * 4992.2486445538634),
            Large(1.3 * 23629.073922049845, 1.3 * 8611.3238710010046, 1.3 * 4492.2486445538634),
            Large(3.6 * 26629.073922049845, 3.6 * 9311.3238710010046, 3.6 * 4992.2486445538634),
            Large(2.6 * 23629.073922049845, 2.6 * 8611.3238710010046, 2.6 * 4492.2486445538634),
        ];
    }
}

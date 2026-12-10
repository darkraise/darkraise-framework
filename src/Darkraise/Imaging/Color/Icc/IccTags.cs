using System.Buffers.Binary;
using System.Text;

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// What one profile's tags may allocate from sizes they declare: four bytes of table per byte of profile, in total.
/// Tags that overlap can each fit the profile and together ask for many times its size; the budget refuses them.
/// </summary>
internal sealed class IccTableBudget(long profileBytes)
{
    private long _remaining = 4 * profileBytes;

    public void Charge(long bytes)
    {
        _remaining -= bytes;
        if (_remaining < 0)
            throw new MalformedFileException("The ICC profile's tags declare more table data than the profile holds.");
    }
}

/// <summary>
/// One <c>curveType</c> or <c>parametricCurveType</c> element, evaluated as LittleCMS 2.19.1 evaluates it: a table in
/// 16 bits, a gamma or a parametric function in double precision.
/// </summary>
internal sealed class IccCurve
{
    private const int IdentityKind = -2;
    private const int TableKind = -1;

    private static readonly double[] UnitGamma = [1, 0, 0, 0, 0, 0, 0];

    /// <summary>A <c>curveType</c> of no entries.</summary>
    public static readonly IccCurve Identity = new(IdentityKind, [], null);

    private readonly int _kind;
    private readonly double[] _parameters;
    private readonly ushort[]? _table;

    private IccCurve(int kind, double[] parameters, ushort[]? table)
    {
        _kind = kind;
        _parameters = parameters;
        _table = table;
    }

    /// <summary>ICC.1 <c>parametricCurveType</c> function 0 to 4 with its parameters g, a, b, c, d, e, f.</summary>
    public static IccCurve Parametric(int function, double[] parameters) => new(function, parameters, null);

    public static IccCurve Table(ushort[] entries) => new(TableKind, [], entries);

    public double Evaluate(double x) =>
        _kind switch
        {
            IdentityKind => x,
            TableKind => Tabulated(_table!, x),
            _ => Parametric(_kind, _parameters, x),
        };

    /// <summary>The curve as a stage of a lookup table evaluates it: a table in LittleCMS's fixed point.</summary>
    public double EvaluateInStage(float x) =>
        _kind == TableKind ? IccWords.Lerp(_table!, IccWords.FromUnit(x)) / 65535.0 : Evaluate(x);

    /// <summary>False for a table, which LittleCMS evaluates in 16 bits; true for a curve it evaluates as a function.</summary>
    public bool IsFunction => _kind != TableKind;

    /// <summary>
    /// The curve, or its inverse, as LittleCMS's float pipeline evaluates a function: not clamped to 0..1. An empty
    /// <c>curveType</c> is its gamma 1.0.
    /// </summary>
    public double EvaluateFunction(double x, bool inverse)
    {
        int type = _kind == IdentityKind ? 1 : _kind + 1;
        return IccParametric.Evaluate(inverse ? -type : type, _kind == IdentityKind ? UnitGamma : _parameters, x);
    }

    /// <summary>
    /// False when the curve is not finite at one of the 8,193 points a tabulated tone curve samples: a negative
    /// exponent, or one large enough to overflow.
    /// </summary>
    public bool IsFinite()
    {
        if (_kind is IdentityKind or TableKind)
            return true;
        for (int i = 0; i <= TabulatedToneCurve.Samples; i++)
        {
            if (!float.IsFinite((float)Evaluate((float)i / TabulatedToneCurve.Samples)))
                return false;
        }
        return true;
    }

    // LittleCMS evaluates a tabulated curve in 16 bits: the input is rounded to a 16-bit word, the table is
    // interpolated linearly, and the result is rounded to a word again.
    private static double Tabulated(ushort[] table, double x)
    {
        int input = SaturateWord(x * 65535.0);
        int last = table.Length - 1;
        if (input == 0xFFFF)
            return table[last] / 65535.0;
        double position = last * (input / 65535.0);
        int cell0 = (int)Math.Floor(position);
        int cell1 = (int)Math.Ceiling(position);
        double rest = position - cell0;
        double value = table[cell0] + ((table[cell1] - table[cell0]) * rest);
        return SaturateWord(value) / 65535.0;
    }

    // Not a number reads as zero.
    private static int SaturateWord(double d)
    {
        d += 0.5;
        if (!(d > 0))
            return 0;
        if (d >= 65535.0)
            return 0xFFFF;
        return (int)Math.Floor(d);
    }

    private static double Parametric(int function, double[] p, double x)
    {
        double g = p[0],
            a = p[1],
            b = p[2],
            c = p[3],
            d = p[4],
            e = p[5],
            f = p[6];
        double Power(double v) => v > 0 ? Math.Pow(v, g) : 0;
        return function switch
        {
            0 => x >= 0 ? Math.Pow(x, g) : 0,
            1 => a != 0 && x >= -b / a ? Power((a * x) + b) : 0,
            2 => a != 0 && x >= -b / a ? Power((a * x) + b) + c : c,
            3 => x >= d ? Power((a * x) + b) : c * x,
            _ => x >= d ? Power((a * x) + b) + e : (c * x) + f,
        };
    }
}

/// <summary>
/// One reader per tag type the profile reader uses. A reader of a colourant, curve or description returns null for
/// bytes it cannot use, which the caller treats as a missing tag; a reader of a lookup table throws
/// <see cref="MalformedFileException"/> when the table's declared sizes do not fit its bytes.
/// </summary>
internal static class IccTags
{
    private const int Lut8HeaderBytes = 48;
    private const int Lut16HeaderBytes = 52;
    private const int LutAbHeaderBytes = 32;
    private const int ClutHeaderBytes = 20;
    private const int MatrixBytes = 48;

    // ColorEngine read the description into 256 bytes, terminator included.
    private const int DescriptionBytes = 255;

    private static readonly int[] ParametricCounts = [1, 3, 4, 5, 7];

    internal static uint TypeOf(ReadOnlySpan<byte> tag) => tag.Length >= 8 ? BinaryPrimitives.ReadUInt32BigEndian(tag) : 0;

    /// <summary>An <c>XYZType</c> tag's first value.</summary>
    internal static (double X, double Y, double Z)? ReadXyz(ReadOnlySpan<byte> tag)
    {
        if (TypeOf(tag) != IccSignature.XyzType || tag.Length < 20)
            return null;
        return (S15Fixed16(tag[8..]), S15Fixed16(tag[12..]), S15Fixed16(tag[16..]));
    }

    /// <summary>The first <paramref name="count"/> values of an <c>s15Fixed16ArrayType</c> tag.</summary>
    internal static double[]? ReadS15Fixed16Array(ReadOnlySpan<byte> tag, int count)
    {
        if (TypeOf(tag) != IccSignature.S15Fixed16ArrayType || tag.Length < 8 + (count * 4))
            return null;
        var values = new double[count];
        for (int i = 0; i < count; i++)
            values[i] = S15Fixed16(tag[(8 + (i * 4))..]);
        return values;
    }

    /// <summary>A <c>curveType</c> or <c>parametricCurveType</c> element at the start of <paramref name="tag"/>.</summary>
    internal static IccCurve? ReadCurve(ReadOnlySpan<byte> tag, IccTableBudget budget) => ReadCurve(tag, budget, out _);

    // length: the bytes the element takes, before any padding.
    internal static IccCurve? ReadCurve(ReadOnlySpan<byte> tag, IccTableBudget budget, out int length)
    {
        length = 0;
        uint type = TypeOf(tag);
        if (type == IccSignature.CurveType && tag.Length >= 12)
        {
            long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
            if (12 + (count * 2) > tag.Length)
                return null;
            length = 12 + ((int)count * 2);
            if (count == 0)
                return IccCurve.Identity;
            if (count == 1)
                return IccCurve.Parametric(0, [BinaryPrimitives.ReadUInt16BigEndian(tag[12..]) / 256.0, 0, 0, 0, 0, 0, 0]);

            budget.Charge(count * sizeof(ushort));
            var table = new ushort[count];
            for (int i = 0; i < table.Length; i++)
                table[i] = BinaryPrimitives.ReadUInt16BigEndian(tag[(12 + (i * 2))..]);
            return IccCurve.Table(table);
        }

        if (type == IccSignature.ParametricCurveType && tag.Length >= 12)
        {
            int function = BinaryPrimitives.ReadUInt16BigEndian(tag[8..]);
            if (function >= ParametricCounts.Length)
                return null;
            int n = ParametricCounts[function];
            if (12 + (n * 4) > tag.Length)
                return null;
            length = 12 + (n * 4);
            var parameters = new double[7];
            for (int i = 0; i < n; i++)
                parameters[i] = S15Fixed16(tag[(12 + (i * 4))..]);
            return IccCurve.Parametric(function, parameters);
        }

        return null;
    }

    /// <summary>
    /// The curve sampled as the matrix path uses it. <see cref="MalformedFileException"/> when a sample is not finite:
    /// such a curve would give NaN pixels.
    /// </summary>
    internal static ToneCurve ToToneCurve(IccCurve curve)
    {
        var samples = new float[TabulatedToneCurve.Samples + 1];
        for (int i = 0; i < samples.Length; i++)
        {
            float sample = (float)curve.Evaluate((float)i / TabulatedToneCurve.Samples);
            if (!float.IsFinite(sample))
                throw NonFiniteCurve();
            samples[i] = sample;
        }
        return new TabulatedToneCurve(samples);
    }

    /// <summary>
    /// The text of a <c>textDescriptionType</c> or <c>multiLocalizedUnicodeType</c> tag, folded as LittleCMS folds it.
    /// </summary>
    internal static string? ReadDescription(ReadOnlySpan<byte> tag)
    {
        string? text = TypeOf(tag) switch
        {
            IccSignature.TextDescriptionType => ReadTextDescription(tag),
            IccSignature.MultiLocalizedUnicodeType => ReadMultiLocalized(tag),
            _ => null,
        };
        return text is null ? null : ToAscii(text);
    }

    /// <summary>
    /// A lookup-table tag of <paramref name="inputs"/> to <paramref name="outputs"/> channels: <c>lut8Type</c> or
    /// <c>lut16Type</c> on either side, <c>lutAToBType</c> from the device and <c>lutBToAType</c> to it. Null for any
    /// other type, which that side does not read.
    /// </summary>
    internal static IccLut? ReadLut(ReadOnlySpan<byte> tag, int inputs, int outputs, bool deviceToPcs, IccTableBudget budget) =>
        TypeOf(tag) switch
        {
            IccSignature.Lut8Type => ReadLegacyLut(tag, inputs, outputs, wide: false, budget),
            IccSignature.Lut16Type => ReadLegacyLut(tag, inputs, outputs, wide: true, budget),
            IccSignature.LutAToBType when deviceToPcs => ReadLutAb(tag, inputs, outputs, deviceToPcs: true, budget),
            IccSignature.LutBToAType when !deviceToPcs => ReadLutAb(tag, inputs, outputs, deviceToPcs: false, budget),
            _ => null,
        };

    // lut8Type and lut16Type: channel counts and grid size, a 3×3 matrix, for lut16Type the two curve sizes, then the
    // input curves, the grid and the output curves as bytes or big-endian words. A lut8Type curve has 256 entries.
    private static IccLut ReadLegacyLut(ReadOnlySpan<byte> tag, int inputs, int outputs, bool wide, IccTableBudget budget)
    {
        int header = wide ? Lut16HeaderBytes : Lut8HeaderBytes;
        if (tag.Length < header)
            throw Misfit();
        if (tag[8] != inputs || tag[9] != outputs)
            throw ChannelMismatch();

        int grid = tag[10];
        int inputEntries = wide ? BinaryPrimitives.ReadUInt16BigEndian(tag[48..]) : 256;
        int outputEntries = wide ? BinaryPrimitives.ReadUInt16BigEndian(tag[50..]) : 256;
        if (grid < 2 || inputEntries == 1 || outputEntries == 1 || inputEntries > 0x7FFF || outputEntries > 0x7FFF)
            throw new MalformedFileException("An ICC lookup table declares a grid or a curve of fewer than two points.");

        long nodes = 1;
        for (int i = 0; i < inputs; i++)
            nodes *= grid;
        long samples = ((long)inputs * inputEntries) + (nodes * outputs) + ((long)outputs * outputEntries);
        if (header + (samples * (wide ? 2 : 1)) > tag.Length)
            throw Misfit();
        budget.Charge(samples * sizeof(float));

        var stages = new List<IccStage>(4);
        if (inputs == 3)
        {
            var matrix = new double[9];
            bool identity = true;
            for (int i = 0; i < 9; i++)
            {
                matrix[i] = S15Fixed16(tag[(12 + (i * 4))..]);
                identity &= Math.Abs(matrix[i] - (i % 4 == 0 ? 1.0 : 0.0)) < 1.0 / 65535.0;
            }
            if (!identity)
                stages.Add(new IccMatrixStage(matrix));
        }

        ReadOnlySpan<byte> data = tag[header..];
        if (inputEntries > 0)
            stages.Add(new IccTableCurves(ReadCurveTables(ref data, inputs, inputEntries, wide)));

        var points = new int[inputs];
        Array.Fill(points, grid);
        stages.Add(new IccGrid(points, outputs, ReadSamples(ref data, (int)(nodes * outputs), wide), trilinear: false));

        if (outputEntries > 0)
            stages.Add(new IccTableCurves(ReadCurveTables(ref data, outputs, outputEntries, wide)));
        return new IccLut(isLut16: wide, [.. stages]);
    }

    // lutAToBType and lutBToAType: the channel counts, then the offsets of the B curves, the matrix, the M curves, the
    // grid and the A curves, each zero when the element is absent. From the device the order is A, grid, M, matrix,
    // B; to the device it is B, matrix, M, grid, A. The M curves and the matrix sit on the connection space's side.
    private static IccLut ReadLutAb(ReadOnlySpan<byte> tag, int inputs, int outputs, bool deviceToPcs, IccTableBudget budget)
    {
        if (tag.Length < LutAbHeaderBytes)
            throw Misfit();
        if (tag[8] != inputs || tag[9] != outputs)
            throw ChannelMismatch();

        uint curvesB = BinaryPrimitives.ReadUInt32BigEndian(tag[12..]);
        uint matrix = BinaryPrimitives.ReadUInt32BigEndian(tag[16..]);
        uint curvesM = BinaryPrimitives.ReadUInt32BigEndian(tag[20..]);
        uint grid = BinaryPrimitives.ReadUInt32BigEndian(tag[24..]);
        uint curvesA = BinaryPrimitives.ReadUInt32BigEndian(tag[28..]);

        var stages = new List<IccStage>(5);
        if (deviceToPcs)
        {
            if (curvesA != 0)
                stages.Add(ReadCurveSet(tag, curvesA, inputs, budget));
            if (grid != 0)
                stages.Add(ReadGrid(tag, grid, inputs, outputs, budget));
            if (curvesM != 0)
                stages.Add(ReadCurveSet(tag, curvesM, outputs, budget));
            if (matrix != 0)
                stages.Add(ReadMatrix(tag, matrix, outputs));
            if (curvesB != 0)
                stages.Add(ReadCurveSet(tag, curvesB, outputs, budget));
        }
        else
        {
            if (curvesB != 0)
                stages.Add(ReadCurveSet(tag, curvesB, inputs, budget));
            if (matrix != 0)
                stages.Add(ReadMatrix(tag, matrix, inputs));
            if (curvesM != 0)
                stages.Add(ReadCurveSet(tag, curvesM, inputs, budget));
            if (grid != 0)
                stages.Add(ReadGrid(tag, grid, inputs, outputs, budget));
            if (curvesA != 0)
                stages.Add(ReadCurveSet(tag, curvesA, outputs, budget));
        }

        // A table without elements passes its values through; one without a grid cannot change the channel count.
        if (stages.Count == 0)
            stages.Add(IccCurveStage.Identity(inputs));
        int channels = inputs;
        foreach (IccStage stage in stages)
        {
            if (stage.InputChannels != channels)
                throw ChannelMismatch();
            channels = stage.OutputChannels;
        }
        if (channels != outputs)
            throw ChannelMismatch();
        return new IccLut(isLut16: false, [.. stages]);
    }

    // One curve per channel, each padded to a four-byte boundary.
    private static IccCurveStage ReadCurveSet(ReadOnlySpan<byte> tag, long offset, int channels, IccTableBudget budget)
    {
        var curves = new IccCurve[channels];
        for (int i = 0; i < channels; i++)
        {
            if (offset > tag.Length)
                throw Misfit();
            IccCurve curve = ReadCurve(tag[(int)offset..], budget, out int length) ?? throw Misfit();
            if (!curve.IsFinite())
                throw NonFiniteCurve();
            curves[i] = curve;
            offset = (offset + length + 3) & ~3L;
        }
        return new IccCurveStage(curves);
    }

    // Nine matrix values row by row, then three offsets.
    private static IccMatrixStage ReadMatrix(ReadOnlySpan<byte> tag, long offset, int channels)
    {
        if (channels != 3)
            throw ChannelMismatch();
        if (offset + MatrixBytes > tag.Length)
            throw Misfit();
        ReadOnlySpan<byte> data = tag[(int)offset..];
        var matrix = new double[9];
        for (int i = 0; i < 9; i++)
            matrix[i] = S15Fixed16(data[(i * 4)..]);
        var translation = new double[3];
        for (int i = 0; i < 3; i++)
            translation[i] = S15Fixed16(data[(36 + (i * 4))..]);
        return new IccMatrixStage(matrix, translation);
    }

    // Sixteen bytes of grid points per input, the sample width (one or two bytes), three bytes of padding, the nodes.
    private static IccGrid ReadGrid(ReadOnlySpan<byte> tag, long offset, int inputs, int outputs, IccTableBudget budget)
    {
        if (offset + ClutHeaderBytes > tag.Length)
            throw Misfit();
        ReadOnlySpan<byte> data = tag[(int)offset..];
        var points = new int[inputs];
        long nodes = 1;
        for (int i = 0; i < inputs; i++)
        {
            points[i] = data[i];
            if (points[i] < 2)
                throw new MalformedFileException("An ICC lookup table declares a grid or a curve of fewer than two points.");
            nodes *= points[i];
        }

        int width = data[16];
        if (width is not (1 or 2))
            throw new MalformedFileException($"An ICC lookup table's samples are {width} bytes wide.");
        long samples = nodes * outputs;
        if (ClutHeaderBytes + (samples * width) > data.Length)
            throw Misfit();
        budget.Charge(samples * sizeof(float));

        data = data[ClutHeaderBytes..];
        return new IccGrid(points, outputs, ReadSamples(ref data, (int)samples, wide: width == 2), trilinear: false);
    }

    private static ushort[][] ReadCurveTables(ref ReadOnlySpan<byte> data, int channels, int entries, bool wide)
    {
        var curves = new ushort[channels][];
        for (int i = 0; i < channels; i++)
            curves[i] = ReadSamples(ref data, entries, wide);
        return curves;
    }

    // An 8-bit sample is the word LittleCMS makes of it: the byte in both halves.
    private static ushort[] ReadSamples(ref ReadOnlySpan<byte> data, int count, bool wide)
    {
        var values = new ushort[count];
        if (wide)
        {
            for (int i = 0; i < count; i++)
                values[i] = BinaryPrimitives.ReadUInt16BigEndian(data[(i * 2)..]);
            data = data[(count * 2)..];
        }
        else
        {
            for (int i = 0; i < count; i++)
                values[i] = (ushort)(data[i] * 257);
            data = data[count..];
        }
        return values;
    }

    private static string? ReadTextDescription(ReadOnlySpan<byte> tag)
    {
        if (tag.Length < 12)
            return null;
        long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
        if (12 + count > tag.Length)
            return null;
        // Only the first 255 characters are kept, so no more is decoded.
        var ascii = tag.Slice(12, (int)Math.Min(count, DescriptionBytes));
        int nul = ascii.IndexOf((byte)0);
        return Encoding.Latin1.GetString(nul >= 0 ? ascii[..nul] : ascii);
    }

    // The record LittleCMS picks for "en"/"US": an exact match, else the first "en", else the first.
    private static string? ReadMultiLocalized(ReadOnlySpan<byte> tag)
    {
        if (tag.Length < 16)
            return null;
        long count = BinaryPrimitives.ReadUInt32BigEndian(tag[8..]);
        long recordSize = BinaryPrimitives.ReadUInt32BigEndian(tag[12..]);
        if (count == 0 || recordSize < 12 || count > (tag.Length - 16) / recordSize)
            return null;

        int best = -1;
        for (int i = 0; i < count; i++)
        {
            var record = tag.Slice(16 + (int)(i * recordSize), 12);
            bool en = record[0] == (byte)'e' && record[1] == (byte)'n';
            bool us = record[2] == (byte)'U' && record[3] == (byte)'S';
            if (en && us)
            {
                best = i;
                break;
            }
            if (en && best < 0)
                best = i;
        }
        if (best < 0)
            best = 0;

        var chosen = tag.Slice(16 + (int)(best * recordSize), 12);
        long length = BinaryPrimitives.ReadUInt32BigEndian(chosen[4..]);
        long offset = BinaryPrimitives.ReadUInt32BigEndian(chosen[8..]);
        if (offset + length > tag.Length)
            return null;
        return Encoding.BigEndianUnicode.GetString(tag.Slice((int)offset, (int)Math.Min(length, DescriptionBytes * 2)));
    }

    // LittleCMS's ASCII fold keeps a UTF-16 unit below 0xFF as one byte and writes '?' for any other, and ColorEngine
    // decoded the result as UTF-8.
    private static string ToAscii(string text)
    {
        int length = Math.Min(text.Length, DescriptionBytes);
        var buffer = new byte[length];
        for (int i = 0; i < length; i++)
            buffer[i] = text[i] < 0xFF ? (byte)text[i] : (byte)'?';
        int end = length;
        while (end > 0 && buffer[end - 1] == 0)
            end--;
        return Encoding.UTF8.GetString(buffer, 0, end);
    }

    private static double S15Fixed16(ReadOnlySpan<byte> b) => BinaryPrimitives.ReadInt32BigEndian(b) / 65536.0;

    private static MalformedFileException Misfit() => new("An ICC lookup table does not fit its tag.");

    private static MalformedFileException ChannelMismatch() =>
        new("An ICC lookup table's channels disagree with the profile's colour space.");

    private static MalformedFileException NonFiniteCurve() => new("An ICC tone curve evaluates to a non-finite value.");
}

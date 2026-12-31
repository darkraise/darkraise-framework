// Origin: https://github.com/mm2/Little-CMS/blob/lcms2.19.1/src/cmslut.c
// Version: Little CMS 2.19.1, ported to C#.
// Licence: MIT (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Color.Icc;

/// <summary>
/// One step of a colour pipeline, working on one pixel's channels as floats. Device channels run 0..1; inside a
/// pipeline Lab is carried as L/100, (a + 128)/255, (b + 128)/255 and XYZ divided by <see cref="IccPcs.MaxXyz"/>,
/// the encodings LittleCMS's float pipeline uses.
/// </summary>
internal abstract class IccStage
{
    public abstract int InputChannels { get; }

    public abstract int OutputChannels { get; }

    /// <summary>Evaluates one pixel. <paramref name="input"/> and <paramref name="output"/> never overlap.</summary>
    public abstract void Evaluate(ReadOnlySpan<float> input, Span<float> output);
}

/// <summary>A 3×3 matrix with an optional offset, evaluated in double precision as LittleCMS does.</summary>
internal sealed class IccMatrixStage : IccStage
{
    private readonly double[] _matrix;
    private readonly double[]? _offset;

    public IccMatrixStage(double[] matrix, double[]? offset = null)
    {
        _matrix = matrix;
        _offset = offset;
    }

    public override int InputChannels => 3;

    public override int OutputChannels => 3;

    /// <summary>Makes a matrix and an offset that run before this stage do this stage's work too.</summary>
    public void JoinTo(ref double[] matrix, ref double[] offset)
    {
        var joined = new double[9];
        var moved = new double[3];
        for (int i = 0; i < 3; i++)
        {
            moved[i] = _offset?[i] ?? 0;
            for (int k = 0; k < 3; k++)
            {
                moved[i] += _matrix[(i * 3) + k] * offset[k];
                for (int j = 0; j < 3; j++)
                    joined[(i * 3) + j] += _matrix[(i * 3) + k] * matrix[(k * 3) + j];
            }
        }
        matrix = joined;
        offset = moved;
    }

    public static IccMatrixStage Scale(double factor) => new([factor, 0, 0, 0, factor, 0, 0, 0, factor]);

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        for (int i = 0; i < 3; i++)
        {
            double sum = 0;
            for (int j = 0; j < 3; j++)
                sum += input[j] * _matrix[(i * 3) + j];
            if (_offset is not null)
                sum += _offset[i];
            output[i] = (float)sum;
        }
    }
}

/// <summary>Encoded Lab to encoded XYZ.</summary>
internal sealed class IccLabToXyzStage : IccStage
{
    public static readonly IccLabToXyzStage Instance = new();

    private IccLabToXyzStage() { }

    public override int InputChannels => 3;

    public override int OutputChannels => 3;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        var (x, y, z) = IccPcs.LabToXyz(input[0] * 100.0, (input[1] * 255.0) - 128.0, (input[2] * 255.0) - 128.0);
        output[0] = (float)(x / IccPcs.MaxXyz);
        output[1] = (float)(y / IccPcs.MaxXyz);
        output[2] = (float)(z / IccPcs.MaxXyz);
    }
}

/// <summary>Encoded XYZ to encoded Lab.</summary>
internal sealed class IccXyzToLabStage : IccStage
{
    public static readonly IccXyzToLabStage Instance = new();

    private IccXyzToLabStage() { }

    public override int InputChannels => 3;

    public override int OutputChannels => 3;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        var (l, a, b) = IccPcs.XyzToLab(input[0] * IccPcs.MaxXyz, input[1] * IccPcs.MaxXyz, input[2] * IccPcs.MaxXyz);
        output[0] = (float)(l / 100.0);
        output[1] = (float)((a + 128.0) / 255.0);
        output[2] = (float)((b + 128.0) / 255.0);
    }
}

/// <summary>
/// The three tone curves of a matrix profile, decoding to linear light or encoding from it. A channel whose curve the
/// profile stores as a function is evaluated as that function, and encoded through its analytic inverse, as LittleCMS
/// does (<c>cmsEvalToneCurveFloat</c>, <c>cmsReverseToneCurve</c>): a float conversion then keeps values outside
/// 0..1 that the sampled curve would clamp.
/// </summary>
internal sealed class IccToneCurveStage : IccStage
{
    private readonly ToneCurveSet _curves;
    private readonly IccCurve?[]? _functions;
    private readonly bool _toLinear;

    public IccToneCurveStage(ToneCurveSet curves, IccCurve?[]? functions, bool toLinear)
    {
        _curves = curves;
        _functions = functions;
        _toLinear = toLinear;
    }

    public override int InputChannels => 3;

    public override int OutputChannels => 3;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        output[0] = Apply(0, _curves.Red, input[0]);
        output[1] = Apply(1, _curves.Green, input[1]);
        output[2] = Apply(2, _curves.Blue, input[2]);
    }

    /// <summary>The 8-bit levels of the three curves; null when one of them has no table or decodes.</summary>
    public CurveLevels8[]? TargetLevels() => Tables(CurveTables.Levels, CurveTables.Levels);

    /// <summary>The values of the three curves; null when one of them has no table or decodes.</summary>
    public CurveValues[]? TargetTables() => Tables(CurveTables.Values, CurveTables.Values);

    private T[]? Tables<T>(Func<ToneCurve, T?> ofCurve, Func<IccCurve, T?> ofFunction)
        where T : class
    {
        if (_toLinear)
            return null;
        ToneCurve[] curves = [_curves.Red, _curves.Green, _curves.Blue];
        var tables = new T[3];
        for (int i = 0; i < 3; i++)
        {
            if ((_functions?[i] is { } function ? ofFunction(function) : ofCurve(curves[i])) is not { } table)
                return null;
            tables[i] = table;
        }
        return tables;
    }

    private float Apply(int channel, ToneCurve sampled, float value)
    {
        if (_functions?[channel] is { } function)
        {
            if (!_toLinear)
                return CurveTables.Inverse(function, value);
            double result = function.EvaluateFunction(value, inverse: false);
            return double.IsNaN(result) ? 0f : (float)result;
        }
        return _toLinear ? sampled.ToLinear(value) : sampled.FromLinear(value);
    }
}

/// <summary>
/// Lab between its own units (L 0..100, a and b around zero) and the encoding a pipeline carries, for a profile whose
/// device values are Lab.
/// </summary>
internal sealed class IccLabUnitsStage : IccStage
{
    public static readonly IccLabUnitsStage Encode = new(encode: true);
    public static readonly IccLabUnitsStage Decode = new(encode: false);

    private readonly bool _encode;

    private IccLabUnitsStage(bool encode) => _encode = encode;

    public override int InputChannels => 3;

    public override int OutputChannels => 3;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        if (_encode)
        {
            output[0] = (float)(input[0] / 100.0);
            output[1] = (float)((input[1] + 128.0) / 255.0);
            output[2] = (float)((input[2] + 128.0) / 255.0);
        }
        else
        {
            output[0] = (float)(input[0] * 100.0);
            output[1] = (float)((input[1] * 255.0) - 128.0);
            output[2] = (float)((input[2] * 255.0) - 128.0);
        }
    }
}

/// <summary>
/// A gray profile's source side: <c>kTRC</c> gives the luminance of D50 in an XYZ connection space, and L* with
/// neutral a and b in a Lab one.
/// </summary>
internal sealed class IccGrayInputStage : IccStage
{
    private const float Neutral = 128f / 255f;

    private readonly ToneCurve _curve;
    private readonly bool _lab;

    public IccGrayInputStage(ToneCurve curve, bool lab)
    {
        _curve = curve;
        _lab = lab;
    }

    public override int InputChannels => 1;

    public override int OutputChannels => 3;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        float value = _curve.ToLinear(input[0]);
        if (_lab)
        {
            output[0] = value;
            output[1] = Neutral;
            output[2] = Neutral;
            return;
        }
        output[0] = (float)(value * (IccPcs.D50X / IccPcs.MaxXyz));
        output[1] = (float)(value * (IccPcs.D50Y / IccPcs.MaxXyz));
        output[2] = (float)(value * (IccPcs.D50Z / IccPcs.MaxXyz));
    }
}

/// <summary>A gray profile's target side: the inverse of <c>kTRC</c> on the connection space's Y, or on its L*.</summary>
internal sealed class IccGrayOutputStage : IccStage
{
    private readonly ToneCurve _curve;
    private readonly bool _lab;

    public IccGrayOutputStage(ToneCurve curve, bool lab)
    {
        _curve = curve;
        _lab = lab;
    }

    public override int InputChannels => 3;

    public override int OutputChannels => 1;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output) =>
        output[0] = _curve.FromLinear(_lab ? input[0] : (float)(input[1] * IccPcs.MaxXyz));
}

/// <summary>
/// The linked stages from one profile's device values to another's. Immutable, so one pipeline serves several
/// threads.
/// </summary>
internal sealed class IccPipeline
{
    private readonly IccStage[] _stages;
    private readonly int _widest;

    public IccPipeline(IReadOnlyList<IccStage> stages)
    {
        if (stages.Count == 0)
            throw new ArgumentException("A pipeline needs at least one stage.", nameof(stages));
        _stages = [.. stages];
        _widest = _stages[0].InputChannels;
        for (int i = 0; i < _stages.Length; i++)
        {
            if (i > 0 && _stages[i].InputChannels != _stages[i - 1].OutputChannels)
                throw new ArgumentException("Two adjacent stages disagree on their channel count.", nameof(stages));
            _widest = Math.Max(_widest, _stages[i].OutputChannels);
        }
    }

    /// <summary>
    /// True when the link scales the connection space between the two sides: the media white points of the absolute
    /// intent, or black point compensation between two different black points.
    /// </summary>
    public bool ScalesConnectionSpace { get; init; }

    public ReadOnlySpan<IccStage> Stages => _stages;

    public int SourceChannels => _stages[0].InputChannels;

    public int TargetChannels => _stages[^1].OutputChannels;

    /// <summary>
    /// The pipeline without its last stage, which <paramref name="final"/> receives; null when that stage is the only
    /// one.
    /// </summary>
    public IccPipeline? WithoutLast(out IccStage final)
    {
        final = _stages[^1];
        return _stages.Length == 1 ? null : new IccPipeline(_stages[..^1]);
    }

    /// <summary>
    /// Converts <paramref name="pixelCount"/> pixels of <see cref="SourceChannels"/> floats into
    /// <see cref="TargetChannels"/> floats each. Nothing is clamped at the end.
    /// </summary>
    public void Evaluate(ReadOnlySpan<float> source, Span<float> destination, int pixelCount)
    {
        int sourceChannels = SourceChannels;
        int targetChannels = TargetChannels;
        if (source.Length < (long)pixelCount * sourceChannels)
            throw new ArgumentException("The source holds fewer than pixelCount pixels.", nameof(source));
        if (destination.Length < (long)pixelCount * targetChannels)
            throw new ArgumentException("The destination holds fewer than pixelCount pixels.", nameof(destination));

        Span<float> a = stackalloc float[_widest];
        Span<float> b = stackalloc float[_widest];
        for (int pixel = 0; pixel < pixelCount; pixel++)
        {
            source.Slice(pixel * sourceChannels, sourceChannels).CopyTo(a);
            bool inA = true;
            for (int i = 0; i < _stages.Length; i++)
            {
                ReadOnlySpan<float> input = inA ? a : b;
                if (i == _stages.Length - 1)
                {
                    _stages[i].Evaluate(input, destination.Slice(pixel * targetChannels, targetChannels));
                    break;
                }
                _stages[i].Evaluate(input, inA ? b : a);
                inA = !inA;
            }
        }
    }
}

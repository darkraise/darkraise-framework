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

/// <summary>The connection-space constants and the Lab and XYZ conversions of LittleCMS's <c>cmspcs.c</c>.</summary>
internal static class IccPcs
{
    /// <summary>The largest XYZ value the 16-bit connection space holds: 1 + 32767/32768.</summary>
    public const double MaxXyz = 1.0 + (32767.0 / 32768.0);

    public const double D50X = 0.9642;
    public const double D50Y = 1.0;
    public const double D50Z = 0.8249;

    public static (double X, double Y, double Z) LabToXyz(double l, double a, double b)
    {
        double y = (l + 16.0) / 116.0;
        double x = y + (0.002 * a);
        double z = y - (0.005 * b);
        return (InverseF(x) * D50X, InverseF(y) * D50Y, InverseF(z) * D50Z);
    }

    public static (double L, double A, double B) XyzToLab(double x, double y, double z)
    {
        double fx = F(x / D50X);
        double fy = F(y / D50Y);
        double fz = F(z / D50Z);
        return ((116.0 * fy) - 16.0, 500.0 * (fx - fy), 200.0 * (fy - fz));
    }

    private static double F(double t)
    {
        const double Limit = 24.0 / 116.0 * (24.0 / 116.0) * (24.0 / 116.0);
        return t <= Limit ? (841.0 / 108.0 * t) + (16.0 / 116.0) : Math.Pow(t, 1.0 / 3.0);
    }

    private static double InverseF(double t)
    {
        const double Limit = 24.0 / 116.0;
        return t <= Limit ? 108.0 / 841.0 * (t - (16.0 / 116.0)) : t * t * t;
    }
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

/// <summary>The three tone curves of a matrix profile, decoding to linear light or encoding from it.</summary>
internal sealed class IccToneCurveStage : IccStage
{
    private readonly ToneCurveSet _curves;
    private readonly bool _toLinear;

    public IccToneCurveStage(ToneCurveSet curves, bool toLinear)
    {
        _curves = curves;
        _toLinear = toLinear;
    }

    public override int InputChannels => 3;

    public override int OutputChannels => 3;

    public override void Evaluate(ReadOnlySpan<float> input, Span<float> output)
    {
        if (_toLinear)
        {
            output[0] = _curves.Red.ToLinear(input[0]);
            output[1] = _curves.Green.ToLinear(input[1]);
            output[2] = _curves.Blue.ToLinear(input[2]);
        }
        else
        {
            output[0] = _curves.Red.FromLinear(input[0]);
            output[1] = _curves.Green.FromLinear(input[1]);
            output[2] = _curves.Blue.FromLinear(input[2]);
        }
    }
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

    public int SourceChannels => _stages[0].InputChannels;

    public int TargetChannels => _stages[^1].OutputChannels;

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

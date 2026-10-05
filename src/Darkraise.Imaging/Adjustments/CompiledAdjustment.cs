using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Adjustments;

public abstract class CompiledAdjustment
{
    protected CompiledAdjustment(AdjustmentParameters p, PixelDepth depth) =>
        (Parameters, Depth) = (p, depth);

    public AdjustmentParameters Parameters { get; }
    public PixelDepth Depth { get; }
    public abstract void ProcessRow(ReadOnlySpan<byte> source, Span<byte> destination);

    public static CompiledAdjustment Compile(AdjustmentParameters p, PixelDepth depth)
    {
        p.Validate();
        return p switch
        {
            InvertParameters
            or LevelsParameters
            or CurvesParameters
            or BrightnessContrastParameters
            or ExposureParameters => LutAdjustment.Build(p, depth),
            HueSaturationParameters
            or VibranceParameters
            or ColorBalanceParameters
            or BlackAndWhiteParameters => FunctionalAdjustment.Build(p, depth),
            _ => throw new System.NotSupportedException(
                $"{p.Kind} compilation lands in a later stage"
            ),
        };
    }
}

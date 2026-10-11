using Darkraise.Imaging.Primitives; // ColorRgba is the single Primitives type (Task 1)

namespace Darkraise.Imaging.Adjustments;

public abstract record AdjustmentParameters
{
    public abstract AdjustmentKind Kind { get; }

    public abstract void Validate(); // throws AdjustmentParameterException

    internal static double Range(string name, double v, double lo, double hi) => // internal: CurveDefinition also calls it
        (double.IsNaN(v) || v < lo || v > hi)
            ? throw new AdjustmentParameterException($"{name} must be in [{lo}, {hi}] (was {v})")
            : v;
}

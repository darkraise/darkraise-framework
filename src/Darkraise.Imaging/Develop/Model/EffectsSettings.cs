namespace Darkraise.Imaging.Develop;

/// <summary>
/// Lightroom's Post-Crop Vignetting, Highlight Priority style (D118). Midpoint, Roundness, Feather and
/// Highlights shape the vignette but do nothing while Amount is zero, so only Amount decides identity.
/// </summary>
public sealed record VignetteSettings
{
    public double Amount { get; init; }
    public double Midpoint { get; init; } = 50;
    public double Roundness { get; init; }
    public double Feather { get; init; } = 50;
    public double Highlights { get; init; }

    internal void Validate()
    {
        DevelopParameterException.Range(nameof(Amount), Amount, -100, 100);
        DevelopParameterException.Range(nameof(Midpoint), Midpoint, 0, 100);
        DevelopParameterException.Range(nameof(Roundness), Roundness, -100, 100);
        DevelopParameterException.Range(nameof(Feather), Feather, 0, 100);
        DevelopParameterException.Range(nameof(Highlights), Highlights, 0, 100);
    }

    internal bool IsIdentity => Amount == 0;
}

/// <summary>
/// Lightroom's Effects panel; Post-Crop Vignetting is its one member here (D118). Identity helpers
/// stay internal, as <see cref="DetailSettings"/>'s do, so none lands on the wire.
/// </summary>
public sealed record EffectsSettings
{
    public VignetteSettings Vignette { get; init; } = new();

    internal static EffectsSettings Default { get; } = new();

    internal void Validate() => Vignette.Validate();

    internal bool IsIdentity => Vignette.IsIdentity;
}

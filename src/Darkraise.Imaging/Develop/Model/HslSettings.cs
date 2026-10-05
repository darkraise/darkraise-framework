namespace Darkraise.Imaging.Develop;

/// <summary>The eight HSL bands in hue order. Order is load-bearing: <c>HslStage</c> indexes its band
/// centres by this value. Append only.</summary>
public enum HslBandId : byte
{
    Red,
    Orange,
    Yellow,
    Green,
    Aqua,
    Blue,
    Purple,
    Magenta,
}

public sealed record HslBand
{
    public double Hue { get; init; }
    public double Saturation { get; init; }
    public double Luminance { get; init; }

    internal bool IsIdentity => Hue == 0 && Saturation == 0 && Luminance == 0;

    internal void Validate(HslBandId id)
    {
        DevelopParameterException.Range($"{id} {nameof(Hue)}", Hue, -100, 100);
        DevelopParameterException.Range($"{id} {nameof(Saturation)}", Saturation, -100, 100);
        DevelopParameterException.Range($"{id} {nameof(Luminance)}", Luminance, -100, 100);
    }
}

/// <summary>
/// Hue, saturation and luminance per colour band. Named members rather than an array so record equality
/// is value equality with no custom code; names follow Adobe's crs:HueAdjustmentRed family.
/// </summary>
public sealed record HslSettings
{
    internal static HslSettings Default { get; } = new();

    public HslBand Red { get; init; } = new();
    public HslBand Orange { get; init; } = new();
    public HslBand Yellow { get; init; } = new();
    public HslBand Green { get; init; } = new();
    public HslBand Aqua { get; init; } = new();
    public HslBand Blue { get; init; } = new();
    public HslBand Purple { get; init; } = new();
    public HslBand Magenta { get; init; } = new();

    public HslBand Band(HslBandId id) =>
        id switch
        {
            HslBandId.Red => Red,
            HslBandId.Orange => Orange,
            HslBandId.Yellow => Yellow,
            HslBandId.Green => Green,
            HslBandId.Aqua => Aqua,
            HslBandId.Blue => Blue,
            HslBandId.Purple => Purple,
            HslBandId.Magenta => Magenta,
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, null),
        };

    public HslSettings With(HslBandId id, HslBand band)
    {
        ArgumentNullException.ThrowIfNull(band);
        return id switch
        {
            HslBandId.Red => this with { Red = band },
            HslBandId.Orange => this with { Orange = band },
            HslBandId.Yellow => this with { Yellow = band },
            HslBandId.Green => this with { Green = band },
            HslBandId.Aqua => this with { Aqua = band },
            HslBandId.Blue => this with { Blue = band },
            HslBandId.Purple => this with { Purple = band },
            HslBandId.Magenta => this with { Magenta = band },
            _ => throw new ArgumentOutOfRangeException(nameof(id), id, null),
        };
    }

    internal bool IsIdentity => Enum.GetValues<HslBandId>().All(id => Band(id).IsIdentity);

    internal void Validate()
    {
        foreach (var id in Enum.GetValues<HslBandId>())
            Band(id).Validate(id);
    }
}

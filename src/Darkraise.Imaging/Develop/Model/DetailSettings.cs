using System.Text.Json.Serialization;

namespace Darkraise.Imaging.Develop;

/// <summary>
/// Lightroom's Sharpening group (FR-DEV-02, v0.35). Radius, Detail and Masking shape the sharpening
/// but do nothing while Amount is zero, so only Amount decides identity.
/// </summary>
public sealed record SharpeningSettings
{
    public const double MaxAmount = 150;
    public const double MinRadius = 0.5;
    public const double MaxRadius = 3.0;

    public double Amount { get; init; }
    public double Radius { get; init; } = 1.0;
    public double Detail { get; init; } = 25;
    public double Masking { get; init; }

    internal void Validate()
    {
        DevelopParameterException.Range(nameof(Amount), Amount, 0, MaxAmount);
        DevelopParameterException.Range(nameof(Radius), Radius, MinRadius, MaxRadius);
        DevelopParameterException.Range(nameof(Detail), Detail, 0, 100);
        DevelopParameterException.Range(nameof(Masking), Masking, 0, 100);
    }

    internal bool IsIdentity => Amount == 0;
}

/// <summary>
/// Luminance and colour noise reduction, and Lightroom's four refinements of them (D123). The
/// refinements default to non-zero values, so <c>WhenWritingDefault</c> cannot omit them: each is kept
/// off the wire and carried by a nullable twin that is null at its default, which keeps a v0.36
/// document's JSON byte for byte.
/// </summary>
public sealed record NoiseReductionSettings
{
    public const double DefaultLuminanceDetail = 50;
    public const double DefaultColorDetail = 50;
    public const double DefaultColorSmoothness = 50;

    public double Luminance { get; init; }
    public double Color { get; init; }

    [JsonIgnore]
    public double LuminanceDetail { get; init; } = DefaultLuminanceDetail;

    [JsonIgnore]
    public double LuminanceContrast { get; init; }

    [JsonIgnore]
    public double ColorDetail { get; init; } = DefaultColorDetail;

    [JsonIgnore]
    public double ColorSmoothness { get; init; } = DefaultColorSmoothness;

    [JsonInclude]
    [JsonPropertyName("luminanceDetail")]
    internal double? LuminanceDetailOnWire
    {
        get => LuminanceDetail == DefaultLuminanceDetail ? null : LuminanceDetail;
        init => LuminanceDetail = value ?? DefaultLuminanceDetail;
    }

    [JsonInclude]
    [JsonPropertyName("luminanceContrast")]
    internal double? LuminanceContrastOnWire
    {
        get => LuminanceContrast == 0 ? null : LuminanceContrast;
        init => LuminanceContrast = value ?? 0;
    }

    [JsonInclude]
    [JsonPropertyName("colorDetail")]
    internal double? ColorDetailOnWire
    {
        get => ColorDetail == DefaultColorDetail ? null : ColorDetail;
        init => ColorDetail = value ?? DefaultColorDetail;
    }

    [JsonInclude]
    [JsonPropertyName("colorSmoothness")]
    internal double? ColorSmoothnessOnWire
    {
        get => ColorSmoothness == DefaultColorSmoothness ? null : ColorSmoothness;
        init => ColorSmoothness = value ?? DefaultColorSmoothness;
    }

    internal void Validate()
    {
        DevelopParameterException.Range(nameof(Luminance), Luminance, 0, 100);
        DevelopParameterException.Range(nameof(Color), Color, 0, 100);
        DevelopParameterException.Range(nameof(LuminanceDetail), LuminanceDetail, 0, 100);
        DevelopParameterException.Range(nameof(LuminanceContrast), LuminanceContrast, 0, 100);
        DevelopParameterException.Range(nameof(ColorDetail), ColorDetail, 0, 100);
        DevelopParameterException.Range(nameof(ColorSmoothness), ColorSmoothness, 0, 100);
    }

    internal bool IsIdentity => Luminance == 0 && Color == 0;
}

/// <summary>
/// Lightroom's Detail panel: sharpening and noise reduction (D107). Identity helpers stay internal:
/// the source generator writes every public get-only property, and a public one would put an
/// <c>isIdentity</c> member inside <c>detail</c> on the wire.
/// </summary>
public sealed record DetailSettings
{
    public SharpeningSettings Sharpening { get; init; } = new();
    public NoiseReductionSettings NoiseReduction { get; init; } = new();

    internal static DetailSettings Default { get; } = new();

    internal void Validate()
    {
        Sharpening.Validate();
        NoiseReduction.Validate();
    }

    internal bool IsIdentity => Sharpening.IsIdentity && NoiseReduction.IsIdentity;
}

namespace Darkraise.Imaging.Develop;

/// <summary>
/// The four neighbourhood controls (v0.35, D102) as the spatial stage reads them. Compiled once per plan,
/// so no tile ever reaches back into the parameter record.
/// </summary>
internal sealed record SpatialSettings(
    float Luminance,
    float Color,
    float SharpenAmount,
    float SharpenRadius,
    float SharpenDetail,
    float SharpenMasking,
    float Clarity,
    float Dehaze
)
{
    internal static SpatialSettings From(DevelopParameters p) =>
        new(
            (float)p.Detail.NoiseReduction.Luminance,
            (float)p.Detail.NoiseReduction.Color,
            (float)p.Detail.Sharpening.Amount,
            (float)p.Detail.Sharpening.Radius,
            (float)p.Detail.Sharpening.Detail,
            (float)p.Detail.Sharpening.Masking,
            (float)p.Presence.Clarity,
            (float)p.Presence.Dehaze
        );

    internal bool HasNoiseReduction => Luminance > 0 || Color > 0;
    internal bool HasSharpening => SharpenAmount > 0;
    internal bool HasCoarse => Clarity != 0 || Dehaze != 0;
    internal bool Any => HasNoiseReduction || HasSharpening || HasCoarse;
}

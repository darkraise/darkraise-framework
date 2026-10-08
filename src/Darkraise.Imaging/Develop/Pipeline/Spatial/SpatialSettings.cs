namespace Darkraise.Imaging.Develop;

/// <summary>
/// The neighbourhood controls (v0.35, D102; v0.37, D121) as the spatial stage reads them. Compiled once
/// per plan, so no tile ever reaches back into the parameter record.
/// </summary>
internal sealed record SpatialSettings(
    float Luminance,
    float Color,
    float SharpenAmount,
    float SharpenRadius,
    float SharpenDetail,
    float SharpenMasking,
    float Clarity,
    float Dehaze,
    float LuminanceDetail = 50,
    float LuminanceContrast = 0,
    float ColorDetail = 50,
    float ColorSmoothness = 50,
    float Texture = 0
)
{
    internal static SpatialSettings From(DevelopParameters p)
    {
        var noise = p.Detail.NoiseReduction;
        return new(
            (float)noise.Luminance,
            (float)noise.Color,
            (float)p.Detail.Sharpening.Amount,
            (float)p.Detail.Sharpening.Radius,
            (float)p.Detail.Sharpening.Detail,
            (float)p.Detail.Sharpening.Masking,
            (float)p.Presence.Clarity,
            (float)p.Presence.Dehaze,
            (float)noise.LuminanceDetail,
            (float)noise.LuminanceContrast,
            (float)noise.ColorDetail,
            (float)noise.ColorSmoothness,
            (float)p.Presence.Texture
        );
    }

    internal bool HasNoiseReduction => Luminance > 0 || Color > 0;

    /// <summary>
    /// Whether the wavelet step can run v0.36's code unchanged. Exact equality, deliberately: the identity
    /// guarantee rests on taking the old path, not on a factor of one multiplying out exactly.
    /// </summary>
    internal bool IsV036Wavelet =>
        Texture == 0 && LuminanceDetail == 50 && LuminanceContrast == 0 && ColorDetail == 50 && ColorSmoothness == 50;

    internal bool HasWavelet => HasNoiseReduction || Texture != 0;
    internal bool HasSharpening => SharpenAmount > 0;
    internal bool HasCoarse => Clarity != 0 || Dehaze != 0;
    internal bool Any => HasWavelet || HasSharpening || HasCoarse;
}

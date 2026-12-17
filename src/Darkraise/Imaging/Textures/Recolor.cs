using Darkraise.Imaging.Color;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Textures;

/// <summary>
/// Recolours textures: dyeing garments and changing skin, eye and hair colours. Colour is taken as sRGB-encoded; alpha
/// is never changed. Any interleaved gray or RGB format is accepted and comes back in the same format (a gray image
/// stays gray, so recolouring it shows only as a change of brightness). Every method returns a new buffer that the
/// caller disposes.
/// </summary>
public static class Recolor
{
    private const int C = TexturePixels.Channels;

    /// <summary>
    /// Multiplies the image by a colour in linear light, as a dye over a white or gray base does.
    /// </summary>
    /// <param name="source">The image.</param>
    /// <param name="color">The tint, sRGB-encoded; its alpha is ignored.</param>
    /// <param name="strength">How much of the tint is applied, 0 (none) to 1 (the full product).</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The tinted image, in the source's format.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="strength"/> is outside 0 to 1.</exception>
    public static PixelBuffer Tint(
        PixelBuffer source,
        ColorRgba color,
        float strength = 1f,
        CancellationToken cancellationToken = default
    )
    {
        CheckUnit(strength, nameof(strength));
        float tr = 1f + ((SrgbTransfer.Decode(color.R / 255f) - 1f) * strength);
        float tg = 1f + ((SrgbTransfer.Decode(color.G / 255f) - 1f) * strength);
        float tb = 1f + ((SrgbTransfer.Decode(color.B / 255f) - 1f) * strength);
        return TexturePixels.Map(
            source,
            (row, _) =>
            {
                for (int i = 0; i < row.Length; i += C)
                {
                    row[i] = SrgbTransfer.Encode(SrgbTransfer.Decode(row[i]) * tr);
                    row[i + 1] = SrgbTransfer.Encode(SrgbTransfer.Decode(row[i + 1]) * tg);
                    row[i + 2] = SrgbTransfer.Encode(SrgbTransfer.Decode(row[i + 2]) * tb);
                }
            },
            cancellationToken
        );
    }

    /// <summary>Rotates every hue and scales saturation and value (HSV, on the stored values).</summary>
    /// <param name="source">The image.</param>
    /// <param name="degrees">The hue rotation in degrees; any value, wrapped.</param>
    /// <param name="saturationScale">The saturation multiplier; 0 gives gray, 1 no change.</param>
    /// <param name="valueScale">The value (brightness) multiplier; 1 is no change.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The shifted image, in the source's format.</returns>
    /// <exception cref="ArgumentException">An argument is not finite, or a scale is negative.</exception>
    public static PixelBuffer HueShift(
        PixelBuffer source,
        float degrees,
        float saturationScale = 1f,
        float valueScale = 1f,
        CancellationToken cancellationToken = default
    )
    {
        CheckFinite(degrees, nameof(degrees));
        CheckScale(saturationScale, nameof(saturationScale));
        CheckScale(valueScale, nameof(valueScale));
        return TexturePixels.Map(
            source,
            (row, _) =>
            {
                for (int i = 0; i < row.Length; i += C)
                {
                    HsvMath.RgbToHsv(row[i], row[i + 1], row[i + 2], out float h, out float s, out float v);
                    HsvMath.HsvToRgb(
                        h + degrees,
                        TexturePixels.Saturate(s * saturationScale),
                        v * valueScale,
                        out row[i],
                        out row[i + 1],
                        out row[i + 2]
                    );
                }
            },
            cancellationToken
        );
    }

    /// <summary>
    /// Moves the hues near <paramref name="fromHueDegrees"/> to <paramref name="toHueDegrees"/> and leaves the rest
    /// alone: a pixel within half the tolerance moves by the full difference, one at the tolerance not at all, with a
    /// smooth falloff between. Grays, which have no hue, are untouched; saturation and value are kept.
    /// </summary>
    /// <param name="source">The image.</param>
    /// <param name="fromHueDegrees">The hue to replace, in degrees (0 red, 120 green, 240 blue).</param>
    /// <param name="toleranceDegrees">How far from that hue a pixel may be and still change, above 0 and at most 180.</param>
    /// <param name="toHueDegrees">The hue to replace it with, in degrees.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The recoloured image, in the source's format.</returns>
    /// <exception cref="ArgumentException">A hue is not finite.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="toleranceDegrees"/> is not above 0 and at most 180.</exception>
    public static PixelBuffer ReplaceHue(
        PixelBuffer source,
        float fromHueDegrees,
        float toleranceDegrees,
        float toHueDegrees,
        CancellationToken cancellationToken = default
    )
    {
        CheckFinite(fromHueDegrees, nameof(fromHueDegrees));
        CheckFinite(toHueDegrees, nameof(toHueDegrees));
        if (!(toleranceDegrees > 0f && toleranceDegrees <= 180f))
            throw new ArgumentOutOfRangeException(
                nameof(toleranceDegrees),
                toleranceDegrees,
                "The tolerance is above 0 and at most 180."
            );
        float shift = HueDifference(toHueDegrees, fromHueDegrees);
        float inner = toleranceDegrees * 0.5f;
        return TexturePixels.Map(
            source,
            (row, _) =>
            {
                for (int i = 0; i < row.Length; i += C)
                {
                    HsvMath.RgbToHsv(row[i], row[i + 1], row[i + 2], out float h, out float s, out float v);
                    if (!(s > 1e-4f))
                        continue;
                    float distance = MathF.Abs(HueDifference(h, fromHueDegrees));
                    if (distance >= toleranceDegrees)
                        continue;
                    float weight = 1f - TexturePixels.SmoothStep((distance - inner) / (toleranceDegrees - inner));
                    HsvMath.HsvToRgb(h + (shift * weight), s, v, out row[i], out row[i + 1], out row[i + 2]);
                }
            },
            cancellationToken
        );
    }

    /// <summary>
    /// Colours the masked part of an image: where the mask is white the pixel takes the hue and saturation of
    /// <paramref name="color"/> and keeps its own shading (its HSL lightness, scaled by twice the colour's lightness, so
    /// a mid-tone colour keeps the shading as it is, a dark one darkens it and a pale one lightens it); where the mask
    /// is black the pixel is unchanged; between, the two are mixed. The mask's value is its luminance times its alpha,
    /// and a mask of another size is stretched over the image.
    /// </summary>
    /// <param name="baseColor">The image to colour.</param>
    /// <param name="mask">The mask: white where the colour applies.</param>
    /// <param name="color">The colour, sRGB-encoded; its alpha scales the mask.</param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The coloured image, in the base's format.</returns>
    public static PixelBuffer ColorizeByMask(
        PixelBuffer baseColor,
        PixelBuffer mask,
        ColorRgba color,
        CancellationToken cancellationToken = default
    )
    {
        TexturePixels.CheckReadable(baseColor, nameof(baseColor));
        TexturePixels.CheckReadable(mask, nameof(mask));
        int width = baseColor.Width;
        int height = baseColor.Height;
        int maskWidth = mask.Width;
        int maskHeight = mask.Height;
        float[] maskPixels = TexturePixels.ReadAll(mask, cancellationToken);
        HslMath.RgbToHsl(
            color.R / 255f,
            color.G / 255f,
            color.B / 255f,
            out float hue,
            out float saturation,
            out float lightness
        );
        float gain = lightness * 2f;
        float opacity = color.A / 255f;
        return TexturePixels.Map(
            baseColor,
            (row, y) =>
            {
                int maskRow = (int)((long)y * maskHeight / height) * maskWidth;
                for (int i = 0, x = 0; i < row.Length; i += C, x++)
                {
                    int m = (maskRow + (int)((long)x * maskWidth / width)) * C;
                    float amount =
                        TexturePixels.Saturate(
                            TexturePixels.Luminance(maskPixels[m], maskPixels[m + 1], maskPixels[m + 2]) * maskPixels[m + 3]
                        ) * opacity;
                    if (!(amount > 0f))
                        continue;
                    HslMath.RgbToHsl(
                        TexturePixels.Saturate(row[i]),
                        TexturePixels.Saturate(row[i + 1]),
                        TexturePixels.Saturate(row[i + 2]),
                        out _,
                        out _,
                        out float shade
                    );
                    HslMath.HslToRgb(
                        hue,
                        saturation,
                        TexturePixels.Saturate(shade * gain),
                        out float r,
                        out float g,
                        out float b
                    );
                    row[i] += (r - row[i]) * amount;
                    row[i + 1] += (g - row[i + 1]) * amount;
                    row[i + 2] += (b - row[i + 2]) * amount;
                }
            },
            cancellationToken
        );
    }

    // a - b folded into -180..180.
    private static float HueDifference(float a, float b)
    {
        float d = (a - b) % 360f;
        if (d > 180f)
            d -= 360f;
        else if (d < -180f)
            d += 360f;
        return d;
    }

    private static void CheckUnit(float value, string name)
    {
        if (!(value >= 0f && value <= 1f))
            throw new ArgumentOutOfRangeException(name, value, "The value is between 0 and 1.");
    }

    private static void CheckFinite(float value, string name)
    {
        if (!float.IsFinite(value))
            throw new ArgumentException("The value must be finite.", name);
    }

    private static void CheckScale(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0f)
            throw new ArgumentException("The scale must be finite and not negative.", name);
    }
}

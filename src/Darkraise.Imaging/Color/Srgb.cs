namespace Darkraise.Imaging.Color;

public static class Srgb
{
    public static float Decode(float e) =>
        e <= 0.04045f ? e / 12.92f : System.MathF.Pow((e + 0.055f) / 1.055f, 2.4f);

    public static float Encode(float l) =>
        l <= 0.0031308f ? l * 12.92f : 1.055f * System.MathF.Pow(l, 1f / 2.4f) - 0.055f;
}

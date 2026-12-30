using System.Numerics;
using Darkraise.Models.Rendering;

namespace Darkraise.Models.Comparing;

/// <summary>Colours in CIELAB (D65), in which the distance of two is about how different they look: 1 is just not to be seen, 100 is black beside white.</summary>
internal static class LabColour
{
    public static Vector3 From(byte r, byte g, byte b)
    {
        float red = SrgbEncoding.Decode(r);
        float green = SrgbEncoding.Decode(g);
        float blue = SrgbEncoding.Decode(b);
        float x = Curve(((0.4124f * red) + (0.3576f * green) + (0.1805f * blue)) / 0.95047f);
        float y = Curve((0.2126f * red) + (0.7152f * green) + (0.0722f * blue));
        float z = Curve(((0.0193f * red) + (0.1192f * green) + (0.9505f * blue)) / 1.08883f);
        return new Vector3((116 * y) - 16, 500 * (x - y), 200 * (y - z));
    }

    private static float Curve(float value) => value > 0.008856f ? MathF.Cbrt(value) : (7.787f * value) + (16f / 116);
}

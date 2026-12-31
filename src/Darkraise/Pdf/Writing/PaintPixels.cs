using System.Numerics;

namespace Darkraise.Pdf.Writing;

/// <summary>Colours that are multiplied by their alpha, as bytes that are not.</summary>
internal static class PaintPixels
{
    internal static void Write(ReadOnlySpan<Vector4> colors, Span<byte> rgba)
    {
        for (int i = 0; i < colors.Length; i++)
        {
            Vector4 color = Vector4.Clamp(colors[i], Vector4.Zero, Vector4.One);
            float alpha = color.W;
            if (alpha > 0)
                color = Vector4.Min(color / alpha, Vector4.One);
            color = (color with { W = alpha } * 255) + new Vector4(0.5f);
            for (int part = 0; part < 4; part++)
                rgba[(i * 4) + part] = (byte)color[part];
        }
    }
}

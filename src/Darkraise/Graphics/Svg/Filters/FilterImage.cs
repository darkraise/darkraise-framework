using System.Numerics;
using System.Runtime.InteropServices;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Graphics.Svg.Filters;

/// <summary>A pixel as the canvas stores it: 8 bits a channel, multiplied by alpha.</summary>
[StructLayout(LayoutKind.Sequential)]
internal struct FilterPixel(byte b, byte g, byte r, byte a)
{
    internal byte B = b;
    internal byte G = g;
    internal byte R = r;
    internal byte A = a;

    internal readonly Vector4 ToVector() => new Vector4(R, G, B, A) / 255;

    internal static FilterPixel From(Vector4 color)
    {
        color = (Vector4.Clamp(color, Vector4.Zero, Vector4.One) * 255) + new Vector4(0.5f);
        return new FilterPixel((byte)color.Z, (byte)color.Y, (byte)color.X, (byte)color.W);
    }

    /// <summary>The red, green, blue or alpha.</summary>
    internal readonly byte Channel(int index) =>
        index switch
        {
            0 => R,
            1 => G,
            2 => B,
            _ => A,
        };

    /// <summary>The colour without its alpha multiplied in.</summary>
    internal readonly FilterPixel Divide()
    {
        if (A is 0 or 255)
            return this;
        return new FilterPixel(Divided(B, A), Divided(G, A), Divided(R, A), A);

        static byte Divided(int value, int alpha) => (byte)Math.Min(((value * 255) + (alpha / 2)) / alpha, 255);
    }

    internal readonly FilterPixel Multiply() =>
        A == 255 ? this : new FilterPixel(Multiplied(B, A), Multiplied(G, A), Multiplied(R, A), A);

    private static byte Multiplied(int value, int alpha) => (byte)(((value * alpha) + 127) / 255);
}

/// <summary>The picture a step of a filter makes: every one of a filter covers the same pixels.</summary>
/// <param name="area">The pixels it covers.</param>
/// <param name="pixels">Their colours, row by row.</param>
/// <param name="region">The step's part of the picture; outside of it nothing is painted.</param>
/// <param name="isLinear">Whether the colours are linear light instead of sRGB values.</param>
internal sealed class FilterImage(RectI area, FilterPixel[] pixels, RectI region, bool isLinear)
{
    private static readonly byte[] ToLinearTable = MakeTable(c => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4));
    private static readonly byte[] ToSrgbTable = MakeTable(c =>
        c <= 0.0031308 ? c * 12.92 : (1.055 * Math.Pow(c, 1 / 2.4)) - 0.055
    );

    private FilterImage? _converted;

    /// <summary>The pixels it takes up, with those of its picture in the other colours.</summary>
    internal long HeldPixels => pixels.Length + (_converted?.HeldPixels ?? 0);

    internal RectI Area => area;

    internal FilterPixel[] Pixels => pixels;

    internal RectI Region => region;

    internal bool IsLinear => isLinear;

    internal Span<FilterPixel> Row(int row) => pixels.AsSpan(row * area.Width, area.Width);

    /// <summary>The same picture in the other kind of colours, if it is not in the asked one.</summary>
    internal FilterImage As(bool linear)
    {
        if (linear == isLinear)
            return this;
        if (_converted is not null)
            return _converted;
        var converted = new FilterPixel[pixels.Length];
        for (int i = 0; i < converted.Length; i++)
        {
            if (pixels[i].A != 0)
                converted[i] = Convert(pixels[i].Divide(), linear).Multiply();
        }

        return _converted = new FilterImage(area, converted, region, linear);
    }

    /// <summary>A colour not multiplied by its alpha, from sRGB to linear light or back.</summary>
    internal static FilterPixel Convert(FilterPixel color, bool toLinear)
    {
        byte[] table = toLinear ? ToLinearTable : ToSrgbTable;
        return new FilterPixel(table[color.B], table[color.G], table[color.R], color.A);
    }

    /// <summary>The same picture with nothing outside a region.</summary>
    internal FilterImage Crop(RectI to)
    {
        int left = Math.Clamp(to.X - area.X, 0, area.Width),
            right = Math.Clamp(to.Right - area.X, left, area.Width),
            top = Math.Clamp(to.Y - area.Y, 0, area.Height),
            bottom = Math.Clamp(to.Bottom - area.Y, top, area.Height);
        if (left == 0 && top == 0 && right == area.Width && bottom == area.Height)
            return new FilterImage(area, pixels, to, isLinear);
        var kept = new FilterPixel[pixels.Length];
        for (int y = top; y < bottom; y++)
            Row(y)[left..right].CopyTo(kept.AsSpan((y * area.Width) + left));
        return new FilterImage(area, kept, to, isLinear);
    }

    private static byte[] MakeTable(Func<double, double> function)
    {
        var table = new byte[256];
        for (int i = 0; i < table.Length; i++)
            table[i] = (byte)((function(i / 255d) * 255) + 0.5);
        return table;
    }
}

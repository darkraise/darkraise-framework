// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_colorspace.cpp, cpdf_devicecs.cpp, cpdf_indexedcs.cpp, cpdf_patterncs.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Pdf.Color;

internal enum PdfColorFamily
{
    DeviceGray,
    DeviceRgb,
    DeviceCmyk,
    CalGray,
    CalRgb,
    Lab,
    IccBased,
    Indexed,
    Separation,
    DeviceN,
    Pattern,
}

/// <summary>What the numbers of a colour mean. Any number of threads may use one at once.</summary>
internal abstract class PdfColorSpace(PdfColorFamily family, int components)
{
    /// <summary>The most components a colour may have.</summary>
    internal const int MaxComponents = 64;

    internal PdfColorFamily Family => family;

    /// <summary>How many numbers a colour has.</summary>
    internal int Components => components;

    /// <summary>Whether a colour is an ink, a place in a table or a pattern instead of a colour of its own.</summary>
    internal bool IsSpecial =>
        family is PdfColorFamily.Indexed or PdfColorFamily.Separation or PdfColorFamily.DeviceN or PdfColorFamily.Pattern;

    /// <summary>Whether the numbers are amounts of light or of the inks of printing.</summary>
    internal virtual bool IsNormal =>
        family
            is PdfColorFamily.DeviceGray
                or PdfColorFamily.DeviceRgb
                or PdfColorFamily.DeviceCmyk
                or PdfColorFamily.CalGray
                or PdfColorFamily.CalRgb;

    /// <summary>About how many steps finding one colour takes.</summary>
    internal virtual long Cost => 1;

    /// <summary>The number a component begins with, and the least and most it can be.</summary>
    internal virtual (float Initial, float Low, float High) GetComponent(int index) => (0, 0, 1);

    /// <summary>Finds what a screen shows for a colour, each part mostly from 0 to 1.</summary>
    /// <returns>Whether there is such a colour.</returns>
    internal abstract bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb);

    /// <summary>The same, and black when there is no such colour.</summary>
    internal Vector3 GetRgb(ReadOnlySpan<float> color) => TryGetRgb(color, out Vector3 rgb) ? rgb : default;

    /// <summary>Finds what a screen shows for the pixels of an image, whose components have 8 bits.</summary>
    internal virtual void Convert(ReadOnlySpan<byte> samples, Span<byte> rgb)
    {
        Span<float> color = stackalloc float[Components];
        float highest = family == PdfColorFamily.Indexed ? 1 : 255;
        ReadOnlySpan<byte> before = default;
        for (int at = 0, to = 0; to < rgb.Length; at += Components, to += 3)
        {
            ReadOnlySpan<byte> pixel = samples.Slice(at, Components);
            if (to > 0 && pixel.SequenceEqual(before))
            {
                rgb.Slice(to - 3, 3).CopyTo(rgb[to..]);
                continue;
            }

            before = pixel;
            for (int i = 0; i < color.Length; i++)
                color[i] = GetSample(pixel[i], i) / highest;
            WriteRgb(GetRgb(color), rgb[to..]);
        }
    }

    // Images cut off what other colours round.
    private protected static void WriteRgb(Vector3 color, Span<byte> rgb)
    {
        color = Vector3.Clamp(color, Vector3.Zero, Vector3.One) * 255;
        rgb[0] = (byte)color.X;
        rgb[1] = (byte)color.Y;
        rgb[2] = (byte)color.Z;
    }

    private protected virtual float GetSample(byte sample, int component) => sample;
}

/// <summary>The colours of a screen or a printer, as they are.</summary>
internal sealed class DeviceColorSpace : PdfColorSpace
{
    internal static readonly DeviceColorSpace Gray = new(PdfColorFamily.DeviceGray, 1);
    internal static readonly DeviceColorSpace Rgb = new(PdfColorFamily.DeviceRgb, 3);
    internal static readonly DeviceColorSpace Cmyk = new(PdfColorFamily.DeviceCmyk, 4);

    private DeviceColorSpace(PdfColorFamily family, int components)
        : base(family, components) { }

    internal static DeviceColorSpace? Find(string? name) =>
        name switch
        {
            "DeviceGray" or "G" => Gray,
            "DeviceRGB" or "RGB" => Rgb,
            "DeviceCMYK" or "CMYK" => Cmyk,
            _ => null,
        };

    internal static DeviceColorSpace OfComponents(int count) =>
        count switch
        {
            1 => Gray,
            3 => Rgb,
            _ => Cmyk,
        };

    internal override (float Initial, float Low, float High) GetComponent(int index) =>
        (this == Cmyk && index == 3 ? 1 : 0, 0, 1);

    internal override bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb)
    {
        rgb = Components switch
        {
            1 => new Vector3(Hold(color[0])),
            3 => new Vector3(Hold(color[0]), Hold(color[1]), Hold(color[2])),
            _ => DeviceColors.FromCmyk(Hold(color[0]), Hold(color[1]), Hold(color[2]), Hold(color[3])),
        };
        return true;

        static float Hold(float value) =>
            value > 1 ? 1
            : value > 0 ? value
            : 0;
    }

    internal override void Convert(ReadOnlySpan<byte> samples, Span<byte> rgb)
    {
        switch (Components)
        {
            case 1:
                Spread(samples, rgb);
                break;
            case 3:
                samples[..rgb.Length].CopyTo(rgb);
                break;
            default:
                for (int at = 0, to = 0; to < rgb.Length; at += 4, to += 3)
                {
                    (rgb[to], rgb[to + 1], rgb[to + 2]) = DeviceColors.FromCmyk(
                        samples[at],
                        samples[at + 1],
                        samples[at + 2],
                        samples[at + 3]
                    );
                }

                break;
        }
    }

    internal static void Spread(ReadOnlySpan<byte> gray, Span<byte> rgb)
    {
        for (int at = 0, to = 0; to < rgb.Length; at++, to += 3)
            rgb[to] = rgb[to + 1] = rgb[to + 2] = gray[at];
    }
}

/// <summary>Gray that is measured, which is shown as if it were not.</summary>
internal sealed class CalGrayColorSpace() : PdfColorSpace(PdfColorFamily.CalGray, 1)
{
    internal override bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb)
    {
        rgb = new Vector3(color[0]);
        return true;
    }

    internal override void Convert(ReadOnlySpan<byte> samples, Span<byte> rgb) => DeviceColorSpace.Spread(samples, rgb);
}

/// <summary>Red, green and blue that are measured.</summary>
internal sealed class CalRgbColorSpace : PdfColorSpace
{
    private readonly Vector3? _gamma;
    private readonly Matrix4x4 _toLight;

    /// <param name="white">The white of the space.</param>
    /// <param name="gamma">The powers of the parts, unless they are light.</param>
    /// <param name="toXyz">What a part of light is, a row for each of the three.</param>
    internal CalRgbColorSpace(Vector3 white, Vector3? gamma, Matrix4x4 toXyz)
        : base(PdfColorFamily.CalRgb, 3)
    {
        _gamma = gamma;
        // The primaries of a screen, in the amounts that together make the white.
        var primaries = Rows(
            new Vector3(0.64f, 0.33f, 0.03f),
            new Vector3(0.30f, 0.60f, 0.10f),
            new Vector3(0.15f, 0.06f, 0.79f)
        );
        Matrix4x4.Invert(primaries, out Matrix4x4 toPrimaries);
        Vector3 amounts = Vector3.Transform(white, toPrimaries);
        _toLight = Matrix4x4.Invert(Matrix4x4.CreateScale(amounts) * primaries, out Matrix4x4 toLight)
            ? toXyz * toLight
            : default;
    }

    internal static Matrix4x4 Rows(Vector3 first, Vector3 second, Vector3 third) =>
        new(first.X, first.Y, first.Z, 0, second.X, second.Y, second.Z, 0, third.X, third.Y, third.Z, 0, 0, 0, 0, 1);

    internal override bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb)
    {
        var parts = new Vector3(color);
        if (_gamma is { } gamma)
            parts = new Vector3(MathF.Pow(parts.X, gamma.X), MathF.Pow(parts.Y, gamma.Y), MathF.Pow(parts.Z, gamma.Z));
        Vector3 light = Vector3.Transform(parts, _toLight);
        rgb = new Vector3(DeviceColors.FromLight(light.X), DeviceColors.FromLight(light.Y), DeviceColors.FromLight(light.Z));
        return true;
    }

    // An image's colours are taken as those of a screen.
    internal override void Convert(ReadOnlySpan<byte> samples, Span<byte> rgb) => samples[..rgb.Length].CopyTo(rgb);
}

/// <summary>Lightness, red against green and yellow against blue.</summary>
internal sealed class LabColorSpace(Vector4 range) : PdfColorSpace(PdfColorFamily.Lab, 3)
{
    internal override (float Initial, float Low, float High) GetComponent(int index)
    {
        (float low, float high) = index switch
        {
            1 => (range.X, range.Y),
            2 => (range.Z, range.W),
            _ => (0, 100),
        };
        return low <= high ? (Math.Clamp(0, low, high), low, high) : (0, 0, 100);
    }

    internal override bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb)
    {
        float middle = (color[0] + 16) / 116,
            x = 0.957f * ToLight(middle + (color[1] / 500)),
            y = ToLight(middle),
            z = 1.0889f * ToLight(middle - (color[2] / 200));
        rgb = new Vector3(
            DeviceColors.FromLight((3.2410f * x) - (1.5374f * y) - (0.4986f * z)),
            DeviceColors.FromLight((-0.9692f * x) + (1.8760f * y) + (0.0416f * z)),
            DeviceColors.FromLight((0.0556f * x) - (0.2040f * y) + (1.0570f * z))
        );
        return true;

        static float ToLight(float value) => value < 0.2069f ? 0.12842f * (value - 0.1379f) : value * value * value;
    }

    private protected override float GetSample(byte sample, int component) =>
        255 * (component == 0 ? sample * 100 / 255f : sample - 128);
}

/// <summary>Places in a table of colours.</summary>
internal sealed class IndexedColorSpace(PdfColorSpace colors, int last, ReadOnlyMemory<byte> table)
    : PdfColorSpace(PdfColorFamily.Indexed, 1)
{
    /// <summary>The last place of the table.</summary>
    internal int Last => last;

    internal override long Cost => colors.Cost;

    internal override bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb)
    {
        rgb = default;
        int index = (int)color[0],
            count = colors.Components;
        if (index < 0 || index > last || (index + 1) * count > table.Length)
            return false;
        Span<float> found = stackalloc float[count];
        for (int i = 0; i < count; i++)
        {
            (_, float low, float high) = colors.GetComponent(i);
            found[i] = low + ((high - low) * table.Span[(index * count) + i] / 255);
        }

        return colors.TryGetRgb(found, out rgb);
    }
}

/// <summary>Amounts of inks, which a function turns into a colour that looks like them.</summary>
internal sealed class InkColorSpace(PdfColorFamily family, int components, PdfColorSpace? alternate, PdfFunction? toAlternate)
    : PdfColorSpace(family, components)
{
    internal override long Cost => (toAlternate?.Cost ?? 1) + (alternate?.Cost ?? 0);

    internal override (float Initial, float Low, float High) GetComponent(int index) => (1, 0, 1);

    internal override bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb)
    {
        rgb = default;
        if (alternate is null)
            return false;
        Span<float> found = stackalloc float[Math.Max(alternate.Components, toAlternate?.Outputs ?? 0)];
        if (toAlternate is null)
            found.Fill(color[0]);
        else if (!toAlternate.Call(color[..Components], found))
            return false;
        return alternate.TryGetRgb(found, out rgb);
    }
}

/// <summary>Patterns, which may take the colour they are drawn with from another space.</summary>
internal sealed class PatternColorSpace(PdfColorSpace? colors)
    : PdfColorSpace(PdfColorFamily.Pattern, (colors?.Components ?? 0) + 1)
{
    internal static readonly PatternColorSpace Default = new(null);

    /// <summary>The space of the colour a pattern without colours is drawn with.</summary>
    internal PdfColorSpace? Colors => colors;

    internal override bool TryGetRgb(ReadOnlySpan<float> color, out Vector3 rgb)
    {
        rgb = default;
        return colors?.TryGetRgb(color, out rgb) ?? false;
    }
}

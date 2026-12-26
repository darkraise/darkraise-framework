// Origin: https://pdfium.googlesource.com/pdfium/ (core/fpdfapi/page/cpdf_colorspace.cpp, core/fxge/dib/cfx_cmyk_to_srgb.cpp)
// Version: PDFium 5f9b5daac01fad24c0d6604d120922ce10a7b910, ported to C#.
// Licence: BSD-3-Clause (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

using System.Numerics;

namespace Darkraise.Pdf.Color;

/// <summary>Colours of inks and of light as a screen shows them.</summary>
internal static class DeviceColors
{
    private const int LowLevels = 192;
    private const int Levels = 400;
    private const int Steps = 9;

    // Written by tools/pdf/color_generate.py, which says what it holds.
    private static readonly byte[] Data = Load();

    /// <summary>The colour of four inks from 0 to 255.</summary>
    internal static (byte Red, byte Green, byte Blue) FromCmyk(byte cyan, byte magenta, byte yellow, byte black)
    {
        ReadOnlySpan<byte> table = Data.AsSpan(Levels);
        Axis c = new(cyan, Steps * Steps * Steps),
            m = new(magenta, Steps * Steps),
            y = new(yellow, Steps),
            k = new(black, 1);
        ReadOnlySpan<Axis> axes = [c, m, y, k];
        int start = 3 * (c.At + m.At + y.At + k.At),
            red = table[start] << 8,
            green = table[start + 1] << 8,
            blue = table[start + 2] << 8;
        // The nearest colour of the table, and how it changes along each ink.
        foreach (Axis axis in axes)
        {
            int next = start + (3 * axis.ToNext);
            red += (table[start] - table[next]) * axis.Rate / 32;
            green += (table[start + 1] - table[next + 1]) * axis.Rate / 32;
            blue += (table[start + 2] - table[next + 2]) * axis.Rate / 32;
        }

        return (ToByte(red), ToByte(green), ToByte(blue));

        static byte ToByte(int value) => (byte)(Math.Max(value, 0) >> 8);
    }

    /// <summary>The colour of four inks from 0 to 1.</summary>
    internal static Vector3 FromCmyk(float cyan, float magenta, float yellow, float black)
    {
        (byte red, byte green, byte blue) = FromCmyk(Round(cyan), Round(magenta), Round(yellow), Round(black));
        return new Vector3(red, green, blue) * (1 / 255f);

        static byte Round(float value) => (byte)((value * 255) + 0.49999997f);
    }

    /// <summary>The level a screen needs for an amount of light, both from 0 to 1.</summary>
    internal static float FromLight(float light)
    {
        int step =
            light >= 1 ? 1023
            : light > 0 ? (int)(light * 1023)
            : 0;
        return Data[step < LowLevels ? step : LowLevels + (step / 4) - (LowLevels / 4)] / 255f;
    }

    private static byte[] Load()
    {
        using Stream resource = typeof(DeviceColors).Assembly.GetManifestResourceStream("Darkraise.Pdf.Color.colors.bin")!;
        byte[] data = new byte[resource.Length];
        resource.ReadExactly(data);
        return data;
    }

    // Where an ink lies between the steps of the table.
    private readonly struct Axis
    {
        internal Axis(byte ink, int stride)
        {
            int value = ink << 8,
                nearest = (value + 4096) >> 13,
                next = value >> 13;
            if (next == nearest)
                next += nearest == Steps - 1 ? -1 : 1;
            At = nearest * stride;
            ToNext = (next - nearest) * stride;
            Rate = (value - (nearest << 13)) * (nearest - next);
        }

        internal int At { get; }

        internal int ToNext { get; }

        internal int Rate { get; }
    }
}

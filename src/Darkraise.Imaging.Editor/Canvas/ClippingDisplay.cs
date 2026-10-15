using Darkraise.Imaging.Adjustments;
using Darkraise.Win32UI.Graphics;

namespace Darkraise.Imaging.Editor.Canvas;

using Color = Darkraise.Win32UI.Graphics.Color;

/// <summary>What the canvas shows of clipping in the Develop view (spec §7.4).</summary>
internal enum ClippingDisplayMode
{
    /// <summary>Nothing, and nothing analysed for it.</summary>
    Off,

    /// <summary>Nothing drawn; the histogram is analysed so the triangles can say whether anything clips.</summary>
    Stats,

    /// <summary>Red over pixels clipping high, blue over pixels clipping low, above the frame.</summary>
    Overlay,

    /// <summary>The Alt map in place of the frame: black, except clipped pixels in their high-clipping channels.</summary>
    Map,
}

/// <summary>Turns <see cref="ClippingMask"/> flags, one byte per pixel, into spec §7.4's two pictures as opaque BGRA.</summary>
internal static class ClippingPixels
{
    /// <summary>Overlay red. Shared with the histogram triangles, so a lit triangle names the colour on the canvas.</summary>
    internal static readonly Color HighInk = new(0xFF, 0x3B, 0x30);

    /// <summary>Overlay blue, lighter than a pure primary, which all but vanishes over a dark surround.</summary>
    internal static readonly Color LowInk = new(0x2F, 0x80, 0xFF);

    private const int HighMask = ClippingMask.HighR | ClippingMask.HighG | ClippingMask.HighB;
    private const int LowMask = ClippingMask.LowR | ClippingMask.LowG | ClippingMask.LowB;

    public static void Overlay(ReadOnlySpan<byte> flags, Span<byte> bgra)
    {
        if (bgra.Length < flags.Length * 4)
            throw new ArgumentException("The pixel buffer is shorter than the flags it is built from.", nameof(bgra));
        for (int i = 0; i < flags.Length; i++)
        {
            int flag = flags[i];
            var pixel = bgra.Slice(i * 4, 4);
            if ((flag & HighMask) != 0)
                Write(pixel, HighInk);
            else if ((flag & LowMask) != 0)
                Write(pixel, LowInk);
            else
                pixel.Clear();
        }
    }

    public static void Map(ReadOnlySpan<byte> flags, Span<byte> bgra)
    {
        if (bgra.Length < flags.Length * 4)
            throw new ArgumentException("The pixel buffer is shorter than the flags it is built from.", nameof(bgra));
        for (int i = 0; i < flags.Length; i++)
        {
            int flag = flags[i];
            var pixel = bgra.Slice(i * 4, 4);
            pixel[0] = (flag & ClippingMask.HighB) != 0 ? byte.MaxValue : byte.MinValue;
            pixel[1] = (flag & ClippingMask.HighG) != 0 ? byte.MaxValue : byte.MinValue;
            pixel[2] = (flag & ClippingMask.HighR) != 0 ? byte.MaxValue : byte.MinValue;
            pixel[3] = byte.MaxValue;
        }
    }

    private static void Write(Span<byte> pixel, Color ink)
    {
        pixel[0] = ink.B;
        pixel[1] = ink.G;
        pixel[2] = ink.R;
        pixel[3] = byte.MaxValue;
    }
}

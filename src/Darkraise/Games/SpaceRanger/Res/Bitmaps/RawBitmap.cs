using System;

namespace Darkraise.Games.SpaceRanger.Res.Bitmaps;

/// <summary>
/// UI-free pixel-data carrier. Consumers (the WinForms shell) translate to System.Drawing.Bitmap as needed.
/// </summary>
public sealed record RawBitmap(int Width, int Height, PixelFormat Format, byte[] Pixels, byte[]? Palette = null)
{
    public int Stride =>
        Format switch
        {
            PixelFormat.Bgra32 => Width * 4,
            PixelFormat.Rgb565 => Width * 2,
            PixelFormat.Indexed8 => Width,
            _ => throw new InvalidOperationException($"Stride not defined for {Format}."),
        };
}

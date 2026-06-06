using System;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Hai;

public static class HaiBitmapConverter
{
    public static RawBitmap ToRawBitmap(HaiAnimation animation, int frameIndex)
    {
        if (frameIndex < 0 || frameIndex >= animation.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        }

        HaiFrame frame = animation.Frames[frameIndex];
        int width = animation.Header.Width;
        int height = animation.Header.Height;
        byte[] pixels = new byte[width * height * 4];
        ReadOnlySpan<byte> indices = frame.Indices;
        ReadOnlySpan<byte> palette = frame.Palette;

        for (int i = 0; i < indices.Length && i < width * height; i++)
        {
            byte idx = indices[i];
            int pOff = idx * 4;
            if (pOff + 3 >= palette.Length)
            {
                continue;
            }
            // Palette tentatively R, G, B, A — confirmed by visual cross-check in Task 10.
            byte r = palette[pOff + 0];
            byte g = palette[pOff + 1];
            byte b = palette[pOff + 2];
            byte a = palette[pOff + 3];

            int dOff = i * 4;
            pixels[dOff + 0] = b;
            pixels[dOff + 1] = g;
            pixels[dOff + 2] = r;
            pixels[dOff + 3] = a;
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }
}

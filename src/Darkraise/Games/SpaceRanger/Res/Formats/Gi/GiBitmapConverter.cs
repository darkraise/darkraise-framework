using System;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

public static class GiBitmapConverter
{
    public static bool CanConvert(GiImage image)
    {
        if (image.Layers.Count == 0)
        {
            return false;
        }
        PixelFormat format = image.Masks.ToPixelFormat();
        return image.Type switch
        {
            GiType.Uncompressed => format is PixelFormat.Bgra32 or PixelFormat.Rgb565,
            GiType.Encoded565 => format == PixelFormat.Rgb565,
            GiType.Encoded565WithShadow => format == PixelFormat.Rgb565 && image.Layers.Count >= 3,
            _ => false,
        };
    }

    public static RawBitmap ToRawBitmap(GiImage image)
    {
        if (!CanConvert(image))
        {
            throw new NotSupportedException(
                $"GiBitmapConverter does not yet support GiType={image.Type} with masks {image.Masks}."
            );
        }

        return image.Type switch
        {
            GiType.Uncompressed when image.Masks.ToPixelFormat() == PixelFormat.Bgra32 => ConvertBgra32(image),
            GiType.Uncompressed => ConvertRgb565(image),
            GiType.Encoded565 => ConvertEncoded565(image),
            GiType.Encoded565WithShadow => ConvertEncoded565WithShadow(image),
            _ => throw new NotSupportedException($"GIType {image.Type} not implemented."),
        };
    }

    private static RawBitmap ConvertBgra32(GiImage image)
    {
        GiLayer layer = image.Layers[0];
        int width = image.Width;
        int height = image.Height;
        int strideBytes = width * 4;
        byte[] pixels = new byte[strideBytes * height];

        // Source is bottom-up: row 0 in file is the bottom row on screen. Flip on copy.
        for (int y = 0; y < height; y++)
        {
            int srcRow = (height - 1 - y) * strideBytes;
            int dstRow = y * strideBytes;
            Buffer.BlockCopy(layer.Data, srcRow, pixels, dstRow, strideBytes);
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    private static RawBitmap ConvertRgb565(GiImage image)
    {
        GiLayer layer = image.Layers[0];
        int width = image.Width;
        int height = image.Height;
        int srcStride = width * 2;
        int dstStride = width * 4;
        byte[] pixels = new byte[dstStride * height];

        for (int y = 0; y < height; y++)
        {
            int srcRow = y * srcStride;
            int dstRow = y * dstStride;
            for (int x = 0; x < width; x++)
            {
                int srcOffset = srcRow + x * 2;
                int dstOffset = dstRow + x * 4;
                ushort packed = (ushort)(layer.Data[srcOffset] | (layer.Data[srcOffset + 1] << 8));

                int r5 = (packed >> 11) & 0x1F;
                int g6 = (packed >> 5) & 0x3F;
                int b5 = packed & 0x1F;

                pixels[dstOffset + 0] = (byte)((b5 * 255 + 1) / 31); // B
                pixels[dstOffset + 1] = (byte)((g6 * 255 + 1) / 63); // G
                pixels[dstOffset + 2] = (byte)((r5 * 255 + 1) / 31); // R
                pixels[dstOffset + 3] = 0xFF; // A
            }
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    private static RawBitmap ConvertEncoded565(GiImage image)
    {
        int width = image.Width;
        int height = image.Height;
        byte[] pixels = new byte[width * height * 4];

        GiLayer layer = image.Layers[0];
        if (layer.Data.Length > 0)
        {
            GiEncodedStreamDecoder.DecodeLayer565(
                layer.Data,
                width,
                height,
                layer.StartX - image.StartX,
                layer.StartY - image.StartY,
                pixels
            );
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    /// <summary>
    /// Three layers, painted in file order: 0 = body color, 1 = outline color, 2 = 6-bit alpha.
    /// <para>
    /// The alpha layer MUST come last. Both color layers store premultiplied 565 values, and the alpha
    /// pass is what divides that multiplication back out — running it first (as this did) left the color
    /// premultiplied and let the color layers' own <c>A = 255</c> overwrite the alpha, so a frame whose
    /// color layers covered the whole image came out opaque with a black surround.
    /// </para>
    /// </summary>
    private static RawBitmap ConvertEncoded565WithShadow(GiImage image)
    {
        int width = image.Width;
        int height = image.Height;
        byte[] pixels = new byte[width * height * 4];

        DecodeColorLayer(image, image.Layers[0], width, height, pixels);
        DecodeColorLayer(image, image.Layers[1], width, height, pixels);

        GiLayer alpha = image.Layers[2];
        if (alpha.Data.Length > 0)
        {
            GiEncodedStreamDecoder.DecodeAlphaLayer(
                alpha.Data,
                width,
                height,
                alpha.StartX - image.StartX,
                alpha.StartY - image.StartY,
                pixels
            );
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    private static void DecodeColorLayer(GiImage image, GiLayer layer, int width, int height, byte[] pixels)
    {
        if (layer.Data.Length == 0)
        {
            return;
        }
        GiEncodedStreamDecoder.DecodeLayer565(
            layer.Data,
            width,
            height,
            layer.StartX - image.StartX,
            layer.StartY - image.StartY,
            pixels
        );
    }
}

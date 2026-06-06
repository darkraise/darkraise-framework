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
            GiEncodedStreamDecoder.DecodeLayer565(layer.Data, dstWidth: width, dstHeight: height, destination: pixels);
        }

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    private static RawBitmap ConvertEncoded565WithShadow(GiImage image)
    {
        int width = image.Width;
        int height = image.Height;
        byte[] pixels = new byte[width * height * 4];

        // Layer order from ConvertGIOneTwoThree in modGI_Decode.bas:
        //   1. Layer 2 (alpha shadow, bits=1) — writes alpha and unshades existing RGB.
        //   2. Layer 1 (trans-alpha color, bits=2) — premultiplied edge color overlay.
        //   3. Layer 0 (plain color, bits=2) — opaque interior color.
        DecodeIfPresent(image.Layers[2], GiEncodedStreamDecoder.DecodeAlphaLayer, width, height, pixels);
        DecodeIfPresent(image.Layers[1], GiEncodedStreamDecoder.DecodeTransAlphaLayer, width, height, pixels);
        DecodeIfPresent(image.Layers[0], GiEncodedStreamDecoder.DecodeLayer565, width, height, pixels);

        return new RawBitmap(width, height, PixelFormat.Bgra32, pixels);
    }

    private delegate void LayerDecoder(ReadOnlySpan<byte> data, int width, int height, Span<byte> destination);

    private static void DecodeIfPresent(GiLayer layer, LayerDecoder decoder, int width, int height, byte[] pixels)
    {
        if (layer.Data.Length == 0)
        {
            return;
        }
        decoder(layer.Data, width, height, pixels);
    }
}

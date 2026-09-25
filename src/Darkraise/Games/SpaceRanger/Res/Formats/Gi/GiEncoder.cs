using System;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gi;

/// <summary>
/// Converts a Bgra32 RawBitmap into a GiImage shaped per GiEncodingOptions. The caller
/// serializes the returned image via GiWriter.Write to obtain on-disk bytes.
///
/// Phase 7d-1 implements GiType.Uncompressed (Type 0) for both Bgra32 and Rgb565 masks.
/// GiType.Encoded565 (Type 1) arrives in 7d-2.
/// GiType.Encoded565WithShadow (Type 2) arrives in 7d-3.
/// GiType.IndexedEncoded (Type 3) arrives in 7d-4 along with its decoder and a palette quantizer.
/// </summary>
public static class GiEncoder
{
    public static GiImage Encode(RawBitmap raw, GiEncodingOptions options)
    {
        if (raw is null)
        {
            throw new ArgumentNullException(nameof(raw));
        }
        if (raw.Format != PixelFormat.Bgra32)
        {
            throw new NotSupportedException($"GiEncoder accepts Bgra32 RawBitmap only; got {raw.Format}.");
        }

        return options.Type switch
        {
            GiType.Uncompressed => EncodeUncompressed(raw, options),
            GiType.Encoded565 => EncodeEncoded565(raw, options),
            GiType.Encoded565WithShadow => EncodeEncoded565WithShadow(raw, options),
            GiType.IndexedEncoded => throw new NotSupportedException(
                "GiType.IndexedEncoded encoder + decoder + palette quantizer ship in Phase 7d-4."
            ),
            _ => throw new NotSupportedException($"GiEncoder does not support GiType={options.Type}."),
        };
    }

    private static GiImage EncodeUncompressed(RawBitmap raw, GiEncodingOptions options)
    {
        int width = raw.Width;
        int height = raw.Height;

        PixelFormat targetFormat = options.Masks.ToPixelFormat();
        byte[] layerData = targetFormat switch
        {
            PixelFormat.Bgra32 => EncodeUncompressedBgra32(raw, width, height),
            PixelFormat.Rgb565 => EncodeUncompressedRgb565(raw, width, height),
            _ => throw new NotSupportedException($"GiEncoder Type 0 expects Bgra32 or Rgb565 masks; got {options.Masks}."),
        };

        var layer = new GiLayer(
            StartX: options.StartX,
            StartY: options.StartY,
            FinishX: options.StartX + width,
            FinishY: options.StartY + height,
            Data: layerData
        )
        {
            SeekOffset = 0,
            Reserved1 = 0,
            Reserved2 = 0,
        };

        return new GiImage(
            Version: 1,
            StartX: options.StartX,
            StartY: options.StartY,
            FinishX: options.StartX + width,
            FinishY: options.StartY + height,
            Masks: options.Masks,
            Type: GiType.Uncompressed,
            Reserved1: 0,
            Reserved2: 0,
            Reserved3: 0,
            Reserved4: 0,
            Layers: new[] { layer }
        );
    }

    private static byte[] EncodeUncompressedBgra32(RawBitmap raw, int width, int height)
    {
        int strideBytes = width * 4;
        byte[] flipped = new byte[strideBytes * height];
        // RawBitmap rows are top-down; GI Type 0 expects bottom-up. Mirror the existing
        // GiBitmapConverter.ConvertBgra32 inverse (already used by GaiMutations.RawBitmapToGiFrameBytes).
        for (int y = 0; y < height; y++)
        {
            int srcRow = y * strideBytes;
            int dstRow = (height - 1 - y) * strideBytes;
            Buffer.BlockCopy(raw.Pixels, srcRow, flipped, dstRow, strideBytes);
        }
        return flipped;
    }

    private static GiImage EncodeEncoded565(RawBitmap raw, GiEncodingOptions options)
    {
        int width = raw.Width;
        int height = raw.Height;

        // Type 1 always stores RGB565 pixels regardless of the masks the caller requested.
        // Force Rgb565 for layer metadata so GiBitmapConverter routes through the encoded path.
        BitMasks masks = BitMasks.Rgb565;

        byte[] layerBytes = GiEncodedStreamEncoder.EncodeRgb565Layer(raw.Pixels, width, height);

        var layer = new GiLayer(
            StartX: options.StartX,
            StartY: options.StartY,
            FinishX: options.StartX + width,
            FinishY: options.StartY + height,
            Data: layerBytes
        )
        {
            SeekOffset = 0,
            Reserved1 = 0,
            Reserved2 = 0,
        };

        return new GiImage(
            Version: 1,
            StartX: options.StartX,
            StartY: options.StartY,
            FinishX: options.StartX + width,
            FinishY: options.StartY + height,
            Masks: masks,
            Type: GiType.Encoded565,
            Reserved1: 0,
            Reserved2: 0,
            Reserved3: 0,
            Reserved4: 0,
            Layers: new[] { layer }
        );
    }

    private static GiImage EncodeEncoded565WithShadow(RawBitmap raw, GiEncodingOptions options)
    {
        int width = raw.Width;
        int height = raw.Height;

        // Three layers in array order [0, 1, 2]. Decoder reads in reverse (2 → 1 → 0).
        byte[] layer0 = GiEncodedStreamEncoder.EncodeOpaqueRgb565Layer(raw.Pixels, width, height);
        byte[] layer1 = GiEncodedStreamEncoder.EncodeTransAlphaRgb565Layer(raw.Pixels, width, height);
        byte[] layer2 = GiEncodedStreamEncoder.EncodeAlphaShadowLayer(raw.Pixels, width, height);

        GiLayer Make(byte[] data) =>
            new(
                StartX: options.StartX,
                StartY: options.StartY,
                FinishX: options.StartX + width,
                FinishY: options.StartY + height,
                Data: data
            )
            {
                SeekOffset = 0,
                Reserved1 = 0,
                Reserved2 = 0,
            };

        return new GiImage(
            Version: 1,
            StartX: options.StartX,
            StartY: options.StartY,
            FinishX: options.StartX + width,
            FinishY: options.StartY + height,
            Masks: BitMasks.Rgb565,
            Type: GiType.Encoded565WithShadow,
            Reserved1: 0,
            Reserved2: 0,
            Reserved3: 0,
            Reserved4: 0,
            Layers: new[] { Make(layer0), Make(layer1), Make(layer2) }
        );
    }

    private static byte[] EncodeUncompressedRgb565(RawBitmap raw, int width, int height)
    {
        // RawBitmap is Bgra32, top-down. GiBitmapConverter.ConvertRgb565 reads the layer data
        // top-down (no flip), so the encoder must also write top-down to match.
        int srcStride = width * 4;
        int dstStride = width * 2;
        byte[] flipped = new byte[dstStride * height];

        for (int y = 0; y < height; y++)
        {
            int srcRow = y * srcStride;
            int dstRow = y * dstStride;
            for (int x = 0; x < width; x++)
            {
                int srcOffset = srcRow + x * 4;
                int dstOffset = dstRow + x * 2;
                byte b = raw.Pixels[srcOffset + 0];
                byte g = raw.Pixels[srcOffset + 1];
                byte r = raw.Pixels[srcOffset + 2];

                // Quantize 8→5 / 8→6 / 8→5
                int r5 = (r * 31 + 127) / 255;
                int g6 = (g * 63 + 127) / 255;
                int b5 = (b * 31 + 127) / 255;

                ushort packed = (ushort)((r5 << 11) | (g6 << 5) | b5);
                flipped[dstOffset + 0] = (byte)(packed & 0xFF);
                flipped[dstOffset + 1] = (byte)((packed >> 8) & 0xFF);
            }
        }
        return flipped;
    }
}

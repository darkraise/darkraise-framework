using System.Runtime.InteropServices;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Png;
using Darkraise.Imaging.Compositing;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Formats.Dfp;

// The flattened preview.png embedded in every .dfp (doc 10 §The .dfp container): a whole-canvas composite of
// the document, downscaled so its long edge is <= maxEdge, PNG-encoded by the engine so any ZIP tool can extract
// a real image.
//
// Doc 10 specifies compositing at the pyramid level whose long edge already fits, then box-downscaling the
// remainder. CompositeSampler only reads level 0 today (level>0 lands with the resampling stage), so the
// preview reads the full-resolution level-0 composite and box-downscales the whole way here. The downscale is
// a deterministic integer box average (determinism canon) — the preview is self-basis, needing no golden, only
// reproducibility.
internal static class DfpPreview
{
    public static byte[] RenderPng(DocumentRevision revision, int maxEdge, CompositeSampler sampler, CancellationToken ct)
    {
        int w = revision.CanvasSize.Width;
        int h = revision.CanvasSize.Height;
        var format = revision.Format;
        if (w <= 0 || h <= 0)
            return Encode(new byte[format.BytesPerPixel], 1, 1, format, ct);

        using var lease = sampler.ReadCompositeRegion(
            revision,
            sampler.TakeStamp(),
            new RectI(0, 0, w, h),
            belowNode: null,
            level: 0,
            ct
        );

        int scale = DownscaleFactor(w, h, Math.Max(1, maxEdge));
        if (scale <= 1)
            return Encode(MemoryMarshal.AsMemory(lease.PixelMemory), w, h, format, ct);

        int outW = (w + scale - 1) / scale;
        int outH = (h + scale - 1) / scale;
        var dst = new byte[outW * outH * format.BytesPerPixel];
        BoxDownscale(lease.Pixels, w, h, lease.Stride, format, dst, outW, outH, scale, ct);
        return Encode(dst, outW, outH, format, ct);
    }

    private static byte[] Encode(Memory<byte> pixels, int w, int h, TileFormat format, CancellationToken ct)
    {
        var pixelFormat =
            format == TileFormat.Bgra8 ? PixelFormat.Bgra8
            : format == TileFormat.Bgra16 ? PixelFormat.Bgra16
            : throw new ArgumentException($"PNG encodes Bgra8 or Bgra16, not {format}.", nameof(format));
        using var buffer = PixelBuffer.Wrap(pixels, w, h, pixelFormat, w * format.BytesPerPixel);
        using var output = new MemoryStream();
        new PngCodec().Encode(
            [new EncodeFrame(buffer)],
            output,
            new PngEncoderOptions { ColorType = PngColorType.Rgba, BitDepth = pixelFormat == PixelFormat.Bgra16 ? 16 : 8 },
            ct
        );
        return output.ToArray();
    }

    // Smallest integer factor that brings the long edge within maxEdge: ceil(longEdge / maxEdge).
    private static int DownscaleFactor(int w, int h, int maxEdge)
    {
        int longEdge = Math.Max(w, h);
        return longEdge <= maxEdge ? 1 : (longEdge + maxEdge - 1) / maxEdge;
    }

    // Each output pixel is the integer mean of its scale×scale source block, clamped at the right/bottom edges.
    // The composite is always BGRA; 8-bit averages bytes, 16-bit averages little-endian u16 channels.
    private static void BoxDownscale(
        ReadOnlySpan<byte> src,
        int w,
        int h,
        int stride,
        TileFormat format,
        Span<byte> dst,
        int outW,
        int outH,
        int scale,
        CancellationToken ct
    )
    {
        bool is16 = format.Depth == PixelDepth.Unorm16;
        int channels = 4;
        int bpp = format.BytesPerPixel;
        int dstStride = outW * bpp;

        for (int oy = 0; oy < outH; oy++)
        {
            ct.ThrowIfCancellationRequested();
            int sy0 = oy * scale;
            int sy1 = Math.Min(sy0 + scale, h);
            for (int ox = 0; ox < outW; ox++)
            {
                int sx0 = ox * scale;
                int sx1 = Math.Min(sx0 + scale, w);
                int count = (sy1 - sy0) * (sx1 - sx0);
                int dstBase = oy * dstStride + ox * bpp;

                for (int c = 0; c < channels; c++)
                {
                    long sum = 0;
                    for (int sy = sy0; sy < sy1; sy++)
                    {
                        int rowBase = sy * stride;
                        if (is16)
                        {
                            for (int sx = sx0; sx < sx1; sx++)
                            {
                                int o = rowBase + sx * bpp + c * 2;
                                sum += src[o] | (src[o + 1] << 8);
                            }
                        }
                        else
                        {
                            for (int sx = sx0; sx < sx1; sx++)
                                sum += src[rowBase + sx * bpp + c];
                        }
                    }

                    int avg = count == 0 ? 0 : (int)(sum / count);
                    if (is16)
                    {
                        int o = dstBase + c * 2;
                        dst[o] = (byte)(avg & 0xFF);
                        dst[o + 1] = (byte)((avg >> 8) & 0xFF);
                    }
                    else
                    {
                        dst[dstBase + c] = (byte)avg;
                    }
                }
            }
        }
    }
}

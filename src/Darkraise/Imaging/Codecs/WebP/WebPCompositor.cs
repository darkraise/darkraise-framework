// Origin: https://github.com/webmproject/libwebp/blob/v1.6.0/src/demux/anim_decode.c
// Version: libwebp 1.6.0, ported to C#.
// Licence: BSD 3-Clause with the WebM Project's additional IP rights grant (THIRD-PARTY-NOTICES.md).
// Owner attestation (2026-11-24): the owner holds the authors' approval to port or adopt their code for internal use
// and public NuGet distribution.

namespace Darkraise.Imaging.Codecs.WebP;

// WebPAnimDecoderGetNext over one Rgba8 canvas (MODE_RGBA, so BlendPixelRowNonPremult). libwebp keeps two canvases:
// the frame is decoded over prev_frame_disposed (or over zeros for a key frame), then pixels whose alpha is below 255
// are blended with prev_frame_disposed. One canvas does: after Prepare it holds prev_frame_disposed, and a key frame's
// zero fill changes nothing there, because a key frame either covers the whole canvas or follows a disposal that left
// it transparent. Only the blending a key frame skips needs the flag. The ANIM background colour is never used.
internal sealed class WebPCompositor(WebPFile file, byte[] canvas, Func<int, bool> hasAlpha, CancellationToken cancellationToken)
{
    private const int RowsPerCheck = 256;
    private const int Channels = 4;

    private bool _keyFrame;
    private bool _previousWasKeyFrame;

    public byte[] Canvas { get; } = canvas;

    // Before frame index: frame index - 1's dispose-to-background clears its rectangle to transparent black.
    public void Prepare(int index)
    {
        WebPCheckpoints.Check(WebPCheckpoint.Frame, index, cancellationToken);
        if (index > 0)
        {
            _previousWasKeyFrame = _keyFrame;
            WebPFrameRecord previous = file.Frames[index - 1];
            if (previous.DisposeToBackground)
                Clear(previous);
        }
        _keyFrame = IsKeyFrame(index);
    }

    // Draws frame index (Width x Height Rgba8 rows, tightly packed) at its offset: written over the canvas, or blended
    // with it as anim_decode.c blends after WebPDecode wrote the frame.
    public void Draw(int index, ReadOnlySpan<byte> frameRgba)
    {
        WebPFrameRecord frame = file.Frames[index];
        int stride = file.CanvasWidth * Channels;
        int rowBytes = frame.Width * Channels;
        if (index == 0 || !frame.Blend || _keyFrame)
        {
            for (int y = 0; y < frame.Height; y++)
                frameRgba
                    .Slice(y * rowBytes, rowBytes)
                    .CopyTo(Canvas.AsSpan(((frame.Y + y) * stride) + (frame.X * Channels), rowBytes));
            return;
        }

        WebPFrameRecord previous = file.Frames[index - 1];
        for (int y = 0; y < frame.Height; y++)
        {
            if (y % RowsPerCheck == 0)
                WebPCheckpoints.Check(WebPCheckpoint.Composite, y, cancellationToken);
            int canvasY = frame.Y + y;
            ReadOnlySpan<byte> source = frameRgba.Slice(y * rowBytes, rowBytes);
            Span<byte> target = Canvas.AsSpan((canvasY * stride) + (frame.X * Channels), rowBytes);
            if (!previous.DisposeToBackground)
            {
                BlendRow(source, target);
                continue;
            }

            // Pixels inside the disposed rectangle are written as decoded, not blended with transparent black.
            (int left1, int width1, int left2, int width2) = FindBlendRangeAtRow(frame, previous, canvasY);
            for (int x = 0; x < frame.Width; x++)
            {
                int canvasX = frame.X + x;
                bool blend =
                    (width1 > 0 && canvasX >= left1 && canvasX < left1 + width1)
                    || (width2 > 0 && canvasX >= left2 && canvasX < left2 + width2);
                Span<byte> pixel = target.Slice(x * Channels, Channels);
                if (blend)
                    BlendRow(source.Slice(x * Channels, Channels), pixel);
                else
                    source.Slice(x * Channels, Channels).CopyTo(pixel);
            }
        }
    }

    private bool IsKeyFrame(int index)
    {
        if (index == 0)
            return true;
        WebPFrameRecord current = file.Frames[index];
        if ((!hasAlpha(index) || !current.Blend) && IsFullFrame(current))
            return true;
        WebPFrameRecord previous = file.Frames[index - 1];
        return previous.DisposeToBackground && (IsFullFrame(previous) || _previousWasKeyFrame);
    }

    private bool IsFullFrame(WebPFrameRecord frame) => frame.Width == file.CanvasWidth && frame.Height == file.CanvasHeight;

    // ZeroFillFrameRect.
    private void Clear(WebPFrameRecord frame)
    {
        int stride = file.CanvasWidth * Channels;
        for (int y = 0; y < frame.Height; y++)
        {
            if (y % RowsPerCheck == 0)
                WebPCheckpoints.Check(WebPCheckpoint.Composite, y, cancellationToken);
            Canvas.AsSpan(((frame.Y + y) * stride) + (frame.X * Channels), frame.Width * Channels).Clear();
        }
    }

    // The two ranges of row canvasY that src covers and dst does not, as (left, width) pairs; a width of 0 is empty.
    private static (int Left1, int Width1, int Left2, int Width2) FindBlendRangeAtRow(
        WebPFrameRecord src,
        WebPFrameRecord dst,
        int canvasY
    )
    {
        int srcMaxX = src.X + src.Width;
        int dstMaxX = dst.X + dst.Width;
        int dstMaxY = dst.Y + dst.Height;
        if (canvasY < dst.Y || canvasY >= dstMaxY || src.X >= dstMaxX || srcMaxX <= dst.X)
            return (src.X, src.Width, -1, 0);
        (int left1, int width1) = src.X < dst.X ? (src.X, dst.X - src.X) : (-1, 0);
        (int left2, int width2) = srcMaxX > dstMaxX ? (dstMaxX, srcMaxX - dstMaxX) : (-1, 0);
        return (left1, width1, left2, width2);
    }

    // BlendPixelRowNonPremult: target holds the frame's pixels (or, before them, the canvas): each source pixel whose
    // alpha is below 255 is blended over the canvas pixel target held before.
    private static void BlendRow(ReadOnlySpan<byte> source, Span<byte> target)
    {
        for (int at = 0; at < source.Length; at += Channels)
        {
            if (source[at + 3] == 0xff)
                source.Slice(at, Channels).CopyTo(target.Slice(at, Channels));
            else
                BlendPixelNonPremult(source.Slice(at, Channels), target.Slice(at, Channels));
        }
    }

    // BlendPixelNonPremult with uint8_t truncations; dst is overwritten with the result.
    private static void BlendPixelNonPremult(ReadOnlySpan<byte> src, Span<byte> dst)
    {
        uint srcA = src[3];
        if (srcA == 0)
            return;
        uint dstFactorA = (byte)((dst[3] * (256 - srcA)) >> 8);
        uint blendA = (byte)(srcA + dstFactorA);
        uint scale = (1u << 24) / blendA;
        for (int c = 0; c < 3; c++)
        {
            uint blendUnscaled = (src[c] * srcA) + (dst[c] * dstFactorA);
            dst[c] = (byte)((blendUnscaled * scale) >> 24);
        }
        dst[3] = (byte)blendA;
    }
}

using System;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Games.SpaceRanger.Res.Formats.Gi;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gai;

public static class GaiFrameDecoder
{
    /// <summary>
    /// The frame exactly as stored: a tight crop, whose size and position vary frame to frame. This is
    /// the authoring view — <see cref="GaiMutations"/> re-encodes what it gets back, so this must keep
    /// returning the frame's own pixels rather than a padded canvas.
    /// For display use <see cref="DecodeOnCanvas"/>.
    /// </summary>
    public static RawBitmap Decode(GaiAnimation animation, int frameIndex) => DecodeFrame(animation, frameIndex).Bitmap;

    /// <summary>
    /// The frame composited onto the animation's own canvas (the header's Start/Finish rect), with the
    /// crop placed at the offset its GI header records. Playing the raw crops instead makes the
    /// animation appear to change size and jump around, because each frame is trimmed to its own
    /// content. Area outside the crop is left fully transparent.
    /// </summary>
    public static RawBitmap DecodeOnCanvas(GaiAnimation animation, int frameIndex)
    {
        var (bitmap, originX, originY) = DecodeFrame(animation, frameIndex);

        int canvasWidth = animation.Header.FinishX - animation.Header.StartX;
        int canvasHeight = animation.Header.FinishY - animation.Header.StartY;

        // A header that does not describe a sane canvas (or one the frame already fills exactly) leaves
        // the frame as it is — padding to a bogus size would be worse than showing the crop.
        if (canvasWidth <= 0 || canvasHeight <= 0)
        {
            return bitmap;
        }
        if (canvasWidth == bitmap.Width && canvasHeight == bitmap.Height && originX == 0 && originY == 0)
        {
            return bitmap;
        }

        var canvas = new byte[canvasWidth * canvasHeight * 4];
        int dstX = originX - animation.Header.StartX;
        int dstY = originY - animation.Header.StartY;

        for (int y = 0; y < bitmap.Height; y++)
        {
            int targetY = dstY + y;
            if (targetY < 0 || targetY >= canvasHeight)
            {
                continue;
            }
            for (int x = 0; x < bitmap.Width; x++)
            {
                int targetX = dstX + x;
                if (targetX < 0 || targetX >= canvasWidth)
                {
                    continue;
                }
                int src = (y * bitmap.Width + x) * 4;
                int dst = (targetY * canvasWidth + targetX) * 4;
                canvas[dst] = bitmap.Pixels[src];
                canvas[dst + 1] = bitmap.Pixels[src + 1];
                canvas[dst + 2] = bitmap.Pixels[src + 2];
                canvas[dst + 3] = bitmap.Pixels[src + 3];
            }
        }

        return new RawBitmap(canvasWidth, canvasHeight, PixelFormat.Bgra32, canvas);
    }

    private static (RawBitmap Bitmap, int OriginX, int OriginY) DecodeFrame(GaiAnimation animation, int frameIndex)
    {
        if (frameIndex < 0 || frameIndex >= animation.Frames.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(frameIndex));
        }
        if (animation.Header.HaveBg == 1)
        {
            throw new NotSupportedException("GAI with HaveBg=1 (delta-on-background frames) is not supported in Phase 3.");
        }

        GaiFrame frame = animation.Frames[frameIndex];

        byte[] giBytes;
        if (frame.NewBytes is not null)
        {
            giBytes = frame.NewBytes;
        }
        else
        {
            ReadOnlySpan<byte> raw = animation.RawBytes.AsSpan(frame.Seek, frame.Size);
            giBytes = frame.IsZl01Compressed ? Zl01Stream.Decompress(raw) : raw.ToArray();
        }

        GiImage image = GiReader.Read(giBytes);
        return (GiBitmapConverter.ToRawBitmap(image), image.StartX, image.StartY);
    }
}

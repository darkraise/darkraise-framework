using System;
using Darkraise.Games.SpaceRanger.Res.Bitmaps;
using Darkraise.Games.SpaceRanger.Res.Compression;
using Darkraise.Games.SpaceRanger.Res.Formats.Gi;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Gai;

public static class GaiFrameDecoder
{
    public static RawBitmap Decode(GaiAnimation animation, int frameIndex)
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
        return GiBitmapConverter.ToRawBitmap(image);
    }
}

using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Heif.Writing;
using Darkraise.Imaging.Pixels;

namespace Darkraise.Video.Encoders;

/// <summary>Makes the planes an encoder takes, which go on beyond the picture with its last samples.</summary>
internal static class SourcePictures
{
    /// <summary>What the colours of a video mean, when it does not say so in a way that codecs have.</summary>
    internal static CicpColour ColorOf(CicpColour? told, int height)
    {
        int usual = height >= 720 ? 1 : 6;
        if (told is null)
            return new CicpColour(usual, usual, usual, false);
        return CanMake(told.Matrix) ? told : told with { Matrix = usual };
    }

    /// <summary>Whether samples can be made from red, green and blue with a matrix: that of BT.601, BT.709 or BT.2020.</summary>
    internal static bool CanMake(int matrix) => matrix is 1 or 5 or 6 or 9;

    /// <summary>Copies the samples of a frame, unless its colours have more or fewer, or are others than those of the video.</summary>
    internal static bool TryCopy(VideoFrame frame, Picture<ushort> picture, int bitDepth, CicpColour color)
    {
        const int Untold = 2;
        if (frame.Chroma != ChromaFormat.Yuv420)
            return false;
        // What does not say what its colours mean is taken to be as the video.
        if (
            frame.Color is { } told
            && (told.FullRange != color.FullRange || told.Matrix != Untold && MatrixOf(told.Matrix) != MatrixOf(color.Matrix))
        )
            return false;
        int more = bitDepth - frame.BitDepth;
        for (int plane = 0; plane < 3; plane++)
        {
            (int width, int height) = frame.GetPlaneSize(plane);
            ushort[] samples = frame.ReadPlane(plane);
            int stride = picture.Sizes[plane].Width,
                most = (1 << bitDepth) - 1;
            Span<ushort> to = picture.Planes[plane];
            for (int row = 0; row < height; row++)
            {
                ReadOnlySpan<ushort> from = samples.AsSpan(row * width, width);
                Span<ushort> own = to.Slice(row * stride, width);
                if (more == 0)
                    from.CopyTo(own);
                else if (more > 0)
                    for (int i = 0; i < own.Length; i++)
                        own[i] = (ushort)(from[i] << more);
                else
                    for (int i = 0; i < own.Length; i++)
                        own[i] = (ushort)Math.Min(from[i] + (1 << -more - 1) >> -more, most);
            }
        }

        Extend(picture, frame.Width, frame.Height);
        return true;
    }

    // Two numbers stand for BT.601.
    private static int MatrixOf(int matrix) => matrix == 5 ? 6 : matrix;

    /// <summary>Whether pixels can be encoded.</summary>
    internal static bool CanConvert(PixelFormat format) =>
        format.ColorModel is ColorModel.Rgb or ColorModel.Gray && PixelConverter.CanConvert(format, TargetOf(format));

    /// <summary>Makes the samples from red, green and blue, or grey.</summary>
    internal static void Convert(PixelBuffer pixels, Picture<ushort> picture, int bitDepth, CicpColour color)
    {
        PixelFormat target = TargetOf(pixels.Format);
        if (pixels.Format != target)
        {
            using PixelBuffer own = PixelBuffer.Allocate(pixels.Width, pixels.Height, target);
            for (int row = 0; row < pixels.Height; row++)
                PixelConverter.ConvertRows(
                    pixels.Format,
                    pixels.GetRow(0, row),
                    pixels.GetRow(0, row).Length,
                    target,
                    own.GetRow(0, row),
                    own.GetRow(0, row).Length,
                    pixels.Width,
                    1
                );
            Convert(own, picture, bitDepth, color);
            return;
        }

        var settings = new RgbToYuvSettings(bitDepth, 1, 1, color.Matrix, color.FullRange);
        RgbToYuv.Convert(
            pixels,
            settings,
            picture.Planes[0],
            picture.Sizes[0].Width,
            picture.Planes[1],
            picture.Planes[2],
            picture.Sizes[1].Width,
            CancellationToken.None
        );
        if (pixels.Format.ColorModel == ColorModel.Gray)
        {
            picture.Planes[1].AsSpan().Fill((ushort)(1 << bitDepth - 1));
            picture.Planes[2].AsSpan().Fill((ushort)(1 << bitDepth - 1));
        }

        Extend(picture, pixels.Width, pixels.Height);
    }

    private static PixelFormat TargetOf(PixelFormat format) =>
        (format.ColorModel == ColorModel.Gray, format.SampleType == SampleType.UInt8, format.AlphaMode == AlphaMode.None) switch
        {
            (true, true, true) => PixelFormat.Gray8,
            (true, true, false) => PixelFormat.GrayAlpha8,
            (true, false, true) => PixelFormat.Gray16,
            (true, false, false) => PixelFormat.GrayAlpha16,
            (false, true, true) => PixelFormat.Rgb8,
            (false, true, false) => PixelFormat.Rgba8,
            (false, false, true) => PixelFormat.Rgb16,
            _ => PixelFormat.Rgba16,
        };

    private static void Extend(Picture<ushort> picture, int width, int height)
    {
        for (int plane = 0; plane < 3; plane++)
        {
            (int stride, int rows) = picture.Sizes[plane];
            (int own, int ownRows) = plane == 0 ? (width, height) : ((width + 1) / 2, (height + 1) / 2);
            Span<ushort> samples = picture.Planes[plane];
            for (int row = 0; row < ownRows; row++)
                samples.Slice(row * stride + own, stride - own).Fill(samples[row * stride + own - 1]);
            for (int row = ownRows; row < rows; row++)
                samples.Slice((ownRows - 1) * stride, stride).CopyTo(samples[(row * stride)..]);
        }
    }
}

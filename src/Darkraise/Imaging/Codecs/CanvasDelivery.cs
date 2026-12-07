using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs;

// Delivers a composited Rgba8 canvas, or its Bgra8 twin for a sink that chooses it, cropped to the extent in bands.
internal static class CanvasDelivery
{
    private const int BandRows = 256;

    internal static void Deliver(
        byte[] canvas,
        int canvasWidth,
        int canvasHeight,
        int orientation,
        byte[]? iccProfile,
        RectI extent,
        IPixelSink output,
        CancellationToken cancellationToken
    )
    {
        PixelFormat format = PixelFormat.Rgba8;
        if (
            output is IFormatChoosingSink chooser
            && chooser.ChooseFormat(format, [PixelFormat.Rgba8, PixelFormat.Bgra8]) == PixelFormat.Bgra8
        )
            format = PixelFormat.Bgra8;
        output.Begin(new ImageHeader(new SizeI(canvasWidth, canvasHeight), format, orientation, iccProfile, extent));

        int stride = canvasWidth * 4;
        int rowBytes = extent.Width * 4;
        int left = extent.X * 4;
        if (format == PixelFormat.Rgba8)
        {
            for (int bandY = 0; bandY < extent.Height; bandY += BandRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(BandRows, extent.Height - bandY);
                int start = ((extent.Y + bandY) * stride) + left;
                output.WriteRows(0, bandY, count, canvas.AsSpan(start, ((count - 1) * stride) + rowBytes), stride);
            }
            return;
        }

        byte[] band = CodecBuffers.Rent(rowBytes * Math.Min(BandRows, extent.Height));
        try
        {
            for (int bandY = 0; bandY < extent.Height; bandY += BandRows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                int count = Math.Min(BandRows, extent.Height - bandY);
                for (int r = 0; r < count; r++)
                {
                    ReadOnlySpan<byte> from = canvas.AsSpan(((extent.Y + bandY + r) * stride) + left, rowBytes);
                    Span<byte> to = band.AsSpan(r * rowBytes, rowBytes);
                    for (int at = 0; at < rowBytes; at += 4)
                    {
                        to[at] = from[at + 2];
                        to[at + 1] = from[at + 1];
                        to[at + 2] = from[at];
                        to[at + 3] = from[at + 3];
                    }
                }
                output.WriteRows(0, bandY, count, band.AsSpan(0, count * rowBytes), rowBytes);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }
}

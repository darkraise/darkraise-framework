using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;

namespace Darkraise.Imaging.Codecs;

// Delivers a composited Rgba8 canvas, or its Bgra8 twin for a sink that chooses it, cropped to the extent in bands.
internal static class CanvasDelivery
{
    private const int BandRows = 256;

    internal static readonly PixelFormat[] Formats = [PixelFormat.Rgba8, PixelFormat.Bgra8];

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
        if (output is IFormatChoosingSink chooser && chooser.ChooseFormat(format, Formats) == PixelFormat.Bgra8)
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
                ReadOnlySpan<byte> rows = canvas.AsSpan(((extent.Y + bandY) * stride) + left, ((count - 1) * stride) + rowBytes);
                PixelConverter.ConvertRows(PixelFormat.Rgba8, rows, stride, format, band, rowBytes, extent.Width, count);
                output.WriteRows(0, bandY, count, band.AsSpan(0, count * rowBytes), rowBytes);
            }
        }
        finally
        {
            CodecBuffers.Return(band);
        }
    }
}

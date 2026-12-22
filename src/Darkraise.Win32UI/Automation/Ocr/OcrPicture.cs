using System.Runtime.InteropServices;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Resampling;
using Darkraise.Win32UI.Automation.Screen;
using Darkraise.Win32UI.Automation.Types;

namespace Darkraise.Win32UI.Automation.Ocr;

/// <summary>
/// What an engine is given to read: a region of a picture, enlarged, with a margin around it in the colour of its first pixel.
/// </summary>
internal sealed class OcrPicture
{
    private const double MaxScale = 10;

    // The resampler multiplies and divides by a straight alpha, which every pixel here would pay for nothing.
    private static readonly PixelFormat Opaque = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Bgr);

    private readonly AutoRect _region;
    private readonly SizeI _size;
    private readonly SizeI _margin;

    private OcrPicture(uint[] pixels, AutoRect region, SizeI size, SizeI margin)
    {
        Pixels = pixels;
        (_region, _size, _margin) = (region, size, margin);
    }

    /// <summary>The pixels in 0xAARRGGBB, row after row.</summary>
    public uint[] Pixels { get; }

    public int Width => _size.Width + 2 * _margin.Width;

    public int Height => _size.Height + 2 * _margin.Height;

    /// <summary>Refuses what no engine can read.</summary>
    /// <exception cref="ArgumentOutOfRangeException">The scale is negative or above the largest one.</exception>
    /// <exception cref="AutomationException">The picture is empty.</exception>
    public static void Check(ImageData image, double scale)
    {
        ArgumentNullException.ThrowIfNull(image);
        if (!(scale is >= 0 and <= MaxScale))
            throw new ArgumentOutOfRangeException(nameof(scale), scale, $"The scale goes from 0 to {MaxScale}.");
        if (image.Pixels.Length == 0)
            throw new AutomationException("The picture is empty, so there is nothing to read.");
    }

    /// <summary>The size of <paramref name="region"/> at <paramref name="scale"/>, before the margin.</summary>
    public static SizeI SizeOf(AutoRect region, double scale) =>
        new(Math.Max(1, (int)Math.Round(region.Width * scale)), Math.Max(1, (int)Math.Round(region.Height * scale)));

    public static OcrPicture Create(
        ImageData image,
        AutoRect region,
        double scale,
        SizeI margin,
        CancellationToken cancellationToken
    )
    {
        var size = SizeOf(region, scale);
        var isWhole = region == new AutoRect(0, 0, image.Width, image.Height);
        if (isWhole && margin == default && size == new SizeI(image.Width, image.Height))
            return new OcrPicture(image.Pixels, region, size, margin);

        var width = size.Width + 2 * margin.Width;
        var pixels = new uint[width * (size.Height + 2 * margin.Height)];
        if (margin != default)
            Array.Fill(pixels, image.Pixels[region.Top * image.Width + region.Left]);

        using var source = Crop(image, region);
        using var resized = Resampler.Resize(source, size, cancellationToken: cancellationToken);
        for (var y = 0; y < size.Height; y++)
        {
            var row = pixels.AsSpan((y + margin.Height) * width + margin.Width, size.Width);
            resized.GetRow(0, y).CopyTo(MemoryMarshal.AsBytes(row));
        }
        return new OcrPicture(pixels, region, size, margin);
    }

    /// <summary>The brightness of each pixel, one byte each.</summary>
    public byte[] ToGray()
    {
        var gray = new byte[Pixels.Length];
        for (var i = 0; i < gray.Length; i++)
        {
            var pixel = Pixels[i];
            gray[i] = (byte)(((pixel >> 16 & 0xFF) * 77 + (pixel >> 8 & 0xFF) * 150 + (pixel & 0xFF) * 29) >> 8);
        }
        return gray;
    }

    /// <summary>A rectangle of this picture in pixels of the whole one, rounded outward.</summary>
    public AutoRect ToImage(double left, double top, double right, double bottom)
    {
        var scaleX = (double)_size.Width / _region.Width;
        var scaleY = (double)_size.Height / _region.Height;
        // The hundredth takes back what the division leaves behind a whole number.
        return new AutoRect(
            Math.Clamp(_region.Left + (int)Math.Floor((left - _margin.Width) / scaleX + 0.01), _region.Left, _region.Right),
            Math.Clamp(_region.Top + (int)Math.Floor((top - _margin.Height) / scaleY + 0.01), _region.Top, _region.Bottom),
            Math.Clamp(_region.Left + (int)Math.Ceiling((right - _margin.Width) / scaleX - 0.01), _region.Left, _region.Right),
            Math.Clamp(_region.Top + (int)Math.Ceiling((bottom - _margin.Height) / scaleY - 0.01), _region.Top, _region.Bottom)
        );
    }

    private static PixelBuffer Crop(ImageData image, AutoRect region)
    {
        var buffer = PixelBuffer.Allocate(region.Width, region.Height, Opaque);
        for (var y = 0; y < region.Height; y++)
        {
            var from = image.Pixels.AsSpan((region.Top + y) * image.Width + region.Left, region.Width);
            var to = MemoryMarshal.Cast<byte, uint>(buffer.GetRow(0, y));
            for (var x = 0; x < from.Length; x++)
                to[x] = from[x] | 0xFF00_0000;
        }
        return buffer;
    }
}

using Darkraise.Imaging.Pixels;

namespace Darkraise.Assets;

/// <summary>What every asset preview has in common.</summary>
public static class AssetPreview
{
    /// <summary>The format of every preview: 8-bit BGRA with premultiplied alpha, as a window draws it.</summary>
    public static PixelFormat Format { get; } = new(ColorModel.Rgb, SampleType.UInt8, AlphaMode.Premultiplied, ChannelOrder.Bgr);
}

namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Fluent builder for <see cref="ImageView"/>, the interactive image inspector. Covers the
/// construction-time display knobs only; pixels still arrive imperatively through
/// <see cref="ImageView.LoadFile"/>/<c>SetImage</c> on the built control, which report success.
/// </summary>
public class ImageViewBuilder : ViewBuilder<ImageView, ImageViewBuilder>
{
    /// <summary>Creates a builder for an empty image inspector.</summary>
    public ImageViewBuilder()
        : base(new ImageView()) { }

    /// <summary>Sets how the image is scaled and positioned within the box (the <c>object-fit</c> axis shared with <see cref="Image"/>).</summary>
    public ImageViewBuilder SizeMode(ImageSizeMode mode)
    {
        Control.SizeMode = mode;
        return this;
    }

    /// <summary>Snaps sampling to whole pixels so magnified images stay crisp instead of smoothed.</summary>
    public ImageViewBuilder PixelPerfect(bool pixelPerfect = true)
    {
        Control.PixelPerfect = pixelPerfect;
        return this;
    }

    /// <summary>Shows or hides the transparency checkerboard behind the image.</summary>
    public ImageViewBuilder ShowCheckerboard(bool show = true)
    {
        Control.ShowCheckerboard = show;
        return this;
    }

    /// <summary>Renders the alpha channel as greyscale instead of the composited image.</summary>
    public ImageViewBuilder AlphaOnly(bool alphaOnly = true)
    {
        Control.AlphaOnly = alphaOnly;
        return this;
    }
}

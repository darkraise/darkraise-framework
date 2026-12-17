namespace Darkraise.Win32UI.Builder;

using Darkraise.Imaging.Primitives;
using Darkraise.Win32UI.Controls;

/// <summary>Fluent builder for <see cref="ImageInspector"/>.</summary>
public class ImageInspectorBuilder : ViewBuilder<ImageInspector, ImageInspectorBuilder>
{
    public ImageInspectorBuilder()
        : base(new ImageInspector()) { }

    /// <summary>Sets what is drawn behind the image.</summary>
    public ImageInspectorBuilder Backdrop(ImageBackdrop backdrop)
    {
        Control.Backdrop = backdrop;
        return this;
    }

    /// <summary>Sets which channels are shown.</summary>
    public ImageInspectorBuilder Channel(ImageChannel channel)
    {
        Control.Channel = channel;
        return this;
    }

    /// <summary>Sets whether lines are drawn between the image's pixels at a high zoom.</summary>
    public ImageInspectorBuilder ShowPixelGrid(bool show = true)
    {
        Control.ShowPixelGrid = show;
        return this;
    }

    /// <summary>Sets the rectangles of the image, in its pixels, outlined and numbered over it.</summary>
    public ImageInspectorBuilder Regions(IReadOnlyList<RectI> regions)
    {
        Control.Regions = regions;
        return this;
    }

    /// <summary>Sets the pivots and nine-slice border lines drawn over the image, in its pixels.</summary>
    public ImageInspectorBuilder Guides(IReadOnlyList<RegionGuide> guides)
    {
        Control.Guides = guides;
        return this;
    }

    /// <summary>Sets whether the strip with the pixel under the pointer and the zoom is shown.</summary>
    public ImageInspectorBuilder ShowReadout(bool show = true)
    {
        Control.ShowReadout = show;
        return this;
    }

    /// <summary>Sets the text shown while there is no image.</summary>
    public ImageInspectorBuilder EmptyText(string text)
    {
        Control.EmptyText = text;
        return this;
    }

    /// <summary>Shows a still image of premultiplied BGRA8 pixels.</summary>
    public ImageInspectorBuilder Image(byte[] bgraPremultiplied, int width, int height)
    {
        Control.SetImage(bgraPremultiplied, width, height);
        return this;
    }
}

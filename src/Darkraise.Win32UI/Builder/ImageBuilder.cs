namespace Darkraise.Win32UI.Builder;

using Darkraise.Win32UI.Controls;
using Darkraise.Win32UI.Graphics;

/// <summary>Fluent builder for <see cref="Image"/>, the passive image display primitive.</summary>
public class ImageBuilder : ViewBuilder<Image, ImageBuilder>
{
    /// <summary>Creates a builder for an empty image display.</summary>
    public ImageBuilder()
        : base(new Image()) { }

    /// <summary>
    /// Displays a caller-owned <see cref="ImageSource"/> — the control draws it but never disposes it, so
    /// the same source can be shared across controls (see <see cref="Image.Source"/>).
    /// </summary>
    public ImageBuilder Source(ImageSource? source)
    {
        Control.Source = source;
        return this;
    }

    /// <summary>
    /// Decodes <paramref name="path"/> into a control-owned source the control disposes on teardown
    /// (see <see cref="Image.SourcePath"/>). Chain <see cref="MaxDecodeDimension"/> before this to change the cap.
    /// </summary>
    public ImageBuilder Source(string path)
    {
        Control.SourcePath = path;
        return this;
    }

    /// <summary>Sets how the image is scaled and positioned within the box (the <c>object-fit</c> axis).</summary>
    public ImageBuilder SizeMode(ImageSizeMode mode)
    {
        Control.SizeMode = mode;
        return this;
    }

    /// <summary>Sets the blit sampling quality (smooth <see cref="BitmapInterpolation.Linear"/> or crisp <see cref="BitmapInterpolation.NearestNeighbor"/>).</summary>
    public ImageBuilder Interpolation(BitmapInterpolation interpolation)
    {
        Control.Interpolation = interpolation;
        return this;
    }

    /// <summary>Sets the longest-side decode cap applied to a <see cref="Source(string)"/> path.</summary>
    public ImageBuilder MaxDecodeDimension(int max)
    {
        Control.MaxDecodeDimension = max;
        return this;
    }
}

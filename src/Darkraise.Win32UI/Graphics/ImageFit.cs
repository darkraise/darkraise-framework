namespace Darkraise.Win32UI.Graphics;

using Darkraise.Win32UI.Controls;

/// <summary>
/// Axis-aligned rectangle with floating-point coordinates — the sub-pixel-precision counterpart to
/// <see cref="Layout.Rectangle"/>, used wherever geometry needs fractional scale factors (image fit maths,
/// Direct2D draw calls) rather than whole layout pixels.
/// </summary>
public readonly record struct RectangleF(float X, float Y, float Width, float Height)
{
    /// <summary>Left edge — same as <see cref="X"/>.</summary>
    public float Left => X;

    /// <summary>Top edge — same as <see cref="Y"/>.</summary>
    public float Top => Y;

    /// <summary>Right edge: <see cref="X"/> + <see cref="Width"/>.</summary>
    public float Right => X + Width;

    /// <summary>Bottom edge: <see cref="Y"/> + <see cref="Height"/>.</summary>
    public float Bottom => Y + Height;

    /// <summary>A zero-sized rectangle at the origin, returned by <see cref="ImageFit.Compute"/> for degenerate inputs.</summary>
    public static RectangleF Empty => new(0, 0, 0, 0);
}

/// <summary>
/// Pure geometry: turns an <see cref="ImageSizeMode"/>, an image size, and a box size into a destination
/// rectangle (where to draw) and a source rectangle (what part of the image to sample). Every imaging
/// consumer — <c>Image</c>, <c>Avatar</c>, <c>ImageView</c>, the file-dialog preview pane — calls this one
/// helper instead of computing fit locally.
///
/// <para>Both rectangles are in the BOX's own local coordinate space (origin at the box's top-left, not the
/// screen or window); the caller offsets <see cref="RectangleF.X"/>/<see cref="RectangleF.Y"/> by the box's
/// actual position before drawing. <c>Dest</c> can have a negative X/Y or exceed the box's width/height for
/// <see cref="ImageSizeMode.FitWidth"/>, <see cref="ImageSizeMode.FitHeight"/>, and <see cref="ImageSizeMode.None"/>
/// — pair those modes with <see cref="BoxStyle.ClipContent"/> so the overflow does not paint over sibling
/// controls. <see cref="ImageSizeMode.Fill"/> instead crops <c>Src</c> so <c>Dest</c> always matches the box
/// exactly.</para>
///
/// <para>This is pure geometry — sampling quality is the independent <see cref="BitmapInterpolation"/> axis,
/// applied by the caller's own draw call (e.g. <see cref="IDrawingContext.DrawRetainedBitmap"/>).</para>
/// </summary>
public static class ImageFit
{
    /// <summary>
    /// Computes the destination and source rectangles for drawing an <paramref name="imageWidth"/> ×
    /// <paramref name="imageHeight"/> image into a <paramref name="boxWidth"/> × <paramref name="boxHeight"/>
    /// box under <paramref name="mode"/>. <c>Src</c> is the full image (<c>0, 0, imageWidth, imageHeight</c>)
    /// for every mode except <see cref="ImageSizeMode.Fill"/>, which crops it to the box's aspect ratio.
    ///
    /// <para>Degenerate contract: if any of the four dimensions is zero or negative, both rectangles are
    /// <see cref="RectangleF.Empty"/> regardless of <paramref name="mode"/> — there is nothing to draw.</para>
    /// </summary>
    public static (RectangleF Dest, RectangleF Src) Compute(
        ImageSizeMode mode,
        float imageWidth,
        float imageHeight,
        float boxWidth,
        float boxHeight
    )
    {
        if (imageWidth <= 0 || imageHeight <= 0 || boxWidth <= 0 || boxHeight <= 0)
            return (RectangleF.Empty, RectangleF.Empty);

        var fullSource = new RectangleF(0, 0, imageWidth, imageHeight);

        return mode switch
        {
            ImageSizeMode.Fill => ComputeFill(imageWidth, imageHeight, boxWidth, boxHeight),
            ImageSizeMode.Stretch => (new RectangleF(0, 0, boxWidth, boxHeight), fullSource),
            ImageSizeMode.FitWidth => ComputeFitWidth(imageWidth, imageHeight, boxWidth, boxHeight, fullSource),
            ImageSizeMode.FitHeight => ComputeFitHeight(imageWidth, imageHeight, boxWidth, boxHeight, fullSource),
            ImageSizeMode.None => ComputeNone(imageWidth, imageHeight, boxWidth, boxHeight, fullSource),
            ImageSizeMode.ScaleDown => ComputeContain(
                imageWidth,
                imageHeight,
                boxWidth,
                boxHeight,
                fullSource,
                allowUpscale: false
            ),
            _ => ComputeContain(imageWidth, imageHeight, boxWidth, boxHeight, fullSource, allowUpscale: true),
        };
    }

    // Shared by Fit and ScaleDown: scale to fit entirely inside the box, centred on both axes. ScaleDown
    // just clamps the scale to 1 so an image already smaller than the box is never enlarged.
    private static (RectangleF Dest, RectangleF Src) ComputeContain(
        float imageWidth,
        float imageHeight,
        float boxWidth,
        float boxHeight,
        RectangleF fullSource,
        bool allowUpscale
    )
    {
        float scale = MathF.Min(boxWidth / imageWidth, boxHeight / imageHeight);
        if (!allowUpscale)
            scale = MathF.Min(scale, 1f);
        float destWidth = imageWidth * scale;
        float destHeight = imageHeight * scale;
        var dest = new RectangleF((boxWidth - destWidth) / 2f, (boxHeight - destHeight) / 2f, destWidth, destHeight);
        return (dest, fullSource);
    }

    private static (RectangleF Dest, RectangleF Src) ComputeFill(
        float imageWidth,
        float imageHeight,
        float boxWidth,
        float boxHeight
    )
    {
        float scale = MathF.Max(boxWidth / imageWidth, boxHeight / imageHeight);
        float cropWidth = boxWidth / scale;
        float cropHeight = boxHeight / scale;
        var src = new RectangleF((imageWidth - cropWidth) / 2f, (imageHeight - cropHeight) / 2f, cropWidth, cropHeight);
        var dest = new RectangleF(0, 0, boxWidth, boxHeight);
        return (dest, src);
    }

    private static (RectangleF Dest, RectangleF Src) ComputeFitWidth(
        float imageWidth,
        float imageHeight,
        float boxWidth,
        float boxHeight,
        RectangleF fullSource
    )
    {
        float scale = boxWidth / imageWidth;
        float destHeight = imageHeight * scale;
        var dest = new RectangleF(0, (boxHeight - destHeight) / 2f, boxWidth, destHeight);
        return (dest, fullSource);
    }

    private static (RectangleF Dest, RectangleF Src) ComputeFitHeight(
        float imageWidth,
        float imageHeight,
        float boxWidth,
        float boxHeight,
        RectangleF fullSource
    )
    {
        float scale = boxHeight / imageHeight;
        float destWidth = imageWidth * scale;
        var dest = new RectangleF((boxWidth - destWidth) / 2f, 0, destWidth, boxHeight);
        return (dest, fullSource);
    }

    private static (RectangleF Dest, RectangleF Src) ComputeNone(
        float imageWidth,
        float imageHeight,
        float boxWidth,
        float boxHeight,
        RectangleF fullSource
    )
    {
        var dest = new RectangleF((boxWidth - imageWidth) / 2f, (boxHeight - imageHeight) / 2f, imageWidth, imageHeight);
        return (dest, fullSource);
    }
}

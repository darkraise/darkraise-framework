namespace Darkraise.Win32UI.Controls;

using Darkraise.Win32UI.Graphics;

/// <summary>
/// How a raster image is scaled and positioned within its box — the CSS <c>object-fit</c> equivalent.
/// Every imaging consumer (<c>Image</c>, <see cref="Avatar"/>'s image content, <see cref="ImageView"/>, the
/// file-dialog preview pane) computes its geometry through <see cref="ImageFit.Compute"/> rather than
/// re-deriving these rules locally. Sampling quality is the independent <see cref="BitmapInterpolation"/> axis.
/// </summary>
public enum ImageSizeMode
{
    /// <summary>
    /// Scale to fit entirely inside the box, preserving aspect ratio, without cropping (CSS
    /// <c>object-fit: contain</c>). The default — the destination never exceeds the box, but one axis may
    /// letterbox (leave empty space).
    /// </summary>
    Fit,

    /// <summary>
    /// Scale to cover the box, preserving aspect ratio, cropping whatever does not match the box's aspect
    /// ratio (CSS <c>object-fit: cover</c>). <see cref="ImageFit.Compute"/> crops the SOURCE rectangle to a
    /// centred sub-region of the image so the destination always matches the box exactly.
    ///
    /// <para>Because the crop lives in <c>Src</c>, drawing this mode needs a draw call that accepts a source
    /// sub-rectangle — <see cref="IDrawingContext.DrawRetainedBitmap"/> — not
    /// <see cref="IDrawingContext.DrawImageData(byte[], int, int, float, float, float, float, float)"/>, which has no source rectangle and always draws the whole
    /// buffer. A caller stuck on a full-source-only draw path can still render this mode by scaling the FULL
    /// image and letting it overflow the box (then clipping via <see cref="BoxStyle.ClipContent"/>): given
    /// this mode's own <c>(dest, src)</c> result, <c>scale = boxWidth / src.Width</c>, then
    /// <c>dest' = (-src.X * scale, -src.Y * scale, imageWidth * scale, imageHeight * scale)</c> drawn with the
    /// full image as source reproduces the identical crop geometrically.
    /// </para>
    /// </summary>
    Fill,

    /// <summary>Ignore aspect ratio and stretch the image to exactly fill the box (CSS <c>object-fit: fill</c>).</summary>
    Stretch,

    /// <summary>
    /// Match the box's width exactly, preserving aspect ratio; the height overflows or underflows the box.
    /// An overflowing height needs <see cref="BoxStyle.ClipContent"/> so it does not paint past the box.
    /// </summary>
    FitWidth,

    /// <summary>
    /// Match the box's height exactly, preserving aspect ratio; the width overflows or underflows the box.
    /// An overflowing width needs <see cref="BoxStyle.ClipContent"/> so it does not paint past the box.
    /// </summary>
    FitHeight,

    /// <summary>
    /// Render at the image's native pixel size, centred in the box, with no scaling (CSS
    /// <c>object-fit: none</c>). An image larger than the box overflows it and needs
    /// <see cref="BoxStyle.ClipContent"/> so it does not paint past the box.
    /// </summary>
    None,

    /// <summary>
    /// Behaves exactly like <see cref="Fit"/> but never upscales — an image already smaller than the box
    /// renders at its true size instead of being enlarged (CSS <c>object-fit: scale-down</c>). This is the
    /// file-dialog preview pane's semantic: a small icon must not be blown up.
    /// </summary>
    ScaleDown,
}

using System.Collections.Frozen;
using Darkraise.Graphics.Svg.Document;
using Darkraise.Graphics.Svg.Rendering;
using Darkraise.Graphics.Svg.Scene;
using Darkraise.Graphics.Svg.Text;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Svg;

namespace Darkraise.Graphics.Svg;

/// <summary>
/// Draws SVG documents on any system: SVG 1.1's static parts, with style sheets, filters, masks and text. It reads nothing
/// but the document and the fonts: a picture is drawn when the document holds it as a <c>data:</c> URL, and scripts and
/// animations do nothing.
/// </summary>
public sealed class SvgRasterizer : ISvgRasterizer
{
    private static readonly FrozenSet<string> Supported = [.. SvgNames.Elements, "title", "desc", "metadata"];

    private static readonly Lazy<SvgRasterizer> Shared = new(() => new SvgRasterizer());

    private readonly SvgOptions _options;
    private readonly SvgFontStore _fonts;

    /// <summary>Creates a rasterizer.</summary>
    /// <param name="options">What it draws with; null for the system's fonts and the default codecs and limits.</param>
    public SvgRasterizer(SvgOptions? options = null)
    {
        _options = options ?? new SvgOptions();
        _fonts = new SvgFontStore(_options.Fonts);
    }

    /// <summary>The rasterizer of a host that names none: the system's fonts, the default codecs and limits.</summary>
    public static SvgRasterizer Default => Shared.Value;

    /// <inheritdoc/>
    public IReadOnlySet<string> SupportedElements => Supported;

    /// <inheritdoc/>
    /// <exception cref="Darkraise.Imaging.ImageLimitExceededException">Drawing the document is past the options' limits.</exception>
    public PixelBuffer Rasterize(
        ReadOnlyMemory<byte> document,
        SvgDocumentInfo info,
        SvgRasterRequest request,
        CancellationToken cancellationToken = default
    )
    {
        ArgumentNullException.ThrowIfNull(info);
        request.Validate();
        using var work = new SvgWork(_options.Limits, cancellationToken);
        SvgTree tree = SvgTreeBuilder.Build(document, work);
        SvgGroup scene = SvgConverter.Convert(tree, new SizeD(info.Width, info.Height), _options, _fonts, work);
        RectD region = request.Region;
        Matrix3x2D place =
            Matrix3x2D.Scale(request.Width / region.Width, request.Height / region.Height)
            * Matrix3x2D.Translation(-region.X, -region.Y);
        PixelBuffer pixels = PixelBuffer.Allocate(request.Width, request.Height, SvgDocument.PixelFormat);
        try
        {
            new SvgRenderer(work, request.Width, request.Height).Draw(scene, place, pixels);
            return pixels;
        }
        catch
        {
            pixels.Dispose();
            throw;
        }
    }
}

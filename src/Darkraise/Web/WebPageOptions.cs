using Darkraise.Css;
using Darkraise.Imaging.Svg;
using Darkraise.Layout.Text;

namespace Darkraise.Web;

/// <summary>What a <see cref="WebPage"/> measures text with, where it reads files from, and the environment it shows in.</summary>
public sealed class WebPageOptions
{
    /// <summary>Gets the text measurer; used on the owner thread only.</summary>
    public required ITextMeasurer TextMeasurer { get; init; }

    /// <summary>Gets the line breaker. Defaults to <see cref="SimpleLineBreaker.Instance"/>.</summary>
    public ILineBreaker LineBreaker { get; init; } = SimpleLineBreaker.Instance;

    /// <summary>
    /// Gets the loader of the page's files. Defaults to one that reads local files and <c>data:</c> URIs and refuses
    /// network and device paths, files on network drives and links to them.
    /// </summary>
    public IResourceLoader ResourceLoader { get; init; } = LocalResourceLoader.Instance;

    /// <summary>
    /// Gets the environment: the viewport in CSS pixels, the colour scheme, reduced motion and whether the pointer can
    /// hover. Defaults to <see cref="CssMedia.Default"/>.
    /// </summary>
    public CssMedia Media { get; init; } = CssMedia.Default;

    /// <summary>
    /// Gets what draws SVG images and inline <c>svg</c> elements, after the page removes their external references.
    /// Defaults to null: SVG is laid out and drawn empty, and reported.
    /// </summary>
    public ISvgRasterizer? SvgRasterizer { get; init; }

    /// <summary>Gets the caps. Defaults to <see cref="WebLimits.Default"/>.</summary>
    public WebLimits Limits { get; init; } = WebLimits.Default;
}

using Darkraise.Layout;
using Darkraise.Layout.Painting;

namespace Darkraise.Web;

/// <summary>The caps a <see cref="WebPage"/> works under. Reaching one is never an exception: it is reported.</summary>
public sealed class WebLimits
{
    /// <summary>
    /// The deepest element laid out, the root element at depth 1: content deeper than this is not laid out. Fixed,
    /// because layout's recursion is sized for it.
    /// </summary>
    public const int MaxTreeDepth = LayoutLimits.MaxTreeDepth;

    /// <summary>
    /// The most pixels a radial or conic gradient is rasterized at; a larger one is rasterized smaller and scaled up.
    /// </summary>
    public const int MaxGradientPixels = GradientRasterizer.MaxPixels;

    private int _maxBoxLayouts = LayoutLimits.MaxBoxLayouts;
    private TimeSpan _layoutTimeout = TimeSpan.FromSeconds(2);
    private int _maxResourceBytes = 256 * 1024 * 1024;

    /// <summary>The default caps.</summary>
    public static WebLimits Default { get; } = new();

    /// <summary>
    /// Gets the box layouts one pass may make before flex and grid layout stop measuring their items (nested
    /// containers measure their items before placing them). Defaults to 500,000.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxBoxLayouts
    {
        get => _maxBoxLayouts;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxBoxLayouts = value;
        }
    }

    /// <summary>
    /// Gets the longest a restyle and layout pass may take: a pass that takes longer is shown, and the page stops
    /// updating. Defaults to 2 seconds.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set to zero or less.</exception>
    public TimeSpan LayoutTimeout
    {
        get => _layoutTimeout;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(value, TimeSpan.Zero);
            _layoutTimeout = value;
        }
    }

    /// <summary>
    /// Gets the most bytes read for one file or <c>data:</c> URI, the page itself included. Defaults to 256 MiB.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set below 1.</exception>
    public int MaxResourceBytes
    {
        get => _maxResourceBytes;
        init
        {
            ArgumentOutOfRangeException.ThrowIfLessThan(value, 1);
            _maxResourceBytes = value;
        }
    }
}

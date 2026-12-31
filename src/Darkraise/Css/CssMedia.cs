namespace Darkraise.Css;

/// <summary>The colour scheme a page is shown in, as <c>prefers-color-scheme</c> reports it.</summary>
public enum CssColorScheme
{
    /// <summary>A light scheme: dark text on a light canvas.</summary>
    Light,

    /// <summary>A dark scheme: light text on a dark canvas.</summary>
    Dark,
}

/// <summary>
/// The environment styles are computed in: the viewport in CSS pixels, the device pixels per CSS pixel and the user's
/// preferences, as media queries, viewport units and border widths read them.
/// </summary>
public sealed class CssMedia
{
    private readonly double _viewportWidth = 1280;
    private readonly double _viewportHeight = 800;
    private readonly double _devicePixelRatio = 1;

    /// <summary>The default environment: a 1280x800 viewport, light, motion allowed, a mouse.</summary>
    public static CssMedia Default { get; } = new();

    /// <summary>Gets the viewport's width in CSS pixels. Defaults to 1280.</summary>
    /// <exception cref="ArgumentOutOfRangeException">When set to a value that is not positive and finite.</exception>
    public double ViewportWidth
    {
        get => _viewportWidth;
        init => _viewportWidth = Positive(value);
    }

    /// <summary>Gets the viewport's height in CSS pixels. Defaults to 800.</summary>
    /// <exception cref="ArgumentOutOfRangeException">When set to a value that is not positive and finite.</exception>
    public double ViewportHeight
    {
        get => _viewportHeight;
        init => _viewportHeight = Positive(value);
    }

    /// <summary>
    /// Gets how many device pixels a CSS pixel is wide: the <c>resolution</c> media feature reads it, and the widths of
    /// borders and outlines are rounded down to whole device pixels, to one at the least. Defaults to 1. A page of the
    /// web runtime sets it from its zoom and its view's device scale.
    /// </summary>
    /// <exception cref="ArgumentOutOfRangeException">When set to a value that is not positive and finite.</exception>
    public double DevicePixelRatio
    {
        get => _devicePixelRatio;
        init => _devicePixelRatio = Positive(value);
    }

    // How much of DevicePixelRatio is the page's zoom; the rest is the display's scale.
    internal double Zoom { get; init; } = 1;

    /// <summary>Gets the preferred colour scheme. Defaults to <see cref="CssColorScheme.Light"/>.</summary>
    public CssColorScheme ColorScheme { get; init; }

    /// <summary>
    /// Gets whether the document is laid out on pages: <c>@media print</c> and <c>@page</c> apply, and rules for screens do not.
    /// </summary>
    public bool IsPrint { get; init; }

    /// <summary>Gets whether the user asks for reduced motion (<c>prefers-reduced-motion: reduce</c>).</summary>
    public bool PrefersReducedMotion { get; init; }

    /// <summary>
    /// Gets whether the primary pointer can hover and is fine (<c>hover: hover</c>, <c>pointer: fine</c>), as a mouse.
    /// Defaults to true.
    /// </summary>
    public bool CanHover { get; init; } = true;

    private static double Positive(double value)
    {
        if (!double.IsFinite(value) || value <= 0)
            throw new ArgumentOutOfRangeException(nameof(value), value, "The value must be positive and finite.");
        return value;
    }
}

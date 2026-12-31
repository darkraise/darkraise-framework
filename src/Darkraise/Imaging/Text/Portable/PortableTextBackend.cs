using System.Collections.Concurrent;
using Darkraise.Imaging.Primitives;
using Darkraise.Text.FontCollections;
using Darkraise.Text.Shaping;

namespace Darkraise.Imaging.Text.Portable;

/// <summary>
/// Text layout and drawing that need no operating system, with the rules of the DirectWrite backend: point text is aligned at
/// its anchor, a set line height puts the baseline at 80% of the line, and tracking and baseline shifts are not applied. A
/// run's own colour is.
/// </summary>
public sealed class PortableTextBackend : ITextBackend
{
    // Fonts kept ready for the next layout.
    private const int MaxKept = 64;

    private readonly Func<FontCollection> _fonts;
    private readonly ConcurrentDictionary<FontMatch, ShapingFont> _ready = [];

    /// <summary>Creates a backend.</summary>
    /// <param name="fonts">The fonts to set text in, or null for the system's, which are looked for when first needed.</param>
    public PortableTextBackend(FontCollection? fonts = null) =>
        _fonts = fonts is null ? () => FontCollection.System : () => fonts;

    /// <inheritdoc/>
    /// <exception cref="TextBackendUnavailableException">There is no font at all.</exception>
    /// <exception cref="ArgumentException">A size is not a positive finite number.</exception>
    public ITextLayout CreateLayout(TextContent content, double ppi)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new PortableTextLayout(content, ppi, _fonts(), Ready);
    }

    private ShapingFont Ready(FontMatch match)
    {
        if (_ready.TryGetValue(match, out ShapingFont? font))
            return font;
        if (_ready.Count >= MaxKept)
            _ready.Clear();
        return _ready.GetOrAdd(match, ShapingFont.Create(match.Load()));
    }
}

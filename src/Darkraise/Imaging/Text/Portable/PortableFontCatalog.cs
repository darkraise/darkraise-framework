using System.Collections.Immutable;
using Darkraise.Text.FontCollections;

namespace Darkraise.Imaging.Text.Portable;

/// <summary>The fonts of a <see cref="FontCollection"/> as the engine's font list.</summary>
public sealed class PortableFontCatalog : IFontCatalog
{
    private const int WeightStep = 50;

    private readonly Func<FontCollection> _fonts;

    /// <summary>Creates a catalog.</summary>
    /// <param name="fonts">The fonts, or null for the system's, which are looked for when first needed.</param>
    public PortableFontCatalog(FontCollection? fonts = null) =>
        _fonts = fonts is null ? () => FontCollection.System : () => fonts;

    /// <inheritdoc/>
    /// <exception cref="TextBackendUnavailableException">There is no font at all.</exception>
    public FontResolution Resolve(string family, FontWeight weight, FontStyle style)
    {
        ArgumentNullException.ThrowIfNull(family);
        FontMatch match = Match(_fonts(), family, weight, style);
        return new FontResolution(match.Font.Family, match.IsSubstitute);
    }

    /// <inheritdoc/>
    public Task<ImmutableArray<FontFamilyInfo>> GetFamiliesAsync(CancellationToken cancellationToken) =>
        Task.Run(() => _fonts().Families.Select(family => new FontFamilyInfo(family)).ToImmutableArray(), cancellationToken);

    // A document may ask for any number of weights, and each of a variable font is an instance to keep.
    internal static FontRequest Request(FontWeight weight, FontStyle style)
    {
        int nearest = (weight.Value + (WeightStep / 2)) / WeightStep * WeightStep;
        return new(weight.Value == 0 ? 400 : Math.Clamp(nearest, WeightStep, 1000), 5, style != FontStyle.Normal);
    }

    internal static FontMatch Match(FontCollection fonts, string family, FontWeight weight, FontStyle style) =>
        fonts.Match(family, Request(weight, style))
        ?? throw new TextBackendUnavailableException("Text needs a font, and none is installed or given.");
}

namespace Darkraise.Text.Fonts;

/// <summary>A location the designer of a variable font gave a name, such as Condensed Bold.</summary>
public sealed record FontNamedInstance
{
    internal FontNamedInstance() { }

    /// <summary>The id of the style's name, for <see cref="FontNames.GetName"/>.</summary>
    public required int SubfamilyNameId { get; init; }

    /// <summary>The id of the PostScript name, for <see cref="FontNames.GetName"/>, or null when the font gives none.</summary>
    public required int? PostScriptNameId { get; init; }

    /// <summary>The location, one value for each of the face's axes, for <see cref="FontFace.CreateInstance"/>.</summary>
    public required IReadOnlyList<FontVariation> Variations { get; init; }
}

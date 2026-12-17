namespace Darkraise.Text.Fonts;

/// <summary>An axis a variable font can be varied along, such as its weight.</summary>
public sealed record FontAxis
{
    internal FontAxis() { }

    /// <summary>The four-character tag, such as <c>wght</c> for the weight or <c>wdth</c> for the width.</summary>
    public required string Tag { get; init; }

    /// <summary>The smallest value.</summary>
    public required float Minimum { get; init; }

    /// <summary>The value the font is designed at.</summary>
    public required float Default { get; init; }

    /// <summary>The largest value.</summary>
    public required float Maximum { get; init; }

    /// <summary>The id of the axis's name, for <see cref="FontNames.GetName"/>.</summary>
    public required int NameId { get; init; }

    /// <summary>Whether the font asks for the axis to be left out of a user interface.</summary>
    public required bool IsHidden { get; init; }
}

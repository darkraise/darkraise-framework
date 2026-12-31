using Darkraise.Models.Comparing;

namespace Darkraise.Dlender;

/// <summary>What of a model is measured and drawn besides its outlines.</summary>
internal sealed record Wanted
{
    /// <summary>The name of the part that is measured alone, or null for the whole figure.</summary>
    public string? Part { get; init; }

    /// <summary>
    /// Whether every node is taken apart into the pieces that hang together before parts are told from each other: a
    /// model from elsewhere may be one mesh. In a figure of a parts file a part is a node already.
    /// </summary>
    public bool IsTakenApart { get; init; }

    /// <summary>Why the colours are not to be measured, or null.</summary>
    public string? NoColours { get; init; }

    /// <summary>Where the face is, or null.</summary>
    public FaceBox? Face { get; init; }

    /// <summary>What gives <see cref="Face"/>: an option or a key of the file.</summary>
    public required string FaceFrom { get; init; }

    /// <summary>Why no place is given for the face; told when there is none.</summary>
    public required string NoFace { get; init; }

    /// <summary>Why the model has no clip to look at; told when it has none.</summary>
    public required string NoMotion { get; init; }

    /// <summary>The length of a dot of the pictures, or of the parts file, in metres.</summary>
    public required double MetresPerDot { get; init; }

    public required Zooms Zooms { get; init; }
}

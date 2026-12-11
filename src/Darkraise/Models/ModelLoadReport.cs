namespace Darkraise.Models;

/// <summary>What a reader skipped or ignored while loading a model, and why.</summary>
/// <param name="Notes">One note per skipped thing, in the order met.</param>
public sealed record ModelLoadReport(IReadOnlyList<ModelLoadNote> Notes)
{
    /// <summary>A report with no notes.</summary>
    public static ModelLoadReport Empty { get; } = new([]);
}

/// <summary>One skipped or ignored part of a model.</summary>
/// <param name="Kind">What was skipped.</param>
/// <param name="Message">Which part, and why.</param>
public sealed record ModelLoadNote(ModelLoadNoteKind Kind, string Message);

/// <summary>What a load note is about.</summary>
public enum ModelLoadNoteKind
{
    /// <summary>An optional extension the reader does not support; the model loads without it.</summary>
    IgnoredExtension,

    /// <summary>A primitive that is not made of triangles (points or lines), left out.</summary>
    SkippedPrimitive,

    /// <summary>Skins, or a skin's part, that the reader does not load; the model renders in its bind pose.</summary>
    SkippedSkin,

    /// <summary>Animation clips, or a clip's channels, that the reader does not load.</summary>
    SkippedAnimation,

    /// <summary>A vertex attribute past what the reader keeps, such as a ninth texture coordinate set.</summary>
    SkippedAttribute,

    /// <summary>Morph targets; the model renders undeformed.</summary>
    SkippedMorphTargets,

    /// <summary>Cameras, which are not loaded.</summary>
    SkippedCamera,

    /// <summary>An external file that could not be found or read.</summary>
    MissingFile,

    /// <summary>An image that is neither PNG nor JPEG; it is kept but may not decode.</summary>
    UnsupportedImage,

    /// <summary>An image the renderer could not decode; the materials using it are drawn without it.</summary>
    UndecodableImage,

    /// <summary>Vertices with more than four joint influences, reduced to their strongest four.</summary>
    ReducedInfluences,

    /// <summary>A material's texture that the metallic-roughness material has no slot for, such as a roughness map.</summary>
    SkippedTexture,

    /// <summary>A material an engine project gives the model that could not be found, read or wholly applied.</summary>
    UnresolvedMaterial,
}

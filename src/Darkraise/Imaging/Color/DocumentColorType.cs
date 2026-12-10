namespace Darkraise.Imaging.Color;

/// <summary>The colour model of a document.</summary>
public enum DocumentColorType : byte
{
    /// <summary>Red, green and blue channels.</summary>
    Rgb,

    /// <summary>One gray channel.</summary>
    Gray,
} // Gray reserved until FR-COLR-05 (doc 03)

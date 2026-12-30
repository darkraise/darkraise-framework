using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Formats;

/// <summary>What becomes of the metadata of a picture on an export.</summary>
public enum MetadataPolicy
{
    /// <summary>All of it is kept.</summary>
    Preserve,

    /// <summary>None of it is kept.</summary>
    StripAll,

    /// <summary>Everything but the place is kept.</summary>
    StripLocation,

    /// <summary>Only the copyright and the author are kept.</summary>
    CopyrightOnly,
}

/// <summary>What a save did.</summary>
/// <param name="BytesWritten">The length of the file.</param>
/// <param name="TilesWritten">The number of tiles that were written.</param>
/// <param name="WasIncremental">Whether only the changes were written.</param>
public readonly record struct SaveResult(long BytesWritten, int TilesWritten, bool WasIncremental);

/// <summary>An opened document, and what was lost on the way.</summary>
public sealed class OpenResult
{
    /// <summary>The document.</summary>
    public required Document Document { get; init; }

    /// <summary>What the file holds and the document does not.</summary>
    public ImmutableArray<ImportWarning> Warnings { get; init; } = [];
}

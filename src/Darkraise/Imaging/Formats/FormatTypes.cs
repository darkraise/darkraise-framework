using System.Collections.Immutable;
using Darkraise.Imaging;
using Darkraise.Imaging.Documents;

namespace Darkraise.Imaging.Formats;

public enum MetadataPolicy
{
    Preserve,
    StripAll,
    StripLocation,
    CopyrightOnly,
}

public readonly record struct SaveResult(long BytesWritten, int TilesWritten, bool WasIncremental);

public sealed class OpenResult
{
    public required Document Document { get; init; }
    public ImmutableArray<ImportWarning> Warnings { get; init; } = [];
}

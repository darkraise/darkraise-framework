using Darkraise.IO;

namespace Darkraise.Documents.Office;

/// <summary>The limits under which Office files are read. A file that is over one throws a <c>LimitExceededException</c>.</summary>
public sealed class OfficeOptions
{
    /// <summary>The settings a call without any uses.</summary>
    public static OfficeOptions Default { get; } = new();

    /// <summary>The most parts a file may have. 100,000 by default.</summary>
    public int MaxParts { get; init; } = 100_000;

    /// <summary>The most bytes one part may have when it is unpacked. 1 GiB by default.</summary>
    public long MaxPartBytes { get; init; } = 1L << 30;

    /// <summary>The most bytes that all parts may have together when they are unpacked. 2 GiB by default.</summary>
    public long MaxTotalBytes { get; init; } = 1L << 31;

    /// <summary>
    /// The most items that are kept in memory: paragraphs, pieces of text, cells and shapes. Ten million by default. The rows
    /// that a sheet gives one by one do not count.
    /// </summary>
    public int MaxItems { get; init; } = 10_000_000;
}

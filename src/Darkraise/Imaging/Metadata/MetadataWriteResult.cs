namespace Darkraise.Imaging.Metadata;

/// <summary>What a metadata rewrite wrote.</summary>
public sealed record MetadataWriteResult
{
    /// <summary>The kinds of block the output holds a new block for; every other block was copied or removed.</summary>
    public MetadataKinds BlocksWritten { get; init; }

    /// <summary>The kinds whose typed edits were written to another kind of block, because the container cannot hold them.</summary>
    public MetadataKinds BlocksMapped { get; init; }

    /// <summary>The typed properties no block of the container could hold, which were not written.</summary>
    public IReadOnlyList<string> UnplacedProperties { get; init; } = [];

    /// <summary>What happened to the EXIF maker note, when an EXIF block holding one was written.</summary>
    public MakerNoteOutcome? MakerNote { get; init; }

    /// <summary>
    /// The kinds of block that did not parse and were replaced because <see cref="MetadataWriteOptions.ReplaceUnreadableBlocks"/>
    /// was set.
    /// </summary>
    public MetadataKinds ReplacedBlocks { get; init; }

    /// <summary>The warnings of the source's read, then those of the write.</summary>
    public IReadOnlyList<MetadataWarning> Warnings { get; init; } = [];
}

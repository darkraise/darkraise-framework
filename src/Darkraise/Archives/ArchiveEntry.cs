namespace Darkraise.Archives;

/// <summary>The format of an archive.</summary>
public enum ArchiveFormat
{
    /// <summary>ZIP, with or without ZIP64.</summary>
    Zip,

    /// <summary>7z.</summary>
    SevenZip,

    /// <summary>RAR as versions 2.9 to 4 write it.</summary>
    Rar4,

    /// <summary>RAR as version 5 and later write it.</summary>
    Rar5,

    /// <summary>tar in any of its forms, not packed.</summary>
    Tar,
}

/// <summary>What an entry of an archive is.</summary>
public enum ArchiveEntryKind
{
    /// <summary>A file.</summary>
    File,

    /// <summary>A folder.</summary>
    Folder,

    /// <summary>A link, whose <see cref="ArchiveEntry.LinkTarget"/> says where to, when the format tells it.</summary>
    Link,

    /// <summary>A device, a pipe or anything else that has no content here.</summary>
    Other,
}

/// <summary>A file or folder in an archive.</summary>
public sealed record ArchiveEntry
{
    internal ArchiveEntry(int index, string storedPath)
    {
        Index = index;
        StoredPath = storedPath;
        Path = ArchivePath.Clean(storedPath);
    }

    /// <summary>
    /// The path with <c>/</c> between its parts. A root, a drive and parts that lead upwards are left out, so that it
    /// stays inside a folder it is joined to.
    /// </summary>
    public string Path { get; }

    /// <summary>The path as the archive has it. It may lead anywhere: never use it as the path of a file.</summary>
    public string StoredPath { get; }

    /// <summary>What it is.</summary>
    public ArchiveEntryKind Kind { get; internal init; }

    /// <summary>How many bytes it has; null when the archive does not say.</summary>
    public long? Length { get; internal init; }

    /// <summary>When it was last changed. A time without a zone is taken as the one of this computer.</summary>
    public DateTimeOffset? Modified { get; internal init; }

    /// <summary>Whether a password is needed to read it.</summary>
    public bool IsEncrypted { get; internal init; }

    /// <summary>Where a link leads, when the list of the archive tells. As hostile as <see cref="StoredPath"/>.</summary>
    public string? LinkTarget { get; internal init; }

    internal int Index { get; }
}

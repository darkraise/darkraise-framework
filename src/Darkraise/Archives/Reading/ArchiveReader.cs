namespace Darkraise.Archives.Reading;

/// <summary>What reads an archive of one format.</summary>
internal abstract class ArchiveReader : IDisposable
{
    internal abstract ArchiveFormat Format { get; }

    internal IReadOnlyList<ArchiveEntry> Entries { get; private protected init; } = [];

    internal virtual bool IsSolid => false;

    internal virtual string? Comment => null;

    /// <summary>Opens the content of an entry; the one that was opened before is not read any more.</summary>
    internal abstract OpenedEntry Open(ArchiveEntry entry);

    public virtual void Dispose() { }
}

/// <summary>The content of an entry, and what it has to be.</summary>
/// <param name="Content">The bytes.</param>
/// <param name="Length">How many they are; null when only their end tells.</param>
/// <param name="Checksum">What they add up to; null when the archive does not say.</param>
/// <param name="IsEncrypted">Whether a wrong password may be the cause of a difference.</param>
internal readonly record struct OpenedEntry(Stream Content, long? Length, Checksum? Checksum, bool IsEncrypted = false);

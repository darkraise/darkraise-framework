using Darkraise.Imaging;

namespace Darkraise.Archives.Reading;

/// <summary>What reads an archive of one format.</summary>
internal abstract class ArchiveReader : IDisposable
{
    internal abstract ArchiveFormat Format { get; }

    internal IReadOnlyList<ArchiveEntry> Entries { get; private protected init; } = [];

    internal virtual bool IsSolid => false;

    internal virtual string? Comment => null;

    /// <summary>Opens the content of an entry; the one that was opened before is not read any more.</summary>
    internal abstract OpenedEntry Open(ArchiveEntry entry, CancellationToken cancellationToken);

    public virtual void Dispose() { }

    /// <summary>Reads over bytes, or over all that are left.</summary>
    /// <param name="stream">The stream; null for none.</param>
    /// <param name="count">How many bytes.</param>
    /// <param name="left">How many bytes may still be decoded for the entry that is opened.</param>
    /// <param name="cancellationToken">Ends the work.</param>
    private protected static void Skip(Stream? stream, long count, ref long left, CancellationToken cancellationToken)
    {
        if (stream is null)
            return;
        byte[] buffer = new byte[1 << 15];
        for (int read; count > 0; count -= read)
        {
            cancellationToken.ThrowIfCancellationRequested();
            read = stream.Read(buffer, 0, (int)Math.Min(count, buffer.Length));
            if (read == 0)
                return;
            left -= read;
            if (left < 0)
                throw new ImageLimitExceededException("Too many bytes would have to be decoded to reach the entry.");
        }
    }
}

/// <summary>The content of an entry, and what it has to be.</summary>
/// <param name="Content">The bytes.</param>
/// <param name="Length">How many they are; null when only their end tells.</param>
/// <param name="Checksum">What they add up to; null when the archive does not say.</param>
/// <param name="IsEncrypted">Whether a wrong password may be the cause of a difference.</param>
/// <param name="IsShared">Whether the entries behind it are read from the same stream, which then does not end with it.</param>
internal readonly record struct OpenedEntry(
    Stream Content,
    long? Length,
    Checksum? Checksum,
    bool IsEncrypted = false,
    bool IsShared = false
);

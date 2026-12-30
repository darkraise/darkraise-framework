using Darkraise.IO;

namespace Darkraise.Archives.Rar;

/// <summary>What a RAR archive says of an entry.</summary>
internal sealed class RarFile
{
    internal required string Path { get; init; }

    internal required ArchiveEntryKind Kind { get; init; }

    /// <summary>Null when the archive does not know it, as it is when it was made from a pipe.</summary>
    internal required long? Length { get; init; }

    /// <summary>0 when the data is not packed.</summary>
    internal required int Method { get; init; }

    /// <summary>Whether it goes on with the dictionary of the packed file before it.</summary>
    internal required bool IsSolid { get; init; }

    internal required long Dictionary { get; init; }

    internal required bool IsEncrypted { get; init; }

    /// <summary>Why it cannot be read; null when it can.</summary>
    internal string? Refusal { get; init; }

    internal DateTimeOffset? Modified { get; init; }

    internal string? LinkTarget { get; init; }

    internal uint? Crc { get; set; }

    internal byte[]? Digest { get; set; }

    /// <summary>Its data, which lies in several volumes when it did not fit into one.</summary>
    internal List<(IByteSource Source, long At, long Length)> Parts { get; } = [];

    /// <summary>Whether the volume with the next part is missing.</summary>
    internal bool IsCut { get; set; }
}

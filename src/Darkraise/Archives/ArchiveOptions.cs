using System.Text;

namespace Darkraise.Archives;

/// <summary>How an archive is read, and what a hostile one may cost.</summary>
public sealed record ArchiveOptions
{
    /// <summary>The password of a 7z archive. Encrypted ZIP and RAR archives are not read.</summary>
    public string? Password { get; init; }

    /// <summary>
    /// The encoding of names that are not UTF-8 and do not say so, as old ZIP and tar files have them; code page 437 when
    /// it is null.
    /// </summary>
    public Encoding? NameEncoding { get; init; }

    /// <summary>The most entries an archive may have.</summary>
    public int MaxEntries { get; init; } = 200_000;

    /// <summary>The most memory for the list of the entries, which may itself be packed.</summary>
    public int MaxHeaderBytes { get; init; } = 64 << 20;

    /// <summary>
    /// The most memory for the dictionaries of the decoders of one entry, which the archive says. The largest settings of
    /// 7-Zip and RAR need more.
    /// </summary>
    public long MaxDictionaryBytes { get; init; } = 320L << 20;

    /// <summary>
    /// The most bytes that are decoded to read one entry. In a solid archive those before it count too.
    /// </summary>
    public long MaxExpandedBytes { get; init; } = 16L << 30;

    /// <summary>Whether headers with wrong checksums are read, so that a changed one can be tried.</summary>
    internal bool IgnoresHeaderChecksums { get; init; }
}

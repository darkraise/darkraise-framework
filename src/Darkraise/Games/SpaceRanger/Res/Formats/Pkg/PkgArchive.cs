using System;

namespace Darkraise.Games.SpaceRanger.Res.Formats.Pkg;

/// <summary>
/// A loaded PKG archive: the parsed directory tree (<see cref="Root"/>) plus a random-access
/// byte source the reader/extractor pull payloads from. Archives opened from a file stream their
/// bytes on demand and hold only an open handle; archives built in memory carry the full byte
/// array (exposed via <see cref="RawBytes"/>).
///
/// Dispose the archive to release the underlying file handle. <see cref="PkgWriter.Write"/> emits
/// the bytes verbatim, achieving byte-identical round-trip for unmodified archives.
/// </summary>
public sealed class PkgArchive : IDisposable
{
    internal IPkgByteSource Source { get; }

    public PkgDirectory Root { get; }

    /// <summary>Total size of the archive in bytes.</summary>
    public long Length => Source.Length;

    internal PkgArchive(IPkgByteSource source, PkgDirectory root)
    {
        Source = source;
        Root = root;
    }

    /// <summary>
    /// The entire archive as a byte array. Available only for in-memory archives (those built or
    /// packed via <see cref="PkgBuilder"/>); archives opened from a file are streamed and throw,
    /// since materializing them would defeat the low-memory open path. To re-serialize an opened
    /// archive use <see cref="PkgWriter.Write"/>; to read a single entry use <see cref="PkgEntryExtractor.Extract"/>.
    /// </summary>
    public byte[] RawBytes =>
        Source.TryGetArray()
        ?? throw new InvalidOperationException(
            "RawBytes is only available for in-memory archives. This archive was opened from a file "
                + "and is streamed on demand; use PkgWriter.Write or PkgEntryExtractor.Extract instead."
        );

    public void Dispose() => Source.Dispose();
}

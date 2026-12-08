namespace Darkraise.Assets;

/// <summary>One file of a catalogue.</summary>
/// <param name="Path">The file's full path.</param>
/// <param name="RelativePath">The path below the catalogue's root, with <c>/</c> between its parts.</param>
/// <param name="Kind">What the file is.</param>
/// <param name="Length">The file's size in bytes when it was scanned.</param>
/// <param name="LastWriteTimeUtc">The file's modification time when it was scanned.</param>
public sealed record AssetEntry(string Path, string RelativePath, AssetKind Kind, long Length, DateTime LastWriteTimeUtc);

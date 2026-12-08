namespace Darkraise.Assets;

/// <summary>One file of a catalogue.</summary>
/// <param name="Path">The file's full path.</param>
/// <param name="RelativePath">The path below the catalogue's root, with <c>/</c> between its parts.</param>
/// <param name="Kind">What the file is.</param>
/// <param name="Length">The file's size in bytes when it was scanned.</param>
/// <param name="LastWriteTimeUtc">The file's modification time when it was scanned.</param>
public sealed record AssetEntry(string Path, string RelativePath, AssetKind Kind, long Length, DateTime LastWriteTimeUtc)
{
    /// <summary>An image's width in pixels; 0 for any other kind and for an image whose header cannot be read.</summary>
    public int Width { get; init; }

    /// <summary>An image's height in pixels; 0 for any other kind and for an image whose header cannot be read.</summary>
    public int Height { get; init; }
}

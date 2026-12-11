using Darkraise.IO;

namespace Darkraise.Imaging.Codecs.Ico;

/// <summary>
/// The images an icon or cursor file lists, in file order, each with the frame that decodes it. A frame's size is
/// its entry's, so this is how a caller learns the size of a frame past the first without decoding it.
/// </summary>
public sealed class IconDirectory
{
    private IconDirectory(bool isCursor, IReadOnlyList<IconEntry> entries)
    {
        IsCursor = isCursor;
        Entries = entries;
    }

    /// <summary>Whether the file is a cursor (<c>.cur</c>) and not an icon (<c>.ico</c>).</summary>
    public bool IsCursor { get; }

    /// <summary>The file's directory entries, in file order; a dropped entry has <see cref="IconEntry.Frame"/> -1.</summary>
    public IReadOnlyList<IconEntry> Entries { get; }

    /// <summary>Reads the directory of an icon or cursor file and the first bytes of each image, never its pixels.</summary>
    /// <param name="source">The icon or cursor file.</param>
    /// <param name="limits">The limits to enforce.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <exception cref="MalformedFileException">
    /// The file is not an icon or cursor, its directory is cut, or no image in it can be read.
    /// </exception>
    /// <exception cref="ImageLimitExceededException">The image count or an image's size passes a limit.</exception>
    public static IconDirectory Read(IByteSource source, DecodeLimits limits, CancellationToken cancellationToken)
    {
        IconFile file = IconFile.Read(source, limits, cancellationToken);
        var entries = new IconEntry[file.Images.Count];
        for (int i = 0; i < entries.Length; i++)
            entries[i] = file.Images[i].Entry;
        return new IconDirectory(file.IsCursor, entries);
    }
}

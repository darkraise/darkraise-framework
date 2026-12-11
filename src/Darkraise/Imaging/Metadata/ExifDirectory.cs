namespace Darkraise.Imaging.Metadata;

/// <summary>One directory (IFD) of an EXIF block: its entries in stored order.</summary>
public sealed class ExifDirectory
{
    internal static readonly ExifDirectory Empty = new([]);

    internal ExifDirectory(IReadOnlyList<ExifEntry> entries)
    {
        Entries = ReadOnlyViews.Of(entries);
    }

    /// <summary>The directory's entries, in the order they were stored.</summary>
    public IReadOnlyList<ExifEntry> Entries { get; }

    /// <summary>Returns the entry with <paramref name="tag"/>, or <see langword="null"/> when there is none.</summary>
    /// <param name="tag">The tag number, such as one of <see cref="ExifTags"/>.</param>
    /// <returns>The first entry with the tag, or <see langword="null"/>.</returns>
    public ExifEntry? Find(ushort tag)
    {
        foreach (var entry in Entries)
        {
            if (entry.Tag == tag)
            {
                return entry;
            }
        }

        return null;
    }

    // Replaces the entry with the same tag in place, or inserts the entry before the first larger tag, keeping a
    // sorted directory sorted.
    internal ExifDirectory With(ExifEntry entry)
    {
        var entries = new List<ExifEntry>(Entries.Count + 1);
        bool placed = false;
        foreach (var existing in Entries)
        {
            if (!placed && existing.Tag == entry.Tag)
            {
                entries.Add(entry);
                placed = true;
            }
            else if (!placed && existing.Tag > entry.Tag)
            {
                entries.Add(entry);
                entries.Add(existing);
                placed = true;
            }
            else if (existing.Tag != entry.Tag)
            {
                entries.Add(existing);
            }
        }

        if (!placed)
        {
            entries.Add(entry);
        }

        return new ExifDirectory(entries);
    }

    internal ExifDirectory Without(ushort tag)
    {
        if (Find(tag) is null)
        {
            return this;
        }

        var entries = new List<ExifEntry>(Entries.Count);
        foreach (var entry in Entries)
        {
            if (entry.Tag != tag)
            {
                entries.Add(entry);
            }
        }

        return new ExifDirectory(entries);
    }
}

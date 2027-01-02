namespace Darkraise.Imaging.Metadata;

/// <summary>
/// The changes one metadata write makes, recorded in order: raw edits of the EXIF, XMP, IPTC, ICC and thumbnail blocks,
/// and typed edits of the properties of <see cref="MetadataProperties"/>, which the writer places in every block that
/// holds the property by the Metadata Working Group rules. Every member returns the edit.
/// </summary>
public sealed class MetadataEdit
{
    private readonly List<Operation> _operations = [];

    internal IReadOnlyList<Operation> Operations => _operations;

    /// <summary>Adds an EXIF entry, or replaces the one with its tag, in a directory, creating the directory when absent.</summary>
    /// <param name="ifd">The directory.</param>
    /// <param name="tag">The tag.</param>
    /// <param name="type">The TIFF type (1-13).</param>
    /// <param name="count">The number of values.</param>
    /// <param name="value">The values in big-endian byte order; for a type with no known size, the stored value field.</param>
    /// <returns>This edit.</returns>
    /// <exception cref="ArgumentException"><paramref name="value"/>'s length does not match the type and count.</exception>
    public MetadataEdit SetExifEntry(ExifIfdKind ifd, ushort tag, ushort type, uint count, byte[] value) =>
        Add(new SetExifEntryOperation(ifd, ExifEntry.Create(tag, type, count, value)));

    /// <summary>Removes an EXIF entry; removing a pointer tag removes the directory it names.</summary>
    /// <param name="ifd">The directory.</param>
    /// <param name="tag">The tag.</param>
    /// <returns>This edit.</returns>
    /// <remarks>
    /// In a TIFF-family file whose pointer to the Exif or the GPS directory is 0, removing that pointer or an entry of that
    /// directory is refused with <see cref="MalformedFileException"/>, because the directory cannot be located.
    /// </remarks>
    public MetadataEdit RemoveExifEntry(ExifIfdKind ifd, ushort tag) => Add(new RemoveExifEntryOperation(ifd, tag));

    /// <summary>Sets an XMP property, creating the packet when the file has none.</summary>
    /// <param name="ns">The property's namespace URI.</param>
    /// <param name="path">The property name, with <c>/ns:field</c> for a struct field.</param>
    /// <param name="value">The value.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetXmpProperty(string ns, string path, XmpProperty value)
    {
        ArgumentException.ThrowIfNullOrEmpty(ns);
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(value);
        return Add(new SetXmpPropertyOperation(ns, path, value));
    }

    /// <summary>Removes an XMP property.</summary>
    /// <param name="ns">The property's namespace URI.</param>
    /// <param name="path">The property name, with <c>/ns:field</c> for a struct field.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit RemoveXmpProperty(string ns, string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(ns);
        ArgumentException.ThrowIfNullOrEmpty(path);
        return Add(new RemoveXmpPropertyOperation(ns, path));
    }

    /// <summary>Replaces the whole XMP packet; the writer parses it and refuses one that does not parse.</summary>
    /// <param name="packet">The packet's bytes.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetXmpPacket(byte[] packet)
    {
        ArgumentNullException.ThrowIfNull(packet);
        return Add(new SetXmpPacketOperation((byte[])packet.Clone()));
    }

    /// <summary>Sets an IPTC-IIM dataset's values, replacing every dataset with its record and number.</summary>
    /// <param name="record">The record number.</param>
    /// <param name="number">The dataset number.</param>
    /// <param name="values">The values, one dataset each, written as UTF-8.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetIptc(byte record, byte number, IReadOnlyList<string> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        string[] copy = [.. values];
        if (Array.Exists(copy, v => v is null))
        {
            throw new ArgumentException("A value is null.", nameof(values));
        }

        return Add(new SetIptcOperation(record, number, copy));
    }

    /// <summary>Removes every IPTC-IIM dataset with the record and number.</summary>
    /// <param name="record">The record number.</param>
    /// <param name="number">The dataset number.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit RemoveIptc(byte record, byte number) => Add(new RemoveIptcOperation(record, number));

    /// <summary>Replaces the ICC colour profile, adding one when the file has none.</summary>
    /// <param name="profile">The profile's bytes.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetIccProfile(byte[] profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        return Add(new SetIccProfileOperation((byte[])profile.Clone()));
    }

    /// <summary>Removes whole blocks; a kind the file does not hold is ignored, and an unreadable block may be removed.</summary>
    /// <param name="kinds">The kinds of block to remove.</param>
    /// <returns>This edit.</returns>
    /// <remarks>
    /// In a TIFF-family file the EXIF block is IFD0's Exif, GPS and Interop directories (a maker note stays) and its
    /// descriptive text tags. Where the pointer to the Exif or the GPS directory is 0, or another page or a SubIFD has an
    /// Exif or a GPS directory too, the rewrite is refused with <see cref="MalformedFileException"/>; the text tags of another
    /// page stay. In a file of several pictures (a JPEG with further JPEGs behind the first, HEIF and AVIF) the EXIF, XMP and
    /// IPTC blocks of every picture go; an ICC profile and a thumbnail go from the first or primary picture alone.
    /// </remarks>
    public MetadataEdit Remove(MetadataKinds kinds) => Add(new RemoveOperation(kinds));

    /// <summary>Removes the embedded EXIF thumbnail.</summary>
    /// <returns>This edit.</returns>
    public MetadataEdit RemoveThumbnail() => Add(new RemoveThumbnailOperation());

    /// <summary>Sets the embedded EXIF thumbnail.</summary>
    /// <param name="jpeg">The thumbnail as a JPEG file.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetThumbnail(byte[] jpeg)
    {
        ArgumentNullException.ThrowIfNull(jpeg);
        return Add(new SetThumbnailOperation((byte[])jpeg.Clone()));
    }

    /// <summary>Sets <see cref="MetadataProperties.Description"/>.</summary>
    /// <param name="description">The description.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetDescription(string description)
    {
        ArgumentNullException.ThrowIfNull(description);
        return Typed(MwgSlots.Description, description);
    }

    /// <summary>Sets <see cref="MetadataProperties.Title"/>.</summary>
    /// <param name="title">The title.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetTitle(string title)
    {
        ArgumentNullException.ThrowIfNull(title);
        return Typed(MwgSlots.Title, title);
    }

    /// <summary>Sets <see cref="MetadataProperties.Creators"/>.</summary>
    /// <param name="creators">The creators, in order.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetCreators(IReadOnlyList<string> creators)
    {
        ArgumentNullException.ThrowIfNull(creators);
        string[] values = [.. creators];
        if (Array.Exists(values, v => v is null))
        {
            throw new ArgumentException("A value is null.", nameof(creators));
        }

        return Typed(MwgSlots.Creators, values);
    }

    /// <summary>Sets <see cref="MetadataProperties.Copyright"/>.</summary>
    /// <param name="copyright">The copyright notice.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetCopyright(string copyright)
    {
        ArgumentNullException.ThrowIfNull(copyright);
        return Typed(MwgSlots.Copyright, copyright);
    }

    /// <summary>Sets <see cref="MetadataProperties.Keywords"/>.</summary>
    /// <param name="keywords">The keywords.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetKeywords(IReadOnlyList<string> keywords)
    {
        ArgumentNullException.ThrowIfNull(keywords);
        string[] values = [.. keywords];
        if (Array.Exists(values, v => v is null))
        {
            throw new ArgumentException("A value is null.", nameof(keywords));
        }

        return Typed(MwgSlots.Keywords, values);
    }

    /// <summary>Sets <see cref="MetadataProperties.CaptureDate"/>.</summary>
    /// <param name="captureDate">The date and time the picture was taken, with its offset when known.</param>
    /// <returns>This edit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">
    /// The offset is not a whole number of minutes from -14:00 to +14:00, the range EXIF and XMP can record.
    /// </exception>
    public MetadataEdit SetCaptureDate(MetadataDateTime captureDate)
    {
        if (
            captureDate.Offset is { } offset
            && (offset.Ticks % TimeSpan.TicksPerMinute != 0 || offset.Duration() > TimeSpan.FromHours(14))
        )
        {
            throw new ArgumentOutOfRangeException(
                nameof(captureDate),
                offset,
                "The offset is a whole number of minutes from -14:00 to +14:00."
            );
        }

        return Typed(MwgSlots.CaptureDate, captureDate);
    }

    /// <summary>Sets <see cref="MetadataProperties.Location"/>.</summary>
    /// <param name="location">The location shown.</param>
    /// <returns>This edit.</returns>
    public MetadataEdit SetLocation(MetadataLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        return Typed(MwgSlots.Location, location);
    }

    /// <summary>Sets <see cref="MetadataProperties.Gps"/>.</summary>
    /// <param name="latitude">Degrees, south negative, from -90 to 90.</param>
    /// <param name="longitude">Degrees, west negative, from -180 to 180.</param>
    /// <param name="altitude">Metres above sea level, below negative, or <see langword="null"/>.</param>
    /// <returns>This edit.</returns>
    /// <exception cref="ArgumentOutOfRangeException">A coordinate is out of range or not finite.</exception>
    public MetadataEdit SetGps(double latitude, double longitude, double? altitude)
    {
        if (!(latitude is >= -90 and <= 90))
        {
            throw new ArgumentOutOfRangeException(nameof(latitude), latitude, "The latitude is from -90 to 90 degrees.");
        }

        if (!(longitude is >= -180 and <= 180))
        {
            throw new ArgumentOutOfRangeException(nameof(longitude), longitude, "The longitude is from -180 to 180 degrees.");
        }

        if (altitude is { } metres && !double.IsFinite(metres))
        {
            throw new ArgumentOutOfRangeException(nameof(altitude), altitude, "The altitude is a finite number of metres.");
        }

        return Typed(MwgSlots.Gps, new GpsPosition(latitude, longitude, altitude));
    }

    /// <summary>Removes <see cref="MetadataProperties.Gps"/> from every block of every picture that holds it.</summary>
    /// <returns>This edit.</returns>
    /// <remarks>
    /// <para>
    /// The position goes from each picture of a JPEG that holds several (a Multi-Picture Format file, or further JPEGs right
    /// behind the first), whose sizes and offsets stay right, and from the EXIF and XMP of every item of a HEIF or AVIF file.
    /// A block of another picture that cannot be read refuses the rewrite, as one of the first picture does.
    /// </para>
    /// <para>
    /// In a TIFF-family file the EXIF position is IFD0's GPS directory. Where another page or a SubIFD has one, or an XMP
    /// packet with a position, the rewrite is refused with <see cref="MalformedFileException"/>.
    /// </para>
    /// <para>
    /// What is not a picture of the file is copied as it is: a video behind the picture (a motion photo), the metadata inside
    /// a preview or thumbnail JPEG, and a maker note.
    /// </para>
    /// </remarks>
    public MetadataEdit RemoveGps() => Typed(MwgSlots.Gps, null);

    /// <summary>Sets <see cref="MetadataProperties.Rating"/>.</summary>
    /// <param name="rating">The rating: -1 (rejected) or 0 to 5.</param>
    /// <returns>This edit.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="rating"/> is out of range.</exception>
    public MetadataEdit SetRating(int rating)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(rating, -1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(rating, 5);
        return Typed(MwgSlots.Rating, rating);
    }

    /// <summary>Sets <see cref="MetadataProperties.Orientation"/>; refused for HEIF, AVIF and JPEG XL files.</summary>
    /// <param name="orientation">The EXIF orientation, 1 to 8.</param>
    /// <returns>This edit.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="orientation"/> is out of range.</exception>
    public MetadataEdit SetOrientation(int orientation)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(orientation, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(orientation, 8);
        return Typed(MwgSlots.Orientation, orientation);
    }

    private MetadataEdit Typed(MwgSlot slot, object? value) => Add(new TypedOperation(slot, value));

    private MetadataEdit Add(Operation operation)
    {
        _operations.Add(operation);
        return this;
    }

    internal abstract record Operation;

    internal sealed record SetExifEntryOperation(ExifIfdKind Ifd, ExifEntry Entry) : Operation;

    internal sealed record RemoveExifEntryOperation(ExifIfdKind Ifd, ushort Tag) : Operation;

    internal sealed record SetXmpPropertyOperation(string Namespace, string Path, XmpProperty Value) : Operation;

    internal sealed record RemoveXmpPropertyOperation(string Namespace, string Path) : Operation;

    internal sealed record SetXmpPacketOperation(byte[] Packet) : Operation;

    internal sealed record SetIptcOperation(byte Record, byte Number, IReadOnlyList<string> Values) : Operation;

    internal sealed record RemoveIptcOperation(byte Record, byte Number) : Operation;

    internal sealed record SetIccProfileOperation(byte[] Profile) : Operation;

    internal sealed record RemoveOperation(MetadataKinds Kinds) : Operation;

    internal sealed record RemoveThumbnailOperation : Operation;

    internal sealed record SetThumbnailOperation(byte[] Jpeg) : Operation;

    // A typed property's new value (null removes it): a string, a string array, MetadataDateTime, MetadataLocation,
    // GpsPosition or an int, by the slot's property.
    internal sealed record TypedOperation(MwgSlot Slot, object? Value) : Operation;
}

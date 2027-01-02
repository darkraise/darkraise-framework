using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata.Iptc;
using Darkraise.IO;

namespace Darkraise.Imaging.Metadata;

/// <summary>Removes metadata from a block set by scope, as an export does before the blocks are encoded.</summary>
public static class MetadataFilter
{
    private const string XmpNote = "http://ns.adobe.com/xmp/note/";
    private const string XmpRights = "http://ns.adobe.com/xap/1.0/rights/";
    private const string IptcExt = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/";

    private static readonly HashSet<(string Namespace, string Name)> LocationXmp =
    [
        .. MwgSlots.Location.Xmp.Select(s => (s.Namespace, s.Path)),
        (MwgSlots.IptcCore, "CountryCode"),
        (IptcExt, "LocationCreated"),
        (IptcExt, "LocationShown"),
    ];

    private static readonly HashSet<(byte Record, byte Number)> LocationIptc =
    [
        .. MwgSlots.Location.Iptc.Select(s => (s.Record, s.Number)),
        (2, 26),
        (2, 27),
        (2, 100),
    ];

    private static readonly HashSet<(string Namespace, string Name)> RightsXmp =
    [
        .. MwgSlots.Creators.Xmp.Select(s => (s.Namespace, s.Path)),
        .. MwgSlots.Copyright.Xmp.Select(s => (s.Namespace, s.Path)),
        (MwgSlots.Photoshop, "Credit"),
        (MwgSlots.IptcCore, "CreatorContactInfo"),
    ];

    // 2:110 is photoshop:Credit's dataset.
    private static readonly HashSet<(byte Record, byte Number)> RightsIptc =
    [
        .. MwgSlots.Creators.Iptc.Select(s => (s.Record, s.Number)),
        .. MwgSlots.Copyright.Iptc.Select(s => (s.Record, s.Number)),
        (2, 110),
    ];

    private static readonly MwgExifSlot[] RightsExif = [.. MwgSlots.Creators.Exif, .. MwgSlots.Copyright.Exif];

    /// <summary>
    /// Returns the blocks with only what the scope keeps. EXIF loses IFD1 and its thumbnail under every scope. A block
    /// that does not parse, or is incomplete, is kept as stored under <see cref="MetadataScope.All"/> and left out under
    /// the other scopes, because it cannot be filtered. The ICC profile is returned unchanged: it says what the pixels
    /// mean.
    /// </summary>
    /// <param name="blocks">The blocks: EXIF from its byte-order mark, the XMP packet, bare IPTC-IIM, the ICC profile.</param>
    /// <param name="scope">What to keep.</param>
    /// <returns>The filtered blocks; a block the scope leaves unchanged keeps its bytes.</returns>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="scope"/> is not a defined scope.</exception>
    public static ImageMetadata Apply(ImageMetadata blocks, MetadataScope scope) => Filter(blocks, scope, null);

    // As the public Apply, adding to unreadable one warning per block that did not parse or is incomplete.
    internal static ImageMetadata Filter(ImageMetadata blocks, MetadataScope scope, List<MetadataWarning>? unreadable)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        if (scope == MetadataScope.None)
        {
            return new ImageMetadata(blocks.IccProfile);
        }

        if (scope is not (MetadataScope.All or MetadataScope.NoLocation or MetadataScope.RightsOnly))
        {
            throw new ArgumentOutOfRangeException(nameof(scope), scope, "Unknown metadata scope.");
        }

        MetadataSet set;
        try
        {
            set = MetadataReader.Parse(blocks);
        }
        catch (FileFormatException)
        {
            set = ParseEach(blocks);
        }

        return new ImageMetadata(
            blocks.IccProfile,
            Exif(blocks.Exif, set, scope, unreadable),
            Xmp(blocks.Xmp, set, scope, unreadable),
            Iptc(blocks.Iptc, set, scope, unreadable)
        );
    }

    // A structural cap throws even in a lenient read. Parsed alone, only the block that trips it is unreadable, and an
    // export never fails on it.
    private static MetadataSet ParseEach(ImageMetadata blocks)
    {
        var warnings = new List<MetadataWarning>();
        var exif = Alone(new ImageMetadata(Exif: blocks.Exif), MetadataWarningKind.Exif, warnings)?.Exif;
        var xmp = Alone(new ImageMetadata(Xmp: blocks.Xmp), MetadataWarningKind.Xmp, warnings)?.Xmp;
        var iptc = Alone(new ImageMetadata(Iptc: blocks.Iptc), MetadataWarningKind.Iptc, warnings)?.Iptc;
        return new MetadataSet(null, exif, xmp, iptc, null, [], warnings, blocks, MetadataProperties.Empty);
    }

    private static MetadataSet? Alone(ImageMetadata block, MetadataWarningKind kind, List<MetadataWarning> warnings)
    {
        try
        {
            var set = MetadataReader.Parse(block);
            warnings.AddRange(set.Warnings);
            return set;
        }
        catch (FileFormatException e)
        {
            warnings.Add(new MetadataWarning(kind, 0, e.GetType().Name, e.Message));
            return null;
        }
    }

    private static byte[]? Exif(byte[]? stored, MetadataSet set, MetadataScope scope, List<MetadataWarning>? unreadable)
    {
        if (stored is null)
        {
            return null;
        }

        if (set.Exif is not { IsIncomplete: false } exif)
        {
            return Unreadable(
                stored,
                MetadataWarningKind.Exif,
                set,
                "a pointer of the block leads outside it or loops",
                scope,
                unreadable
            );
        }

        var filtered = scope switch
        {
            MetadataScope.NoLocation => WithoutLocation(exif),
            MetadataScope.RightsOnly => RightsOnly(exif),
            _ => exif,
        };
        if (filtered is null)
        {
            return null;
        }

        filtered = WithoutIfd1(filtered);
        if (ReferenceEquals(filtered, exif))
        {
            return stored;
        }

        using var source = ByteSource.FromMemory(stored);
        return filtered.ToBytes(source);
    }

    private static ExifData WithoutLocation(ExifData exif)
    {
        if (exif.Gps is not null || exif.Ifd0.Find(ExifTags.GpsIfd) is not null)
        {
            exif = exif.Without(ExifIfdKind.Ifd0, ExifTags.GpsIfd);
        }

        if (exif.MakerNote is not null || exif.ExifIfd?.Find(ExifTags.MakerNote) is not null)
        {
            exif = exif.Without(ExifIfdKind.Exif, ExifTags.MakerNote);
        }

        return exif;
    }

    private static ExifData? RightsOnly(ExifData exif)
    {
        var ifd0 = ExifDirectory.Empty;
        foreach (var slot in RightsExif)
        {
            if (exif.Ifd0.Find(slot.Tag) is { } entry)
            {
                ifd0 = ifd0.With(entry);
            }
        }

        return ifd0.Entries.Count == 0 ? null : new ExifData(exif.ByteOrder, ifd0, origin: exif.Origin);
    }

    private static ExifData WithoutIfd1(ExifData exif) =>
        exif.Ifd1 is null
            ? exif
            : new ExifData(
                exif.ByteOrder,
                exif.Ifd0,
                null,
                exif.ExifIfd,
                exif.Gps,
                exif.Interop,
                exif.SubIfds,
                exif.MakerNote,
                exif.IsIncomplete,
                exif.Origin
            );

    private static byte[]? Xmp(byte[]? stored, MetadataSet set, MetadataScope scope, List<MetadataWarning>? unreadable)
    {
        if (stored is null)
        {
            return null;
        }

        // A joined extended XMP drops xmpNote:HasExtendedXMP, so a packet still naming its extension is a JPEG main
        // packet whose extension was missing or failed its digest.
        if (set.Xmp is not { IsIncomplete: false } xmp || xmp.Get(XmpNote, "HasExtendedXMP") is not null)
        {
            return Unreadable(
                stored,
                MetadataWarningKind.Xmp,
                set,
                "the packet names an extended XMP it does not hold",
                scope,
                unreadable
            );
        }

        if (scope == MetadataScope.All)
        {
            return stored;
        }

        var kept = new List<XmpProperty>(xmp.Properties.Count);
        bool changed = false;
        foreach (var property in xmp.Properties)
        {
            var filtered = scope == MetadataScope.RightsOnly ? (IsRights(property) ? property : null) : WithoutLocation(property);
            changed |= !ReferenceEquals(filtered, property);
            if (filtered is not null)
            {
                kept.Add(filtered);
            }
        }

        if (!changed)
        {
            return stored;
        }

        return kept.Count == 0 ? null : xmp.WithProperties(kept).ToBytes();
    }

    private static bool IsRights(XmpProperty property) =>
        property.Namespace == XmpRights || RightsXmp.Contains((property.Namespace, property.Name));

    // The property without the location properties below it, or null when it is a location property itself.
    private static XmpProperty? WithoutLocation(XmpProperty property) =>
        IsGps(property.Name) || LocationXmp.Contains((property.Namespace, property.Name)) ? null : WithoutLocationBelow(property);

    // The values without any location property at any depth; the same list when none is.
    private static IReadOnlyList<XmpProperty> WithoutLocation(IReadOnlyList<XmpProperty> values)
    {
        List<XmpProperty>? kept = null;
        for (int i = 0; i < values.Count; i++)
        {
            var value = values[i];
            var filtered = WithoutLocation(value);
            if (kept is null && !ReferenceEquals(filtered, value))
            {
                kept = [.. values.Take(i)];
            }

            if (kept is not null && filtered is not null)
            {
                kept.Add(filtered);
            }
        }

        return kept ?? values;
    }

    private static XmpProperty WithoutLocationBelow(XmpProperty value)
    {
        var fields = WithoutLocation(value.Fields);
        var items = WithoutLocation(value.Items);
        var qualifiers = WithoutLocation(value.Qualifiers);
        return
            ReferenceEquals(fields, value.Fields)
            && ReferenceEquals(items, value.Items)
            && ReferenceEquals(qualifiers, value.Qualifiers)
            ? value
            : new XmpProperty(
                value.Namespace,
                value.Name,
                value.Kind,
                value.Value,
                value.IsUri,
                value.Language,
                items,
                fields,
                qualifiers
            );
    }

    private static bool IsGps(string name) =>
        name.StartsWith("GPS", StringComparison.Ordinal) || name.StartsWith("Gps", StringComparison.Ordinal);

    private static byte[]? Iptc(byte[]? stored, MetadataSet set, MetadataScope scope, List<MetadataWarning>? unreadable)
    {
        if (stored is null)
        {
            return null;
        }

        if (set.Iptc is not { } iptc)
        {
            return Unreadable(stored, MetadataWarningKind.Iptc, set, "the block does not parse", scope, unreadable);
        }

        if (scope == MetadataScope.All)
        {
            return stored;
        }

        // The envelope record and 2:00 say how to read the rest, so the rights scope keeps them.
        var kept =
            scope == MetadataScope.RightsOnly
                ? iptc
                    .DataSets.Where(d =>
                        d.Record == 1 || (d.Record, d.Number) == (2, 0) || RightsIptc.Contains((d.Record, d.Number))
                    )
                    .ToList()
                : iptc.DataSets.Where(d => !LocationIptc.Contains((d.Record, d.Number))).ToList();
        if (kept.Count == iptc.DataSets.Count)
        {
            return stored;
        }

        if (scope == MetadataScope.RightsOnly && !kept.Any(d => RightsIptc.Contains((d.Record, d.Number))))
        {
            return null;
        }

        return IimCodec.Write(kept);
    }

    // The stored block under All, nothing otherwise; either way one warning naming the block and its cause.
    private static byte[]? Unreadable(
        byte[] stored,
        MetadataWarningKind kind,
        MetadataSet set,
        string fallbackCause,
        MetadataScope scope,
        List<MetadataWarning>? unreadable
    )
    {
        unreadable?.Add(
            set.Warnings.FirstOrDefault(w => w.Kind == kind)
                ?? new MetadataWarning(kind, 0, nameof(MalformedFileException), fallbackCause)
        );
        return scope == MetadataScope.All ? stored : null;
    }
}

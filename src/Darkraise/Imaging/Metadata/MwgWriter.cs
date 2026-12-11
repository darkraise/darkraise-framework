using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Darkraise.Imaging.Metadata;

// Writes a typed property into each block by spec §5: EXIF and XMP wherever the target can hold them (a new block when
// the source has none), IPTC only where the source already has an IPTC block, IPTC values cut at their dataset's byte
// limit as the reader expects. Nothing is stamped: no date or tool name is written that the edit does not set. Each
// Write returns the block itself when the property changes nothing in it.
internal static class MwgWriter
{
    private const ushort Ascii = 2;
    private const ushort Byte = 1;
    private const ushort Short = 3;
    private const ushort Rational = 5;
    private const long MicroArcsecondsPerDegree = 3_600_000_000;
    private const long MicroArcsecondsPerMinute = 60_000_000;

    // The containers whose orientation is their own (HEIF and AVIF irot/imir, JPEG XL's header): the EXIF tag changes
    // nothing a viewer shows there.
    public static bool HasOwnOrientation(string formatId) => formatId is "heif" or "avif" or "jxl";

    // The kinds a property is written to; none means the property cannot be placed.
    public static MetadataKinds Kinds(MwgSlot slot, MetadataKinds capabilities, bool hasIptc) =>
        slot.Kinds & capabilities & (hasIptc ? ~(MetadataKinds)0 : ~MetadataKinds.Iptc);

    public static ExifData WriteExif(ExifData exif, MwgSlot slot, object? value)
    {
        var tags = slot.Exif;
        switch (value)
        {
            case string text:
                return exif.With(tags[0].Ifd, AsciiEntry(tags[0].Tag, text));
            case string[] list when slot == MwgSlots.Creators:
                return list.Length == 0
                    ? Without(exif, tags[0])
                    : exif.With(tags[0].Ifd, AsciiEntry(tags[0].Tag, JoinList(list)));
            case MetadataDateTime date:
                exif = exif.With(
                    tags[0].Ifd,
                    AsciiEntry(tags[0].Tag, date.Value.ToString("yyyy':'MM':'dd HH':'mm':'ss", CultureInfo.InvariantCulture))
                );
                exif = Fraction(date) is { } fraction
                    ? exif.With(tags[1].Ifd, AsciiEntry(tags[1].Tag, fraction))
                    : Without(exif, tags[1]);
                return date.Offset is { } offset
                    ? exif.With(tags[2].Ifd, AsciiEntry(tags[2].Tag, Offset(offset, colon: true)))
                    : Without(exif, tags[2]);
            case GpsPosition gps:
                return WriteExifGps(exif, gps);
            case null when slot == MwgSlots.Gps:
                return exif.Gps is null && exif.Ifd0.Find(ExifTags.GpsIfd) is null
                    ? exif
                    : exif.Without(ExifIfdKind.Ifd0, ExifTags.GpsIfd);
            case int orientation when slot == MwgSlots.Orientation:
                byte[] bytes = new byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(bytes, (ushort)orientation);
                return exif.With(tags[0].Ifd, ExifEntry.Create(tags[0].Tag, Short, 1, bytes));
            default:
                throw Unknown(slot);
        }
    }

    public static XmpPacket WriteXmp(XmpPacket xmp, MwgSlot slot, object? value)
    {
        var path = slot.Xmp[0];
        switch (value)
        {
            case string text when slot == MwgSlots.Description || slot == MwgSlots.Title || slot == MwgSlots.Copyright:
                return xmp.Set(path.Namespace, path.Path, LangAlt(xmp.Get(path.Namespace, path.Path), text));
            case string[] list:
                return list.Length == 0
                    ? xmp.Remove(path.Namespace, path.Path)
                    : xmp.Set(
                        path.Namespace,
                        path.Path,
                        XmpProperty.Array(
                            slot == MwgSlots.Creators ? XmpPropertyKind.Seq : XmpPropertyKind.Bag,
                            [.. list.Select(XmpProperty.Simple)]
                        )
                    );
            case MetadataDateTime date:
                return xmp.Set(path.Namespace, path.Path, XmpProperty.Simple(XmpDate(date)));
            case MetadataLocation location:
                string?[] fields = [location.Sublocation, location.City, location.State, location.Country];
                for (int i = 0; i < fields.Length; i++)
                {
                    var field = slot.Xmp[i];
                    xmp = fields[i] is { } text
                        ? xmp.Set(field.Namespace, field.Path, XmpProperty.Simple(text))
                        : xmp.Remove(field.Namespace, field.Path);
                }

                return xmp;
            case GpsPosition gps:
                return WriteXmpGps(xmp, gps);
            case null when slot == MwgSlots.Gps:
                // Every exif:GPS* property, not only the coordinates, so no trace of the position is left.
                foreach (var property in xmp.Properties.Where(IsXmpGps).ToList())
                {
                    xmp = xmp.Remove(property.Namespace, property.Name);
                }

                return xmp;
            case int number:
                return xmp.Set(path.Namespace, path.Path, XmpProperty.Simple(number.ToString(CultureInfo.InvariantCulture)));
            default:
                throw Unknown(slot);
        }
    }

    public static IptcData WriteIptc(IptcData iptc, MwgSlot slot, object? value)
    {
        var sets = slot.Iptc;
        switch (value)
        {
            case string text:
                return iptc.With(sets[0].Record, sets[0].Number, [Cut(text, Limit(sets[0]))]);
            case string[] list:
                return iptc.With(sets[0].Record, sets[0].Number, [.. list.Select(v => Cut(v, Limit(sets[0])))]);
            case MetadataDateTime date:
                string time = date.Value.ToString("HHmmss", CultureInfo.InvariantCulture);
                return iptc.With(sets[0].Record, sets[0].Number, [date.Value.ToString("yyyyMMdd", CultureInfo.InvariantCulture)])
                    .With(
                        sets[1].Record,
                        sets[1].Number,
                        [date.Offset is { } offset ? time + Offset(offset, colon: false) : time]
                    );
            case MetadataLocation location:
                string?[] fields = [location.Sublocation, location.City, location.State, location.Country];
                for (int i = 0; i < fields.Length; i++)
                {
                    iptc = fields[i] is { } text
                        ? iptc.With(sets[i].Record, sets[i].Number, [Cut(text, Limit(sets[i]))])
                        : iptc.Without(sets[i].Record, sets[i].Number);
                }

                return iptc;
            default:
                throw Unknown(slot);
        }
    }

    private static ExifData WriteExifGps(ExifData exif, GpsPosition gps)
    {
        if (exif.Gps?.Find(ExifTags.GpsVersionId) is null)
        {
            exif = exif.With(ExifIfdKind.Gps, ExifEntry.Create(ExifTags.GpsVersionId, Byte, 4, [2, 3, 0, 0]));
        }

        exif = exif.With(ExifIfdKind.Gps, AsciiEntry(ExifTags.GpsLatitudeRef, gps.Latitude < 0 ? "S" : "N"))
            .With(ExifIfdKind.Gps, ExifEntry.Create(ExifTags.GpsLatitude, Rational, 3, Dms(gps.Latitude)))
            .With(ExifIfdKind.Gps, AsciiEntry(ExifTags.GpsLongitudeRef, gps.Longitude < 0 ? "W" : "E"))
            .With(ExifIfdKind.Gps, ExifEntry.Create(ExifTags.GpsLongitude, Rational, 3, Dms(gps.Longitude)));
        if (gps.Altitude is not { } altitude)
        {
            return exif.Without(ExifIfdKind.Gps, ExifTags.GpsAltitudeRef).Without(ExifIfdKind.Gps, ExifTags.GpsAltitude);
        }

        (uint numerator, uint denominator) = Altitude(altitude);
        byte[] rational = new byte[8];
        BinaryPrimitives.WriteUInt32BigEndian(rational, numerator);
        BinaryPrimitives.WriteUInt32BigEndian(rational.AsSpan(4), denominator);
        return exif.With(ExifIfdKind.Gps, ExifEntry.Create(ExifTags.GpsAltitudeRef, Byte, 1, [(byte)(altitude < 0 ? 1 : 0)]))
            .With(ExifIfdKind.Gps, ExifEntry.Create(ExifTags.GpsAltitude, Rational, 1, rational));
    }

    private static XmpPacket WriteXmpGps(XmpPacket xmp, GpsPosition gps)
    {
        var slots = MwgSlots.Gps.Xmp;
        xmp = xmp.Set(slots[0].Namespace, slots[0].Path, XmpProperty.Simple(XmpCoordinate(gps.Latitude, 'N', 'S')))
            .Set(slots[1].Namespace, slots[1].Path, XmpProperty.Simple(XmpCoordinate(gps.Longitude, 'E', 'W')));
        if (gps.Altitude is not { } altitude)
        {
            return xmp.Remove(slots[2].Namespace, slots[2].Path).Remove(slots[3].Namespace, slots[3].Path);
        }

        (uint numerator, uint denominator) = Altitude(altitude);
        return xmp.Set(
                slots[2].Namespace,
                slots[2].Path,
                XmpProperty.Simple(
                    numerator.ToString(CultureInfo.InvariantCulture) + "/" + denominator.ToString(CultureInfo.InvariantCulture)
                )
            )
            .Set(slots[3].Namespace, slots[3].Path, XmpProperty.Simple(altitude < 0 ? "1" : "0"));
    }

    private static bool IsXmpGps(XmpProperty property) =>
        property.Namespace == MwgSlots.Exif && property.Name.StartsWith("GPS", StringComparison.Ordinal);

    private static ExifData Without(ExifData exif, MwgExifSlot slot)
    {
        var directory = slot.Ifd switch
        {
            ExifIfdKind.Ifd0 => exif.Ifd0,
            ExifIfdKind.Exif => exif.ExifIfd,
            ExifIfdKind.Gps => exif.Gps,
            _ => null,
        };
        return directory?.Find(slot.Tag) is null ? exif : exif.Without(slot.Ifd, slot.Tag);
    }

    private static ExifEntry AsciiEntry(ushort tag, string text)
    {
        byte[] bytes = new byte[Encoding.UTF8.GetByteCount(text) + 1];
        Encoding.UTF8.GetBytes(text, bytes);
        return ExifEntry.Create(tag, Ascii, (uint)bytes.Length, bytes);
    }

    // The language alternative with its x-default item (else its first item without a language) replaced; the other
    // languages are kept.
    private static XmpProperty LangAlt(XmpProperty? existing, string text)
    {
        var replacement = XmpProperty.LangAlt(text);
        if (existing is not { Kind: XmpPropertyKind.Alt, Items.Count: > 0 })
        {
            return replacement;
        }

        var items = existing.Items.ToList();
        int at = items.FindIndex(i => i.Language == "x-default");
        if (at < 0)
        {
            at = items.FindIndex(i => string.IsNullOrEmpty(i.Language));
        }

        if (at < 0)
        {
            items.Insert(0, replacement.Items[0]);
        }
        else
        {
            items[at] = replacement.Items[0];
        }

        return XmpProperty.Array(XmpPropertyKind.Alt, items);
    }

    // The MWG list form ExifTool reads (MwgReader.SplitList): values joined with "; ", one holding "; " or starting
    // with a quote quoted with its quotes doubled.
    private static string JoinList(IEnumerable<string> values) =>
        string.Join(
            "; ",
            values.Select(v =>
                v.Contains("; ", StringComparison.Ordinal) || v.StartsWith('"')
                    ? "\"" + v.Replace("\"", "\"\"", StringComparison.Ordinal) + "\""
                    : v
            )
        );

    // The sub-second digits, without trailing zeros; null for a whole second.
    private static string? Fraction(MetadataDateTime date)
    {
        long ticks = date.Value.Ticks % TimeSpan.TicksPerSecond;
        return ticks == 0 ? null : ticks.ToString("D7", CultureInfo.InvariantCulture).TrimEnd('0');
    }

    private static string Offset(TimeSpan offset, bool colon)
    {
        var magnitude = offset.Duration();
        return (offset < TimeSpan.Zero ? "-" : "+")
            + magnitude.Hours.ToString("D2", CultureInfo.InvariantCulture)
            + (colon ? ":" : "")
            + magnitude.Minutes.ToString("D2", CultureInfo.InvariantCulture);
    }

    private static string XmpDate(MetadataDateTime date) =>
        date.Value.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture)
        + (Fraction(date) is { } fraction ? "." + fraction : "")
        + (date.Offset is { } offset ? Offset(offset, colon: true) : "");

    // Degrees, minutes and seconds as three big-endian rationals, the seconds in millionths.
    private static byte[] Dms(double degrees)
    {
        long total = (long)Math.Round(Math.Abs(degrees) * MicroArcsecondsPerDegree);
        long rest = total % MicroArcsecondsPerDegree;
        byte[] bytes = new byte[24];
        Write(bytes, 0, (uint)(total / MicroArcsecondsPerDegree), 1);
        Write(bytes, 8, (uint)(rest / MicroArcsecondsPerMinute), 1);
        Write(bytes, 16, (uint)(rest % MicroArcsecondsPerMinute), 1_000_000);
        return bytes;

        static void Write(byte[] bytes, int at, uint numerator, uint denominator)
        {
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(at), numerator);
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(at + 4), denominator);
        }
    }

    // XMP's "DDD,MM.mmmmmmmmk" form, from the same rounding as the EXIF rationals.
    private static string XmpCoordinate(double degrees, char positive, char negative)
    {
        long total = (long)Math.Round(Math.Abs(degrees) * MicroArcsecondsPerDegree);
        double minutes = (double)(total % MicroArcsecondsPerDegree) / MicroArcsecondsPerMinute;
        return (total / MicroArcsecondsPerDegree).ToString(CultureInfo.InvariantCulture)
            + ","
            + minutes.ToString("0.##########", CultureInfo.InvariantCulture)
            + (degrees < 0 ? negative : positive);
    }

    // Metres as an unsigned rational in millimetres; the sign is the altitude reference.
    private static (uint Numerator, uint Denominator) Altitude(double metres)
    {
        double millimetres = Math.Round(Math.Abs(metres) * 1000);
        if (millimetres > uint.MaxValue)
        {
            throw new NotSupportedException($"An altitude of {metres} m does not fit an EXIF rational, so the edit is refused.");
        }

        return ((uint)millimetres, 1000);
    }

    // The IIM byte limits of the datasets §5 writes (IPTC-IIM 4.2), as ExifTool enforces them.
    private static int Limit(MwgIptcSlot slot) =>
        (slot.Record, slot.Number) switch
        {
            (2, 5) => 64,
            (2, 25) => 64,
            (2, 80) => 32,
            (2, 90) => 32,
            (2, 92) => 32,
            (2, 95) => 32,
            (2, 101) => 64,
            (2, 116) => 128,
            (2, 120) => 2000,
            _ => int.MaxValue,
        };

    // The longest prefix whose UTF-8 form fits the limit, cut between characters.
    private static string Cut(string text, int limit)
    {
        if (Encoding.UTF8.GetByteCount(text) <= limit)
        {
            return text;
        }

        int bytes = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(text);
        int end = 0;
        while (enumerator.MoveNext())
        {
            string element = enumerator.GetTextElement();
            bytes += Encoding.UTF8.GetByteCount(element);
            if (bytes > limit)
            {
                break;
            }

            end = enumerator.ElementIndex + element.Length;
        }

        return text[..end];
    }

    private static InvalidOperationException Unknown(MwgSlot slot) =>
        new($"The typed edit of {slot.Property} carries a value of an unexpected type.");
}

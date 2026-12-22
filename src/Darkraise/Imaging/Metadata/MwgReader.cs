using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Darkraise.IO;
using Darkraise.IO.Containers;

namespace Darkraise.Imaging.Metadata;

// Whether the Photoshop IRB's 0x0425 digest names the stored IPTC: None when there is no digest (or no IRB).
internal enum IptcDigestState
{
    None,
    Match,
    Mismatch,
}

// Reconciles the blocks into MetadataProperties by spec §5, as ExifTool's MWG module (-use MWG) reads them: a property
// EXIF holds (not blank) is EXIF's; otherwise XMP's when there is no IPTC, or XMP holds it and the digest does not
// show the IPTC changed; otherwise IPTC's, where an IPTC value cut at its dataset's length limit is replaced by the
// XMP value it starts. A deferred EXIF value in a slot is loaded from exifValues when it fits MaxBlockBytes, since
// ExifTool reads the whole value; one that cannot be read is absent.
internal static partial class MwgReader
{
    // EXIF orientations 1-8 as the 2x2 matrix taking stored coordinates (x right, y down) to displayed ones.
    private static readonly (int A, int B, int C, int D)[] Orientations =
    [
        (1, 0, 0, 1),
        (-1, 0, 0, 1),
        (-1, 0, 0, -1),
        (1, 0, 0, -1),
        (0, 1, 1, 0),
        (0, -1, 1, 0),
        (0, -1, -1, 0),
        (0, 1, -1, 0),
    ];

    public static MetadataProperties Read(
        ExifData? exif,
        IByteSource? exifValues,
        long maxValueBytes,
        XmpPacket? xmp,
        IptcData? iptc,
        IptcDigestState digest,
        int? containerOrientation,
        List<MetadataWarning> warnings
    )
    {
        if (exif is null && xmp is null && iptc is null && containerOrientation is null)
        {
            return MetadataProperties.Empty;
        }

        var blocks = new Blocks(exif, exifValues, maxValueBytes, xmp, iptc, digest);
        return new MetadataProperties
        {
            Description = blocks.Text(MwgSlots.Description, 2000),
            Title = blocks.Text(MwgSlots.Title, 64),
            Creators = blocks.List(MwgSlots.Creators, 32),
            Copyright = blocks.Text(MwgSlots.Copyright, 128),
            Keywords = blocks.List(MwgSlots.Keywords, 64),
            CaptureDate = blocks.Date(MwgSlots.CaptureDate),
            CreateDate = blocks.Date(MwgSlots.CreateDate),
            ModifyDate = blocks.Date(MwgSlots.ModifyDate),
            Location = blocks.Location(),
            Gps = blocks.Gps(),
            Orientation = Orientation(blocks, containerOrientation, warnings),
            Rating = Integer(blocks.XmpText(MwgSlots.Rating.Xmp[0])),
            Camera = blocks.Camera(),
        };
    }

    // The EXIF orientation of a HEIF or AVIF primary item's transformative properties, applied in association order
    // (ISO/IEC 23008-12): irot rotates anticlockwise by its angle, imir mirrors about the vertical axis (0, left and
    // right swapped) or the horizontal one (1).
    public static int HeifOrientation(IEnumerable<HeifProperty> properties)
    {
        var m = Orientations[0];
        foreach (var property in properties)
        {
            switch (property)
            {
                case HeifIrot irot:
                    for (int turn = 0; turn < (4 - (irot.Angle / 90 % 4)) % 4; turn++)
                    {
                        m = Multiply(Orientations[5], m);
                    }

                    break;
                case HeifImir imir:
                    m = Multiply(imir.Axis == 0 ? Orientations[1] : Orientations[3], m);
                    break;
            }
        }

        return Array.IndexOf(Orientations, m) + 1;
    }

    private static (int A, int B, int C, int D) Multiply((int A, int B, int C, int D) x, (int A, int B, int C, int D) y) =>
        (x.A * y.A + x.B * y.C, x.A * y.B + x.B * y.D, x.C * y.A + x.D * y.C, x.C * y.B + x.D * y.D);

    private static int Orientation(Blocks blocks, int? containerOrientation, List<MetadataWarning> warnings)
    {
        int? exif = blocks.ExifInteger(MwgSlots.Orientation.Exif[0]) is { } value and >= 1 and <= 8 ? value : null;
        if (containerOrientation is { } own)
        {
            if (exif is { } stored && stored != own)
            {
                warnings.Add(
                    new MetadataWarning(
                        MetadataWarningKind.Orientation,
                        0,
                        "",
                        $"The EXIF Orientation {stored} disagrees with the container's orientation {own}, which decoders apply."
                    )
                );
            }

            return own;
        }

        if (exif is { } fromExif)
        {
            return fromExif;
        }

        return Integer(blocks.XmpText(MwgSlots.Orientation.Xmp[0])) is { } xmp and >= 1 and <= 8 ? xmp : 1;
    }

    private static int? Integer(string? text)
    {
        if (text is null)
        {
            return null;
        }

        if (int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int value))
        {
            return value;
        }

        return
            double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double real)
            && real is >= int.MinValue and <= int.MaxValue
            ? (int)Math.Round(real)
            : null;
    }

    private static ExifRational? Rational(string? text)
    {
        if (text is null)
        {
            return null;
        }

        int slash = text.IndexOf('/', StringComparison.Ordinal);
        if (slash < 0)
        {
            return uint.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint whole)
                ? new ExifRational(whole, 1)
                : null;
        }

        return
            uint.TryParse(text.AsSpan(0, slash).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint numerator)
            && uint.TryParse(text.AsSpan(slash + 1).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out uint denominator)
            ? new ExifRational(numerator, denominator)
            : null;
    }

    // ASCII digits only ([0-9], not \d, which also matches digits the integer parse rejects).
    // An XMP date (ISO 8601 subset, as XMP and ExifTool accept it: "-" or ":" between date parts, "T" or " " before the
    // time) with an optional Z or +hh:mm.
    [GeneratedRegex(
        @"^([0-9]{4})(?:[-:]([0-9]{2})(?:[-:]([0-9]{2})(?:[T ]([0-9]{2}):([0-9]{2})(?::([0-9]{2})(?:\.([0-9]+))?)?)?)?)?\s*(Z|[+-][0-9]{2}:?[0-9]{2})?$",
        RegexOptions.CultureInvariant
    )]
    private static partial Regex XmpDatePattern();

    [GeneratedRegex(@"^([0-9]{4}):([0-9]{2}):([0-9]{2}) ([0-9]{2}):([0-9]{2}):([0-9]{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex ExifDatePattern();

    // IPTC 2:55/2:62 CCYYMMDD; 2:60/2:63 HHMMSS with an optional ±HHMM.
    [GeneratedRegex(@"^([0-9]{4})([0-9]{2})([0-9]{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex IptcDatePattern();

    [GeneratedRegex(@"^([0-9]{2}):?([0-9]{2}):?([0-9]{2})([+-][0-9]{2}:?[0-9]{2})?$", RegexOptions.CultureInvariant)]
    private static partial Regex IptcTimePattern();

    private static MetadataDateTime? XmpDate(string? text)
    {
        if (text is null || XmpDatePattern().Match(text.Trim()) is not { Success: true } match)
        {
            return null;
        }

        return Compose(
            Part(match, 1),
            match.Groups[2].Success ? Part(match, 2) : 1,
            match.Groups[3].Success ? Part(match, 3) : 1,
            match.Groups[4].Success ? Part(match, 4) : 0,
            match.Groups[5].Success ? Part(match, 5) : 0,
            match.Groups[6].Success ? Part(match, 6) : 0,
            match.Groups[7].Success ? match.Groups[7].Value : null,
            match.Groups[8].Success ? match.Groups[8].Value : null
        );
    }

    private static MetadataDateTime? ExifDate(string date, string? subSeconds, string? offset)
    {
        if (ExifDatePattern().Match(date.Trim()) is not { Success: true } match)
        {
            return null;
        }

        string? fraction = subSeconds?.Trim();
        return Compose(
            Part(match, 1),
            Part(match, 2),
            Part(match, 3),
            Part(match, 4),
            Part(match, 5),
            Part(match, 6),
            fraction is { Length: > 0 } && fraction.All(char.IsAsciiDigit) ? fraction : null,
            offset
        );
    }

    private static MetadataDateTime? IptcDate(string date, string? time)
    {
        if (IptcDatePattern().Match(date.Trim()) is not { Success: true } day)
        {
            return null;
        }

        if (time is null)
        {
            return Compose(Part(day, 1), Part(day, 2), Part(day, 3), 0, 0, 0, null, null);
        }

        return IptcTimePattern().Match(time.Trim()) is { Success: true } clock
            ? Compose(
                Part(day, 1),
                Part(day, 2),
                Part(day, 3),
                Part(clock, 1),
                Part(clock, 2),
                Part(clock, 3),
                null,
                clock.Groups[4].Success ? clock.Groups[4].Value : null
            )
            : null;
    }

    private static int Part(Match match, int group) => int.Parse(match.Groups[group].ValueSpan, CultureInfo.InvariantCulture);

    private static MetadataDateTime? Compose(
        int year,
        int month,
        int day,
        int hour,
        int minute,
        int second,
        string? fraction,
        string? offset
    )
    {
        if (
            year is < 1 or > 9999
            || month is < 1 or > 12
            || day < 1
            || day > DateTime.DaysInMonth(year, month)
            || hour > 23
            || minute > 59
            || second > 59
        )
        {
            return null;
        }

        var value = new DateTime(year, month, day, hour, minute, second, DateTimeKind.Unspecified);
        if (fraction is not null)
        {
            string digits = fraction.Length > 7 ? fraction[..7] : fraction.PadRight(7, '0');
            value = value.AddTicks(long.Parse(digits, CultureInfo.InvariantCulture));
        }

        TimeSpan? zone = null;
        if (offset is not null)
        {
            string text = offset.Trim();
            if (text == "Z")
            {
                zone = TimeSpan.Zero;
            }
            else
            {
                string digits = text.Replace(":", "", StringComparison.Ordinal);
                if (
                    digits.Length != 5
                    || digits[0] is not ('+' or '-')
                    || !int.TryParse(digits.AsSpan(1, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int hours)
                    || !int.TryParse(digits.AsSpan(3, 2), NumberStyles.None, CultureInfo.InvariantCulture, out int minutes)
                    || hours > 14
                    || minutes > 59
                )
                {
                    return new MetadataDateTime(value, null);
                }

                var span = new TimeSpan(hours, minutes, 0);
                zone = digits[0] == '-' ? -span : span;
            }
        }

        return new MetadataDateTime(value, zone);
    }

    // ExifTool's reading of the MWG list form of a string: values joined with "; ", a value holding "; " or starting
    // with a quote quoted with its quotes doubled.
    private static List<string> SplitList(string text)
    {
        var values = new List<string>();
        bool inQuotes = false;
        foreach (string token in text.Split("; "))
        {
            string part = token;
            bool wasQuoted = inQuotes;
            if (!inQuotes && part.StartsWith('"'))
            {
                inQuotes = true;
                part = part[1..];
            }

            if (inQuotes)
            {
                int quotes = 0;
                while (quotes < part.Length && part[part.Length - 1 - quotes] == '"')
                {
                    quotes++;
                }

                if (quotes % 2 == 1)
                {
                    inQuotes = false;
                    part = part[..^1];
                }

                part = part.Replace("\"\"", "\"", StringComparison.Ordinal);
            }

            if (wasQuoted)
            {
                values[^1] += "; " + part;
            }
            else
            {
                values.Add(part);
            }
        }

        return values;
    }

    // An IPTC value exactly at its dataset's byte limit that the XMP value starts with was cut by a writer: the XMP
    // value is the whole one.
    private static string? Recover(string? iptc, string? xmp, int limit)
    {
        if (iptc is null || xmp is null)
        {
            return iptc;
        }

        byte[] cut = Encoding.UTF8.GetBytes(iptc);
        byte[] whole = Encoding.UTF8.GetBytes(xmp);
        return cut.Length == limit && whole.Length > limit && whole.AsSpan().StartsWith(cut) ? xmp : iptc;
    }

    private static bool Blank(string value) => value.All(c => c == ' ');

    private static double Degrees(ReadOnlySpan<(uint Numerator, uint Denominator)> parts)
    {
        double degrees = 0;
        double scale = 1;
        foreach (var (numerator, denominator) in parts)
        {
            if (denominator == 0)
            {
                return double.NaN;
            }

            degrees += (double)numerator / denominator / scale;
            scale *= 60;
        }

        return degrees;
    }

    // An XMP GPS coordinate: "DDD,MM,SSk" or "DDD,MM.mmk" with k one of N, S, E, W.
    private static double? XmpCoordinate(string? text)
    {
        if (text is not { Length: > 1 })
        {
            return null;
        }

        char hemisphere = char.ToUpperInvariant(text[^1]);
        if (hemisphere is not ('N' or 'S' or 'E' or 'W'))
        {
            return null;
        }

        double degrees = 0;
        double scale = 1;
        foreach (string part in text[..^1].Split(','))
        {
            if (!double.TryParse(part.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
            {
                return null;
            }

            degrees += value / scale;
            scale *= 60;
        }

        return hemisphere is 'S' or 'W' ? -degrees : degrees;
    }

    private sealed class Blocks(
        ExifData? exif,
        IByteSource? exifValues,
        long maxValueBytes,
        XmpPacket? xmp,
        IptcData? iptc,
        IptcDigestState digest
    )
    {
        // ExifTool's rule between IPTC and XMP for one property.
        private bool XmpWins(bool xmpHolds) => iptc is null || (xmpHolds && digest != IptcDigestState.Mismatch);

        public string? Text(MwgSlot slot, int limit)
        {
            if (slot.Exif.Count > 0 && ExifText(slot.Exif[0]) is { } fromExif && !Blank(fromExif))
            {
                return fromExif;
            }

            string? fromXmp = XmpText(slot.Xmp[0]);
            return XmpWins(fromXmp is not null)
                ? fromXmp
                : Recover(iptc!.GetString(slot.Iptc[0].Record, slot.Iptc[0].Number), fromXmp, limit);
        }

        public IReadOnlyList<string> List(MwgSlot slot, int limit)
        {
            if (slot.Exif.Count > 0 && ExifText(slot.Exif[0]) is { } fromExif && !Blank(fromExif))
            {
                return SplitList(fromExif);
            }

            var fromXmp = XmpList(slot.Xmp[0]);
            if (XmpWins(fromXmp is not null))
            {
                return fromXmp ?? [];
            }

            var fromIptc = iptc!.GetStrings(slot.Iptc[0].Record, slot.Iptc[0].Number);
            if (fromXmp is null)
            {
                return fromIptc;
            }

            return [.. fromIptc.Select((value, i) => Recover(value, i < fromXmp.Count ? fromXmp[i] : null, limit)!)];
        }

        public MetadataDateTime? Date(MwgSlot slot)
        {
            if (ExifText(slot.Exif[0]) is { } date && !date.All(c => c is ' ' or ':'))
            {
                var fromExif = ExifDate(date, ExifText(slot.Exif[1]), ExifText(slot.Exif[2]));
                if (fromExif is not null)
                {
                    return fromExif;
                }
            }

            string? fromXmp = XmpText(slot.Xmp[0]);
            if (XmpWins(fromXmp is not null))
            {
                return XmpDate(fromXmp);
            }

            if (slot.Iptc.Count == 0 || iptc!.GetString(slot.Iptc[0].Record, slot.Iptc[0].Number) is not { Length: > 0 } day)
            {
                return null;
            }

            return IptcDate(day, iptc.GetString(slot.Iptc[1].Record, slot.Iptc[1].Number) is { Length: > 0 } time ? time : null);
        }

        public MetadataLocation? Location()
        {
            var slot = MwgSlots.Location;
            var fields = new string?[4];
            for (int i = 0; i < fields.Length; i++)
            {
                string? fromXmp = XmpText(slot.Xmp[i]);
                int limit = i == 3 ? 64 : 32;
                fields[i] = XmpWins(fromXmp is not null)
                    ? fromXmp
                    : Recover(iptc!.GetString(slot.Iptc[i].Record, slot.Iptc[i].Number), fromXmp, limit);
            }

            return fields.All(f => f is null) ? null : new MetadataLocation(fields[0], fields[1], fields[2], fields[3]);
        }

        public GpsPosition? Gps()
        {
            var slot = MwgSlots.Gps;
            if (
                Entry(slot.Exif[1]) is { } latitude
                && Entry(slot.Exif[3]) is { } longitude
                && latitude.TryGetRationals(out var latitudeParts)
                && longitude.TryGetRationals(out var longitudeParts)
            )
            {
                double lat = Degrees(latitudeParts) * (ExifText(slot.Exif[0]) is "S" or "s" ? -1 : 1);
                double lon = Degrees(longitudeParts) * (ExifText(slot.Exif[2]) is "W" or "w" ? -1 : 1);
                if (double.IsFinite(lat) && double.IsFinite(lon))
                {
                    double? altitude = null;
                    if (
                        Entry(slot.Exif[5]) is { } height
                        && height.TryGetRationals(out var heightParts)
                        && heightParts is [(var numerator, var denominator) and (_, > 0)]
                    )
                    {
                        bool below =
                            Entry(slot.Exif[4]) is { } reference && reference.TryGetBytes(out byte[] bytes) && bytes is [1, ..];
                        altitude = (double)numerator / denominator * (below ? -1 : 1);
                    }

                    return new GpsPosition(lat, lon, altitude);
                }
            }

            if (XmpCoordinate(XmpText(slot.Xmp[0])) is { } xmpLatitude && XmpCoordinate(XmpText(slot.Xmp[1])) is { } xmpLongitude)
            {
                double? altitude = null;
                if (Rational(XmpText(slot.Xmp[2])) is { Denominator: > 0 } height)
                {
                    altitude = (double)height.Numerator / height.Denominator * (XmpText(slot.Xmp[3])?.Trim() == "1" ? -1 : 1);
                }

                return new GpsPosition(xmpLatitude, xmpLongitude, altitude);
            }

            return null;
        }

        public CameraInfo? Camera()
        {
            var e = MwgSlots.Camera.Exif;
            var x = MwgSlots.Camera.Xmp;
            var camera = new CameraInfo(
                Prefer(e[0], x[0]),
                Prefer(e[1], x[1]),
                Prefer(e[2], x[2]) ?? XmpText(x[11]),
                Prefer(e[3], x[3]) ?? XmpText(x[12]),
                ExifRational(e[4]) ?? Rational(XmpText(x[4])),
                ExifRational(e[5]) ?? Rational(XmpText(x[5])),
                ExifInteger(e[6]) ?? Integer(XmpText(x[6])) ?? Integer(XmpText(x[13])),
                ExifRational(e[7]) ?? Rational(XmpText(x[7])),
                Prefer(e[8], x[8]),
                ExifInteger(e[9]) ?? Integer(XmpText(x[9])),
                ExifInteger(e[10]) ?? Integer(XmpText(x[10]))
            );
            return camera == new CameraInfo(null, null, null, null, null, null, null, null, null, null, null) ? null : camera;
        }

        private string? Prefer(MwgExifSlot exifSlot, MwgXmpSlot xmpSlot) =>
            ExifText(exifSlot) is { } value && !Blank(value) ? value : XmpText(xmpSlot);

        private ExifEntry? Entry(MwgExifSlot slot)
        {
            var directory = slot.Ifd switch
            {
                ExifIfdKind.Ifd0 => exif?.Ifd0,
                ExifIfdKind.Ifd1 => exif?.Ifd1,
                ExifIfdKind.Exif => exif?.ExifIfd,
                ExifIfdKind.Gps => exif?.Gps,
                ExifIfdKind.Interop => exif?.Interop,
                _ => null,
            };
            return directory?.Find(slot.Tag) is { } entry ? Load(entry) : null;
        }

        private ExifEntry? Load(ExifEntry entry)
        {
            if (!entry.IsDeferred)
            {
                return entry;
            }

            ulong size = (ulong)TiffEntry.TypeSize(entry.Type);
            if (exifValues is null || entry.ValueOffset < 0 || size == 0 || entry.Count > (ulong)maxValueBytes / size)
            {
                return null;
            }

            try
            {
                return ExifEntry.Loaded(
                    entry.Tag,
                    entry.Type,
                    entry.Count,
                    entry.ReadValue(exifValues),
                    entry.ValueOffset,
                    entry.LittleEndian
                );
            }
            catch (Exception e) when (e is MalformedFileException or ImageLimitExceededException)
            {
                return null;
            }
        }

        private string? ExifText(MwgExifSlot slot) =>
            Entry(slot) is { } entry && entry.TryGetAscii(out string value) ? value : null;

        public int? ExifInteger(MwgExifSlot slot)
        {
            if (Entry(slot) is not { Count: >= 1 } entry)
            {
                return null;
            }

            if (entry.TryGetUInt16s(out ushort[] shorts))
            {
                return shorts[0];
            }

            return entry.TryGetUInt32s(out uint[] longs) && longs[0] <= int.MaxValue ? (int)longs[0] : null;
        }

        private ExifRational? ExifRational(MwgExifSlot slot) =>
            Entry(slot) is { } entry && entry.TryGetRationals(out var values) && values.Length >= 1
                ? new ExifRational(values[0].Numerator, values[0].Denominator)
                : null;

        // A text property's value: a simple value, a language alternative's x-default (else its first) item, or an
        // array's first item.
        public string? XmpText(MwgXmpSlot slot)
        {
            var property = xmp?.Get(slot.Namespace, slot.Path);
            return property?.Kind switch
            {
                XmpPropertyKind.Simple => property.Value,
                XmpPropertyKind.Alt => (
                    property.Items.FirstOrDefault(i => i.Language is null or "" or "x-default") ?? First(property.Items)
                )?.Value,
                XmpPropertyKind.Bag or XmpPropertyKind.Seq => First(property.Items)?.Value,
                _ => null,
            };
        }

        private static XmpProperty? First(IReadOnlyList<XmpProperty> items) => items.Count > 0 ? items[0] : null;

        private List<string>? XmpList(MwgXmpSlot slot)
        {
            var property = xmp?.Get(slot.Namespace, slot.Path);
            return property?.Kind switch
            {
                XmpPropertyKind.Simple when property.Value is { } value => [value],
                XmpPropertyKind.Bag or XmpPropertyKind.Seq or XmpPropertyKind.Alt when property.Items.Count > 0 =>
                [
                    .. property.Items.Where(i => i.Value is not null).Select(i => i.Value!),
                ],
                _ => null,
            };
        }
    }
}

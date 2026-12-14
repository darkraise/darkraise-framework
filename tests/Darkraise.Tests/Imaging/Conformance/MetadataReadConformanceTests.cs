using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Conformance;

// MetadataReader against ExifTool 13.67 over the read cases of conformance/metadata (A1, A17), one container list
// per reading task.
[Trait("Category", "Conformance")]
public sealed class MetadataReadConformanceTests
{
    private static readonly Lazy<MetadataCorpus> Corpus = new(MetadataCorpus.Load);

    private static readonly HashSet<string> Containers = new(StringComparer.Ordinal)
    {
        "jpeg",
        "png",
        "webp",
        "gif",
        "tiff",
        "heif",
        "avif",
        "jxl",
        "cr3",
        "raf",
    };

    // ExifTool's maker-note groups that are not a vendor's name: an ARW's SR2Private directory is Sony's.
    private static readonly Dictionary<string, string> VendorGroups = new(StringComparer.Ordinal) { ["SR2"] = "Sony" };

    // ExifTool's XMP group names and the namespaces they stand for.
    private static readonly Dictionary<string, string> XmpNamespaces = new(StringComparer.Ordinal)
    {
        ["dc"] = "http://purl.org/dc/elements/1.1/",
        ["xmp"] = "http://ns.adobe.com/xap/1.0/",
        ["xmpRights"] = "http://ns.adobe.com/xap/1.0/rights/",
        ["xmpNote"] = "http://ns.adobe.com/xmp/note/",
        ["photoshop"] = "http://ns.adobe.com/photoshop/1.0/",
        ["exif"] = "http://ns.adobe.com/exif/1.0/",
        ["tiff"] = "http://ns.adobe.com/tiff/1.0/",
        ["iptcCore"] = "http://iptc.org/std/Iptc4xmpCore/1.0/xmlns/",
    };

    // Tags that are not values of the EXIF, XMP, IPTC or ICC model: the x:xmpmeta toolkit attribute, the extended-XMP
    // marker the join consumes, and the groups of other structures (MPF, PNG cICP, Photoshop resources, the HEIF
    // irot and imir ExifTool reports as QuickTime tags).
    private static readonly HashSet<string> NotModelled = new(StringComparer.Ordinal)
    {
        "XMP-x:XMPToolkit",
        "XMP-xmpNote:HasExtendedXMP",
    };

    private static readonly HashSet<string> OtherGroups = new(StringComparer.Ordinal)
    {
        "MPF0",
        "MPImage1",
        "MPImage2",
        "PNG-cICP",
        "Photoshop",
        "QuickTime",
    };

    // IPTC record 1 (envelope) dataset names; every other IPTC tag of the corpus is record 2.
    private static readonly HashSet<string> EnvelopeNames = new(StringComparer.Ordinal)
    {
        "EnvelopeRecordVersion",
        "Destination",
        "FileFormat",
        "FileVersion",
        "ServiceIdentifier",
        "EnvelopeNumber",
        "ProductID",
        "EnvelopePriority",
        "DateSent",
        "TimeSent",
        "CodedCharacterSet",
        "UniqueObjectName",
        "ARMIdentifier",
        "ARMVersion",
    };

    public static IEnumerable<TheoryDataRow<string>> Cases() =>
        Corpus.Value.Cases.Where(c => Containers.Contains(c.Container)).Select(c => new TheoryDataRow<string>(c.Id));

    [Theory]
    [MemberData(nameof(Cases))]
    public void Read_matches_exiftool(string id)
    {
        MetadataReadCase row = Corpus.Value.Case(id);
        Apply(Corpus.Value.Availability(row.File));
        using IByteSource source = ByteSource.FromFile(MetadataCorpus.Path(row.File));
        CheckRead(row, source);
    }

    // A read case against its source: the outcome, the warnings, every tag of ExifTool's reading and the properties.
    internal static void CheckRead(MetadataReadCase row, IByteSource source)
    {
        var options = Options(row);

        if (row.Exception is not null)
        {
            var thrown = Record.Exception(() => MetadataReader.Read(source, options, TestContext.Current.CancellationToken));
            Assert.NotNull(thrown);
            Assert.Equal(row.Exception, thrown.GetType().Name);
            return;
        }

        MetadataSet set = MetadataReader.Read(source, options, TestContext.Current.CancellationToken);
        Assert.Equal(row.Container, set.ContainerId);
        Assert.Equal(
            row.Warnings.Select(w => $"{w.Kind}/{w.ExceptionType}").Order(StringComparer.Ordinal),
            set.Warnings.Select(w => $"{w.Kind}/{w.ExceptionType}").Order(StringComparer.Ordinal)
        );
        foreach (string tag in row.Tags)
            CheckTag(set, source, tag, row.Expected[tag]);

        CheckProperties(row, set.Properties);

        // The profile stored in the codestream: djxl's output, or for an XYB file the profile cjxl was given.
        if (row.Jxl?.IccSha256 is { } icc)
        {
            Assert.True(set.Icc is not null, "no ICC profile");
            Assert.Equal(icc, Convert.ToHexStringLower(SHA256.HashData(set.Icc.Bytes.Span)));
        }
    }

    [Theory]
    [InlineData("jpeg-full")]
    [InlineData("jpeg-extended-xmp")]
    [InlineData("iptc-only")]
    [InlineData("png-full")]
    [InlineData("webp-full")]
    [InlineData("gif-xmp")]
    [InlineData("raf-trimmed")]
    [InlineData("heic-full")]
    [InlineData("avif-full")]
    [InlineData("jxl-box-xyb")]
    [InlineData("bad-xmp-xml")]
    public void ToBlocks_returns_stored_bytes(string id)
    {
        MetadataReadCase row = Corpus.Value.Case(id);
        Apply(Corpus.Value.Availability(row.File));
        byte[] file = File.ReadAllBytes(MetadataCorpus.Path(row.File));
        using IByteSource source = ByteSource.FromMemory(file);
        MetadataSet set = MetadataReader.Read(source, Options(row), TestContext.Current.CancellationToken);
        ImageMetadata blocks = set.ToBlocks();

        Assert.Equal(set.Exif is not null, blocks.Exif is not null);
        if (blocks.Exif is not null)
        {
            Assert.True(file.AsSpan().IndexOf(blocks.Exif) >= 0, "the EXIF block is not the stored bytes");
            Assert.True(blocks.Exif.AsSpan().StartsWith("MM\0*"u8) || blocks.Exif.AsSpan().StartsWith("II*\0"u8));
        }

        Assert.Equal(set.Icc?.Bytes.ToArray(), blocks.IccProfile);
        if (row.Expected.TryGetValue("ICC_Profile:SHA256", out JsonElement icc))
            Assert.Equal(icc.GetString(), Convert.ToHexStringLower(SHA256.HashData(blocks.IccProfile!)));

        Assert.Equal(set.Iptc is not null, blocks.Iptc is not null);
        if (blocks.Iptc is not null)
        {
            Assert.Equal(0x1C, blocks.Iptc[0]);
            Assert.True(file.AsSpan().IndexOf(blocks.Iptc) >= 0, "the IPTC block is not the stored IIM");
        }

        if (id == "jpeg-extended-xmp")
        {
            // The one block ToBlocks serialises again: the main packet joined with its extension.
            MetadataSet parsed = MetadataReader.Parse(blocks);
            Assert.NotNull(parsed.Xmp);
            Assert.Equal(Describe(set.Xmp!), Describe(parsed.Xmp));
        }
        else if (blocks.Xmp is not null)
        {
            Assert.True(file.AsSpan().IndexOf(blocks.Xmp) >= 0, "the XMP block is not the stored packet");
        }

        if (set.Xmp is not null)
            Assert.NotNull(blocks.Xmp);

        if (id == "bad-xmp-xml")
        {
            // A block that did not parse is still carried as stored.
            Assert.Null(set.Xmp);
            Assert.NotNull(blocks.Xmp);
        }
    }

    [Fact]
    public void Jpeg_thumbnail_listed()
    {
        byte[] thumbnail = [0xFF, 0xD8, 0xFF, 0xDB, 0x00, 0x03, 0x00, 0xFF, 0xD9];
        byte[] file = JpegWithThumbnail(thumbnail);
        using IByteSource source = ByteSource.FromMemory(file);

        MetadataSet set = MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);

        EmbeddedThumbnail listed = Assert.Single(set.Thumbnails);
        Assert.Equal(ThumbnailSource.ExifIfd1, listed.Source);
        Assert.Equal("jpeg", listed.FormatId);
        Assert.Equal(thumbnail.Length, listed.Length);
        Assert.Equal(thumbnail, listed.ReadBytes(source));
        Assert.Equal(file.AsSpan().IndexOf(thumbnail), listed.Offset);
    }

    [Fact]
    public void Heif_thumbnail_listed()
    {
        byte[] thumbnail = [1, 2, 3, 4, 5, 6, 7];
        byte[] file = HeifWithThumbnail(thumbnail);
        using IByteSource source = ByteSource.FromMemory(file);

        MetadataSet set = MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);

        Assert.Equal("heif", set.ContainerId);
        EmbeddedThumbnail listed = Assert.Single(set.Thumbnails);
        Assert.Equal(ThumbnailSource.HeifThumbnailItem, listed.Source);
        Assert.Equal("hevc", listed.FormatId);
        Assert.Equal(32, listed.Width);
        Assert.Equal(24, listed.Height);
        Assert.Equal(thumbnail, listed.ReadBytes(source));
        Assert.Equal(file.AsSpan().IndexOf(thumbnail), listed.Offset);
    }

    [Theory]
    [InlineData("jpeg-full")]
    [InlineData("iptc-only")]
    [InlineData("bad-xmp-xml")]
    [InlineData("bad-exif-not-tiff")]
    [InlineData("bad-irb-length")]
    public void Parse_reads_blocks_without_container(string id)
    {
        MetadataReadCase row = Corpus.Value.Case(id);
        Apply(Corpus.Value.Availability(row.File));
        using IByteSource source = ByteSource.FromFile(MetadataCorpus.Path(row.File));
        MetadataSet read = MetadataReader.Read(source, Options(row), TestContext.Current.CancellationToken);

        MetadataSet parsed = MetadataReader.Parse(read.ToBlocks(), Options(row));

        Assert.Null(parsed.ContainerId);
        Assert.Equal(Describe(read.Exif), Describe(parsed.Exif));
        Assert.Equal(read.Xmp is null ? "" : Describe(read.Xmp), parsed.Xmp is null ? "" : Describe(parsed.Xmp));
        Assert.Equal(Describe(read.Iptc), Describe(parsed.Iptc));
        Assert.Equal(read.Icc?.Bytes.ToArray(), parsed.Icc?.Bytes.ToArray());

        // A block ToBlocks carries does not parse the same way twice: the IRB around a bad IPTC block is gone, so
        // only kinds whose stored bytes reach Parse are compared.
        var carried = new HashSet<MetadataWarningKind>();
        ImageMetadata blocks = read.ToBlocks();
        if (blocks.Exif is not null)
            carried.Add(MetadataWarningKind.Exif);
        if (blocks.Xmp is not null)
            carried.Add(MetadataWarningKind.Xmp);
        if (blocks.Iptc is not null)
            carried.Add(MetadataWarningKind.Iptc);
        Assert.Equal(
            read.Warnings.Where(w => carried.Contains(w.Kind)).Select(w => (w.Kind, w.ExceptionType)),
            parsed.Warnings.Select(w => (w.Kind, w.ExceptionType))
        );
        Assert.All(parsed.Warnings, w => Assert.Equal(0, w.Offset));
    }

    // Properties against ExifTool's MWG composites (A9); orientation in HEIF, AVIF and JPEG XL comes from irot/imir and
    // the codestream header instead (A31, A34), so it is checked against the case's own orientation there.
    internal static void CheckProperties(MetadataReadCase row, MetadataProperties properties)
    {
        int? ownOrientation = row.Container switch
        {
            "heif" or "avif" => row.Orientation,
            "jxl" => row.Jxl?.Orientation,
            _ => null,
        };
        if (ownOrientation is { } orientation)
            Assert.Equal(orientation, properties.Orientation);

        IReadOnlyDictionary<string, JsonElement> mwg = row.Mwg ?? new Dictionary<string, JsonElement>();
        if (mwg.Count == 0)
            return;

        Assert.Equal(MwgText(mwg, "Description"), properties.Description);
        Assert.Equal(MwgList(mwg, "Creator"), properties.Creators);
        Assert.Equal(MwgText(mwg, "Copyright"), properties.Copyright);
        Assert.Equal(MwgList(mwg, "Keywords"), properties.Keywords);
        Assert.Equal(MwgDate(mwg, "DateTimeOriginal"), properties.CaptureDate);
        Assert.Equal(MwgDate(mwg, "CreateDate"), properties.CreateDate);
        Assert.Equal(MwgDate(mwg, "ModifyDate"), properties.ModifyDate);
        Assert.Equal(MwgText(mwg, "Location"), properties.Location?.Sublocation);
        Assert.Equal(MwgText(mwg, "City"), properties.Location?.City);
        Assert.Equal(MwgText(mwg, "State"), properties.Location?.State);
        Assert.Equal(MwgText(mwg, "Country"), properties.Location?.Country);
        Assert.Equal(mwg.TryGetValue("MWG:Rating", out JsonElement rating) ? Number(rating) : null, properties.Rating);
        if (ownOrientation is null)
        {
            int expected = mwg.TryGetValue("MWG:Orientation", out JsonElement exif) ? Number(exif) ?? 1 : 1;
            Assert.Equal(expected, properties.Orientation);
        }
    }

    private static JsonElement? MwgValue(IReadOnlyDictionary<string, JsonElement> mwg, string name) =>
        mwg.TryGetValue("MWG:" + name, out JsonElement tag) ? tag.GetProperty("val") : null;

    private static string? MwgText(IReadOnlyDictionary<string, JsonElement> mwg, string name) =>
        MwgValue(mwg, name) is { } value
            ? (value.ValueKind == JsonValueKind.String ? value.GetString() : value.GetRawText())
            : null;

    private static IReadOnlyList<string> MwgList(IReadOnlyDictionary<string, JsonElement> mwg, string name) =>
        MwgValue(mwg, name) switch
        {
            null => [],
            { ValueKind: JsonValueKind.Array } items => [.. items.EnumerateArray().Select(i => i.GetString() ?? "")],
            { } value => [value.GetString() ?? ""],
        };

    private static int? Number(JsonElement tag)
    {
        JsonElement value = tag.TryGetProperty("num", out JsonElement num) ? num : tag.GetProperty("val");
        return value.ValueKind == JsonValueKind.Number
            ? value.GetInt32()
            : int.Parse(value.GetString()!, CultureInfo.InvariantCulture);
    }

    // ExifTool's date form: "yyyy:MM:dd[ HH:mm[:ss[.fraction]]][Z|+hh:mm|-hh:mm]".
    private static MetadataDateTime? MwgDate(IReadOnlyDictionary<string, JsonElement> mwg, string name)
    {
        if (MwgText(mwg, name) is not { } text)
            return null;
        TimeSpan? offset = null;
        if (text.EndsWith('Z'))
        {
            offset = TimeSpan.Zero;
            text = text[..^1];
        }
        else if (text.Length > 6 && (text[^6] == '+' || text[^6] == '-') && text[^3] == ':')
        {
            int sign = text[^6] == '-' ? -1 : 1;
            offset =
                sign
                * new TimeSpan(
                    int.Parse(text[^5..^3], CultureInfo.InvariantCulture),
                    int.Parse(text[^2..], CultureInfo.InvariantCulture),
                    0
                );
            text = text[..^6];
        }

        string[] formats = ["yyyy:MM:dd HH:mm:ss.FFFFFFF", "yyyy:MM:dd HH:mm:ss", "yyyy:MM:dd HH:mm", "yyyy:MM:dd"];
        DateTime value = DateTime.ParseExact(text, formats, CultureInfo.InvariantCulture, DateTimeStyles.None);
        return new MetadataDateTime(value, offset);
    }

    private static MetadataReadOptions Options(MetadataReadCase row)
    {
        var limits = MetadataLimits.Default;
        foreach ((string name, long value) in row.Limits)
        {
            limits = name switch
            {
                "MaxBlockBytes" => limits with { MaxBlockBytes = value },
                "MaxTotalBytes" => limits with { MaxTotalBytes = value },
                "MaxIfds" => limits with { MaxIfds = (int)value },
                "MaxEntriesPerIfd" => limits with { MaxEntriesPerIfd = (int)value },
                "MaxNestingDepth" => limits with { MaxNestingDepth = (int)value },
                "MaxXmpElements" => limits with { MaxXmpElements = (int)value },
                "MaxXmpDepth" => limits with { MaxXmpDepth = (int)value },
                "MaxIptcDataSets" => limits with { MaxIptcDataSets = (int)value },
                "MaxBoxes" => limits with { MaxBoxes = (int)value },
                "MaxItems" => limits with { MaxItems = (int)value },
                "MaxLoadedValueBytes" => limits with { MaxLoadedValueBytes = (int)value },
                _ => throw new InvalidDataException($"case {row.Id} names the unknown limit {name}"),
            };
        }

        return new MetadataReadOptions { Limits = limits, Strict = row.Strict };
    }

    // A tag outside the four models (NotModelled, OtherGroups, a later TIFF IFD) passes uncompared: the read has no
    // value to hold it against.
    private static void CheckTag(MetadataSet set, IByteSource source, string tag, JsonElement expected)
    {
        string group = tag[..tag.IndexOf(':', StringComparison.Ordinal)];
        if (NotModelled.Contains(tag) || OtherGroups.Contains(group) || IsLaterIfd(group))
            return;

        if (group.StartsWith("SubIFD", StringComparison.Ordinal))
        {
            CheckExif(set, source, tag, group, expected);
            return;
        }

        switch (group)
        {
            case "IFD0" or "IFD1" or "ExifIFD" or "GPS" or "InteropIFD":
                CheckExif(set, source, tag, group, expected);
                break;
            case "MakerNotes":
                CheckMakerNote(set, source, tag, expected.GetString()!);
                break;
            case "IPTC":
                CheckIptc(set, tag, expected);
                break;
            case "ICC_Profile":
                Assert.True(set.Icc is not null, $"{tag}: no ICC profile");
                Assert.Equal(expected.GetString(), Convert.ToHexStringLower(SHA256.HashData(set.Icc.Bytes.Span)));
                break;
            default:
                Assert.StartsWith("XMP-", group, StringComparison.Ordinal);
                CheckXmp(set, tag, group[4..], expected);
                break;
        }
    }

    // A multi-page TIFF's IFDs after IFD1 are not read (spec §3).
    private static bool IsLaterIfd(string group) =>
        group.StartsWith("IFD", StringComparison.Ordinal)
        && int.TryParse(group.AsSpan(3), NumberStyles.None, CultureInfo.InvariantCulture, out int index)
        && index >= 2;

    private static void CheckMakerNote(MetadataSet set, IByteSource source, string tag, string group)
    {
        string vendor = VendorGroups.GetValueOrDefault(group, group);

        // A DNG keeps the camera's maker note inside DNGPrivateData, which the model carries as an IFD0 entry: Adobe's
        // MakN wrapper, or the vendor's own note header (a Pentax in-camera DNG).
        if (set.Exif is { MakerNote: null } exif && exif.Ifd0.Find(ExifTags.DngPrivateData) is { } privateData)
        {
            string head = Encoding.Latin1.GetString(
                privateData.ReadValue(source).AsSpan(0, Math.Min(10, (int)privateData.Count))
            );
            Assert.True(
                head.StartsWith("Adobe\0MakN", StringComparison.Ordinal)
                    || head.StartsWith(vendor, StringComparison.OrdinalIgnoreCase),
                $"{tag}: DNGPrivateData holds no {vendor} maker note"
            );
            return;
        }

        Assert.True(set.Exif?.MakerNote is not null, $"{tag}: no maker note");
        Assert.Equal(vendor, set.Exif.MakerNote.Vendor.ToString(), StringComparer.OrdinalIgnoreCase);
    }

    private static void CheckExif(MetadataSet set, IByteSource source, string tag, string group, JsonElement expected)
    {
        // ExifTool's extracted images (ThumbnailImage, PreviewImage, JpgFromRaw) are the thumbnail listing's bytes;
        // its ThumbnailTIFF is built from an IFD's strips, not stored.
        if (expected.GetProperty("id").ValueKind == JsonValueKind.String)
        {
            if (expected.GetProperty("id").GetString() == "Exif-ThumbnailTIFF")
                return;
            string text = expected.GetProperty("val").GetString()!;
            Assert.StartsWith("base64:", text, StringComparison.Ordinal);
            byte[] image = Convert.FromBase64String(text["base64:".Length..]);
            Assert.True(set.Thumbnails.Any(t => t.ReadBytes(source).AsSpan().SequenceEqual(image)), $"{tag}: not listed");
            return;
        }

        ExifDirectory? directory = group switch
        {
            "IFD0" => set.Exif?.Ifd0,
            "IFD1" => set.Exif?.Ifd1,
            "ExifIFD" => set.Exif?.ExifIfd,
            "GPS" => set.Exif?.Gps,
            "InteropIFD" => set.Exif?.Interop,
            _ => SubIfd(set.Exif, group),
        };
        Assert.True(directory is not null, $"{tag}: no {group}");
        ExifEntry? entry = directory.Find((ushort)expected.GetProperty("id").GetInt32());
        Assert.True(entry is not null, $"{tag}: no entry");
        byte[] value = entry.IsDeferred ? entry.ReadValue(source) : entry.Value.ToArray();

        // ExifTool prints no hex for some files (BigTIFF): its -n value is compared instead.
        if (!expected.TryGetProperty("hex", out JsonElement hex))
        {
            JsonElement plain = expected.TryGetProperty("num", out JsonElement num) ? num : expected.GetProperty("val");
            Assert.Equal(
                plain.ValueKind == JsonValueKind.String ? plain.GetString() : plain.GetRawText(),
                Text(entry, value, set.Exif!.ByteOrder == ExifByteOrder.LittleEndian)
            );
            return;
        }

        Assert.Equal(hex.GetString(), string.Join(' ', value.Select(b => b.ToString("x2", CultureInfo.InvariantCulture))));

        if (tag is "GPS:GPSLatitude" or "GPS:GPSLongitude" && expected.TryGetProperty("num", out JsonElement degrees))
        {
            Assert.Equal(5, (int)entry.Type);
            bool little = set.Exif!.ByteOrder == ExifByteOrder.LittleEndian;
            double actual = 0;
            for (int i = 0; i < value.Length / 8; i++)
            {
                var pair = value.AsSpan(i * 8, 8);
                uint numerator = little
                    ? BinaryPrimitives.ReadUInt32LittleEndian(pair)
                    : BinaryPrimitives.ReadUInt32BigEndian(pair);
                uint denominator = little
                    ? BinaryPrimitives.ReadUInt32LittleEndian(pair[4..])
                    : BinaryPrimitives.ReadUInt32BigEndian(pair[4..]);
                actual += numerator / (double)denominator / Math.Pow(60, i);
            }
            Assert.InRange(actual, degrees.GetDouble() - 1e-9, degrees.GetDouble() + 1e-9);
        }
    }

    // ExifTool names IFD0's SubIFDs SubIFD, SubIFD1, SubIFD2, ...
    private static ExifDirectory? SubIfd(ExifData? exif, string group)
    {
        int index = group == "SubIFD" ? 0 : int.Parse(group.AsSpan("SubIFD".Length), CultureInfo.InvariantCulture);
        return exif is not null && index < exif.SubIfds.Count ? exif.SubIfds[index] : null;
    }

    // ExifTool's -n text of an ASCII or integer value: the string, or the numbers separated by spaces.
    private static string Text(ExifEntry entry, byte[] value, bool little)
    {
        int size = entry.Type switch
        {
            1 or 6 => 1,
            3 or 8 => 2,
            4 or 9 or 13 => 4,
            16 or 17 or 18 => 8,
            2 => 0,
            _ => throw new InvalidDataException($"type {entry.Type} has no plain text form"),
        };
        if (size == 0)
            return Encoding.UTF8.GetString(value).TrimEnd('\0');

        var numbers = new List<string>();
        for (int at = 0; at + size <= value.Length; at += size)
        {
            ReadOnlySpan<byte> field = value.AsSpan(at, size);
            ulong n = size switch
            {
                1 => field[0],
                2 => little ? BinaryPrimitives.ReadUInt16LittleEndian(field) : BinaryPrimitives.ReadUInt16BigEndian(field),
                4 => little ? BinaryPrimitives.ReadUInt32LittleEndian(field) : BinaryPrimitives.ReadUInt32BigEndian(field),
                _ => little ? BinaryPrimitives.ReadUInt64LittleEndian(field) : BinaryPrimitives.ReadUInt64BigEndian(field),
            };
            numbers.Add(n.ToString(CultureInfo.InvariantCulture));
        }

        return string.Join(' ', numbers);
    }

    private static void CheckIptc(MetadataSet set, string tag, JsonElement expected)
    {
        Assert.True(set.Iptc is not null, $"{tag}: no IPTC");
        string name = tag["IPTC:".Length..];
        byte record = EnvelopeNames.Contains(name) ? (byte)1 : (byte)2;
        byte number = (byte)expected.GetProperty("id").GetInt32();
        JsonElement value = expected.GetProperty("val");

        if (expected.TryGetProperty("num", out JsonElement raw) && raw.ValueKind == JsonValueKind.String)
        {
            IptcDataSet set1 = set.Iptc.DataSets.First(d => d.Record == record && d.Number == number);
            Assert.Equal(raw.GetString(), Encoding.Latin1.GetString(set1.Value.Span));
            return;
        }

        switch (value.ValueKind)
        {
            case JsonValueKind.Array:
                Assert.Equal(value.EnumerateArray().Select(v => v.GetString()), set.Iptc.GetStrings(record, number));
                break;
            case JsonValueKind.Number:
                IptcDataSet binary = set.Iptc.DataSets.First(d => d.Record == record && d.Number == number);
                ulong n = 0;
                foreach (byte b in binary.Value.Span)
                    n = (n << 8) | b;
                Assert.Equal(value.GetUInt64(), n);
                break;
            default:
                Assert.Equal(value.GetString(), IptcText(record, number, set.Iptc.GetString(record, number)));
                break;
        }
    }

    // ExifTool prints IIM dates as yyyy:mm:dd and times as HH:MM:SS+HH:MM.
    private static string? IptcText(byte record, byte number, string? stored)
    {
        if (stored is null)
            return null;
        bool date = (record, number) is (1, 70) or (2, 30) or (2, 37) or (2, 47) or (2, 55) or (2, 62) or (2, 69);
        bool time = (record, number) is (1, 80) or (2, 35) or (2, 38) or (2, 60) or (2, 63);
        if (date && stored.Length == 8)
            return $"{stored[..4]}:{stored[4..6]}:{stored[6..]}";
        if (time && stored.Length == 11)
            return $"{stored[..2]}:{stored[2..4]}:{stored[4..6]}{stored[6..9]}:{stored[9..]}";
        return stored;
    }

    private static void CheckXmp(MetadataSet set, string tag, string prefix, JsonElement expected)
    {
        Assert.True(set.Xmp is not null, $"{tag}: no XMP");
        string ns = XmpNamespaces.TryGetValue(prefix, out string? uri)
            ? uri
            : throw new InvalidDataException($"{tag}: no namespace for the group XMP-{prefix}");
        XmpProperty? property = set.Xmp.Get(ns, expected.GetProperty("id").GetString()!);
        Assert.True(property is not null, $"{tag}: no property");
        Assert.Equal(Json(expected.GetProperty("val")), Json(property));
    }

    // One canonical text per value: ExifTool's JSON on one side, the model on the other.
    private static string Json(JsonElement value) =>
        value.ValueKind switch
        {
            JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Json)) + "]",
            JsonValueKind.Object => "{"
                + string.Join(
                    ",",
                    value.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => p.Name + "=" + Json(p.Value))
                )
                + "}",
            JsonValueKind.Number => value.GetRawText(),
            _ => value.GetString() ?? "",
        };

    internal static string Json(XmpProperty property) =>
        property.Kind switch
        {
            XmpPropertyKind.Bag or XmpPropertyKind.Seq => "[" + string.Join(",", property.Items.Select(Json)) + "]",
            XmpPropertyKind.Alt => Json(property.Items.FirstOrDefault(i => i.Language == "x-default") ?? property.Items[0]),
            XmpPropertyKind.Struct => "{"
                + string.Join(
                    ",",
                    property.Fields.OrderBy(f => f.Name, StringComparer.Ordinal).Select(f => f.Name + "=" + Json(f))
                )
                + "}",
            _ => XmpDate(property.Value ?? ""),
        };

    // ExifTool prints XMP dates in EXIF form: colons in the date, a space before the time.
    private static string XmpDate(string value)
    {
        if (value.Length < 7 || !char.IsAsciiDigit(value[0]) || value[4] != '-' || !value[..4].All(char.IsAsciiDigit))
            return value;
        int t = value.IndexOf('T', StringComparison.Ordinal);
        string date = (t < 0 ? value : value[..t]).Replace('-', ':');
        return t < 0 ? date : date + " " + value[(t + 1)..];
    }

    private static string Describe(ExifData? exif)
    {
        if (exif is null)
            return "";
        var text = new StringBuilder();
        foreach (
            var (name, directory) in new[]
            {
                ("0", exif.Ifd0),
                ("1", exif.Ifd1),
                ("e", exif.ExifIfd),
                ("g", exif.Gps),
                ("i", exif.Interop),
            }
        )
        {
            if (directory is null)
                continue;
            foreach (ExifEntry entry in directory.Entries)
                text.Append(
                    CultureInfo.InvariantCulture,
                    $"{name}:{entry.Tag}:{entry.Type}:{entry.Count}:{Convert.ToHexString(entry.Value.Span)};"
                );
        }
        return text.ToString();
    }

    private static string Describe(XmpPacket packet) =>
        string.Join("|", packet.Properties.Select(p => $"{p.Namespace} {p.Name}={Json(p)}").Order(StringComparer.Ordinal));

    private static string Describe(IptcData? iptc) =>
        iptc is null
            ? ""
            : string.Join("|", iptc.DataSets.Select(d => $"{d.Record}:{d.Number}={Convert.ToHexString(d.Value.Span)}"));

    // SOI, an EXIF APP1 (big-endian: IFD0 with Orientation, IFD1 with Compression 6 and the JPEG thumbnail), then SOS.
    private static byte[] JpegWithThumbnail(byte[] thumbnail)
    {
        var tiff = new List<byte>();
        void U16(int v) => tiff.AddRange([(byte)(v >> 8), (byte)v]);
        void U32(int v) => tiff.AddRange([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);
        tiff.AddRange("MM\0*"u8.ToArray());
        U32(8);
        U16(1);
        U16(0x0112);
        U16(3);
        U32(1);
        U16(1);
        U16(0);
        int ifd1 = 8 + 2 + 12 + 4;
        U32(ifd1);
        int thumbnailAt = ifd1 + 2 + (3 * 12) + 4;
        U16(3);
        U16(0x0103);
        U16(3);
        U32(1);
        U16(6);
        U16(0);
        U16(0x0201);
        U16(4);
        U32(1);
        U32(thumbnailAt);
        U16(0x0202);
        U16(4);
        U32(1);
        U32(thumbnail.Length);
        U32(0);
        tiff.AddRange(thumbnail);

        var file = new List<byte> { 0xFF, 0xD8, 0xFF, 0xE1 };
        byte[] length = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(length, (ushort)(2 + 6 + tiff.Count));
        file.AddRange(length);
        file.AddRange("Exif\0\0"u8.ToArray());
        file.AddRange(tiff);
        file.AddRange([0xFF, 0xDA, 0x00, 0x02, 0x00, 0xFF, 0xD9]);
        return [.. file];
    }

    // ftyp heic, a meta box with item 1 (the primary hvc1 image) and item 2 (an hvc1 thumbnail with ispe 32x24 and a
    // thmb reference to item 1), each in one extent of the mdat that follows.
    internal static byte[] HeifWithThumbnail(byte[] thumbnail)
    {
        byte[] primary = "PRIMARY-IMAGE"u8.ToArray();
        byte[] Box(string type, params byte[][] parts)
        {
            int size = 8 + parts.Sum(p => p.Length);
            var box = new List<byte>(size);
            box.AddRange([(byte)(size >> 24), (byte)(size >> 16), (byte)(size >> 8), (byte)size]);
            box.AddRange(Encoding.ASCII.GetBytes(type));
            foreach (byte[] part in parts)
                box.AddRange(part);
            return [.. box];
        }
        byte[] U16(int v) => [(byte)(v >> 8), (byte)v];
        byte[] U32(long v) => [(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v];
        byte[] Ascii(string text) => Encoding.ASCII.GetBytes(text);
        byte[] FullBox = [0, 0, 0, 0];
        byte[] Infe(int id) => Box("infe", [2, 0, 0, 0], U16(id), U16(0), Ascii("hvc1"), [0]);

        byte[] Meta(long dataStart) =>
            Box(
                "meta",
                FullBox,
                Box("hdlr", FullBox, U32(0), Ascii("pict"), new byte[12], [0]),
                Box("pitm", FullBox, U16(1)),
                Box("iinf", FullBox, U16(2), Infe(1), Infe(2)),
                Box(
                    "iloc",
                    FullBox,
                    [0x44, 0x00],
                    U16(2),
                    U16(1),
                    U16(0),
                    U16(1),
                    U32(dataStart),
                    U32(primary.Length),
                    U16(2),
                    U16(0),
                    U16(1),
                    U32(dataStart + primary.Length),
                    U32(thumbnail.Length)
                ),
                Box("iref", FullBox, Box("thmb", U16(2), U16(1), U16(1))),
                Box("iprp", Box("ipco", Box("ispe", FullBox, U32(32), U32(24))), Box("ipma", FullBox, U32(1), U16(2), [1, 0x81]))
            );

        byte[] ftyp = Box("ftyp", Ascii("heic"), U32(0), Ascii("mif1"), Ascii("heic"));
        long start = ftyp.Length + Meta(0).Length + 8;
        return [.. ftyp, .. Meta(start), .. Box("mdat", [.. primary, .. thumbnail])];
    }

    private static void Apply(ConformanceVerdict? verdict)
    {
        switch (verdict)
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }
}

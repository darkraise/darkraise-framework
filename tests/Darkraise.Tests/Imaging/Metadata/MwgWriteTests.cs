using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Containers;
using Darkraise.Imaging.Metadata.Iptc;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// Typed edits written to every block of spec §5 the container holds (A10, A32, A33, A34).
public sealed class MwgWriteTests
{
    private const string ExifNs = "http://ns.adobe.com/exif/1.0/";
    private const string XmpBasic = "http://ns.adobe.com/xap/1.0/";
    private const double Tolerance = 1e-7;

    private static readonly string Description = "Mô tả mới – café ✓";
    private static readonly string Title = "Hồ Tây";
    private static readonly string[] Creators = ["Ann Example", "Bo; \"Quoted\""];
    private static readonly string Copyright = "© 2027 Example";
    private static readonly string[] Keywords = ["alpha", "beta", "γ"];
    private static readonly MetadataDateTime CaptureDate = new(
        new DateTime(2027, 3, 4, 5, 6, 7, DateTimeKind.Unspecified).AddTicks(1_250_000),
        TimeSpan.FromHours(-3.5)
    );
    private static readonly MetadataLocation Location = new("Old Quarter", "Hà Nội", "HN", "Việt Nam");
    private static readonly GpsPosition Gps = new(-33.8567844, -151.2152967, -12.25);

    private static readonly Dictionary<string, MetadataKinds> Capabilities = new()
    {
        ["jpeg"] = MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Iptc,
        ["png"] = MetadataKinds.Exif | MetadataKinds.Xmp,
        ["webp"] = MetadataKinds.Exif | MetadataKinds.Xmp,
        ["gif"] = MetadataKinds.Xmp,
        ["tiff"] = MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Iptc,
        ["heif"] = MetadataKinds.Exif | MetadataKinds.Xmp,
        ["avif"] = MetadataKinds.Exif | MetadataKinds.Xmp,
        ["jxl"] = MetadataKinds.Exif | MetadataKinds.Xmp,
    };

    private static readonly string[] Properties =
    [
        "Description",
        "Title",
        "Creators",
        "Copyright",
        "Keywords",
        "CaptureDate",
        "Location",
        "Gps",
        "Rating",
        "Orientation",
    ];

    // jpeg-full holds every block; makernote-canon is a JPEG with EXIF only, iptc-only one with IPTC only.
    private static readonly string[] Sources =
    [
        "jpeg-full",
        "makernote-canon",
        "iptc-only",
        "png-full",
        "webp-full",
        "gif-xmp",
        "tiff-full",
        "heic-full",
        "avif-full",
        "jxl-box-xyb",
    ];

    public static TheoryData<string, string> SlotRows
    {
        get
        {
            var rows = new TheoryData<string, string>();
            foreach (string source in Sources)
            {
                foreach (string property in Properties)
                {
                    bool ownOrientation = source is "heic-full" or "avif-full" or "jxl-box-xyb";
                    if (!(ownOrientation && property == "Orientation"))
                    {
                        rows.Add(source, property);
                    }
                }
            }

            return rows;
        }
    }

    [Theory]
    [MemberData(nameof(SlotRows))]
    public void Typed_edit_writes_every_slot(string caseId, string property)
    {
        byte[] source = MetadataWriterTests.CaseBytes(caseId);
        MetadataSet before = Read(source);
        var capabilities = Capabilities[before.ContainerId!];
        var slot = Slot(property);

        (byte[] output, MetadataWriteResult result) = Rewrite(source, Edit(property));

        MetadataSet after = Read(output);
        Assert.Empty(result.UnplacedProperties);
        var held = before.Iptc is null ? ~MetadataKinds.Iptc : ~MetadataKinds.None;
        Assert.Equal(slot.Kinds & ~capabilities & held, result.BlocksMapped);
        using IByteSource values = ByteSource.FromMemory(output);
        if (slot.Exif.Count > 0 && (capabilities & MetadataKinds.Exif) != 0)
        {
            Assert.NotNull(after.Exif);
            AssertHolds(property, From(after.Exif, values, null, null), iptc: false);
        }

        if ((capabilities & MetadataKinds.Xmp) != 0)
        {
            Assert.NotNull(after.Xmp);
            AssertHolds(property, From(null, null, after.Xmp, null), iptc: false);
        }

        if (slot.Iptc.Count > 0 && (capabilities & MetadataKinds.Iptc) != 0)
        {
            if (before.Iptc is null)
            {
                Assert.Null(after.Iptc);
            }
            else
            {
                Assert.NotNull(after.Iptc);
                AssertHolds(property, From(null, null, null, after.Iptc), iptc: true);
                var first = after.Iptc.DataSets[0];
                Assert.Equal((1, 90), (first.Record, first.Number));
                Assert.Equal([0x1B, 0x25, 0x47], first.Value.ToArray());
                AssertDigest(output, after);
            }
        }
        else
        {
            Assert.Equal(before.Iptc?.ToBytes(), after.Iptc?.ToBytes());
        }

        AssertHolds(property, after.Properties, iptc: false);
    }

    [Theory]
    [InlineData(14 * 60 + 1)]
    [InlineData(-14 * 60 - 30)]
    public void A_capture_date_offset_past_fourteen_hours_is_refused(int minutes)
    {
        var date = new MetadataDateTime(CaptureDate.Value, TimeSpan.FromMinutes(minutes));

        Assert.Throws<ArgumentOutOfRangeException>(() => new MetadataEdit().SetCaptureDate(date));
    }

    [Fact]
    public void Edit_arguments_are_checked()
    {
        var withSeconds = new MetadataDateTime(CaptureDate.Value, TimeSpan.FromSeconds(3600 + 30));

        Assert.Throws<ArgumentOutOfRangeException>(() => new MetadataEdit().SetCaptureDate(withSeconds));
        Assert.Throws<ArgumentNullException>(() => new MetadataEdit().SetLocation(null!));
        Assert.Throws<ArgumentException>(() => new MetadataEdit().SetIptc(2, 25, ["a", null!]));
        new MetadataEdit().SetCaptureDate(new MetadataDateTime(CaptureDate.Value, TimeSpan.FromHours(-14)));
    }

    [Fact]
    public void Property_without_a_slot_is_unplaced()
    {
        var exifOnly = MetadataKinds.Exif | MetadataKinds.Icc;

        Assert.Equal(0, (int)MwgWriter.Kinds(MwgSlots.Title, exifOnly, hasIptc: true));
        Assert.Equal(0, (int)MwgWriter.Kinds(MwgSlots.Rating, exifOnly, hasIptc: false));
        Assert.Equal(MetadataKinds.Exif, MwgWriter.Kinds(MwgSlots.Description, exifOnly, hasIptc: true));
        Assert.Equal(
            MetadataKinds.Exif | MetadataKinds.Xmp,
            MwgWriter.Kinds(MwgSlots.Description, MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Iptc, hasIptc: false)
        );
        Assert.Equal(
            MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Iptc,
            MwgWriter.Kinds(MwgSlots.Description, MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Iptc, hasIptc: true)
        );
    }

    public static TheoryData<string> OwnOrientationRows => new() { "heic-full", "avif-full", "jxl-box-xyb" };

    [Theory]
    [MemberData(nameof(OwnOrientationRows))]
    public void Orientation_refused(string caseId)
    {
        using IByteSource source = ByteSource.FromMemory(MetadataWriterTests.CaseBytes(caseId));
        using var output = new MemoryStream();

        Assert.Throws<NotSupportedException>(() =>
            MetadataWriter.Rewrite(
                source,
                output,
                new MetadataEdit().SetOrientation(6),
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(0, output.Length);
    }

    [Theory]
    [InlineData("jpeg", "jpeg-full")]
    [InlineData("png", "png-full")]
    [InlineData("webp", "webp-full")]
    [InlineData("jxl", "jxl-box-xyb")]
    public void RemoveGps_reaches_a_block_that_is_not_read(string container, string caseId)
    {
        byte[] without = Rewrite(
            MetadataWriterTests.CaseBytes(caseId),
            new MetadataEdit().RemoveGps().SetDescription("no position")
        ).Output;
        byte[] with = Rewrite(without, new MetadataEdit().SetGps(Gps.Latitude, Gps.Longitude, Gps.Altitude)).Output;
        byte[] coordinate = Stored(Read(with).Exif!.Gps!.Find(ExifTags.GpsLatitude)!);
        (int at, int length) = Block(container, without);
        (int hiddenAt, int hiddenLength) = Block(container, with);
        // The first block is read, save in a JPEG XL file, where the last one is.
        int place = container == "jxl" ? at : at + length;
        byte[] source = [.. without[..place], .. with[hiddenAt..(hiddenAt + hiddenLength)], .. without[place..]];
        if (container == "webp")
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(4), (uint)(source.Length - 8));
        Assert.Null(Read(source).Properties.Gps);
        Assert.True(source.AsSpan().IndexOf(coordinate) >= 0);

        byte[] output = Rewrite(source, new MetadataEdit().RemoveGps()).Output;

        Assert.Equal(without, output);
    }

    [Fact]
    public void RemoveGps_reaches_a_second_xmp_block_of_a_gif()
    {
        byte[] without = Rewrite(
            MetadataWriterTests.CaseBytes("gif-xmp"),
            new MetadataEdit().RemoveGps().SetDescription("no position")
        ).Output;
        byte[] with = Rewrite(
            without,
            new MetadataEdit().SetXmpProperty(ExifNs, "GPSLatitude", XmpProperty.Simple(Latitude))
        ).Output;
        (int at, int length) = Block("gif", without, MetadataKinds.Xmp);
        (int hiddenAt, int hiddenLength) = Block("gif", with, MetadataKinds.Xmp);
        byte[] source = [.. without[..(at + length)], .. with[hiddenAt..(hiddenAt + hiddenLength)], .. without[(at + length)..]];

        AssertPositionGoes(source, without);
    }

    // An extension that the main packet does not name is not read.
    [Fact]
    public void RemoveGps_reaches_an_extended_xmp_segment_that_nothing_names()
    {
        byte[] without = Rewrite(MetadataWriterTests.CaseBytes("jpeg-full"), new MetadataEdit().RemoveGps()).Output;
        byte[] body =
        [
            .. "http://ns.adobe.com/xmp/extension/\0"u8,
            .. "0123456789ABCDEF0123456789ABCDEF"u8,
            0,
            0,
            0,
            (byte)Latitude.Length,
            0,
            0,
            0,
            0,
            .. Encoding.ASCII.GetBytes(Latitude),
        ];
        byte[] segment = [0xFF, 0xE1, 0, (byte)(body.Length + 2), .. body];
        (int at, int length) = Block("jpeg", without, MetadataKinds.Exif);

        AssertPositionGoes([.. without[..(at + length)], .. segment, .. without[(at + length)..]], without);
    }

    // The box behind the one that is read says that its data start past its end.
    [Fact]
    public void RemoveGps_reaches_a_damaged_box_and_keeps_the_one_that_is_read()
    {
        byte[] without = Rewrite(
            MetadataWriterTests.CaseBytes("jxl-box-xyb"),
            new MetadataEdit().RemoveGps().SetDescription("no position")
        ).Output;
        byte[] payload = [0xFF, 0xFF, 0xFF, 0xFF, .. Encoding.ASCII.GetBytes(Latitude)];
        byte[] box = [0, 0, 0, (byte)(payload.Length + 8), .. "Exif"u8, .. payload];
        (int at, int length) = Block("jxl", without, MetadataKinds.Exif);

        AssertPositionGoes([.. without[..(at + length)], .. box, .. without[(at + length)..]], without);
    }

    private const string Latitude = "21,1.71N";

    private static void AssertPositionGoes(byte[] source, byte[] expected)
    {
        Assert.Null(Read(source).Properties.Gps);
        Assert.True(source.AsSpan().IndexOf(Encoding.ASCII.GetBytes(Latitude)) >= 0);

        Assert.Equal(expected, Rewrite(source, new MetadataEdit().RemoveGps()).Output);
    }

    // Where the file's block is, with the header of its container.
    private static (int Offset, int Length) Block(string container, byte[] file, MetadataKinds kind = MetadataKinds.Exif)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        BlockLocation block = MetadataReader
            .Container(container)
            .Read(source, new MetadataReadOptions(), TestContext.Current.CancellationToken)
            .Blocks.Single(b => b.Kind == kind);
        return ((int)block.Offset, (int)(block.Length + (container == "webp" ? block.Length & 1 : 0)));
    }

    public static TheoryData<string> RemoveGpsRows => new() { "tiff-full", "dng-trimmed", "heic-full", "jpeg-full" };

    [Theory]
    [MemberData(nameof(RemoveGpsRows))]
    public void RemoveGps_removes_every_slot(string caseId)
    {
        byte[] source = MetadataWriterTests.CaseBytes(caseId);
        // No corpus XMP holds GPS, and dng-trimmed and heic-full hold no EXIF coordinates: the typed edit adds both;
        // the other two keep their own EXIF GPS IFD and get raw XMP coordinates.
        var seed = caseId is "dng-trimmed" or "heic-full"
            ? new MetadataEdit().SetGps(Gps.Latitude, Gps.Longitude, Gps.Altitude)
            : new MetadataEdit()
                .SetXmpProperty(ExifNs, "GPSLatitude", XmpProperty.Simple("21,1.71N"))
                .SetXmpProperty(ExifNs, "GPSLongitude", XmpProperty.Simple("105,51.252E"));
        source = Rewrite(source, seed).Output;

        MetadataSet before = Read(source);
        Assert.NotNull(before.Exif?.Gps);
        Assert.Contains(before.Xmp!.Properties, IsXmpGps);
        byte[][] needles =
        [
            .. before.Exif.Gps.Entries.Where(e => e.Tag is ExifTags.GpsLatitude or ExifTags.GpsLongitude).Select(Stored),
        ];
        Assert.Equal(2, needles.Length);
        Assert.All(needles, needle => Assert.True(source.AsSpan().IndexOf(needle) >= 0));

        byte[] output = Rewrite(source, new MetadataEdit().RemoveGps()).Output;

        MetadataSet after = Read(output);
        Assert.Null(after.Exif!.Gps);
        Assert.Null(after.Exif.Ifd0.Find(ExifTags.GpsIfd));
        Assert.DoesNotContain(after.Xmp?.Properties ?? [], IsXmpGps);
        Assert.Null(after.Properties.Gps);
        foreach (byte[] needle in needles)
        {
            Assert.True(output.AsSpan().IndexOf(needle) < 0, "A removed GPS coordinate is still in the output.");
        }

        if (before.ContainerId == "tiff")
        {
            // A32: the GPS IFD's table and values, the old IFD0 table and the old XMP packet are unreferenced.
            var tiff = new ClassicTiff(source);
            uint gps = tiff.Value(tiff.Ifd0, ExifTags.GpsIfd);
            AssertZeros(output, tiff.Table(gps));
            foreach (var range in tiff.OutOfLine(gps))
            {
                AssertZeros(output, range);
            }

            AssertZeros(output, tiff.Table(tiff.Ifd0));
            AssertZeros(output, tiff.OutOfLine(tiff.Ifd0, ExifTags.Xmp));
        }
        else if (before.ContainerId == "heif")
        {
            // A32: the old Exif and XMP item extents, moved by the meta box's growth, are zeros.
            var blocks = Scan(source).Blocks;
            long delta = MetaSize(output) - MetaSize(source);
            foreach (var block in blocks.Where(b => b.Kind is MetadataKinds.Exif or MetadataKinds.Xmp))
            {
                AssertZeros(output, (block.Offset + delta, block.Offset + delta + block.Length));
            }
        }
    }

    public static TheoryData<string> UnparsedRows =>
        new() { "xmp-unparsed", "exif-unparsed", "gps-loop", "extended-xmp-md5", "exif-unparsed-remove-gps" };

    [Theory]
    [MemberData(nameof(UnparsedRows))]
    public void Typed_edit_on_unparsed_block(string row)
    {
        (byte[] file, MetadataKinds kind, MetadataEdit edit) = row switch
        {
            "xmp-unparsed" => (MetadataWriterTests.CaseBytes("bad-xmp-xml"), MetadataKinds.Xmp, new MetadataEdit().SetRating(3)),
            "exif-unparsed" => (
                MetadataWriterTests.CaseBytes("bad-exif-not-tiff"),
                MetadataKinds.Exif,
                new MetadataEdit().SetDescription("x")
            ),
            "gps-loop" => (
                MetadataWriterTests.GpsPointerToIfd0(MetadataWriterTests.CaseBytes("jpeg-full")),
                MetadataKinds.Exif,
                new MetadataEdit().SetDescription("x")
            ),
            "exif-unparsed-remove-gps" => (
                MetadataWriterTests.CaseBytes("bad-exif-not-tiff"),
                MetadataKinds.Exif,
                new MetadataEdit().RemoveGps()
            ),
            _ => (
                MetadataWriterTests.CorruptExtendedXmp(MetadataWriterTests.CaseBytes("jpeg-extended-xmp")),
                MetadataKinds.Xmp,
                new MetadataEdit().SetRating(3)
            ),
        };

        (byte[] output, MetadataWriteResult result) = Rewrite(file, edit, replaceUnreadable: true);

        Assert.Equal(kind, result.ReplacedBlocks & kind);
        MetadataSet after = Read(output);
        if (kind == MetadataKinds.Xmp)
        {
            Assert.Equal(3, after.Properties.Rating);
            Assert.False(after.Xmp!.IsIncomplete);
        }
        else if (row == "exif-unparsed-remove-gps")
        {
            // Nothing of the block was read, so the replacement is no block: the unreadable bytes are not carried.
            Assert.Null(after.Exif);
            Assert.DoesNotContain(Scan(output).Blocks, b => b.Kind == MetadataKinds.Exif);
        }
        else
        {
            Assert.Equal("x", after.Properties.Description);
            Assert.False(after.Exif!.IsIncomplete);
        }
    }

    [Fact]
    public void No_time_stamp()
    {
        foreach (string caseId in (string[])["makernote-canon", "jpeg-full", "tiff-full"])
        {
            byte[] source = MetadataWriterTests.CaseBytes(caseId);
            MetadataSet before = Read(source);
            var edit = new MetadataEdit().SetDescription("Stable").SetRating(2).SetCaptureDate(CaptureDate);

            byte[] first = Rewrite(source, edit).Output;
            byte[] second = Rewrite(source, edit).Output;

            Assert.Equal(first, second);
            MetadataSet after = Read(first);
            foreach (string name in (string[])["MetadataDate", "ModifyDate"])
            {
                Assert.Equal(before.Xmp?.Get(XmpBasic, name)?.Value, after.Xmp!.Get(XmpBasic, name)?.Value);
            }

            Assert.Equal(DateTime(before), DateTime(after));
            Assert.Equal(before.Properties.ModifyDate, after.Properties.ModifyDate);
        }

        static string? DateTime(MetadataSet set) =>
            set.Exif?.Ifd0.Find(ExifTags.DateTime) is { } entry && entry.TryGetAscii(out string text) ? text : null;
    }

    private static MetadataEdit Edit(string property) =>
        property switch
        {
            "Description" => new MetadataEdit().SetDescription(Description),
            "Title" => new MetadataEdit().SetTitle(Title),
            "Creators" => new MetadataEdit().SetCreators(Creators),
            "Copyright" => new MetadataEdit().SetCopyright(Copyright),
            "Keywords" => new MetadataEdit().SetKeywords(Keywords),
            "CaptureDate" => new MetadataEdit().SetCaptureDate(CaptureDate),
            "Location" => new MetadataEdit().SetLocation(Location),
            "Gps" => new MetadataEdit().SetGps(Gps.Latitude, Gps.Longitude, Gps.Altitude),
            "Rating" => new MetadataEdit().SetRating(-1),
            _ => new MetadataEdit().SetOrientation(6),
        };

    private static MwgSlot Slot(string property) => MwgSlots.All.Single(s => s.Property == property);

    // The properties one block alone gives.
    private static MetadataProperties From(ExifData? exif, IByteSource? values, XmpPacket? xmp, IptcData? iptc) =>
        MwgReader.Read(exif, values, 1 << 20, xmp, iptc, IptcDigestState.None, null, []);

    private static void AssertHolds(string property, MetadataProperties read, bool iptc)
    {
        switch (property)
        {
            case "Description":
                Assert.Equal(Description, read.Description);
                break;
            case "Title":
                Assert.Equal(Title, read.Title);
                break;
            case "Creators":
                Assert.Equal(Creators, read.Creators);
                break;
            case "Copyright":
                Assert.Equal(Copyright, read.Copyright);
                break;
            case "Keywords":
                Assert.Equal(Keywords, read.Keywords);
                break;
            case "CaptureDate":
                // IIM stores whole seconds.
                var expected = iptc
                    ? CaptureDate with
                    {
                        Value = CaptureDate.Value.AddTicks(-(CaptureDate.Value.Ticks % TimeSpan.TicksPerSecond)),
                    }
                    : CaptureDate;
                Assert.Equal(expected, read.CaptureDate);
                break;
            case "Location":
                Assert.Equal(Location, read.Location);
                break;
            case "Gps":
                var gps = Assert.NotNull(read.Gps);
                Assert.Equal(Gps.Latitude, gps.Latitude, Tolerance);
                Assert.Equal(Gps.Longitude, gps.Longitude, Tolerance);
                Assert.Equal(Gps.Altitude!.Value, gps.Altitude!.Value, Tolerance);
                break;
            case "Rating":
                Assert.Equal(-1, read.Rating);
                break;
            default:
                Assert.Equal(6, read.Orientation);
                break;
        }
    }

    // The Photoshop resources' 0x0425 digest is the MD5 of their 0x0404 IPTC block.
    private static void AssertDigest(byte[] output, MetadataSet after)
    {
        byte[] resources;
        if (after.ContainerId == "jpeg")
        {
            byte[] signature = "Photoshop 3.0\0"u8.ToArray();
            (long offset, int body) = MetadataWriterTests.Segment(output, signature);
            int length = BinaryPrimitives.ReadUInt16BigEndian(output.AsSpan((int)offset + 2)) - 2;
            resources = output.AsSpan(body + signature.Length, length - signature.Length).ToArray();
        }
        else
        {
            if (after.Exif!.Ifd0.Find(ExifTags.PhotoshopResources) is not { } entry)
            {
                return;
            }

            using IByteSource values = ByteSource.FromMemory(output);
            resources = entry.IsDeferred ? entry.ReadValue(values) : entry.Value.ToArray();
        }

        var irb = IrbBlock.Parse(resources);
        var iim = irb.Get(0x0404);
        if (iim is null && after.ContainerId != "jpeg")
        {
            return;
        }

        Assert.NotNull(iim);
        Assert.Equal(IrbBlock.Digest(iim.Value.Span), irb.Get(0x0425)!.Value.ToArray());
        Assert.Equal(after.Iptc!.ToBytes(), iim.Value.ToArray());
    }

    private static bool IsXmpGps(XmpProperty property) =>
        property.Namespace == ExifNs && property.Name.StartsWith("GPS", StringComparison.Ordinal);

    // An entry's value as stored in the source, in the block's byte order.
    private static byte[] Stored(ExifEntry entry) => entry.Value.ToArray();

    private static void AssertZeros(byte[] output, (long Start, long End) range)
    {
        int at = output.AsSpan((int)range.Start, (int)(range.End - range.Start)).IndexOfAnyExcept((byte)0);
        Assert.True(at < 0, $"Byte {range.Start + at} of the range {range.Start}..{range.End} is not zero.");
    }

    // The top-level meta box's size.
    private static long MetaSize(byte[] file)
    {
        long at = 0;
        while (at + 8 <= file.Length)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan((int)at));
            if (size == 1)
            {
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan((int)at + 8));
            }

            if (file.AsSpan((int)at + 4, 4).SequenceEqual("meta"u8))
            {
                return size;
            }

            at += size == 0 ? file.Length - at : size;
        }

        throw new InvalidOperationException("The file has no meta box.");
    }

    private static ContainerScan Scan(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Scan(source, new MetadataReadOptions(), TestContext.Current.CancellationToken);
    }

    private static (byte[] Output, MetadataWriteResult Result) Rewrite(
        byte[] file,
        MetadataEdit edit,
        bool replaceUnreadable = false
    )
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var output = new MemoryStream();
        var result = MetadataWriter.Rewrite(
            source,
            output,
            edit,
            new MetadataWriteOptions { ReplaceUnreadableBlocks = replaceUnreadable },
            TestContext.Current.CancellationToken
        );
        return (output.ToArray(), result);
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    // A classic TIFF's directories, read from its bytes.
    private sealed class ClassicTiff(byte[] file)
    {
        private readonly bool _little = file[0] == (byte)'I';

        public uint Ifd0 => U32(4);

        public (long Start, long End) Table(uint offset) => (offset, offset + 2L + (12L * U16((int)offset)) + 4);

        public uint Value(uint offset, ushort tag) => U32(Entry(offset, tag) + 8);

        // The out-of-line value ranges of every entry of the directory.
        public IEnumerable<(long Start, long End)> OutOfLine(uint offset)
        {
            int count = U16((int)offset);
            for (int i = 0; i < count; i++)
            {
                if (Range((int)offset + 2 + (12 * i)) is { } range)
                {
                    yield return range;
                }
            }
        }

        public (long Start, long End) OutOfLine(uint offset, ushort tag) =>
            Range(Entry(offset, tag)) ?? throw new InvalidOperationException($"Tag {tag} is stored in its entry.");

        private (long Start, long End)? Range(int entry)
        {
            long size = (long)U32(entry + 4) * TiffSize(U16(entry + 2));
            return size > 4 ? (U32(entry + 8), U32(entry + 8) + size) : null;
        }

        private int Entry(uint offset, ushort tag)
        {
            int count = U16((int)offset);
            for (int i = 0; i < count; i++)
            {
                int at = (int)offset + 2 + (12 * i);
                if (U16(at) == tag)
                {
                    return at;
                }
            }

            throw new InvalidOperationException($"The directory at {offset} has no tag {tag}.");
        }

        private static int TiffSize(ushort type) =>
            type switch
            {
                3 or 8 => 2,
                4 or 9 or 11 or 13 => 4,
                5 or 10 or 12 => 8,
                _ => 1,
            };

        private ushort U16(int at) =>
            _little
                ? BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at))
                : BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at));

        private uint U32(int at) =>
            _little
                ? BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at))
                : BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));
    }
}

using System.Text;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.Imaging.Tests.Conformance;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// Where Properties takes orientation from (spec §5, A34) and the properties ExifTool's MWG module has no composite for.
public sealed class MwgReadTests
{
    private static readonly Lazy<MetadataCorpus> Corpus = new(MetadataCorpus.Load);

    [Fact]
    public void Orientation_sources()
    {
        MetadataReadCase irot = Corpus.Value.Case("heic-irot-disagree");
        MetadataSet heif = Read(irot);
        Assert.NotNull(irot.Orientation);
        Assert.Equal(irot.Orientation, heif.Properties.Orientation);
        Assert.NotEqual(irot.Orientation, ExifOrientation(heif));
        Assert.Single(heif.Warnings, w => w.Kind == MetadataWarningKind.Orientation);

        using (IByteSource plain = ByteSource.FromMemory(MetadataReadConformanceTests.HeifWithThumbnail([1, 2, 3])))
        {
            MetadataSet set = MetadataReader.Read(plain, cancellationToken: TestContext.Current.CancellationToken);
            Assert.Equal(1, set.Properties.Orientation);
            Assert.DoesNotContain(set.Warnings, w => w.Kind == MetadataWarningKind.Orientation);
        }

        MetadataReadCase xyb = Corpus.Value.Case("jxl-box-xyb");
        MetadataSet jxl = Read(xyb);
        Assert.NotNull(xyb.Jxl);
        Assert.NotEqual(xyb.Jxl.Orientation, ExifOrientation(jxl));
        Assert.Equal(xyb.Jxl.Orientation, jxl.Properties.Orientation);
        Assert.Single(jxl.Warnings, w => w.Kind == MetadataWarningKind.Orientation);
    }

    // irot is anticlockwise; with imir about the vertical axis associated first (mirrored before rotating, as EXIF's
    // mirrored values are), each row is the generator's clockwise table: 0 -> 1/2, 90 -> 6/7, 180 -> 3/4, 270 -> 8/5.
    [Theory]
    [InlineData(0, false, 1)]
    [InlineData(90, false, 8)]
    [InlineData(180, false, 3)]
    [InlineData(270, false, 6)]
    [InlineData(0, true, 2)]
    [InlineData(90, true, 5)]
    [InlineData(180, true, 4)]
    [InlineData(270, true, 7)]
    public void Irot_table(int anticlockwise, bool mirrored, int expected)
    {
        HeifProperty[] transforms = mirrored ? [new HeifImir(0), new HeifIrot(anticlockwise)] : [new HeifIrot(anticlockwise)];

        Assert.Equal(expected, MwgReader.HeifOrientation(transforms));
    }

    // ISO/IEC 23008-12 applies transformative properties in association order: a mirror after the rotation, or about
    // the horizontal axis, is another EXIF value than the table's.
    [Fact]
    public void Heif_transforms_apply_in_association_order()
    {
        Assert.Equal(1, MwgReader.HeifOrientation([]));
        Assert.Equal(7, MwgReader.HeifOrientation([new HeifIrot(90), new HeifImir(0)]));
        Assert.Equal(4, MwgReader.HeifOrientation([new HeifImir(1)]));
        Assert.Equal(2, MwgReader.HeifOrientation([new HeifIrot(180), new HeifImir(1)]));
    }

    [Fact]
    public void Gps_and_camera_from_exif()
    {
        MetadataProperties properties = Read(Corpus.Value.Case("jpeg-full")).Properties;

        Assert.NotNull(properties.Gps);
        GpsPosition gps = properties.Gps.Value;
        Assert.Equal(21 + 1 / 60.0 + 42.6 / 3600, gps.Latitude, 9);
        Assert.Equal(105 + 51 / 60.0 + 15.12 / 3600, gps.Longitude, 9);
        Assert.Equal(12.5, gps.Altitude);
        Assert.Equal(
            new CameraInfo(
                "Darkraise",
                "Corpus One",
                "Prime 35",
                null,
                new ExifRational(1, 250),
                new ExifRational(14, 5),
                200,
                new ExifRational(35, 1),
                "metadata_generate",
                null,
                null
            ),
            properties.Camera
        );
        Assert.Equal("Dawn", properties.Title);
    }

    // ExifTool counts IPTC as the file's own only in a JPEG's APP13, a TIFF's IPTC-NAA tag or a block given to Parse:
    // IPTC in a PNG raw profile or a TIFF's Photoshop resources stays in Iptc and feeds no property.
    [Fact]
    public void Nonstandard_iptc_feeds_no_property()
    {
        MetadataSet png = Read(Corpus.Value.Case("png-raw-profiles"));
        Assert.Equal(["raw"], png.Iptc!.GetStrings(2, 25));
        Assert.Empty(png.Properties.Keywords);

        byte[] iim = [0x1C, 0x02, 0x19, 0x00, 0x04, .. "kept"u8];
        byte[] irb = [.. "8BIM"u8, 0x04, 0x04, 0x00, 0x00, 0x00, 0x00, 0x00, (byte)iim.Length, .. iim];
        MetadataSet resources = ReadBytes(TiffWithBlock(34377, irb));
        Assert.Equal(["kept"], resources.Iptc!.GetStrings(2, 25));
        Assert.Empty(resources.Properties.Keywords);

        MetadataSet naa = ReadBytes(TiffWithBlock(33723, iim));
        Assert.Equal(["kept"], naa.Properties.Keywords);

        MetadataSet parsed = MetadataReader.Parse(new Darkraise.Imaging.Codecs.ImageMetadata(Iptc: iim));
        Assert.Equal(["kept"], parsed.Properties.Keywords);
    }

    // Dates are ASCII digits only: Arabic-Indic digits match \\d but do not parse, so they read as no date.
    [Fact]
    public void Non_ascii_digits_read_as_no_date()
    {
        byte[] xmp = Encoding.UTF8.GetBytes(
            "<x:xmpmeta xmlns:x=\"adobe:ns:meta/\"><rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\">"
                + "<rdf:Description rdf:about=\"\" xmlns:xmp=\"http://ns.adobe.com/xap/1.0/\">"
                + "<xmp:CreateDate>\u0662\u0660\u0662\u0664-01-01T10:00:00</xmp:CreateDate>"
                + "</rdf:Description></rdf:RDF></x:xmpmeta>"
        );
        byte[] date = Encoding.UTF8.GetBytes("\u0662\u0660\u0662\u0664");
        byte[] iim = [0x1C, 0x02, 0x37, 0x00, (byte)date.Length, .. date];

        MetadataSet set = MetadataReader.Parse(new Darkraise.Imaging.Codecs.ImageMetadata(Xmp: xmp, Iptc: iim));

        Assert.Null(set.Properties.CreateDate);
        Assert.Null(set.Properties.CaptureDate);
    }

    // A little-endian TIFF whose IFD0 holds one UNDEFINED entry with the block as its value.
    private static byte[] TiffWithBlock(ushort tag, byte[] block)
    {
        byte[] head = [0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00, 0x01, 0x00];
        byte[] entry =
        [
            (byte)tag,
            (byte)(tag >> 8),
            0x07,
            0x00,
            (byte)block.Length,
            (byte)(block.Length >> 8),
            0x00,
            0x00,
            26,
            0x00,
            0x00,
            0x00,
        ];
        return [.. head, .. entry, 0x00, 0x00, 0x00, 0x00, .. block];
    }

    private static MetadataSet ReadBytes(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static MetadataSet Read(MetadataReadCase row)
    {
        using IByteSource source = ByteSource.FromFile(MetadataCorpus.Path(row.File));
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static int? ExifOrientation(MetadataSet set) =>
        set.Exif?.Ifd0.Find(ExifTags.Orientation) is { } entry && entry.TryGetUInt16s(out ushort[] values) ? values[0] : null;
}

using System.Buffers.Binary;
using System.Collections.Immutable;
using System.Security.Cryptography;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Color;
using Darkraise.Imaging.Documents;
using Darkraise.Imaging.Formats;
using Darkraise.Imaging.Formats.Export;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Pixels;
using Darkraise.Imaging.Primitives;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// Export through MetadataFilter (spec §7, A22, A23, A33, A37). In the VerificationHooks collection because an export
// is an atomic write, which an armed fault injection counts.
[Collection("VerificationHooks")]
public sealed class ExportMetadataTests
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";
    private const string ExifNs = "http://ns.adobe.com/exif/1.0/";
    private const string Photoshop = "http://ns.adobe.com/photoshop/1.0/";
    private const string IptcCore = "http://iptc.org/std/Iptc4xmpCore/1.0/xmlns/";
    private const string IptcExt = "http://iptc.org/std/Iptc4xmpExt/2008-02-29/";
    private const string XmpRights = "http://ns.adobe.com/xap/1.0/rights/";
    private const string Dji = "http://www.dji.com/drone-dji/1.0/";

    private static readonly SizeI Size = new(16, 16);

    private static readonly (string Ns, string Name)[] LocationXmp =
    [
        (IptcCore, "Location"),
        (IptcCore, "CountryCode"),
        (Photoshop, "City"),
        (Photoshop, "State"),
        (Photoshop, "Country"),
        (IptcExt, "LocationCreated"),
        (IptcExt, "LocationShown"),
    ];

    private static readonly (byte Record, byte Number)[] LocationIptc =
    [
        (2, 26),
        (2, 27),
        (2, 90),
        (2, 92),
        (2, 95),
        (2, 100),
        (2, 101),
    ];

    // Recorded from the export before MetadataFilter replaced its block selection (PNG re-expressed as its inflated hash
    // of the same bytes).
    private static readonly string[] Pinned =
    [
        "jpeg Preserve 9dfe341eaae9cf4d945d807b544259546058bae74c56102398ad1781d605da84",
        "jpeg StripAll 8f84ebce87544c093b0322a072920fef51f1110912ca4e6beb3bc3ba2df3c040",
        "png Preserve 1da8c1cdbcd41457484dbfd705902cc9f942de05c435f126076a97eb76e01f73",
        "png StripAll c1276e71a6033adcc198fae96c86d115407d9318162810161a963bde78e3afe9",
        "webp Preserve 828515f5df5f97b8ae485661fa5b33e7cb62e4427f740b08a8338898e123a063",
        "webp StripAll 1aa31109cd00431b990de184e5fef3ac408829c56a443393365129d4f5a16574",
    ];

    private static readonly (string Format, FormatOptions Options)[] Formats =
    [
        ("jpeg", new JpegOptions(90, ChromaSubsampling.Y420)),
        ("png", new PngOptions(PixelDepthOption.Bpc8, Alpha: true)),
        ("webp", new WebPOptions(Lossless: true, Quality: 100)),
    ];

    private static readonly FormatOptions Jpeg = new JpegOptions(90, ChromaSubsampling.Y420);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<MetadataPolicy> Policies =>
        [MetadataPolicy.Preserve, MetadataPolicy.StripLocation, MetadataPolicy.CopyrightOnly, MetadataPolicy.StripAll];

    public static TheoryData<string> UnparsedRows => ["xmp-unparsed", "exif-unparsed", "gps-loop", "extended-xmp-md5"];

    [Fact]
    public async Task StripLocation_removes_location()
    {
        ImageMetadata source = Full();
        MetadataSet before = MetadataReader.Parse(source);
        Assert.NotNull(before.Exif!.Gps);
        Assert.NotNull(before.Exif.MakerNote);
        Assert.NotNull(before.Exif.Ifd1);
        Assert.All(LocationXmp, p => Assert.NotNull(before.Xmp!.Get(p.Ns, p.Name)));
        Assert.All(LocationIptc, d => Assert.NotEmpty(before.Iptc!.GetStrings(d.Record, d.Number)));

        var (bytes, _) = await ExportAsync(Document(source), "jpeg", Jpeg, MetadataPolicy.StripLocation);

        MetadataSet after = Read(bytes);
        ExifData exif = after.Exif!;
        Assert.Null(exif.Gps);
        Assert.Null(exif.MakerNote);
        Assert.Null(exif.Ifd1);
        Assert.Equal(Tags(before.Exif.Ifd0).Where(t => t != ExifTags.GpsIfd), Tags(exif.Ifd0));
        Assert.Equal(Tags(before.Exif.ExifIfd!).Where(t => t != ExifTags.MakerNote), Tags(exif.ExifIfd!));
        Assert.Equal(Tags(before.Exif.Interop!), Tags(exif.Interop!));
        Assert.DoesNotContain(
            after.Xmp!.Properties,
            p => p.Name.StartsWith("GPS", StringComparison.Ordinal) || p.Name.StartsWith("Gps", StringComparison.Ordinal)
        );
        Assert.Equal(
            Names(before.Xmp!)
                .Where(p => !LocationXmp.Contains(p) && !p.Name.StartsWith("GPS", StringComparison.Ordinal))
                .Where(p => !p.Name.StartsWith("Gps", StringComparison.Ordinal)),
            Names(after.Xmp)
        );
        Assert.Equal(DataSets(before.Iptc!).Where(d => !LocationIptc.Contains(d)), DataSets(after.Iptc!));
    }

    [Fact]
    public async Task CopyrightOnly_keeps_rights()
    {
        ImageMetadata source = Full();

        var (bytes, _) = await ExportAsync(Document(source), "jpeg", Jpeg, MetadataPolicy.CopyrightOnly);

        MetadataSet after = Read(bytes);
        ExifData exif = after.Exif!;
        Assert.Equal([ExifTags.Artist, ExifTags.Copyright], Tags(exif.Ifd0));
        Assert.Null(exif.ExifIfd);
        Assert.Null(exif.Gps);
        Assert.Null(exif.Ifd1);
        Assert.Null(exif.MakerNote);
        (string, string)[] rights =
        [
            (Dc, "creator"),
            (Dc, "rights"),
            (IptcCore, "CreatorContactInfo"),
            (Photoshop, "Credit"),
            (XmpRights, "Marked"),
            (XmpRights, "UsageTerms"),
        ];
        List<(string Ns, string Name)> kept = Names(after.Xmp!);
        Assert.All(kept, p => Assert.True(p.Ns == XmpRights || rights.Contains(p), p.ToString()));
        Assert.All(rights, p => Assert.Contains(p, kept));
        Assert.All(DataSets(after.Iptc!), d => Assert.True(d.Record == 1 || d is (2, 0) or (2, 80) or (2, 110) or (2, 116)));
        Assert.Equal(MetadataReader.Parse(source).Iptc!.GetStrings(2, 80), after.Iptc!.GetStrings(2, 80));
        Assert.Equal(["Agency"], after.Iptc.GetStrings(2, 110));
        Assert.NotEmpty(after.Iptc.GetStrings(2, 116));
        Assert.NotNull(after.Icc);

        var (converted, _) = await ExportAsync(
            Document(source),
            "jpeg",
            Jpeg,
            MetadataPolicy.CopyrightOnly,
            ExportColorMode.ConvertToSRgb
        );
        Assert.Null(Read(converted).Icc);
    }

    [Theory]
    [MemberData(nameof(Policies))]
    public async Task Ifd1_removed(MetadataPolicy policy)
    {
        var (bytes, _) = await ExportAsync(Document(Full()), "jpeg", Jpeg, policy);

        MetadataSet after = Read(bytes);
        Assert.Null(after.Exif?.Ifd1);
        Assert.Empty(after.Thumbnails);
    }

    [Theory]
    [MemberData(nameof(UnparsedRows))]
    public async Task Unparsed_blocks(string row)
    {
        var (file, kind) = row switch
        {
            "xmp-unparsed" => (MetadataWriterTests.CaseBytes("bad-xmp-xml"), MetadataKinds.Xmp),
            "exif-unparsed" => (MetadataWriterTests.CaseBytes("bad-exif-not-tiff"), MetadataKinds.Exif),
            "gps-loop" => (MetadataWriterTests.GpsPointerToIfd0(MetadataWriterTests.CaseBytes("jpeg-full")), MetadataKinds.Exif),
            _ => (MetadataWriterTests.CorruptExtendedXmp(MetadataWriterTests.CaseBytes("jpeg-extended-xmp")), MetadataKinds.Xmp),
        };
        ImageMetadata blocks = Read(file).ToBlocks();
        byte[] stored = (kind == MetadataKinds.Exif ? blocks.Exif : blocks.Xmp)!;

        var (kept, keptWarnings) = await ExportAsync(Document(blocks), "jpeg", Jpeg, MetadataPolicy.Preserve);
        var (dropped, droppedWarnings) = await ExportAsync(Document(blocks), "jpeg", Jpeg, MetadataPolicy.StripLocation);

        ImageMetadata keptBlocks = Read(kept).ToBlocks();
        Assert.Equal(kind == MetadataKinds.Exif ? ExifOrientation.Stamp(stored, 1) : stored, Block(keptBlocks, kind));
        OperationWarning unreadable = Assert.Single(keptWarnings, w => w.Code == "export.metadata-unreadable");
        Assert.Contains(kind.ToString(), unreadable.Message, StringComparison.Ordinal);
        Assert.Null(Block(Read(dropped).ToBlocks(), kind));
        Assert.Contains(
            droppedWarnings,
            w => w.Code == "export.metadata-not-carried" && w.Message.Contains(kind.ToString(), StringComparison.Ordinal)
        );
    }

    [Fact]
    public async Task Extended_xmp_export()
    {
        ImageMetadata blocks = Read(MetadataWriterTests.CaseBytes("jpeg-extended-xmp")).ToBlocks();
        Assert.True(blocks.Xmp!.Length > 65_502);

        var (bytes, warnings) = await ExportAsync(Document(blocks), "jpeg", Jpeg, MetadataPolicy.Preserve);
        var (withoutXmp, _) = await ExportAsync(Document(blocks with { Xmp = null }), "jpeg", Jpeg, MetadataPolicy.Preserve);

        Assert.DoesNotContain(warnings, w => w.Code == "export.metadata-not-carried");
        Assert.Equal(blocks.Xmp, Read(bytes).ToBlocks().Xmp);
        Assert.Equal(FromSos(withoutXmp), FromSos(bytes));
    }

    [Fact]
    public async Task Metadata_export_bytes_unchanged()
    {
        ImageMetadata blocks = Read(MetadataWriterTests.CaseBytes("jpeg-full")).ToBlocks();
        Assert.Null(MetadataReader.Parse(blocks).Exif!.Ifd1);
        var metadata = Document(blocks);
        var actual = new List<string>();
        foreach (var (format, options) in Formats)
        {
            foreach (var policy in new[] { MetadataPolicy.Preserve, MetadataPolicy.StripAll })
            {
                var (bytes, _) = await ExportAsync(metadata, format, options, policy);
                // A PNG is hashed inflated: the deflate bytes the runtime's zlib chooses are not the metadata's.
                string hash = MetadataRewriteCorpus.Hash(bytes, format == "png" ? "inflated" : "sha256");
                actual.Add($"{format} {policy} {hash}");
            }
        }

        Assert.Equal(Pinned, actual);
    }

    // jpeg-full's blocks with every location property spec §7 names, more rights properties, a maker note and an IFD1.
    private static ImageMetadata Full()
    {
        ImageMetadata blocks = Read(MetadataWriterTests.CaseBytes("jpeg-full")).ToBlocks();
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Exif, ExifTags.MakerNote, 7, 8, "VENDOR\0\0"u8.ToArray())
            .SetExifEntry(ExifIfdKind.Ifd1, ExifTags.Compression, 3, 1, [0, 6])
            .SetExifEntry(ExifIfdKind.Ifd1, ExifTags.XResolution, 5, 1, [0, 0, 0, 72, 0, 0, 0, 1])
            .SetXmpProperty(ExifNs, "GPSLatitude", XmpProperty.Simple("51,30.0N"))
            .SetXmpProperty(ExifNs, "GPSLongitude", XmpProperty.Simple("0,7.5W"))
            .SetXmpProperty(Dji, "GpsLatitude", XmpProperty.Simple("51.5"))
            .SetXmpProperty(IptcCore, "CountryCode", XmpProperty.Simple("GB"))
            .SetXmpProperty(IptcExt, "LocationCreated", XmpProperty.Array(XmpPropertyKind.Bag, [XmpProperty.Simple("Here")]))
            .SetXmpProperty(IptcExt, "LocationShown", XmpProperty.Array(XmpPropertyKind.Bag, [XmpProperty.Simple("There")]))
            .SetXmpProperty(Photoshop, "Credit", XmpProperty.Simple("Agency"))
            .SetXmpProperty(XmpRights, "Marked", XmpProperty.Simple("True"))
            .SetXmpProperty(XmpRights, "UsageTerms", XmpProperty.LangAlt("Licensed"))
            .SetXmpProperty(IptcCore, "CreatorContactInfo/Iptc4xmpCore:CiEmailWork", XmpProperty.Simple("a@example.com"))
            .SetIptc(2, 26, ["GBR-LDN"])
            .SetIptc(2, 27, ["London"])
            .SetIptc(2, 100, ["GBR"])
            .SetIptc(2, 110, ["Agency"]);
        return MetadataWriter.Apply(blocks, edit, "jpeg");
    }

    private static List<ushort> Tags(ExifDirectory directory) => [.. directory.Entries.Select(e => e.Tag)];

    private static List<(string Ns, string Name)> Names(XmpPacket packet) =>
        [.. packet.Properties.Select(p => (p.Namespace, p.Name))];

    private static List<(byte Record, byte Number)> DataSets(IptcData iptc) =>
        [.. iptc.DataSets.Select(d => (d.Record, d.Number)).Where(d => d != (1, 90))];

    private static byte[]? Block(ImageMetadata blocks, MetadataKinds kind) =>
        kind == MetadataKinds.Exif ? blocks.Exif : blocks.Xmp;

    // The JPEG from its first SOS marker on.
    private static byte[] FromSos(byte[] jpeg)
    {
        for (int i = 2; i + 1 < jpeg.Length; i++)
        {
            if (jpeg[i] == 0xFF && jpeg[i + 1] == 0xDA)
            {
                return jpeg[i..];
            }
        }

        throw new InvalidOperationException("The JPEG has no SOS marker.");
    }

    [Fact]
    public async Task An_exif_over_a_structural_cap_is_unreadable_and_the_export_succeeds()
    {
        byte[] exif = ExifWithSubIfds(257);
        var blocks = new ImageMetadata(Exif: exif);
        Assert.Throws<ImageLimitExceededException>(() => MetadataReader.Parse(blocks));

        var (kept, keptWarnings) = await ExportAsync(Document(blocks), "jpeg", Jpeg, MetadataPolicy.Preserve);
        var (dropped, droppedWarnings) = await ExportAsync(Document(blocks), "jpeg", Jpeg, MetadataPolicy.StripLocation);

        // The module refuses to read the kept block, so the bytes are found in the file instead.
        Assert.True(kept.AsSpan().IndexOf(ExifOrientation.Stamp(exif, 1)) > 0);
        OperationWarning unreadable = Assert.Single(keptWarnings, w => w.Code == "export.metadata-unreadable");
        Assert.Contains("Exif", unreadable.Message, StringComparison.Ordinal);
        Assert.True(dropped.AsSpan().IndexOf("Exif\0\0"u8) < 0);
        Assert.Contains(
            droppedWarnings,
            w => w.Code == "export.metadata-not-carried" && w.Message.Contains("Exif", StringComparison.Ordinal)
        );
    }

    // A little-endian EXIF whose IFD0 holds one SubIFDs entry naming count IFDs, every offset pointing at IFD0.
    private static byte[] ExifWithSubIfds(int count)
    {
        var bytes = new byte[8 + 2 + 12 + 4 + (4 * count)];
        "II*\0"u8.CopyTo(bytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(4), 8);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(8), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(10), ExifTags.SubIfds);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), 4);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(14), (uint)count);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(18), 26);
        for (int i = 0; i < count; i++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(26 + (4 * i)), 8);
        }

        return bytes;
    }

    private static DocumentMetadata Document(ImageMetadata blocks) =>
        new()
        {
            ExifBlock = blocks.Exif ?? [],
            XmpBlock = blocks.Xmp ?? [],
            IptcBlock = blocks.Iptc ?? [],
        };

    private static async Task<(byte[] Bytes, ImmutableArray<OperationWarning> Warnings)> ExportAsync(
        DocumentMetadata metadata,
        string format,
        FormatOptions options,
        MetadataPolicy policy,
        ExportColorMode mode = ExportColorMode.KeepWorkingProfile
    )
    {
        var revision = DocumentRevision.CreateInitial(
            new RevisionId(0),
            Size,
            72,
            ColorDepth.Bpc8,
            ColorProfile.DisplayP3.Id,
            GroupLayer.NewRoot(Size),
            metadata
        );
        var service = new ExportService(CodecRegistry.CreateDefault(), new ColorEngine(), TestEngines.Text);
        string path = Path.Combine(Path.GetTempPath(), $"darkraise-export-metadata-{Guid.NewGuid():N}.{format}");
        try
        {
            var settings = new ExportSettings(format, options, Resize: null, policy, mode);
            var result = await service.ExportAsync(revision, path, settings, null, Ct);
            return (await File.ReadAllBytesAsync(path, Ct), result.Warnings);
        }
        finally
        {
            File.Delete(path);
            revision.Release();
        }
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: Ct);
    }

    [Fact]
    public void NoLocation_removes_location_properties_below_the_top_level()
    {
        byte[] packet = System.Text.Encoding.UTF8.GetBytes(
            """
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description rdf:about="" xmlns:xmpMM="http://ns.adobe.com/xap/1.0/mm/"
                xmlns:photoshop="http://ns.adobe.com/photoshop/1.0/"
                xmlns:Iptc4xmpCore="http://iptc.org/std/Iptc4xmpCore/1.0/xmlns/">
            <xmpMM:Pantry><rdf:Bag><rdf:li rdf:parseType="Resource">
            <photoshop:City>Hanoi</photoshop:City><photoshop:Credit>A name</photoshop:Credit>
            <xmpMM:Ingredients><rdf:Bag><rdf:li rdf:parseType="Resource">
            <Iptc4xmpCore:Location>The old quarter</Iptc4xmpCore:Location><xmpMM:DocumentID>one</xmpMM:DocumentID>
            </rdf:li></rdf:Bag></xmpMM:Ingredients>
            </rdf:li></rdf:Bag></xmpMM:Pantry>
            </rdf:Description></rdf:RDF></x:xmpmeta>
            """
        );

        ImageMetadata kept = MetadataFilter.Apply(new ImageMetadata(Xmp: packet), MetadataScope.NoLocation);

        string text = System.Text.Encoding.UTF8.GetString(kept.Xmp!);
        Assert.DoesNotContain("Hanoi", text, StringComparison.Ordinal);
        Assert.DoesNotContain("The old quarter", text, StringComparison.Ordinal);
        Assert.Contains("A name", text, StringComparison.Ordinal);
        Assert.Contains("one", text, StringComparison.Ordinal);
    }
}

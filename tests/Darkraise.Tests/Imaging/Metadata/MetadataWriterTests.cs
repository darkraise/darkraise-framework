using System.Buffers.Binary;
using System.Globalization;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// The writer's validation (Ruling 19, spec §4/§5 refusals) and Apply; nothing is written before validation ends.
public sealed class MetadataWriterTests
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";
    private const string XmpBasic = "http://ns.adobe.com/xap/1.0/";

    private static readonly Lazy<MetadataCorpus> Corpus = new(MetadataCorpus.Load);

    public static TheoryData<string, bool> UnparsedRows =>
        new()
        {
            { "xmp-unparsed", true },
            { "xmp-unparsed", false },
            { "exif-unparsed", true },
            { "exif-unparsed", false },
            { "gps-loop", true },
            { "gps-loop", false },
            { "extended-xmp-md5", true },
            { "extended-xmp-md5", false },
        };

    [Theory]
    [MemberData(nameof(UnparsedRows))]
    public void Unparsed_block_refuses_edit(string row, bool typed)
    {
        (byte[] file, string kind, long offset, MetadataEdit edit) = row switch
        {
            "xmp-unparsed" => Unparsed(CaseBytes("bad-xmp-xml"), "Xmp", RatingEdit(typed)),
            "exif-unparsed" => Unparsed(CaseBytes("bad-exif-not-tiff"), "Exif", DescriptionEdit(typed)),
            "gps-loop" => Unparsed(GpsPointerToIfd0(CaseBytes("jpeg-full")), "Exif", DescriptionEdit(typed)),
            _ => Unparsed(CorruptExtendedXmp(CaseBytes("jpeg-extended-xmp")), "Xmp", RatingEdit(typed)),
        };
        using var output = new MemoryStream();

        var e = Assert.Throws<MalformedFileException>(() => Rewrite(file, output, edit));

        Assert.Contains(kind, e.Message, StringComparison.Ordinal);
        Assert.Contains(offset.ToString(CultureInfo.InvariantCulture), e.Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Container_warning_refuses_rewrite()
    {
        byte[] file = CaseBytes("bad-jpeg-truncated-segment");
        using var output = new MemoryStream();

        Assert.Throws<MalformedFileException>(() =>
            Rewrite(file, output, new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "a\0"u8.ToArray()))
        );

        Assert.Equal(0, output.Length);
    }

    public static TheoryData<string, string, string> UnsupportedRows =>
        new()
        {
            { "gif-xmp", "iptc", "gif" },
            { "png-full", "iptc", "png" },
            { "gif-xmp", "exif", "gif" },
        };

    [Theory]
    [MemberData(nameof(UnsupportedRows))]
    public void Unsupported_kind_refused(string caseId, string kind, string container)
    {
        var edit =
            kind == "iptc"
                ? new MetadataEdit().SetIptc(2, 120, ["x"])
                : new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "a\0"u8.ToArray());
        using var output = new MemoryStream();

        var e = Assert.Throws<NotSupportedException>(() => Rewrite(CaseBytes(caseId), output, edit));

        Assert.Contains(kind == "iptc" ? "Iptc" : "Exif", e.Message, StringComparison.Ordinal);
        Assert.Contains(container, e.Message, StringComparison.Ordinal);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Apply_targets_formats()
    {
        ImageMetadata blocks = Read(CaseBytes("jpeg-full")).ToBlocks();
        Assert.NotNull(blocks.Exif);
        Assert.NotNull(blocks.Xmp);
        Assert.NotNull(blocks.Iptc);

        ImageMetadata applied = MetadataWriter.Apply(
            blocks,
            new MetadataEdit()
                .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.ImageDescription, 2, 2, "x\0"u8.ToArray())
                .SetXmpProperty(Dc, "description", XmpProperty.LangAlt("x")),
            "png"
        );

        MetadataSet parsed = MetadataReader.Parse(applied);
        Assert.True(parsed.Exif!.Ifd0.Find(ExifTags.ImageDescription)!.TryGetAscii(out string description));
        Assert.Equal("x", description);
        XmpProperty alt = parsed.Xmp!.Get(Dc, "description")!;
        Assert.Equal("x", Assert.Single(alt.Items).Value);
        Assert.Null(applied.Iptc);
        Assert.Throws<NotSupportedException>(() =>
            MetadataWriter.Apply(blocks, new MetadataEdit().SetIptc(2, 120, ["x"]), "png")
        );
    }

    private static MetadataEdit RatingEdit(bool typed) =>
        typed ? new MetadataEdit().SetRating(3) : new MetadataEdit().SetXmpProperty(XmpBasic, "Rating", XmpProperty.Simple("3"));

    private static MetadataEdit DescriptionEdit(bool typed) =>
        typed
            ? new MetadataEdit().SetDescription("x")
            : new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.ImageDescription, 2, 2, "x\0"u8.ToArray());

    // The file, the refused kind, the offset of the JPEG segment holding that block (the main XMP packet's for XMP).
    private static (byte[], string, long, MetadataEdit) Unparsed(byte[] file, string kind, MetadataEdit edit) =>
        (
            file,
            kind,
            Segment(file, kind == "Exif" ? "Exif\0\0"u8.ToArray() : "http://ns.adobe.com/xap/1.0/\0"u8.ToArray()).Offset,
            edit
        );

    private static MetadataWriteResult Rewrite(byte[] file, Stream output, MetadataEdit edit)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataWriter.Rewrite(source, output, edit, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    internal static byte[] CaseBytes(string id)
    {
        string file = Corpus.Value.Case(id).File;
        RequireCorpus(file);
        return File.ReadAllBytes(MetadataCorpus.Path(file));
    }

    // A corpus file a row reads: skipped when it is not generated or its LFS object is not fetched, failed when the
    // selected conformance gate lacks it, as the conformance rows do.
    internal static void RequireCorpus(string file)
    {
        switch (Corpus.Value.Availability(file))
        {
            case ConformanceVerdict.Skip skip:
                Assert.Skip(skip.Reason);
                break;
            case ConformanceVerdict.Fail fail:
                Assert.Fail(fail.Message);
                break;
        }
    }

    // The first APPn segment before SOS whose body starts with the signature: its marker offset and body offset.
    internal static (long Offset, int Body) Segment(byte[] jpeg, byte[] signature)
    {
        int at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF && jpeg[at + 1] != 0xDA)
        {
            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            if (jpeg.AsSpan(at + 4, Math.Min(signature.Length, jpeg.Length - at - 4)).SequenceEqual(signature))
            {
                return (at, at + 4);
            }

            at += 2 + length;
        }

        throw new InvalidOperationException("The JPEG has no such segment.");
    }

    // The EXIF GPS pointer (0x8825) rewritten to name IFD0, which loops.
    internal static byte[] GpsPointerToIfd0(byte[] jpeg)
    {
        byte[] patched = (byte[])jpeg.Clone();
        int tiff = Segment(patched, "Exif\0\0"u8.ToArray()).Body + 6;
        bool little = patched[tiff] == (byte)'I';
        uint U32(int at) =>
            little
                ? BinaryPrimitives.ReadUInt32LittleEndian(patched.AsSpan(at))
                : BinaryPrimitives.ReadUInt32BigEndian(patched.AsSpan(at));
        int U16(int at) =>
            little
                ? BinaryPrimitives.ReadUInt16LittleEndian(patched.AsSpan(at))
                : BinaryPrimitives.ReadUInt16BigEndian(patched.AsSpan(at));
        uint ifd0 = U32(tiff + 4);
        int count = U16(tiff + (int)ifd0);
        for (int i = 0; i < count; i++)
        {
            int entry = tiff + (int)ifd0 + 2 + i * 12;
            if (U16(entry) == 0x8825)
            {
                if (little)
                    BinaryPrimitives.WriteUInt32LittleEndian(patched.AsSpan(entry + 8), ifd0);
                else
                    BinaryPrimitives.WriteUInt32BigEndian(patched.AsSpan(entry + 8), ifd0);
                return patched;
            }
        }

        throw new InvalidOperationException("The EXIF block has no GPS pointer.");
    }

    // One byte of the first extended-XMP chunk's data flipped, so the joined packet fails its MD5.
    internal static byte[] CorruptExtendedXmp(byte[] jpeg)
    {
        byte[] patched = (byte[])jpeg.Clone();
        byte[] signature = "http://ns.adobe.com/xmp/extension/\0"u8.ToArray();
        int body = Segment(patched, signature).Body;
        patched[body + signature.Length + 40] ^= 0x01;
        return patched;
    }
}

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Imaging.Codecs.JpegXl.Bitstream;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Jxl;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Metadata.MetadataWriterTests;

namespace Darkraise.Imaging.Tests.Metadata;

// The JPEG XL rewrite (spec §4): EXIF and XMP boxes before the codestream, a bare codestream wrapped, an ICC profile
// re-encoded into the codestream header with every byte from the first frame on copied, and the refusals (A14, A31, A4).
public sealed class JxlRewriteTests
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";

    private static readonly byte[] Signature = [0, 0, 0, 12, (byte)'J', (byte)'X', (byte)'L', (byte)' ', 0x0D, 0x0A, 0x87, 0x0A];

    public static TheoryData<string> IccRows =>
        new() { "lossless-bare", "lossless-box", "xyb-box", "xyb-bare", "jxlp-one-box", "lz77-bare" };

    public static TheoryData<string> BoxRows => new() { "xyb-box", "jxlp-header", "jxlp-one-box" };

    public static TheoryData<string, string> RefusedRows =>
        new()
        {
            { "jbrd", "exif" },
            { "jbrd", "xmp" },
            { "jbrd", "icc" },
            { "jbrd", "remove-xmp" },
            { "jxli", "icc" },
            { "jxlp-header", "icc" },
            { "lossless-bare", "remove-icc" },
            { "lossless-bare", "empty-icc" },
            { "xyb-box", "remove-all" },
        };

    [Fact]
    public void Bare_codestream_wrapped()
    {
        byte[] source = Source("lossless-bare");
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 7, "Artist\0"u8.ToArray())
            .SetXmpProperty(Dc, "description", XmpProperty.LangAlt("A description"));

        byte[] output = Rewrite(source, edit);

        Assert.Equal(Signature, output[..12]);
        var boxes = Boxes(output);
        Assert.Equal(["ftyp", "Exif", "xml ", "jxlc"], boxes.Select(b => b.Type));
        Assert.Equal("jxl \0\0\0\0jxl "u8.ToArray(), Payload(output, boxes[0]));
        Assert.Equal(source, Payload(output, boxes[3]));
        Assert.Equal([0, 0, 0, 0], Payload(output, boxes[1])[..4]);

        MetadataSet set = Read(output);
        Assert.Equal("jxl", set.ContainerId);
        Assert.True(set.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("Artist", artist);
        Assert.Equal("A description", Assert.Single(set.Xmp!.Get(Dc, "description")!.Items).Value);
        Assert.Equal(Read(source).Icc!.Bytes.ToArray(), set.Icc!.Bytes.ToArray());
    }

    [Theory]
    [MemberData(nameof(IccRows))]
    public void Icc_replaced_frames_kept(string row)
    {
        byte[] source = Source(row);
        byte[] profile = OtherProfile();
        Assert.NotEqual(profile, Read(source).Icc!.Bytes.ToArray());

        byte[] output = Rewrite(source, new MetadataEdit().SetIccProfile(profile));

        byte[] before = Codestream(source);
        byte[] after = Codestream(output);
        var old = JxlHeader.Read(before, MetadataLimits.Default.ToJxl());
        var now = JxlHeader.Read(after, MetadataLimits.Default.ToJxl());
        Assert.True(now.WantIcc);
        Assert.Equal(profile, now.Icc);
        Assert.Equal(old.Orientation, now.Orientation);
        Assert.Equal(before[(int)old.FirstFrameOffset..], after[(int)now.FirstFrameOffset..]);
        Assert.Equal(profile, Read(output).Icc!.Bytes.ToArray());

        bool bare = source[0] == 0xFF;
        Assert.Equal(bare, output[0] == 0xFF);
        if (!bare)
        {
            var sourceBoxes = Boxes(source);
            var outputBoxes = Boxes(output);
            Assert.Equal(sourceBoxes.Select(b => b.Type), outputBoxes.Select(b => b.Type));
            foreach (var (from, to) in sourceBoxes.Zip(outputBoxes).Where(p => p.First.Type is not "jxlc" and not "jxlp"))
            {
                Assert.Equal(Payload(source, from), Payload(output, to));
            }

            foreach (var (from, to) in sourceBoxes.Zip(outputBoxes).Where(p => p.First.Type == "jxlp").Skip(1))
            {
                Assert.Equal(Payload(source, from), Payload(output, to));
            }
        }
    }

    [Theory]
    [MemberData(nameof(BoxRows))]
    public void Exif_and_xmp_replaced_before_codestream(string row)
    {
        byte[] source = Source(row);
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "B\0"u8.ToArray())
            .SetXmpProperty(Dc, "description", XmpProperty.LangAlt("Another description"));

        byte[] output = Rewrite(source, edit);

        var sourceBoxes = Boxes(source);
        var outputBoxes = Boxes(output);
        int first = outputBoxes.FindIndex(b => b.Type is "jxlc" or "jxlp");
        Assert.Equal(["Exif", "xml "], outputBoxes.Take(first).TakeLast(2).Select(b => b.Type));
        Assert.Single(outputBoxes, b => b.Type == "Exif");
        Assert.Single(outputBoxes, b => b.Type == "xml ");
        Assert.DoesNotContain(outputBoxes, b => b.Type == "brob");
        var kept = sourceBoxes.Where(b => b.Type is not "Exif" and not "xml " and not "brob").ToList();
        var carried = outputBoxes.Where(b => b.Type is not "Exif" and not "xml ").ToList();
        Assert.Equal(kept.Select(b => b.Type), carried.Select(b => b.Type));
        foreach (var (from, to) in kept.Zip(carried))
        {
            Assert.Equal(Payload(source, from), Payload(output, to));
        }

        MetadataSet set = Read(output);
        Assert.True(set.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("B", artist);
        Assert.Equal("Another description", Assert.Single(set.Xmp!.Get(Dc, "description")!.Items).Value);
        Assert.Equal(Read(source).Icc!.Bytes.ToArray(), set.Icc!.Bytes.ToArray());
    }

    [Fact]
    public void Removed_blocks_drop_their_boxes()
    {
        byte[] source = Source("xyb-box");

        byte[] output = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif | MetadataKinds.Xmp));

        Assert.Equal(["ftyp", "jxlc"], Boxes(output).Select(b => b.Type));
        Assert.Equal(Codestream(source), Codestream(output));
        MetadataSet set = Read(output);
        Assert.Null(set.Exif);
        Assert.Null(set.Xmp);
    }

    [Fact]
    public void Bare_codestream_without_block_edits_stays_bare()
    {
        byte[] source = Source("lossless-bare");

        byte[] output = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif | MetadataKinds.Xmp));

        Assert.Equal(source, output);
    }

    [Theory]
    [MemberData(nameof(RefusedRows))]
    public void Refusals(string row, string change)
    {
        byte[] source = Source(row);
        var edit = change switch
        {
            "exif" => new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "B\0"u8.ToArray()),
            "xmp" => new MetadataEdit().SetXmpProperty(Dc, "description", XmpProperty.LangAlt("A description")),
            "icc" => new MetadataEdit().SetIccProfile(OtherProfile()),
            "remove-xmp" => new MetadataEdit().Remove(MetadataKinds.Xmp),
            "remove-icc" => new MetadataEdit().Remove(MetadataKinds.Icc),
            "empty-icc" => new MetadataEdit().SetIccProfile([]),
            _ => new MetadataEdit().Remove(MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Icc),
        };

        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();
        Assert.Throws<NotSupportedException>(() =>
            MetadataWriter.Rewrite(bytes, output, edit, cancellationToken: TestContext.Current.CancellationToken)
        );
        Assert.Equal(0, output.Length);
    }

    // Removing a profile the codestream does not hold changes nothing, so it is not refused.
    [Fact]
    public void Remove_icc_without_a_stored_profile_is_not_refused()
    {
        byte[] source = Wrap(EnumColourCodestream());
        Assert.False(JxlHeader.Read(Codestream(source), MetadataLimits.Default.ToJxl()).WantIcc);

        byte[] output = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Icc));

        Assert.Equal(source, output);
    }

    // jbrd describes the source's own metadata; removing kinds the file does not hold leaves it true.
    [Fact]
    public void Jbrd_kept_when_a_remove_finds_no_block()
    {
        byte[] source = AfterFtyp(Wrap(EnumColourCodestream()), Box("jbrd", [1, 2, 3, 4]));

        byte[] output = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif | MetadataKinds.Xmp));

        Assert.Equal(source, output);
    }

    // SizeHeader small 8x8; ImageMetadata all_default (sRGB, no ICC stream); CustomTransformData all_default; then
    // frame bytes the rewrite copies untouched.
    private static byte[] EnumColourCodestream()
    {
        var bits = new JxlHeaderTests.BitWriter();
        bits.Write(1, 1);
        bits.Write(5, 0);
        bits.Write(3, 1);
        bits.Write(1, 1);
        bits.Write(1, 1);
        return [0xFF, 0x0A, .. bits.ToBytes(), .. Enumerable.Repeat((byte)0xEE, 64)];
    }

    // The EXIF model comes from the brob box; the plain Exif box after it fails on its TIFF-header offset, so what the
    // layout carries over (here the IFD1 thumbnail) must be read from the brob box's decompressed bytes, not the file.
    [Fact]
    public void Exif_from_brob_kept_past_an_unreadable_exif_box()
    {
        byte[] thumbnail = [0xFF, 0xD8, 0x01, 0x02, 0x03, 0x04, 0xFF, 0xD9];
        byte[] brob = Box("brob", [.. "Exif"u8, .. Brotli([0, 0, 0, 0, .. ThumbnailTiff(thumbnail)])]);
        byte[] source =
        [
            .. AfterFtyp(Wrap(CaseBytes("jxl-bare-lossless")), brob),
            .. Box("Exif", [0xFF, 0xFF, 0xFF, 0xFF, 0x4D, 0x4D]),
        ];
        MetadataSet before = Read(source);
        Assert.NotNull(before.Exif?.Ifd1);
        Assert.Contains(before.Warnings, w => w.Kind == MetadataWarningKind.Exif);

        using IByteSource bytes = ByteSource.FromMemory(source);
        using var stream = new MemoryStream();
        MetadataWriter.Rewrite(
            bytes,
            stream,
            new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "B\0"u8.ToArray()),
            new MetadataWriteOptions { ReplaceUnreadableBlocks = true },
            TestContext.Current.CancellationToken
        );
        byte[] output = stream.ToArray();

        Assert.Single(Boxes(output), b => b.Type == "Exif");
        MetadataSet after = Read(output);
        Assert.True(after.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("B", artist);
        using IByteSource file = ByteSource.FromMemory(output);
        Assert.Equal(thumbnail, Assert.Single(after.Thumbnails).ReadBytes(file));
    }

    // A big-endian TIFF: IFD0 with Orientation, IFD1 pointing at the thumbnail right after it.
    private static byte[] ThumbnailTiff(byte[] thumbnail)
    {
        byte[] tiff = new byte[56 + thumbnail.Length];
        "MM\0*\0\0\0\x08"u8.CopyTo(tiff);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(8), 1);
        Entry(tiff, 10, 0x0112, 3, 1, 1 << 16);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(22), 26);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(26), 2);
        Entry(tiff, 28, 0x0201, 4, 1, 56);
        Entry(tiff, 40, 0x0202, 4, 1, (uint)thumbnail.Length);
        thumbnail.CopyTo(tiff, 56);
        return tiff;
    }

    private static void Entry(byte[] tiff, int at, ushort tag, ushort type, uint count, uint value)
    {
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(at), tag);
        BinaryPrimitives.WriteUInt16BigEndian(tiff.AsSpan(at + 2), type);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(at + 4), count);
        BinaryPrimitives.WriteUInt32BigEndian(tiff.AsSpan(at + 8), value);
    }

    // BrotliStream reports these bytes (from a metadata-read fuzz finding) with InvalidOperationException, not
    // InvalidDataException; the block is still only a damaged EXIF block.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Corrupt_brotli_in_brob_is_a_damaged_exif_block(bool strict)
    {
        byte[] corrupt = Convert.FromHexString(
            "1b35000004c46dfb5f049b21990c866ab3bd549b201cc4206cc0253141203aca0070216921f74e62952286ac0068889249e3ce1befecbae203"
        );
        byte[] source = AfterFtyp(Wrap(CaseBytes("jxl-bare-lossless")), Box("brob", [.. "Exif"u8, .. corrupt]));
        using IByteSource bytes = ByteSource.FromMemory(source);

        if (strict)
        {
            Assert.Throws<MalformedFileException>(() =>
                MetadataReader.Read(bytes, new MetadataReadOptions { Strict = true }, TestContext.Current.CancellationToken)
            );
            return;
        }

        MetadataSet set = MetadataReader.Read(bytes, null, TestContext.Current.CancellationToken);
        Assert.Null(set.Exif);
        MetadataWarning warning = Assert.Single(set.Warnings);
        Assert.Equal(MetadataWarningKind.Exif, warning.Kind);
        Assert.Equal(nameof(MalformedFileException), warning.ExceptionType);
    }

    // With no codestream box the new boxes go before the last box, which may run to the end of the file (size 0) and
    // would otherwise swallow them (a metadata-rewrite fuzz finding).
    [Fact]
    public void Blocks_placed_before_a_last_box_that_runs_to_the_end()
    {
        byte[] source = [.. Signature, 0, 0, 0, 0, .. "junk"u8, .. "payload bytes"u8];

        byte[] output = Rewrite(source, new MetadataEdit().SetDescription("placed"));

        MetadataSet back = Read(output);
        Assert.Equal("placed", back.Properties.Description);
        Assert.Equal("junk", Boxes(output)[^1].Type);
        Assert.Equal(source[Signature.Length..], output[^(source.Length - Signature.Length)..]);
    }

    // A brob box that inflates past MaxBlockBytes is a per-block warning, but its inflated bytes still count against
    // MaxTotalBytes, which throws in a lenient read too.
    [Fact]
    public void Inflated_brob_bytes_count_against_the_total()
    {
        byte[] bomb = Box("brob", [.. "Exif"u8, .. Brotli(new byte[2000])]);
        byte[] one = AfterFtyp(Wrap(EnumColourCodestream()), bomb);
        byte[] two = AfterFtyp(one, bomb);
        var options = new MetadataReadOptions
        {
            Limits = new MetadataLimits { MaxBlockBytes = 1000, MaxTotalBytes = 3000 },
        };

        using (IByteSource bytes = ByteSource.FromMemory(one))
        {
            var set = MetadataReader.Read(bytes, options, TestContext.Current.CancellationToken);
            Assert.Contains(set.Warnings, w => w.Kind == MetadataWarningKind.Exif);
        }

        using IByteSource both = ByteSource.FromMemory(two);
        Assert.Throws<ImageLimitExceededException>(() =>
            MetadataReader.Read(both, options, TestContext.Current.CancellationToken)
        );
    }

    private static byte[] Brotli(byte[] data)
    {
        using var output = new MemoryStream();
        using (var brotli = new BrotliStream(output, CompressionLevel.Optimal))
        {
            brotli.Write(data);
        }

        return output.ToArray();
    }

    [Fact]
    public void Jbrd_kept_when_no_block_changes()
    {
        byte[] source = Source("jbrd");

        byte[] output = Rewrite(source, new MetadataEdit());

        Assert.Equal(source, output);
    }

    // Lossless and XYB, bare and boxed: the corpus holds a bare lossless file and a boxed XYB one, so the other two
    // are made by wrapping and unwrapping the codestream. jbrd and jxli rows add the box after ftyp.
    private static byte[] Source(string row) =>
        row switch
        {
            "lossless-bare" => CaseBytes("jxl-bare-lossless"),
            "lossless-box" => Wrap(CaseBytes("jxl-bare-lossless")),
            "xyb-box" => CaseBytes("jxl-box-xyb"),
            "xyb-bare" => Codestream(CaseBytes("jxl-box-xyb")),
            "jxlp-one-box" => CaseBytes("jxl-brob"),
            "jxlp-header" => CaseBytes("jxl-jxlp-header"),
            "lz77-bare" => CaseBytes("jxl-lz77-icc"),
            "jbrd" => AfterFtyp(CaseBytes("jxl-box-xyb"), Box("jbrd", [1, 2, 3, 4])),
            _ => AfterFtyp(CaseBytes("jxl-box-xyb"), Box("jxli", [0])),
        };

    private static byte[] Wrap(byte[] codestream) =>
        [.. Signature, .. Box("ftyp", "jxl \0\0\0\0jxl "u8.ToArray()), .. Box("jxlc", codestream)];

    private static byte[] AfterFtyp(byte[] file, byte[] box)
    {
        var ftyp = Boxes(file).Single(b => b.Type == "ftyp");
        int end = (int)(ftyp.Offset + ftyp.Size);
        return [.. file[..end], .. box, .. file[end..]];
    }

    // The codestream of a bare file, a jxlc box or the jxlp boxes joined.
    private static byte[] Codestream(byte[] file)
    {
        if (file[0] == 0xFF)
        {
            return file;
        }

        var boxes = Boxes(file);
        if (boxes.FirstOrDefault(b => b.Type is "jxlc" or "jxlp") is { Type: "jxlc" } jxlc)
        {
            return Payload(file, jxlc);
        }

        return [.. boxes.Where(b => b.Type == "jxlp").SelectMany(b => Payload(file, b)[4..])];
    }

    private static List<(string Type, long Offset, long HeaderSize, long Size)> Boxes(byte[] file)
    {
        var boxes = new List<(string, long, long, long)>();
        long at = 12;
        while (at < file.Length)
        {
            long size = BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan((int)at));
            string type = Encoding.ASCII.GetString(file, (int)at + 4, 4);
            long header = 8;
            if (size == 1)
            {
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan((int)at + 8));
                header = 16;
            }
            else if (size == 0)
            {
                size = file.Length - at;
            }

            boxes.Add((type, at, header, size));
            at += size;
        }

        Assert.Equal(file.Length, at);
        return boxes;
    }

    private static byte[] Payload(byte[] file, (string Type, long Offset, long HeaderSize, long Size) box) =>
        file[(int)(box.Offset + box.HeaderSize)..(int)(box.Offset + box.Size)];

    private static byte[] Box(string type, byte[] payload)
    {
        byte[] size = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(size, (uint)(8 + payload.Length));
        return [.. size, .. Encoding.ASCII.GetBytes(type), .. payload];
    }

    private static byte[] Rewrite(byte[] source, MetadataEdit edit)
    {
        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();
        MetadataWriter.Rewrite(bytes, output, edit, cancellationToken: TestContext.Current.CancellationToken);
        return output.ToArray();
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    // png-full's profile with its creation year changed: valid, and unlike the JPEG XL corpus's.
    private static byte[] OtherProfile()
    {
        byte[] profile = Read(CaseBytes("png-full")).Icc!.Bytes.ToArray();
        profile[25] ^= 0x01;
        return profile;
    }
}

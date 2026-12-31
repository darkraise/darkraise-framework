using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Metadata.MetadataWriterTests;

namespace Darkraise.Imaging.Tests.Metadata;

// The JPEG rewrite (spec §4): new segments in place of the old ones, the image segments copied byte for byte.
public sealed class JpegRewriteTests
{
    private const string Dc = "http://purl.org/dc/elements/1.1/";
    private const string XmpBasic = "http://ns.adobe.com/xap/1.0/";

    private static readonly byte[] ExifSignature = "Exif\0\0"u8.ToArray();
    private static readonly byte[] XmpSignature = "http://ns.adobe.com/xap/1.0/\0"u8.ToArray();
    private static readonly byte[] PhotoshopSignature = "Photoshop 3.0\0"u8.ToArray();

    [Fact]
    public void Rewrite_keeps_image_segments()
    {
        byte[] source = CaseBytes("jpeg-full");
        // The source's profile with its creation date's year changed: a valid profile that differs from the source's.
        byte[] profile = Read(source).Icc!.Bytes.ToArray();
        profile[25] ^= 0x01;
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 7, "Artist\0"u8.ToArray())
            .SetXmpProperty(Dc, "description", XmpProperty.LangAlt("A description"))
            .SetIptc(2, 120, ["A caption"])
            .SetIccProfile(profile);

        (byte[] output, MetadataWriteResult result) = Rewrite(source, edit);

        Assert.Equal(MetadataKinds.Exif | MetadataKinds.Xmp | MetadataKinds.Iptc | MetadataKinds.Icc, result.BlocksWritten);
        Assert.True(output.AsSpan(ScanStart(output)).SequenceEqual(source.AsSpan(ScanStart(source))));
        AssertSamePixels(source, output);
        MetadataSet set = Read(output);
        Assert.Empty(set.Warnings);
        Assert.True(set.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("Artist", artist);
        Assert.Equal("A description", Assert.Single(set.Xmp!.Get(Dc, "description")!.Items).Value);
        Assert.Equal("A caption", set.Iptc!.GetString(2, 120));
        Assert.Equal(profile, set.Icc!.Bytes.ToArray());
        Assert.Equal(
            Read(source).Exif!.Ifd0.Find(ExifTags.Make)!.Value.ToArray(),
            set.Exif.Ifd0.Find(ExifTags.Make)!.Value.ToArray()
        );
    }

    [Fact]
    public void Untouched_blocks_are_copied()
    {
        byte[] source = CaseBytes("jpeg-full");

        (byte[] output, _) = Rewrite(source, new MetadataEdit().SetIptc(2, 120, ["x"]));

        foreach (byte[] signature in new[] { ExifSignature, XmpSignature, "ICC_PROFILE\0"u8.ToArray() })
        {
            Assert.Equal(SegmentBytes(source, signature), SegmentBytes(output, signature));
        }
    }

    [Fact]
    public void Large_irb_spans_app13()
    {
        string[] keywords = Enumerable.Range(0, 1_100).Select(i => $"keyword-{i:D4}-" + new string('k', 75)).ToArray();

        (byte[] output, _) = Rewrite(CaseBytes("jpeg-full"), new MetadataEdit().SetIptc(2, 25, keywords));

        var bodies = Bodies(output, 0xED);
        int stored = bodies.Sum(b => b.Length - PhotoshopSignature.Length);
        Assert.Equal((stored + 65_518) / 65_519, bodies.Count);
        Assert.Equal(2, bodies.Count);
        Assert.All(bodies, body => Assert.True(body.AsSpan().StartsWith(PhotoshopSignature)));
        Assert.All(bodies, body => Assert.InRange(body.Length - PhotoshopSignature.Length, 1, 65_519));
        Assert.True(bodies.Sum(b => b.Length - PhotoshopSignature.Length) >= 100_000);
        Assert.Equal(keywords, Read(output).Iptc!.GetStrings(2, 25));
    }

    [Fact]
    public void Mpf_entries_follow()
    {
        byte[] source = CaseBytes("jpeg-mpf-two-images");
        var (sourceHeader, sourceEntries) = MpEntries(source);
        Assert.Equal(2, sourceEntries.Count);

        (byte[] output, _) = Rewrite(
            source,
            new MetadataEdit().SetExifEntry(
                ExifIfdKind.Ifd0,
                ExifTags.Artist,
                2,
                401,
                Encoding.ASCII.GetBytes(new string('x', 400) + "\0")
            )
        );

        var (header, entries) = MpEntries(output);
        int growth = output.Length - source.Length;
        Assert.True(growth > 0);
        Assert.Equal(sourceEntries[0].Size + growth, entries[0].Size);
        Assert.Equal(0u, entries[0].Offset);
        long second = header + entries[1].Offset;
        Assert.Equal(sourceEntries[1].Size, entries[1].Size);
        Assert.Equal(sourceHeader + sourceEntries[1].Offset + growth, second);
        byte[] sourceSecond = source.AsSpan((int)(sourceHeader + sourceEntries[1].Offset), (int)sourceEntries[1].Size).ToArray();
        byte[] outputSecond = output.AsSpan((int)second, (int)entries[1].Size).ToArray();
        Assert.Equal(sourceSecond, outputSecond);
        Assert.Equal(0xFF, outputSecond[0]);
        Assert.Equal(0xD8, outputSecond[1]);
        AssertSamePixels(sourceSecond, outputSecond);
        Assert.Equal(entries[0].Size, second);
    }

    [Fact]
    public void Oversize_exif_refused()
    {
        using var output = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(CaseBytes("jpeg-full"));
        var edit = new MetadataEdit().SetExifEntry(ExifIfdKind.Exif, ExifTags.UserComment, 7, 70_000, new byte[70_000]);

        Assert.Throws<ImageLimitExceededException>(() =>
            MetadataWriter.Rewrite(source, output, edit, cancellationToken: TestContext.Current.CancellationToken)
        );

        Assert.Equal(0, output.Length);
    }

    public static TheoryData<string> UnparsedFiles => new() { "xmp-unparsed", "exif-unparsed", "gps-loop", "extended-xmp-md5" };

    [Theory]
    [MemberData(nameof(UnparsedFiles))]
    public void Replace_unreadable_and_remove(string row)
    {
        bool xmp = row is "xmp-unparsed" or "extended-xmp-md5";
        byte[] file = row switch
        {
            "xmp-unparsed" => CaseBytes("bad-xmp-xml"),
            "exif-unparsed" => CaseBytes("bad-exif-not-tiff"),
            "gps-loop" => GpsPointerToIfd0(CaseBytes("jpeg-full")),
            _ => CorruptExtendedXmp(CaseBytes("jpeg-extended-xmp")),
        };
        var edit = xmp
            ? new MetadataEdit().SetXmpProperty(XmpBasic, "Rating", XmpProperty.Simple("3"))
            : new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.ImageDescription, 2, 2, "x\0"u8.ToArray());

        (byte[] output, MetadataWriteResult result) = Rewrite(
            file,
            edit,
            new MetadataWriteOptions { ReplaceUnreadableBlocks = true }
        );

        MetadataSet set = Read(output);
        if (xmp)
        {
            Assert.Equal(MetadataKinds.Xmp, result.ReplacedBlocks);
            Assert.Equal("3", set.Xmp!.Get(XmpBasic, "Rating")!.Value);
            Assert.False(set.Xmp.IsIncomplete);
        }
        else
        {
            Assert.Equal(MetadataKinds.Exif, result.ReplacedBlocks);
            Assert.True(set.Exif!.Ifd0.Find(ExifTags.ImageDescription)!.TryGetAscii(out string description));
            Assert.Equal("x", description);
            Assert.False(set.Exif.IsIncomplete);
        }

        Assert.DoesNotContain(set.Warnings, w => w.Kind is MetadataWarningKind.Exif or MetadataWarningKind.Xmp);
        AssertSamePixels(file, output);
    }

    [Fact]
    public void Remove_unparsed_xmp()
    {
        byte[] file = CaseBytes("bad-xmp-xml");
        Assert.Contains(Bodies(file, 0xE1), b => b.AsSpan().StartsWith(XmpSignature));

        (byte[] output, MetadataWriteResult result) = Rewrite(file, new MetadataEdit().Remove(MetadataKinds.Xmp));

        Assert.Equal(MetadataKinds.None, result.ReplacedBlocks);
        Assert.DoesNotContain(Bodies(output, 0xE1), b => b.AsSpan().StartsWith(XmpSignature));
        MetadataSet set = Read(output);
        Assert.Null(set.Xmp);
        Assert.Empty(set.Warnings);
        Assert.NotNull(set.Exif);
    }

    [Fact]
    public void Remove_iptc_keeps_other_resources()
    {
        byte[] source = CaseBytes("jpeg-full");
        Assert.NotNull(Read(source).Iptc);

        (byte[] output, _) = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Iptc));

        Assert.Null(Read(output).Iptc);
        AssertSamePixels(source, output);
    }

    [Fact]
    public void Iptc_edit_keeps_other_resources()
    {
        byte[] resolution = new byte[16];
        resolution[1] = 72;
        byte[] irb = [.. "8BIM"u8, 0x03, 0xED, 0, 0, 0, 0, 0, 16, .. resolution];
        byte[] file = WithIrb(CaseBytes("jpeg-full"), irb);
        Assert.Null(Read(file).Iptc);

        (byte[] output, _) = Rewrite(file, new MetadataEdit().SetIptc(2, 120, ["x"]));

        byte[] written = [.. Bodies(output, 0xED).SelectMany(b => b.Skip(PhotoshopSignature.Length))];
        Assert.True(written.AsSpan().StartsWith(irb));
        Assert.Equal("x", Read(output).Iptc!.GetString(2, 120));

        (byte[] removed, _) = Rewrite(output, new MetadataEdit().Remove(MetadataKinds.Iptc));

        Assert.Equal(irb, Bodies(removed, 0xED).Single().Skip(PhotoshopSignature.Length));
    }

    [Fact]
    public void An_unreadable_resource_block_dropped_by_an_iptc_remove_is_warned()
    {
        byte[] file = WithIrb(CaseBytes("jpeg-full"), [.. "8BIMx"u8]);

        (byte[] output, MetadataWriteResult result) = Rewrite(file, new MetadataEdit().Remove(MetadataKinds.Iptc));

        Assert.Empty(Bodies(output, 0xED));
        Assert.Single(
            result.Warnings,
            w => w.Kind == MetadataWarningKind.Iptc && w.Message.Contains("drops them", StringComparison.Ordinal)
        );
    }

    [Fact]
    public void A_malformed_mpf_segment_is_kept_with_a_warning()
    {
        byte[] source = CaseBytes("jpeg-mpf-two-images");
        int header = source.AsSpan().IndexOf("MPF\0"u8) + 4;
        source[header] = (byte)'X';
        source[header + 1] = (byte)'X';
        byte[] stored = SegmentBytes(source, "MPF\0"u8.ToArray());

        (byte[] output, MetadataWriteResult result) = Rewrite(
            source,
            new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "a\0"u8.ToArray())
        );

        Assert.Equal(stored, SegmentBytes(output, "MPF\0"u8.ToArray()));
        Assert.Contains(
            result.Warnings,
            w => w.Kind == MetadataWarningKind.Container && w.Message.Contains("MPF", StringComparison.Ordinal)
        );
        Assert.True(Read(output).Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string artist));
        Assert.Equal("a", artist);
    }

    [Fact]
    public void Model_collections_cannot_be_changed_through_a_cast()
    {
        MetadataSet set = Read(CaseBytes("jpeg-full"));

        Refused(set.Exif!.Ifd0.Entries);
        Refused(set.Xmp!.Properties);
        Refused(set.Xmp.Properties.First(p => p.Items.Count > 0).Items);
        Refused(set.Iptc!.DataSets);
        Assert.Throws<NotSupportedException>(() => ((IDictionary<string, string>)set.Xmp.Namespaces)["x"] = "y");

        static void Refused<T>(IReadOnlyList<T> items) =>
            Assert.Throws<NotSupportedException>(() => ((IList<T>)items)[0] = items[0]);
    }

    [Fact]
    public void Duplicate_exif_and_xmp_segments_are_replaced()
    {
        byte[] source = WithDuplicates(CaseBytes("jpeg-full"));
        Assert.Equal(2, Bodies(source, 0xE1).Count(b => b.AsSpan().StartsWith(ExifSignature)));
        Assert.Equal(2, Bodies(source, 0xE1).Count(b => b.AsSpan().StartsWith(XmpSignature)));

        (byte[] removed, _) = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif | MetadataKinds.Xmp));

        Assert.DoesNotContain(Bodies(removed, 0xE1), b => b.AsSpan().StartsWith(ExifSignature));
        Assert.DoesNotContain(Bodies(removed, 0xE1), b => b.AsSpan().StartsWith(XmpSignature));

        (byte[] replaced, _) = Rewrite(
            source,
            new MetadataEdit()
                .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "a\0"u8.ToArray())
                .SetXmpProperty(XmpBasic, "Rating", XmpProperty.Simple("1"))
        );

        Assert.Single(Bodies(replaced, 0xE1), b => b.AsSpan().StartsWith(ExifSignature));
        Assert.Single(Bodies(replaced, 0xE1), b => b.AsSpan().StartsWith(XmpSignature));
        AssertSamePixels(source, replaced);
    }

    [Fact]
    public void New_blocks_follow_app0()
    {
        byte[] source = CaseBytes("iptc-only");
        Assert.Null(Read(source).Exif);

        (byte[] output, _) = Rewrite(
            source,
            new MetadataEdit()
                .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "a\0"u8.ToArray())
                .SetXmpProperty(XmpBasic, "Rating", XmpProperty.Simple("2"))
        );

        var markers = Markers(output);
        int app1 = markers.IndexOf(0xE1);
        Assert.True(app1 >= 0);
        Assert.All(markers.Take(app1), m => Assert.Equal(0xE0, m));
        MetadataSet set = Read(output);
        Assert.NotNull(set.Exif);
        Assert.Equal("2", set.Xmp!.Get(XmpBasic, "Rating")!.Value);
        Assert.NotNull(set.Iptc);
        AssertSamePixels(source, output);
    }

    [Fact]
    public void Large_xmp_is_extended()
    {
        string text = string.Concat(Enumerable.Range(0, 9_000).Select(i => $"word{i} "));

        (byte[] output, _) = Rewrite(
            CaseBytes("jpeg-full"),
            new MetadataEdit().SetXmpProperty(Dc, "description", XmpProperty.LangAlt(text))
        );

        Assert.Contains(Bodies(output, 0xE1), b => b.AsSpan().StartsWith("http://ns.adobe.com/xmp/extension/\0"u8));
        Assert.All(Bodies(output, 0xE1), b => Assert.True(b.Length <= 65_533));
        MetadataSet set = Read(output);
        Assert.False(set.Xmp!.IsIncomplete);
        Assert.Equal(text, Assert.Single(set.Xmp.Get(Dc, "description")!.Items).Value);
    }

    [Fact]
    public void Large_icc_is_chunked()
    {
        byte[] profile = Read(CaseBytes("jpeg-full")).Icc!.Bytes.ToArray();
        byte[] large = new byte[150_000];
        profile.CopyTo(large, 0);
        BinaryPrimitives.WriteUInt32BigEndian(large, (uint)large.Length);

        (byte[] output, _) = Rewrite(CaseBytes("jpeg-full"), new MetadataEdit().SetIccProfile(large));

        var chunks = Bodies(output, 0xE2).Where(b => b.AsSpan().StartsWith("ICC_PROFILE\0"u8)).ToList();
        Assert.Equal(3, chunks.Count);
        Assert.Equal([1, 2, 3], chunks.Select(c => (int)c[12]));
        Assert.All(chunks, c => Assert.Equal(3, c[13]));
        Assert.Equal(large, Read(output).Icc!.Bytes.ToArray());
    }

    [Fact]
    public void Icc_over_255_chunks_refused()
    {
        using var output = new MemoryStream();
        using IByteSource source = ByteSource.FromMemory(CaseBytes("jpeg-full"));

        Assert.Throws<ImageLimitExceededException>(() =>
            MetadataWriter.Rewrite(
                source,
                output,
                new MetadataEdit().SetIccProfile(new byte[(255 * 65_519) + 1]),
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Thumbnail_edits()
    {
        byte[] source = CaseBytes("jpeg-full");
        Assert.Null(Read(source).Exif!.Ifd1);
        byte[] thumbnail = SecondImage(CaseBytes("jpeg-mpf-two-images"));

        (byte[] withThumbnail, MetadataWriteResult added) = Rewrite(source, new MetadataEdit().SetThumbnail(thumbnail));
        Assert.Equal(MetadataKinds.Exif | MetadataKinds.Thumbnail, added.BlocksWritten);

        MetadataSet set = Read(withThumbnail);
        Assert.Empty(set.Warnings);
        EmbeddedThumbnail listed = Assert.Single(set.Thumbnails);
        Assert.Equal(ThumbnailSource.ExifIfd1, listed.Source);
        using (IByteSource bytes = ByteSource.FromMemory(withThumbnail))
        {
            Assert.Equal(thumbnail, listed.ReadBytes(bytes));
        }

        Assert.Equal(6UL, Number(set.Exif!.Ifd1!.Find(ExifTags.Compression)!));
        AssertSamePixels(source, withThumbnail);

        (byte[] without, MetadataWriteResult dropped) = Rewrite(withThumbnail, new MetadataEdit().RemoveThumbnail());
        Assert.Equal(MetadataKinds.Exif, dropped.BlocksWritten);

        MetadataSet removed = Read(without);
        Assert.Null(removed.Exif!.Ifd1);
        Assert.Empty(removed.Thumbnails);
        AssertSamePixels(source, without);
    }

    [Fact]
    public void Exif_edit_carries_thumbnail()
    {
        byte[] thumbnail = SecondImage(CaseBytes("jpeg-mpf-two-images"));
        (byte[] withThumbnail, _) = Rewrite(CaseBytes("jpeg-full"), new MetadataEdit().SetThumbnail(thumbnail));

        (byte[] output, _) = Rewrite(
            withThumbnail,
            new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "b\0"u8.ToArray())
        );

        MetadataSet set = Read(output);
        using IByteSource bytes = ByteSource.FromMemory(output);
        Assert.Equal(thumbnail, Assert.Single(set.Thumbnails).ReadBytes(bytes));
    }

    private const string ExifSchema = "http://ns.adobe.com/exif/1.0/";

    public enum LaterPictures
    {
        InTheMpfIndex,
        BehindTheFirstAlone,
        WithAStaleIndex,
    }

    // A preview or a gain map behind the first picture carries its own EXIF and XMP.
    [Theory]
    [InlineData(LaterPictures.InTheMpfIndex)]
    [InlineData(LaterPictures.BehindTheFirstAlone)]
    [InlineData(LaterPictures.WithAStaleIndex)]
    public void Remove_gps_takes_the_position_from_every_picture(LaterPictures kind)
    {
        byte[] plain = Picture(new MetadataEdit());
        byte[] located = Picture(Located().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, 2, "a\0"u8.ToArray()));
        byte[][] pictures = [plain, located, plain, located];
        (byte[] source, long[] starts) = kind switch
        {
            LaterPictures.InTheMpfIndex => Several(pictures, gap: 5, isIndexed: true),
            LaterPictures.BehindTheFirstAlone => Several(pictures, gap: 0, isIndexed: false),
            _ => Several(pictures, gap: 0, isIndexed: true, indexError: 3),
        };
        byte[] latitude = [0, 0, 0, 48, 0, 0, 0, 1, 0, 0, 0, 51];
        Assert.True(source.AsSpan().IndexOf(latitude) > 0);

        (byte[] output, MetadataWriteResult result) = Rewrite(source, new MetadataEdit().RemoveGps());

        Assert.Equal(source.Length, output.Length);
        Assert.Equal(-1, output.AsSpan().IndexOf(latitude));
        Assert.Equal(-1, output.AsSpan().IndexOf("GPSLatitude"u8));
        for (int i = 0; i < pictures.Length; i++)
        {
            int end = i + 1 < starts.Length ? (int)starts[i + 1] : output.Length;
            byte[] picture = output[(int)starts[i]..end];
            Assert.Equal([0xFF, 0xD8], picture[..2]);
            MetadataSet set = Read(picture);
            Assert.Null(set.Properties.Gps);
            Assert.Equal(i % 2 == 1, set.Exif?.Ifd0.Find(ExifTags.Artist) is not null);
            AssertSamePixels(plain, picture);
        }

        Assert.Equal(kind == LaterPictures.WithAStaleIndex ? 3 : 0, result.Warnings.Count);
        if (kind != LaterPictures.BehindTheFirstAlone)
        {
            Assert.Equal(MpEntries(source).Entries, MpEntries(output).Entries);
        }
    }

    // A packet in its short form may take more bytes once it is written again, so the pictures behind it move.
    [Fact]
    public void Mpf_entries_follow_a_later_picture_that_grows()
    {
        byte[] plain = Picture(new MetadataEdit());
        string attributes = string.Concat(Enumerable.Range(0, 60).Select(i => $" t:a{i}='{i}'"));
        byte[] packet = Encoding.UTF8.GetBytes(
            "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>"
                + $"<rdf:Description xmlns:t='t:' xmlns:e='{ExifSchema}' e:GPSLatitude='1,2N'{attributes}/></rdf:RDF></x:xmpmeta>"
        );
        byte[] body = [.. XmpSignature, .. packet];
        byte[] tight =
        [
            .. plain[..2],
            0xFF,
            0xE1,
            (byte)((body.Length + 2) >> 8),
            (byte)(body.Length + 2),
            .. body,
            .. plain[2..],
        ];
        byte[][] pictures = [Picture(Located()), tight, plain, tight];
        (byte[] source, _) = Several(pictures, gap: 5, isIndexed: true);

        (byte[] output, _) = Rewrite(source, new MetadataEdit().RemoveGps());

        Assert.Equal(-1, output.AsSpan().IndexOf("GPSLatitude"u8));
        var (header, entries) = MpEntries(output);
        Assert.True(entries[1].Size > tight.Length, "The packet did not grow.");
        long at = 0;
        for (int i = 0; i < pictures.Length; i++)
        {
            Assert.Equal(i == 0 ? 0 : at, i == 0 ? 0 : header + entries[i].Offset);
            byte[] picture = output.AsSpan((int)at, (int)entries[i].Size).ToArray();
            Assert.Equal([0xFF, 0xD9], picture[^2..]);
            Assert.Null(Read(picture).Properties.Gps);
            AssertSamePixels(plain, picture);
            at += picture.Length + 5;
        }

        Assert.Equal(output.Length, at);
    }

    [Fact]
    public void Removed_kinds_go_from_every_picture_and_other_edits_change_the_first()
    {
        byte[] located = Picture(Located());
        (byte[] source, long[] starts) = Several([located, located], gap: 0, isIndexed: true);

        (byte[] stripped, _) = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif | MetadataKinds.Xmp));
        (byte[] described, _) = Rewrite(source, new MetadataEdit().SetDescription("Harbour"));

        Assert.Equal(-1, stripped.AsSpan().IndexOf(ExifSignature));
        Assert.Equal(-1, stripped.AsSpan().IndexOf(XmpSignature));
        AssertSamePixels(located, SecondImage(stripped));
        Assert.Equal("Harbour", Read(described).Properties.Description);
        Assert.Equal(source[(int)starts[1]..], SecondImage(described));
    }

    [Fact]
    public void A_later_picture_that_cannot_be_searched_refuses_a_removal()
    {
        byte[] plain = Picture(new MetadataEdit());
        byte[] located = Picture(Located());
        byte[] broken = [.. located];
        int exif = broken.AsSpan().IndexOf(ExifSignature) + ExifSignature.Length;
        BinaryPrimitives.WriteUInt32BigEndian(broken.AsSpan(exif + 4), 0xFFFF_FF00);
        (byte[] unreadable, _) = Several([plain, broken], gap: 0, isIndexed: true);
        (byte[] cut, long[] starts) = Several([plain, located], gap: 0, isIndexed: true);
        cut = cut[..((int)starts[1] + 40)];

        Assert.Throws<MalformedFileException>(() => Rewrite(unreadable, new MetadataEdit().RemoveGps()));
        Assert.Throws<MalformedFileException>(() => Rewrite(cut, new MetadataEdit().RemoveGps()));
        Assert.NotEmpty(Rewrite(unreadable, new MetadataEdit().SetRating(3)).Output);

        var replace = new MetadataWriteOptions { ReplaceUnreadableBlocks = true };
        (byte[] output, MetadataWriteResult result) = Rewrite(unreadable, new MetadataEdit().RemoveGps(), replace);
        Assert.Null(Read(SecondImage(output)).Exif);
        Assert.Contains(result.Warnings, w => w.Kind == MetadataWarningKind.Exif);
    }

    [Fact]
    public void Remove_gps_copies_a_file_without_a_position()
    {
        byte[] plain = Picture(new MetadataEdit().SetRating(3));
        (byte[] source, _) = Several([plain, plain], gap: 0, isIndexed: true);

        Assert.Equal(source, Rewrite(source, new MetadataEdit().RemoveGps()).Output);
    }

    private static MetadataEdit Located() =>
        new MetadataEdit()
            .SetGps(48.8583, 2.2945, 35)
            .SetXmpProperty(ExifSchema, "GPSLatitude", XmpProperty.Simple("48,51.498N"))
            .SetXmpProperty(ExifSchema, "GPSLongitude", XmpProperty.Simple("2,17.67E"));

    private static byte[] Picture(MetadataEdit edit)
    {
        using var buffer = Darkraise.Imaging.Pixels.PixelBuffer.Allocate(16, 16, Darkraise.Imaging.Pixels.PixelFormat.Gray8);
        buffer.GetPlane(0).Span.Fill(90);
        using var file = new MemoryStream();
        new Darkraise.Imaging.Codecs.Jpeg.JpegCodec().Encode(
            [new EncodeFrame(buffer)],
            file,
            new Darkraise.Imaging.Codecs.Jpeg.JpegEncoderOptions(),
            TestContext.Current.CancellationToken
        );
        return Rewrite(file.ToArray(), edit).Output;
    }

    // The pictures with gap zero bytes behind each, and where each starts; indexed, the first holds an MPF segment that
    // names them all, each indexError bytes off.
    private static (byte[] File, long[] Starts) Several(byte[][] pictures, int gap, bool isIndexed, int indexError = 0)
    {
        const int Header = 10;
        int entriesAt = 8 + 2 + (3 * 12) + 4;
        int segment = isIndexed ? 8 + entriesAt + (16 * pictures.Length) : 0;
        var starts = new long[pictures.Length];
        long at = pictures[0].Length + segment + gap;
        for (int i = 1; i < pictures.Length; i++)
        {
            starts[i] = at;
            at += pictures[i].Length + gap;
        }

        var file = new List<byte>(pictures[0][..2]);
        if (isIndexed)
        {
            file.AddRange([0xFF, 0xE2, (byte)((segment - 2) >> 8), (byte)(segment - 2), .. "MPF\0MM\0*"u8, .. U32(8), 0, 3]);
            file.AddRange([0xB0, 0x00, 0, 7, .. U32(4), .. "0100"u8]);
            file.AddRange([0xB0, 0x01, 0, 4, .. U32(1), .. U32((uint)pictures.Length)]);
            file.AddRange([0xB0, 0x02, 0, 7, .. U32((uint)(16 * pictures.Length)), .. U32((uint)entriesAt), .. U32(0)]);
            for (int i = 0; i < pictures.Length; i++)
            {
                uint size = (uint)(pictures[i].Length + (i == 0 ? segment : 0));
                file.AddRange([.. U32(0), .. U32(size), .. U32(i == 0 ? 0 : (uint)(starts[i] - Header + indexError)), .. U32(0)]);
            }
        }

        file.AddRange(pictures[0][2..]);
        file.AddRange(new byte[gap]);
        foreach (byte[] picture in pictures[1..])
        {
            file.AddRange(picture);
            file.AddRange(new byte[gap]);
        }

        return ([.. file], starts);

        static byte[] U32(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];
    }

    private static (byte[] Output, MetadataWriteResult Result) Rewrite(
        byte[] file,
        MetadataEdit edit,
        MetadataWriteOptions? options = null
    )
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var output = new MemoryStream();
        var result = MetadataWriter.Rewrite(source, output, edit, options, TestContext.Current.CancellationToken);
        return (output.ToArray(), result);
    }

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    private static void AssertSamePixels(byte[] expected, byte[] actual)
    {
        var registry = CodecRegistry.CreateDefault();
        using IByteSource expectedSource = ByteSource.FromMemory(expected);
        using IByteSource actualSource = ByteSource.FromMemory(actual);
        using var a = registry.DecodeToBuffer(expectedSource, cancellationToken: TestContext.Current.CancellationToken);
        using var b = registry.DecodeToBuffer(actualSource, cancellationToken: TestContext.Current.CancellationToken);
        Assert.Equal((a.Width, a.Height, a.Format), (b.Width, b.Height, b.Format));
        for (int plane = 0; plane < a.Format.PlaneCount; plane++)
        {
            Assert.True(a.GetPlane(plane).Span.SequenceEqual(b.GetPlane(plane).Span), $"plane {plane} differs");
        }
    }

    // The segments before the first SOS: marker and body.
    private static List<(byte Marker, byte[] Body)> Segments(byte[] jpeg)
    {
        var segments = new List<(byte, byte[])>();
        int at = 2;
        while (at + 4 <= jpeg.Length && jpeg[at] == 0xFF && jpeg[at + 1] != 0xDA)
        {
            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            segments.Add((jpeg[at + 1], jpeg.AsSpan(at + 4, length - 2).ToArray()));
            at += 2 + length;
        }

        return segments;
    }

    private static int ScanStart(byte[] jpeg) => 2 + Segments(jpeg).Sum(s => 4 + s.Body.Length);

    private static List<byte> Markers(byte[] jpeg) => Segments(jpeg).Select(s => s.Marker).ToList();

    private static List<byte[]> Bodies(byte[] jpeg, byte marker) =>
        Segments(jpeg).Where(s => s.Marker == marker).Select(s => s.Body).ToList();

    private static byte[] SegmentBytes(byte[] jpeg, byte[] signature) =>
        Segments(jpeg).Select(s => s.Body).First(b => b.AsSpan().StartsWith(signature));

    // The MP header's absolute offset and the MP entries' (size, offset) of the MPF APP2.
    private static (long Header, List<(uint Size, uint Offset)> Entries) MpEntries(byte[] jpeg)
    {
        int at = 2;
        while (true)
        {
            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            if (jpeg[at + 1] == 0xE2 && jpeg.AsSpan(at + 4).StartsWith("MPF\0"u8))
            {
                break;
            }

            at += 2 + length;
        }

        int header = at + 8;
        bool little = jpeg[header] == (byte)'I';
        uint U32(int i) =>
            little
                ? BinaryPrimitives.ReadUInt32LittleEndian(jpeg.AsSpan(i))
                : BinaryPrimitives.ReadUInt32BigEndian(jpeg.AsSpan(i));
        int U16(int i) =>
            little
                ? BinaryPrimitives.ReadUInt16LittleEndian(jpeg.AsSpan(i))
                : BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(i));
        int ifd = header + (int)U32(header + 4);
        for (int i = 0; i < U16(ifd); i++)
        {
            int entry = ifd + 2 + (12 * i);
            if (U16(entry) == 0xB002)
            {
                int count = (int)U32(entry + 4) / 16;
                int values = header + (int)U32(entry + 8);
                return (
                    header,
                    Enumerable.Range(0, count).Select(k => (U32(values + (16 * k) + 4), U32(values + (16 * k) + 8))).ToList()
                );
            }
        }

        throw new InvalidOperationException("The MPF segment has no MP entries.");
    }

    // The JPEG with its APP13 segments replaced by one holding the resource block.
    private static byte[] WithIrb(byte[] jpeg, byte[] irb)
    {
        var output = new List<byte> { 0xFF, 0xD8 };
        bool placed = false;
        int at = 2;
        while (jpeg[at + 1] != 0xDA)
        {
            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            if (jpeg[at + 1] != 0xED)
            {
                output.AddRange(jpeg.AsSpan(at, 2 + length));
            }
            else if (!placed)
            {
                placed = true;
                int body = 2 + PhotoshopSignature.Length + irb.Length;
                output.AddRange([0xFF, 0xED, (byte)(body >> 8), (byte)body, .. PhotoshopSignature, .. irb]);
            }

            at += 2 + length;
        }

        Assert.True(placed);
        output.AddRange(jpeg.AsSpan(at));
        return [.. output];
    }

    // The JPEG with its EXIF and standard XMP APP1 segments each repeated right after themselves.
    private static byte[] WithDuplicates(byte[] jpeg)
    {
        var output = new List<byte> { 0xFF, 0xD8 };
        int at = 2;
        while (jpeg[at + 1] != 0xDA)
        {
            int length = BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
            var segment = jpeg.AsSpan(at, 2 + length);
            output.AddRange(segment);
            var body = segment[4..];
            if (jpeg[at + 1] == 0xE1 && (body.StartsWith(ExifSignature) || body.StartsWith(XmpSignature)))
            {
                output.AddRange(segment);
            }

            at += 2 + length;
        }

        output.AddRange(jpeg.AsSpan(at));
        return [.. output];
    }

    private static byte[] SecondImage(byte[] mpf)
    {
        var (header, entries) = MpEntries(mpf);
        return mpf.AsSpan((int)(header + entries[1].Offset), (int)entries[1].Size).ToArray();
    }

    private static ulong Number(ExifEntry entry) =>
        entry.TryGetUInt16s(out ushort[] shorts) ? shorts[0]
        : entry.TryGetUInt32s(out uint[] longs) ? longs[0]
        : throw new InvalidOperationException("Not a number.");
}

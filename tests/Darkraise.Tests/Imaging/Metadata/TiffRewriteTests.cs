using System.Buffers.Binary;
using System.Reflection;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Codecs.Tiff;
using Darkraise.Imaging.Formats.Raw.Dng;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Containers;
using Darkraise.Imaging.Metadata.Exif;
using Darkraise.Imaging.Tests.Codecs.Tiff;
using Darkraise.IO;
using Xunit;
using static Darkraise.Imaging.Tests.Metadata.MetadataWriterTests;

namespace Darkraise.Imaging.Tests.Metadata;

// The TIFF append-only rewrite (spec §4): the source copied, changed IFDs and values after its end, pointers repointed
// and every range the rewrite unreferences zeroed (A4, A12, A15, A32).
public sealed class TiffRewriteTests
{
    private const ushort JpgFromRaw = 0x002E;

    [Fact]
    public void Append_only()
    {
        byte[] source = CaseBytes("tiff-full");
        byte[] description = Encoding.ASCII.GetBytes("A new description for the append-only rewrite\0");
        var edit = new MetadataEdit().SetExifEntry(
            ExifIfdKind.Ifd0,
            ExifTags.ImageDescription,
            2,
            (uint)description.Length,
            description
        );

        byte[] output = Rewrite(source, edit);

        Assert.Equal(42, U16(source, 2));
        uint ifd0 = U32(source, 4);
        uint newIfd0 = U32(output, 4);
        Assert.True(newIfd0 >= source.Length, $"The new IFD0 at {newIfd0} is inside the {source.Length}-byte source.");
        // The old IFD0 table and the old description's bytes are the ranges this rewrite unreferences.
        var oldDescription = Value(source, ifd0, ExifTags.ImageDescription);
        var allowed = new List<(long, long)> { (4, 8), Table(source, ifd0), oldDescription };
        AssertOnlyZeroedOrAllowed(source, output, allowed);
        AssertZeros(output, Table(source, ifd0));
        AssertZeros(output, oldDescription);

        MetadataSet before = Read(source);
        MetadataSet after = Read(output);
        Assert.True(after.Exif!.Ifd0.Find(ExifTags.ImageDescription)!.TryGetAscii(out string text));
        Assert.Equal("A new description for the append-only rewrite", text);
        using IByteSource sourceBytes = ByteSource.FromMemory(source);
        using IByteSource outputBytes = ByteSource.FromMemory(output);
        Assert.Equal(
            before.Exif!.Ifd0.Find(ExifTags.StripOffsets)!.ReadValue(sourceBytes),
            after.Exif.Ifd0.Find(ExifTags.StripOffsets)!.ReadValue(outputBytes)
        );
        Assert.Equal(
            before.Exif.Ifd0.Find(ExifTags.Artist)!.Value.ToArray(),
            after.Exif.Ifd0.Find(ExifTags.Artist)!.Value.ToArray()
        );
        Assert.NotNull(after.Exif.Gps);
        Assert.Equal(before.Xmp!.ToBytes(), after.Xmp!.ToBytes());
    }

    // BigTIFF: 8-byte offsets, a 16-bit-count-free table of 20-byte entries, and the IFD0 pointer at byte 8.
    [Fact]
    public void Append_only_bigtiff()
    {
        byte[] source = CaseBytes("bigtiff-tile-tables");
        Assert.Equal(43, U16(source, 2));
        byte[] artist = Encoding.ASCII.GetBytes("An artist name longer than the eight bytes a BigTIFF entry holds inline\0");
        var edit = new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, (uint)artist.Length, artist);

        byte[] output = Rewrite(source, edit);

        Assert.Equal(43, U16(output, 2));
        ulong ifd0 = U64(source, 8);
        ulong newIfd0 = U64(output, 8);
        Assert.True(newIfd0 >= (ulong)source.Length, $"The new IFD0 at {newIfd0} is inside the {source.Length}-byte source.");
        var oldTable = BigTable(source, ifd0);
        var allowed = new List<(long, long)> { (8, 16), oldTable };
        if (BigValue(source, ifd0, ExifTags.Artist) is { } oldArtist)
        {
            allowed.Add(oldArtist);
            AssertZeros(output, oldArtist);
        }

        AssertOnlyZeroedOrAllowed(source, output, allowed);
        AssertZeros(output, oldTable);

        MetadataSet before = Read(source);
        MetadataSet after = Read(output);
        Assert.True(after.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string text));
        Assert.Equal("An artist name longer than the eight bytes a BigTIFF entry holds inline", text);
        using IByteSource sourceBytes = ByteSource.FromMemory(source);
        using IByteSource outputBytes = ByteSource.FromMemory(output);
        Assert.Equal(
            before.Exif!.Ifd0.Find(ExifTags.TileOffsets)!.ReadValue(sourceBytes),
            after.Exif.Ifd0.Find(ExifTags.TileOffsets)!.ReadValue(outputBytes)
        );
    }

    [Theory]
    [InlineData("tiff-full")]
    [InlineData("dng-trimmed")]
    public void Remove_gps_zeroes(string id)
    {
        byte[] source = CaseBytes(id);
        Assert.Equal(42, U16(source, 2));
        MetadataSet before = Read(source);
        ExifData exif = before.Exif!;
        Assert.True(exif.Ifd0.Find(ExifTags.GpsIfd)!.TryGetUInt32s(out uint[] gpsPointer));
        var gpsTable = (Start: (long)gpsPointer[0], End: gpsPointer[0] + 2L + (12L * exif.Gps!.Entries.Count) + 4);
        var gpsValues = exif
            .Gps.Entries.Where(e => !e.IsDeferred && e.Value.Length > 4)
            .Select(e => (Start: e.ValueOffset, End: e.ValueOffset + e.Value.Length, Bytes: e.Value.ToArray()))
            .ToList();

        byte[] output = Rewrite(source, new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.GpsIfd));

        var ifd0Table = Table(source, U32(source, 4));
        var allowed = new List<(long, long)> { (4, 8), ifd0Table, (gpsTable.Start, gpsTable.End) };
        allowed.AddRange(gpsValues.Select(v => (v.Start, v.End)));
        AssertOnlyZeroedOrAllowed(source, output, allowed);
        foreach (var (start, end) in allowed.Skip(1))
        {
            AssertZeros(output, (start, end));
        }

        foreach (var value in gpsValues.Where(v => exif.Gps.Entries.First(e => e.ValueOffset == v.Start).Type is 5 or 10))
        {
            Assert.Equal(-1, output.AsSpan().IndexOf(value.Bytes));
        }

        MetadataSet after = Read(output);
        Assert.Null(after.Exif!.Gps);
        Assert.Null(after.Exif.Ifd0.Find(ExifTags.GpsIfd));
        Assert.Equal(exif.Ifd0.Find(ExifTags.Artist)!.Value.ToArray(), after.Exif.Ifd0.Find(ExifTags.Artist)!.Value.ToArray());
    }

    [Fact]
    public void Block_tags_rewritten()
    {
        byte[] source = CaseBytes("tiff-full");
        MetadataSet before = Read(source);
        ExifEntry xmp = before.Exif!.Ifd0.Find(ExifTags.Xmp)!;
        byte[] packet = xmp.Value.ToArray();
        // png-full's profile with its creation year changed: valid, and unlike tiff-full's.
        byte[] profile = Read(CaseBytes("png-full")).Icc!.Bytes.ToArray();
        profile[25] ^= 0x01;
        var edit = new MetadataEdit().Remove(MetadataKinds.Xmp).SetIptc(2, 120, ["A new caption"]).SetIccProfile(profile);

        byte[] output = Rewrite(source, edit);

        // A32: the removed packet occurs nowhere, its old range is zeros.
        Assert.Equal(-1, output.AsSpan().IndexOf(packet));
        AssertZeros(output, (xmp.ValueOffset, xmp.ValueOffset + packet.Length));
        MetadataSet after = Read(output);
        Assert.Null(after.Xmp);
        Assert.Null(after.Exif!.Ifd0.Find(ExifTags.Xmp));
        Assert.Equal(["A new caption"], after.Iptc!.GetStrings(2, 120));
        ExifEntry iptc = after.Exif.Ifd0.Find(ExifTags.Iptc)!;
        Assert.Equal(4, iptc.Type);
        Assert.Equal(profile, after.Icc!.Bytes.ToArray());
        Assert.Empty(after.Warnings);
    }

    // A host that carries XMP and IPTC as IFD0 entries reads back the bytes it gave. The IIM is typed LONG, so its
    // big-endian values are the stored bytes swapped in fours when the file is little-endian.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Block_tags_set_as_entries_read_back_byte_exact(bool little)
    {
        byte[] source = OnePage(little, out uint stripAt, out byte[] strip);
        byte[] packet = Encoding.UTF8.GetBytes(
            "<?xpacket begin=\"\" id=\"W5M0MpCehiHzreSzNTczkc9d\"?><x:xmpmeta xmlns:x=\"adobe:ns:meta/\">"
                + "<rdf:RDF xmlns:rdf=\"http://www.w3.org/1999/02/22-rdf-syntax-ns#\"/></x:xmpmeta><?xpacket end=\"w\"?>"
        );
        byte[] iim = [0x1C, 0x02, 0x78, 0x00, 0x05, .. "hello"u8, 0, 0];
        byte[] longs = [.. iim];
        for (int i = 0; little && i < longs.Length; i += 4)
        {
            longs.AsSpan(i, 4).Reverse();
        }

        byte[] output = Rewrite(
            source,
            new MetadataEdit()
                .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Xmp, 1, (uint)packet.Length, packet)
                .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Iptc, 4, (uint)(longs.Length / 4), longs)
        );

        MetadataSet after = Read(output);
        Assert.Empty(after.Warnings);
        ImageMetadata blocks = after.ToBlocks();
        Assert.Equal(packet, blocks.Xmp);
        Assert.Equal(iim, blocks.Iptc);
        using IByteSource before = ByteSource.FromMemory(source);
        using IByteSource rewritten = ByteSource.FromMemory(output);
        Assert.Equal(
            Read(source).Exif!.Ifd0.Find(ExifTags.StripOffsets)!.ReadValue(before),
            after.Exif!.Ifd0.Find(ExifTags.StripOffsets)!.ReadValue(rewritten)
        );
        Assert.Equal(strip, output.AsSpan((int)stripAt, strip.Length).ToArray());
    }

    [Fact]
    public void Interop_repointed_under_new_ifd0()
    {
        byte[] source = CaseBytes("tiff-full");
        byte[] description = Encoding.ASCII.GetBytes("Changed\0");
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Ifd0, ExifTags.ImageDescription, 2, (uint)description.Length, description)
            .SetExifEntry(ExifIfdKind.Interop, ExifTags.InteroperabilityIndex, 2, 4, "THM\0"u8.ToArray());

        byte[] output = Rewrite(source, edit);

        // IFD0 and the Interop IFD move; the Exif IFD stays, its Interop pointer repointed in place.
        MetadataSet after = Read(output);
        Assert.Empty(after.Warnings);
        Assert.True(after.Exif!.Interop!.Find(ExifTags.InteroperabilityIndex)!.TryGetAscii(out string index));
        Assert.Equal("THM", index);
        Assert.Equal(Read(source).Exif!.ExifIfd!.Entries.Count, after.Exif.ExifIfd!.Entries.Count);
    }

    [Fact]
    public void Unreadable_irb_beside_iim_kept()
    {
        byte[] garbage = "not a Photoshop resource block"u8.ToArray();
        byte[] source = Rewrite(
            CaseBytes("tiff-full"),
            new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.PhotoshopResources, 7, (uint)garbage.Length, garbage)
        );
        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();

        MetadataWriteResult result = MetadataWriter.Rewrite(
            bytes,
            output,
            new MetadataEdit().SetIptc(2, 120, ["A caption"]),
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Contains(result.Warnings, w => w.Kind == MetadataWarningKind.Iptc && w.Message.Contains("kept as stored"));
        MetadataSet after = Read(output.ToArray());
        Assert.Equal(garbage, after.Exif!.Ifd0.Find(ExifTags.PhotoshopResources)!.Value.ToArray());
        Assert.Equal(["A caption"], after.Iptc!.GetStrings(2, 120));
    }

    [Fact]
    public void Remove_exif_keeps_image_tags()
    {
        byte[] source = CaseBytes("tiff-full");

        byte[] output = Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif));

        ExifData before = Read(source).Exif!;
        ExifData after = Read(output).Exif!;
        Assert.Null(after.ExifIfd);
        Assert.Null(after.Gps);
        Assert.Null(after.Interop);
        Assert.Null(after.Ifd0.Find(ExifTags.Artist));
        Assert.Equal(before.Ifd0.Find(ExifTags.Make)!.Value.ToArray(), after.Ifd0.Find(ExifTags.Make)!.Value.ToArray());
        Assert.NotNull(after.Ifd0.Find(ExifTags.StripOffsets));
        Assert.NotNull(after.Ifd0.Find(ExifTags.Xmp));
    }

    [Fact]
    public void Remove_exif_reports_the_maker_note_it_keeps()
    {
        byte[] file = CaseBytes("nef-trimmed");
        Assert.NotNull(Read(file).Exif!.ExifIfd!.Find(ExifTags.MakerNote));
        using IByteSource source = ByteSource.FromMemory(file);
        using var output = new MemoryStream();

        var result = MetadataWriter.Rewrite(
            source,
            output,
            new MetadataEdit().Remove(MetadataKinds.Exif),
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Equal(MakerNoteOutcome.Kept, result.MakerNote);
        Assert.NotNull(Read(output.ToArray()).Exif!.ExifIfd!.Find(ExifTags.MakerNote));
        using IByteSource plain = ByteSource.FromMemory(CaseBytes("tiff-full"));
        var plainResult = MetadataWriter.Rewrite(
            plain,
            Stream.Null,
            new MetadataEdit().Remove(MetadataKinds.Exif),
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.Null(plainResult.MakerNote);
    }

    [Fact]
    public void An_unknown_type_value_past_the_field_is_cut_with_a_warning()
    {
        using IByteSource source = ByteSource.FromMemory(CaseBytes("tiff-full"));
        using var output = new MemoryStream();

        var result = MetadataWriter.Rewrite(
            source,
            output,
            new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, 0xC7FF, 99, 1, new byte[16]),
            cancellationToken: TestContext.Current.CancellationToken
        );

        Assert.Single(result.Warnings, w => w.Kind == MetadataWarningKind.Exif && w.Message.Contains("unknown type 99"));
    }

    [Fact]
    public void Classic_4gib_refused()
    {
        byte[] file = CaseBytes("tiff-full");
        using var source = new LongSource(file, (1L << 32) - 16);
        using var output = new MemoryStream();
        byte[] description = Encoding.ASCII.GetBytes(new string('d', 99) + "\0");
        var edit = new MetadataEdit().SetExifEntry(
            ExifIfdKind.Ifd0,
            ExifTags.ImageDescription,
            2,
            (uint)description.Length,
            description
        );

        var e = Assert.Throws<ImageLimitExceededException>(() =>
            MetadataWriter.Rewrite(source, output, edit, cancellationToken: TestContext.Current.CancellationToken)
        );

        Assert.Contains("4 GiB", e.Message);
        Assert.Equal(0, output.Length);
    }

    // A pointer tag the reader does not follow (SubIFDs inside the Exif IFD) still bounds the rewrite's zeroing walk:
    // one naming more IFDs than MaxIfds is refused before a byte is written.
    [Fact]
    public void Pointer_naming_too_many_ifds_refused()
    {
        const int Named = 300;
        var file = new List<byte> { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 };
        void U16At(ushort v) => file.AddRange([(byte)v, (byte)(v >> 8)]);
        void U32At(uint v) => file.AddRange([(byte)v, (byte)(v >> 8), (byte)(v >> 16), (byte)(v >> 24)]);
        U16At(2);
        U16At(ExifTags.ImageDescription);
        U16At(2);
        U32At(4);
        file.AddRange("old\0"u8.ToArray());
        U16At(0x8769);
        U16At(4);
        U32At(1);
        U32At(38);
        U32At(0);
        U16At(1);
        U16At(ExifTags.SubIfds);
        U16At(4);
        U32At(Named);
        U32At(56);
        U32At(0);
        for (int i = 0; i < Named; i++)
        {
            U32At((uint)(2000 + (i * 2)));
        }

        byte[] source = [.. file];
        Assert.NotNull(Read(source).Exif);
        byte[] description = "new\0"u8.ToArray();
        var edit = new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.ImageDescription, 2, 4, description);

        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();
        var e = Assert.Throws<ImageLimitExceededException>(() =>
            MetadataWriter.Rewrite(bytes, output, edit, cancellationToken: TestContext.Current.CancellationToken)
        );

        Assert.Contains("MaxIfds", e.Message);
        Assert.Equal(0, output.Length);
    }

    [Fact]
    public void Thumbnail_edits_refused()
    {
        byte[] source = CaseBytes("tiff-full");
        foreach (
            var edit in new[] { new MetadataEdit().SetThumbnail([0xFF, 0xD8, 0xFF, 0xD9]), new MetadataEdit().RemoveThumbnail() }
        )
        {
            using IByteSource bytes = ByteSource.FromMemory(source);
            using var output = new MemoryStream();

            Assert.Throws<NotSupportedException>(() =>
                MetadataWriter.Rewrite(bytes, output, edit, cancellationToken: TestContext.Current.CancellationToken)
            );

            Assert.Equal(0, output.Length);
        }
    }

    [Fact]
    public void Later_pages_untouched()
    {
        byte[] source = ThreePages(out uint[] pages);
        byte[] artist = Encoding.ASCII.GetBytes("The second page's new artist\0");

        byte[] output = Rewrite(
            source,
            new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd1, ExifTags.Artist, 2, (uint)artist.Length, artist)
        );

        // IFD0 keeps its place, its next pointer now naming the appended second page, whose next pointer still names
        // the third page at its old offset with its old bytes.
        Assert.Equal(pages[0], U32(output, 4));
        var first = Table(source, pages[0]);
        uint second = U32(output, (int)first.End - 4);
        Assert.True(second >= source.Length);
        var secondTable = Table(output, second);
        Assert.Equal(pages[2], U32(output, (int)secondTable.End - 4));
        var third = Table(source, pages[2]);
        Assert.Equal(
            source.AsSpan((int)third.Start).ToArray(),
            output.AsSpan((int)third.Start, source.Length - (int)third.Start).ToArray()
        );
        AssertOnlyZeroedOrAllowed(
            source,
            output,
            [(first.End - 4, first.End), Table(source, pages[1]), Value(source, pages[1], ExifTags.Artist)]
        );

        MetadataSet set = Read(output);
        Assert.True(set.Exif!.Ifd1!.Find(ExifTags.Artist)!.TryGetAscii(out string text));
        Assert.Equal("The second page's new artist", text);
        Assert.True(set.Exif.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string firstArtist));
        Assert.Equal("Page one artist", firstArtist);
    }

    [Fact]
    public void Rw2_rewrite()
    {
        byte[] source = CaseBytes("rw2-trimmed");
        MetadataSet before = Read(source);
        byte[] artist = Encoding.ASCII.GetBytes("New RW2 artist\0");

        byte[] output = Rewrite(
            source,
            new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist, 2, (uint)artist.Length, artist)
        );

        MetadataSet after = Read(output);
        Assert.True(after.Exif!.Ifd0.Find(ExifTags.Artist)!.TryGetAscii(out string text));
        Assert.Equal("New RW2 artist", text);
        Assert.Equal(
            before.Exif!.ExifIfd!.Find(ExifTags.ExposureTime)!.Value.ToArray(),
            after.Exif.ExifIfd!.Find(ExifTags.ExposureTime)!.Value.ToArray()
        );

        // Task 2 found the camera EXIF in the JpgFromRaw JPEG: the edit lands in a new copy of it after the source's
        // end, the old copy zeroed and the image segments from SOS on unchanged.
        var oldJpeg = Assert.Single(before.Thumbnails, t => t.Source == ThumbnailSource.JpgFromRaw);
        var newJpeg = Assert.Single(after.Thumbnails, t => t.Source == ThumbnailSource.JpgFromRaw);
        Assert.True(newJpeg.Offset >= source.Length);
        int field = Rw2FieldOffset(output, JpgFromRaw);
        Assert.Equal((uint)newJpeg.Offset, U32(output, field + 8));
        Assert.Equal((uint)newJpeg.Length, U32(output, field + 4));
        AssertZeros(output, (oldJpeg.Offset, oldJpeg.Offset + oldJpeg.Length));
        byte[] oldBytes = source.AsSpan((int)oldJpeg.Offset, (int)oldJpeg.Length).ToArray();
        byte[] newBytes = output.AsSpan((int)newJpeg.Offset, (int)newJpeg.Length).ToArray();
        Assert.Equal(oldBytes.AsSpan(Sos(oldBytes)).ToArray(), newBytes.AsSpan(Sos(newBytes)).ToArray());
        Assert.NotEqual(U32(source, 4), U32(output, 4));
    }

    // Properties read an RW2's own IFDs (ExifTool's main document), and its Exif IFD holds the capture date, so an
    // edit that only reached the JpgFromRaw EXIF read back as the old date.
    [Fact]
    public void Rw2_capture_date_edit_reads_back()
    {
        byte[] source = CaseBytes("rw2-trimmed");
        var date = new MetadataDateTime(new DateTime(2021, 3, 4, 5, 6, 7), TimeSpan.FromHours(9));

        byte[] output = Rewrite(source, new MetadataEdit().SetCaptureDate(date));

        Assert.Equal(date, Read(output).Properties.CaptureDate);
    }

    [Fact]
    public void Rw2_gps_edit_reads_back()
    {
        byte[] source = CaseBytes("rw2-trimmed");

        byte[] output = Rewrite(source, new MetadataEdit().SetGps(35.5, 139.25, 12));

        var gps = Read(output).Properties.Gps;
        Assert.NotNull(gps);
        Assert.Equal(35.5, gps.Value.Latitude, 6);
        Assert.Equal(139.25, gps.Value.Longitude, 6);
        Assert.Equal(12, gps.Value.Altitude!.Value, 6);
    }

    // What a damaged file names past its end would come to name the bytes the rewrite appends.
    [Theory]
    [InlineData("next")]
    [InlineData("interop")]
    [InlineData("ifd0-value")]
    [InlineData("exif-value")]
    public void An_edit_of_a_file_that_names_bytes_past_its_end_is_refused(string damaged)
    {
        byte[] source = CaseBytes("tiff-full");
        uint ifd0 = U32(source, 4);
        uint exif = U32(source, Entry(source, ifd0, ExifTags.ExifIfd) + 8);
        int field = damaged switch
        {
            "next" => (int)Table(source, ifd0).End - 4,
            "interop" => Entry(source, exif, ExifTags.InteropIfd) + 8,
            "ifd0-value" => Entry(source, ifd0, ExifTags.ImageDescription) + 8,
            _ => Entry(source, exif, ExifTags.DateTimeOriginal) + 8,
        };
        for (int past = -1; past < 200; past++)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(field), (uint)(source.Length + past));
            AssertRefused(source, new MetadataEdit().SetRating(3));
        }

        // Past the output's end too, it names nothing in either file.
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(field), 1_000_000);
        byte[] output = Rewrite(source, new MetadataEdit().SetRating(3));

        MetadataSet before = Read(source);
        MetadataSet after = Read(output);
        Assert.Equal(3, after.Properties.Rating);
        Assert.Equal(before.Properties.Description, after.Properties.Description);
        Assert.Equal(before.Warnings.Count, after.Warnings.Count);
    }

    [Theory]
    [InlineData(18)]
    [InlineData(16)]
    [InlineData(14)]
    public void An_edit_of_a_file_whose_last_page_names_or_has_no_next_pointer_past_the_end_is_refused(int bytesOfLastPage)
    {
        byte[] file = CaseBytes("tiff-full");
        int next = (int)Table(file, U32(file, 4)).End - 4;
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(next), (uint)file.Length);
        byte[] first = [1, 0, 0x00, 0x01, 3, 0, 1, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 0];
        byte[] last = [1, 0, 0x00, 0x01, 3, 0, 1, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 0];
        BinaryPrimitives.WriteUInt32LittleEndian(first.AsSpan(first.Length - 4), (uint)(file.Length + first.Length));
        byte[] sound = [.. file, .. first, .. last];
        Assert.Equal(3, Read(Rewrite(sound, new MetadataEdit().SetRating(3))).Properties.Rating);

        BinaryPrimitives.WriteUInt32LittleEndian(sound.AsSpan(sound.Length - 4), (uint)sound.Length + 40);
        AssertRefused(sound[..(sound.Length - last.Length + bytesOfLastPage)], new MetadataEdit().SetRating(3));
    }

    [Fact]
    public void An_ifd1_entry_is_set_unless_the_file_is_cut_inside_ifd0s_next_pointer()
    {
        byte[] whole = [.. "II*\0"u8, 8, 0, 0, 0, 1, 0, 0x00, 0x01, 3, 0, 1, 0, 0, 0, 5, 0, 0, 0, 0, 0, 0, 0];
        byte[] artist = "Second page\0"u8.ToArray();
        var edit = new MetadataEdit().SetExifEntry(ExifIfdKind.Ifd1, ExifTags.Artist, 2, (uint)artist.Length, artist);

        Assert.True(Read(Rewrite(whole, edit)).Exif!.Ifd1!.Find(ExifTags.Artist)!.TryGetAscii(out string text));
        Assert.Equal("Second page", text);
        for (int missing = 1; missing <= 4; missing++)
        {
            AssertRefused(whole[..^missing], edit);
        }

        // A page that did not read is not replaced by another one.
        whole[^4] = 200;
        AssertRefused(whole, edit);
    }

    // The reader leaves a pointer out of its model when it cannot read a directory the tag names. A new IFD0 without it
    // would lose the readable directories beside that one, and a removal would leave the unread one in the file.
    [Fact]
    public void An_edit_of_an_ifd0_with_a_pointer_that_was_not_read_is_refused()
    {
        byte[] beside = WithSubIfds(2, 52);
        BinaryPrimitives.WriteUInt32LittleEndian(beside.AsSpan(48), (uint)beside.Length + 10);
        byte[] single = WithSubIfds(1, 0);
        BinaryPrimitives.WriteUInt32LittleEndian(single.AsSpan(30), (uint)single.Length + 10);
        byte[][] sources =
        [
            beside,
            single,
            WithPicture(3000, "sub", ExifAt),
            WithPicture(3000, "gps", ExifAt),
            WithPicture(3000, "gps", PictureAt + 8190),
            WithPicture(3000, "exif", 1_000_000),
        ];
        var replace = new MetadataWriteOptions { ReplaceUnreadableBlocks = true };
        foreach (byte[] source in sources)
        {
            Assert.True(Read(source).Exif!.IsIncomplete);
            AssertRefused(source, new MetadataEdit().SetRating(3));
            AssertRefused(source, new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.SubIfds), replace);
            AssertRefused(source, new MetadataEdit().RemoveGps(), replace);
            AssertRefused(source, new MetadataEdit().Remove(MetadataKinds.Exif));
        }
    }

    // The FIMI X8SE's DNGs have a SubIFDs tag of 0. It names nothing that an edit could lose, but a removal of the very
    // directory it should name has nothing to find.
    [Theory]
    [InlineData("sub")]
    [InlineData("gps")]
    [InlineData("exif")]
    [InlineData("interop")]
    public void A_pointer_of_0_refuses_only_the_removal_of_what_it_should_name(string damaged)
    {
        byte[] source = WithPicture(3000, damaged, 0);
        byte[] pixels = Pixels(source);
        var replace = new MetadataWriteOptions { ReplaceUnreadableBlocks = true };
        Assert.True(Read(source).Exif!.IsIncomplete);

        AssertWritten(new MetadataEdit().SetRating(3), isWritten: true);
        AssertWritten(new MetadataEdit().SetDescription("Harbour"), isWritten: true);
        AssertWritten(new MetadataEdit().SetGps(35.5, 139.25, null), isWritten: true);
        AssertWritten(new MetadataEdit().RemoveGps(), damaged != "gps");
        AssertWritten(new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.GpsIfd), damaged != "gps");
        AssertWritten(new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.ExifIfd), damaged != "exif");
        AssertWritten(new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.SubIfds), isWritten: true);
        AssertWritten(new MetadataEdit().RemoveExifEntry(ExifIfdKind.Gps, ExifTags.GpsLatitude), damaged != "gps");
        AssertWritten(new MetadataEdit().RemoveExifEntry(ExifIfdKind.Exif, ExifTags.DateTimeOriginal), damaged != "exif");
        AssertWritten(new MetadataEdit().Remove(MetadataKinds.Exif), damaged is "sub" or "interop");

        void AssertWritten(MetadataEdit edit, bool isWritten)
        {
            if (isWritten)
            {
                Assert.Equal(pixels, Pixels(Rewrite(source, edit, replace)));
            }
            else
            {
                AssertRefused(source, edit, replace);
            }
        }
    }

    // Nothing is appended, so nothing the file names past its end comes to name something else. A SubIFD that cannot be read
    // may still hold the EXIF that the edit removes.
    [Fact]
    public void A_removal_of_exif_a_damaged_file_does_not_hold_copies_it()
    {
        byte[] whole = WithPicture(3000, "none", 0);
        Retag(whole, ExifTags.ExifIfd, ExifTags.CellLength);
        byte[] signed = [.. whole];
        BinaryPrimitives.WriteUInt16LittleEndian(signed.AsSpan(Entry(signed, 8, ExifTags.StripOffsets) + 2), 9);
        byte[] value = [.. whole];
        SetValue(value, ExifTags.CellLength, (uint)value.Length - 10);
        BinaryPrimitives.WriteUInt32LittleEndian(value.AsSpan(Entry(value, 8, ExifTags.CellLength) + 4), 100);
        byte[] next = [.. whole];
        BinaryPrimitives.WriteUInt32LittleEndian(next.AsSpan((int)Table(next, 8).End - 4), (uint)next.Length + 10);
        foreach (byte[] source in (byte[][])[whole, whole[..^200], signed, value, next])
        {
            Assert.Equal(source, Rewrite(source, new MetadataEdit().Remove(MetadataKinds.Exif)));
        }

        byte[] sub = WithPicture(3000, "sub", 1_000_000);
        Retag(sub, ExifTags.ExifIfd, ExifTags.CellLength);
        AssertRefused(sub, new MetadataEdit().Remove(MetadataKinds.Exif));
    }

    // The Exif IFD starts inside IFD0's last entry, so its Interop pointer and IFD0's next pointer share two bytes and
    // no output can hold both new offsets.
    [Fact]
    public void An_edit_of_two_pointers_that_overlap_is_refused_before_a_byte_is_written()
    {
        byte[] source = new byte[0x20100];
        byte[] head =
        [
            .. "II*\0"u8,
            .. (byte[])[8, 0, 0, 0, 2, 0],
            .. (byte[])[0x69, 0x87, 4, 0, 1, 0, 0, 0, 26, 0, 0, 0],
            .. (byte[])[0xFF, 0xFF, 0, 0, 1, 0, 0x05, 0xA0, 4, 0, 1, 0],
            .. (byte[])[0, 0, 1, 0, 2, 0],
        ];
        head.CopyTo(source, 0);
        ((byte[])[1, 0, 0x00, 0x01, 3, 0, 1, 0, 0, 0, 5, 0]).CopyTo(source, 0x10000);
        ((byte[])[1, 0, 1, 0, 2, 0, 4, 0, 0, 0, (byte)'R', (byte)'9', (byte)'8', 0]).CopyTo(source, 0x20001);
        var exif = Read(source).Exif!;
        Assert.NotNull(exif.Ifd1);
        Assert.NotNull(exif.Interop);
        var edit = new MetadataEdit()
            .SetExifEntry(ExifIfdKind.Ifd1, ExifTags.ImageWidth, 3, 1, [6, 0])
            .SetExifEntry(ExifIfdKind.Interop, ExifTags.InteroperabilityIndex, 2, 4, "THM\0"u8.ToArray());

        AssertRefused(source, edit);
    }

    // A damaged pointer into the picture meets pixels that read as a directory.
    [Theory]
    [InlineData("next")]
    [InlineData("exif")]
    [InlineData("gps")]
    [InlineData("interop")]
    [InlineData("sub")]
    [InlineData("subs")]
    public void An_edit_leaves_the_picture_alone_when_a_pointer_leads_into_it(string damaged)
    {
        foreach (int brightest in (ReadOnlySpan<int>)[1, 20, 300, 3000])
        {
            for (int target = PictureAt; target < PictureAt + 4096; target += 12)
            {
                AssertPictureStays(WithPicture(brightest, damaged, (uint)target));
            }
        }
    }

    // The header, IFD0's own table or the Exif IFD's read as a directory, or as the array of a SubIFDs tag.
    [Theory]
    [InlineData("next")]
    [InlineData("exif")]
    [InlineData("gps")]
    [InlineData("interop")]
    [InlineData("sub")]
    [InlineData("subs")]
    public void An_edit_leaves_the_header_and_the_tables_alone_when_a_pointer_leads_into_them(string damaged)
    {
        for (int target = 1; target < PictureAt; target++)
        {
            AssertPictureStays(WithPicture(3000, damaged, (uint)target));
        }
    }

    // The same pointer met the text of the ICC profile and of the descriptions.
    [Theory]
    [InlineData(ExifTags.GpsIfd)]
    [InlineData(ExifTags.ExifIfd)]
    public void An_edit_leaves_the_values_alone_when_a_pointer_leads_into_one(ushort tag)
    {
        byte[] source = CaseBytes("tiff-full");
        int field = Entry(source, U32(source, 4), tag) + 8;
        int edited = 0;
        for (int target = 8; target < source.Length; target += 7)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(field), (uint)target);
            byte[] output;
            try
            {
                output = Rewrite(source, new MetadataEdit().SetRating(3));
            }
            catch (FileFormatException)
            {
                continue;
            }

            edited++;
            foreach (ExifEntry entry in Read(source).Exif!.Ifd0.Entries)
            {
                long at = entry.ValueOffset;
                if (
                    entry.Tag is not (ExifTags.Xmp or ExifTags.ExifIfd or ExifTags.GpsIfd)
                    && !entry.IsDeferred
                    && at + entry.Value.Length <= source.Length
                )
                {
                    ExifEntry after = Read(output).Exif!.Ifd0.Find(entry.Tag)!;
                    Assert.True(
                        entry.Value.Span.SequenceEqual(after.Value.Span),
                        $"The pointer to {target} changed the value of tag 0x{entry.Tag:X4}."
                    );
                }
            }
        }

        Assert.True(edited > 100, $"Only {edited} files were edited.");
    }

    // Wrong byte counts can make a sound directory lie in a picture: it stays, and one with a value past the end refuses
    // the edit as anywhere else.
    [Fact]
    public void A_page_inside_the_picture_is_kept_unless_it_names_bytes_past_the_end()
    {
        const int page = PictureAt + 400;
        byte[] source = WithPicture(1, "next", PictureAt + 100);
        ((byte[])[1, 0, 0x00, 0x01, 3, 0, 1, 0, 0, 0, 5, 0, 0, 0, page & 0xFF, page >> 8, 0, 0]).CopyTo(source, PictureAt + 100);
        ((byte[])[1, 0, 0x31, 0x01, 2, 0, 9, 0, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0]).CopyTo(source, page);

        byte[] kept = Rewrite(source, new MetadataEdit().SetRating(3));

        Assert.Equal(source[PictureAt..], kept[PictureAt..source.Length]);
        Assert.Equal((uint)PictureAt + 100, U32(kept, (int)Table(kept, U32(kept, 4)).End - 4));
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(page + 10), (uint)source.Length + 40);
        AssertRefused(source, new MetadataEdit().SetRating(3));
    }

    // The appended bytes would stand where the missing ones were, and the codec would decode them as pixels. A page without
    // StripByteCounts states no size, and its picture's is as good.
    [Theory]
    [InlineData(ExifTags.StripOffsets, ExifTags.StripByteCounts)]
    [InlineData(ExifTags.TileOffsets, ExifTags.TileByteCounts)]
    [InlineData(ExifTags.JpegInterchangeFormat, ExifTags.JpegInterchangeFormatLength)]
    [InlineData(ExifTags.StripOffsets, ExifTags.CellLength)]
    public void An_edit_of_a_file_cut_inside_its_picture_is_refused(ushort offsets, ushort counts)
    {
        byte[] whole = WithPicture(3000, "none", 0);
        Retag(whole, ExifTags.StripOffsets, offsets);
        Retag(whole, ExifTags.StripByteCounts, counts);

        Assert.Equal(3, Read(Rewrite(whole, new MetadataEdit().SetRating(3))).Properties.Rating);
        foreach (int missing in (ReadOnlySpan<int>)[1, 100, 600])
        {
            AssertRefused(whole[..^missing], new MetadataEdit().SetRating(3));
        }
    }

    // The codec reads a signed type as well, and it tells tiles from strips by TileWidth and TileLength, not by the tag that
    // holds the offsets.
    [Theory]
    [InlineData(ExifTags.StripOffsets, 8)]
    [InlineData(ExifTags.StripOffsets, 9)]
    [InlineData(ExifTags.StripByteCounts, 9)]
    [InlineData(ExifTags.ImageWidth, 8)]
    [InlineData(ExifTags.BitsPerSample, 6)]
    public void An_edit_of_a_picture_that_a_signed_type_describes_is_refused(ushort tag, ushort type)
    {
        byte[] source = WithPicture(3000, "none", 0);
        byte[] pixels = Pixels(source);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(Entry(source, 8, tag) + 2), type);

        Assert.Equal(pixels, Pixels(source));
        AssertRefused(source, new MetadataEdit().SetRating(3));
        AssertRefused(source[..^200], new MetadataEdit().SetRating(3));
    }

    [Fact]
    public void An_edit_of_a_cut_strip_under_the_tile_tag_is_refused_whatever_its_stored_size()
    {
        byte[] source = WithPicture(3000, "none", 0);
        byte[] pixels = Pixels(source);
        SetValue(source, ExifTags.StripByteCounts, 50);
        Retag(source, ExifTags.StripOffsets, ExifTags.TileOffsets);

        Assert.Equal(pixels, Pixels(source));
        Assert.Equal(pixels, Pixels(Rewrite(source, new MetadataEdit().SetRating(3))));
        AssertRefused(source[..^200], new MetadataEdit().SetRating(3));
    }

    // Hasselblad's 3FR counts the bytes its lossless JPEG raw data would take uncompressed (Pentax's first cameras name
    // packed samples 32773, whose count is their size), and a preview's stored count
    // smaller than its picture may be the right one. Any other picture that runs past the end is cut.
    [Theory]
    [InlineData(32803, 7, 8192, 600, false, true)]
    [InlineData(32803, 7, 8190, 600, false, false)]
    [InlineData(32803, 32773, 8192, 600, false, false)]
    [InlineData(32803, 1, 100_000, 0, false, false)]
    [InlineData(1, 1, 100, 600, true, true)]
    [InlineData(1, 1, 100, 600, false, false)]
    [InlineData(1, 1, 100_000, 0, false, false)]
    public void An_edit_warns_only_where_a_wrong_picture_size_is_known_to_be_harmless(
        ushort photometric,
        ushort compression,
        uint count,
        int missing,
        bool isPreview,
        bool isWritten
    )
    {
        byte[] source = WithPicture(3000, "none", 0)[..^missing];
        if (isPreview)
        {
            int at = Entry(source, 8, ExifTags.ExifIfd);
            Retag(source, ExifTags.ExifIfd, ExifTags.NewSubfileType);
            BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(at + 8), 1);
        }

        BinaryPrimitives.WriteUInt16LittleEndian(
            source.AsSpan(Entry(source, 8, ExifTags.PhotometricInterpretation) + 8),
            photometric
        );
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(Entry(source, 8, ExifTags.Compression) + 8), compression);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(Entry(source, 8, ExifTags.StripByteCounts) + 8), count);
        if (!isWritten)
        {
            AssertRefused(source, new MetadataEdit().SetRating(3));
            return;
        }

        Assert.Equal(3, Read(RewriteWithWarning(source, new MetadataEdit().SetRating(3))).Properties.Rating);
    }

    // The preview of Samsung's Galaxy S9 and S10 DNGs: 504x378 pixels of 4:2:0 YCbCr that end the file, 285,768 bytes,
    // with the 571,536 that they would take without subsampling as their stored count. The S9 and the S10 state 12 bits a
    // sample, which a whole pixel takes, and the S9+ states 4, 2 and 0.
    [Theory]
    [InlineData(12)]
    [InlineData(4, 2, 0)]
    [InlineData(8, 8, 8)]
    public void An_edit_keeps_a_ycbcr_preview_that_states_its_size_without_subsampling(params int[] bits)
    {
        byte[] preview = [.. Enumerable.Range(0, 285_768).Select(i => (byte)((i % 251) + 1))];
        var tiff = new TiffTestFile();
        TiffTestDirectory sub = tiff.Page(504, 378, samples: 3, photometric: 6)
            .Remove(ExifTags.BitsPerSample)
            .Short(ExifTags.BitsPerSample, bits)
            .Strip([])
            .Remove(ExifTags.StripByteCounts)
            .Long(ExifTags.StripByteCounts, 571_536);
        tiff.Add(tiff.NewDirectory()).Ascii(ExifTags.Software, "G973FXXU3ASJD").Pointer(ExifTags.SubIfds, sub);
        byte[] directories = tiff.Build();
        byte[] source = [.. directories, .. preview];
        int offset = Entry(source, (uint)sub.Offset, ExifTags.StripOffsets) + 8;
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(offset), (uint)directories.Length);

        foreach (MetadataEdit edit in EveryKindOfEdit())
        {
            byte[] output = RewriteWithWarning(source, edit);
            Assert.Equal(preview, output[directories.Length..source.Length]);
        }

        AssertRefused(source[..^1], new MetadataEdit().SetRating(3));
        int count = Entry(source, (uint)sub.Offset, ExifTags.StripByteCounts) + 8;
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(count), 571_535);
        AssertRefused(source, new MetadataEdit().SetRating(3));
    }

    // Hasselblad's .fff files state 800,000 bytes for the private tag 0xC519, more than the file holds. The tags after it
    // are the ICC profile, the camera file that the raw reader takes and DNG's private data.
    [Theory]
    [InlineData(0xC519, true)]
    [InlineData(ExifTags.IccProfile, false)]
    [InlineData(0xC51B, false)]
    [InlineData(ExifTags.DngPrivateData, false)]
    [InlineData(ExifTags.CellLength, false)]
    public void A_value_past_the_end_is_kept_only_under_a_private_tag_that_nothing_reads(ushort tag, bool isWritten)
    {
        byte[] picture = WithPicture(3000, "gps", 0);
        byte[] held = [.. Enumerable.Range(0, 1000).Select(i => (byte)((i % 251) + 1))];
        byte[] source = [.. picture, .. held];
        int at = Entry(source, 8, ExifTags.GpsIfd);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(at), tag);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(at + 2), 1);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(at + 4), 800_000);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(at + 8), (uint)picture.Length);
        foreach (
            MetadataEdit edit in (MetadataEdit[])[new MetadataEdit().SetRating(3), new MetadataEdit().Remove(MetadataKinds.Exif)]
        )
        {
            if (!isWritten)
            {
                AssertRefused(source, edit);
                continue;
            }

            byte[] output = RewriteWithWarning(source, edit);
            int kept = Entry(output, U32(output, 4), tag);
            Assert.Equal(source[at..(at + 12)], output[kept..(kept + 12)]);
            Assert.Equal(held, output[picture.Length..source.Length]);
        }

        AssertRefused(
            source,
            new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, tag),
            new() { ReplaceUnreadableBlocks = true }
        );
    }

    // A tag added to one of these lists is a tag that something here reads.
    [Fact]
    public void Every_private_tag_the_module_and_the_codecs_name_counts_as_read()
    {
        const BindingFlags Constants = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;
        FieldInfo[] fields =
        [
            .. typeof(ExifTags).GetFields(Constants),
            .. typeof(TiffTags).GetFields(Constants),
            .. typeof(DngTags).GetFields(Constants),
        ];
        ushort[] named = [.. fields.Select(field => field.GetRawConstantValue()).OfType<ushort>().Where(tag => tag >= 0x8000)];

        Assert.True(named.Length > 200);
        Assert.DoesNotContain(named, TiffAppendWriter.IsUnreadPrivateTag);
        Assert.True(TiffAppendWriter.IsUnreadPrivateTag(0xC519));
    }

    // Subsampled YCbCr of 8x8 pixels: the codec reads the picture's size where the strip's stored count is missing or
    // smaller.
    [Theory]
    [InlineData(2, 2, 96)]
    [InlineData(2, 1, 128)]
    [InlineData(4, 4, 72)]
    [InlineData(1, 1, 192)]
    public void An_edit_leaves_a_ycbcr_picture_alone_whatever_its_stored_size(int across, int down, int size)
    {
        byte[] gps = [1, 0, 1, 0, 2, 0, 2, 0, 0, 0, (byte)'N', 0, 0, 0, 0, 0, 0, 0];
        byte[] strip = [.. Enumerable.Range(1, size - gps.Length).Select(i => (byte)i), .. gps];
        foreach (int count in (ReadOnlySpan<int>)[-1, 0, 50, size])
        {
            byte[] sound = File(isPositionInside: false);
            byte[] output = Rewrite(sound, new MetadataEdit().SetRating(3));
            Assert.Equal(Pixels(sound), Pixels(output));

            AssertRefused(sound[..^10], new MetadataEdit().SetRating(3));
            AssertRefused(File(isPositionInside: true), new MetadataEdit().RemoveGps());

            byte[] File(bool isPositionInside)
            {
                var tiff = new TiffTestFile();
                TiffTestDirectory page = tiff.Add(tiff.Page(8, 8, samples: 3, photometric: 6))
                    .Strip(strip)
                    .Short(530, across, down)
                    .Long(isPositionInside ? ExifTags.GpsIfd : ExifTags.CellLength, 1);
                if (count < 0)
                {
                    page.Remove(ExifTags.StripByteCounts);
                }

                byte[] file = tiff.Build();
                if (count >= 0)
                {
                    SetValue(file, ExifTags.StripByteCounts, (uint)count);
                }

                if (isPositionInside)
                {
                    SetValue(file, ExifTags.GpsIfd, (uint)(file.Length - gps.Length));
                }

                return file;
            }
        }
    }

    // The TIFF codec takes a strip without an offset to start at 0, where the edit writes the header's pointer.
    [Fact]
    public void An_edit_of_a_picture_with_fewer_strip_offsets_than_strips_is_refused()
    {
        byte[] none = WithPicture(3000, "none", 0);
        BinaryPrimitives.WriteUInt32LittleEndian(none.AsSpan(Entry(none, 8, ExifTags.StripOffsets) + 4), 0);
        Assert.Equal(none[..8], Pixels(none)[..8]);
        AssertRefused(none, new MetadataEdit().SetRating(3));

        var tiff = new TiffTestFile();
        tiff.Add(tiff.Page(8, 8)).Remove(278).Long(278, 4).Segments([new byte[32], new byte[32]]);
        byte[] one = tiff.Build();
        Assert.Equal(3, Read(Rewrite(one, new MetadataEdit().SetRating(3))).Properties.Rating);
        BinaryPrimitives.WriteUInt32LittleEndian(one.AsSpan(Entry(one, U32(one, 4), ExifTags.StripOffsets) + 4), 1);
        AssertRefused(one, new MetadataEdit().SetRating(3));
    }

    // Newer Panasonic cameras write StripOffsets 0xFFFFFFFF beside the raw data offset.
    [Fact]
    public void An_edit_of_an_rw2_looks_for_the_picture_at_its_raw_data_offset_too()
    {
        byte[] source = CaseBytes("rw2-trimmed");
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(Entry(source, 24, ExifTags.StripOffsets) + 8), uint.MaxValue);
        Assert.Equal(3, Read(Rewrite(source, new MetadataEdit().SetRating(3))).Properties.Rating);

        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(Entry(source, 24, 0x0118) + 8), (uint)source.Length - 200);
        AssertRefused(source, new MetadataEdit().SetRating(3));
    }

    // The Lumix FX150, LX3 (and the Leica D-LUX 4) and FZ28 state the size that two bytes for each photosite of the sensor
    // would take, more than the packed samples the file holds.
    [Theory]
    [InlineData(4508, 3330, 30_023_280)]
    [InlineData(3836, 2538, 19_471_536)]
    [InlineData(3724, 2450, 18_247_600)]
    public void An_edit_keeps_an_rw2_that_states_its_raw_data_uncompressed(ushort width, ushort height, uint size)
    {
        const uint RawData = 33_508;
        byte[] source = CaseBytes("rw2-trimmed");
        SetValue(source, 0x0002, width);
        SetValue(source, 0x0003, height);
        SetValue(source, ExifTags.StripOffsets, uint.MaxValue);
        SetValue(source, 0x0118, RawData);
        SetValue(source, ExifTags.StripByteCounts, size);

        foreach (MetadataEdit edit in EveryKindOfEdit())
        {
            byte[] output = RewriteWithWarning(source, edit);
            Assert.Equal(source[(int)RawData..], output[(int)RawData..source.Length]);
        }

        // What a directory behind the start of the raw data names cannot be told from the raw data.
        AssertRefused(WithRawGps(source), new MetadataEdit().RemoveGps());

        SetValue(source, ExifTags.StripByteCounts, size - 1);
        AssertRefused(source, new MetadataEdit().SetRating(3));
        SetValue(source, ExifTags.StripByteCounts, size);
        SetValue(source, 0x0118, (uint)source.Length);
        AssertRefused(source, new MetadataEdit().SetRating(3));
    }

    // The Lumix L10 states the same size, but names its raw data with StripOffsets alone. Decoders then tell packed from
    // unpacked samples by the length of the file, and 4,096 appended bytes make them read the L10's as unpacked.
    [Fact]
    public void An_edit_of_an_rw2_whose_strip_tag_alone_names_its_raw_data_is_refused()
    {
        const uint RawData = 33_508;
        byte[] source = CaseBytes("rw2-trimmed");
        SetValue(source, 0x0002, 3710);
        SetValue(source, 0x0003, 2751);
        SetValue(source, ExifTags.StripOffsets, RawData);
        SetValue(source, 0x0118, 0);
        SetValue(source, ExifTags.StripByteCounts, 20_412_420);
        foreach (MetadataEdit edit in EveryKindOfEdit())
        {
            AssertRefused(source, edit);
        }

        SetValue(source, 0x0118, RawData);
        Assert.Equal(3, Read(RewriteWithWarning(source, new MetadataEdit().SetRating(3))).Properties.Rating);
    }

    // A strip count that is too large takes in the GPS directory behind the picture, so zeroing the position could
    // change the picture and leaving it would keep the position in the file.
    [Fact]
    public void A_position_inside_the_stated_picture_is_not_removed_with_success()
    {
        byte[] picture = WithPicture(3000, "gps", PictureAt + 8192);
        byte[] position = [.. Enumerable.Range(1, 24).Select(i => (byte)i)];
        uint at = (uint)picture.Length + 18;
        byte[] gps = [1, 0, 2, 0, 5, 0, 3, 0, 0, 0, (byte)at, (byte)(at >> 8), 0, 0, 0, 0, 0, 0, .. position];
        byte[] source = [.. picture, .. gps];
        MetadataEdit[] removals = [new MetadataEdit().RemoveGps(), new MetadataEdit().Remove(MetadataKinds.Exif)];
        foreach (MetadataEdit removal in removals)
        {
            byte[] output = Rewrite(source, removal);
            Assert.Equal(-1, output.AsSpan().IndexOf(position));
            Assert.Equal(source[PictureAt..picture.Length], output[PictureAt..picture.Length]);
        }

        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(Entry(source, 8, ExifTags.StripByteCounts) + 8), 8192 + 30);
        foreach (MetadataEdit removal in removals)
        {
            AssertRefused(source, removal);
        }

        Assert.NotNull(Read(Rewrite(source, new MetadataEdit().SetRating(3))).Exif!.Gps);
    }

    // The read and an edit see IFD0's blocks alone, so a position that only another page or a SubIFD holds would stay.
    [Theory]
    [InlineData("gps", "page")]
    [InlineData("gps", "sub")]
    [InlineData("xmp", "page")]
    [InlineData("xmp", "sub")]
    [InlineData("none", "page")]
    [InlineData("none", "sub")]
    public void Remove_gps_is_refused_where_only_another_directory_has_a_position(string block, string place)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory page = tiff.Add(tiff.Page(4, 4));
        TiffTestDirectory other =
            place == "page" ? tiff.Add(tiff.Page(4, 4)) : tiff.NewDirectory().Ascii(ExifTags.Artist, "Someone else");
        if (place == "sub")
        {
            page.Pointer(ExifTags.SubIfds, other);
        }

        if (block == "gps")
        {
            TiffTestDirectory gps = tiff.NewDirectory().Bytes(ExifTags.GpsLatitude, 5, new byte[24]);
            other.Pointer(ExifTags.GpsIfd, gps);
        }

        string property = block == "xmp" ? "GPSLatitude='1,2N'" : "Flash='1'";
        other.Bytes(
            ExifTags.Xmp,
            1,
            Encoding.UTF8.GetBytes(
                "<x:xmpmeta xmlns:x='adobe:ns:meta/'><rdf:RDF xmlns:rdf='http://www.w3.org/1999/02/22-rdf-syntax-ns#'>"
                    + $"<rdf:Description xmlns:e='http://ns.adobe.com/exif/1.0/' e:{property}/></rdf:RDF></x:xmpmeta>"
            )
        );
        byte[] source = tiff.Build();
        Assert.Null(Read(source).Properties.Gps);

        if (block == "none")
        {
            Assert.Equal(source, Rewrite(source, new MetadataEdit().RemoveGps()));
        }
        else
        {
            AssertRefused(source, new MetadataEdit().RemoveGps());
        }

        Assert.Equal(3, Read(Rewrite(source, new MetadataEdit().SetRating(3))).Properties.Rating);
    }

    // A type of an unknown size and an offset past the end both hide where the value is, so a removal cannot zero it.
    [Theory]
    [InlineData(0, 0x0105)]
    [InlineData(0, 0)]
    [InlineData(900_000, 5)]
    public void A_removal_of_a_value_that_cannot_be_located_is_refused(uint offset, ushort type)
    {
        byte[] position = [.. Enumerable.Range(1, 24).Select(i => (byte)i)];
        var options = new MetadataWriteOptions { ReplaceUnreadableBlocks = true };
        var tiff = new TiffTestFile();
        TiffTestDirectory gps = tiff.NewDirectory().Bytes(ExifTags.GpsLatitude, 5, position);
        tiff.Add(tiff.Page(4, 4)).Bytes(ExifTags.Artist, 5, position).Pointer(ExifTags.GpsIfd, gps);
        byte[] sound = tiff.Build();
        Assert.Equal(-1, Rewrite(sound, new MetadataEdit().Remove(MetadataKinds.Exif)).AsSpan().IndexOf(position));

        byte[] latitude = Damaged((uint)gps.Offset, ExifTags.GpsLatitude);
        AssertRefused(latitude, new MetadataEdit().RemoveGps(), options);
        AssertRefused(latitude, new MetadataEdit().Remove(MetadataKinds.Exif), options);

        byte[] artist = Damaged(U32(sound, 4), ExifTags.Artist);
        AssertRefused(artist, new MetadataEdit().Remove(MetadataKinds.Exif), options);
        AssertRefused(artist, new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist), options);

        byte[] Damaged(uint directory, ushort tag)
        {
            byte[] file = [.. sound];
            int at = Entry(file, directory, tag);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at + 2), type);
            if (offset != 0)
            {
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at + 8), offset);
            }

            return file;
        }
    }

    // Another known type or a smaller count leaves a part of the coordinates outside the value, where it would stay.
    [Theory]
    [InlineData(ExifTags.GpsLatitude, 1, 3)]
    [InlineData(ExifTags.GpsLatitude, 7, 3)]
    [InlineData(ExifTags.GpsLongitude, 4, 3)]
    [InlineData(ExifTags.GpsLongitude, 5, 1)]
    [InlineData(ExifTags.GpsAltitude, 4, 1)]
    public void A_removal_of_a_position_that_states_too_small_a_size_is_refused(ushort tag, ushort type, uint count)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory gps = tiff.NewDirectory()
            .Bytes(ExifTags.GpsLatitude, 5, new byte[24])
            .Bytes(ExifTags.GpsLongitude, 5, new byte[24])
            .Rational(ExifTags.GpsAltitude, 12, 1);
        tiff.Add(tiff.Page(4, 4)).Pointer(ExifTags.GpsIfd, gps);
        byte[] source = tiff.Build();
        Assert.Null(Read(Rewrite(source, new MetadataEdit().RemoveGps())).Exif!.Gps);

        int at = Entry(source, (uint)gps.Offset, tag);
        BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(at + 2), type);
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan(at + 4), count);

        AssertRefused(source, new MetadataEdit().RemoveGps());
        AssertRefused(source, new MetadataEdit().Remove(MetadataKinds.Exif));
        AssertRefused(source, new MetadataEdit().RemoveExifEntry(ExifIfdKind.Gps, tag));
    }

    // The bytes that a damaged pointer names can read as a directory, and the position would stay in the file.
    [Theory]
    [InlineData(19)]
    [InlineData(88)]
    [InlineData(12099)]
    public void A_removal_of_a_directory_without_entries_is_refused(uint target)
    {
        byte[] source = CaseBytes("tiff-full");
        SetValue(source, ExifTags.GpsIfd, target);
        Assert.Empty(Read(source).Exif!.Gps!.Entries);

        AssertRefused(source, new MetadataEdit().RemoveGps());
        AssertRefused(source, new MetadataEdit().Remove(MetadataKinds.Exif));
    }

    [Fact]
    public void A_removal_of_a_position_that_names_a_next_directory_or_none_is_refused()
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory gps = tiff.NewDirectory().Ascii(ExifTags.GpsLatitudeRef, "N");
        tiff.Add(tiff.Page(4, 4)).Pointer(ExifTags.GpsIfd, gps);
        byte[] source = tiff.Build();
        BinaryPrimitives.WriteUInt32LittleEndian(source.AsSpan((int)Table(source, (uint)gps.Offset).End - 4), U32(source, 4));
        AssertRefused(source, new MetadataEdit().RemoveGps());

        SetValue(source, ExifTags.GpsIfd, 0);
        var replace = new MetadataWriteOptions { ReplaceUnreadableBlocks = true };
        AssertRefused(source, new MetadataEdit().RemoveGps(), replace);
        AssertRefused(source, new MetadataEdit().Remove(MetadataKinds.Exif));
    }

    // The codec takes the last StripOffsets, and the EXIF model holds only the first.
    [Fact]
    public void An_edit_of_a_directory_that_holds_a_tag_twice_is_refused()
    {
        byte[] source = WithPicture(3000, "gps", PictureAt);
        byte[] pixels = Pixels(source);
        Retag(source, ExifTags.GpsIfd, ExifTags.StripOffsets);
        SetValue(source, ExifTags.StripOffsets, 8);
        Assert.Equal(pixels, Pixels(source));

        AssertRefused(source, new MetadataEdit().SetRating(3));
    }

    [Fact]
    public void A_removal_of_a_directory_inside_another_removed_part_is_refused()
    {
        var tiff = new TiffTestFile();
        byte[] position = [1, 0, 1, 0, 2, 0, 2, 0, 0, 0, (byte)'N', 0, 0, 0, 0, 0, 0, 0];
        TiffTestDirectory exif = tiff.NewDirectory().Bytes(ExifTags.UserComment, 7, position);
        tiff.Add(tiff.Page(4, 4)).Pointer(ExifTags.ExifIfd, exif).Long(ExifTags.GpsIfd, 1);
        byte[] source = tiff.Build();
        SetValue(source, ExifTags.GpsIfd, (uint)source.AsSpan().IndexOf(position));
        Assert.Single(Read(source).Exif!.Gps!.Entries);

        AssertRefused(source, new MetadataEdit().Remove(MetadataKinds.Exif));
    }

    // Only IFD0's Exif and GPS directories are in the EXIF model, so another one would stay in the file.
    [Theory]
    [InlineData(ExifTags.GpsIfd, false)]
    [InlineData(ExifTags.GpsIfd, true)]
    [InlineData(ExifTags.ExifIfd, false)]
    [InlineData(ExifTags.ExifIfd, true)]
    public void A_removal_is_refused_when_another_page_or_a_subifd_has_such_a_directory(ushort tag, bool isSubIfd)
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory first = tiff.Add(tiff.Page(4, 4)).Pointer(ExifTags.GpsIfd, Position("N"));
        TiffTestDirectory second = tiff.Page(4, 4).Pointer(tag, Position("S"));
        if (isSubIfd)
        {
            first.Pointer(ExifTags.SubIfds, second);
        }
        else
        {
            tiff.Add(second);
        }

        byte[] source = tiff.Build();
        AssertRefused(source, new MetadataEdit().Remove(MetadataKinds.Exif));
        first.Remove(ExifTags.GpsIfd);
        AssertRefused(tiff.Build(), new MetadataEdit().Remove(MetadataKinds.Exif));
        if (tag == ExifTags.GpsIfd)
        {
            AssertRefused(source, new MetadataEdit().RemoveGps());
        }

        Assert.NotNull(Read(Rewrite(source, new MetadataEdit().SetRating(3))).Exif!.Gps);

        TiffTestDirectory Position(string hemisphere) => tiff.NewDirectory().Ascii(ExifTags.GpsLatitudeRef, hemisphere);
    }

    // Olympus cameras state a PrintIM value that reaches over the start of the Exif IFD.
    [Fact]
    public void A_table_under_a_kept_value_stays_in_an_edit_and_refuses_a_removal()
    {
        var tiff = new TiffTestFile();
        TiffTestDirectory exif = tiff.NewDirectory().Ascii(ExifTags.DateTimeOriginal, "2003:12:26 10:00:00");
        TiffTestDirectory page = tiff.Add(tiff.Page(4, 4)).Pointer(ExifTags.ExifIfd, exif);
        tiff.Build();
        const ushort PrintIm = 0xC4A5;
        page.Raw(PrintIm, 7, 8, (ulong)exif.Offset);
        byte[] source = tiff.Build();
        byte[] date = "2004:01:01 00:00:00\0"u8.ToArray();

        byte[] output = Rewrite(
            source,
            new MetadataEdit().SetExifEntry(ExifIfdKind.Exif, ExifTags.DateTimeOriginal, 2, (uint)date.Length, date)
        );

        var after = Read(output).Exif!;
        Assert.Equal(date, after.ExifIfd!.Find(ExifTags.DateTimeOriginal)!.Value.ToArray());
        Assert.Equal(Read(source).Exif!.Ifd0.Find(PrintIm)!.Value.ToArray(), after.Ifd0.Find(PrintIm)!.Value.ToArray());
        AssertRefused(source, new MetadataEdit().Remove(MetadataKinds.Exif));
    }

    [Fact]
    public void A_value_two_entries_share_stays_with_the_one_that_is_kept()
    {
        byte[] source =
        [
            .. "II*\0"u8,
            .. (byte[])[8, 0, 0, 0, 2, 0],
            .. (byte[])[0x3B, 0x01, 2, 0, 6, 0, 0, 0, 38, 0, 0, 0],
            .. (byte[])[0x98, 0x82, 2, 0, 6, 0, 0, 0, 38, 0, 0, 0],
            .. new byte[4],
            .. "Name1\0"u8,
        ];

        byte[] output = Rewrite(source, new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.Artist));

        var ifd0 = Read(output).Exif!.Ifd0;
        Assert.Null(ifd0.Find(ExifTags.Artist));
        Assert.True(ifd0.Find(ExifTags.Copyright)!.TryGetAscii(out string text));
        Assert.Equal("Name1", text);
    }

    // A LONG takes the first four bytes of a BigTIFF value field; read as one 64-bit number, a big-endian one names no
    // directory, and an XMP edit dropped the Exif, GPS and Interop IFDs.
    [Theory]
    [InlineData(4)]
    [InlineData(13)]
    [InlineData(18)]
    public void A_big_endian_bigtiff_keeps_the_directories_its_pointers_name(ushort pointerType)
    {
        var tiff = new TiffTestFile(little: false, bigTiff: true);
        TiffTestDirectory interop = tiff.NewDirectory().Ascii(ExifTags.InteroperabilityIndex, "R98");
        TiffTestDirectory exif = tiff.NewDirectory()
            .Ascii(ExifTags.DateTimeOriginal, "2026:12:26 10:00:00")
            .Pointer(ExifTags.InteropIfd, interop, pointerType);
        TiffTestDirectory gps = tiff.NewDirectory().Entry(ExifTags.GpsLatitude, 5, [0x3300000001, 0x700000001, 0x900000001]);
        tiff.Add(tiff.Page(4, 4)).Pointer(ExifTags.ExifIfd, exif, pointerType).Pointer(ExifTags.GpsIfd, gps, pointerType);
        byte[] source = tiff.Build();
        byte[] latitude = [0, 0, 0, 51, 0, 0, 0, 1, 0, 0, 0, 7, 0, 0, 0, 1, 0, 0, 0, 9, 0, 0, 0, 1];
        Assert.True(source.AsSpan().IndexOf(latitude) > 0);

        foreach (byte[] file in (byte[][])[source, Rewrite(source, new MetadataEdit().SetRating(3))])
        {
            MetadataSet set = Read(file);
            Assert.Empty(set.Warnings);
            Assert.True(set.Exif!.ExifIfd!.Find(ExifTags.DateTimeOriginal)!.TryGetAscii(out string date));
            Assert.Equal("2026:12:26 10:00:00", date);
            Assert.True(set.Exif.Interop!.Find(ExifTags.InteroperabilityIndex)!.TryGetAscii(out string index));
            Assert.Equal("R98", index);
            Assert.Equal(latitude, set.Exif.Gps!.Find(ExifTags.GpsLatitude)!.Value.ToArray());
        }

        byte[] removed = Rewrite(source, new MetadataEdit().RemoveExifEntry(ExifIfdKind.Ifd0, ExifTags.GpsIfd));
        Assert.Null(Read(removed).Exif!.Gps);
        Assert.Equal(-1, removed.AsSpan().IndexOf(latitude));
    }

    // The camera's GPS IFD holds no altitude and the RW2's own does, so an edit that saw the camera's alone left the
    // old altitude beside the new position.
    [Fact]
    public void Rw2_gps_edit_without_an_altitude_removes_the_one_only_the_raw_ifds_hold()
    {
        byte[] source = WithRawGps(Rewrite(CaseBytes("rw2-trimmed"), new MetadataEdit().SetGps(35.5, 139.25, null)));
        Assert.Equal(new GpsPosition(51, 7, 100), Read(source).Properties.Gps);

        byte[] output = Rewrite(source, new MetadataEdit().SetGps(10, -20, null));

        Assert.Equal(new GpsPosition(10, -20, null), Read(output).Properties.Gps);
    }

    // The edited tag starts a GPS IFD in the camera EXIF, which must not hide the position in the RW2's own.
    [Fact]
    public void Rw2_gps_tag_edit_keeps_the_position_only_the_raw_ifds_hold()
    {
        byte[] source = WithRawGps(CaseBytes("rw2-trimmed"));
        const ushort GpsDateStamp = 0x001D;

        byte[] output = Rewrite(
            source,
            new MetadataEdit().SetExifEntry(ExifIfdKind.Gps, GpsDateStamp, 2, 11, Encoding.ASCII.GetBytes("2021:01:02\0"))
        );

        var after = Read(output);
        Assert.Equal(new GpsPosition(51, 7, 100), after.Properties.Gps);
        Assert.True(after.Exif!.Gps!.Find(GpsDateStamp)!.TryGetAscii(out string date));
        Assert.Equal("2021:01:02", date);
        Assert.NotNull(after.Exif.Gps.Find(ExifTags.GpsLatitude));
        Assert.NotNull(after.Exif.Gps.Find(ExifTags.GpsLongitude));
    }

    // The RW2 with 51 N, 7 E and 100 m in a GPS IFD of its own IFD0, the JpgFromRaw EXIF untouched.
    private static byte[] WithRawGps(byte[] rw2)
    {
        using IByteSource source = ByteSource.FromMemory(rw2);
        var options = new MetadataReadOptions();
        var token = TestContext.Current.CancellationToken;
        ExifData file = ExifReader.Read(source, 0, source.Length, options, isTiffFamily: true, [], token)!;
        ExifEntry[] gps =
        [
            ExifEntry.Create(ExifTags.GpsLatitudeRef, 2, 2, "N\0"u8.ToArray()),
            ExifEntry.Create(
                ExifTags.GpsLatitude,
                5,
                3,
                [0, 0, 0, 51, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1]
            ),
            ExifEntry.Create(ExifTags.GpsLongitudeRef, 2, 2, "E\0"u8.ToArray()),
            ExifEntry.Create(
                ExifTags.GpsLongitude,
                5,
                3,
                [0, 0, 0, 7, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1, 0, 0, 0, 0, 0, 0, 0, 1]
            ),
            ExifEntry.Create(ExifTags.GpsAltitudeRef, 1, 1, [0]),
            ExifEntry.Create(ExifTags.GpsAltitude, 5, 1, [0, 0, 0, 100, 0, 0, 0, 1]),
        ];
        ExifData target = gps.Aggregate(file, (exif, entry) => exif.With(ExifIfdKind.Gps, entry));
        using var output = new MemoryStream();
        TiffAppendWriter.Write(
            source,
            file,
            target,
            BlockAction.Replace,
            new HashSet<ushort>(),
            output,
            options.Limits,
            [],
            token
        );
        return output.ToArray();
    }

    // An edit of a file of WithPicture is refused, or takes effect and changes neither the picture nor the EXIF version.
    private static void AssertPictureStays(byte[] source)
    {
        foreach (var edit in (ReadOnlySpan<MetadataEdit>)[new MetadataEdit().SetRating(3), new MetadataEdit().RemoveGps()])
        {
            using IByteSource bytes = ByteSource.FromMemory(source);
            using var stream = new MemoryStream();
            try
            {
                MetadataWriter.Rewrite(bytes, stream, edit, cancellationToken: TestContext.Current.CancellationToken);
            }
            catch (FileFormatException)
            {
                Assert.Equal(0, stream.Length);
                continue;
            }

            byte[] output = stream.ToArray();
            Assert.Equal(Pixels(source), Pixels(output));
            Assert.Equal(Version(source), Version(output));
        }

        static byte[]? Version(byte[] file) => Read(file).Exif?.ExifIfd?.Find(ExifTags.ExifVersion)?.Value.ToArray();
    }

    // The first page as the codec decodes it.
    private static byte[] Pixels(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        using var sink = new BufferSink();
        new TiffCodec().Decode(source, new DecodeRequest(), sink, TestContext.Current.CancellationToken);
        using var pixels = sink.TakeBuffer();
        var bytes = new List<byte>();
        for (int y = 0; y < pixels.Height; y++)
        {
            bytes.AddRange(pixels.GetRow(0, y));
        }

        return [.. bytes];
    }

    private static void AssertRefused(byte[] source, MetadataEdit edit, MetadataWriteOptions? options = null)
    {
        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();

        Assert.Throws<MalformedFileException>(() =>
            MetadataWriter.Rewrite(
                bytes,
                output,
                edit,
                options ?? MetadataWriteOptions.Default,
                TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(0, output.Length);
    }

    private static byte[] Rewrite(byte[] source, MetadataEdit edit, MetadataWriteOptions? options = null)
    {
        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();
        MetadataWriter.Rewrite(bytes, output, edit, options, TestContext.Current.CancellationToken);
        return output.ToArray();
    }

    // A rewrite that says what it kept although it runs past the end.
    private static byte[] RewriteWithWarning(byte[] source, MetadataEdit edit)
    {
        using IByteSource bytes = ByteSource.FromMemory(source);
        using var output = new MemoryStream();
        MetadataWriteResult result = MetadataWriter.Rewrite(
            bytes,
            output,
            edit,
            cancellationToken: TestContext.Current.CancellationToken
        );
        Assert.Contains(result.Warnings, w => w.Message.Contains("past the end", StringComparison.Ordinal));
        return output.ToArray();
    }

    private static MetadataEdit[] EveryKindOfEdit() =>
        [
            new MetadataEdit().SetRating(3),
            new MetadataEdit().SetDescription("Harbour"),
            new MetadataEdit().SetGps(35.5, 139.25, null),
            new MetadataEdit().SetCaptureDate(new MetadataDateTime(new DateTime(2021, 3, 4, 5, 6, 7), TimeSpan.FromHours(9))),
            new MetadataEdit().Remove(MetadataKinds.Exif),
        ];

    private static MetadataSet Read(byte[] file)
    {
        using IByteSource source = ByteSource.FromMemory(file);
        return MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);
    }

    // Every byte of the source range differs from the source only inside an allowed range or where it is now zero.
    private static void AssertOnlyZeroedOrAllowed(byte[] source, byte[] output, IReadOnlyList<(long Start, long End)> allowed)
    {
        Assert.True(output.Length > source.Length);
        for (int i = 0; i < source.Length; i++)
        {
            if (output[i] != source[i] && !allowed.Any(r => i >= r.Start && i < r.End))
            {
                Assert.Fail(
                    $"Byte {i} changed from 0x{source[i]:X2} to 0x{output[i]:X2} outside the repointed and zeroed ranges."
                );
            }
        }
    }

    private static void AssertZeros(byte[] output, (long Start, long End) range)
    {
        int at = output.AsSpan((int)range.Start, (int)(range.End - range.Start)).IndexOfAnyExcept((byte)0);
        Assert.True(at < 0, $"Byte {range.Start + at} of the range {range.Start}..{range.End} is not zero.");
    }

    // A classic little- or big-endian IFD's table: the count, the entries and the next pointer.
    private static (long Start, long End) Table(byte[] file, uint offset) =>
        (offset, offset + 2L + (12L * U16(file, (int)offset)) + 4);

    // The out-of-line value range of tag in the classic IFD at offset.
    private static (long Start, long End) Value(byte[] file, uint offset, ushort tag)
    {
        int at = Entry(file, offset, tag);
        return (U32(file, at + 8), U32(file, at + 8) + U32(file, at + 4));
    }

    private static int Rw2FieldOffset(byte[] file, ushort tag) => Entry(file, U32(file, 4), tag);

    // The offset of tag's 12-byte entry in the classic IFD at offset.
    private static int Entry(byte[] file, uint offset, ushort tag)
    {
        int count = U16(file, (int)offset);
        for (int i = 0; i < count; i++)
        {
            int at = (int)offset + 2 + (12 * i);
            if (U16(file, at) == tag)
            {
                return at;
            }
        }

        throw new InvalidDataException($"No tag 0x{tag:X4} in the IFD at {offset}.");
    }

    // The offset of a JPEG's first SOS marker.
    private static int Sos(byte[] jpeg)
    {
        int at = 2;
        while (jpeg[at] == 0xFF && jpeg[at + 1] != 0xDA)
        {
            at += 2 + BinaryPrimitives.ReadUInt16BigEndian(jpeg.AsSpan(at + 2));
        }

        Assert.Equal(0xDA, jpeg[at + 1]);
        return at;
    }

    // A BigTIFF IFD's table: the 8-byte count, the 20-byte entries and the 8-byte next pointer.
    private static (long Start, long End) BigTable(byte[] file, ulong offset) =>
        ((long)offset, (long)offset + 8 + (20L * (long)U64(file, (int)offset)) + 8);

    // The out-of-line value range of an ASCII tag in the BigTIFF IFD at offset, or null when it fits in its entry.
    private static (long Start, long End)? BigValue(byte[] file, ulong offset, ushort tag)
    {
        long count = (long)U64(file, (int)offset);
        for (long i = 0; i < count; i++)
        {
            int at = (int)offset + 8 + (int)(20 * i);
            if (U16(file, at) == tag)
            {
                long size = (long)U64(file, at + 4);
                return size <= 8 ? null : ((long)U64(file, at + 12), (long)U64(file, at + 12) + size);
            }
        }

        throw new InvalidDataException($"No tag 0x{tag:X4} in the BigTIFF IFD at {offset}.");
    }

    private static ulong U64(byte[] file, int at) =>
        file[0] == 'I'
            ? BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(at))
            : BinaryPrimitives.ReadUInt64BigEndian(file.AsSpan(at));

    private static ushort U16(byte[] file, int at) =>
        file[0] == 'I'
            ? BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at))
            : BinaryPrimitives.ReadUInt16BigEndian(file.AsSpan(at));

    private static uint U32(byte[] file, int at) =>
        file[0] == 'I'
            ? BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(at))
            : BinaryPrimitives.ReadUInt32BigEndian(file.AsSpan(at));

    // A classic TIFF of one 4×1 grey strip in either byte order.
    private static byte[] OnePage(bool little, out uint stripAt, out byte[] strip)
    {
        (ushort Tag, ushort Type, uint Value)[] fields =
        [
            (ExifTags.ImageWidth, 4, 4),
            (ExifTags.ImageLength, 4, 1),
            (ExifTags.BitsPerSample, 3, 8),
            (ExifTags.Compression, 3, 1),
            (ExifTags.PhotometricInterpretation, 3, 1),
            (ExifTags.StripOffsets, 4, 0),
            (ExifTags.RowsPerStrip, 4, 1),
            (ExifTags.StripByteCounts, 4, 4),
        ];
        strip = [0x11, 0x22, 0x33, 0x44];
        stripAt = (uint)(8 + 2 + (12 * fields.Length) + 4);
        var file = new List<byte>(little ? "II*\0"u8.ToArray() : "MM\0*"u8.ToArray());
        void Put(uint value, int size)
        {
            for (int i = 0; i < size; i++)
            {
                file.Add((byte)(value >> (8 * (little ? i : size - 1 - i))));
            }
        }

        Put(8, 4);
        Put((uint)fields.Length, 2);
        foreach (var (tag, type, value) in fields)
        {
            Put(tag, 2);
            Put(type, 2);
            Put(1, 4);
            int size = type == 3 ? 2 : 4;
            Put(tag == ExifTags.StripOffsets ? stripAt : value, size);
            Put(0, 4 - size);
        }

        Put(0, 4);
        file.AddRange(strip);
        return [.. file];
    }

    // A little-endian classic TIFF of three 1×1 grey pages, each IFD followed by its artist and strip; pages holds
    // the three IFD offsets.
    private static byte[] ThreePages(out uint[] pages)
    {
        string[] artists = ["Page one artist", "Page two artist", "Page three artist"];
        var file = new List<byte> { (byte)'I', (byte)'I', 42, 0, 8, 0, 0, 0 };
        pages = new uint[3];
        for (int page = 0; page < 3; page++)
        {
            const int entries = 9;
            uint at = (uint)file.Count;
            pages[page] = at;
            byte[] artist = Encoding.ASCII.GetBytes(artists[page] + "\0");
            uint artistAt = at + 2 + (12 * entries) + 4;
            uint stripAt = artistAt + (uint)artist.Length + (uint)(artist.Length & 1);
            uint next = page == 2 ? 0 : stripAt + 2;
            var ifd = new byte[2 + (12 * entries) + 4];
            BinaryPrimitives.WriteUInt16LittleEndian(ifd, entries);
            (ushort Tag, ushort Type, uint Count, uint Value)[] fields =
            [
                (ExifTags.ImageWidth, 4, 1, 1),
                (ExifTags.ImageLength, 4, 1, 1),
                (ExifTags.BitsPerSample, 3, 1, 8),
                (ExifTags.Compression, 3, 1, 1),
                (ExifTags.PhotometricInterpretation, 3, 1, 1),
                (ExifTags.StripOffsets, 4, 1, stripAt),
                (ExifTags.RowsPerStrip, 4, 1, 1),
                (ExifTags.StripByteCounts, 4, 1, 1),
                (ExifTags.Artist, 2, (uint)artist.Length, artistAt),
            ];
            for (int i = 0; i < entries; i++)
            {
                var entry = ifd.AsSpan(2 + (12 * i));
                BinaryPrimitives.WriteUInt16LittleEndian(entry, fields[i].Tag);
                BinaryPrimitives.WriteUInt16LittleEndian(entry[2..], fields[i].Type);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[4..], fields[i].Count);
                BinaryPrimitives.WriteUInt32LittleEndian(entry[8..], fields[i].Value);
            }

            BinaryPrimitives.WriteUInt32LittleEndian(ifd.AsSpan(2 + (12 * entries)), next);
            file.AddRange(ifd);
            file.AddRange(artist);
            if ((artist.Length & 1) != 0)
            {
                file.Add(0);
            }

            file.Add((byte)(0x40 * (page + 1)));
            file.Add(0);
        }

        return [.. file];
    }

    private const int ExifAt = 300;
    private const int PictureAt = 512;

    // A classic TIFF of one uncompressed 64x64 strip of 16-bit grey pixels below brightest, which ends the file, with an
    // Exif IFD. The damaged pointer names target: IFD0's next pointer, a pointer tag's, or "subs", an array of eight SubIFDs.
    private static byte[] WithPicture(int brightest, string damaged, uint target)
    {
        const int side = 64;
        byte[] file = new byte[PictureAt + (side * side * 2)];
        var random = new Random(7);
        for (int at = PictureAt; at < file.Length; at += 2)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at), (ushort)random.Next(brightest));
        }

        var ifd0 = new List<(ushort Tag, ushort Type, uint Count, uint Value)>
        {
            (ExifTags.ImageWidth, 3, 1, side),
            (ExifTags.ImageLength, 3, 1, side),
            (ExifTags.BitsPerSample, 3, 1, 16),
            (ExifTags.Compression, 3, 1, 1),
            (ExifTags.PhotometricInterpretation, 3, 1, 1),
            (ExifTags.StripOffsets, 4, 1, PictureAt),
            (ExifTags.StripByteCounts, 4, 1, side * side * 2),
            (ExifTags.ExifIfd, 4, 1, damaged == "exif" ? target : ExifAt),
        };
        if (damaged is "sub" or "subs")
        {
            ifd0.Insert(7, (ExifTags.SubIfds, 4, damaged == "subs" ? 8u : 1, target));
        }

        if (damaged == "gps")
        {
            ifd0.Add((ExifTags.GpsIfd, 4, 1, target));
        }

        var exif = new List<(ushort Tag, ushort Type, uint Count, uint Value)> { (ExifTags.ExifVersion, 7, 4, 0x30323330) };
        if (damaged == "interop")
        {
            exif.Add((ExifTags.InteropIfd, 4, 1, target));
        }

        "II*\0"u8.CopyTo(file);
        file[4] = 8;
        Put(8, ifd0, damaged == "next" ? target : 0);
        Put(ExifAt, exif, 0);
        return file;

        void Put(int at, List<(ushort Tag, ushort Type, uint Count, uint Value)> entries, uint next)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at), (ushort)entries.Count);
            at += 2;
            foreach (var (tag, type, count, value) in entries)
            {
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at), tag);
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at + 2), type);
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at + 4), count);
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at + 8), value);
                at += 12;
            }

            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at), next);
        }
    }

    private static void SetValue(byte[] file, ushort tag, uint value) =>
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(Entry(file, U32(file, 4), tag) + 8), value);

    private static void Retag(byte[] file, ushort from, ushort to) =>
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(Entry(file, U32(file, 4), from)), to);

    // A classic TIFF whose IFD0 at 8 holds a width and count SubIFD offsets: the value field at 30, or an array at 44
    // of which only the first is set; the IFD at 52 holds a width.
    private static byte[] WithSubIfds(byte count, byte first) =>
        [
            .. "II*\0"u8,
            .. (byte[])[8, 0, 0, 0, 2, 0],
            .. (byte[])[0x00, 0x01, 3, 0, 1, 0, 0, 0, 5, 0, 0, 0],
            .. (byte[])[0x4A, 0x01, 4, 0, count, 0, 0, 0, 44, 0, 0, 0],
            .. new byte[10],
            .. (byte[])[first, 0, 0, 0, 0, 0, 0, 0],
            .. (byte[])[1, 0, 0x00, 0x01, 3, 0, 1, 0, 0, 0, 7, 0, 0, 0, 0, 0, 0, 0],
        ];

    // A source whose bytes are a file's, reporting a larger length and reading zeros past the file.
    private sealed class LongSource(byte[] file, long length) : IByteSource
    {
        public long Length => length;

        public int ReadAt(long offset, Span<byte> destination)
        {
            if (offset >= length)
            {
                return 0;
            }

            int n = (int)Math.Min(destination.Length, length - offset);
            destination[..n].Clear();
            if (offset < file.Length)
            {
                file.AsSpan((int)offset, (int)Math.Min(n, file.Length - offset)).CopyTo(destination);
            }

            return n;
        }

        public void Dispose() { }
    }
}

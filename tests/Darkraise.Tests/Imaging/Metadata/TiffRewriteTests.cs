using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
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
        int count = U16(file, (int)offset);
        for (int i = 0; i < count; i++)
        {
            int at = (int)offset + 2 + (12 * i);
            if (U16(file, at) == tag)
            {
                return (U32(file, at + 8), U32(file, at + 8) + U32(file, at + 4));
            }
        }

        throw new InvalidDataException($"No tag 0x{tag:X4} in the IFD at {offset}.");
    }

    private static int Rw2FieldOffset(byte[] file, ushort tag)
    {
        uint ifd0 = U32(file, 4);
        int count = U16(file, (int)ifd0);
        for (int i = 0; i < count; i++)
        {
            int at = (int)ifd0 + 2 + (12 * i);
            if (U16(file, at) == tag)
            {
                return at;
            }
        }

        throw new InvalidDataException($"The RW2 has no tag 0x{tag:X4} in IFD0.");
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

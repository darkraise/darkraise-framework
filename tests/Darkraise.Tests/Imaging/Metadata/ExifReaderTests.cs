using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Exif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

public sealed class ExifReaderTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Reads_every_ifd(bool little)
    {
        byte[] thumbnail = [0xFF, 0xD8, 0xFF, 0xD9];
        var interop = new Ifd(Ascii(ExifTags.InteroperabilityIndex, "R98"));
        var exif = new Ifd(Ascii(ExifTags.DateTimeOriginal, "2026:12:11 10:00:00"), Pointer(ExifTags.InteropIfd, interop));
        var gps = new Ifd(new Entry(ExifTags.GpsVersionId, 1, 4, [2, 3, 0, 0]));
        var sub1 = new Ifd(Long(ExifTags.NewSubfileType, 0));
        var sub2 = new Ifd(Long(ExifTags.NewSubfileType, 1));
        var ifd1 = new Ifd(
            new Entry(ExifTags.JpegInterchangeFormat, 4, 1, Blob: thumbnail),
            Long(ExifTags.JpegInterchangeFormatLength, (uint)thumbnail.Length)
        );
        var ifd0 = new Ifd(
            Ascii(ExifTags.Make, "Test"),
            new Entry(ExifTags.SubIfds, 4, 2, Pointers: [sub1, sub2]),
            new Entry(0xC000, 99, 3, [0x01, 0x02, 0x03, 0x04]),
            Pointer(ExifTags.ExifIfd, exif),
            Pointer(ExifTags.GpsIfd, gps)
        )
        {
            Next = ifd1,
        };
        byte[] block = Build(ifd0, little);

        var warnings = new List<MetadataWarning>();
        var data = Read(block, warnings);

        Assert.NotNull(data);
        Assert.Empty(warnings);
        Assert.False(data.IsIncomplete);
        Assert.Equal(little ? ExifByteOrder.LittleEndian : ExifByteOrder.BigEndian, data.ByteOrder);
        Assert.Equal(
            [ExifTags.Make, ExifTags.SubIfds, 0xC000, ExifTags.ExifIfd, ExifTags.GpsIfd],
            data.Ifd0.Entries.Select(e => e.Tag)
        );
        Assert.Equal("Test", AsciiOf(data.Ifd0, ExifTags.Make));
        var unknown = data.Ifd0.Find(0xC000)!;
        Assert.Equal((ushort)99, unknown.Type);
        Assert.Equal(3UL, unknown.Count);
        Assert.Equal(new byte[] { 0x01, 0x02, 0x03, 0x04 }, unknown.Value.ToArray());

        Assert.NotNull(data.Ifd1);
        Assert.True(data.Ifd1.Find(ExifTags.JpegInterchangeFormat)!.TryGetUInt32s(out var thumbOffset));
        Assert.Equal(thumbnail, block.AsSpan((int)thumbOffset[0], thumbnail.Length).ToArray());
        Assert.True(data.Ifd1.Find(ExifTags.JpegInterchangeFormatLength)!.TryGetUInt32s(out var thumbLength));
        Assert.Equal([(uint)thumbnail.Length], thumbLength);

        Assert.Equal("2026:12:11 10:00:00", AsciiOf(data.ExifIfd!, ExifTags.DateTimeOriginal));
        Assert.Equal("R98", AsciiOf(data.Interop!, ExifTags.InteroperabilityIndex));
        Assert.True(data.Gps!.Find(ExifTags.GpsVersionId)!.TryGetBytes(out var version));
        Assert.Equal([2, 3, 0, 0], version);
        Assert.Equal(2, data.SubIfds.Count);
        Assert.True(data.SubIfds[1].Find(ExifTags.NewSubfileType)!.TryGetUInt32s(out var subfile));
        Assert.Equal([1u], subfile);
        Assert.Null(data.MakerNote);
    }

    [Fact]
    public void Defers_large_and_structure_values()
    {
        var raw = new byte[2 * 1024 * 1024];
        new Random(11).NextBytes(raw);
        var ifd0 = new Ifd(
            Long(ExifTags.StripOffsets, 8),
            Ascii(ExifTags.Artist, "Nine char"),
            new Entry(ExifTags.OriginalRawFileData, 7, (uint)raw.Length, raw)
        );
        byte[] block = Build(ifd0, little: true);
        byte[] file = [.. "Exif\0\0"u8, .. block];
        using var source = ByteSource.FromMemory(file);
        var options = new MetadataReadOptions { Limits = new MetadataLimits { MaxTotalBytes = 1024 * 1024 } };
        var warnings = new List<MetadataWarning>();

        var data = ExifReader.Read(source, 6, block.Length, options, false, warnings, default);

        Assert.NotNull(data);
        Assert.Empty(warnings);
        Assert.True(data.Ifd0.Find(ExifTags.StripOffsets)!.IsDeferred);
        var original = data.Ifd0.Find(ExifTags.OriginalRawFileData)!;
        Assert.True(original.IsDeferred);
        Assert.Equal(raw, original.ReadValue(source));
        var artist = data.Ifd0.Find(ExifTags.Artist)!;
        Assert.False(artist.IsDeferred);
        Assert.Equal(10, artist.Value.Length);
        Assert.Equal("Nine char", AsciiOf(data.Ifd0, ExifTags.Artist));
    }

    [Fact]
    public void Loop_is_warning_and_incomplete()
    {
        var ifd0 = new Ifd(Ascii(ExifTags.Artist, "A"), new Entry(ExifTags.GpsIfd, 4, 1, RawOffset: 8));
        byte[] block = Build(ifd0, little: false);

        var warnings = new List<MetadataWarning>();
        var data = Read(block, warnings);

        Assert.NotNull(data);
        var warning = Assert.Single(warnings);
        Assert.Equal(MetadataWarningKind.Exif, warning.Kind);
        Assert.Equal(nameof(MalformedFileException), warning.ExceptionType);
        Assert.Null(data.Gps);
        Assert.Null(data.Ifd0.Find(ExifTags.GpsIfd));
        Assert.NotNull(data.Ifd0.Find(ExifTags.Artist));
        Assert.True(data.IsIncomplete);

        Assert.Throws<MalformedFileException>(() => Read(block, [], strict: true));
    }

    [Fact]
    public void Pointer_outside_the_block_is_warning_and_incomplete()
    {
        var ifd0 = new Ifd(new Entry(ExifTags.ExifIfd, 4, 1, RawOffset: 4000));
        byte[] block = Build(ifd0, little: true);

        var warnings = new List<MetadataWarning>();
        var data = Read(block, warnings);

        Assert.NotNull(data);
        Assert.Single(warnings);
        Assert.Null(data.ExifIfd);
        Assert.True(data.IsIncomplete);
    }

    [Fact]
    public void Tiff_family_reads_two_ifds()
    {
        var page3 = new Ifd(Long(ExifTags.NewSubfileType, 2));
        var page2 = new Ifd(Long(ExifTags.NewSubfileType, 1)) { Next = page3 };
        var ifd0 = new Ifd(Long(ExifTags.NewSubfileType, 0)) { Next = page2 };
        byte[] block = Build(ifd0, little: true);
        var options = new MetadataReadOptions { Limits = new MetadataLimits { MaxIfds = 2 } };
        using var source = ByteSource.FromMemory(block);
        var warnings = new List<MetadataWarning>();

        var data = ExifReader.Read(source, 0, block.Length, options, true, warnings, default);

        Assert.NotNull(data);
        Assert.Empty(warnings);
        Assert.NotNull(data.Ifd1);
        Assert.True(data.Ifd1.Find(ExifTags.NewSubfileType)!.TryGetUInt32s(out var subfile));
        Assert.Equal([1u], subfile);
    }

    [Fact]
    public void Ifd_count_over_the_cap_throws()
    {
        var gps = new Ifd(new Entry(ExifTags.GpsVersionId, 1, 4, [2, 3, 0, 0]));
        var exif = new Ifd(Ascii(ExifTags.DateTimeOriginal, "x"));
        var ifd0 = new Ifd(Pointer(ExifTags.ExifIfd, exif), Pointer(ExifTags.GpsIfd, gps));
        byte[] block = Build(ifd0, little: true);
        var options = new MetadataReadOptions { Limits = new MetadataLimits { MaxIfds = 2 } };
        using var source = ByteSource.FromMemory(block);

        Assert.Throws<ImageLimitExceededException>(() => ExifReader.Read(source, 0, block.Length, options, false, [], default));
    }

    [Fact]
    public void Ifd0_over_cap_throws_in_both_modes()
    {
        var ifd0 = new Ifd(
            Long(ExifTags.ImageWidth, 1),
            Long(ExifTags.ImageLength, 1),
            Long(ExifTags.Compression, 1),
            Long(ExifTags.SamplesPerPixel, 1),
            Long(ExifTags.RowsPerStrip, 1)
        );
        byte[] block = Build(ifd0, little: true);
        var options = new MetadataReadOptions { Limits = new MetadataLimits { MaxEntriesPerIfd = 4 } };
        using var source = ByteSource.FromMemory(block);

        Assert.Throws<ImageLimitExceededException>(() => ExifReader.Read(source, 0, block.Length, options, true, [], default));

        var warnings = new List<MetadataWarning>();
        var data = ExifReader.Read(source, 0, block.Length, options, false, warnings, default);
        Assert.Null(data);
        var warning = Assert.Single(warnings);
        Assert.Equal(MetadataWarningKind.Exif, warning.Kind);
        Assert.Equal(nameof(ImageLimitExceededException), warning.ExceptionType);

        Assert.Throws<ImageLimitExceededException>(() =>
            ExifReader.Read(source, 0, block.Length, options with { Strict = true }, false, [], default)
        );
    }

    [Fact]
    public void Broken_header_drops_the_block_unless_tiff_family()
    {
        byte[] block = [.. "XX*\0"u8, 8, 0, 0, 0, 0, 0];
        using var source = ByteSource.FromMemory(block);
        var warnings = new List<MetadataWarning>();

        Assert.Null(ExifReader.Read(source, 0, block.Length, MetadataReadOptions.Default, false, warnings, default));
        Assert.Single(warnings);
        Assert.Throws<MalformedFileException>(() =>
            ExifReader.Read(source, 0, block.Length, MetadataReadOptions.Default, true, [], default)
        );
    }

    [Fact]
    public void Oversized_xmp_tag_is_a_warning_and_stays_deferred()
    {
        var xmp = new byte[600];
        var ifd0 = new Ifd(new Entry(ExifTags.Xmp, 1, (uint)xmp.Length, xmp), Ascii(ExifTags.Artist, "A"));
        byte[] block = Build(ifd0, little: true);
        var options = new MetadataReadOptions { Limits = new MetadataLimits { MaxBlockBytes = 512 } };
        using var source = ByteSource.FromMemory(block);
        var warnings = new List<MetadataWarning>();

        var data = ExifReader.Read(source, 0, block.Length, options, true, warnings, default);

        Assert.NotNull(data);
        var warning = Assert.Single(warnings);
        Assert.Equal(MetadataWarningKind.Xmp, warning.Kind);
        Assert.True(data.Ifd0.Find(ExifTags.Xmp)!.IsDeferred);
        Assert.False(data.IsIncomplete);
    }

    public static TheoryData<string, string, MakerNoteVendor, MakerNoteOffsetBase> Notes() =>
        new()
        {
            { "Nikon\0\u0002\u0010\0\0MM\0*\0\0\0\u0008", "NIKON CORPORATION", MakerNoteVendor.Nikon, MakerNoteOffsetBase.Self },
            { "FUJIFILM\u000c\0\0\0", "FUJIFILM", MakerNoteVendor.Fujifilm, MakerNoteOffsetBase.Self },
            { "OLYMPUS\0II\u0003\0", "OLYMPUS IMAGING CORP.", MakerNoteVendor.Olympus, MakerNoteOffsetBase.Self },
            { "Apple iOS\0\0\u0001MM", "Apple", MakerNoteVendor.Apple, MakerNoteOffsetBase.Self },
            { "AOC\0MM", "PENTAX", MakerNoteVendor.Pentax, MakerNoteOffsetBase.Self },
            { "\0\u0002", "Canon", MakerNoteVendor.Canon, MakerNoteOffsetBase.TiffHeader },
            { "SONY DSC \0\0\0", "SONY", MakerNoteVendor.Sony, MakerNoteOffsetBase.TiffHeader },
            { "Panasonic\0\0\0", "Panasonic", MakerNoteVendor.Panasonic, MakerNoteOffsetBase.TiffHeader },
            { "\0\u0002", "SAMSUNG", MakerNoteVendor.Samsung, MakerNoteOffsetBase.TiffHeader },
            { "\0\u0002", "Acme Optics", MakerNoteVendor.Unknown, MakerNoteOffsetBase.TiffHeader },
        };

    [Theory]
    [MemberData(nameof(Notes))]
    public void Recognises_vendors(string header, string make, MakerNoteVendor vendor, MakerNoteOffsetBase offsetBase)
    {
        byte[] note = [.. Encoding.Latin1.GetBytes(header), .. new byte[16]];
        var exif = new Ifd(new Entry(ExifTags.MakerNote, 7, (uint)note.Length, note));
        var ifd0 = new Ifd(Ascii(ExifTags.Make, make), Pointer(ExifTags.ExifIfd, exif));
        byte[] block = Build(ifd0, little: false);

        var data = Read(block, []);

        Assert.NotNull(data?.MakerNote);
        Assert.Equal(vendor, data.MakerNote.Vendor);
        Assert.Equal(offsetBase, data.MakerNote.OffsetBase);
        Assert.Equal(note, data.MakerNote.Bytes.ToArray());
        Assert.Equal(note, block.AsSpan((int)data.MakerNote.Offset, note.Length).ToArray());
    }

    private static ExifData? Read(byte[] block, List<MetadataWarning> warnings, bool strict = false)
    {
        using var source = ByteSource.FromMemory(block);
        var options = new MetadataReadOptions { Strict = strict };
        return ExifReader.Read(source, 0, block.Length, options, false, warnings, default);
    }

    private static string AsciiOf(ExifDirectory directory, ushort tag)
    {
        Assert.True(directory.Find(tag)!.TryGetAscii(out var text));
        return text;
    }

    private static Entry Ascii(ushort tag, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        return new Entry(tag, 2, (uint)bytes.Length, bytes);
    }

    private static Entry Long(ushort tag, uint value) => new(tag, 4, 1, Number: value);

    private static Entry Pointer(ushort tag, Ifd target) => new(tag, 4, 1, Pointers: [target]);

    // An entry's value is one of: Value (raw bytes in the block's order; numbers through Number), Pointers (LONG
    // offsets of other IFDs), Blob (bytes placed out of line, the entry holding their offset) or RawOffset (a LONG
    // written as given).
    private sealed record Entry(
        ushort Tag,
        ushort Type,
        uint Count,
        byte[]? Value = null,
        Ifd[]? Pointers = null,
        byte[]? Blob = null,
        uint? RawOffset = null,
        uint? Number = null
    );

    private sealed class Ifd(params Entry[] entries)
    {
        public Entry[] Entries { get; } = entries;

        public Ifd? Next { get; init; }
    }

    // Lays out a classic TIFF block: header, then each IFD followed by its out-of-line values, in walk order.
    private static byte[] Build(Ifd ifd0, bool little)
    {
        var order = new List<Ifd>();
        void Collect(Ifd ifd)
        {
            if (order.Contains(ifd))
            {
                return;
            }

            order.Add(ifd);
            foreach (var entry in ifd.Entries)
            {
                foreach (var target in entry.Pointers ?? [])
                {
                    Collect(target);
                }
            }

            if (ifd.Next is not null)
            {
                Collect(ifd.Next);
            }
        }

        Collect(ifd0);
        var offsets = new Dictionary<Ifd, int>();
        int position = 8;
        foreach (var ifd in order)
        {
            offsets[ifd] = position;
            position += 2 + (12 * ifd.Entries.Length) + 4;
            foreach (var entry in ifd.Entries)
            {
                int size = OutOfLineSize(entry);
                position += size + (size & 1);
            }
        }

        var bytes = new byte[position];
        bytes[0] = bytes[1] = little ? (byte)'I' : (byte)'M';
        U16(bytes, 2, 42, little);
        U32(bytes, 4, 8, little);
        foreach (var ifd in order)
        {
            int at = offsets[ifd];
            U16(bytes, at, (ushort)ifd.Entries.Length, little);
            int values = at + 2 + (12 * ifd.Entries.Length) + 4;
            for (int i = 0; i < ifd.Entries.Length; i++)
            {
                var entry = ifd.Entries[i];
                int field = at + 2 + (12 * i);
                U16(bytes, field, entry.Tag, little);
                U16(bytes, field + 2, entry.Type, little);
                U32(bytes, field + 4, entry.Count, little);
                byte[] value = ValueBytes(entry, offsets, little);
                if (entry.Blob is not null)
                {
                    entry.Blob.CopyTo(bytes, values);
                    U32(bytes, field + 8, (uint)values, little);
                    values += entry.Blob.Length + (entry.Blob.Length & 1);
                }
                else if (value.Length > 4)
                {
                    value.CopyTo(bytes, values);
                    U32(bytes, field + 8, (uint)values, little);
                    values += value.Length + (value.Length & 1);
                }
                else
                {
                    value.CopyTo(bytes, field + 8);
                }
            }

            U32(bytes, at + 2 + (12 * ifd.Entries.Length), ifd.Next is null ? 0 : (uint)offsets[ifd.Next], little);
        }

        return bytes;
    }

    private static int OutOfLineSize(Entry entry)
    {
        if (entry.Blob is not null)
        {
            return entry.Blob.Length;
        }

        int size = entry.Pointers is { } pointers ? 4 * pointers.Length : entry.Value?.Length ?? 4;
        return size > 4 ? size : 0;
    }

    private static byte[] ValueBytes(Entry entry, Dictionary<Ifd, int> offsets, bool little)
    {
        if (entry.Value is not null)
        {
            return entry.Value;
        }

        uint[] numbers = entry.Pointers is { } pointers
            ? pointers.Select(p => (uint)offsets[p]).ToArray()
            : [entry.RawOffset ?? entry.Number ?? 0];
        var bytes = new byte[4 * numbers.Length];
        for (int i = 0; i < numbers.Length; i++)
        {
            U32(bytes, 4 * i, numbers[i], little);
        }

        return bytes;
    }

    private static void U16(byte[] bytes, int at, ushort value, bool little)
    {
        if (little)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(bytes.AsSpan(at), value);
        }
    }

    private static void U32(byte[] bytes, int at, uint value, bool little)
    {
        if (little)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at), value);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(bytes.AsSpan(at), value);
        }
    }
}

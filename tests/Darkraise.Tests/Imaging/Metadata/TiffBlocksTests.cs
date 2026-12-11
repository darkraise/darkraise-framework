using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.Json;
using Darkraise.Imaging.Codecs;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Testing;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

// TIFF-family reads (spec §2 (b), §4): ToBlocks' EXIF layout, the raw preview listing (A16) and RW2's JpgFromRaw EXIF.
public sealed class TiffBlocksTests
{
    private const ushort JpgFromRaw = 0x002E;

    private static readonly Lazy<MetadataCorpus> Corpus = new(MetadataCorpus.Load);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ToBlocks_lays_out_exif_from_ifd0(bool little)
    {
        byte[] strip = [1, 2, 3, 4, 5, 6, 7, 8];
        string description = new('d', 100);
        var interop = new Ifd(Ascii(ExifTags.InteroperabilityIndex, "R98"));
        var exif = new Ifd(Ascii(ExifTags.DateTimeOriginal, "2026:12:11 10:00:00"), Pointer(ExifTags.InteropIfd, interop));
        var gps = new Ifd(new Entry(ExifTags.GpsVersionId, 1, 4, [2, 3, 0, 0]));
        var sub = new Ifd(Long(ExifTags.NewSubfileType, 0), Long(ExifTags.Compression, 1));
        var ifd1 = new Ifd(Long(ExifTags.NewSubfileType, 1), Long(ExifTags.ImageWidth, 2));
        var ifd0 = new Ifd(
            Long(ExifTags.ImageWidth, 2),
            Long(ExifTags.ImageLength, 1),
            Long(ExifTags.Compression, 1),
            Ascii(ExifTags.ImageDescription, description),
            Ascii(ExifTags.Make, "Test"),
            new Entry(ExifTags.StripOffsets, 4, 1, Blob: strip),
            Long(ExifTags.SamplesPerPixel, 4),
            Long(ExifTags.StripByteCounts, (uint)strip.Length),
            Ascii(ExifTags.Artist, "Someone"),
            new Entry(ExifTags.SubIfds, 4, 1, Pointers: [sub]),
            new Entry(ExifTags.Xmp, 1, 10, Encoding.ASCII.GetBytes("<x:xmpmeta")),
            Pointer(ExifTags.ExifIfd, exif),
            Pointer(ExifTags.GpsIfd, gps)
        )
        {
            Next = ifd1,
        };
        byte[] file = Build(ifd0, little);
        using IByteSource source = ByteSource.FromMemory(file);
        var options = new MetadataReadOptions { Limits = MetadataLimits.Default with { MaxLoadedValueBytes = 64 } };

        MetadataSet set = MetadataReader.Read(source, options, TestContext.Current.CancellationToken);

        Assert.Equal("tiff", set.ContainerId);
        Assert.NotNull(set.Exif?.Ifd1);
        Assert.Single(set.Exif.SubIfds);
        Assert.True(set.Exif.Ifd0.Find(ExifTags.ImageDescription)!.IsDeferred);
        MetadataWarning warning = Assert.Single(set.Warnings, w => w.Kind == MetadataWarningKind.Exif);
        Assert.Contains("0x010E", warning.Message, StringComparison.Ordinal);

        byte[] block = set.ToBlocks().Exif!;
        Assert.True(block.AsSpan().StartsWith(little ? "II*\0"u8 : "MM\0*"u8));
        MetadataSet parsed = MetadataReader.Parse(new ImageMetadata(null, block, null, null));
        Assert.Empty(parsed.Warnings);
        ExifData laid = parsed.Exif!;
        Assert.Equal(
            new ushort[] { ExifTags.Make, ExifTags.Artist, ExifTags.ExifIfd, ExifTags.GpsIfd },
            laid.Ifd0.Entries.Select(e => e.Tag)
        );
        Assert.Equal("Test", Text(laid.Ifd0.Find(ExifTags.Make)!));
        Assert.Equal("Someone", Text(laid.Ifd0.Find(ExifTags.Artist)!));
        Assert.Equal("2026:12:11 10:00:00", Text(laid.ExifIfd!.Find(ExifTags.DateTimeOriginal)!));
        Assert.Equal([2, 3, 0, 0], laid.Gps!.Find(ExifTags.GpsVersionId)!.Value.ToArray());
        Assert.Equal("R98", Text(laid.Interop!.Find(ExifTags.InteroperabilityIndex)!));
        Assert.Null(laid.Ifd1);
        Assert.Empty(laid.SubIfds);
        Assert.Equal(-1, block.AsSpan().IndexOf(strip));
        Assert.Equal(-1, block.AsSpan().IndexOf("<x:xmpmeta"u8));
    }

    [Theory]
    [InlineData("cr2-trimmed")]
    [InlineData("arw-trimmed")]
    [InlineData("dng-trimmed")]
    [InlineData("orf-trimmed")]
    public void Raw_previews_listed(string id)
    {
        MetadataReadCase row = Corpus.Value.Case(id);
        Apply(Corpus.Value.Availability(row.File));
        byte[] file = File.ReadAllBytes(MetadataCorpus.Path(row.File));
        using IByteSource source = ByteSource.FromMemory(file);

        MetadataSet set = MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);

        // ExifTool's preview and thumbnail starts of IFD0, IFD1 and the SubIFDs, the IFDs the module reads.
        var expected = row
            .Expected.Where(p =>
                p.Key.EndsWith(":PreviewImageStart", StringComparison.Ordinal)
                || p.Key.EndsWith(":ThumbnailOffset", StringComparison.Ordinal)
            )
            .Where(p =>
                p.Key.StartsWith("IFD0:", StringComparison.Ordinal)
                || p.Key.StartsWith("IFD1:", StringComparison.Ordinal)
                || p.Key.StartsWith("SubIFD", StringComparison.Ordinal)
            )
            .Select(p => Number(p.Value))
            .Order()
            .ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, set.Thumbnails.Select(t => t.Offset));
        foreach (EmbeddedThumbnail thumbnail in set.Thumbnails)
        {
            Assert.Equal(ThumbnailSource.PreviewIfd, thumbnail.Source);
            Assert.Equal("jpeg", thumbnail.FormatId);
            byte[] bytes = thumbnail.ReadBytes(source);
            Assert.Equal(file.AsSpan((int)thumbnail.Offset, (int)thumbnail.Length).ToArray(), bytes);
            Assert.True(bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8]));
        }
    }

    [Fact]
    public void Rw2_reads_camera_exif()
    {
        MetadataReadCase row = Corpus.Value.Case("rw2-trimmed");
        Apply(Corpus.Value.Availability(row.File));
        byte[] file = File.ReadAllBytes(MetadataCorpus.Path(row.File));
        using IByteSource source = ByteSource.FromMemory(file);

        MetadataSet set = MetadataReader.Read(source, cancellationToken: TestContext.Current.CancellationToken);

        // Task 2 recorded that the camera EXIF lives in the JpgFromRaw JPEG, IFD0 holding only the raw's own tags.
        ExifData exif = set.Exif!;
        Assert.Equal(Hex(row.Expected["ExifIFD:ExposureTime"]), Hex(exif.ExifIfd!.Find(ExifTags.ExposureTime)!.Value));
        Assert.NotNull(exif.ExifIfd.Find(0xA001));
        Assert.NotNull(exif.Ifd0.Find(0x0001));
        Assert.Equal(MakerNoteVendor.Panasonic, exif.MakerNote?.Vendor);

        EmbeddedThumbnail jpeg = Assert.Single(set.Thumbnails, t => t.Source == ThumbnailSource.JpgFromRaw);
        Assert.Equal("jpeg", jpeg.FormatId);
        Assert.True(jpeg.ReadBytes(source).AsSpan().StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8]));
        int field = Rw2FieldOffset(file, JpgFromRaw);
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field + 4)), (uint)jpeg.Length);
        Assert.Equal(BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(field + 8)), (uint)jpeg.Offset);
        Assert.Contains(set.Thumbnails, t => t.Source == ThumbnailSource.ExifIfd1 && t.Offset > jpeg.Offset);
    }

    // The entry of tag in the RW2's IFD0 (little-endian, its offset at 4).
    private static int Rw2FieldOffset(byte[] file, ushort tag)
    {
        int ifd0 = (int)BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan(4));
        int count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(ifd0));
        for (int i = 0; i < count; i++)
        {
            int at = ifd0 + 2 + (12 * i);
            if (BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(at)) == tag)
            {
                return at;
            }
        }

        throw new InvalidDataException($"The RW2 has no tag 0x{tag:X4} in IFD0.");
    }

    // ExifTool's -n value of a single integer: a JSON number, or its text.
    private static long Number(JsonElement expected)
    {
        JsonElement value = expected.TryGetProperty("num", out JsonElement num) ? num : expected.GetProperty("val");
        return value.ValueKind == JsonValueKind.Number
            ? value.GetInt64()
            : long.Parse(value.GetString()!, CultureInfo.InvariantCulture);
    }

    private static string Hex(JsonElement expected) => expected.GetProperty("hex").GetString()!;

    private static string Hex(ReadOnlyMemory<byte> value) =>
        string.Join(' ', value.ToArray().Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));

    private static string Text(ExifEntry entry) => Encoding.ASCII.GetString(entry.Value.Span).TrimEnd('\0');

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

    private static Entry Ascii(ushort tag, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        return new Entry(tag, 2, (uint)bytes.Length, bytes);
    }

    private static Entry Long(ushort tag, uint value) => new(tag, 4, 1, Number: value);

    private static Entry Pointer(ushort tag, Ifd target) => new(tag, 4, 1, Pointers: [target]);

    // An entry's value is one of: Value (raw bytes in the block's order; numbers through Number), Pointers (LONG
    // offsets of other IFDs) or Blob (bytes placed out of line, the entry holding their offset).
    private sealed record Entry(
        ushort Tag,
        ushort Type,
        uint Count,
        byte[]? Value = null,
        Ifd[]? Pointers = null,
        byte[]? Blob = null,
        uint? Number = null
    );

    private sealed class Ifd(params Entry[] entries)
    {
        public Entry[] Entries { get; } = entries;

        public Ifd? Next { get; init; }
    }

    // Lays out a classic TIFF: header, then each IFD followed by its out-of-line values, in walk order.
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
                byte[] value = entry.Blob ?? ValueBytes(entry, offsets, little);
                if (value.Length > 4 || entry.Blob is not null)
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

        uint[] numbers = entry.Pointers is { } pointers ? pointers.Select(p => (uint)offsets[p]).ToArray() : [entry.Number ?? 0];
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

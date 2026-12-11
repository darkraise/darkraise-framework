using System.Text;
using Darkraise.Imaging.Metadata;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

public sealed class ExifDataEditTests
{
    [Fact]
    public void With_and_without()
    {
        var source = Block(withGps: true);

        var renamed = source.With(ExifIfdKind.Ifd0, Ascii(ExifTags.Artist, "B"));
        Assert.Equal("B", AsciiOf(renamed.Ifd0, ExifTags.Artist));
        Assert.Equal("A", AsciiOf(source.Ifd0, ExifTags.Artist));
        Assert.Same(source.ExifIfd, renamed.ExifIfd);
        Assert.Same(source.Gps, renamed.Gps);
        Assert.Equal(source.Ifd0.Entries.Count, renamed.Ifd0.Entries.Count);

        var noGps = Block(withGps: false);
        var located = noGps.With(ExifIfdKind.Gps, ExifEntry.Create(ExifTags.GpsVersionId, 1, 4, [2, 3, 0, 0]));
        Assert.Null(noGps.Gps);
        Assert.NotNull(located.Gps);
        Assert.NotNull(located.Gps.Find(ExifTags.GpsVersionId));
        Assert.NotNull(located.Ifd0.Find(ExifTags.GpsIfd));
        Assert.Null(noGps.Ifd0.Find(ExifTags.GpsIfd));
        Assert.True(IsSorted(located.Ifd0));

        var unlocated = source.Without(ExifIfdKind.Ifd0, ExifTags.GpsIfd);
        Assert.Null(unlocated.Gps);
        Assert.Null(unlocated.Ifd0.Find(ExifTags.GpsIfd));
        Assert.NotNull(source.Gps);
        Assert.Same(source.ExifIfd, unlocated.ExifIfd);

        var undated = source.Without(ExifIfdKind.Exif, ExifTags.DateTimeOriginal);
        Assert.NotNull(undated.ExifIfd);
        Assert.Null(undated.ExifIfd.Find(ExifTags.DateTimeOriginal));
        Assert.NotNull(undated.ExifIfd.Find(ExifTags.ExposureTime));
        Assert.Equal(source.ExifIfd!.Entries.Count - 1, undated.ExifIfd.Entries.Count);
        Assert.Same(source.Ifd0, undated.Ifd0);
        Assert.Same(source.Gps, undated.Gps);
    }

    [Fact]
    public void Removing_the_exif_pointer_removes_the_directories_below_it()
    {
        var source = Block(withGps: true).With(ExifIfdKind.Interop, Ascii(ExifTags.InteroperabilityIndex, "R98"));
        Assert.NotNull(source.Interop);
        Assert.NotNull(source.ExifIfd!.Find(ExifTags.InteropIfd));

        var removed = source.Without(ExifIfdKind.Ifd0, ExifTags.ExifIfd);

        Assert.Null(removed.ExifIfd);
        Assert.Null(removed.Interop);
        Assert.NotNull(removed.Gps);
    }

    [Fact]
    public void Interop_on_a_block_without_exif_creates_both_pointers()
    {
        var bare = new ExifData(ExifByteOrder.BigEndian, new ExifDirectory([Ascii(ExifTags.Artist, "A")]));

        var result = bare.With(ExifIfdKind.Interop, Ascii(ExifTags.InteroperabilityIndex, "R98"));

        Assert.NotNull(result.Ifd0.Find(ExifTags.ExifIfd));
        Assert.NotNull(result.ExifIfd?.Find(ExifTags.InteropIfd));
        Assert.Equal("R98", AsciiOf(result.Interop!, ExifTags.InteroperabilityIndex));
    }

    [Fact]
    public void With_converts_the_value_to_the_block_byte_order()
    {
        var littleBlock = Block(withGps: false);
        var bigEndianShort = ExifEntry.Create(ExifTags.Orientation, 3, 1, [0x00, 0x06], littleEndian: false);

        var result = littleBlock.With(ExifIfdKind.Ifd0, bigEndianShort);

        var stored = result.Ifd0.Find(ExifTags.Orientation)!;
        Assert.Equal(new byte[] { 0x06, 0x00 }, stored.Value.ToArray());
        Assert.True(stored.TryGetUInt16s(out var values));
        Assert.Equal([6], values);
    }

    private static ExifData Block(bool withGps)
    {
        var ifd0 = new List<ExifEntry> { Ascii(ExifTags.Artist, "A"), Pointer(ExifTags.ExifIfd) };
        if (withGps)
        {
            ifd0.Add(Pointer(ExifTags.GpsIfd));
        }

        var exif = new ExifDirectory([
            Rational(ExifTags.ExposureTime, 1, 250),
            Ascii(ExifTags.DateTimeOriginal, "2026:12:11 10:00:00"),
        ]);
        var gps = withGps ? new ExifDirectory([ExifEntry.Create(ExifTags.GpsVersionId, 1, 4, [2, 3, 0, 0], true)]) : null;
        return new ExifData(ExifByteOrder.LittleEndian, new ExifDirectory(ifd0), exifIfd: exif, gps: gps);
    }

    private static ExifEntry Ascii(ushort tag, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        return ExifEntry.Create(tag, 2, (uint)bytes.Length, bytes, littleEndian: true);
    }

    private static ExifEntry Pointer(ushort tag) => ExifEntry.Create(tag, 4, 1, [8, 0, 0, 0], littleEndian: true);

    private static ExifEntry Rational(ushort tag, uint numerator, uint denominator)
    {
        var bytes = new byte[8];
        BitConverter.TryWriteBytes(bytes.AsSpan(0, 4), numerator);
        BitConverter.TryWriteBytes(bytes.AsSpan(4, 4), denominator);
        return ExifEntry.Create(tag, 5, 1, bytes, littleEndian: BitConverter.IsLittleEndian);
    }

    private static string AsciiOf(ExifDirectory directory, ushort tag)
    {
        Assert.True(directory.Find(tag)!.TryGetAscii(out var text));
        return text;
    }

    private static bool IsSorted(ExifDirectory directory)
    {
        for (int i = 1; i < directory.Entries.Count; i++)
        {
            if (directory.Entries[i - 1].Tag > directory.Entries[i].Tag)
            {
                return false;
            }
        }

        return true;
    }
}

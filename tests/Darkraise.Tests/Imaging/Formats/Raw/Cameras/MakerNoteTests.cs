using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Formats.Raw.Cameras;
using Darkraise.IO;
using static Darkraise.Tests.Imaging.Formats.Raw.Cameras.CameraStream;

namespace Darkraise.Tests.Imaging.Formats.Raw.Cameras;

public class MakerNoteTests
{
    // The TIFF structure starts at 100 and the note at 1000 of the file.
    private const int Tiff = 100;
    private const int Note = 1000;

    // Each signature, the bytes its directory starts at, the order of the directory (null: the file's) and the place its
    // offsets count from.
    [Theory]
    [InlineData("Nikon\0\u0002\u0010\0\0II*\0\b\0\0\0", 18, true, Note + 10)]
    [InlineData("Nikon\0\u0002\0\0\0MM\0*\0\0\0\b", 18, false, Note + 10)]
    [InlineData("OLYMPUS\0II\u0003\0", 12, true, Note)]
    [InlineData("OLYMPUS\0MM\0\u0003", 12, false, Note)]
    [InlineData("OM SYSTEM\0\0\0II\u0004\0", 16, true, Note)]
    [InlineData("PENTAX \0MM", 10, false, Note)]
    [InlineData("FUJIFILM\f\0\0\0", 12, true, Note)]
    [InlineData("SONY DSC \0\0\0", 12, true, Tiff)]
    [InlineData("Panasonic\0\0\0", 12, true, Tiff)]
    [InlineData("OLYMP\0\u0001\0", 8, null, Tiff)]
    [InlineData("LEICA\0\0\0", 8, null, Tiff)]
    [InlineData("Ricoh\0\0\0", 8, null, Tiff)]
    [InlineData("EPSON\0\u0001\0", 8, null, Tiff)]
    [InlineData("AOC\0MM", 6, false, Tiff)]
    [InlineData("AOC\0II", 6, true, Tiff)]
    [InlineData("AOC\0\0\0", 6, null, Tiff)]
    [InlineData("", 0, null, Tiff)]
    [InlineData("", 0, null, Note, "Samsung")]
    public void A_signature_says_where_the_directory_is_and_what_its_offsets_count_from(
        string signature,
        int directory,
        bool? littleEndian,
        int offsetsFrom,
        string make = "Canon"
    )
    {
        foreach (bool isFileLittle in (bool[])[true, false])
        {
            bool little = littleEndian ?? isFileLittle;
            byte[] file = new byte[4000];
            Encoding.Latin1.GetBytes(signature).CopyTo(file, Note);
            Write(file, Note + directory, little, (0x10, 4, 2, 1500), (0x11, 3, 1, little ? 7u : 7u << 16));
            file[offsetsFrom + 1500 + (little ? 0 : 3)] = 42;

            MakerNote note = Open(file, isFileLittle, make)!;

            Assert.Equal((little, (long)offsetsFrom), (note.LittleEndian, note.Base));
            Assert.Equal([42, 0], note.Integers(0x10));
            Assert.Equal([7], note.Integers(0x11));
            Assert.Equal((offsetsFrom + 1500, 8), note.Locate(0x10));
            Assert.Equal((Note + directory + 2 + 12 + 8, 2), note.Locate(0x11));
        }
    }

    [Theory]
    [InlineData("Nikon\0\u0001\0\u0001\0\0\0\0\0\0\0\0\0")]
    [InlineData("KDK INFO  ")]
    [InlineData("VER_______")]
    [InlineData("IIII\0\0\0\0\0\0")]
    [InlineData("MMMM\0\0\0\0\0\0")]
    [InlineData("KC\u0001\0\0\0\0\0\0\0")]
    [InlineData("MLY0\0\0\0\0\0\0")]
    [InlineData("OLYMPUS\0XX\0\0")]
    [InlineData("\0\0\0\0\0\0\0\0\0\0")]
    [InlineData("\u00E9\u0003\0\0\0\0\0\0\0\0")]
    public void A_note_without_a_directory_or_with_too_many_entries_is_none(string start)
    {
        byte[] file = new byte[20_000];
        Encoding.Latin1.GetBytes(start).CopyTo(file, Note);

        Assert.Null(Open(file, true));
    }

    [Theory]
    [InlineData(-1, 100)]
    [InlineData(4000, 100)]
    [InlineData(long.MaxValue, 100)]
    [InlineData(1000, 0)]
    [InlineData(1000, -5)]
    public void A_note_outside_the_file_is_none(long offset, long length)
    {
        using IByteSource source = Source(new byte[4000]);

        Assert.Null(MakerNote.Open(source, offset, length, 0, true, "Canon", Context()));
    }

    [Fact]
    public void Every_integer_type_keeps_its_sign()
    {
        foreach (bool little in (bool[])[true, false])
        {
            byte[] file = new byte[4000];
            Write(
                file,
                Note,
                little,
                (1, 1, 4, 0xFFFFFFFF),
                (2, 6, 4, 0xFFFFFFFF),
                (3, 3, 2, 0xFFFFFFFF),
                (4, 8, 2, 0xFFFFFFFF),
                (5, 4, 1, 0xFFFFFFFE),
                (6, 9, 1, 0xFFFFFFFE),
                (7, 7, 4, 1),
                (8, 5, 1, 2000)
            );
            MakerNote note = Open(file, little)!;

            Assert.Equal([255, 255, 255, 255], note.Integers(1));
            Assert.Equal([-1, -1, -1, -1], note.Integers(2));
            Assert.Equal([65535, 65535], note.Integers(3));
            Assert.Equal([-1, -1], note.Integers(4));
            Assert.Equal([4294967294], note.Integers(5));
            Assert.Equal([-2], note.Integers(6));
            Assert.Empty(note.Integers(7));
            Assert.Empty(note.Integers(8));
            Assert.Equal(little ? [1, 0, 0, 0] : [0, 0, 0, 1], note.Bytes(7));
            Assert.Equal(8, note.Bytes(8).Length);
        }
    }

    [Fact]
    public void A_damaged_entry_is_there_and_empty()
    {
        byte[] file = new byte[200_000];
        Write(
            file,
            Note,
            true,
            (1, 4, uint.MaxValue, 1500),
            (2, 4, 1000, 199_000),
            (3, 1, 65_537, 1500),
            (4, 1, 65_536, 1500),
            (5, 99, 6, 1500),
            (6, 3, 0, 0),
            (7, 4, 2, uint.MaxValue)
        );
        MakerNote note = Open(file, true)!;

        foreach (ushort tag in (ushort[])[1, 2, 6, 7])
        {
            Assert.True(note.Has(tag));
            Assert.Empty(note.Integers(tag));
            Assert.Empty(note.Bytes(tag));
            Assert.Equal((0, 0), note.Locate(tag));
        }

        Assert.Empty(note.Integers(3));
        Assert.Equal(65_537, note.Bytes(3).Length);
        Assert.Equal(65_536, note.Integers(4).Length);
        Assert.Equal(6, note.Bytes(5).Length);
        Assert.False(note.Has(8));
        Assert.Equal((0, 0), note.Locate(8));
    }

    // A directory of 1,000 entries at the end of the file: those the file has count.
    [Fact]
    public void The_entries_of_a_directory_cut_by_the_end_are_the_ones_there()
    {
        byte[] file = new byte[Note + 2 + 2 * 12 + 5];
        Write(file, Note, true, (1, 3, 1, 5), (2, 3, 1, 6));
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(Note), 1000);

        MakerNote note = Open(file, true)!;

        Assert.Equal([6], note.Integers(2));
        Assert.False(note.Has(0));
    }

    // Olympus writes a pointer in its newer cameras and the directory as the entry's bytes in its older ones.
    [Fact]
    public void A_directory_is_pointed_to_or_held()
    {
        byte[] file = new byte[4000];
        Encoding.Latin1.GetBytes("OLYMPUS\0MM\0\u0003").CopyTo(file, Note);
        Write(file, Note + 12, false, (0x2010, 13, 1, 500), (0x2040, 7, 26, 700), (0x2050, 4, 1, 3500));
        Write(file, Note + 500, false, (1, 4, 1, 11));
        Write(file, Note + 700, false, (1, 4, 1, 12), (2, 4, 2, 900));
        file[Note + 900 + 3] = 9;

        MakerNote note = Open(file, true, "Olympus")!;

        Assert.Equal([11], note.Directory(0x2010)!.Integers(1));
        MakerNote held = note.Directory(0x2040)!;
        Assert.Equal((false, (long)Note), (held.LittleEndian, held.Base));
        Assert.Equal([9, 0], held.Integers(2));
        Assert.Null(note.Directory(0x2050));
        Assert.Null(note.Directory(0x2060));
    }

    [Fact]
    public void Following_directories_ends()
    {
        byte[] file = new byte[40_000];
        Write(file, Note, true, (1, 4, 1, Note - Tiff), (2, 4, 1, 2000));
        Write(file, Tiff + 2000, true, (1, 4, 1, Note - Tiff));
        for (int i = 0; i < 200; i++)
            Write(file, 5000 + i * 100, true, (3, 4, 1, (uint)(5000 + (i + 1) * 100 - Tiff)));

        MakerNote note = Open(file, true)!;

        Assert.Null(note.Directory(1));
        Assert.Null(note.Directory(2)!.Directory(1));
        MakerNote? next = MakerNote.Open(Source(file), 5000, 100, Tiff, true, "Canon", Context());
        int depth = 0;
        for (; next is not null; depth++)
            next = next.Directory(3);
        Assert.Equal(64, depth);
    }

    private static MakerNote? Open(byte[] file, bool isLittleEndian, string make = "Canon") =>
        MakerNote.Open(Source(file), Note, file.Length - Note, Tiff, isLittleEndian, make, Context());

    private static void Write(
        byte[] file,
        int offset,
        bool isLittleEndian,
        params (ushort Tag, ushort Type, uint Count, uint Value)[] entries
    )
    {
        Short(offset, (ushort)entries.Length);
        for (int i = 0; i < entries.Length; i++)
        {
            int at = offset + 2 + i * 12;
            Short(at, entries[i].Tag);
            Short(at + 2, entries[i].Type);
            Long(at + 4, entries[i].Count);
            Long(at + 8, entries[i].Value);
        }

        void Short(int at, ushort value)
        {
            if (isLittleEndian)
                BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(at), value);
            else
                BinaryPrimitives.WriteUInt16BigEndian(file.AsSpan(at), value);
        }

        void Long(int at, uint value)
        {
            if (isLittleEndian)
                BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(at), value);
            else
                BinaryPrimitives.WriteUInt32BigEndian(file.AsSpan(at), value);
        }
    }
}

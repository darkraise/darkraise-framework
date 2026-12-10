using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging.Metadata;
using Darkraise.Imaging.Metadata.Exif;
using Darkraise.IO;
using Xunit;

namespace Darkraise.Imaging.Tests.Metadata;

public sealed class ExifLayoutTests
{
    private const int NoteOffset = 600;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Unedited_block_round_trips(bool little)
    {
        byte[] thumbnail = [0xFF, 0xD8, 0x01, 0x02, 0x03, 0xFF, 0xD9];
        var interop = new Ifd(Ascii(ExifTags.InteroperabilityIndex, "R98"));
        var exif = new Ifd(
            Ascii(ExifTags.DateTimeOriginal, "2026:12:11 10:00:00"),
            new Entry(ExifTags.ExposureTime, 5, 1, little ? [1, 0, 0, 0, 125, 0, 0, 0] : [0, 0, 0, 1, 0, 0, 0, 125]),
            Pointer(ExifTags.InteropIfd, interop)
        );
        var gps = new Ifd(new Entry(ExifTags.GpsVersionId, 1, 4, [2, 3, 0, 0]));
        var sub1 = new Ifd(Long(ExifTags.NewSubfileType, 0));
        var sub2 = new Ifd(Long(ExifTags.NewSubfileType, 1));
        var ifd1 = new Ifd(
            new Entry(ExifTags.JpegInterchangeFormat, 4, 1, Blob: thumbnail),
            Long(ExifTags.JpegInterchangeFormatLength, (uint)thumbnail.Length)
        );
        var ifd0 = new Ifd(
            Ascii(ExifTags.Make, "Test"),
            Ascii(ExifTags.Artist, "Someone with a long name"),
            new Entry(ExifTags.SubIfds, 4, 2, Pointers: [sub1, sub2]),
            new Entry(0xC000, 99, 3, [0x01, 0x02, 0x03, 0x04]),
            Pointer(ExifTags.ExifIfd, exif),
            Pointer(ExifTags.GpsIfd, gps)
        )
        {
            Next = ifd1,
        };
        byte[] block = Build(ifd0, little);
        using var source = ByteSource.FromMemory(block);
        var data = Read(source, block.Length);

        byte[] written = data.ToBytes(source);

        Assert.Equal(block.AsSpan(0, 4).ToArray(), written.AsSpan(0, 4).ToArray());
        using var output = ByteSource.FromMemory(written);
        var back = Read(output, written.Length);
        Assert.Equal(data.ByteOrder, back.ByteOrder);
        AssertSameEntries(data.Ifd0, back.Ifd0);
        AssertSameEntries(data.ExifIfd!, back.ExifIfd!);
        AssertSameEntries(data.Interop!, back.Interop!);
        AssertSameEntries(data.Gps!, back.Gps!);
        AssertSameEntries(data.Ifd1!, back.Ifd1!);
        Assert.Equal(2, back.SubIfds.Count);
        AssertSameEntries(data.SubIfds[0], back.SubIfds[0]);
        AssertSameEntries(data.SubIfds[1], back.SubIfds[1]);
        Assert.True(back.Ifd1!.Find(ExifTags.JpegInterchangeFormat)!.TryGetUInt32s(out var thumbOffset));
        Assert.Equal(thumbnail, written.AsSpan((int)thumbOffset[0], thumbnail.Length).ToArray());
        Assert.False(back.IsIncomplete);
    }

    [Fact]
    public void KeepBase_keeps_absolute_note_offset()
    {
        byte[] note = CanonNote(NoteOffset, little: true);
        var (block, data, source) = NoteBlock(note, "Canon", little: true);
        using var _ = source;
        var grown = data;
        for (ushort i = 0; i < 40; i++)
        {
            grown = grown.With(ExifIfdKind.Ifd0, ExifEntry.Create((ushort)(0xD000 + i), 4, 1, [1, 2, 3, 4], littleEndian: true));
        }

        var warnings = new List<MetadataWarning>();
        var (written, outcome) = ExifLayout.Write(grown, ExifLayoutMode.KeepBase, source, warnings);

        Assert.Equal(MakerNoteOutcome.Kept, outcome);
        Assert.Empty(warnings);
        Assert.Equal(note, written.AsSpan(NoteOffset, note.Length).ToArray());
        uint ifd0Offset = BinaryPrimitives.ReadUInt32LittleEndian(written.AsSpan(4));
        Assert.True(ifd0Offset >= NoteOffset + note.Length, $"IFD0 at {ifd0Offset} overlaps or precedes the note.");
        using var output = ByteSource.FromMemory(written);
        var back = Read(output, written.Length);
        Assert.Equal(NoteOffset, back.MakerNote!.Offset);
        Assert.Equal(50, back.Ifd0.Entries.Count);
        AssertSameEntries(grown.ExifIfd!, back.ExifIfd!);
        Assert.NotEmpty(back.Origin!.Unreferenced);
        foreach (var (offset, length) in back.Origin.Unreferenced)
        {
            Assert.All(written.AsSpan((int)offset, (int)length).ToArray(), b => Assert.Equal(0, b));
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ChangeBase_shifts_ifd_note_and_leaves_others(bool little)
    {
        byte[] note = CanonNote(NoteOffset, little);
        var (_, data, source) = NoteBlock(note, "Canon", little);
        using (source)
        {
            var warnings = new List<MetadataWarning>();
            var (written, outcome) = ExifLayout.Write(data, ExifLayoutMode.ChangeBase, source, warnings);

            Assert.Equal(MakerNoteOutcome.Shifted, outcome);
            Assert.Empty(warnings);
            using var output = ByteSource.FromMemory(written);
            var back = Read(output, written.Length);
            long moved = back.MakerNote!.Offset;
            Assert.NotEqual(NoteOffset, moved);
            var shifted = back.MakerNote.Bytes.ToArray();
            uint valueOffset = U32Of(shifted, 2 + 8, little);
            Assert.Equal((uint)(moved + 30), valueOffset);
            Assert.Equal(note.AsSpan(30, 16).ToArray(), written.AsSpan((int)valueOffset, 16).ToArray());
            Assert.Equal(note.AsSpan(0, 10).ToArray(), shifted.AsSpan(0, 10).ToArray());
            Assert.Equal(note.AsSpan(14).ToArray(), shifted.AsSpan(14).ToArray());
        }

        byte[] garbage = [.. "not an IFD at all, just bytes"u8];
        var (_, other, otherSource) = NoteBlock(garbage, "Canon", little);
        using (otherSource)
        {
            var warnings = new List<MetadataWarning>();
            var (written, outcome) = ExifLayout.Write(other, ExifLayoutMode.ChangeBase, otherSource, warnings);

            Assert.Equal(MakerNoteOutcome.LeftOut, outcome);
            var warning = Assert.Single(warnings);
            Assert.Equal(MetadataWarningKind.Exif, warning.Kind);
            using var output = ByteSource.FromMemory(written);
            var back = Read(output, written.Length);
            Assert.Null(back.ExifIfd!.Find(ExifTags.MakerNote));
            Assert.Null(back.MakerNote);
            Assert.NotNull(back.ExifIfd.Find(ExifTags.DateTimeOriginal));
        }
    }

    [Fact]
    public void Self_relative_note_moves()
    {
        byte[] note = [.. "FUJIFILM"u8, 0x0C, 0, 0, 0, 0, 0, 0, 0, 1, 2, 3, 4];
        var (_, data, source) = NoteBlock(note, "FUJIFILM", little: true);
        using var _ = source;

        var (keep, keepOutcome) = ExifLayout.Write(data, ExifLayoutMode.KeepBase, source, []);
        var (change, changeOutcome) = ExifLayout.Write(data, ExifLayoutMode.ChangeBase, source, []);

        Assert.Equal(MakerNoteOutcome.Moved, keepOutcome);
        Assert.Equal(MakerNoteOutcome.Moved, changeOutcome);
        Assert.True(keep.Length < NoteOffset, $"A self-relative note was pinned: block of {keep.Length} bytes.");
        using var output = ByteSource.FromMemory(change);
        Assert.Equal(note, Read(output, change.Length).MakerNote!.Bytes.ToArray());
    }

    [Fact]
    public void Keeps_unreferenced_ranges_beside_absolute_note()
    {
        byte[] note = CanonNote(NoteOffset, little: false);
        byte[] hidden = [.. "data only the note knows"u8];
        const int hiddenAt = 700;
        var (block, data, source) = NoteBlock(note, "Canon", little: false, extra: (hiddenAt, hidden));
        using var _ = source;
        byte[] artist = block.AsSpan((int)data.Ifd0.Find(ExifTags.Artist)!.ValueOffset, 20).ToArray();
        var edited = data.Without(ExifIfdKind.Ifd0, ExifTags.Artist);

        var (written, outcome) = ExifLayout.Write(edited, ExifLayoutMode.KeepBase, source, []);
        var (changed, _) = ExifLayout.Write(edited, ExifLayoutMode.ChangeBase, source, []);

        Assert.Equal(MakerNoteOutcome.Kept, outcome);
        Assert.Equal(hidden, written.AsSpan(hiddenAt, hidden.Length).ToArray());
        Assert.Equal(note, written.AsSpan(NoteOffset, note.Length).ToArray());
        Assert.Equal(-1, written.AsSpan().IndexOf(artist));
        Assert.Equal(-1, changed.AsSpan().IndexOf(hidden));
    }

    [Fact]
    public void Deferred_values_stream_from_source()
    {
        var raw = new byte[2 * 1024 * 1024];
        new Random(7).NextBytes(raw);
        var ifd0 = new Ifd(Ascii(ExifTags.Make, "Test"), new Entry(ExifTags.OriginalRawFileData, 7, (uint)raw.Length, raw));
        byte[] block = Build(ifd0, little: true);
        byte[] file = [.. "Exif\0\0"u8, .. block];
        using var source = ByteSource.FromMemory(file);
        var data = ExifReader.Read(source, 6, block.Length, new MetadataReadOptions(), false, [], default)!;
        var edited = data.With(ExifIfdKind.Ifd0, ExifEntry.Create(ExifTags.Artist, 2, 6, [.. "Moved\0"u8]));
        Assert.True(edited.Ifd0.Find(ExifTags.OriginalRawFileData)!.IsDeferred);

        var (written, _) = ExifLayout.Write(edited, ExifLayoutMode.KeepBase, source, []);

        using var output = ByteSource.FromMemory(written);
        var back = Read(output, written.Length);
        var value = back.Ifd0.Find(ExifTags.OriginalRawFileData)!;
        Assert.NotEqual(data.Ifd0.Find(ExifTags.OriginalRawFileData)!.ValueOffset - 6, value.ValueOffset);
        Assert.Equal(raw, value.ReadValue(output));
        Assert.Throws<ArgumentNullException>(() => edited.ToBytes());
    }

    // A Canon-style note laid out as an IFD whose offsets count from the TIFF header: a SHORT[8] out of line right
    // after the table (note offset + 30) and an inline ASCII value.
    private static byte[] CanonNote(int noteOffset, bool little)
    {
        var note = new byte[46];
        U16(note, 0, 2, little);
        U16(note, 2, 0x0001, little);
        U16(note, 4, 3, little);
        U32(note, 6, 8, little);
        U32(note, 10, (uint)(noteOffset + 30), little);
        U16(note, 14, 0x0006, little);
        U16(note, 16, 2, little);
        U32(note, 18, 3, little);
        note[22] = (byte)'O';
        note[23] = (byte)'K';
        for (int i = 0; i < 16; i++)
        {
            note[30 + i] = (byte)(0xA0 + i);
        }

        return note;
    }

    // A block whose IFD0 holds ten entries, with the note in the Exif IFD placed at NoteOffset.
    private static (byte[] Block, ExifData Data, IByteSource Source) NoteBlock(
        byte[] note,
        string make,
        bool little,
        (int At, byte[] Bytes)? extra = null
    )
    {
        var exif = new Ifd(
            Ascii(ExifTags.DateTimeOriginal, "2026:12:11 10:00:00"),
            new Entry(ExifTags.MakerNote, 7, (uint)note.Length, Blob: note, At: NoteOffset)
        );
        var entries = new List<Entry>
        {
            Ascii(ExifTags.Make, make),
            Ascii(ExifTags.Model, "Model with a name"),
            Ascii(ExifTags.Artist, "An artist of note!!"),
        };
        for (ushort i = 0; i < 6; i++)
        {
            entries.Add(Long((ushort)(0xC100 + i), i));
        }

        entries.Add(Pointer(ExifTags.ExifIfd, exif));
        var ifd0 = new Ifd([.. entries]);
        byte[] block = Build(ifd0, little, extra);
        var source = ByteSource.FromMemory(block);
        var data = Read(source, block.Length);
        Assert.Equal(NoteOffset, data.MakerNote!.Offset);
        return (block, data, source);
    }

    private static ExifData Read(IByteSource source, long length)
    {
        var warnings = new List<MetadataWarning>();
        var data = ExifReader.Read(source, 0, length, new MetadataReadOptions(), false, warnings, default);
        Assert.Empty(warnings);
        return data!;
    }

    // Equal tags, types and counts in order; equal values except where the value is an offset into the block.
    private static void AssertSameEntries(ExifDirectory expected, ExifDirectory actual)
    {
        Assert.Equal(
            expected.Entries.Select(e => (e.Tag, e.Type, e.Count)),
            actual.Entries.Select(e => (e.Tag, e.Type, e.Count))
        );
        for (int i = 0; i < expected.Entries.Count; i++)
        {
            var e = expected.Entries[i];
            if (
                e.Tag
                is ExifTags.ExifIfd
                    or ExifTags.GpsIfd
                    or ExifTags.InteropIfd
                    or ExifTags.SubIfds
                    or ExifTags.JpegInterchangeFormat
            )
            {
                continue;
            }

            Assert.Equal(e.Value.ToArray(), actual.Entries[i].Value.ToArray());
        }
    }

    private static uint U32Of(byte[] bytes, int at, bool little) =>
        little
            ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(at))
            : BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(at));

    private static Entry Ascii(ushort tag, string text)
    {
        var bytes = Encoding.UTF8.GetBytes(text + "\0");
        return new Entry(tag, 2, (uint)bytes.Length, bytes);
    }

    private static Entry Long(ushort tag, uint value) => new(tag, 4, 1, Number: value);

    private static Entry Pointer(ushort tag, Ifd target) => new(tag, 4, 1, Pointers: [target]);

    // An entry's value is one of: Value (raw bytes in the block's order; numbers through Number), Pointers (LONG
    // offsets of other IFDs) or Blob (bytes placed out of line, the entry holding their offset; at At when given).
    private sealed record Entry(
        ushort Tag,
        ushort Type,
        uint Count,
        byte[]? Value = null,
        Ifd[]? Pointers = null,
        byte[]? Blob = null,
        uint? Number = null,
        int? At = null
    );

    private sealed class Ifd(params Entry[] entries)
    {
        public Entry[] Entries { get; } = entries;

        public Ifd? Next { get; init; }
    }

    // Lays out a classic TIFF block: header, then each IFD followed by its out-of-line values, in walk order; a blob
    // with At, and the extra bytes, go at their fixed offsets past that run.
    private static byte[] Build(Ifd ifd0, bool little, (int At, byte[] Bytes)? extra = null)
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
        int end = 0;
        foreach (var ifd in order)
        {
            offsets[ifd] = position;
            position += 2 + (12 * ifd.Entries.Length) + 4;
            foreach (var entry in ifd.Entries)
            {
                int size = OutOfLineSize(entry);
                if (entry.At is { } at)
                {
                    end = Math.Max(end, at + size);
                }
                else
                {
                    position += size + (size & 1);
                }
            }
        }

        if (extra is { } x)
        {
            end = Math.Max(end, x.At + x.Bytes.Length);
        }

        var bytes = new byte[Math.Max(position, end)];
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
                if (value.Length > 4)
                {
                    int target = entry.At ?? values;
                    Assert.True(entry.At is null || target >= position, "A fixed value overlaps the sequential run.");
                    value.CopyTo(bytes, target);
                    U32(bytes, field + 8, (uint)target, little);
                    if (entry.At is null)
                    {
                        values += value.Length + (value.Length & 1);
                    }
                }
                else
                {
                    value.CopyTo(bytes, field + 8);
                }
            }

            U32(bytes, at + 2 + (12 * ifd.Entries.Length), ifd.Next is null ? 0 : (uint)offsets[ifd.Next], little);
        }

        if (extra is { } e)
        {
            Assert.True(e.At >= position, "The extra bytes overlap the sequential run.");
            e.Bytes.CopyTo(bytes, e.At);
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

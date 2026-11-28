using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Tests.IO.Containers;

public sealed class TiffReaderTests
{
    private static readonly ContainerLimits Limits = new(8, 8, 1 << 20, 1 << 20);

    [Theory]
    [InlineData("Tiff", true, 42, 8, 0, 0, null)]
    [InlineData("Tiff", false, 42, 8, 0, 0, null)]
    [InlineData("Tiff", true, 43, 8, 0, 0, null)]
    [InlineData("Tiff", false, 43, 8, 0, 0, null)]
    [InlineData("Tiff", true, 42, 8, 0, 100, null)]
    [InlineData("Tiff", false, 43, 8, 0, 100, null)]
    [InlineData("Dcp", true, 0x4352, 8, 0, 0, null)]
    [InlineData("Dcp", false, 0x4352, 8, 0, 0, "missing the little-endian 'II' byte order mark at 0")]
    [InlineData("Dcp", false, 42, 8, 0, 0, "missing the little-endian 'II' byte order mark at 0")]
    [InlineData("Dcp", true, 42, 8, 0, 0, "magic 0x002A at 2 is not 0x4352")]
    [InlineData("Dcp", true, 43, 8, 0, 0, "magic 0x002B at 2 is not 0x4352")]
    [InlineData("Tiff", true, 43, 4, 0, 0, "offset size 4 at 4")]
    [InlineData("Tiff", false, 43, 8, 1, 0, "reserved field 1 at 6")]
    public void Headers_follow_the_rules(
        string rulesName,
        bool little,
        int magic,
        int offsetSize,
        int reserved,
        int baseOffset,
        string? error
    )
    {
        TiffHeaderRules rules = rulesName == "Dcp" ? TiffHeaderRules.Dcp : TiffHeaderRules.Tiff;
        bool big = magic == 43;
        var bytes = new Builder(little);
        bytes.Fill(baseOffset, 0x5A);
        bytes.Header((ushort)magic, big, (ushort)offsetSize, (ushort)reserved, big ? 16UL : 8UL);
        using IByteSource source = ByteSource.FromMemory(bytes.ToArray());

        if (error is not null)
        {
            var thrown = Assert.Throws<MalformedFileException>(() => TiffReader.Open(source, baseOffset, Limits, rules));
            Assert.Contains(error, thrown.Message, StringComparison.Ordinal);
            return;
        }

        TiffReader reader = TiffReader.Open(source, baseOffset, Limits, rules);
        Assert.Equal(little, reader.LittleEndian);
        Assert.Equal((ushort)magic, reader.Magic);
        Assert.Equal(big, reader.IsBigTiff);
        Assert.Equal(big ? 16 : 8, reader.FirstIfdOffset);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public void Ifd_entries_in_file_order(bool little, bool big)
    {
        int field = big ? 8 : 4;
        var bytes = new Builder(little);
        long ifd = bytes.Header(big ? (ushort)43 : (ushort)42, big, 8, 0, big ? 16UL : 8UL);
        bytes.Ifd(
            big,
            [
                (0x0110, 2, 4, Inline(little, field, "abc\0"u8)),
                (0x010F, 2, 10, Pointer(little, field, 200)),
                (0x010F, 3, 1, Inline(little, field, little ? [7, 0] : [0, 7])),
                (0x0123, 99, 1, Pointer(little, field, 5)),
            ],
            next: 0
        );
        using IByteSource source = ByteSource.FromMemory(bytes.ToArray());

        TiffIfd read = TiffReader.Open(source, 0, Limits, TiffHeaderRules.Tiff).ReadIfd(ifd);

        ushort[] tags = [.. read.Entries.Select(e => e.Tag)];
        ushort[] expectedTags = [0x0110, 0x010F, 0x010F, 0x0123];
        Assert.Equal(expectedTags, tags);
        bool[] inline = [.. read.Entries.Select(e => e.IsInline)];
        bool[] expectedInline = [true, false, true, false];
        Assert.Equal(expectedInline, inline);
        Assert.Equal(read.Entries[1], read.Find(0x010F));
        Assert.Null(read.Find(0x0111));
        Assert.False(read.Entries[3].HasKnownType);
        Assert.True(read.Entries[0].HasKnownType);
        Assert.Equal(10UL, read.Entries[1].Count);
        Assert.Equal(200UL, read.Entries[1].ValueOrOffset);
        Assert.Equal(ifd + (big ? 8 : 2), read.Entries[0].EntryOffset);
        Assert.Equal(ifd, read.Offset);
        Assert.Equal(0, read.NextOffset);
        Assert.False(read.NextOffsetMissing);
    }

    [Fact]
    public void Ifd_failures()
    {
        var bytes = new Builder(little: true);
        long ifd = bytes.Header(42, false, 8, 0, 8);
        bytes.Ifd(false, [.. Enumerable.Range(0, 11).Select(i => (0x0100 + i, 4, 100, Pointer(true, 4, 0xFFFFFF)))], next: 0);
        byte[] full = bytes.ToArray();
        using IByteSource source = ByteSource.FromMemory(full);
        TiffReader reader = TiffReader.Open(source, 0, Limits, TiffHeaderRules.Tiff);

        var inside = Assert.Throws<MalformedFileException>(() => reader.ReadIfd(4));
        Assert.Contains("IFD at 4", inside.Message, StringComparison.Ordinal);
        Assert.Contains("8-byte header", inside.Message, StringComparison.Ordinal);

        TiffIfd eleven = reader.ReadIfd(ifd);
        Assert.Equal(11, eleven.Entries.Count);

        var capped = Assert.Throws<ImageLimitExceededException>(() =>
            TiffReader.Open(source, 0, Limits with { MaxEntries = 10 }, TiffHeaderRules.Tiff).ReadIfd(ifd)
        );
        Assert.Contains("IFD at 8", capped.Message, StringComparison.Ordinal);
        Assert.Contains("declares 11 entries, over the MaxEntries cap of 10", capped.Message, StringComparison.Ordinal);

        using IByteSource cut = ByteSource.FromMemory(full.AsMemory(0, full.Length - 20));
        var past = Assert.Throws<MalformedFileException>(() =>
            TiffReader.Open(cut, 0, Limits, TiffHeaderRules.Tiff).ReadIfd(ifd)
        );
        Assert.Contains("IFD at 8", past.Message, StringComparison.Ordinal);
        Assert.Contains("declares 11 entries", past.Message, StringComparison.Ordinal);
        Assert.Contains("available", past.Message, StringComparison.Ordinal);

        using IByteSource noNext = ByteSource.FromMemory(full.AsMemory(0, full.Length - 4));
        TiffIfd ended = TiffReader.Open(noNext, 0, Limits, TiffHeaderRules.Tiff).ReadIfd(ifd);
        Assert.Equal(11, ended.Entries.Count);
        Assert.Equal(0, ended.NextOffset);
        Assert.True(ended.NextOffsetMissing);

        using var cancellation = new CancellationTokenSource();
        TiffReader cancellable = TiffReader.Open(source, 0, Limits, TiffHeaderRules.Tiff, cancellation.Token);
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => cancellable.ReadIfd(ifd));
    }

    private static byte[] Inline(bool little, int field, ReadOnlySpan<byte> value)
    {
        var bytes = new byte[field];
        value.CopyTo(bytes);
        return bytes;
    }

    private static byte[] Pointer(bool little, int field, ulong offset)
    {
        var bytes = new byte[field];
        if (field == 8)
        {
            if (little)
                BinaryPrimitives.WriteUInt64LittleEndian(bytes, offset);
            else
                BinaryPrimitives.WriteUInt64BigEndian(bytes, offset);
        }
        else if (little)
            BinaryPrimitives.WriteUInt32LittleEndian(bytes, (uint)offset);
        else
            BinaryPrimitives.WriteUInt32BigEndian(bytes, (uint)offset);
        return bytes;
    }

    private sealed class Builder(bool little)
    {
        private readonly List<byte> _bytes = [];
        private int _base;

        public void Fill(int count, byte value)
        {
            _bytes.AddRange(Enumerable.Repeat(value, count));
            _base = count;
        }

        // Returns the first IFD's offset relative to the header.
        public long Header(ushort magic, bool big, ushort offsetSize, ushort reserved, ulong firstIfd)
        {
            _bytes.AddRange(little ? "II"u8.ToArray() : "MM"u8.ToArray());
            U16(magic);
            if (big)
            {
                U16(offsetSize);
                U16(reserved);
                U64(firstIfd);
            }
            else
            {
                U32((uint)firstIfd);
            }

            return (long)firstIfd;
        }

        public void Ifd(bool big, (int Tag, int Type, ulong Count, byte[] Field)[] entries, ulong next)
        {
            if (big)
                U64((ulong)entries.Length);
            else
                U16((ushort)entries.Length);
            foreach ((int tag, int type, ulong count, byte[] field) in entries)
            {
                U16((ushort)tag);
                U16((ushort)type);
                if (big)
                    U64(count);
                else
                    U32((uint)count);
                _bytes.AddRange(field);
            }

            if (big)
                U64(next);
            else
                U32((uint)next);
        }

        public byte[] ToArray() => [.. _bytes];

        public int Base => _base;

        private void U16(ushort value) => Add(2, value);

        private void U32(uint value) => Add(4, value);

        private void U64(ulong value) => Add(8, value);

        private void Add(int size, ulong value)
        {
            for (int i = 0; i < size; i++)
            {
                int shift = 8 * (little ? i : size - 1 - i);
                _bytes.Add((byte)(value >> shift));
            }
        }
    }
}

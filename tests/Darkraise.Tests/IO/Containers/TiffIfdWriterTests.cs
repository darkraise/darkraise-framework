using System.Buffers.Binary;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Tests.IO.Containers;

public sealed class TiffIfdWriterTests
{
    private static readonly ContainerLimits Limits = new(8, 8, 1 << 20, 1 << 20);

    private static readonly byte[] Note = [.. Enumerable.Range(0, 20).Select(i => (byte)(i * 7))];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Writer_output_reads_back(bool little)
    {
        var writer = new TiffIfdWriter(little);
        TiffIfdBuilder ifd0 = writer.AddIfd();
        ifd0.Add(0x0115, 3, [3]);
        ifd0.Add(0x0100, 4, [640]);
        ifd0.AddRationals(0x011A, 5, [(72, 1)]);
        ifd0.AddAscii(0x010F, "Darkraise");
        ifd0.AddBytes(0x927C, 7, Note);
        TiffIfdBuilder exif = ifd0.AddSubIfd(34665);
        exif.AddBytes(0x9000, 7, "0232"u8);
        TiffIfdBuilder gps = exif.AddSubIfd(34853);
        gps.Add(0x0000, 1, [2, 3, 0, 0]);
        TiffIfdBuilder ifd1 = writer.AddIfd();
        ifd1.Add(0x0103, 3, [6]);

        TiffLayout layout = writer.Layout(8);
        var bytes = new byte[layout.TotalSize + 16];
        bytes.AsSpan().Fill(0xEE);
        writer.WriteTo(bytes, withHeader: true);
        Assert.All(bytes[(int)layout.TotalSize..], b => Assert.Equal(0xEE, b));
        Array.Resize(ref bytes, (int)layout.TotalSize);
        Assert.Equal(little ? "II*\0"u8.ToArray() : "MM\0*"u8.ToArray(), bytes[..4]);

        using IByteSource source = ByteSource.FromMemory(bytes);
        TiffReader reader = TiffReader.Open(source, 0, Limits, TiffHeaderRules.Tiff);
        IReadOnlyList<TiffIfd> chain = reader.ReadChain();
        Assert.Equal(2, chain.Count);
        Assert.Equal(4, layout.IfdOffsets.Count);
        Assert.Equal(layout.IfdOffsets[0], chain[0].Offset);
        Assert.Equal(layout.IfdOffsets[3], chain[1].Offset);

        TiffIfd read0 = chain[0];
        ushort[] tags = [.. read0.Entries.Select(e => e.Tag)];
        ushort[] sorted = [0x0100, 0x010F, 0x0115, 0x011A, 34665, 0x927C];
        Assert.Equal(sorted, tags);
        Assert.Equal(new ulong[] { 640 }, reader.ReadUInt64s(read0.Find(0x0100)!.Value));
        Assert.Equal(new ulong[] { 3 }, reader.ReadUInt64s(read0.Find(0x0115)!.Value));
        Assert.Equal("Darkraise", reader.ReadAscii(read0.Find(0x010F)!.Value));
        Assert.Equal(new (long, long)[] { (72, 1) }, reader.ReadRationals(read0.Find(0x011A)!.Value));
        Assert.Equal(Note, reader.ReadBytes(read0.Find(0x927C)!.Value));

        TiffIfd readExif = Assert.Single(reader.ReadSubIfds(read0.Find(34665)!.Value));
        Assert.Equal(layout.IfdOffsets[1], readExif.Offset);
        Assert.Equal("0232"u8.ToArray(), reader.ReadBytes(readExif.Find(0x9000)!.Value));
        TiffIfd readGps = Assert.Single(reader.ReadSubIfds(readExif.Find(34853)!.Value));
        Assert.Equal(layout.IfdOffsets[2], readGps.Offset);
        Assert.Equal(new byte[] { 2, 3, 0, 0 }, reader.ReadBytes(readGps.Find(0x0000)!.Value));
        Assert.Equal(new ulong[] { 6 }, reader.ReadUInt64s(chain[1].Find(0x0103)!.Value));

        TiffIfd[] all = [read0, readExif, readGps, chain[1]];
        long[] nextValues = [layout.IfdOffsets[3], 0, 0, 0];
        long end = 0;
        for (int i = 0; i < all.Length; i++)
        {
            long nextField = all[i].Offset + 2 + (12 * all[i].Entries.Count);
            Assert.Equal(nextField, layout.NextFieldOffsets[i]);
            Assert.Equal(nextValues[i], Read32(bytes, nextField, little));
            Assert.Equal(nextValues[i], all[i].NextOffset);
            end = Math.Max(end, nextField + 4);
            foreach (TiffEntry entry in all[i].Entries)
            {
                ulong size =
                    entry.Count
                    * (ulong)(
                        entry.Type is 3 ? 2
                        : entry.Type is 4 ? 4
                        : entry.Type is 5 ? 8
                        : 1
                    );
                Assert.Equal(size <= 4, entry.IsInline);
                if (entry.IsInline)
                {
                    Assert.False(layout.ValueOffsets.ContainsKey((i, entry.Tag)));
                    continue;
                }

                long at = layout.ValueOffsets[(i, entry.Tag)];
                Assert.Equal((ulong)at, entry.ValueOrOffset);
                Assert.Equal(0, at % 2);
                Assert.Equal(reader.ReadBytes(entry), bytes[(int)at..(int)(at + (long)size)]);
                end = Math.Max(end, at + (long)size);
            }
        }

        Assert.Equal(end, layout.TotalSize);
    }

    [Fact]
    public void Pins_and_patching()
    {
        byte[] note = [.. Enumerable.Range(0, 40).Select(i => (byte)(i + 1))];
        var pinned = new TiffIfdWriter(littleEndian: true);
        TiffIfdBuilder small = pinned.AddIfd();
        small.Add(0x0100, 4, [16]);
        small.AddBytes(0x927C, 7, note);
        small.Pin(0x927C, 301);
        TiffLayout smallLayout = pinned.Layout(8);
        Assert.Equal(301, smallLayout.ValueOffsets[(0, 0x927C)]);
        Assert.Equal(8, smallLayout.IfdOffsets[0]);
        byte[] smallBytes = Write(pinned, smallLayout);
        Assert.Equal(note, smallBytes[301..341]);
        TiffReader smallReader = Read(smallBytes);
        TiffEntry smallNote = smallReader.ReadChain()[0].Find(0x927C)!.Value;
        Assert.Equal(301UL, smallNote.ValueOrOffset);
        Assert.Equal(note, smallReader.ReadBytes(smallNote));

        var grown = new TiffIfdWriter(littleEndian: false);
        TiffIfdBuilder large = grown.AddIfd();
        for (int i = 0; i < 30; i++)
            large.Add((ushort)(0x1000 + i), 3, [(ulong)i]);
        large.AddBytes(0x927C, 7, note);
        large.Pin(0x927C, 301);
        TiffLayout grownLayout = grown.Layout(8);
        Assert.True(grownLayout.IfdOffsets[0] >= 341, $"IFD0 at {grownLayout.IfdOffsets[0]}");
        TiffReader grownReader = Read(Write(grown, grownLayout));
        TiffIfd grownIfd = Assert.Single(grownReader.ReadChain());
        Assert.Equal(31, grownIfd.Entries.Count);
        Assert.Equal(note, grownReader.ReadBytes(grownIfd.Find(0x927C)!.Value));
        Assert.Equal(new ulong[] { 29 }, grownReader.ReadUInt64s(grownIfd.Find(0x101D)!.Value));

        Assert.Throws<InvalidOperationException>(() => PinnedAt(4).Layout(8));
        Assert.Throws<InvalidOperationException>(() => PinnedAt(50).Layout(100));
        TiffIfdWriter twoPins = PinnedAt(301);
        TiffIfdBuilder second = twoPins.AddIfd();
        second.AddBytes(0x927C, 7, note);
        second.Pin(0x927C, 320);
        Assert.Throws<InvalidOperationException>(() => twoPins.Layout(8));
        TiffIfdWriter far = PinnedAt(4_294_967_280);
        Assert.Throws<InvalidOperationException>(() => far.Layout(8));

        var strips = new TiffIfdWriter(littleEndian: true);
        TiffIfdBuilder image = strips.AddIfd();
        image.Add(273, 4, [0, 0]);
        image.AddAscii(0x010F, "x");
        TiffLayout stripLayout = strips.Layout(8);
        strips.SetValues(273, [1000, 2000]);
        TiffReader stripReader = Read(Write(strips, stripLayout));
        Assert.Equal(new ulong[] { 1000, 2000 }, stripReader.ReadUInt64s(stripReader.ReadChain()[0].Find(273)!.Value));
        image.SetValues(273, [3000, 4000]);
        TiffReader patched = Read(Write(strips, stripLayout));
        Assert.Equal(new ulong[] { 3000, 4000 }, patched.ReadUInt64s(patched.ReadChain()[0].Find(273)!.Value));
        Assert.Throws<InvalidOperationException>(() => strips.SetValues(273, [1, 2, 3]));
        Assert.Throws<InvalidOperationException>(() => image.SetValues(0x010F, [1]));
        Assert.Throws<InvalidOperationException>(() => strips.SetValues(0x0111, [1]));

        Assert.Throws<ArgumentException>(() => image.Add(273, 4, [1]));
        Assert.Throws<ArgumentException>(() => image.AddAscii(0x010F, "y"));
        Assert.Throws<ArgumentException>(() => image.Add(0x0101, 3, [70_000]));
        Assert.Throws<ArgumentException>(() => image.Add(0x0102, 1, [256]));
        Assert.Throws<ArgumentException>(() => image.AddRationals(0x011A, 5, [(-1, 1)]));
        Assert.Throws<ArgumentException>(() => image.AddBytes(0x0140, 3, [1, 2, 3]));
        Assert.Throws<ArgumentException>(() => image.AddAscii(0x0131, "café"));

        TiffIfdWriter PinnedAt(long offset)
        {
            var writer = new TiffIfdWriter(littleEndian: true);
            TiffIfdBuilder ifd = writer.AddIfd();
            ifd.AddBytes(0x927C, 7, note);
            ifd.Pin(0x927C, offset);
            return writer;
        }
    }

    private static byte[] Write(TiffIfdWriter writer, TiffLayout layout)
    {
        var bytes = new byte[layout.TotalSize];
        writer.WriteTo(bytes, withHeader: true);
        return bytes;
    }

    private static TiffReader Read(byte[] bytes) =>
        TiffReader.Open(ByteSource.FromMemory(bytes), 0, Limits, TiffHeaderRules.Tiff);

    private static long Read32(byte[] bytes, long offset, bool little) =>
        little
            ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan((int)offset))
            : BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan((int)offset));
}

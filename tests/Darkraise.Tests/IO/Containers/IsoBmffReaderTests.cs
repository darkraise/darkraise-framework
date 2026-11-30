using System.Buffers.Binary;
using System.Text;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.IO.Containers;
using Xunit;

namespace Darkraise.Tests.IO.Containers;

public sealed class IsoBmffReaderTests
{
    private static readonly ContainerLimits Limits = new(4, 8, 1 << 20, 1 << 20);

    private static readonly Guid UserType = Guid.Parse("01234567-89ab-cdef-0123-456789abcdef");

    [Fact]
    public void Box_headers()
    {
        byte[] ftyp = Box("ftyp", Bytes(8));
        byte[] hdlr = Box("hdlr", Bytes(6));
        byte[] pitm = Box("pitm", Bytes(2));
        byte[] meta = Box("meta", [1, 0, 0, 5], hdlr, pitm);
        byte[] tkhd = Box("tkhd", Bytes(4));
        byte[] trak = Box("trak", tkhd);
        byte[] moov = Box("moov", trak);
        byte[] mdat = Large("mdat", Bytes(5));
        byte[] uuid = Box("uuid", UserType.ToByteArray(bigEndian: true), Bytes(3));
        byte[] free = Zero("free", Bytes(7));
        byte[] file = [.. ftyp, .. meta, .. moov, .. mdat, .. uuid, .. free];

        long at = 0;
        var expected = new List<(string, long, long, long, Guid?)>();
        foreach (
            (string type, byte[] box, long header, Guid? user) in new (string, byte[], long, Guid?)[]
            {
                ("ftyp", ftyp, 8, null),
                ("meta", meta, 8, null),
                ("moov", moov, 8, null),
                ("mdat", mdat, 16, null),
                ("uuid", uuid, 24, UserType),
                ("free", free, 8, null),
            }
        )
        {
            expected.Add((type, at, header, box.Length, user));
            at += box.Length;
        }

        IByteSource source = ByteSource.FromMemory(file);
        IsoBmffReader reader = IsoBmffReader.Open(source, Limits);
        IReadOnlyList<IsoBox> top = reader.TopLevel();
        Assert.Equal(expected, Shapes(top));
        foreach (IsoBox box in top)
        {
            Assert.Equal(box.Offset + box.HeaderSize, box.PayloadOffset);
            Assert.Equal(box.Size - box.HeaderSize, box.PayloadSize);
        }

        Assert.Equal(Bytes(8), reader.ReadPayload(top[0]));
        Assert.Equal(Bytes(5), reader.ReadPayload(top[3]));
        Assert.Equal(Bytes(3), reader.ReadPayload(top[4]));
        Assert.Equal(Bytes(7), reader.ReadPayload(top[5]));

        Assert.Equal(((byte)1, 5u), reader.ReadFullBoxHeader(top[1]));
        long metaAt = top[1].Offset;
        Assert.Equal(
            new (string, long, long, long, Guid?)[]
            {
                ("hdlr", metaAt + 12, 8, hdlr.Length, null),
                ("pitm", metaAt + 12 + hdlr.Length, 8, pitm.Length, null),
            },
            Shapes(reader.Children(top[1], skipPayloadBytes: 4))
        );

        IsoBox trakBox = Assert.Single(reader.Children(top[2]));
        Assert.Equal(
            ("trak", top[2].Offset + 8, 8L, (long)trak.Length),
            (trakBox.TypeName, trakBox.Offset, trakBox.HeaderSize, trakBox.Size)
        );
        IsoBox tkhdBox = Assert.Single(reader.Children(trakBox));
        Assert.Equal("tkhd", tkhdBox.TypeName);
        Assert.Equal(Bytes(4), reader.ReadPayload(tkhdBox));
        Assert.Empty(reader.Children(top[0], skipPayloadBytes: 8));
        Assert.Same(source, reader.Source);
    }

    [Fact]
    public void Box_failures()
    {
        byte[] small = Box("free", Bytes(4));
        BinaryPrimitives.WriteUInt32BigEndian(small, 4);
        AssertMalformed(() => Open(small).TopLevel(), "box 'free'", "at 0", "declares 4 bytes");

        byte[] largeSmall = Large("mdat", Bytes(4));
        BinaryPrimitives.WriteUInt64BigEndian(largeSmall.AsSpan(8), 12);
        AssertMalformed(() => Open(largeSmall).TopLevel(), "box 'mdat'", "at 0", "declares 12 bytes");

        byte[] ftyp = Box("ftyp", Bytes(4));
        byte[] overrun = [.. ftyp, .. Box("moov", Bytes(12))];
        BinaryPrimitives.WriteUInt32BigEndian(overrun.AsSpan(ftyp.Length), 100);
        AssertMalformed(() => Open(overrun).TopLevel(), "box 'moov'", $"at {ftyp.Length}", "declares 100 bytes, 20 available");

        byte[] cut = [.. ftyp, 0, 0, 0, 9, 1];
        AssertMalformed(() => Open(cut).TopLevel(), $"at {ftyp.Length}", "declares 8 bytes, 5 available");

        byte[] child = Box("trak", Bytes(4));
        BinaryPrimitives.WriteUInt32BigEndian(child, 40);
        IsoBmffReader parentOverrun = Open([.. Box("moov", child), .. Box("free", Bytes(64))]);
        IsoBox moov = parentOverrun.TopLevel()[0];
        AssertMalformed(() => parentOverrun.Children(moov), "box 'trak'", "at 8", "declares 40 bytes, 12 available");

        IsoBmffReader zeroInside = Open(Box("moov", Zero("trak", Bytes(4)), Box("udta", Bytes(2))));
        AssertMalformed(() => zeroInside.Children(zeroInside.TopLevel()[0]), "box 'trak'", "at 8");

        IsoBmffReader fullTooShort = Open(Box("meta", [1, 0]));
        AssertMalformed(() => fullTooShort.ReadFullBoxHeader(fullTooShort.TopLevel()[0]), "box 'meta'", "at 0");
        AssertMalformed(() => fullTooShort.Children(fullTooShort.TopLevel()[0], skipPayloadBytes: 4), "box 'meta'", "at 0");

        byte[] nested = Box("dddd", Bytes(2));
        foreach (string type in new[] { "cccc", "bbbb", "aaaa" })
            nested = Box(type, nested);
        IsoBmffReader deep = Open(nested, Limits with { MaxNestingDepth = 2 });
        IsoBox level1 = Assert.Single(deep.Children(deep.TopLevel()[0]));
        IsoBox level2 = Assert.Single(deep.Children(level1));
        var nesting = Assert.Throws<ImageLimitExceededException>(() => deep.Children(level2));
        Assert.Contains("box 'cccc'", nesting.Message, StringComparison.Ordinal);
        Assert.Contains("over the MaxNestingDepth cap of 2", nesting.Message, StringComparison.Ordinal);

        IsoBmffReader capped = Open(Box("ftyp", Bytes(16)), Limits with { MaxValueBytes = 8 });
        var value = Assert.Throws<ImageLimitExceededException>(() => capped.ReadPayload(capped.TopLevel()[0]));
        Assert.Contains("box 'ftyp' at 0", value.Message, StringComparison.Ordinal);
        Assert.Contains("over the MaxValueBytes cap of 8", value.Message, StringComparison.Ordinal);

        byte[] three = [.. Box("free", Bytes(1)), .. Box("free", Bytes(1)), .. Box("skip", Bytes(1))];
        Assert.Equal(3, Open(three, Limits with { MaxEntries = 3 }).TopLevel().Count);
        IsoBmffReader counted = Open(three, Limits with { MaxEntries = 2 });
        var entries = Assert.Throws<ImageLimitExceededException>(() => counted.TopLevel());
        Assert.Contains("box 'skip' at 18", entries.Message, StringComparison.Ordinal);
        Assert.Contains("over the MaxEntries cap of 2", entries.Message, StringComparison.Ordinal);

        using var cancellation = new CancellationTokenSource();
        IsoBmffReader cancellable = IsoBmffReader.Open(ByteSource.FromMemory(three), Limits, cancellation.Token);
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => cancellable.TopLevel());
    }

    private static void AssertMalformed(Action read, params string[] fragments)
    {
        var thrown = Assert.Throws<MalformedFileException>(read);
        foreach (string fragment in fragments)
            Assert.Contains(fragment, thrown.Message, StringComparison.Ordinal);
    }

    private static IsoBmffReader Open(byte[] file, ContainerLimits? limits = null) =>
        IsoBmffReader.Open(ByteSource.FromMemory(file), limits ?? Limits);

    private static List<(string, long, long, long, Guid?)> Shapes(IEnumerable<IsoBox> boxes) =>
        [.. boxes.Select(b => (b.TypeName, b.Offset, b.HeaderSize, b.Size, b.UserType))];

    private static byte[] Bytes(int count) => [.. Enumerable.Range(0, count).Select(i => (byte)(i + 1))];

    private static byte[] Box(string type, params byte[][] parts)
    {
        byte[] payload = [.. parts.SelectMany(p => p)];
        var box = new byte[8 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, (uint)box.Length);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        payload.CopyTo(box, 8);
        return box;
    }

    private static byte[] Large(string type, byte[] payload)
    {
        var box = new byte[16 + payload.Length];
        BinaryPrimitives.WriteUInt32BigEndian(box, 1);
        Encoding.ASCII.GetBytes(type).CopyTo(box, 4);
        BinaryPrimitives.WriteUInt64BigEndian(box.AsSpan(8), (ulong)box.Length);
        payload.CopyTo(box, 16);
        return box;
    }

    private static byte[] Zero(string type, byte[] payload)
    {
        byte[] box = Box(type, payload);
        BinaryPrimitives.WriteUInt32BigEndian(box, 0);
        return box;
    }
}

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
                (0x0110, 2, 4, Inline(field, "abc\0"u8)),
                (0x010F, 2, 10, Pointer(little, field, 200)),
                (0x010F, 3, 1, Inline(field, little ? [7, 0] : [0, 7])),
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
        bytes.Ifd(false, [.. Enumerable.Range(0, 11).Select(i => (0x0100 + i, 4, 100UL, Pointer(true, 4, 0xFFFFFF)))], next: 0);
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

    public static TheoryData<int, bool, bool, bool> TypedCases()
    {
        var data = new TheoryData<int, bool, bool, bool>();
        foreach (int type in TypeCases.Keys)
        foreach (bool little in new[] { true, false })
        foreach (bool big in new[] { false, true })
        foreach (bool inline in new[] { true, false })
        {
            if (!inline || TypeCases[type].Size <= (big ? 8 : 4))
                data.Add(type, little, big, inline);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(TypedCases))]
    public void Typed_reads_convert_per_type(int type, bool little, bool big, bool inline)
    {
        TypeCase c = TypeCases[type];
        int field = big ? 8 : 4;
        int count = (field / c.Size) + (inline ? 0 : 1);
        byte[] stored = [.. c.Stored.Take(count).SelectMany(e => FileOrder(e, type, little))];
        const int baseOffset = 3;
        var bytes = new Builder(little);
        bytes.Fill(baseOffset, 0x5A);
        long ifd = bytes.Header(big ? (ushort)43 : (ushort)42, big, 8, 0, big ? 16UL : 8UL);
        long valueAt = ifd + (big ? 8 + 20 + 8 : 2 + 12 + 4);
        bytes.Ifd(
            big,
            [(0x0111, type, (ulong)count, inline ? Inline(field, stored) : Pointer(little, field, (ulong)valueAt))],
            next: 0
        );
        if (!inline)
            bytes.Bytes(stored);
        using IByteSource source = ByteSource.FromMemory(bytes.ToArray());
        TiffReader reader = TiffReader.Open(source, baseOffset, Limits, TiffHeaderRules.Tiff);
        TiffEntry entry = reader.ReadIfd(ifd).Entries[0];
        Assert.Equal(inline, entry.IsInline);

        Check(c.Unsigned, () => reader.ReadUInt64s(entry), nameof(TiffReader.ReadUInt64s));
        Check(c.Signed, () => reader.ReadInt64s(entry), nameof(TiffReader.ReadInt64s));
        Check(c.Rationals, () => reader.ReadRationals(entry), nameof(TiffReader.ReadRationals));
        Check(c.Doubles, () => reader.ReadDoubles(entry), nameof(TiffReader.ReadDoubles));
        Assert.Equal(stored, reader.ReadBytes(entry));
        if (type == 2)
            Assert.Equal("abc", reader.ReadAscii(entry));
        else
            Check<char>(null, () => reader.ReadAscii(entry), nameof(TiffReader.ReadAscii));

        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            if (c.Unsigned is not null)
            {
                Assert.Equal(c.Unsigned.Take(count), reader.ReadUInt64s(entry));
                Assert.Equal(new[] { 8L * count }, requested);
                requested.Clear();
            }

            var unsigned = new ulong[count];
            var signed = new long[count];
            var rationals = new (long, long)[count];
            var doubles = new double[count];
            var raw = new byte[stored.Length];
            requested.Clear();
            if (c.Unsigned is not null)
            {
                Assert.Equal(count, reader.ReadUInt64s(entry, unsigned));
                Assert.Equal(c.Unsigned.Take(count), unsigned);
            }
            if (c.Signed is not null)
            {
                Assert.Equal(count, reader.ReadInt64s(entry, signed));
                Assert.Equal(c.Signed.Take(count), signed);
            }
            if (c.Rationals is not null)
            {
                Assert.Equal(count, reader.ReadRationals(entry, rationals));
                Assert.Equal(c.Rationals.Take(count), rationals);
            }
            if (c.Doubles is not null)
            {
                Assert.Equal(count, reader.ReadDoubles(entry, doubles));
                Assert.Equal(c.Doubles.Take(count), doubles);
            }
            Assert.Equal(stored.Length, reader.ReadBytes(entry, raw));
            Assert.Equal(stored, raw);
            Assert.Empty(requested);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        void Check<T>(IEnumerable<T>? expected, Func<object> read, string name)
        {
            if (expected is not null)
            {
                Assert.Equal(expected.Take(count), (IEnumerable<T>)read());
                return;
            }

            var thrown = Assert.Throws<MalformedFileException>(read);
            Assert.Contains("tag 0x0111", thrown.Message, StringComparison.Ordinal);
            Assert.Contains($"type {type}", thrown.Message, StringComparison.Ordinal);
            Assert.Contains(name, thrown.Message, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Value_failures()
    {
        var bytes = new Builder(little: true);
        long ifd = bytes.Header(42, false, 8, 0, 8);
        bytes.Ifd(false, [(0x0100, 3, 1, Inline(4, [7, 0])), (0x0111, 4, 4, Pointer(true, 4, 4000))], next: 0);
        byte[] short300 = bytes.ToArray();
        Array.Resize(ref short300, 300);
        using IByteSource source = ByteSource.FromMemory(short300);
        TiffReader reader = TiffReader.Open(source, 0, Limits, TiffHeaderRules.Tiff);
        TiffIfd read = reader.ReadIfd(ifd);
        TiffEntry far = read.Find(0x0111)!.Value;

        var range = Assert.Throws<MalformedFileException>(() => read.ValidateValueRanges());
        Assert.Equal("tag 0x0111 points at 4000+16, past its 300-byte input", range.Message);

        foreach (Action readPast in new Action[] { () => reader.ReadUInt64s(far), () => reader.ReadUInt64s(far, new ulong[4]) })
        {
            var past = Assert.Throws<MalformedFileException>(readPast);
            Assert.Contains("tag 0x0111", past.Message, StringComparison.Ordinal);
            Assert.Contains("at 4000", past.Message, StringComparison.Ordinal);
            Assert.Contains("declares 16 bytes", past.Message, StringComparison.Ordinal);
            Assert.Contains("available", past.Message, StringComparison.Ordinal);
        }

        var wide = new Builder(little: false);
        long wideIfd = wide.Header(42, false, 8, 0, 8);
        wide.Ifd(false, [(0x0111, 1, 200, Pointer(false, 4, 26))], next: 0);
        wide.Bytes([.. Enumerable.Range(0, 200).Select(i => (byte)i)]);
        using IByteSource wideSource = ByteSource.FromMemory(wide.ToArray());
        ContainerLimits small = Limits with { MaxValueBytes = 1000, MaxTotalBytes = 1000 };
        TiffReader widening = TiffReader.Open(wideSource, 0, small, TiffHeaderRules.Tiff);
        TiffIfd wideRead = widening.ReadIfd(wideIfd);
        wideRead.ValidateValueRanges();
        TiffEntry values = wideRead.Entries[0];

        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            var capped = Assert.Throws<ImageLimitExceededException>(() => widening.ReadUInt64s(values));
            Assert.Contains("tag 0x0111", capped.Message, StringComparison.Ordinal);
            Assert.Contains("over the MaxValueBytes cap of 1000", capped.Message, StringComparison.Ordinal);
            Assert.Throws<ImageLimitExceededException>(() => widening.ReadDoubles(values));
            Assert.Empty(requested);

            for (int i = 0; i < 4; i++)
                Assert.Equal(200, widening.ReadBytes(values).Length);
            var total = Assert.Throws<ImageLimitExceededException>(() => widening.ReadBytes(values));
            Assert.Contains("MaxTotalBytes", total.Message, StringComparison.Ordinal);
            Assert.Equal(new[] { 200L, 200L, 200L, 200L }, requested);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        var span = new ulong[200];
        Assert.Equal(200, widening.ReadUInt64s(values, span));
        Assert.Equal(199UL, span[199]);

        using var cancellation = new CancellationTokenSource();
        TiffReader cancellable = TiffReader.Open(wideSource, 0, Limits, TiffHeaderRules.Tiff, cancellation.Token);
        TiffEntry cancelEntry = cancellable.ReadIfd(wideIfd).Entries[0];
        cancellation.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => cancellable.ReadBytes(cancelEntry));
    }

    [Fact]
    public void Chains_and_sub_ifds()
    {
        var bytes = new Builder(little: true);
        bytes.Header(42, false, 8, 0, 8);
        bytes.Ifd(
            false,
            [
                (330, 4, 2, Pointer(true, 4, 62)),
                (34665, 4, 1, Pointer(true, 4, 94)),
                (34853, 13, 1, Pointer(true, 4, 112)),
                (50000, 4, 1, Pointer(true, 4, 118)),
            ],
            next: 70
        );
        Assert.Equal(62, bytes.Position);
        bytes.Bytes([82, 0, 0, 0, 88, 0, 0, 0]);
        bytes.Ifd(false, [], next: 76);
        bytes.Ifd(false, [], next: 0);
        bytes.Ifd(false, [], next: 0);
        bytes.Ifd(false, [], next: 0);
        Assert.Equal(94, bytes.Position);
        bytes.Ifd(false, [(40965, 4, 1, Pointer(true, 4, 124))], next: 0);
        bytes.Ifd(false, [], next: 0);
        bytes.Ifd(false, [], next: 0);
        Assert.Equal(124, bytes.Position);
        bytes.Ifd(false, [(330, 4, 1, Pointer(true, 4, 82)), (0x0110, 2, 4, Inline(4, "abc\0"u8))], next: 0);
        using IByteSource source = ByteSource.FromMemory(bytes.ToArray());
        TiffReader reader = TiffReader.Open(source, 0, Limits, TiffHeaderRules.Tiff);

        IReadOnlyList<TiffIfd> chain = reader.ReadChain();
        Assert.Equal(new long[] { 8, 70, 76 }, chain.Select(i => i.Offset));
        Assert.False(reader.LoopDetected);
        TiffIfd ifd0 = chain[0];
        Assert.Equal(new long[] { 82, 88 }, Offsets(reader.ReadSubIfds(ifd0.Find(330)!.Value)));
        IReadOnlyList<TiffIfd> exif = reader.ReadSubIfds(ifd0.Find(34665)!.Value);
        Assert.Equal(new long[] { 94 }, Offsets(exif));
        Assert.Equal(new long[] { 112 }, Offsets(reader.ReadSubIfds(ifd0.Find(34853)!.Value)));
        Assert.Equal(new long[] { 118 }, Offsets(reader.ReadSubIfds(ifd0.Find(50000)!.Value)));
        IReadOnlyList<TiffIfd> interop = reader.ReadSubIfds(exif[0].Find(40965)!.Value);
        Assert.Equal(new long[] { 124 }, Offsets(interop));
        Assert.Empty(reader.ReadSubIfds(interop[0].Find(330)!.Value));
        var ascii = Assert.Throws<MalformedFileException>(() => reader.ReadSubIfds(interop[0].Find(0x0110)!.Value));
        Assert.Contains("tag 0x0110", ascii.Message, StringComparison.Ordinal);
        Assert.Contains("type 2", ascii.Message, StringComparison.Ordinal);
        Assert.Contains(nameof(TiffReader.ReadSubIfds), ascii.Message, StringComparison.Ordinal);

        var loop = new Builder(little: false);
        loop.Header(42, false, 8, 0, 8);
        loop.Ifd(false, [], next: 14);
        loop.Ifd(false, [], next: 8);
        using IByteSource loopSource = ByteSource.FromMemory(loop.ToArray());
        TiffReader looping = TiffReader.Open(loopSource, 0, Limits, TiffHeaderRules.Tiff);
        Assert.Equal(new long[] { 8, 14 }, Offsets(looping.ReadChain()));
        Assert.True(looping.LoopDetected);

        Assert.Equal(Limits.MaxChainLength, Chain(Limits.MaxChainLength).ReadChain().Count);
        var longChain = Assert.Throws<ImageLimitExceededException>(() => Chain(Limits.MaxChainLength + 1).ReadChain());
        Assert.Contains($"over the MaxChainLength cap of {Limits.MaxChainLength}", longChain.Message, StringComparison.Ordinal);

        var nested = new Builder(little: true);
        nested.Header(42, false, 8, 0, 8);
        for (int level = 0; level <= Limits.MaxNestingDepth + 1; level++)
            nested.Ifd(false, [(34665, 4, 1, Pointer(true, 4, (ulong)(8 + (18 * (level + 1)))))], next: 0);
        using IByteSource nestedSource = ByteSource.FromMemory(nested.ToArray());
        TiffReader deep = TiffReader.Open(nestedSource, 0, Limits, TiffHeaderRules.Tiff);
        TiffIfd current = deep.ReadChain()[0];
        for (int level = 1; level <= Limits.MaxNestingDepth; level++)
        {
            current = Assert.Single(deep.ReadSubIfds(current.Find(34665)!.Value));
            Assert.Equal(8 + (18 * level), current.Offset);
        }
        TiffEntry tooDeep = current.Find(34665)!.Value;
        var nesting = Assert.Throws<ImageLimitExceededException>(() => deep.ReadSubIfds(tooDeep));
        Assert.Contains($"over the MaxNestingDepth cap of {Limits.MaxNestingDepth}", nesting.Message, StringComparison.Ordinal);

        static long[] Offsets(IReadOnlyList<TiffIfd> ifds) => [.. ifds.Select(i => i.Offset)];

        static TiffReader Chain(int length)
        {
            var links = new Builder(little: true);
            links.Header(42, false, 8, 0, 8);
            for (int i = 0; i < length; i++)
                links.Ifd(false, [], next: i + 1 < length ? (ulong)(8 + (6 * (i + 1))) : 0);
            return TiffReader.Open(ByteSource.FromMemory(links.ToArray()), 0, Limits, TiffHeaderRules.Tiff);
        }
    }

    [Fact]
    public void Overlapping_ifds_stop_at_the_total_cap()
    {
        const int entries = 65_535,
            ifds = 10,
            tableEnd = 2 + (12 * entries);
        var file = new byte[8 + (4 * (ifds - 1)) + tableEnd + 4];
        "II*\0"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(4), 8);
        for (int k = 0; k < ifds; k++)
        {
            int offset = 8 + (4 * k);
            BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(offset), entries);
            BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(offset + tableEnd), k + 1 < ifds ? (uint)(offset + 4) : 0);
        }
        Assert.True(file.Length < 1 << 20);
        using IByteSource source = ByteSource.FromMemory(file);
        const long cap = 16 << 20;
        TiffReader reader = TiffReader.Open(source, 0, new ContainerLimits(8, 10_000, cap, cap), TiffHeaderRules.Tiff);

        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            var thrown = Assert.Throws<ImageLimitExceededException>(reader.ReadChain);
            Assert.Contains("MaxTotalBytes", thrown.Message, StringComparison.Ordinal);
            Assert.NotEmpty(requested);
            Assert.True(requested.Sum() <= cap, $"{requested.Sum()} bytes requested");
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    private sealed record TypeCase(
        int Size,
        byte[][] Stored,
        ulong[]? Unsigned = null,
        long[]? Signed = null,
        (long, long)[]? Rationals = null,
        double[]? Doubles = null
    );

    // Each element's stored bytes in big-endian order; FileOrder reverses each component for a little-endian file.
    private static readonly Dictionary<int, TypeCase> TypeCases = new()
    {
        [1] = Unsigned(1, [0, 200, 255, 7, 1, 2, 3, 4, 9]),
        [2] = new(1, [.. "abc\0zzzzz"u8.ToArray().Select(b => new[] { b })]),
        [3] = Unsigned(2, [1, 65535, 300, 4, 5]),
        [4] = Unsigned(4, [1, 4_000_000_000, 7]),
        [5] = new(
            8,
            [Be(1, 4, 3, 4), Be(5, 4, 0, 4), Be(0, 4, 0, 4)],
            Rationals: [(1, 3), (5, 0), (0, 0)],
            Doubles: [1 / 3.0, double.PositiveInfinity, double.NaN]
        ),
        [6] = Signed(1, [-1, 127, -128, 5, 6, 7, 8, 9, 10]),
        [7] = new(1, [.. new byte[] { 9, 8, 7, 6, 5, 4, 3, 2, 1 }.Select(b => new[] { b })]),
        [8] = Signed(2, [-1, 32767, -32768, 2, 3]),
        [9] = Signed(4, [-1, int.MaxValue, int.MinValue]),
        [10] = new(
            8,
            [Be(unchecked((uint)-1), 4, 3, 4), Be(2, 4, unchecked((uint)-5), 4), Be(unchecked((uint)-7), 4, 0, 4)],
            Rationals: [(-1, 3), (2, -5), (-7, 0)],
            Doubles: [-1 / 3.0, 2 / -5.0, double.NegativeInfinity]
        ),
        [11] = new(
            4,
            [.. new[] { 1.5f, -0.25f, 3e10f }.Select(f => Be((uint)BitConverter.SingleToInt32Bits(f), 4))],
            Doubles: [1.5, -0.25, 3e10f]
        ),
        [12] = new(
            8,
            [.. new[] { 1 / 3.0, -2.5, 1e300 }.Select(d => Be((ulong)BitConverter.DoubleToInt64Bits(d), 8))],
            Doubles: [1 / 3.0, -2.5, 1e300]
        ),
        [13] = Unsigned(4, [8, 4_000_000_000, 16]),
        [16] = new(
            8,
            [Be(1, 8), Be(ulong.MaxValue, 8), Be(1UL << 40, 8)],
            [1, ulong.MaxValue, 1UL << 40],
            [1, long.MaxValue, 1L << 40],
            Doubles: [1, ulong.MaxValue, 1UL << 40]
        ),
        [17] = Signed(8, [-1, long.MinValue, long.MaxValue]),
        [18] = Unsigned(8, [16, 1UL << 40, 5]),
    };

    private static TypeCase Unsigned(int size, ulong[] values) =>
        new(
            size,
            [.. values.Select(v => Be(v, size))],
            values,
            [.. values.Select(v => (long)v)],
            Doubles: [.. values.Select(v => (double)v)]
        );

    private static TypeCase Signed(int size, long[] values) =>
        new(
            size,
            [.. values.Select(v => Be(unchecked((ulong)v), size))],
            Signed: values,
            Doubles: [.. values.Select(v => (double)v)]
        );

    private static byte[] Be(ulong value, int size, ulong second = 0, int secondSize = 0)
    {
        var bytes = new byte[size + secondSize];
        for (int i = 0; i < size; i++)
            bytes[i] = (byte)(value >> (8 * (size - 1 - i)));
        for (int i = 0; i < secondSize; i++)
            bytes[size + i] = (byte)(second >> (8 * (secondSize - 1 - i)));
        return bytes;
    }

    private static byte[] FileOrder(byte[] element, int type, bool little)
    {
        if (!little)
            return element;
        int component = type is 5 or 10 ? 4 : element.Length;
        byte[] reversed = [.. element];
        for (int start = 0; start < reversed.Length; start += component)
            Array.Reverse(reversed, start, component);
        return reversed;
    }

    private static byte[] Inline(int field, ReadOnlySpan<byte> value)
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

        public void Bytes(ReadOnlySpan<byte> value) => _bytes.AddRange(value);

        public byte[] ToArray() => [.. _bytes];

        public int Base => _base;

        public long Position => _bytes.Count - _base;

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

using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Darkraise.Documents.Zip;

namespace Darkraise.Tests.Documents.Zip;

public sealed class ZipEntryCopierTests
{
    private static readonly DateTime EntryTime = new(2026, 12, 3, 10, 30, 44, DateTimeKind.Utc);

    public static TheoryData<string> CopyRows => new() { "deflated", "stored", "data descriptor", "zip64" };

    [Theory]
    [MemberData(nameof(CopyRows))]
    public async Task Copy_KeepsCompressedBytes(string row)
    {
        var source = row switch
        {
            "deflated" => Build(
                ("a.txt", Text("alpha alpha alpha alpha"), CompressionLevel.SmallestSize),
                ("b.txt", Text("beta beta beta"), CompressionLevel.Fastest)
            ),
            "stored" => Build(
                ("a.txt", Text("alpha"), CompressionLevel.NoCompression),
                ("b.txt", Text("beta"), CompressionLevel.NoCompression)
            ),
            "data descriptor" => BuildForwardOnly(("a.txt", Text("alpha alpha alpha alpha")), ("b.txt", Text("beta beta beta"))),
            "zip64" => BuildZip64(("a.txt", Text("alpha")), ("big.txt", Text("zip64 content"))),
            _ => throw new ArgumentOutOfRangeException(nameof(row)),
        };
        var before = ReadRaw(source);
        if (row == "data descriptor")
            Assert.All(before, entry => Assert.NotEqual(0, entry.Flags & 0x08));
        if (row == "zip64")
            Assert.Contains(before, entry => entry.Zip64);

        var output = await CopyAsync(source, before.Select(entry => ZipEntryPlan.Copy(entry.Name, entry.Name)).ToList());

        var after = ReadRaw(output);
        Assert.Equal(before.Select(entry => entry.Name), after.Select(entry => entry.Name));
        foreach (var (original, copied) in before.Zip(after))
        {
            Assert.Equal(original.Crc, copied.Crc);
            Assert.Equal(original.Method, copied.Method);
            Assert.Equal(original.Compressed, copied.Compressed);
            Assert.Equal(original.LocalRecord, copied.LocalRecord);
        }

        Assert.Equal(Contents(source, before.Select(entry => entry.Name)), ReadWithZipArchive(output));
    }

    [Fact]
    public async Task RenameAndReorder()
    {
        var source = Build(
            ("a", Text("first entry first entry"), CompressionLevel.Optimal),
            ("b", Text("second entry second entry"), CompressionLevel.Optimal)
        );
        var mimetype = Text("application/epub+zip");

        var output = await CopyAsync(
            source,
            [
                ZipEntryPlan.Copy("b", "b2"),
                ZipEntryPlan.Write("mimetype", mimetype, stored: true, EntryTime),
                ZipEntryPlan.Copy("a", "a"),
            ]
        );

        var after = ReadRaw(output);
        Assert.Equal(["b2", "mimetype", "a"], after.Select(entry => entry.Name));
        Assert.Equal(0, after[1].Method);
        Assert.Equal(mimetype, after[1].Compressed);
        Assert.Equal(ReadRaw(source).Single(entry => entry.Name == "b").Compressed, after[0].Compressed);
        var contents = ReadWithZipArchive(output);
        Assert.Equal("second entry second entry", Encoding.UTF8.GetString(contents["b2"]));
        Assert.Equal("application/epub+zip", Encoding.UTF8.GetString(contents["mimetype"]));
        Assert.Equal("first entry first entry", Encoding.UTF8.GetString(contents["a"]));
    }

    public static TheoryData<string, ZipCopyRefusal> RefusalRows =>
        new()
        {
            { "duplicate", ZipCopyRefusal.DuplicateEntryName },
            { "encrypted", ZipCopyRefusal.EncryptedEntry },
            { "multi disk", ZipCopyRefusal.MultiDisk },
            { "bzip2", ZipCopyRefusal.UnsupportedMethod },
        };

    [Theory]
    [MemberData(nameof(RefusalRows))]
    public async Task Refusals(string row, ZipCopyRefusal expected)
    {
        var source = Build(("x1", Text("one"), CompressionLevel.Optimal), ("x2", Text("two"), CompressionLevel.Optimal));
        var eocd = LastSignature(source, 0x06054b50);
        var centralDirectory = (int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(eocd + 16));
        var local = (int)BinaryPrimitives.ReadUInt32LittleEndian(source.AsSpan(centralDirectory + 42));
        switch (row)
        {
            case "duplicate":
                Replace(source, Text("x2"), Text("x1"));
                break;
            case "encrypted":
                source[centralDirectory + 8] |= 0x01;
                source[local + 6] |= 0x01;
                break;
            case "multi disk":
                BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(eocd + 4), 1);
                break;
            case "bzip2":
                BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(centralDirectory + 10), 12);
                BinaryPrimitives.WriteUInt16LittleEndian(source.AsSpan(local + 8), 12);
                break;
        }

        using var destination = new MemoryStream();
        var refusal = await Assert.ThrowsAsync<ZipCopyRefusedException>(() =>
            ZipEntryCopier.CopyAsync(
                new MemoryStream(source),
                destination,
                [ZipEntryPlan.Copy("x1", "x1")],
                TestContext.Current.CancellationToken
            )
        );

        Assert.Equal(expected, refusal.Reason);
        Assert.Equal(0, destination.Length);
    }

    [Theory]
    [InlineData("central directory offset")]
    [InlineData("entry size")]
    public async Task Zip64ValueNearLongMax_RefusedBeforeWriting(string field)
    {
        var source = BuildZip64(("a.txt", Text("alpha")), ("big.txt", Text("zip64 content")));
        var huge = long.MaxValue - 5;
        if (field == "central directory offset")
        {
            BinaryPrimitives.WriteInt64LittleEndian(source.AsSpan(LastSignature(source, 0x06064b50) + 48), huge);
        }
        else
        {
            // The central record's ZIP64 field holds uncompressed, compressed, offset; the name is its last copy.
            var name = LastIndexOf(source, Text("big.txt"));
            BinaryPrimitives.WriteInt64LittleEndian(source.AsSpan(name + "big.txt".Length + 4 + 8), huge);
        }

        using var destination = new MemoryStream();
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            ZipEntryCopier.CopyAsync(
                new MemoryStream(source),
                destination,
                [ZipEntryPlan.Copy("a.txt", "a.txt"), ZipEntryPlan.Copy("big.txt", "big.txt")],
                TestContext.Current.CancellationToken
            )
        );
        Assert.Equal(0, destination.Length);
    }

    [Fact]
    public async Task SameInput_SameBytes()
    {
        var source = Build(
            ("a", Text("first entry first entry"), CompressionLevel.Optimal),
            ("b", Text("second"), CompressionLevel.NoCompression)
        );
        IReadOnlyList<ZipEntryPlan> plan =
        [
            ZipEntryPlan.Write("mimetype", Text("application/epub+zip"), stored: true, EntryTime),
            ZipEntryPlan.Copy("a", "renamed/a"),
            ZipEntryPlan.Write("OPS/new.xhtml", Text("<html>new new new new new</html>"), stored: false, EntryTime),
            ZipEntryPlan.Copy("b", "b"),
        ];

        var first = await CopyAsync(source, plan);
        var second = await CopyAsync(source, plan);

        Assert.Equal(first, second);
        Assert.Equal("<html>new new new new new</html>", Encoding.UTF8.GetString(ReadWithZipArchive(first)["OPS/new.xhtml"]));
    }

    private static byte[] Text(string value) => Encoding.UTF8.GetBytes(value);

    private static async Task<byte[]> CopyAsync(byte[] source, IReadOnlyList<ZipEntryPlan> plan)
    {
        using var destination = new MemoryStream();
        await ZipEntryCopier.CopyAsync(new MemoryStream(source), destination, plan, TestContext.Current.CancellationToken);
        return destination.ToArray();
    }

    private static byte[] Build(params (string Name, byte[] Data, CompressionLevel Level)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data, level) in entries)
            {
                using var stream = archive.CreateEntry(name, level).Open();
                stream.Write(data);
            }
        }

        return buffer.ToArray();
    }

    /// <summary>A forward-only destination makes <see cref="ZipArchive"/> write each entry's sizes in a data descriptor.</summary>
    private static byte[] BuildForwardOnly(params (string Name, byte[] Data)[] entries)
    {
        using var buffer = new MemoryStream();
        using (var archive = new ZipArchive(new ForwardOnlyStream(buffer), ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, data) in entries)
            {
                using var stream = archive.CreateEntry(name, CompressionLevel.Optimal).Open();
                stream.Write(data);
            }
        }

        return buffer.ToArray();
    }

    /// <summary>Stored entries whose sizes and offsets live in ZIP64 extra fields, with a ZIP64 end record and locator.</summary>
    private static byte[] BuildZip64(params (string Name, byte[] Data)[] entries)
    {
        using var buffer = new MemoryStream();
        using var writer = new BinaryWriter(buffer);
        var offsets = new List<long>();
        foreach (var (name, data) in entries)
        {
            offsets.Add(buffer.Position);
            var nameBytes = Text(name);
            writer.Write(0x04034b50u);
            writer.Write((ushort)45);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)0x5000);
            writer.Write((ushort)0x5B83);
            writer.Write(Darkraise.IO.Crc32.Compute(data));
            writer.Write(0xFFFFFFFFu);
            writer.Write(0xFFFFFFFFu);
            writer.Write((ushort)nameBytes.Length);
            writer.Write((ushort)20);
            writer.Write(nameBytes);
            writer.Write((ushort)0x0001);
            writer.Write((ushort)16);
            writer.Write((ulong)data.Length);
            writer.Write((ulong)data.Length);
            writer.Write(data);
        }

        var centralDirectory = buffer.Position;
        for (var index = 0; index < entries.Length; index++)
        {
            var (name, data) = entries[index];
            var nameBytes = Text(name);
            writer.Write(0x02014b50u);
            writer.Write((ushort)45);
            writer.Write((ushort)45);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)0x5000);
            writer.Write((ushort)0x5B83);
            writer.Write(Darkraise.IO.Crc32.Compute(data));
            writer.Write(0xFFFFFFFFu);
            writer.Write(0xFFFFFFFFu);
            writer.Write((ushort)nameBytes.Length);
            writer.Write((ushort)28);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write((ushort)0);
            writer.Write(0u);
            writer.Write(0xFFFFFFFFu);
            writer.Write(nameBytes);
            writer.Write((ushort)0x0001);
            writer.Write((ushort)24);
            writer.Write((ulong)data.Length);
            writer.Write((ulong)data.Length);
            writer.Write((ulong)offsets[index]);
        }

        var centralDirectorySize = buffer.Position - centralDirectory;
        var zip64End = buffer.Position;
        writer.Write(0x06064b50u);
        writer.Write(44UL);
        writer.Write((ushort)45);
        writer.Write((ushort)45);
        writer.Write(0u);
        writer.Write(0u);
        writer.Write((ulong)entries.Length);
        writer.Write((ulong)entries.Length);
        writer.Write((ulong)centralDirectorySize);
        writer.Write((ulong)centralDirectory);
        writer.Write(0x07064b50u);
        writer.Write(0u);
        writer.Write((ulong)zip64End);
        writer.Write(1u);
        writer.Write(0x06054b50u);
        writer.Write((ushort)0);
        writer.Write((ushort)0);
        writer.Write((ushort)0xFFFF);
        writer.Write((ushort)0xFFFF);
        writer.Write(0xFFFFFFFFu);
        writer.Write(0xFFFFFFFFu);
        writer.Write((ushort)0);
        writer.Flush();
        return buffer.ToArray();
    }

    private static Dictionary<string, byte[]> Contents(byte[] zip, IEnumerable<string> names)
    {
        var raw = ReadRaw(zip).ToDictionary(entry => entry.Name);
        return names.ToDictionary(
            name => name,
            name => raw[name].Method == 0 ? raw[name].Compressed : Inflate(raw[name].Compressed)
        );
    }

    private static byte[] Inflate(byte[] compressed)
    {
        using var inflater = new DeflateStream(new MemoryStream(compressed), CompressionMode.Decompress);
        using var output = new MemoryStream();
        inflater.CopyTo(output);
        return output.ToArray();
    }

    private static Dictionary<string, byte[]> ReadWithZipArchive(byte[] zip)
    {
        using var archive = new ZipArchive(new MemoryStream(zip), ZipArchiveMode.Read);
        var contents = new Dictionary<string, byte[]>();
        foreach (var entry in archive.Entries)
        {
            using var stream = entry.Open();
            using var output = new MemoryStream();
            stream.CopyTo(output);
            contents.Add(entry.FullName, output.ToArray());
        }

        return contents;
    }

    /// <param name="LocalRecord">The local header and compressed data, as they lie in the archive.</param>
    private sealed record RawEntry(
        string Name,
        ushort Flags,
        ushort Method,
        uint Crc,
        byte[] Compressed,
        bool Zip64,
        byte[] LocalRecord
    );

    /// <summary>An independent central-directory reader, so the copier is not checked against itself.</summary>
    private static List<RawEntry> ReadRaw(byte[] zip)
    {
        var eocd = LastSignature(zip, 0x06054b50);
        long count = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(eocd + 10));
        long position = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(eocd + 16));
        if (count == 0xFFFF || position == 0xFFFFFFFF)
        {
            Assert.Equal(0x07064b50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(eocd - 20)));
            var zip64End = (int)BinaryPrimitives.ReadUInt64LittleEndian(zip.AsSpan(eocd - 12));
            count = (long)BinaryPrimitives.ReadUInt64LittleEndian(zip.AsSpan(zip64End + 32));
            position = (long)BinaryPrimitives.ReadUInt64LittleEndian(zip.AsSpan(zip64End + 48));
        }

        var entries = new List<RawEntry>();
        var p = (int)position;
        for (var index = 0; index < count; index++)
        {
            Assert.Equal(0x02014b50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(p)));
            var flags = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(p + 8));
            var method = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(p + 10));
            var crc = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(p + 16));
            long compressed = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(p + 20));
            long uncompressed = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(p + 24));
            var nameLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(p + 28));
            var extraLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(p + 30));
            var commentLength = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(p + 32));
            long offset = BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(p + 42));
            var name = Encoding.UTF8.GetString(zip, p + 46, nameLength);
            var zip64 = false;
            var extra = p + 46 + nameLength;
            while (extra < p + 46 + nameLength + extraLength)
            {
                var id = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(extra));
                var size = BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan(extra + 2));
                if (id == 0x0001)
                {
                    zip64 = true;
                    var field = extra + 4;
                    if (uncompressed == 0xFFFFFFFF)
                    {
                        uncompressed = (long)BinaryPrimitives.ReadUInt64LittleEndian(zip.AsSpan(field));
                        field += 8;
                    }
                    if (compressed == 0xFFFFFFFF)
                    {
                        compressed = (long)BinaryPrimitives.ReadUInt64LittleEndian(zip.AsSpan(field));
                        field += 8;
                    }
                    if (offset == 0xFFFFFFFF)
                        offset = (long)BinaryPrimitives.ReadUInt64LittleEndian(zip.AsSpan(field));
                }

                extra += 4 + size;
            }

            Assert.Equal(0x04034b50u, BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan((int)offset)));
            var data =
                (int)offset
                + 30
                + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan((int)offset + 26))
                + BinaryPrimitives.ReadUInt16LittleEndian(zip.AsSpan((int)offset + 28));
            entries.Add(
                new RawEntry(
                    name,
                    flags,
                    method,
                    crc,
                    zip.AsSpan(data, (int)compressed).ToArray(),
                    zip64,
                    zip.AsSpan((int)offset, data - (int)offset + (int)compressed).ToArray()
                )
            );
            p += 46 + nameLength + extraLength + commentLength;
        }

        return entries;
    }

    private static int LastSignature(byte[] zip, uint signature)
    {
        for (var position = zip.Length - 22; position >= 0; position--)
        {
            if (BinaryPrimitives.ReadUInt32LittleEndian(zip.AsSpan(position)) == signature)
                return position;
        }

        throw new InvalidDataException("No end record.");
    }

    private static int LastIndexOf(byte[] buffer, byte[] find)
    {
        for (var position = buffer.Length - find.Length; position >= 0; position--)
        {
            if (buffer.AsSpan(position, find.Length).SequenceEqual(find))
                return position;
        }

        return -1;
    }

    private static void Replace(byte[] buffer, byte[] find, byte[] with)
    {
        for (var position = 0; position <= buffer.Length - find.Length; position++)
        {
            if (buffer.AsSpan(position, find.Length).SequenceEqual(find))
                with.CopyTo(buffer, position);
        }
    }

    private sealed class ForwardOnlyStream(Stream inner) : Stream
    {
        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override void Flush() => inner.Flush();

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
    }
}

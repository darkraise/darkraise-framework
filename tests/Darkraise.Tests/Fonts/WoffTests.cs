using System.Buffers.Binary;
using Darkraise.Imaging;
using Darkraise.IO;
using Darkraise.Text.Fonts;
using Xunit;
using static Darkraise.Tests.Fonts.SfntBuilder;

namespace Darkraise.Tests.Fonts;

/// <summary>How WOFF fonts are unpacked, and how damaged and hostile ones are refused.</summary>
public sealed class WoffTests
{
    private const int HeadBytes = 54;
    private const int PostHeaderBytes = 32;

    private static readonly byte[] Filler = [.. Enumerable.Range(0, 3_001).Select(i => (byte)(i / 100))];

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_font_gives_its_tables_back(bool compresses)
    {
        byte[] font = Sound().Set("GSUB", Filler).Set("GPOS", []).Build();
        byte[] packed = new WoffBuilder
        {
            Font = font,
            Compresses = compresses,
            Metadata = [1, 2, 3],
            PrivateData = [4, 5],
        }.Build();
        FontFace original = FontFile.Load(font, cancellationToken: Token).Faces[0];

        Assert.Equal(compresses, packed.Length < font.Length);
        FontFile loaded = FontFile.Load(packed, cancellationToken: Token);
        FontFile read = await FontFile.ReadAsync(new MemoryStream(packed), cancellationToken: Token);
        foreach (FontFace face in (FontFace[])[Assert.Single(loaded.Faces), Assert.Single(read.Faces)])
        {
            Assert.Equal("Family", face.Names.Family);
            Assert.Equal(original.Sfnt.Tables.Length, face.Sfnt.Tables.Length);
            foreach (string tag in (string[])["head", "maxp", "hhea", "hmtx", "glyf", "loca", "name", "GSUB", "GPOS"])
            {
                Assert.True(face.TryGetTable(tag, out ReadOnlyMemory<byte> table));
                Assert.True(original.TryGetTable(tag, out ReadOnlyMemory<byte> expected));
                Assert.Equal(expected.ToArray(), table.ToArray());
            }
        }

        using IByteSource source = ByteSource.FromMemory(packed);
        FontInfo info = Assert.Single(await FontFile.ReadInfoAsync(source, cancellationToken: Token));
        Assert.Equal(("Family", FontFormat.TrueType), (info.Names.Family, info.Format));
    }

    // The table that is not asked for is damaged, which only the load notices.
    [Fact]
    public void The_description_unpacks_only_the_tables_it_needs()
    {
        byte[] noise = new byte[200_000];
        new Random(1).NextBytes(noise);
        byte[] packed = new WoffBuilder { Font = Sound().Set("GSUB", [.. noise, .. new byte[5_000]]).Build() }.Build();
        int damaged = BinaryPrimitives.ReadInt32BigEndian(packed.AsSpan(WoffBuilder.Entry(Sound().Count) + 4)) + 1;
        packed[damaged] ^= 0xFF;
        long requested = 0;
        AllocationHook.Requested = bytes => requested += bytes;
        try
        {
            using IByteSource source = ByteSource.FromMemory(packed);
            Assert.Equal("Family", Assert.Single(FontFile.ReadInfo(source, new FontLoadOptions(), Token)).Names.Family);
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(requested, 1, 5_000);
        Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
    }

    // Every field the header, the directory and the blocks must agree on, one step off.
    [Theory]
    [InlineData(8, 1)] // the file's length
    [InlineData(8, -1)]
    [InlineData(12, 0x10000)] // the count of tables
    [InlineData(12, -0x10000)]
    [InlineData(12, 1)] // the reserved field
    [InlineData(16, 4)] // the unpacked length
    [InlineData(16, -4)]
    [InlineData(24, 4)] // the metadata's place and length
    [InlineData(24, -4)]
    [InlineData(28, 4)]
    [InlineData(28, -4)]
    [InlineData(36, 4)] // the private data's
    [InlineData(36, -4)]
    [InlineData(40, 1)]
    [InlineData(40, -4)]
    [InlineData(44 + 4, 4)] // the first table's
    [InlineData(44 + 4, -4)]
    [InlineData(44 + 8, 4)]
    [InlineData(44 + 8, -4)]
    [InlineData(44 + 12, 4)]
    [InlineData(44 + 12, -4)]
    public void Fields_that_do_not_add_up_are_malformed(int field, int change)
    {
        byte[] packed = new WoffBuilder
        {
            Font = Sound().Build(),
            Metadata = [1, 2, 3, 4, 5, 6, 7],
            PrivateData = [1, 2, 3, 4, 5],
        }.Build();
        Assert.Single(FontFile.Load(packed, cancellationToken: Token).Faces);

        Span<byte> value = packed.AsSpan(field);
        BinaryPrimitives.WriteInt32BigEndian(value, BinaryPrimitives.ReadInt32BigEndian(value) + change);

        Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
        using IByteSource source = ByteSource.FromMemory(packed);
        Assert.Throws<MalformedFileException>(() => FontFile.ReadInfo(source, new FontLoadOptions(), Token));
    }

    // The unpacked total and the blocks stay right, so only the two lengths of the table disagree: stored bytes that are
    // longer than the table, and compressed ones that unpack to one byte more or less.
    [Theory]
    [InlineData(false, 8, 7)]
    [InlineData(false, 8, 5)]
    [InlineData(true, 3_001, 3_002)]
    [InlineData(true, 3_002, 3_001)]
    public void A_table_unpacks_to_the_length_it_declares(bool compresses, int length, int declared)
    {
        byte[] table = [.. Filler, 0];
        byte[] packed = new WoffBuilder { Font = Sound().Set("GSUB", table[..length]).Build(), Compresses = compresses }.Build();
        Assert.Single(FontFile.Load(packed, cancellationToken: Token).Faces);

        BinaryPrimitives.WriteInt32BigEndian(packed.AsSpan(WoffBuilder.Entry(Sound().Count) + 12), declared);

        Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
    }

    [Fact]
    public void A_font_without_tables_is_malformed()
    {
        Assert.Throws<MalformedFileException>(() => FontFile.Load(new WoffBuilder { Font = [0, 1, .. new byte[10]] }.Build()));
    }

    [Theory]
    [InlineData(28)] // the metadata
    [InlineData(40)] // the private data
    public void A_block_with_a_length_needs_a_place(int field)
    {
        byte[] packed = new WoffBuilder { Font = Sound().Build() }.Build();
        packed[field + 3] = 4;

        Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
    }

    // An empty table starts where another one does, whichever the directory names first.
    [Fact]
    public void An_empty_table_may_lie_anywhere_between_the_others()
    {
        byte[] packed = new WoffBuilder { Font = Sound().Set("GSUB", Filler).Set("GPOS", []).Build() }.Build();
        int entry = WoffBuilder.Entry(Sound().Count);
        packed.AsSpan(entry + 4, 4).CopyTo(packed.AsSpan(entry + 24));

        FontFace face = FontFile.Load(packed, cancellationToken: Token).Faces[0];

        Assert.True(face.TryGetTable("GSUB", out ReadOnlyMemory<byte> table));
        Assert.Equal(Filler, table.ToArray());
    }

    // The last block may be padded as the ones before it are.
    [Theory]
    [InlineData(0, true)]
    [InlineData(1, false)]
    [InlineData(3, true)]
    [InlineData(4, false)]
    [InlineData(7, false)]
    public void The_last_block_may_be_padded(int padding, bool isSound)
    {
        byte[] packed =
        [
            .. new WoffBuilder { Font = Sound().Build(), PrivateData = [1, 2, 3, 4, 5] }.Build(),
            .. new byte[padding],
        ];
        BinaryPrimitives.WriteInt32BigEndian(packed.AsSpan(8), packed.Length);

        Exception? raised = Record.Exception(() => FontFile.Load(packed));

        Assert.True(isSound ? raised is null : raised is MalformedFileException, $"{raised}");
    }

    // Of post only the header is read, so what follows it is neither unpacked nor charged.
    [Fact]
    public void The_description_is_charged_for_what_it_unpacks()
    {
        byte[] font = new SfntBuilder().Set("post", Post(0x00030000, new byte[5_000])).Build();
        byte[] packed = new WoffBuilder { Font = font }.Build();

        Assert.Empty(Assert.Single(Describe(HeadBytes + PostHeaderBytes)).Warnings);
        Assert.Throws<ImageLimitExceededException>(() => Describe(HeadBytes + PostHeaderBytes - 1));

        IReadOnlyList<FontInfo> Describe(int bytes)
        {
            using IByteSource source = ByteSource.FromMemory(packed);
            var limits = new FontLimits { MaxDecompressedBytes = bytes };
            return FontFile.ReadInfo(source, new FontLoadOptions { Limits = limits }, Token);
        }
    }

    [Fact]
    public void Every_cut_is_malformed()
    {
        byte[] packed = new WoffBuilder { Font = Sound().Build() }.Build();

        for (int length = 4; length < packed.Length; length++)
            Assert.Throws<MalformedFileException>(() => FontFile.Load(packed.AsMemory(0, length)));
    }

    [Fact]
    public void A_table_named_twice_is_malformed()
    {
        byte[] font = Sound().Add("name", [1, 2, 3, 4]).Build();

        Assert.Throws<MalformedFileException>(() => FontFile.Load(new WoffBuilder { Font = font }.Build()));
    }

    // A collection, a WOFF font and a signature no one knows.
    [Theory]
    [InlineData("ttcf")]
    [InlineData("wOFF")]
    [InlineData("abcd")]
    public void Only_a_single_sfnt_font_is_unpacked(string flavor)
    {
        byte[] packed = new WoffBuilder { Font = Sound().Build() }.Build();
        System.Text.Encoding.ASCII.GetBytes(flavor).CopyTo(packed, 4);

        Assert.Throws<UnsupportedFormatException>(() => FontFile.Load(packed));
    }

    // Damage to the compressed bytes: their header, their data and the checksum at their end.
    [Fact]
    public void Damaged_data_fails_the_load()
    {
        byte[] font = Sound().Set("GSUB", Filler).Build();
        byte[] packed = new WoffBuilder { Font = font }.Build();
        int entry = WoffBuilder.Entry(Sound().Count);
        int start = BinaryPrimitives.ReadInt32BigEndian(packed.AsSpan(entry + 4));
        int length = BinaryPrimitives.ReadInt32BigEndian(packed.AsSpan(entry + 8));
        Assert.InRange(length, 10, 200);

        foreach (int damaged in (int[])[start, start + 3, start + length - 1])
        {
            byte[] copy = [.. packed];
            copy[damaged] ^= 0xFF;
            Assert.Throws<MalformedFileException>(() => FontFile.Load(copy));
        }
    }

    // The tables take 8 + 6 + 36 and more bytes; names are charged on top, so the font has none.
    [Fact]
    public void The_unpacked_bytes_share_one_budget()
    {
        byte[] font = new SfntBuilder().Set("GSUB", Filler).Build();
        byte[] packed = new WoffBuilder { Font = font }.Build();
        FontFace face = FontFile.Load(packed, cancellationToken: Token).Faces[0];
        int total = (int)face.Sfnt.Tables.ToArray().Sum(table => table.Length);

        Assert.Single(FontFile.Load(packed, Limits(total), Token).Faces);
        var requested = new List<long>();
        AllocationHook.Requested = requested.Add;
        try
        {
            Assert.Throws<ImageLimitExceededException>(() => FontFile.Load(packed, Limits(total - 1), Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.All(requested, bytes => Assert.True(bytes < total, $"{bytes} bytes were requested"));
        int count = face.Sfnt.Tables.Length;
        Assert.Single(FontFile.Load(packed, new() { Limits = new FontLimits { MaxTables = count } }, Token).Faces);
        Assert.Throws<ImageLimitExceededException>(() =>
            FontFile.Load(packed, new() { Limits = new FontLimits { MaxTables = count - 1 } }, Token)
        );

        static FontLoadOptions Limits(int bytes) => new() { Limits = new FontLimits { MaxDecompressedBytes = bytes } };
    }

    // A few bytes that declare 200 MB, which no zlib data that short can hold.
    [Fact]
    public void A_table_cannot_declare_more_than_its_bytes_can_hold()
    {
        byte[] packed = new WoffBuilder { Font = Sound().Set("GSUB", Filler).Build() }.Build();
        int entry = WoffBuilder.Entry(Sound().Count);
        const int declared = 200_000_000;
        BinaryPrimitives.WriteInt32BigEndian(packed.AsSpan(entry + 12), declared);
        int unpacked = BinaryPrimitives.ReadInt32BigEndian(packed.AsSpan(16)) - 3_004 + declared;
        BinaryPrimitives.WriteInt32BigEndian(packed.AsSpan(16), unpacked);
        long largest = 0;
        AllocationHook.Requested = bytes => largest = Math.Max(largest, bytes);
        try
        {
            Assert.Throws<MalformedFileException>(() => FontFile.Load(packed, cancellationToken: Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }

        Assert.InRange(largest, 1, packed.Length);
    }

    [Fact]
    public void A_cancelled_token_stops_the_unpacking()
    {
        byte[] packed = new WoffBuilder { Font = Sound().Set("GSUB", new byte[20_000_000]).Build() }.Build();
        using var source = new CancellationTokenSource();
        // The first large buffer is the one the tables unpack into.
        AllocationHook.Requested = bytes =>
        {
            if (bytes > 20_000_000)
                source.Cancel();
        };
        try
        {
            Assert.Throws<OperationCanceledException>(() => FontFile.Load(packed, cancellationToken: source.Token));
        }
        finally
        {
            AllocationHook.Requested = null;
        }
    }

    [Fact]
    [Trait("Category", "Conformance")]
    public void Damaged_fonts_fail_in_the_expected_ways()
    {
        FontCorpusCase row = FontCorpus.Case("small-sans-woff");
        FontCorpus.Require(row);
        byte[] sound = FontCorpus.Read(row.File);
        var random = new Random(20261215);
        (int loaded, int refused) = (0, 0);
        for (int round = 0; round < 3_000; round++)
        {
            byte[] damaged = [.. sound];
            // The header and the directory take a tenth of the file and get half of the damage.
            int reach = random.Next(2) == 0 ? 400 : damaged.Length;
            for (int i = random.Next(3); i >= 0; i--)
                damaged[random.Next(4, reach)] = (byte)(random.Next(3) == 0 ? 0xFF : random.Next(256));
            using IByteSource source = ByteSource.FromMemory(damaged);
            foreach (Action read in (Action[])[() => FontFile.Load(damaged), () => FontFile.ReadInfo(source, new(), Token)])
            {
                try
                {
                    read();
                    loaded++;
                }
                catch (FileFormatException e)
                    when (e is MalformedFileException or UnsupportedFormatException or ImageLimitExceededException)
                {
                    refused++;
                }
            }
        }

        Assert.InRange(loaded, 100, int.MaxValue);
        Assert.InRange(refused, 1_000, int.MaxValue);
    }

    private static SfntBuilder Sound() => new SfntBuilder().Set("name", Names((3, 1, 0x0409, 1, Utf16("Family"))));
}

using System.Buffers.Binary;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer.Protocol;
using T = Darkraise.Tests.Data.Drivers.SqlServer.TdsTokenBuilder.Types;

namespace Darkraise.Tests.Data.Drivers.SqlServer;

public sealed class TokenReaderTests
{
    private static TokenReader Reader(
        TdsTokenBuilder tokens,
        DatabaseLimits? limits = null,
        int packetSize = 4_096,
        int maxRead = int.MaxValue
    )
    {
        var packets = new TdsPacketReader(new SqlServerScriptedStream(tokens.ToPackets(packetSize), maxRead), packetSize);
        packets.StartMessage(PacketType.TabularResult);
        return new TokenReader(packets, limits ?? new DatabaseLimits());
    }

    private static async Task<DatabaseProtocolException> Fails(TokenReader reader) =>
        await Assert.ThrowsAsync<DatabaseProtocolException>(async () =>
        {
            while (true)
            {
                await reader.NextTokenAsync();
            }
        });

    [Fact]
    public async Task Reads_login_tokens()
    {
        TokenReader reader = Reader(
            new TdsTokenBuilder()
                .LoginAck(0x74000004, 16, 0, 4_135)
                .EnvChange(EnvChangeType.Database, "darkraise", "master")
                .EnvChange(EnvChangeType.Language, "us_english", "")
                .EnvChange(EnvChangeType.PacketSize, "8000", "4096")
                .EnvChange(EnvChangeType.Collation, TdsTokenBuilder.DefaultCollation, [])
                .Info(5_701, 2, 0, "Changed database context to 'darkraise'.", procedure: "p", line: 3)
                .FeatureExtAck((0x0A, [0x01]))
                .Done(0, 0)
        );

        Assert.Equal(TokenType.LoginAck, await reader.NextTokenAsync());
        Assert.Equal(new LoginAck(1, 0x74000004, "Microsoft SQL Server", 16, 0, 4_135), reader.LoginAck);
        Assert.Equal(TokenType.EnvChange, await reader.NextTokenAsync());
        Assert.Equal(
            (EnvChangeType.Database, "darkraise", "master"),
            (reader.EnvChange.Type, reader.EnvChange.NewText, reader.EnvChange.OldText)
        );
        await reader.NextTokenAsync();
        Assert.Equal(
            (EnvChangeType.Language, "us_english", ""),
            (reader.EnvChange.Type, reader.EnvChange.NewText, reader.EnvChange.OldText)
        );
        await reader.NextTokenAsync();
        Assert.Equal(
            (EnvChangeType.PacketSize, "8000", "4096"),
            (reader.EnvChange.Type, reader.EnvChange.NewText, reader.EnvChange.OldText)
        );
        await reader.NextTokenAsync();
        Assert.Equal(EnvChangeType.Collation, reader.EnvChange.Type);
        Assert.Equal(0x0409, reader.EnvChange.NewCollation!.Value.Lcid);
        Assert.Equal(0x34, reader.EnvChange.NewCollation.Value.SortId);
        Assert.Equal(TokenType.Info, await reader.NextTokenAsync());
        Assert.Equal(
            new ErrorToken(5_701, 2, 0, "Changed database context to 'darkraise'.", "testserver", "p", 3),
            reader.Message
        );
        Assert.Equal(TokenType.FeatureExtAck, await reader.NextTokenAsync());
        Assert.True(reader.TryGetFeature(0x0A, out ReadOnlySpan<byte> utf8));
        Assert.Equal([0x01], utf8.ToArray());
        Assert.False(reader.TryGetFeature(0x01, out _));
        Assert.Equal(TokenType.Done, await reader.NextTokenAsync());
        Assert.Equal(new DoneToken(TokenType.Done, 0, 0, 0), reader.Done);

        DatabaseProtocolException tooLarge = await Fails(Reader(new TdsTokenBuilder().FeatureExtAck((0x0A, new byte[65_537]))));
        Assert.Contains("FEATUREEXTACK", tooLarge.Message, StringComparison.Ordinal);
        Assert.Contains("64 KiB", tooLarge.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Reads_done_family()
    {
        TokenReader reader = Reader(
            new TdsTokenBuilder()
                .Done(DoneStatus.Count | DoneStatus.More, 3, 0xC3, TokenType.Done)
                .Done(DoneStatus.Error | DoneStatus.More, 0, 0xE0, TokenType.DoneInProc)
                .Done(DoneStatus.Count, 5_000_000_000, 0xC1, TokenType.DoneProc)
                .Done(DoneStatus.Attention, 0, 0, TokenType.Done)
        );

        Assert.Equal(TokenType.Done, await reader.NextTokenAsync());
        Assert.Equal(new DoneToken(TokenType.Done, DoneStatus.Count | DoneStatus.More, 0xC3, 3), reader.Done);
        Assert.Equal(TokenType.DoneInProc, await reader.NextTokenAsync());
        Assert.Equal(new DoneToken(TokenType.DoneInProc, DoneStatus.Error | DoneStatus.More, 0xE0, 0), reader.Done);
        Assert.Equal(TokenType.DoneProc, await reader.NextTokenAsync());
        Assert.Equal(new DoneToken(TokenType.DoneProc, DoneStatus.Count, 0xC1, 5_000_000_000), reader.Done);
        Assert.Equal(TokenType.Done, await reader.NextTokenAsync());
        Assert.Equal(DoneStatus.Attention, reader.Done.Status);
    }

    [Fact]
    public async Task Frames_every_type()
    {
        byte[] Bytes(int count, byte seed) => [.. Enumerable.Range(0, count).Select(i => (byte)(seed + i))];
        (ColumnSpec Column, byte[] Value, object Sent)[] columns =
        [
            (new("int1", T.Int1), [7], new byte[] { 7 }),
            (new("bit", T.Bit), [1], new byte[] { 1 }),
            (new("int2", T.Int2), Bytes(2, 1), Bytes(2, 1)),
            (new("int4", T.Int4), Bytes(4, 2), Bytes(4, 2)),
            (new("smalldatetime", T.DateTim4), Bytes(4, 3), Bytes(4, 3)),
            (new("real", T.Flt4), Bytes(4, 4), Bytes(4, 4)),
            (new("money", T.Money), Bytes(8, 5), Bytes(8, 5)),
            (new("datetime", T.DateTime), Bytes(8, 6), Bytes(8, 6)),
            (new("float", T.Flt8), Bytes(8, 7), Bytes(8, 7)),
            (new("smallmoney", T.Money4), Bytes(4, 8), Bytes(4, 8)),
            (new("bigint", T.Int8), Bytes(8, 9), Bytes(8, 9)),
            (new("intn", T.IntN, Length: 4), Bytes(4, 10), Bytes(4, 10)),
            (new("fltn", T.FltN, Length: 8), Bytes(8, 11), Bytes(8, 11)),
            (new("bitn", T.BitN, Length: 1), [0], new byte[] { 0 }),
            (new("moneyn", T.MoneyN, Length: 8), Bytes(8, 12), Bytes(8, 12)),
            (new("datetimn", T.DateTimN, Length: 8), Bytes(8, 13), Bytes(8, 13)),
            (new("decimal", T.DecimalN, Length: 17, Precision: 38, Scale: 2), Bytes(17, 14), Bytes(17, 14)),
            (new("numeric", T.NumericN, Length: 5, Precision: 9), Bytes(5, 15), Bytes(5, 15)),
            (new("guid", T.Guid, Length: 16), Bytes(16, 16), Bytes(16, 16)),
            (new("date", T.DateN), Bytes(3, 17), Bytes(3, 17)),
            (new("time", T.TimeN, Scale: 7), Bytes(5, 18), Bytes(5, 18)),
            (new("datetime2", T.DateTime2N, Scale: 3), Bytes(7, 19), Bytes(7, 19)),
            (new("datetimeoffset", T.DateTimeOffsetN, Scale: 7), Bytes(10, 20), Bytes(10, 20)),
            (new("varchar", T.BigVarChar, Length: 50), "abc"u8.ToArray(), "abc"),
            (new("char", T.BigChar, Length: 4), "abcd"u8.ToArray(), "abcd"),
            (new("nvarchar", T.NVarChar, Length: 100), Encoding.Unicode.GetBytes("héllo"), "héllo"),
            (
                new("nvarcharmax", T.NVarChar, Length: 0xFFFF),
                Bytes(9_000, 21),
                TdsTokenBuilder.Plp(Bytes(4_000, 21), Bytes(5_000, 181))
            ),
            (new("nchar", T.NChar, Length: 4), Encoding.Unicode.GetBytes("ab"), "ab"),
            (new("varbinary", T.BigVarBinary, Length: 20), Bytes(3, 22), Bytes(3, 22)),
            (new("binary", T.BigBinary, Length: 4), Bytes(4, 23), Bytes(4, 23)),
            (
                new("varbinarymax", T.BigVarBinary, Length: 0xFFFF),
                Bytes(600, 24),
                TdsTokenBuilder.PlpUnknownLength(Bytes(100, 24), Bytes(500, 124))
            ),
            (new("text", T.Text, Length: int.MaxValue, TableName: ["dbo", "t"]), "text"u8.ToArray(), "text"),
            (new("ntext", T.NText, Length: int.MaxValue / 2), Encoding.Unicode.GetBytes("nt"), "nt"),
            (new("image", T.Image, Length: int.MaxValue), Bytes(5_000, 25), Bytes(5_000, 25)),
            (new("xml", T.Xml, XmlSchema: ("db", "dbo", "schemas")), Encoding.Unicode.GetBytes("<a/>"), "<a/>"),
            (new("variant", T.Variant, Length: 8_009), [0x38, 0x00, 1, 0, 0, 0], new byte[] { 0x38, 0x00, 1, 0, 0, 0 }),
            (new("udt", T.Udt, Length: 30, Udt: ("db", "dbo", "point", "Point, Version=1.0")), Bytes(9, 26), Bytes(9, 26)),
            (new("udtmax", T.Udt, Length: 0xFFFF), Bytes(40, 27), Bytes(40, 27)),
            (new("last", T.Int4), Bytes(4, 28), Bytes(4, 28)),
        ];
        int[] nulls = [3, 11, 25, 26, 30, 31, 34, 35, 36];

        TokenReader reader = Reader(
            new TdsTokenBuilder()
                .ColMetadata([.. columns.Select(c => c.Column)])
                .Raw(TokenType.Order, 2, 0, 1, 0)
                .Row([.. columns.Select(c => c.Sent)])
                .NbcRow([.. columns.Select((c, i) => nulls.Contains(i) ? null : c.Sent)])
                .Done(DoneStatus.Count, 2, 0xC1),
            packetSize: 512,
            maxRead: 700
        );

        Assert.Equal(TokenType.ColMetadata, await reader.NextTokenAsync());
        Assert.Equal(columns.Select(c => c.Column.Name), reader.Columns.Select(c => c.Name));
        Assert.Equal(columns.Select(c => c.Column.Type), reader.Columns.Select(c => c.Type));
        Assert.Equal(0x0409, reader.Columns[23].Collation!.Value.Lcid);
        Assert.Equal((38, 2), (reader.Columns[16].Precision, reader.Columns[16].Scale));
        Assert.Equal(7, reader.Columns[20].Scale);
        Assert.Equal(ValueFraming.Plp, reader.Columns[26].Framing);
        Assert.Equal(ValueFraming.Plp, reader.Columns[36].Framing);
        Assert.Equal(ValueFraming.Plp, reader.Columns[37].Framing);

        Assert.True(await reader.NextRowAsync());
        Assert.Equal(TokenType.Row, reader.Token);
        for (int i = 0; i < columns.Length; i++)
        {
            Assert.False(reader.IsNull(i), columns[i].Column.Name);
            Assert.True(reader.Field(i).SequenceEqual(columns[i].Value), columns[i].Column.Name);
        }

        Assert.True(await reader.NextRowAsync());
        Assert.Equal(TokenType.NbcRow, reader.Token);
        for (int i = 0; i < columns.Length; i++)
        {
            Assert.Equal(nulls.Contains(i), reader.IsNull(i));
            if (!nulls.Contains(i))
            {
                Assert.True(reader.Field(i).SequenceEqual(columns[i].Value), columns[i].Column.Name);
            }
        }

        Assert.False(await reader.NextRowAsync());
        Assert.Equal(TokenType.Done, reader.Token);
        Assert.Equal(2, reader.Done.RowCount);
    }

    public static TheoryData<string> Caps => new() { "MaxColumns", "MaxRowBytes", "MaxFieldBytes", "PlpDeclared", "PlpSummed" };

    [Theory]
    [MemberData(nameof(Caps))]
    public async Task Limits(string limit)
    {
        const int cap = 100_000;
        ColumnSpec image = new("i", T.Image, Length: int.MaxValue);
        ColumnSpec plp = new("p", T.BigVarBinary, Length: 0xFFFF);
        (DatabaseLimits limits, TdsTokenBuilder tokens, string property, long declared) = limit switch
        {
            "MaxColumns" => (
                new DatabaseLimits { MaxColumns = 10 },
                new TdsTokenBuilder().ColMetadata([.. Enumerable.Range(0, 11).Select(i => new ColumnSpec($"c{i}", T.Int4))]),
                "MaxColumns is 10;",
                11
            ),
            "MaxRowBytes" => (
                new DatabaseLimits { MaxRowBytes = cap },
                new TdsTokenBuilder().ColMetadata(image, image).Row(new byte[60_000], new byte[60_000]),
                $"MaxRowBytes is {cap};",
                120_000
            ),
            "MaxFieldBytes" => (
                new DatabaseLimits { MaxFieldBytes = cap },
                new TdsTokenBuilder().ColMetadata(image).Row(new byte[cap + 1]),
                $"MaxFieldBytes is {cap};",
                cap + 1
            ),
            "PlpDeclared" => (
                new DatabaseLimits { MaxFieldBytes = cap },
                new TdsTokenBuilder().ColMetadata(plp).Row(TdsTokenBuilder.Plp(new byte[cap + 1])),
                $"MaxFieldBytes is {cap};",
                cap + 1
            ),
            _ => (
                new DatabaseLimits { MaxFieldBytes = cap },
                new TdsTokenBuilder().ColMetadata(plp).Row(TdsTokenBuilder.PlpUnknownLength(new byte[60_000], new byte[60_000])),
                $"MaxFieldBytes is {cap};",
                120_000
            ),
        };
        TokenReader reader = Reader(tokens, limits);
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            DatabaseProtocolException failure = await Fails(reader);

            Assert.Contains(property, failure.Message, StringComparison.Ordinal);
            Assert.Contains($"declared {declared} ", failure.Message, StringComparison.Ordinal);
            Assert.DoesNotContain(requested, length => length >= declared);
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }
    }

    public static TheoryData<string> Malformations => new() { "PlpOver", "PlpShort", "TimeScale", "CollationLength", "CutShort" };

    // Each malformation fails as a protocol error naming its fault, not as a misread value.
    [Theory]
    [MemberData(nameof(Malformations))]
    public async Task Malformed_tokens(string malformation)
    {
        ColumnSpec plp = new("p", T.BigVarBinary, Length: 0xFFFF);
        (TdsTokenBuilder tokens, string fault) = malformation switch
        {
            "PlpOver" => (new TdsTokenBuilder().ColMetadata(plp).Raw(PlpRow(total: 4, chunk: 10)), "PLP chunks exceed"),
            "PlpShort" => (new TdsTokenBuilder().ColMetadata(plp).Raw(PlpRow(total: 8, chunk: 3)), "PLP chunks fall short"),
            "TimeScale" => (new TdsTokenBuilder().ColMetadata(new ColumnSpec("t", T.TimeN, Scale: 8)), "a time scale of 8"),
            // A collation change whose new value is 4 bytes, not the 5 of a TDS collation.
            "CollationLength" => (
                new TdsTokenBuilder().Raw(TokenType.EnvChange, 7, 0, 7, 4, 1, 2, 3, 4, 0),
                "a collation is not 5 bytes"
            ),
            // An ENVCHANGE of one byte: a database change whose names are missing.
            _ => (new TdsTokenBuilder().Raw(TokenType.EnvChange, 1, 0, 1), "it is cut short"),
        };

        DatabaseProtocolException failure = await Fails(Reader(tokens));
        Assert.Contains("malformed", failure.Message, StringComparison.Ordinal);
        Assert.Contains(fault, failure.Message, StringComparison.Ordinal);
    }

    // A ROW of one PLP column: its declared total, then one chunk of the given length and the terminator.
    private static byte[] PlpRow(long total, int chunk)
    {
        byte[] row = new byte[1 + 8 + 4 + chunk + 4];
        row[0] = 0xD1;
        BinaryPrimitives.WriteInt64LittleEndian(row.AsSpan(1), total);
        BinaryPrimitives.WriteInt32LittleEndian(row.AsSpan(9), chunk);
        return row;
    }

    [Fact]
    public async Task A_row_that_spills_rents_at_most_MaxRowBytes()
    {
        const int cap = 100_000;
        byte[] value = [.. Enumerable.Range(0, cap - 4).Select(i => (byte)i)];
        TokenReader reader = Reader(
            new TdsTokenBuilder()
                .ColMetadata(new ColumnSpec("a", T.Int4), new ColumnSpec("p", T.BigVarBinary, Length: 0xFFFF))
                .NbcRow(new byte[] { 1, 2, 3, 4 }, TdsTokenBuilder.Plp(value))
                .Done(0, 0),
            new DatabaseLimits { MaxRowBytes = cap }
        );
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            Assert.Equal(TokenType.ColMetadata, await reader.NextTokenAsync());
            Assert.True(await reader.NextRowAsync());
            Assert.True(reader.Field(0).SequenceEqual(new byte[] { 1, 2, 3, 4 }));
            Assert.True(reader.Field(1).SequenceEqual(value));
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }

        Assert.DoesNotContain(requested, length => length > cap);
    }

    // A long text-pointer field is copied out in slices: neither the packet buffer nor the side buffer is ever asked
    // for more than MaxRowBytes, whether the field comes first or follows a PLP field that spilled the row.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_long_field_rents_at_most_MaxRowBytes(bool afterSpill)
    {
        const int cap = 100_000;
        ColumnSpec image = new("i", T.Image, Length: int.MaxValue);
        ColumnSpec plp = new("p", T.BigVarBinary, Length: 0xFFFF);
        byte[] head = [1, 2, 3, 4];
        byte[] value = [.. Enumerable.Range(0, cap - head.Length).Select(i => (byte)(i * 7))];
        TdsTokenBuilder tokens = afterSpill
            ? new TdsTokenBuilder().ColMetadata(plp, image).Row(TdsTokenBuilder.Plp(head), value).Done(0, 0)
            : new TdsTokenBuilder().ColMetadata(new ColumnSpec("a", T.Int4), image).Row(head, value).Done(0, 0);
        TokenReader reader = Reader(tokens, new DatabaseLimits { MaxRowBytes = cap });
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            Assert.Equal(TokenType.ColMetadata, await reader.NextTokenAsync());
            Assert.True(await reader.NextRowAsync());
            Assert.True(reader.Field(0).SequenceEqual(head));
            Assert.True(reader.Field(1).SequenceEqual(value));
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }

        Assert.DoesNotContain(requested, length => length > cap);
    }

    // The names a column's metadata carries only to be skipped (TEXT, NTEXT and IMAGE table-name parts, the XML schema
    // and the UDT names) are stepped past a slice at a time: at their largest declared sizes (255 parts of 65,535
    // characters, about 33 MB, for a text column) the read buffer is never asked for more than MaxRowBytes.
    [Theory]
    [InlineData("text")]
    [InlineData("xml")]
    [InlineData("udt")]
    public async Task Skipped_metadata_names_rent_at_most_MaxRowBytes(string kind)
    {
        const int cap = 100_000;
        string shortName = new('s', 255);
        string longName = new('l', 65_535);
        (ColumnSpec column, object value) = kind switch
        {
            "text" => (
                new ColumnSpec("t", T.Text, Length: int.MaxValue, TableName: [.. Enumerable.Repeat(longName, 255)]),
                (object)"abc"u8.ToArray()
            ),
            "xml" => (
                new ColumnSpec("x", T.Xml, XmlSchema: (shortName, shortName, longName)),
                TdsTokenBuilder.Plp(Encoding.Unicode.GetBytes("<a/>"))
            ),
            _ => (
                new ColumnSpec("u", T.Udt, Length: 0xFFFF, Udt: (shortName, shortName, shortName, longName)),
                TdsTokenBuilder.Plp(new byte[] { 9, 8, 7 })
            ),
        };
        TokenReader reader = Reader(
            new TdsTokenBuilder()
                .ColMetadata(column, new ColumnSpec("b", T.Int4))
                .Row(value, new byte[] { 1, 2, 3, 4 })
                .Done(0, 0),
            new DatabaseLimits { MaxRowBytes = cap }
        );
        var requested = new List<long>();
        DatabaseBuffers.RequestedForTests = requested.Add;
        try
        {
            Assert.Equal(TokenType.ColMetadata, await reader.NextTokenAsync());
            Assert.Equal([column.Name, "b"], reader.Columns.Select(c => c.Name));
            Assert.True(await reader.NextRowAsync());
            Assert.True(reader.Field(1).SequenceEqual(new byte[] { 1, 2, 3, 4 }));
        }
        finally
        {
            DatabaseBuffers.RequestedForTests = null;
        }

        Assert.DoesNotContain(requested, length => length > cap);
    }

    [Fact]
    public async Task Largest_sspi_token_reads_and_unknown_tokens_fail()
    {
        // An SSPI token's length is two bytes, so 65,535 is the most it can declare: under the fixed 64 KiB cap.
        TokenReader reader = Reader(new TdsTokenBuilder().Sspi(new byte[65_535]).Done(0, 0));
        Assert.Equal(TokenType.Sspi, await reader.NextTokenAsync());
        Assert.Equal(65_535, reader.SspiData.Length);

        DatabaseProtocolException unknown = await Fails(Reader(new TdsTokenBuilder().Raw(0x42, 0, 0)));
        Assert.Contains("0x42", unknown.Message, StringComparison.Ordinal);

        DatabaseProtocolException unknownType = await Fails(
            Reader(new TdsTokenBuilder().Raw(TokenType.ColMetadata, 1, 0, 0, 0, 0, 0, 1, 0, 0x99))
        );
        Assert.Contains("0x99", unknownType.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Envchange_types()
    {
        byte[] routing = [TokenType.EnvChange, 12, 0, EnvChangeType.Routing, 7, 0, 0, 0x99, 0x05, 1, 0, (byte)'h', 0, 0, 0];
        TokenReader reader = Reader(
            new TdsTokenBuilder()
                .EnvChange(EnvChangeType.EnlistDtcTransaction, [1, 2], [])
                .EnvChange(EnvChangeType.DefectTransaction, [3], [])
                .EnvChange(EnvChangeType.PromoteTransaction, [4, 5, 6], [])
                .EnvChange(EnvChangeType.TransactionManagerAddress, [7], [])
                .EnvChange(EnvChangeType.UserInstance, "instance", "")
                .EnvChange(EnvChangeType.ResetAck, [], [])
                .EnvChange(EnvChangeType.BeginTransaction, BitConverter.GetBytes(0x1122334455667788L), [])
                .Raw(routing)
                .Done(0, 0)
        );

        foreach (byte type in new[] { (byte)11, (byte)12, (byte)15, (byte)16 })
        {
            Assert.Equal(TokenType.EnvChange, await reader.NextTokenAsync());
            Assert.Equal(type, reader.EnvChange.Type);
            Assert.True(reader.EnvChange.Unsupported);
        }

        Assert.Equal(TokenType.EnvChange, await reader.NextTokenAsync());
        Assert.Equal(EnvChangeType.ResetAck, reader.EnvChange.Type);
        Assert.False(reader.EnvChange.Unsupported);
        await reader.NextTokenAsync();
        Assert.Equal(EnvChangeType.BeginTransaction, reader.EnvChange.Type);
        Assert.Equal(0x1122334455667788L, reader.EnvChange.NewTransaction);
        await reader.NextTokenAsync();
        Assert.Equal(EnvChangeType.Routing, reader.EnvChange.Type);
        Assert.Equal(TokenType.Done, await reader.NextTokenAsync());
    }

    [Fact]
    public async Task Rows_allocate_nothing_after_the_first()
    {
        var tokens = new TdsTokenBuilder().ColMetadata(new("a", T.Int4), new("b", T.Int4), new("c", T.Int4));
        for (int i = 0; i < 1_000; i++)
        {
            tokens.Row(i, 2 * i, 3 * i);
        }

        TokenReader reader = Reader(tokens.Done(DoneStatus.Count, 1_000, 0xC1));
        await reader.NextTokenAsync();
        Assert.True(await reader.NextRowAsync());
        long sum = BinaryPrimitives.ReadInt32LittleEndian(reader.Field(2));
        int rows = 1;

        long before = GC.GetAllocatedBytesForCurrentThread();
        while (await reader.NextRowAsync())
        {
            sum +=
                BinaryPrimitives.ReadInt32LittleEndian(reader.Field(0))
                + BinaryPrimitives.ReadInt32LittleEndian(reader.Field(1))
                + BinaryPrimitives.ReadInt32LittleEndian(reader.Field(2));
            rows++;
        }

        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;

        // Per-row allocation is measured in Release only: Debug builds compile async state machines as classes.
        if (!Postgres.ReaderTests.IsDebugBuild)
        {
            Assert.Equal(0, allocated);
        }

        Assert.Equal(1_000, rows);
        Assert.Equal(6L * (999L * 1_000 / 2), sum);
        Assert.Equal(TokenType.Done, reader.Token);
    }
}

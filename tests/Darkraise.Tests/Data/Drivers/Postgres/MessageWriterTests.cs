using Darkraise.Data.Drivers.Postgres.Protocol;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class MessageWriterTests
{
    [Fact]
    public void Writes_the_documented_layouts()
    {
        using var writer = new MessageWriter();

        writer.WriteParse("", "SELECT $1", [23u]);
        writer.BeginBind("", "", [1], 1);
        writer.WriteBindValue([0, 0, 0, 42]);
        writer.EndBind([1]);
        writer.WriteDescribe((byte)'P', "");
        writer.WriteExecute("", 0);
        writer.WriteSync();

        byte[] expected =
        [
            // Parse: 'P', length 21, "" name, "SELECT $1", one parameter type, oid 23.
            (byte)'P',
            0,
            0,
            0,
            21,
            0,
            (byte)'S',
            (byte)'E',
            (byte)'L',
            (byte)'E',
            (byte)'C',
            (byte)'T',
            (byte)' ',
            (byte)'$',
            (byte)'1',
            0,
            0,
            1,
            0,
            0,
            0,
            23,
            // Bind: 'B', length 24, "" portal, "" statement, one format (binary), one value of 4 bytes, one result format (binary).
            (byte)'B',
            0,
            0,
            0,
            24,
            0,
            0,
            0,
            1,
            0,
            1,
            0,
            1,
            0,
            0,
            0,
            4,
            0,
            0,
            0,
            42,
            0,
            1,
            0,
            1,
            // Describe portal "": 'D', length 6.
            (byte)'D',
            0,
            0,
            0,
            6,
            (byte)'P',
            0,
            // Execute portal "", no row limit: 'E', length 9.
            (byte)'E',
            0,
            0,
            0,
            9,
            0,
            0,
            0,
            0,
            0,
            // Sync: 'S', length 4.
            (byte)'S',
            0,
            0,
            0,
            4,
        ];
        Assert.Equal(expected, writer.Written.ToArray());
    }

    [Fact]
    public void Writes_the_startup_and_untyped_requests()
    {
        using var writer = new MessageWriter();

        writer.WriteStartupMessage([new("user", "u"), new("database", "d")]);
        writer.WriteSslRequest();
        writer.WriteCancelRequest(7, [1, 2, 3, 4]);
        writer.WriteTerminate();

        byte[] expected =
        [
            // StartupMessage: length 27, protocol 3.0, user=u, database=d, terminator.
            0,
            0,
            0,
            27,
            0,
            3,
            0,
            0,
            (byte)'u',
            (byte)'s',
            (byte)'e',
            (byte)'r',
            0,
            (byte)'u',
            0,
            (byte)'d',
            (byte)'a',
            (byte)'t',
            (byte)'a',
            (byte)'b',
            (byte)'a',
            (byte)'s',
            (byte)'e',
            0,
            (byte)'d',
            0,
            0,
            // SSLRequest: length 8, code 80877103.
            0,
            0,
            0,
            8,
            0x04,
            0xD2,
            0x16,
            0x2F,
            // CancelRequest: length 16, code 80877102, process 7, key.
            0,
            0,
            0,
            16,
            0x04,
            0xD2,
            0x16,
            0x2E,
            0,
            0,
            0,
            7,
            1,
            2,
            3,
            4,
            // Terminate.
            (byte)'X',
            0,
            0,
            0,
            4,
        ];
        Assert.Equal(expected, writer.Written.ToArray());
    }

    [Fact]
    public void Writes_the_authentication_responses()
    {
        using var writer = new MessageWriter();

        writer.WritePasswordMessage("pw");
        writer.WriteSaslInitialResponse("SCRAM-SHA-256", [(byte)'n']);
        writer.WriteSaslResponse([(byte)'c']);

        byte[] expected =
        [
            (byte)'p',
            0,
            0,
            0,
            7,
            (byte)'p',
            (byte)'w',
            0,
            (byte)'p',
            0,
            0,
            0,
            23,
            (byte)'S',
            (byte)'C',
            (byte)'R',
            (byte)'A',
            (byte)'M',
            (byte)'-',
            (byte)'S',
            (byte)'H',
            (byte)'A',
            (byte)'-',
            (byte)'2',
            (byte)'5',
            (byte)'6',
            0,
            0,
            0,
            0,
            1,
            (byte)'n',
            (byte)'p',
            0,
            0,
            0,
            5,
            (byte)'c',
        ];
        Assert.Equal(expected, writer.Written.ToArray());
    }

    public static TheoryData<string, string> Unwritable =>
        new()
        {
            { "message length", "2147483647 bytes" },
            { "parse parameters", "65535 parameters" },
            { "bind parameters", "65535 parameters" },
            { "sql text", "U+0000" },
            { "query text", "U+0000" },
            { "statement name", "U+0000" },
            { "startup value", "U+0000" },
            { "password", "U+0000" },
            { "lone surrogate", "UTF-16" },
        };

    [Theory]
    [MemberData(nameof(Unwritable))]
    public void Rejects_what_the_wire_cannot_carry(string fault, string limit)
    {
        using var writer = new MessageWriter();

        Action write = fault switch
        {
            "message length" => () => MessageWriter.CheckLength(int.MaxValue + 1L),
            "parse parameters" => () => writer.WriteParse("", "SELECT 1", new uint[65_536]),
            "bind parameters" => () => writer.BeginBind("", "", [], 65_536),
            "sql text" => () => writer.WriteParse("", "SELECT 1\0", []),
            "query text" => () => writer.WriteQuery("SELECT\0 1"),
            "statement name" => () => writer.WriteParse("s\0", "SELECT 1", []),
            "startup value" => () => writer.WriteStartupMessage([new("user", "a\0b")]),
            "password" => () => writer.WritePasswordMessage("secret\0"),
            _ => () => writer.WriteQuery("SELECT '\uD800'"),
        };

        ArgumentException failure = Assert.Throws<ArgumentException>(write);
        Assert.Contains(limit, failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", failure.Message, StringComparison.Ordinal);
        Assert.Null(failure.InnerException);
        Assert.Equal(0, writer.Written.Length);
    }

    [Fact]
    public void A_cleared_writer_has_no_open_bind()
    {
        using var writer = new MessageWriter();
        writer.BeginBind("", "", [], 1);
        Assert.Throws<ArgumentOutOfRangeException>(() => writer.WriteBindValue(-1));

        writer.Clear();

        Assert.Throws<InvalidOperationException>(writer.WriteBindNull);
        Assert.Equal(0, writer.Written.Length);
    }

    [Fact]
    public void Grows_and_shrinks_its_buffer()
    {
        using var writer = new MessageWriter();
        string sql = new('x', 100_000);

        writer.WriteQuery(sql);
        Assert.Equal(1 + 4 + 100_001, writer.Written.Length);

        writer.Reset();
        Assert.Equal(0, writer.Written.Length);
        Assert.Equal(MessageWriter.InitialBufferSize, writer.Capacity);
    }
}

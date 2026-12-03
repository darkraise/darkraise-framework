using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class ArrayTests
{
    private const uint Int4Array = 1007;
    private const uint TimestampArray = 1115;
    private const uint TimestamptzArray = 1185;

    [Fact]
    public void Writes_one_dimension_with_nulls()
    {
        (uint oid, byte[]? encoded) = CodecTests.Encode(p => p.AddArray<int?>([1, null, 3]));

        Assert.Equal(Int4Array, oid);
        Assert.Equal(
            "00000001" + "00000001" + "00000017" + "00000003" + "00000001" + "0000000400000001" + "FFFFFFFF" + "0000000400000003",
            Convert.ToHexString(encoded!)
        );
        Assert.Equal(
            "00000001" + "00000000" + "00000019" + "00000001" + "00000001" + "00000001" + "61",
            Convert.ToHexString(CodecTests.Encode(p => p.AddArray<string>(["a"])).Value!)
        );
        Assert.Equal(
            "00000000" + "00000000" + "00000017",
            Convert.ToHexString(CodecTests.Encode(p => p.AddArray<int>([])).Value!)
        );
    }

    [Fact]
    public async Task Rejects_unsupported_types_and_oversize()
    {
        var parameters = new PostgresParameterWriter(new DatabaseLimits());
        Assert.Throws<NotSupportedException>(() => parameters.AddArray<object>([1]));
        Assert.Throws<NotSupportedException>(() => parameters.AddArray<uint>([1u]));
        Assert.Throws<ArgumentException>(() => parameters.AddArray<string>(["a", "b" + (char)0xD800]));
        Assert.Equal(0, parameters.Count);

        int writes = 0;
        var options = new PostgresSourceOptions
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            Limits = new DatabaseLimits { MaxArrayLength = 2 },
            WriteObserver = _ => writes++,
        };
        byte[] answer = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", 23, 4)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(5)),
            Backend.Message('C', Backend.CString("SELECT 1")),
            Backend.Message('Z', [(byte)'I'])
        );
        await using PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(answer), options);

        DatabaseCommand oversize = connection.CreateCommand("SELECT unnest($1)");
        ArgumentException refused = Assert.Throws<ArgumentException>(() => oversize.Parameters.AddArray<int>([1, 2, 3]));
        Assert.Contains("MaxArrayLength", refused.Message, StringComparison.Ordinal);
        Assert.Contains("2", refused.Message, StringComparison.Ordinal);
        Assert.Contains("3", refused.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("server", refused.Message, StringComparison.Ordinal);
        Assert.Equal(0, writes);
        oversize.Parameters.AddArray<int>([1, 2]);

        DatabaseCommand next = connection.CreateCommand("SELECT $1");
        next.Parameters.Add(5);
        await using RowReader reader = await next.ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        Assert.Equal(5, reader.GetInt32(0));
        Assert.Equal(1, writes);
    }

    [Fact]
    public void DateTime_arrays_pick_their_type()
    {
        var utc = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        var unspecified = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Unspecified);
        var local = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Local);

        Assert.Equal(TimestamptzArray, CodecTests.Encode(p => p.AddArray<DateTime>([utc, utc])).Oid);
        Assert.Equal(TimestamptzArray, CodecTests.Encode(p => p.AddArray<DateTime>([])).Oid);
        Assert.Equal(TimestamptzArray, CodecTests.Encode(p => p.AddArray<DateTime?>([null])).Oid);
        Assert.Equal(TimestampArray, CodecTests.Encode(p => p.AddArray<DateTime>([unspecified, unspecified])).Oid);
        Assert.Equal(TimestampArray, CodecTests.Encode(p => p.AddArray<DateTime?>([null, unspecified])).Oid);

        var parameters = new PostgresParameterWriter(new DatabaseLimits());
        Assert.Throws<ArgumentException>(() => parameters.AddArray<DateTime>([utc, unspecified]));
        Assert.Throws<ArgumentException>(() => parameters.AddArray<DateTime?>([unspecified, null, utc]));
        ArgumentException withLocal = Assert.Throws<ArgumentException>(() => parameters.AddArray<DateTime>([utc, local]));
        Assert.Contains("ToUniversalTime", withLocal.Message, StringComparison.Ordinal);
        Assert.Equal(0, parameters.Count);
    }
}

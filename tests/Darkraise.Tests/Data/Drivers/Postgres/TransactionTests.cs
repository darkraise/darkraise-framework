using System.Buffers.Binary;
using System.Data;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class TransactionTests
{
    private const int Int4 = 23;

    [Fact]
    public async Task Begin_is_pipelined_with_the_first_command()
    {
        var stream = new ScriptedStream(
            Backend.Join(
                Tag("BEGIN"),
                Ready('T'),
                Selected('T'),
                Tag("COMMIT"),
                Ready('I'),
                Tag("BEGIN"),
                Ready('T'),
                Selected('T'),
                Tag("ROLLBACK"),
                Ready('I')
            )
        );
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        DatabaseTransaction committed = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Empty(writes);
        Assert.Equal(7, await ValueAsync(connection));
        Assert.Single(writes);
        Assert.Equal("BEGIN ISOLATION LEVEL READ COMMITTED", QueryText(writes[0]));
        Assert.Equal((byte)'P', writes[0][MessageLength(writes[0], 0)]);
        await committed.CommitAsync();
        Assert.Equal("COMMIT", QueryText(writes[1]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => committed.CommitAsync().AsTask());

        DatabaseTransaction disposed = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        await using (disposed)
        {
            Assert.Equal(2, writes.Count);
            Assert.Equal(7, await ValueAsync(connection));
            Assert.Equal("BEGIN", QueryText(writes[2]));
        }

        Assert.Equal("ROLLBACK", QueryText(writes[3]));
        Assert.Equal(4, writes.Count);

        DatabaseTransaction unused = await connection.BeginTransactionAsync(IsolationLevel.Serializable);
        await unused.CommitAsync();
        Assert.Equal(4, writes.Count);
    }

    [Fact]
    public async Task A_begin_error_surfaces_on_the_first_command()
    {
        var stream = new ScriptedStream(Backend.Join(Error("25001"), Ready('I'), Selected('I'), Selected('I')));
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() => ValueAsync(connection));
        Assert.Equal("25001", failure.SqlState);
        Assert.Equal("BEGIN ISOLATION LEVEL REPEATABLE READ", QueryText(writes[0]));

        await Assert.ThrowsAsync<DatabaseException>(() => transaction.CommitAsync().AsTask());
        Assert.Single(writes);

        Assert.Equal(7, await ValueAsync(connection));
        Assert.Equal(2, writes.Count);
        Assert.Equal((byte)'P', writes[1][0]);
    }

    [Fact]
    public async Task Unsupported_levels_throw_before_io()
    {
        var stream = new ScriptedStream([]);
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        await Assert.ThrowsAsync<NotSupportedException>(() => connection.BeginTransactionAsync(IsolationLevel.Snapshot).AsTask());
        await Assert.ThrowsAsync<NotSupportedException>(() => connection.BeginTransactionAsync(IsolationLevel.Chaos).AsTask());
        Assert.Empty(writes);
    }

    [Fact]
    public async Task Commit_of_a_failed_transaction_throws()
    {
        var stream = new ScriptedStream(
            Backend.Join(Tag("BEGIN"), Ready('T'), Error("42P01"), Ready('E'), Tag("ROLLBACK"), Ready('I'))
        );
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await Assert.ThrowsAsync<DatabaseServerException>(() => ValueAsync(connection));
        DatabaseException failure = await Assert.ThrowsAsync<DatabaseException>(() => transaction.CommitAsync().AsTask());
        Assert.Contains("rolled back", failure.Message, StringComparison.Ordinal);
        Assert.Equal("COMMIT", QueryText(writes[1]));
        Assert.Equal((byte)'I', connection.TransactionStatus);
    }

    private static async Task<int> ValueAsync(PostgresConnection connection)
    {
        await using RowReader reader = await connection.CreateCommand("SELECT a").ExecuteReaderAsync();
        Assert.True(await reader.ReadAsync());
        return reader.GetInt32(0);
    }

    private static PostgresSourceOptions Options(List<byte[]> writes) =>
        new()
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            MaxAutoPrepare = 0,
            WriteObserver = bytes => writes.Add(bytes.ToArray()),
        };

    // The text of the simple Query that opens the write.
    private static string QueryText(byte[] write)
    {
        Assert.Equal((byte)'Q', write[0]);
        int end = Array.IndexOf(write, (byte)0, 5);
        Assert.Equal(MessageLength(write, 0), end + 1);
        return Encoding.UTF8.GetString(write, 5, end - 5);
    }

    private static int MessageLength(byte[] write, int at) => 1 + BinaryPrimitives.ReadInt32BigEndian(write.AsSpan(at + 1));

    private static byte[] Selected(char status) =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(7)),
            Tag("SELECT 1"),
            Ready(status)
        );

    private static byte[] Tag(string tag) => Backend.Message('C', Backend.CString(tag));

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] Error(string code) =>
        Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', code), ('M', "failed")));
}

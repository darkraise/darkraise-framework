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
            Backend.Join(Begun(), Selected('T'), Tag("COMMIT"), Ready('I'), Begun(), Selected('T'), Tag("ROLLBACK"), Ready('I'))
        );
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        DatabaseTransaction committed = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Empty(writes);
        Assert.Equal(7, await ValueAsync(connection));
        List<(char Type, byte[] Body)> sent = Messages(Assert.Single(writes));
        Assert.Equal("PBEPBDES", string.Concat(sent.Select(m => m.Type)));
        Assert.Equal("BEGIN ISOLATION LEVEL READ COMMITTED", ParseText(sent[0].Body));
        await committed.CommitAsync();
        Assert.Equal("COMMIT", QueryText(writes[1]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => committed.CommitAsync().AsTask());

        DatabaseTransaction disposed = await connection.BeginTransactionAsync(IsolationLevel.Unspecified);
        await using (disposed)
        {
            Assert.Equal(2, writes.Count);
            Assert.Equal(7, await ValueAsync(connection));
            Assert.Equal("BEGIN", ParseText(Messages(writes[2])[0].Body));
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
        // SELECT a runs twice and is prepared (Auto Prepare Min Usages 2); the transaction's first SELECT b is b's second
        // run, so it is prepared too and evicts a (Max Auto Prepare 1): a's Close leads the pipeline.
        var stream = new ScriptedStream(
            Backend.Join(Selected('I'), Preparing('I'), Selected('I'), Backend.Message('3'), Error("25001"), Ready('I'))
        );
        var writes = new List<byte[]>();
        PostgresSourceOptions options = Options(writes);
        options.MaxAutoPrepare = 1;
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, options);
        Assert.Equal(7, await ValueAsync(connection, "SELECT a"));
        Assert.Equal(7, await ValueAsync(connection, "SELECT a"));
        Assert.Equal(7, await ValueAsync(connection, "SELECT b"));
        writes.Clear();

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        DatabaseServerException failure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            ValueAsync(connection, "SELECT b")
        );
        Assert.Equal("25001", failure.SqlState);
        Assert.False(failure.OutcomeUnknown);
        Assert.Null(failure.StatementIndex);
        List<(char Type, byte[] Body)> sent = Messages(Assert.Single(writes));
        Assert.Equal("CPBEPDBES", string.Concat(sent.Select(m => m.Type)));
        Assert.Equal("", CString(sent[1].Body, 0));
        Assert.Equal("BEGIN ISOLATION LEVEL REPEATABLE READ", ParseText(sent[1].Body));
        Assert.Equal("SELECT b", ParseText(sent[4].Body));
        Assert.False(connection.IsBroken);
        await transaction.RollbackAsync();
        Assert.Single(writes);

        // In a batch the BEGIN's error belongs to no statement.
        var batchStream = new ScriptedStream(Backend.Join(Error("25001"), Ready('I')));
        await using PostgresConnection batchConnection = PostgresConnection.ForStream(batchStream, Options([]));
        DatabaseTransaction batched = await batchConnection.BeginTransactionAsync(IsolationLevel.RepeatableRead);
        DatabaseBatch batch = batchConnection.CreateBatch();
        batch.Add("SELECT a");
        batch.Add("SELECT b");
        DatabaseServerException batchFailure = await Assert.ThrowsAsync<DatabaseServerException>(() =>
            batch.ExecuteAsync().AsTask()
        );
        Assert.Equal("25001", batchFailure.SqlState);
        Assert.Null(batchFailure.StatementIndex);
        Assert.False(batchConnection.IsBroken);
        await batched.RollbackAsync();
    }

    [Fact]
    public async Task The_send_counts_only_the_statements_ready()
    {
        var stream = new ScriptedStream(
            Backend.Join(
                Begun(),
                Selected('T'),
                Tag("ROLLBACK"),
                Ready('I'),
                Selected('I'),
                Tag("SET"),
                Ready('I'),
                Begun(),
                Selected('T'),
                Tag("ROLLBACK"),
                Ready('I')
            )
        );
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options([]));

        DatabaseTransaction alone = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Equal(7, await ValueAsync(connection));
        Assert.Equal(1, connection.LastExpectedReadyForTests);
        await alone.RollbackAsync();

        Assert.Equal(7, await ValueAsync(connection));
        Assert.True(await connection.ReturnToIdleAsync());
        DatabaseTransaction afterReset = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        Assert.Equal(7, await ValueAsync(connection));
        Assert.Equal(2, connection.LastExpectedReadyForTests);
        await afterReset.RollbackAsync();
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
        var stream = new ScriptedStream(Backend.Join(Begun(), Error("42P01"), Ready('E'), Tag("ROLLBACK"), Ready('I')));
        var writes = new List<byte[]>();
        await using PostgresConnection connection = PostgresConnection.ForStream(stream, Options(writes));

        DatabaseTransaction transaction = await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        await Assert.ThrowsAsync<DatabaseServerException>(() => ValueAsync(connection));
        DatabaseException failure = await Assert.ThrowsAsync<DatabaseException>(() => transaction.CommitAsync().AsTask());
        Assert.Contains("rolled back", failure.Message, StringComparison.Ordinal);
        Assert.Equal("COMMIT", QueryText(writes[1]));
        Assert.Equal((byte)'I', connection.TransactionStatus);
    }

    private static async Task<int> ValueAsync(PostgresConnection connection, string sql = "SELECT a")
    {
        await using RowReader reader = await connection.CreateCommand(sql).ExecuteReaderAsync();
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

    // The frontend messages of one write, in order.
    private static List<(char Type, byte[] Body)> Messages(byte[] write)
    {
        var messages = new List<(char Type, byte[] Body)>();
        for (int at = 0; at < write.Length; at += MessageLength(write, at))
        {
            messages.Add(((char)write[at], write.AsSpan(at + 5, MessageLength(write, at) - 5).ToArray()));
        }

        return messages;
    }

    // The statement text of a Parse body, after its statement name.
    private static string ParseText(byte[] body) => CString(body, Array.IndexOf(body, (byte)0) + 1);

    private static string CString(byte[] body, int start) =>
        Encoding.UTF8.GetString(body, start, Array.IndexOf(body, (byte)0, start) - start);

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

    private static byte[] Preparing(char status) =>
        Backend.Join(
            Backend.Message('1'),
            Backend.Message('t', Backend.Int16(0)),
            Backend.Message('T', Backend.Int16(1), Backend.Column("a", Int4, 4)),
            Backend.Message('2'),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(7)),
            Tag("SELECT 1"),
            Ready(status)
        );

    // The extended-protocol BEGIN's answer: ParseComplete, BindComplete, CommandComplete.
    private static byte[] Begun() => Backend.Join(Backend.Message('1'), Backend.Message('2'), Tag("BEGIN"));

    private static byte[] Tag(string tag) => Backend.Message('C', Backend.CString(tag));

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] Error(string code) =>
        Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', code), ('M', "failed")));
}

using System.Buffers.Binary;
using System.Data;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

// Scripts run through the simple-query protocol over a scripted stream whose answer is fixed up front; each test's
// answer lists, in order, what the server sends for every Query the client writes.
public sealed class ScriptTests
{
    private const string Reset =
        "SET SESSION AUTHORIZATION DEFAULT; RESET ALL; CLOSE ALL; UNLISTEN *; SELECT pg_advisory_unlock_all(); DISCARD SEQUENCES; DISCARD TEMP";

    [Fact]
    public async Task Sums_counts_of_every_result()
    {
        byte[] answer = Backend.Join(
            Complete("UPDATE 2"),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", 23, -1)),
            Row(1),
            Row(2),
            Complete("SELECT 2"),
            Complete("INSERT 0 3"),
            Complete("SET"),
            Ready('I'),
            Complete("SELECT 1"),
            Ready('I')
        );
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            Assert.Equal(7, await connection.ExecuteScriptAsync("UPDATE a; SELECT b; INSERT c; SET d", CancellationToken.None));
            Assert.Equal(1, await connection.ExecuteScriptAsync("SELECT 1", CancellationToken.None));
        }

        Assert.Equal(
            ["UPDATE a; SELECT b; INSERT c; SET d", "SELECT 1"],
            Messages(stream.Written).Where(m => m.Type == 'Q').Select(m => Text(m.Body))
        );
    }

    [Fact]
    public async Task Sends_pending_reset_first()
    {
        byte[] answer = Backend.Join(
            Complete("SELECT 0"),
            Ready('I'),
            Complete("SET"),
            Complete("RESET"),
            Complete("CLOSE CURSOR ALL"),
            Complete("UNLISTEN"),
            Backend.Message('T', Backend.Int16(1), Backend.Column("pg_advisory_unlock_all", 2278, -1)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(-1)),
            Complete("SELECT 1"),
            Complete("DISCARD SEQUENCES"),
            Complete("DISCARD TEMP"),
            Ready('I'),
            Complete("DELETE 4"),
            Ready('I')
        );
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await connection.ExecuteScriptAsync("SELECT 0", CancellationToken.None);
            Assert.True(await connection.ReturnToIdleAsync());
            int before = Messages(stream.Written).Count;

            Assert.Equal(4, await connection.ExecuteScriptAsync("DELETE FROM t", CancellationToken.None));

            List<(char Type, byte[] Body)> sent = Messages(stream.Written)[before..];
            Assert.Equal(['Q', 'Q'], sent.Select(m => m.Type));
            Assert.Equal(Reset, Text(sent[0].Body));
            Assert.Equal("DELETE FROM t", Text(sent[1].Body));
        }
    }

    [Fact]
    public async Task Sends_pending_begin_first()
    {
        byte[] answer = Backend.Join(Complete("BEGIN"), Ready('T'), Complete("UPDATE 1"), Ready('T'));
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);

            Assert.Equal(1, await connection.ExecuteScriptAsync("UPDATE t SET v = 1", CancellationToken.None));

            List<(char Type, byte[] Body)> sent = Messages(stream.Written);
            Assert.Equal(['Q', 'Q'], sent.Select(m => m.Type));
            Assert.StartsWith("BEGIN", Text(sent[0].Body), StringComparison.Ordinal);
            Assert.Equal("UPDATE t SET v = 1", Text(sent[1].Body));
            Assert.Equal((byte)'T', connection.TransactionStatus);
        }
    }

    [Fact]
    public async Task Cancelled_script_keeps_reset_pending()
    {
        byte[] answer = Backend.Join(
            Complete("SELECT 0"),
            Ready('I'),
            Complete("SET"),
            Complete("RESET"),
            Complete("CLOSE CURSOR ALL"),
            Complete("UNLISTEN"),
            Backend.Message('T', Backend.Int16(1), Backend.Column("pg_advisory_unlock_all", 2278, -1)),
            Backend.Message('D', Backend.Int16(1), Backend.Int32(-1)),
            Complete("SELECT 1"),
            Complete("DISCARD SEQUENCES"),
            Complete("DISCARD TEMP"),
            Ready('I'),
            Complete("DELETE 4"),
            Ready('I')
        );
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await connection.ExecuteScriptAsync("SELECT 0", CancellationToken.None);
            Assert.True(await connection.ReturnToIdleAsync());
            int before = Messages(stream.Written).Count;

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                connection.ExecuteScriptAsync("DELETE FROM t", new CancellationToken(canceled: true)).AsTask()
            );
            Assert.False(connection.IsBroken);
            Assert.Equal(before, Messages(stream.Written).Count);

            Assert.Equal(4, await connection.ExecuteScriptAsync("DELETE FROM t", CancellationToken.None));
            List<(char Type, byte[] Body)> sent = Messages(stream.Written)[before..];
            Assert.Equal(['Q', 'Q'], sent.Select(m => m.Type));
            Assert.Equal(Reset, Text(sent[0].Body));
        }
    }

    [Fact]
    public async Task Cancelled_script_keeps_begin_pending()
    {
        byte[] answer = Backend.Join(Complete("BEGIN"), Ready('T'), Complete("UPDATE 1"), Ready('T'));
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await connection.BeginTransactionAsync(IsolationLevel.ReadCommitted);

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                connection.ExecuteScriptAsync("UPDATE t SET v = 1", new CancellationToken(canceled: true)).AsTask()
            );
            Assert.False(connection.IsBroken);
            Assert.Empty(Messages(stream.Written));

            Assert.Equal(1, await connection.ExecuteScriptAsync("UPDATE t SET v = 1", CancellationToken.None));
            List<(char Type, byte[] Body)> sent = Messages(stream.Written);
            Assert.Equal(['Q', 'Q'], sent.Select(m => m.Type));
            Assert.StartsWith("BEGIN", Text(sent[0].Body), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Refuses_copy_in()
    {
        byte[] answer = Backend.Join(
            Backend.Message('G', [0], Backend.Int16(0)),
            Error("57014", "COPY from stdin failed: COPY FROM STDIN is not supported through a script."),
            Ready('I'),
            Complete("SELECT 1"),
            Ready('I')
        );
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.ExecuteScriptAsync("COPY t FROM STDIN", CancellationToken.None).AsTask()
            );

            // In a simple Query the server answers CopyFail with the Query's own ReadyForQuery; a Sync would add one.
            Assert.Equal(['Q', 'f'], Messages(stream.Written).Select(m => m.Type));
            Assert.False(connection.IsBroken);
            Assert.Equal(1, await connection.ExecuteScriptAsync("SELECT 1", CancellationToken.None));
        }
    }

    [Fact]
    public async Task Breaks_on_copy_out()
    {
        byte[] answer = Backend.Join(Backend.Message('H', [0], Backend.Int16(0)), Ready('I'));
        (PostgresConnection connection, _) = Connect(answer);
        await using (connection)
        {
            await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                connection.ExecuteScriptAsync("COPY t TO STDOUT", CancellationToken.None).AsTask()
            );
            Assert.True(connection.IsBroken);
        }
    }

    [Fact]
    public async Task Error_reads_to_ready()
    {
        byte[] answer = Backend.Join(
            Complete("CREATE TABLE"),
            Error("42601", "syntax error at or near \"x\""),
            Ready('I'),
            Complete("SELECT 1"),
            Ready('I')
        );
        (PostgresConnection connection, _) = Connect(answer);
        await using (connection)
        {
            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.ExecuteScriptAsync("CREATE TABLE a (); x", CancellationToken.None).AsTask()
            );
            Assert.Equal("42601", error.SqlState);
            Assert.False(connection.IsBroken);
            Assert.Equal(1, await connection.ExecuteScriptAsync("SELECT 1", CancellationToken.None));
        }
    }

    [Fact]
    public async Task Failed_reset_breaks_and_sends_no_script()
    {
        byte[] answer = Backend.Join(
            Complete("SELECT 0"),
            Ready('I'),
            Error("42501", "permission denied to set session authorization"),
            Ready('I')
        );
        (PostgresConnection connection, ScriptedStream stream) = Connect(answer);
        await using (connection)
        {
            await connection.ExecuteScriptAsync("SELECT 0", CancellationToken.None);
            Assert.True(await connection.ReturnToIdleAsync());
            int before = Messages(stream.Written).Count;

            DatabaseConnectionException error = await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                connection.ExecuteScriptAsync("DELETE FROM t", CancellationToken.None).AsTask()
            );

            Assert.StartsWith("The state reset sent ahead of the script failed", error.Message, StringComparison.Ordinal);
            Assert.Equal("42501", Assert.IsType<DatabaseServerException>(error.InnerException).SqlState);
            Assert.False(error.OutcomeUnknown);
            Assert.True(connection.IsBroken);
            // The previous renter's session state is never used: the reset went out, the script did not.
            List<(char Type, byte[] Body)> sent = Messages(stream.Written)[before..];
            Assert.Equal(Reset, Text(Assert.Single(sent).Body));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_script_that_may_commit_unseen_is_not_transient(bool unseen)
    {
        (PostgresConnection connection, _) = Connect(Backend.Join(Error("40P01", "deadlock detected"), Ready('I')));
        await using (connection)
        {
            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.ExecuteScriptAsync("CALL p()", unseen, CancellationToken.None).AsTask()
            );

            Assert.Equal(("40P01", unseen, !unseen), (error.SqlState, error.OutcomeUnknown, error.IsTransient));
            Assert.False(connection.IsBroken);
        }
    }

    [Fact]
    public async Task Fatal_error_breaks()
    {
        byte[] answer = Backend.Join(
            Complete("UPDATE 1"),
            Backend.Message(
                'E',
                Backend.Fields(
                    ('S', "FATAL"),
                    ('V', "FATAL"),
                    ('C', "57P01"),
                    ('M', "terminating connection due to administrator command")
                )
            )
        );
        (PostgresConnection connection, _) = Connect(answer);
        await using (connection)
        {
            DatabaseServerException error = await Assert.ThrowsAsync<DatabaseServerException>(() =>
                connection.ExecuteScriptAsync("UPDATE t SET v = 1; SELECT 1", CancellationToken.None).AsTask()
            );

            Assert.Equal("57P01", error.SqlState);
            Assert.True(connection.IsBroken);
        }
    }

    [Fact]
    public async Task Malformed_command_tag_breaks()
    {
        byte[] answer = Backend.Join(Backend.Message('C', "UPDATE 1"u8.ToArray()), Ready('I'), Complete("SELECT 1"), Ready('I'));
        (PostgresConnection connection, _) = Connect(answer);
        await using (connection)
        {
            await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                connection.ExecuteScriptAsync("UPDATE t SET v = 1", CancellationToken.None).AsTask()
            );

            Assert.True(connection.IsBroken);
        }
    }

    // The stream answers every read at once, so no read of the script waits for the server.
    [Fact]
    public async Task Cancelled_token_sends_cancel_while_replies_are_buffered()
    {
        byte[] answer = Backend.Join(
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", 23, -1)),
            Row(1),
            Row(2),
            Error("57014", "canceling statement due to user request"),
            Ready('I')
        );
        using var caller = new CancellationTokenSource();
        int cancels = 0;
        var options = new PostgresSourceOptions
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
            WriteObserver = written =>
            {
                if (written.Span[0] == (byte)'Q')
                {
                    caller.Cancel();
                }
            },
            BeforeCancelSend = _ =>
            {
                Interlocked.Increment(ref cancels);
                return Task.CompletedTask;
            },
        };
        await using PostgresConnection connection = PostgresConnection.ForStream(new ScriptedStream(answer), options);

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            connection.ExecuteScriptAsync("SELECT v FROM generate_series(1, 1000000) v", caller.Token).AsTask()
        );

        Assert.Equal(1, Volatile.Read(ref cancels));
        // A stream has no address to send the cancel to, so the answer cannot be trusted to end the command.
        Assert.True(connection.IsBroken);
    }

    [Fact]
    public async Task Invalid_ready_status_breaks()
    {
        byte[] answer = Backend.Join(Complete("SELECT 1"), Ready('X'), Complete("SELECT 1"), Ready('I'));
        (PostgresConnection connection, _) = Connect(answer);
        await using (connection)
        {
            await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                connection.ExecuteScriptAsync("SELECT 1", CancellationToken.None).AsTask()
            );

            Assert.True(connection.IsBroken);
        }
    }

    [Fact]
    public async Task Counts_past_int64_break()
    {
        byte[] answer = Backend.Join(Complete($"SELECT {long.MaxValue}"), Complete("SELECT 1"), Ready('I'));
        (PostgresConnection connection, _) = Connect(answer);
        await using (connection)
        {
            await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                connection.ExecuteScriptAsync("SELECT a; SELECT b", CancellationToken.None).AsTask()
            );

            Assert.True(connection.IsBroken);
        }
    }

    [Fact]
    public async Task Empty_query_counts_zero()
    {
        byte[] answer = Backend.Join(Backend.Message('I'), Ready('I'));
        (PostgresConnection connection, _) = Connect(answer);
        await using (connection)
        {
            Assert.Equal(0, await connection.ExecuteScriptAsync(" ", CancellationToken.None));
        }
    }

    private static (PostgresConnection Connection, ScriptedStream Stream) Connect(byte[] answer)
    {
        var stream = new ScriptedStream(answer);
        var options = new PostgresSourceOptions
        {
            Host = "127.0.0.1",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
        };
        return (PostgresConnection.ForStream(stream, options), stream);
    }

    private static byte[] Complete(string tag) => Backend.Message('C', Backend.CString(tag));

    private static byte[] Row(int value) => Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(value));

    private static byte[] Ready(char status) => Backend.Message('Z', [(byte)status]);

    private static byte[] Error(string code, string message) =>
        Backend.Message('E', Backend.Fields(('S', "ERROR"), ('V', "ERROR"), ('C', code), ('M', message)));

    private static string Text(byte[] body) => Encoding.UTF8.GetString(body.AsSpan(0, body.Length - 1));

    // The frontend messages written, each as its type and body.
    private static List<(char Type, byte[] Body)> Messages(byte[] written)
    {
        var messages = new List<(char, byte[])>();
        for (int position = 0; position < written.Length; )
        {
            int length = BinaryPrimitives.ReadInt32BigEndian(written.AsSpan(position + 1));
            messages.Add(((char)written[position], written.AsSpan(position + 5, length - 4).ToArray()));
            position += 1 + length;
        }

        return messages;
    }
}

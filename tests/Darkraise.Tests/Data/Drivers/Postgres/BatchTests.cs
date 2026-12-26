using System.Diagnostics;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class BatchTests
{
    private const int TextOid = 25;

    [Fact]
    public async Task Large_batches_do_not_deadlock()
    {
        const int statements = 64;
        const int rowsPerStatement = 32;
        byte[] value = Encoding.ASCII.GetBytes(new string('v', 1024 - 11));
        byte[] row = Backend.Message('D', Backend.Int16(1), Backend.Int32(value.Length), value);
        byte[] answer = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", TextOid, -1)),
            Backend.Join([.. Enumerable.Repeat(row, rowsPerStatement)]),
            Backend.Message('C', Backend.CString("SELECT 32"))
        );
        long received = 0;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await HandshakeAsync(session, cancellation);
                for (int i = 0; i < statements; i++)
                {
                    ReceivedMessage? message;
                    while ((message = await session.ReadMessageAsync(cancellation))?.Type != (byte)'E')
                    {
                        Assert.NotNull(message);
                        received += message.Value.Body.Length + 5;
                    }

                    received += message.Value.Body.Length + 5;
                    await session.SendRawAsync(answer, cancellation);
                }

                Assert.Equal((byte)'S', (await session.ReadMessageAsync(cancellation))?.Type);
                await session.SendReadyForQueryAsync((byte)'I', cancellation);
                await session.ReadMessageAsync(cancellation);
            },
            new ScriptedServerOptions { ReceiveBufferSize = 8192, SendBufferSize = 8192 }
        );

        // Fixed small buffers on both ends: the kernel cannot absorb the answers, so only the read-ahead keeps the
        // server reading while the batch is written.
        PostgresSourceOptions options = Options(server.Port);
        options.SocketBufferSize = 8192;

        // The script answers every statement as an unnamed one; the batch repeats one statement, which would be prepared.
        options.MaxAutoPrepare = 0;

        // The script ends when the connection closes, which a pooled connection does only with its source.
        options.Pooling = false;
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            DatabaseBatch batch = connection.CreateBatch();
            string parameter = new('p', 17 * 1024);
            for (int i = 0; i < statements; i++)
            {
                batch.Add("SELECT $1::text AS v").Add(parameter);
            }

            int results = 0;
            int rows = 0;
            RowReader reader = await batch.ExecuteReaderAsync(timeout.Token).AsTask().WaitAsync(timeout.Token);
            await using (reader)
            {
                do
                {
                    while (await reader.ReadAsync(timeout.Token))
                    {
                        Assert.Equal(value.Length, reader.GetString(0).Length);
                        rows++;
                    }

                    Assert.Equal(rowsPerStatement, reader.RecordsAffected);
                    results++;
                } while (await reader.NextResultAsync(timeout.Token));
            }

            Assert.Equal(statements, results);
            Assert.Equal(statements * rowsPerStatement, rows);
            Assert.True(statements * answer.Length >= 2 * 1024 * 1024);
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
        Assert.True(received > 1024 * 1024, $"the batch sent {received} bytes");
    }

    [Fact]
    public async Task A_small_pipeline_with_a_large_answer_does_not_deadlock()
    {
        const int statements = 3;
        const int rows = 2048;
        byte[] value = Encoding.ASCII.GetBytes(new string('v', 1024 - 11));
        byte[] row = Backend.Message('D', Backend.Int16(1), Backend.Int32(value.Length), value);
        byte[] description = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('T', Backend.Int16(1), Backend.Column("v", TextOid, -1))
        );
        byte[] large = Backend.Join(
            description,
            Backend.Join([.. Enumerable.Repeat(row, rows)]),
            Backend.Message('C', Backend.CString($"SELECT {rows}"))
        );
        byte[] empty = Backend.Join(description, Backend.Message('C', Backend.CString("SELECT 0")));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await HandshakeAsync(session, cancellation);

                // The first statement's answer goes out before the rest of the pipeline is read.
                await ReadThroughExecuteAsync(session, cancellation);
                await session.SendRawAsync(large, cancellation);
                for (int i = 1; i < statements; i++)
                {
                    await ReadThroughExecuteAsync(session, cancellation);
                    await session.SendRawAsync(empty, cancellation);
                }

                Assert.Equal((byte)'S', (await session.ReadMessageAsync(cancellation))?.Type);
                await session.SendReadyForQueryAsync((byte)'I', cancellation);
                await session.ReadMessageAsync(cancellation);
            },
            new ScriptedServerOptions { ReceiveBufferSize = 4096, SendBufferSize = 4096 }
        );

        int lastWrite = 0;
        PostgresSourceOptions options = Options(server.Port);
        options.SocketBufferSize = 4096;
        options.CommandTimeout = TimeSpan.Zero;
        options.MaxAutoPrepare = 0;
        options.Pooling = false;
        options.WriteObserver = bytes => lastWrite = bytes.Length;
        await using var source = new PostgresSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            DatabaseBatch batch = connection.CreateBatch();
            string parameter = new('p', 17 * 1024);
            for (int i = 0; i < statements; i++)
            {
                batch.Add("SELECT $1::text AS v").Add(parameter);
            }

            int read = 0;
            async Task ReadAllAsync()
            {
                await using RowReader reader = await batch.ExecuteReaderAsync(timeout.Token);
                do
                {
                    while (await reader.ReadAsync(timeout.Token))
                    {
                        read++;
                    }
                } while (await reader.NextResultAsync(timeout.Token));
            }

            Task run = ReadAllAsync();
            if (await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(10), timeout.Token)) != run)
            {
                foreach (ScriptedSession session in server.Sessions)
                {
                    await session.AbortAsync();
                }

                Assert.Fail("The batch and its rows did not complete within 10 s.");
            }

            await run;
            Assert.Equal(rows, read);
            Assert.InRange(lastWrite, 48 * 1024, 64 * 1024);
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
    }

    [Fact]
    public async Task A_server_that_never_reads_times_out()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await HandshakeAsync(session, cancellation);
                await Task.Delay(Timeout.Infinite, cancellation);
            },
            new ScriptedServerOptions { ReceiveBufferSize = 8192 }
        );

        // A fixed send buffer: an autotuned one can grow on some hosts until the kernel takes the whole payload, and the
        // command then times out waiting for an answer instead of while sending.
        PostgresSourceOptions single = Options(server.Port);
        single.SocketBufferSize = 8192;
        await using var source = new PostgresSource(single);
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            DatabaseCommand command = connection.CreateCommand("SELECT $1::text");
            command.Timeout = TimeSpan.FromSeconds(1);
            command.Parameters.Add(new string('x', 16 * 1024 * 1024));
            var clock = Stopwatch.StartNew();
            await Assert.ThrowsAsync<DatabaseTimeoutException>(() => command.ExecuteAsync(timeout.Token).AsTask());
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"the command failed after {clock.Elapsed}");
            await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                connection.CreateCommand("SELECT 1").ExecuteAsync(timeout.Token).AsTask()
            );
        }

        PostgresSourceOptions options = Options(server.Port);
        options.CommandTimeout = TimeSpan.FromSeconds(1);
        options.SocketBufferSize = 8192;
        await using var batched = new PostgresSource(options);
        DatabaseConnection second = await batched.OpenConnectionAsync(timeout.Token);
        await using (second)
        {
            DatabaseBatch batch = second.CreateBatch();
            for (int i = 0; i < 16; i++)
            {
                batch.Add("SELECT $1::text").Add(new string('y', 1024 * 1024));
            }

            var clock = Stopwatch.StartNew();
            await Assert.ThrowsAsync<DatabaseTimeoutException>(() => batch.ExecuteAsync(timeout.Token).AsTask());
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"the batch failed after {clock.Elapsed}");
            await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                second.CreateCommand("SELECT 1").ExecuteAsync(timeout.Token).AsTask()
            );
        }
    }

    [Fact]
    public async Task Copy_responses_are_refused()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        byte[] copyIn = Backend.Join(
            Backend.Message('1'),
            Backend.Message('2'),
            Backend.Message('n'),
            Backend.Message('G', [0], Backend.Int16(1), Backend.Int16(0))
        );
        int sessions = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                await HandshakeAsync(session, cancellation);
                switch (Interlocked.Increment(ref sessions))
                {
                    case 1:
                        await ReadThroughSyncAsync(session, cancellation);
                        await session.SendRawAsync(copyIn, cancellation);
                        Assert.Equal((byte)'f', (await session.ReadMessageAsync(cancellation))?.Type);
                        Assert.Equal((byte)'S', (await session.ReadMessageAsync(cancellation))?.Type);
                        await session.SendErrorAsync(
                            new Dictionary<char, string>
                            {
                                ['S'] = "ERROR",
                                ['V'] = "ERROR",
                                ['C'] = "57014",
                                ['M'] = "COPY from stdin failed",
                            },
                            cancellation
                        );
                        await session.SendReadyForQueryAsync((byte)'I', cancellation);

                        await ReadThroughSyncAsync(session, cancellation);
                        await session.SendRawAsync(
                            Backend.Join(
                                Backend.Message('1'),
                                Backend.Message('2'),
                                Backend.Message('n'),
                                Backend.Message('C', Backend.CString("SELECT 0")),
                                Backend.Message('Z', [(byte)'I'])
                            ),
                            cancellation
                        );

                        await ReadThroughSyncAsync(session, cancellation);
                        await session.SendRawAsync(
                            Backend.Join(
                                Backend.Message('1'),
                                Backend.Message('2'),
                                Backend.Message('n'),
                                Backend.Message('H', [0], Backend.Int16(1), Backend.Int16(0))
                            ),
                            cancellation
                        );
                        Assert.Null(await session.ReadMessageAsync(cancellation));
                        break;
                    default:
                        await ReadThroughSyncAsync(session, cancellation);
                        await session.SendRawAsync(copyIn, cancellation);
                        Assert.Null(await session.ReadMessageAsync(cancellation));
                        break;
                }
            }
        );

        await using var source = new PostgresSource(Options(server.Port));
        DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        await using (connection)
        {
            await Assert.ThrowsAsync<NotSupportedException>(() =>
                connection.CreateCommand("COPY t FROM STDIN").ExecuteAsync(timeout.Token).AsTask()
            );
            Assert.Equal(0, await connection.CreateCommand("SELECT 0").ExecuteAsync(timeout.Token));

            await Assert.ThrowsAsync<DatabaseProtocolException>(() =>
                connection.CreateCommand("COPY t TO STDOUT").ExecuteAsync(timeout.Token).AsTask()
            );
            await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                connection.CreateCommand("SELECT 1").ExecuteAsync(timeout.Token).AsTask()
            );
        }

        DatabaseConnection second = await source.OpenConnectionAsync(timeout.Token);
        await using (second)
        {
            DatabaseBatch batch = second.CreateBatch();
            batch.Add("COPY t FROM STDIN");
            batch.Add("SELECT 1");
            await Assert.ThrowsAsync<NotSupportedException>(() => batch.ExecuteAsync(timeout.Token).AsTask());
            await Assert.ThrowsAsync<DatabaseConnectionException>(() =>
                second.CreateCommand("SELECT 1").ExecuteAsync(timeout.Token).AsTask()
            );
        }

        await server.WhenScriptsCompleteAsync().WaitAsync(timeout.Token);
    }

    private static async Task HandshakeAsync(ScriptedSession session, CancellationToken cancellation)
    {
        await session.ReadStartupAsync(cancellation);
        await session.SendAuthenticationOkAsync(cancellation);
        await session.SendReadyForQueryAsync((byte)'I', cancellation);
    }

    private static async Task ReadThroughExecuteAsync(ScriptedSession session, CancellationToken cancellation)
    {
        while ((await session.ReadMessageAsync(cancellation))?.Type is not ((byte)'E' or null)) { }
    }

    private static async Task ReadThroughSyncAsync(ScriptedSession session, CancellationToken cancellation)
    {
        while ((await session.ReadMessageAsync(cancellation))?.Type is not ((byte)'S' or null)) { }
    }

    private static PostgresSourceOptions Options(int port) =>
        new()
        {
            Host = "127.0.0.1",
            Port = port,
            Database = "db",
            Username = "user",
            SslMode = PostgresSslMode.Disable,
        };
}

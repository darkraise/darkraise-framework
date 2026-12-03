using System.Buffers.Binary;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Tests.Data.Drivers.Postgres;

public sealed class ReadAfterCancelTests
{
    private const int CancelCode = 80877102;
    private const int Int4 = 23;

    [Fact]
    public async Task Read_continues_after_a_bare_cancel()
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        int cancels = 0;
        await using ScriptedServer server = await ScriptedServer.StartAsync(
            async (session, cancellation) =>
            {
                ReceivedMessage? startup = await session.ReadStartupAsync(cancellation);
                if (BinaryPrimitives.ReadInt32BigEndian(startup!.Value.Body) == CancelCode)
                {
                    Interlocked.Increment(ref cancels);
                    await session.CloseAsync();
                    return;
                }

                await session.SendAuthenticationOkAsync(cancellation);
                await session.SendAsync((byte)'K', Backend.Join(Backend.Int32(9), [1, 2, 3, 4]), cancellation);
                await session.SendReadyForQueryAsync((byte)'I', cancellation);
                ReceivedMessage? message;
                do
                {
                    message = await session.ReadMessageAsync(cancellation);
                } while (message is { Type: not (byte)'S' });

                // The whole answer goes out in one write, before the client reads any of it.
                await session.SendRawAsync(
                    Backend.Join([
                        Backend.Message('1'),
                        Backend.Message('2'),
                        Backend.Message('T', Backend.Int16(1), Backend.Column("Id", Int4, 4)),
                        Backend.Message('D', Backend.Int16(1), Backend.Int32(4), Backend.Int32(41)),
                        Backend.Message('C', Backend.CString("INSERT 0 1")),
                        Backend.Message('Z', [(byte)'I']),
                    ]),
                    cancellation
                );
                await session.ReadMessageAsync(cancellation);
            }
        );

        await using var source = new PostgresSource(
            new PostgresSourceOptions
            {
                Host = "127.0.0.1",
                Port = server.Port,
                Username = "user",
                SslMode = PostgresSslMode.Disable,
                MaxAutoPrepare = 0,
                Pooling = false,
            }
        );
        await using DatabaseConnection connection = await source.OpenConnectionAsync(timeout.Token);
        using var caller = new CancellationTokenSource();
        await using (
            RowReader reader = await connection
                .CreateCommand("INSERT INTO \"Notes\" DEFAULT VALUES RETURNING \"Id\"")
                .ExecuteReaderAsync(timeout.Token)
        )
        {
            await caller.CancelAsync();

            OperationCanceledException cancelled = await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                reader.ReadAsync(caller.Token).AsTask()
            );
            Assert.Null(cancelled.InnerException);

            Assert.True(await reader.ReadAsync(CancellationToken.None));
            Assert.Equal(41, reader.GetInt32(0));
            Assert.False(await reader.ReadAsync(CancellationToken.None));
            Assert.False(await reader.NextResultAsync(CancellationToken.None));
            Assert.Equal(1, reader.RecordsAffected);
        }

        Assert.Equal(0, Volatile.Read(ref cancels));
        Assert.False(((PostgresConnection)connection).IsBroken);
    }
}

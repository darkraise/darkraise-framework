#if DATA_DRIVER_MYSQL
using System.Collections.Concurrent;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Preparing
{
    private const byte ComQuery = 0x03;
    private const byte ComStmtPrepare = 0x16;
    private const byte ComStmtExecute = 0x17;

    // SERVER_STATUS_IN_TRANS.
    private const ushort InTransaction = 0x0001;

    public static async Task Mysql_preparing_every_statement_is_prepared(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        var writes = new ConcurrentQueue<byte[]>();
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.WriteObserver = bytes => writes.Enqueue(bytes.ToArray());
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            for (int run = 0; run < 2; run++)
            {
                writes.Clear();
                Check.Equal(
                    1,
                    await ScalarAsync(connection, "SELECT 1", null, cancellationToken).ConfigureAwait(false),
                    "SELECT 1"
                );
                Check.Equal(run == 0 ? "16 17" : "17", Commands(writes), $"the commands of SELECT 1, execution {run + 1}");

                writes.Clear();
                Check.Equal(
                    42,
                    await ScalarAsync(connection, "SELECT ? + 1", 41L, cancellationToken).ConfigureAwait(false),
                    "SELECT ? + 1"
                );
                Check.Equal(run == 0 ? "16 17" : "17", Commands(writes), $"the commands of SELECT ? + 1, execution {run + 1}");
            }

            writes.Clear();
            await connection.CreateCommand("START TRANSACTION").ExecuteAsync(cancellationToken).ConfigureAwait(false);
            Check.Equal("16 03", Commands(writes), "START TRANSACTION is refused once, then sent as COM_QUERY");
            Check.True(
                (MySqlServers.Session(connection).StatusFlags & InTransaction) != 0,
                "the server reports the transaction open"
            );
            for (int run = 0; run < 2; run++)
            {
                writes.Clear();
                await connection.CreateCommand("SAVEPOINT a").ExecuteAsync(cancellationToken).ConfigureAwait(false);
                Check.Equal(run == 0 ? "16 03" : "03", Commands(writes), $"the commands of SAVEPOINT a, execution {run + 1}");
            }

            await connection.CreateCommand("ROLLBACK").ExecuteAsync(cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task<long> ScalarAsync(
        DatabaseConnection connection,
        string sql,
        long? parameter,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        if (parameter is long value)
            command.Parameters.Add(value);
        await using RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), $"{sql} returns a row");
        return reader.GetInt64(0);
    }

    // The command byte of every packet written, in hexadecimal, writes and packets in order.
    private static string Commands(IEnumerable<byte[]> writes)
    {
        var commands = new List<string>();
        foreach (byte[] write in writes)
        {
            int position = 0;
            while (position + 4 < write.Length)
            {
                int length = write[position] | (write[position + 1] << 8) | (write[position + 2] << 16);
                commands.Add(write[position + 4].ToString("x2", System.Globalization.CultureInfo.InvariantCulture));
                position += 4 + length;
            }
        }

        return string.Join(' ', commands);
    }
}
#endif

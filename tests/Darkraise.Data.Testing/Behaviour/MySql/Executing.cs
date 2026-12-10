#if DATA_DRIVER_MYSQL
using System.Collections.Concurrent;
using System.Text;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;

namespace Darkraise.Data.Testing.Behaviour.MySql;

public static class Executing
{
    public static async Task Mysql_executing_select_and_parameters(DatabaseServer server, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(server);
        var writes = new ConcurrentQueue<byte[]>();
        MySqlSourceOptions options = MySqlServers.Options(server);
        options.WriteObserver = bytes => writes.Enqueue(bytes.ToArray());
        await using var source = new MySqlSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await using (
                RowReader one = await connection
                    .CreateCommand("SELECT 1")
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false)
            )
            {
                Check.True(await one.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT 1 returns a row");
                Check.Equal(1, one.GetInt32(0), "SELECT 1");
                Check.True(!await one.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT 1 returns one row");
            }

            DatabaseCommand command = connection.CreateCommand("SELECT ? + 1, ?");
            command.Parameters.Add(41L);
            command.Parameters.Add("ü");
            await using (RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "SELECT ? + 1, ? returns a row");
                Check.Equal(42L, reader.GetInt64(0), "? + 1 with 41");
                Check.Equal("ü", reader.GetString(1), "? with ü");
            }
        }

        string[] prepared = [.. writes.SelectMany(Prepares)];
        Check.True(prepared.Contains("SELECT 1"), "SELECT 1 is sent as COM_STMT_PREPARE");
        Check.True(prepared.Contains("SELECT ? + 1, ?"), "SELECT ? + 1, ? is sent as COM_STMT_PREPARE");
    }

    // The SQL of every COM_STMT_PREPARE packet in one write.
    private static IEnumerable<string> Prepares(byte[] write)
    {
        int position = 0;
        while (position + 4 <= write.Length)
        {
            int length = write[position] | (write[position + 1] << 8) | (write[position + 2] << 16);
            if (length > 0 && position + 4 + length <= write.Length && write[position + 4] == 0x16)
                yield return Encoding.UTF8.GetString(write, position + 5, length - 1);
            position += 4 + length;
        }
    }
}
#endif

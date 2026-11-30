#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Errors
{
    private const string Secret = "S3cr3t";

    public static async Task Unique_violation_and_cast_failure(DatabaseServer server, CancellationToken cancellation)
    {
        await using var source = new PostgresSource(PostgresServers.Options(server));
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            await connection
                .CreateCommand("CREATE TEMP TABLE drt_keys (id int CONSTRAINT drt_keys_pk PRIMARY KEY, name text)")
                .ExecuteAsync(cancellation)
                .ConfigureAwait(false);
            DatabaseCommand first = connection.CreateCommand("INSERT INTO drt_keys VALUES (1, $1)");
            first.Parameters.Add(Secret);
            await first.ExecuteAsync(cancellation).ConfigureAwait(false);

            DatabaseCommand duplicate = connection.CreateCommand("INSERT INTO drt_keys VALUES (1, $1)");
            duplicate.Parameters.Add(Secret);
            DatabaseServerException unique = await Check
                .ThrowsAsync<DatabaseServerException>(() => duplicate.ExecuteAsync(cancellation).AsTask(), "a duplicate key")
                .ConfigureAwait(false);
            Check.Equal("23505", unique.SqlState, "the duplicate key's SQLSTATE");
            Check.Equal("drt_keys_pk", unique.ConstraintName, "the duplicate key's constraint");
            Check.Equal("drt_keys", unique.TableName, "the duplicate key's table");
            Check.True(unique.Detail is null, "the duplicate key's Detail, which quotes the key, is null");
            Check.True(!unique.IsTransient, "a duplicate key is not transient");

            DatabaseCommand cast = connection.CreateCommand("SELECT $1::jsonb");
            cast.Parameters.Add("{" + Secret);
            DatabaseServerException invalid = await Check
                .ThrowsAsync<DatabaseServerException>(() => cast.ExecuteAsync(cancellation).AsTask(), "an invalid jsonb value")
                .ConfigureAwait(false);
            Check.Equal("22P02", invalid.SqlState, "the invalid jsonb value's SQLSTATE");
            Check.True(!invalid.Message.Contains(Secret, StringComparison.Ordinal), "the cast failure's Message holds no value");
            Check.True(
                !invalid.ToString().Contains(Secret, StringComparison.Ordinal),
                "the cast failure's ToString holds no value"
            );
            Check.True(invalid.MessageText is null && invalid.Detail is null, "a class 22 error keeps no server text");

            DatabaseCommand next = connection.CreateCommand("SELECT count(*)::int4 FROM drt_keys");
            RowReader reader = await next.ExecuteReaderAsync(cancellation).ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellation).ConfigureAwait(false), "the connection runs the next command");
                Check.Equal(1, reader.GetInt32(0), "rows after the failed insert");
            }
        }

        PostgresSourceOptions detailed = PostgresServers.Options(server);
        detailed.IncludeErrorDetail = true;
        await using var verbose = new PostgresSource(detailed);
        DatabaseConnection second = await verbose.OpenConnectionAsync(cancellation).ConfigureAwait(false);
        await using (second.ConfigureAwait(false))
        {
            DatabaseCommand cast = second.CreateCommand("SELECT $1::jsonb");
            cast.Parameters.Add("{" + Secret);
            DatabaseServerException invalid = await Check
                .ThrowsAsync<DatabaseServerException>(() => cast.ExecuteAsync(cancellation).AsTask(), "an invalid jsonb value")
                .ConfigureAwait(false);
            Check.True(invalid.MessageText is not null, "Include Error Detail keeps the server's text");
            Check.True(
                (invalid.Detail ?? "").Contains(Secret, StringComparison.Ordinal),
                "Include Error Detail keeps the Detail that quotes the value"
            );
        }
    }
}
#endif

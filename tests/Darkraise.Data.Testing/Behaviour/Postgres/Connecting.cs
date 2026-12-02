#if DATA_DRIVER_POSTGRES
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Testing.Behaviour.Postgres;

public static class Connecting
{
    public static async Task Opens_from_options_string_and_uri(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        PostgresSourceOptions withoutPassword = PostgresServers.Options(server);
        withoutPassword.Password = null;
        string keywords = $"{withoutPassword};Password={Quote(server.Password)}";
        string host = server.Host.Contains(':', StringComparison.Ordinal) ? $"[{server.Host}]" : server.Host;
        string uri =
            $"postgresql://{Uri.EscapeDataString(server.User)}:{Uri.EscapeDataString(server.Password)}@{host}:{server.Port}"
            + $"/{Uri.EscapeDataString(server.Database)}?sslmode=verify-full&sslrootcert={Uri.EscapeDataString(server.Ca!)}";

        await OpenAsync(new PostgresSource(PostgresServers.Options(server)), cancellation).ConfigureAwait(false);
        await OpenAsync(new PostgresSource(keywords), cancellation).ConfigureAwait(false);
        await OpenAsync(new PostgresSource(uri), cancellation).ConfigureAwait(false);
    }

    private static async Task OpenAsync(PostgresSource source, CancellationToken cancellation)
    {
        await using (source.ConfigureAwait(false))
        {
            DatabaseConnection connection = await source.OpenConnectionAsync(cancellation).ConfigureAwait(false);
            await connection.DisposeAsync().ConfigureAwait(false);
        }
    }

    // The keyword grammar's double quotes, the quote doubled inside.
    private static string Quote(string value) => $"\"{value.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";
}
#endif

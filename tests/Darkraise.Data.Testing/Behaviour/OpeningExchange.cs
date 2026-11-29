namespace Darkraise.Data.Testing.Behaviour;

public static class OpeningExchange
{
    public static async Task Server_answers_its_opening_exchange(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        string? reported = await ServerProbe.OpenAsync(server, cancellation).ConfigureAwait(false);
        if (reported is not null)
        {
            Check.True(
                ServerProbe.VersionMatches(server.Provider, server.Version, reported),
                $"{server.Id} reports version {reported}, expected {server.Version}"
            );
        }
    }
}

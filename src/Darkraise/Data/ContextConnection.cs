using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;

namespace Darkraise.Data;

/// <summary>
/// The context's connection for one operation: rented from the provider's source when the operation starts and
/// returned when it ends, whether it succeeded or failed, so nothing is held between operations.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ContextConnection(DbContextOptions options)
{
    private DatabaseConnection? rented;

    /// <exception cref="InvalidOperationException">The options name no provider, or a connection is already rented.</exception>
    public async ValueTask<DatabaseConnection> RentAsync(CancellationToken cancellationToken)
    {
        if (rented is not null)
            throw new InvalidOperationException("The context's connection is already rented by another operation.");
        DatabaseSource source =
            options.Provider?.Source
            ?? throw new InvalidOperationException("The context's options name no database provider; call UsePostgres.");
        rented = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        return rented;
    }

    /// <summary>Returns the rented connection, if any; called in a <c>finally</c> by every operation that rented one.</summary>
    public async ValueTask ReturnAsync()
    {
        DatabaseConnection? connection = rented;
        rented = null;
        if (connection is not null)
            await connection.DisposeAsync().ConfigureAwait(false);
    }
}

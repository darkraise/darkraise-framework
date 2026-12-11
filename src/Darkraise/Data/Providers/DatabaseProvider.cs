using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Sql;

namespace Darkraise.Data.Providers;

/// <summary>A database provider as a context's options hold it: the source, its store types and its model key.</summary>
[Experimental("DRDATA001")]
internal abstract class DatabaseProvider
{
    /// <summary>The source the context opens its connections from.</summary>
    public abstract DatabaseSource Source { get; }

    /// <summary>The provider's default store type of each scalar kind.</summary>
    public abstract StoreTypeMapping Mapping { get; }

    /// <summary>The provider's SQL dialect.</summary>
    public abstract SqlDialect Dialect { get; }

    /// <summary>The database product's name, as messages write it.</summary>
    public string ProductName => Dialect.ProductName;

    /// <summary>The options method that selects this provider, as messages write it.</summary>
    public abstract string UseCall { get; }

    /// <summary>
    /// The model table's second key: two providers with equal keys map every entity type alike, so they share a model.
    /// </summary>
    public abstract object ModelKey { get; }

    /// <summary>The provider's part of <c>EnsureCreatedAsync</c> and <c>EnsureDeletedAsync</c>.</summary>
    public abstract DatabaseSchema Schema { get; }

    /// <summary>
    /// The database connected to while the context's own is created or dropped; null when the options did not opt in.
    /// It is not part of <see cref="ModelKey"/>.
    /// </summary>
    public virtual string? MaintenanceDatabase => null;

    /// <summary>
    /// Whether the options let <c>EnsureCreatedAsync</c> create the context's database and <c>EnsureDeletedAsync</c> drop
    /// it. It is not part of <see cref="ModelKey"/>.
    /// </summary>
    public virtual bool ManagesDatabase => MaintenanceDatabase is not null;

    /// <summary>
    /// Whether a save may send a chain of statements connected by read-back values as one statement where the dialect
    /// can (spec §3.5); false keeps the round trip per dependency level. It is not part of <see cref="ModelKey"/>.
    /// </summary>
    public virtual bool ChainedSaves => true;

    /// <summary>
    /// The default of a query that writes neither <c>AsSplitQuery</c> nor <c>AsSingleQuery</c>: true to load collection
    /// includes by a statement each, false for one statement, null when the application set none (spec §3.8). It is not
    /// part of <see cref="ModelKey"/>; the query's shape holds it.
    /// </summary>
    public virtual bool? SplitQuery => null;

    /// <summary>
    /// Checks the server settings the provider depends on, on the connection a context rented for an operation, before
    /// the operation's first statement; nothing by default.
    /// </summary>
    /// <param name="connection">The connection just rented from <see cref="Source"/>.</param>
    /// <param name="cancellationToken">Cancels the check.</param>
    /// <exception cref="InvalidOperationException">A setting the provider depends on is wrong.</exception>
    public virtual ValueTask CheckServerAsync(DatabaseConnection connection, CancellationToken cancellationToken) => default;
}

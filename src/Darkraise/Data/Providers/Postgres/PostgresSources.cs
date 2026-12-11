using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Postgres;

namespace Darkraise.Data.Providers.Postgres;

/// <summary>The process-wide PostgreSQL sources <c>UsePostgres(string)</c> shares, one per exact connection string.</summary>
[Experimental("DRDATA001")]
internal static class PostgresSources
{
    private static readonly ConcurrentDictionary<string, Lazy<PostgresSource>> Sources = new(StringComparer.Ordinal);

    /// <summary>Returns the source of <paramref name="connectionString"/>, creating it on the first call.</summary>
    /// <param name="connectionString">The connection string, compared ordinally.</param>
    /// <returns>The one source of that string.</returns>
    public static PostgresSource GetOrCreate(string connectionString) =>
        GetOrCreate(connectionString, static text => new PostgresSource(text));

    /// <summary>
    /// Returns the source of <paramref name="connectionString"/>; concurrent first calls run <paramref name="create"/> once
    /// and share its source. A creation that throws is not kept, so the next call tries again.
    /// </summary>
    /// <param name="connectionString">The connection string, compared ordinally.</param>
    /// <param name="create">Creates the source from the string.</param>
    /// <returns>The one source of that string.</returns>
    internal static PostgresSource GetOrCreate(string connectionString, Func<string, PostgresSource> create)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        Lazy<PostgresSource> entry = Sources.GetOrAdd(
            connectionString,
            static (text, create) => new Lazy<PostgresSource>(() => create(text), LazyThreadSafetyMode.ExecutionAndPublication),
            create
        );
        try
        {
            return entry.Value;
        }
        catch
        {
            // A Lazy keeps the exception it threw; only this entry goes, never one a later call already replaced it with.
            Sources.TryRemove(new KeyValuePair<string, Lazy<PostgresSource>>(connectionString, entry));
            throw;
        }
    }
}

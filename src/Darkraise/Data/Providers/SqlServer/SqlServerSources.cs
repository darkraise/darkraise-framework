using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.SqlServer;

namespace Darkraise.Data.Providers.SqlServer;

/// <summary>The process-wide SQL Server sources <c>UseSqlServer(string)</c> shares, one per exact connection string.</summary>
[Experimental("DRDATA001")]
internal static class SqlServerSources
{
    private static readonly ConcurrentDictionary<string, Lazy<SqlServerSource>> Sources = new(StringComparer.Ordinal);

    /// <summary>
    /// Returns the source of <paramref name="connectionString"/>; concurrent first calls run <paramref name="create"/> once
    /// and share its source. A creation that throws is not kept, so the next call tries again.
    /// </summary>
    /// <param name="connectionString">The connection string, compared ordinally.</param>
    /// <param name="create">Creates the source from the string.</param>
    /// <returns>The one source of that string.</returns>
    public static SqlServerSource GetOrCreate(string connectionString, Func<string, SqlServerSource> create)
    {
        ArgumentNullException.ThrowIfNull(connectionString);
        Lazy<SqlServerSource> entry = Sources.GetOrAdd(
            connectionString,
            static (text, create) => new Lazy<SqlServerSource>(() => create(text), LazyThreadSafetyMode.ExecutionAndPublication),
            create
        );
        try
        {
            return entry.Value;
        }
        catch
        {
            // A Lazy keeps the exception it threw; only this entry goes, never one a later call already replaced it with.
            Sources.TryRemove(new KeyValuePair<string, Lazy<SqlServerSource>>(connectionString, entry));
            throw;
        }
    }
}

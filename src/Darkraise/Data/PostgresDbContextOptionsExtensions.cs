using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Providers.Postgres;

namespace Darkraise.Data;

/// <summary>Selects PostgreSQL as a context's provider.</summary>
[Experimental("DRDATA001")]
public static class PostgresDbContextOptionsExtensions
{
    /// <summary>
    /// Uses PostgreSQL through the process-wide source of <paramref name="connectionString"/>: every call with the same
    /// string shares one <see cref="PostgresSource"/>, created on the first call.
    /// </summary>
    /// <typeparam name="TContext">The context type the options are for.</typeparam>
    /// <param name="builder">The options builder.</param>
    /// <param name="connectionString">An Npgsql-style keyword string or a <c>postgresql://</c> URI.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionString"/> is null.</exception>
    /// <exception cref="ArgumentException">The string does not parse or names unsupported settings.</exception>
    public static DbContextOptionsBuilder<TContext> UsePostgres<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(this DbContextOptionsBuilder<TContext> builder, string connectionString)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectionString);
        return builder.UseProvider(new PostgresProvider(PostgresSources.GetOrCreate(connectionString)));
    }

    /// <summary>Uses PostgreSQL through the application's own source; the application disposes it.</summary>
    /// <typeparam name="TContext">The context type the options are for.</typeparam>
    /// <param name="builder">The options builder.</param>
    /// <param name="source">The source the context opens its connections from.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="source"/> is null.</exception>
    public static DbContextOptionsBuilder<TContext> UsePostgres<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(this DbContextOptionsBuilder<TContext> builder, PostgresSource source)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(source);
        return builder.UseProvider(new PostgresProvider(source));
    }
}

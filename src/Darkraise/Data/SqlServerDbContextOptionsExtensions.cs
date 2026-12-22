using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Providers.SqlServer;

namespace Darkraise.Data;

/// <summary>Selects SQL Server as a context's provider.</summary>
[Experimental("DRDATA001")]
public static class SqlServerDbContextOptionsExtensions
{
    /// <summary>
    /// Uses SQL Server 2022 or later through the process-wide source of <paramref name="connectionString"/>: every call with
    /// the same string shares one <see cref="SqlServerSource"/>, created on the first call.
    /// </summary>
    /// <typeparam name="TContext">The context type the options are for.</typeparam>
    /// <param name="builder">The options builder.</param>
    /// <param name="connectionString">A SqlClient-style keyword string.</param>
    /// <param name="configure">Sets SQL Server options, such as <see cref="SqlServerContextOptionsBuilder.ManageDatabase"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionString"/> is null.</exception>
    /// <exception cref="ArgumentException">The string does not parse or names unsupported settings.</exception>
    public static DbContextOptionsBuilder<TContext> UseSqlServer<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(
        this DbContextOptionsBuilder<TContext> builder,
        string connectionString,
        Action<SqlServerContextOptionsBuilder>? configure = null
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectionString);
        SqlServerContextOptionsBuilder sqlServer = Configure(configure);
        SqlServerSource source = SqlServerSources.GetOrCreate(connectionString, static text => new SqlServerSource(text));
        return builder.UseProvider(new SqlServerProvider(source, sqlServer.ManagesDatabase, SplitQuery(sqlServer)));
    }

    /// <summary>
    /// Uses SQL Server 2022 or later through the application's own source; the application disposes it.
    /// </summary>
    /// <typeparam name="TContext">The context type the options are for.</typeparam>
    /// <param name="builder">The options builder.</param>
    /// <param name="source">The source the context opens its connections from.</param>
    /// <param name="configure">Sets SQL Server options, such as <see cref="SqlServerContextOptionsBuilder.ManageDatabase"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="source"/> is null.</exception>
    public static DbContextOptionsBuilder<TContext> UseSqlServer<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(
        this DbContextOptionsBuilder<TContext> builder,
        SqlServerSource source,
        Action<SqlServerContextOptionsBuilder>? configure = null
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(source);
        SqlServerContextOptionsBuilder sqlServer = Configure(configure);
        return builder.UseProvider(new SqlServerProvider(source, sqlServer.ManagesDatabase, SplitQuery(sqlServer)));
    }

    // The provider layer takes the behaviour as a value; the enum lives in the root namespace (R8).
    private static bool? SplitQuery(SqlServerContextOptionsBuilder sqlServer) =>
        sqlServer.QuerySplitting is { } behavior ? behavior == QuerySplittingBehavior.SplitQuery : null;

    private static SqlServerContextOptionsBuilder Configure(Action<SqlServerContextOptionsBuilder>? configure)
    {
        var sqlServer = new SqlServerContextOptionsBuilder();
        configure?.Invoke(sqlServer);
        return sqlServer;
    }
}

using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Providers.MySql;

namespace Darkraise.Data;

/// <summary>Selects MySQL as a context's provider.</summary>
[Experimental("DRDATA001")]
public static class MySqlDbContextOptionsExtensions
{
    /// <summary>
    /// Uses MySQL through the process-wide source of <paramref name="connectionString"/>: every call with the same string
    /// shares one <see cref="MySqlSource"/>, created on the first call.
    /// </summary>
    /// <typeparam name="TContext">The context type the options are for.</typeparam>
    /// <param name="builder">The options builder.</param>
    /// <param name="connectionString">A MySqlConnector-style keyword string.</param>
    /// <param name="configure">Sets MySQL options, such as <see cref="MySqlContextOptionsBuilder.ManageDatabase"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="connectionString"/> is null.</exception>
    /// <exception cref="ArgumentException">
    /// The string does not parse, names unsupported settings, or sets <c>Use Affected Rows=true</c>.
    /// </exception>
    public static DbContextOptionsBuilder<TContext> UseMySql<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(
        this DbContextOptionsBuilder<TContext> builder,
        string connectionString,
        Action<MySqlContextOptionsBuilder>? configure = null
    )
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(connectionString);
        MySqlContextOptionsBuilder mysql = Configure(configure);
        MySqlSource source = MySqlSources.GetOrCreate(
            connectionString,
            static text => new MySqlSource(Checked(MySqlSourceOptions.Parse(text)))
        );
        return builder.UseProvider(new MySqlProvider(source, mysql.ManagesDatabase, SplitQuery(mysql)));
    }

    /// <summary>Uses MySQL through the application's own source; the application disposes it.</summary>
    /// <typeparam name="TContext">The context type the options are for.</typeparam>
    /// <param name="builder">The options builder.</param>
    /// <param name="source">The source the context opens its connections from.</param>
    /// <param name="configure">Sets MySQL options, such as <see cref="MySqlContextOptionsBuilder.ManageDatabase"/>.</param>
    /// <returns>The builder.</returns>
    /// <exception cref="ArgumentNullException"><paramref name="builder"/> or <paramref name="source"/> is null.</exception>
    /// <exception cref="ArgumentException">The source's options set <c>UseAffectedRows</c>.</exception>
    public static DbContextOptionsBuilder<TContext> UseMySql<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(this DbContextOptionsBuilder<TContext> builder, MySqlSource source, Action<MySqlContextOptionsBuilder>? configure = null)
        where TContext : DbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(source);
        Checked(source.Options);
        MySqlContextOptionsBuilder mysql = Configure(configure);
        return builder.UseProvider(new MySqlProvider(source, mysql.ManagesDatabase, SplitQuery(mysql)));
    }

    // A save's concurrency check reads the rows an update matched; with Use Affected Rows the server reports only the
    // rows it changed, so an update writing a row's current values would read as a conflict.
    private static MySqlSourceOptions Checked(MySqlSourceOptions options) =>
        options.UseAffectedRows
            ? throw new ArgumentException(
                "Use Affected Rows=true makes the server count only the rows an update changed, which a save's concurrency "
                    + "check cannot read; remove it from the connection string or set UseAffectedRows to false."
            )
            : options;

    // The provider layer takes the behaviour as a value; the enum lives in the root namespace (R8).
    private static bool? SplitQuery(MySqlContextOptionsBuilder mysql) =>
        mysql.QuerySplitting is { } behavior ? behavior == QuerySplittingBehavior.SplitQuery : null;

    private static MySqlContextOptionsBuilder Configure(Action<MySqlContextOptionsBuilder>? configure)
    {
        var mysql = new MySqlContextOptionsBuilder();
        configure?.Invoke(mysql);
        return mysql;
    }
}

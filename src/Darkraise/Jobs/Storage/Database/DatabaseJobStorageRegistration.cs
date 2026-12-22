using System.Diagnostics.CodeAnalysis;
using Darkraise.Data;
using Darkraise.DependencyInjection;
using Darkraise.Logging;

namespace Darkraise.Jobs.Storage.Database;

/// <summary>Registers <see cref="DatabaseJobStorage"/> as the storage of the Jobs module.</summary>
[Experimental("DRDATA001")]
public static class DatabaseJobStorageRegistration
{
    private const string StoreLogCategory = "Jobs.Storage";

    /// <summary>
    /// Keeps the jobs in a database through the data module, in place of the storage registered before.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Both delegates run when the storage is first resolved, not inside this call, so a delegate that throws
    /// surfaces at the first resolve of <see cref="IJobServer"/> or <see cref="IJobClient"/>. No statement is sent
    /// then either: with <see cref="DatabaseJobStorageOptions.AutoCreateTables"/> the tables are created on the
    /// store's first operation.
    /// </para>
    /// <para>
    /// Retries are on: before <paramref name="configureDatabase"/> runs, the options get
    /// <c>EnableRetryOnFailure()</c>, because one dropped connection on an outcome write otherwise leaves a finished
    /// job <c>Processing</c> until the abandoned-job sweep runs it again. The delegate's own
    /// <c>EnableRetryOnFailure(...)</c> replaces that setting, and a count of 0 turns retries off.
    /// </para>
    /// <para>
    /// When the container has an <see cref="ISimpleLoggerFactory"/>, the store's contexts log their commands to its
    /// <c>Darkraise.Data.DbContext</c> logger unless the delegate calls <c>UseLogger</c>, and the store logs to its
    /// <c>Jobs.Storage</c> logger.
    /// </para>
    /// <para>
    /// On PostgreSQL the database's default isolation level must be READ COMMITTED, PostgreSQL's own. Under a raised
    /// default no job is claimed twice, but a lost race is the server's serialization failure instead of a row count of
    /// zero: with retries on the statement is sent again and changes no row, and with retries off the failure is
    /// thrown from the storage call. On MySQL the default, REPEATABLE READ, is accepted: each conditional write reads
    /// the row's newest version, so a lost race is a row count of zero there too. On SQL Server the database should have
    /// <c>READ_COMMITTED_SNAPSHOT</c> on: without it concurrent workers deadlock on their claims, each deadlock costs a
    /// retry's wait, and with retries off it is thrown from the storage call.
    /// </para>
    /// </remarks>
    /// <param name="builder">The jobs builder.</param>
    /// <param name="configureDatabase">
    /// Names the provider and the connection, for example <c>db =&gt; db.UsePostgres(connectionString)</c>.
    /// </param>
    /// <param name="configureStorage">Sets the table names and whether the store creates its tables; null is the defaults.</param>
    /// <returns>The builder for chaining.</returns>
    /// <exception cref="ArgumentNullException">
    /// <paramref name="builder"/> or <paramref name="configureDatabase"/> is null.
    /// </exception>
    public static JobsBuilder UseDatabaseStorage(
        this JobsBuilder builder,
        Action<DbContextOptionsBuilder<JobStorageContext>> configureDatabase,
        Action<DatabaseJobStorageOptions>? configureStorage = null
    )
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(configureDatabase);
        return builder.UseStorage(resolver =>
        {
            ISimpleLoggerFactory? loggers = resolver.GetService<ISimpleLoggerFactory>();
            var database = new DbContextOptionsBuilder<JobStorageContext>();
            database.EnableRetryOnFailure();
            if (loggers is not null)
                database.UseLogger(loggers.CreateLogger(DataRegistration.LogCategory));
            configureDatabase(database);

            var storage = new DatabaseJobStorageOptions();
            configureStorage?.Invoke(storage);
            return new DatabaseJobStorage(
                database.Options,
                storage,
                loggers?.CreateLogger(StoreLogCategory),
                TimeProvider.System
            );
        });
    }
}

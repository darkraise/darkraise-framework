#if DATA_DRIVER_SQLSERVER
using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Testing.Behaviour.SqlServer;

namespace Darkraise.Data.Testing.Behaviour.Orm;

/// <summary>
/// A SQL Server scope: a schema, <c>drt_</c> and 16 lower-case hexadecimal digits, and a login of the same name that owns
/// it and has it as its default schema, so unqualified names are the scope's own. The login may create tables, views and
/// schemas, and nothing outside what it owns is visible to it. The database compares text as C# does (or, through
/// <see cref="OpenWithServerDefaultCollationAsync"/>, as the server's default collation does, ignoring case).
/// </summary>
public sealed class SqlServerServerScope : ServerScope
{
    // Both are created by tools/data/servers.py, where the admin login owns them.
    private const string BinaryDatabase = "darkraise_orm";
    private const string DefaultCollationDatabase = "darkraise_orm_ci";

    private const string Password = "Darkraise_row_1";

    private readonly DatabaseServer server;
    private readonly SqlServerSource source;

    private SqlServerServerScope(DatabaseServer server, string database, string schema)
    {
        this.server = server;
        DatabaseName = database;
        Home = schema;
        source = new SqlServerSource(SourceOptions(new SourceSettings()));
    }

    public override string Provider => "sqlserver";

    public override string DatabaseName { get; }

    public override DatabaseSource Source => source;

    /// <summary>The scope's schema, which is also the name of its login and user.</summary>
    public override string Home { get; }

    /// <summary>Opens a scope in the database with the server's default collation, not the binary one.</summary>
    public static async Task<ServerScope> OpenWithServerDefaultCollationAsync(
        DatabaseServer server,
        CancellationToken cancellationToken
    ) => await CreateAsync(server, cancellationToken, DefaultCollationDatabase).ConfigureAwait(false);

    internal static async Task<SqlServerServerScope> CreateAsync(
        DatabaseServer server,
        CancellationToken cancellationToken,
        string database = BinaryDatabase
    )
    {
        ArgumentNullException.ThrowIfNull(server);
        // BehaviourIsolationTests recognises a test schema by the literal "drt_" prefix.
        string schema = "drt_" + RandomNumberGenerator.GetHexString(16, lowercase: true);
        var scope = new SqlServerServerScope(server, database, schema);
        try
        {
            await scope
                .AdministerAsync(
                    cancellationToken,
                    $"CREATE LOGIN [{schema}] WITH PASSWORD = N'{Password}', CHECK_POLICY = OFF, DEFAULT_DATABASE = [{database}]",
                    $"CREATE USER [{schema}] FOR LOGIN [{schema}] WITH DEFAULT_SCHEMA = [{schema}]",
                    $"CREATE SCHEMA [{schema}] AUTHORIZATION [{schema}]",
                    $"GRANT CREATE TABLE, CREATE VIEW, CREATE SCHEMA TO [{schema}]",
                    // For the rows that wait until another session is blocked; the server grants it in master alone.
                    $"EXEC(N'USE master; GRANT VIEW SERVER STATE TO [{schema}]')"
                )
                .ConfigureAwait(false);
        }
        catch
        {
            await scope.DisposeAsync().ConfigureAwait(false);
            throw;
        }
        return scope;
    }

    private protected override DbContextOptionsBuilder<TContext> UseProvider<
        [DynamicallyAccessedMembers(DynamicallyAccessedMemberTypes.PublicProperties)] TContext
    >(DbContextOptionsBuilder<TContext> builder, bool chained, QuerySplittingBehavior? splitting) =>
        builder.UseSqlServer(
            source,
            options =>
            {
                if (splitting is { } behavior)
                    options.UseQuerySplittingBehavior(behavior);
            }
        );

    private protected override DatabaseSource CreateSource(SourceSettings settings) =>
        new SqlServerSource(SourceOptions(settings));

    private protected override async ValueTask DisposeScopeAsync()
    {
        await source.DisposeAsync().ConfigureAwait(false);
        await AdministerAsync(
                CancellationToken.None,
                // A session of a source the scope does not know would hold locks and keep the login from being dropped.
                $"""
                DECLARE @kill nvarchar(max) = (
                    SELECT STRING_AGG(CAST(N'BEGIN TRY KILL ' + CAST(session_id AS nvarchar(10)) + N' END TRY BEGIN CATCH END CATCH;' AS nvarchar(max)), N'')
                    FROM sys.dm_exec_sessions WHERE login_name = N'{Home}');
                EXEC sp_executesql @kill;
                """,
                $"""
                DECLARE @owner int = DATABASE_PRINCIPAL_ID(N'{Home}');
                DECLARE @keys nvarchar(max) = (
                    SELECT STRING_AGG(CAST(N'ALTER TABLE ' + QUOTENAME(s.name) + N'.' + QUOTENAME(OBJECT_NAME(f.parent_object_id))
                        + N' DROP CONSTRAINT ' + QUOTENAME(f.name) + N';' AS nvarchar(max)), N'')
                    FROM sys.foreign_keys f JOIN sys.schemas s ON s.schema_id = f.schema_id WHERE s.principal_id = @owner);
                DECLARE @objects nvarchar(max) = (
                    SELECT STRING_AGG(CAST(N'DROP ' + CASE o.type WHEN 'V' THEN N'VIEW ' WHEN 'U' THEN N'TABLE ' ELSE N'SEQUENCE ' END
                        + QUOTENAME(s.name) + N'.' + QUOTENAME(o.name) + N';' AS nvarchar(max)), N'') WITHIN GROUP (ORDER BY o.type DESC)
                    FROM sys.objects o JOIN sys.schemas s ON s.schema_id = o.schema_id
                    WHERE s.principal_id = @owner AND o.type IN ('V', 'U', 'SO'));
                DECLARE @schemas nvarchar(max) = (
                    SELECT STRING_AGG(CAST(N'DROP SCHEMA ' + QUOTENAME(name) + N';' AS nvarchar(max)), N'')
                    FROM sys.schemas WHERE principal_id = @owner);
                EXEC sp_executesql @keys;
                EXEC sp_executesql @objects;
                EXEC sp_executesql @schemas;
                """,
                $"DROP USER IF EXISTS [{Home}]",
                // A closed connection's session ends a moment later; until then the login counts as logged in (15434).
                $"""
                DECLARE @tries int = 0;
                WHILE EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'{Home}')
                BEGIN
                    BEGIN TRY
                        DROP LOGIN [{Home}];
                    END TRY
                    BEGIN CATCH
                        SET @tries += 1;
                        IF ERROR_NUMBER() <> 15434 OR @tries > 200 THROW;
                        WAITFOR DELAY '00:00:00.025';
                    END CATCH;
                END
                """
            )
            .ConfigureAwait(false);
    }

    private SqlServerSourceOptions SourceOptions(SourceSettings settings)
    {
        if (!settings.ConnectionReset)
            throw new NotSupportedException("The SQL Server driver always resets a used connection.");
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        options.InitialCatalog = DatabaseName;
        options.UserId = Home;
        options.Password = Password;
        options.MaxPoolSize = settings.MaximumPoolSize;
        options.IncludeErrorDetail = settings.IncludeErrorDetail;
        options.CurrentLanguage = settings.Language;
        return options;
    }

    // Runs each statement alone on one unpooled connection of the admin login. Rows that run side by side change the same
    // system tables, so a statement the server chose as a deadlock's victim runs again.
    private async Task AdministerAsync(CancellationToken cancellationToken, params string[] statements)
    {
        const int Tries = 5;
        SqlServerSourceOptions options = SqlServerServers.Options(server, "admin");
        options.InitialCatalog = DatabaseName;
        options.Pooling = false;
        await using var admin = new SqlServerSource(options);
        DatabaseConnection connection = await admin.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            foreach (string statement in statements)
            {
                for (int attempt = 1; ; attempt++)
                {
                    try
                    {
                        await connection.CreateCommand(statement).ExecuteAsync(cancellationToken).ConfigureAwait(false);
                        break;
                    }
                    catch (DatabaseServerException e) when (e.ErrorNumber == 1205 && attempt < Tries) { }
                }
            }
        }
    }
}
#endif

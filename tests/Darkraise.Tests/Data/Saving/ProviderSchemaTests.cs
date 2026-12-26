using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.Postgres;
using Darkraise.Data.Providers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Saving;

public sealed class ProviderSchemaTests
{
    private const string Connection =
        "Host=db.example;Port=6543;Username=owner;Password=secret;SSL Mode=Disable;Timeout=7;Database=app";

    public sealed class ManagedContext(DbContextOptions options) : DbContext(options)
    {
        public DbSet<Stamp> Stamps => Set<Stamp>();
    }

    [Fact]
    public async Task Statements()
    {
        await using var source = new PostgresSource(Connection);
        var schema = Assert.IsAssignableFrom<TransactionalSchema>(new PostgresProvider(source).Schema);

        Assert.Equal("SELECT pg_advisory_xact_lock($1)", schema.LockStatement);
        Assert.Equal("SELECT n FROM unnest($1::text[]) AS n WHERE to_regclass(n) IS NOT NULL", schema.ExistingTablesStatement);
        Assert.Equal("SELECT 1 FROM pg_database WHERE datname = $1", schema.DatabaseExistsStatement);
    }

    [Fact]
    public async Task Maintenance_source_copies_options()
    {
        await using var source = new PostgresSource(Connection);
        DatabaseSchema schema = new PostgresProvider(source).Schema;

        Assert.Equal("app", schema.DatabaseName);
        foreach (string maintenance in (string[])["postgres", "template1"])
        {
            await using var created = Assert.IsType<PostgresSource>(schema.CreateMaintenanceSource(maintenance));
            PostgresSourceOptions expected = PostgresSourceOptions.Parse(
                Connection.Replace("Database=app", "Database=" + maintenance)
            );
            Assert.Equal(maintenance, created.Options.Database);
            Assert.Equal(expected.ToString(), created.Options.ToString());
            Assert.Equal("secret", created.Options.Password);
            Assert.NotSame(source, created);
        }

        await using var nameless = new PostgresSource("Host=db.example;Username=owner");
        Assert.Null(new PostgresProvider(nameless).Schema.DatabaseName);
    }

    public static TheoryData<string, string?, bool, bool> Sqlstates =>
        new()
        {
            { "42P04", null, true, false },
            { "23505", "pg_database_datname_index", true, false },
            { "23505", "IX_Shelf_Name", false, false },
            { "23505", null, false, false },
            { "3D000", null, false, true },
            { "55006", null, false, false },
        };

    [Theory]
    [MemberData(nameof(Sqlstates))]
    public async Task Sqlstate_rules(string sqlState, string? constraint, bool alreadyExists, bool missing)
    {
        await using var source = new PostgresSource(Connection);
        DatabaseSchema schema = new PostgresProvider(source).Schema;
        DatabaseServerException error = Errors.Server(sqlState, null, constraint: constraint);

        Assert.Equal(alreadyExists, schema.IsAlreadyExists(error));
        Assert.Equal(missing, schema.IsMissingDatabase(error));
        Assert.False(schema.IsAlreadyExists(Errors.Broken()));
        Assert.False(schema.IsMissingDatabase(Errors.Broken()));
    }

    [Fact]
    public async Task ManageDatabase_option()
    {
        await using var source = new PostgresSource(Connection);
        DbContextOptions<ManagedContext> managed = new DbContextOptionsBuilder<ManagedContext>()
            .UsePostgres(Connection, postgres => postgres.ManageDatabase())
            .Options;
        DbContextOptions<ManagedContext> named = new DbContextOptionsBuilder<ManagedContext>()
            .UsePostgres(source, postgres => postgres.ManageDatabase("template1"))
            .Options;
        DbContextOptions<ManagedContext> plain = new DbContextOptionsBuilder<ManagedContext>().UsePostgres(Connection).Options;

        Assert.Equal("postgres", managed.MaintenanceDatabase);
        Assert.Equal("template1", named.MaintenanceDatabase);
        Assert.Null(plain.MaintenanceDatabase);
        Assert.Equal(plain.Provider!.ModelKey, managed.Provider!.ModelKey);
        Assert.Same(new ManagedContext(plain).GetModel(), new ManagedContext(managed).GetModel());
        Assert.Throws<ArgumentNullException>(() =>
            new DbContextOptionsBuilder<ManagedContext>().UsePostgres(Connection, postgres => postgres.ManageDatabase(null!))
        );
    }

    [Fact]
    public void Scripted_schema_shares_the_rules()
    {
        var maintenance = new ScriptedSource();
        var provider = new ScriptedProvider(new ScriptedSource());
        provider.ScriptedSchema.Database = "app";
        provider.ScriptedSchema.Maintenance = maintenance;

        var schema = Assert.IsAssignableFrom<TransactionalSchema>(provider.Schema);
        Assert.Same(maintenance, schema.CreateMaintenanceSource("postgres"));
        Assert.Equal(["postgres"], provider.ScriptedSchema.MaintenanceNames);
        schema.ClearIdle();
        Assert.Equal(1, provider.ScriptedSchema.ClearIdleCalls);
        Assert.Equal(PostgresSchema.Lock, schema.LockStatement);
        Assert.Equal("app", schema.DatabaseName);
        Assert.True(schema.IsAlreadyExists(Errors.Server("42P04", null)));
    }
}

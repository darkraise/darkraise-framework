#if DATA_DRIVER_SQLSERVER
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.SqlServer;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.SqlServer;

// The SQL Server driver and provider samples of src/Darkraise/Data/README.md: DriverDocumentationTests holds each README
// code block equal to the lines between its markers, and the behaviour suite runs them against every sqlserver server.
public static class Readme
{
    public sealed class Tea
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public decimal Price { get; set; }
        public DateTime AddedAt { get; set; }
        public byte[] Version { get; set; } = [];
    }

    public sealed class ShopDb(DbContextOptions<ShopDb> options) : DbContext(options)
    {
        public DbSet<Tea> Teas => Set<Tea>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Tea>(tea =>
            {
                tea.Property(t => t.Name).HasMaxLength(64);
                tea.Property(t => t.Version).IsRowVersion();
            });
        }
    }

    public static async Task Sqlserver_readme_provider_sample(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        await using ServerScope scope = await ServerScope.OpenAsync(server, cancellation);
        var source = (SqlServerSource)scope.Source;
        List<Tea> found;
        Tea sencha;
        byte[] inserted;

        // README:sqlserver-provider
        DbContextOptions<ShopDb> options = new DbContextOptionsBuilder<ShopDb>().UseSqlServer(source).Options;
        await using (var db = new ShopDb(options))
        {
            await db.Database.EnsureCreatedAsync(cancellation); // nvarchar(64), decimal(38,18), datetime2(7), rowversion
            sencha = new Tea
            {
                Name = "Sencha",
                Price = 4.50m,
                AddedAt = DateTime.UtcNow,
            };
            db.Teas.Add(sencha);
            await db.SaveChangesAsync(cancellation); // Id from IDENTITY and Version from the server, read back with OUTPUT
            inserted = sencha.Version;

            sencha.Price = 4.75m;
            await db.SaveChangesAsync(cancellation); // UPDATE ... WHERE ... AND [Version] = @p2; the new Version is read back
        }

        await using (var db = new ShopDb(options))
        {
            found = await db.Teas.AsNoTracking().Where(t => t.Price > 4m).ToListAsync(cancellation);
        }
        // README:end

        Check.Equal(1, found.Count, "the teas the query finds");
        Check.Equal(sencha.Id, found[0].Id, "the tea read back");
        Check.Equal(8, inserted.Length, "the row version the insert read back");
        Check.True(!inserted.SequenceEqual(sencha.Version), "the update changed the row version");
        Check.True(found[0].Version.SequenceEqual(sencha.Version), "the row version read back");
        Check.Equal(4.75m, found[0].Price, "the price read back");
        Check.Equal(DateTimeKind.Utc, found[0].AddedAt.Kind, "the kind of a DateTime read back");
    }

    public static async Task Sqlserver_readme_driver_sample(DatabaseServer server, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(server);
        SqlServerSourceOptions options = SqlServerServers.Options(server);
        List<string> notes = [];
        long inserted;
        DatabaseServerException? missing = null;

        // README:sqlserver-driver
        await using var source = new SqlServerSource(options);
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellation);
        await using (connection)
        {
            // A command without parameters runs at session scope, so the #temp table outlives it.
            await connection
                .CreateCommand("CREATE TABLE #notes (id int IDENTITY PRIMARY KEY, body nvarchar(100))")
                .ExecuteAsync(cancellation);

            // Parameters are named @p0, @p1, ... in the order they are added; the statement runs in sp_executesql.
            DatabaseCommand insert = connection.CreateCommand("INSERT INTO #notes (body) VALUES (@p0), (@p1)");
            insert.Parameters.Add("first");
            insert.Parameters.Add("second");
            inserted = await insert.ExecuteAsync(cancellation);

            DatabaseCommand select = connection.CreateCommand("SELECT id, body FROM #notes WHERE id >= @p0 ORDER BY id");
            select.Parameters.Add(1);
            RowReader reader = await select.ExecuteReaderAsync(cancellation);
            await using (reader)
            {
                while (await reader.ReadAsync(cancellation))
                    notes.Add($"{reader.GetInt32(0)}: {reader.GetString(1)}");
            }

            try
            {
                await connection.CreateCommand("SELECT * FROM dbo.drt_missing").ExecuteAsync(cancellation);
            }
            catch (DatabaseServerException error)
            {
                // error.ErrorNumber: 208; error.Message: "SQL Server error 208, class 16, state 1, ...: Invalid object
                // name 'dbo.drt_missing'.", the server's text included because 208 is on the allowlist.
                missing = error;
            }
        }
        // README:end

        Check.Equal(2L, inserted, "the rows the INSERT added");
        Check.Equal("1: first|2: second", string.Join('|', notes), "the rows read back");
        Check.Equal(208, missing?.ErrorNumber, "the missing table's error number");
        Check.True(
            missing?.Message.StartsWith("SQL Server error 208, class 16, ", StringComparison.Ordinal) == true
                && missing.Message.EndsWith(": Invalid object name 'dbo.drt_missing'.", StringComparison.Ordinal),
            $"the missing table's message: {missing?.Message}"
        );
    }
}
#endif

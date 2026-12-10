#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Sql;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// A database at the server's default collation compares strings case-insensitively; a column with UseCollation keeps
// the collation the model's DDL wrote for it (spec decision 3, A9).
public static class Collations
{
    public static async Task Mysql_collations_default_is_case_insensitive(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        await using var scope = await MySqlServerScope
            .OpenWithServerDefaultCollationAsync(server, cancellationToken)
            .ConfigureAwait(false);
        await using var context = new CollationsContext(scope.Options<CollationsContext>());
        // Schema creation on MySQL arrives later in the plan, so the row runs the DDL the model generates itself.
        foreach (
            string statement in SchemaOperations
                .Create(context.GetModel(), MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36))
                .Select(MySqlSqlDialect.Instance.Generate)
        )
        {
            Check.True(
                statement.Contains("`Name` varchar(100) NOT NULL", StringComparison.Ordinal)
                    && statement.Contains("`Exact` varchar(100) COLLATE utf8mb4_0900_bin NOT NULL", StringComparison.Ordinal),
                $"the DDL writes the collation only where the model asks: {statement}"
            );
            await scope.ExecuteAsync(statement, cancellationToken).ConfigureAwait(false);
        }

        context.Labels.Add(new CollationLabel { Name = "Bob", Exact = "Bob" });
        Check.Equal(1, await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false), "rows saved");

        await using var fresh = new CollationsContext(scope.Options<CollationsContext>());
        int byName = await fresh.Labels.Where(l => l.Name == "bob").CountAsync(cancellationToken).ConfigureAwait(false);
        Check.Equal(1, byName, "Name == \"bob\" matches \"Bob\" under the server's default collation");
        int byExact = await fresh.Labels.Where(l => l.Exact == "bob").CountAsync(cancellationToken).ConfigureAwait(false);
        Check.Equal(0, byExact, "Exact == \"bob\" does not match \"Bob\" under UseCollation(\"utf8mb4_0900_bin\")");
    }
}

public sealed class CollationLabel
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    public string Exact { get; set; } = "";
}

public sealed class CollationsContext(DbContextOptions<CollationsContext> options) : DbContext(options)
{
    public DbSet<CollationLabel> Labels => Set<CollationLabel>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<CollationLabel>(label =>
        {
            label.Property(l => l.Name).HasMaxLength(100);
            label.Property(l => l.Exact).HasMaxLength(100).UseCollation("utf8mb4_0900_bin");
        });
    }
}
#endif

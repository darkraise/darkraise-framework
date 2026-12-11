#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// The provider's first save, find and query, and its refusal of a non-strict session, each in its own server scope.
public static class ProviderBasics
{
    private const string PeopleTable =
        "CREATE TABLE `People` (`Id` int AUTO_INCREMENT PRIMARY KEY, `Name` varchar(100), `Age` int)";

    public static async Task Mysql_provider_basics_save_find_and_query(DatabaseServer server, CancellationToken cancellationToken)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellationToken).ConfigureAwait(false);
        await scope.ExecuteAsync(PeopleTable, cancellationToken).ConfigureAwait(false);
        await using var context = new ProviderBasicsContext(scope.Options<ProviderBasicsContext>());

        BasicsPerson[] people = [new() { Name = "Ann", Age = 28 }, new() { Name = "Bob", Age = 41 }];
        context.People.AddRange(people);
        Check.Equal(2, await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false), "rows saved");
        Check.Equal(1, people[0].Id, "the first generated key");
        Check.Equal(2, people[1].Id, "the second generated key");

        BasicsPerson? found = await context.People.FindAsync([2], cancellationToken).ConfigureAwait(false);
        Check.True(ReferenceEquals(people[1], found), "FindAsync(2) returns the second entity");

        await using var fresh = new ProviderBasicsContext(scope.Options<ProviderBasicsContext>());
        List<BasicsPerson> older = await fresh.People.Where(p => p.Age > 30).ToListAsync(cancellationToken).ConfigureAwait(false);
        string expected = string.Join(
            " ",
            people.Where(p => p.Age > 30).Select(p => $"{p.Id}:{p.Name}:{p.Age}").Order(StringComparer.Ordinal)
        );
        Check.Equal(
            expected,
            string.Join(" ", older.Select(p => $"{p.Id}:{p.Name}:{p.Age}").Order(StringComparer.Ordinal)),
            "Where(Age > 30) returns the LINQ to Objects rows"
        );
    }

    public static async Task Mysql_provider_basics_non_strict_session_is_refused(
        DatabaseServer server,
        CancellationToken cancellationToken
    )
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellationToken).ConfigureAwait(false);
        await scope.ExecuteAsync(PeopleTable, cancellationToken).ConfigureAwait(false);
        // One connection, never reset: the session's sql_mode reaches the context's save.
        var source = (MySqlSource)
            scope.CreateSource(settings =>
            {
                settings.MaximumPoolSize = 1;
                settings.ConnectionReset = false;
            });
        await ExecuteAsync(source, "SET SESSION sql_mode = ''", cancellationToken).ConfigureAwait(false);

        await using var context = new ProviderBasicsContext(
            new DbContextOptionsBuilder<ProviderBasicsContext>().UseMySql(source).Options
        );
        context.People.Add(new BasicsPerson { Name = "Ann", Age = 28 });
        InvalidOperationException error = await Check
            .ThrowsAsync<InvalidOperationException>(
                () => context.SaveChangesAsync(cancellationToken),
                "a save on a non-strict session"
            )
            .ConfigureAwait(false);
        Check.True(error.Message.Contains("sql_mode", StringComparison.Ordinal), $"the refusal names sql_mode: {error.Message}");

        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
        {
            RowReader reader = await connection
                .CreateCommand("SELECT COUNT(*) FROM `People`")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "a count row");
                Check.Equal(0L, reader.GetInt64(0), "rows stored after the refused save");
            }
        }
    }

    private static async Task ExecuteAsync(MySqlSource source, string sql, CancellationToken cancellationToken)
    {
        DatabaseConnection connection = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (connection.ConfigureAwait(false))
            await connection.CreateCommand(sql).ExecuteAsync(cancellationToken).ConfigureAwait(false);
    }
}

public sealed class BasicsPerson
{
    public int Id { get; set; }

    public string? Name { get; set; }

    public int Age { get; set; }
}

public sealed class ProviderBasicsContext(DbContextOptions<ProviderBasicsContext> options) : DbContext(options)
{
    public DbSet<BasicsPerson> People => Set<BasicsPerson>();
}
#endif

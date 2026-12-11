#if DATA_DRIVER_MYSQL
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Sql;
using Darkraise.Data.Testing.Behaviour.Orm;

namespace Darkraise.Data.Testing.Behaviour.MySql;

// Every scalar kind through MySQL's default store types: saved, found by key and queried, a Guid under both Guid Format
// values, every DateTime read as Utc (decision 6); an int over int unsigned computes as C# does, and a bigint unsigned
// above long.MaxValue fails its read naming the column (spec §3.3, A10, A11).
public static class StoreTypes
{
    public static async Task Mysql_store_types_every_kind_round_trips(DatabaseServer server, CancellationToken cancellationToken)
    {
        await using var scope = await ServerScope.OpenAsync(server, cancellationToken).ConfigureAwait(false);
        await RoundTripAsync(scope, scope.Options<StoreTypesContext>(), MySqlGuidFormat.Char36, cancellationToken)
            .ConfigureAwait(false);

        // The context's pooled connections go back to the scope's source: a raw rent of one reads a DATETIME as the
        // driver does, Unspecified.
        DatabaseConnection raw = await scope.Source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
        await using (raw.ConfigureAwait(false))
        {
            RowReader reader = await raw.CreateCommand("SELECT CAST('2026-12-10 10:30:00' AS DATETIME(6))")
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);
            await using (reader.ConfigureAwait(false))
            {
                Check.True(await reader.ReadAsync(cancellationToken).ConfigureAwait(false), "the raw DATETIME row");
                Check.Equal(DateTimeKind.Unspecified, reader.GetDateTime(0).Kind, "a raw read after the context's reads");
            }
        }

        MySqlSourceOptions options = MySqlServers.Options(server);
        options.Database = scope.DatabaseName;
        options.GuidFormat = MySqlGuidFormat.Binary16;
        await using var binary = new MySqlSource(options);
        await RoundTripAsync(
                scope,
                new DbContextOptionsBuilder<StoreTypesContext>().UseMySql(binary).Options,
                MySqlGuidFormat.Binary16,
                cancellationToken
            )
            .ConfigureAwait(false);
    }

    private static async Task RoundTripAsync(
        ServerScope scope,
        DbContextOptions<StoreTypesContext> options,
        MySqlGuidFormat guidFormat,
        CancellationToken cancellationToken
    )
    {
        string guidType = guidFormat == MySqlGuidFormat.Binary16 ? "binary(16)" : "char(36)";
        await using (var context = new StoreTypesContext(options))
        {
            // Schema creation on MySQL arrives later in the plan, so the row runs the DDL the model generates itself.
            foreach (
                string statement in SchemaOperations
                    .Create(context.GetModel(), MySqlStoreTypeMapping.For(guidFormat))
                    .Select(MySqlSqlDialect.Instance.Generate)
            )
            {
                foreach (
                    string column in new[]
                    {
                        $"`Key` {guidType} NOT NULL",
                        "`Money` decimal(65,28) NOT NULL",
                        "`At` datetime(6) NOT NULL",
                        "`AtOffset` datetime(6) NOT NULL",
                        "`Clock` time(6) NOT NULL",
                        "`Span` time(6) NOT NULL",
                        "`Text` longtext NOT NULL",
                        "`Code` varchar(16) NOT NULL",
                        "`Data` longblob NOT NULL",
                        "`Count` int unsigned NOT NULL",
                        "`Huge` bigint unsigned NOT NULL",
                    }
                )
                {
                    Check.True(
                        statement.Contains(column, StringComparison.Ordinal),
                        $"{guidFormat}: the DDL writes {column}: {statement}"
                    );
                }
                await scope.ExecuteAsync(statement, cancellationToken).ConfigureAwait(false);
            }

            context.Rows.AddRange(First, Second);
            Check.Equal(2, await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false), $"{guidFormat}: rows saved");
        }

        foreach (StoreTypeRow written in new[] { First, Second })
        {
            await using (var fresh = new StoreTypesContext(options))
            {
                StoreTypeRow? found = await fresh.Rows.FindAsync([written.Id], cancellationToken).ConfigureAwait(false);
                Check.True(found is not null, $"{guidFormat}: row {written.Id} is found by key");
                Compare(written, found!, $"{guidFormat}, FindAsync, row {written.Id}");
            }

            await using (var fresh = new StoreTypesContext(options))
            {
                Guid guid = written.Key;
                StoreTypeRow queried = await fresh
                    .Rows.Where(r => r.Key == guid)
                    .SingleAsync(cancellationToken)
                    .ConfigureAwait(false);
                Compare(written, queried, $"{guidFormat}, query on the Guid, row {written.Id}");
            }
        }

        await using (var fresh = new StoreTypesContext(options))
        {
            int id = First.Id;
            int difference = await fresh
                .Rows.Where(r => r.Id == id)
                .Select(r => r.Count - 10)
                .SingleAsync(cancellationToken)
                .ConfigureAwait(false);
            Check.Equal(
                First.Count - 10,
                difference,
                $"{guidFormat}: an int over int unsigned subtracts to a negative value as C# does"
            );
        }

        await scope
            .ExecuteAsync($"UPDATE `Rows` SET `Huge` = 18446744073709551615 WHERE `Id` = {First.Id}", cancellationToken)
            .ConfigureAwait(false);
        await using (var fresh = new StoreTypesContext(options))
        {
            InvalidOperationException thrown = await Check
                .ThrowsAsync<InvalidOperationException>(
                    () => fresh.Rows.ToListAsync(cancellationToken),
                    $"{guidFormat}: a bigint unsigned above long.MaxValue read into a long"
                )
                .ConfigureAwait(false);
            Check.True(
                thrown.Message.Contains("StoreTypeRow.Huge (column Huge", StringComparison.Ordinal),
                $"{guidFormat}: the failed read names the column: {thrown.Message}"
            );
        }

        await scope.ExecuteAsync("DROP TABLE `Rows`", cancellationToken).ConfigureAwait(false);
    }

    private static void Compare(StoreTypeRow expected, StoreTypeRow actual, string where)
    {
        Check.Equal(expected.Flag, actual.Flag, $"{where}: bool");
        Check.Equal(expected.Small, actual.Small, $"{where}: short");
        Check.Equal(expected.Number, actual.Number, $"{where}: int");
        Check.Equal(expected.Big, actual.Big, $"{where}: long");
        Check.Equal(expected.Real, actual.Real, $"{where}: float");
        Check.Equal(expected.Wide, actual.Wide, $"{where}: double");
        Check.Equal(expected.Money, actual.Money, $"{where}: decimal");
        Check.Equal(expected.Text, actual.Text, $"{where}: unbounded string");
        Check.Equal(expected.Code, actual.Code, $"{where}: bounded string");
        Check.True(expected.Data.AsSpan().SequenceEqual(actual.Data), $"{where}: bytes");
        Check.Equal(expected.Key, actual.Key, $"{where}: Guid");
        Check.Equal(expected.Day, actual.Day, $"{where}: DateOnly");
        Check.Equal(expected.Clock, actual.Clock, $"{where}: TimeOnly");
        Check.Equal(expected.At, actual.At, $"{where}: DateTime");
        Check.Equal(DateTimeKind.Utc, actual.At.Kind, $"{where}: the DateTime's Kind");
        Check.Equal(expected.AtOffset, actual.AtOffset, $"{where}: DateTimeOffset instant");
        Check.Equal(TimeSpan.Zero, actual.AtOffset.Offset, $"{where}: the DateTimeOffset's offset");
        Check.Equal(expected.Span, actual.Span, $"{where}: TimeSpan");
        Check.Equal(expected.Count, actual.Count, $"{where}: int over int unsigned");
        Check.Equal(expected.Huge, actual.Huge, $"{where}: long over bigint unsigned");
    }

    private static StoreTypeRow First =>
        new()
        {
            Id = 1,
            Flag = true,
            Small = short.MinValue,
            Number = int.MaxValue,
            Big = long.MinValue,
            Real = 1.5f,
            Wide = -1e300,
            // 28 digits after the point, C#'s largest scale.
            Money = 0.1234567890123456789012345678m,
            Text = "é😀",
            Code = "code",
            Data = [0, 1, 255],
            Key = new Guid("00112233-4455-6677-8899-aabbccddeeff"),
            Day = new DateOnly(1, 1, 1),
            Clock = new TimeOnly(23, 59, 59, 999, 999),
            At = new DateTime(2026, 11, 30, 1, 2, 3, 456, 789, DateTimeKind.Utc),
            AtOffset = new DateTimeOffset(2026, 11, 30, 1, 2, 3, 456, 789, TimeSpan.Zero),
            Span = TimeSpan.FromDays(-3) + new TimeSpan(0, 1, 2, 3, 4, 5),
            Count = 3,
            Huge = long.MaxValue,
        };

    private static StoreTypeRow Second =>
        new()
        {
            Id = 2,
            Real = -0.25f,
            Wide = 2.25,
            Money = decimal.MaxValue,
            Text = "",
            Code = "",
            Data = [],
            Key = Guid.Empty,
            Day = new DateOnly(2026, 12, 10),
            Clock = new TimeOnly(10, 30),
            At = new DateTime(2026, 12, 10, 10, 30, 0, DateTimeKind.Utc),
            AtOffset = new DateTimeOffset(2026, 12, 10, 10, 30, 0, TimeSpan.Zero),
            Span = TimeSpan.Zero,
        };
}

public sealed class StoreTypeRow
{
    public int Id { get; set; }

    public bool Flag { get; set; }

    public short Small { get; set; }

    public int Number { get; set; }

    public long Big { get; set; }

    public float Real { get; set; }

    public double Wide { get; set; }

    public decimal Money { get; set; }

    public string Text { get; set; } = "";

    public string Code { get; set; } = "";

    public byte[] Data { get; set; } = [];

    public Guid Key { get; set; }

    public DateOnly Day { get; set; }

    public TimeOnly Clock { get; set; }

    public DateTime At { get; set; }

    public DateTimeOffset AtOffset { get; set; }

    public TimeSpan Span { get; set; }

    public int Count { get; set; }

    public long Huge { get; set; }
}

public sealed class StoreTypesContext(DbContextOptions<StoreTypesContext> options) : DbContext(options)
{
    public DbSet<StoreTypeRow> Rows => Set<StoreTypeRow>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<StoreTypeRow>(row =>
        {
            row.Property(r => r.Id).ValueGeneratedNever();
            row.Property(r => r.Code).HasMaxLength(16);
            row.Property(r => r.Count).HasColumnType("int unsigned");
            row.Property(r => r.Huge).HasColumnType("bigint unsigned");
        });
    }
}
#endif

using System.Data.Common;
using Darkraise.Benchmarks.Data;
using Microsoft.Data.SqlClient;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.EntityFrameworkCore.Storage;
using MySql.Data.MySqlClient;
using Npgsql;

namespace EfCoreBench;

internal sealed class BenchContext(DbContextOptions<BenchContext> options, string provider) : DbContext(options)
{
    public const string CustomerTable = "bench_customer";
    public const string InsertTable = "bench_insert";

    // Spec 3.2's pinned store types, so no package default decides them.
    private static readonly Dictionary<string, string[]> StoreTypes = new(StringComparer.Ordinal)
    {
        ["postgres"] =
        [
            "bigint",
            "varchar(64)",
            "varchar(128)",
            "char(2)",
            "boolean",
            "integer",
            "numeric(18,2)",
            "double precision",
            "timestamp with time zone",
            "uuid",
            "varchar(256)",
        ],
        ["mysql"] =
        [
            "bigint",
            "varchar(64)",
            "varchar(128)",
            "char(2)",
            "tinyint(1)",
            "int",
            "decimal(18,2)",
            "double",
            "datetime(6)",
            "char(36)",
            "varchar(256)",
        ],
        ["sqlserver"] =
        [
            "bigint",
            "nvarchar(64)",
            "nvarchar(128)",
            "nchar(2)",
            "bit",
            "int",
            "decimal(18,2)",
            "float",
            "datetime2",
            "uniqueidentifier",
            "nvarchar(256)",
        ],
        ["sqlite"] = ["INTEGER", "TEXT", "TEXT", "TEXT", "INTEGER", "INTEGER", "TEXT", "REAL", "TEXT", "TEXT", "TEXT"],
    };

    public const string Columns = "id, name, email, country, is_active, visits, balance, score, created, external_id, notes";

    public DbSet<BenchCustomer> Customers => Set<BenchCustomer>(CustomerTable);

    public DbSet<BenchCustomer> Inserts => Set<BenchCustomer>(InsertTable);

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        string[] types = StoreTypes[provider];
        modelBuilder.SharedTypeEntity<BenchCustomer>(
            CustomerTable,
            entity =>
            {
                Map(entity, CustomerTable, types);
                entity.HasIndex(c => new { c.Country, c.Created });
            }
        );
        modelBuilder.SharedTypeEntity<BenchCustomer>(InsertTable, entity => Map(entity, InsertTable, types));
    }

    private static void Map(EntityTypeBuilder<BenchCustomer> entity, string table, string[] types)
    {
        entity.ToTable(table);
        entity.HasKey(c => c.Id);
        entity.Property(c => c.Id).ValueGeneratedNever().HasColumnName("id").HasColumnType(types[0]);
        entity.Property(c => c.Name).HasColumnName("name").HasColumnType(types[1]).IsRequired();
        entity.Property(c => c.Email).HasColumnName("email").HasColumnType(types[2]).IsRequired();
        entity.Property(c => c.Country).HasColumnName("country").HasColumnType(types[3]).IsRequired();
        entity.Property(c => c.IsActive).HasColumnName("is_active").HasColumnType(types[4]);
        entity.Property(c => c.Visits).HasColumnName("visits").HasColumnType(types[5]);
        entity.Property(c => c.Balance).HasColumnName("balance").HasColumnType(types[6]);
        entity.Property(c => c.Score).HasColumnName("score").HasColumnType(types[7]);
        entity.Property(c => c.Created).HasColumnName("created").HasColumnType(types[8]);
        entity.Property(c => c.ExternalId).HasColumnName("external_id").HasColumnType(types[9]);
        entity.Property(c => c.Notes).HasColumnName("notes").HasColumnType(types[10]);
    }
}

// The table of orm.blob in a model of its own: the cold start then builds the model of its rows alone.
internal sealed class BenchBlobContext(DbContextOptions<BenchBlobContext> options, string provider) : DbContext(options)
{
    public const string BlobTable = "bench_blob";

    public DbSet<BenchBlob> Blobs => Set<BenchBlob>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        // MySQL's blob ends one byte short of an array's 64 KiB.
        (string id, string content) = provider switch
        {
            "postgres" => ("bigint", "bytea"),
            "mysql" => ("bigint", "mediumblob"),
            "sqlserver" => ("bigint", "varbinary(max)"),
            _ => ("INTEGER", "BLOB"),
        };
        EntityTypeBuilder<BenchBlob> entity = modelBuilder.Entity<BenchBlob>();
        entity.ToTable(BlobTable);
        entity.HasKey(b => b.Id);
        entity.Property(b => b.Id).ValueGeneratedNever().HasColumnName("id").HasColumnType(id);
        entity.Property(b => b.Content).HasColumnName("content").HasColumnType(content).IsRequired();
    }
}

internal static class Providers
{
    public static string ConnectionString(Connection connection) =>
        connection.Provider switch
        {
            "postgres" => new NpgsqlConnectionStringBuilder
            {
                Host = connection.Host,
                Port = connection.Port,
                Username = connection.User,
                Password = connection.Password,
                Database = connection.Database,
                SslMode = SslMode.Disable,
            }.ConnectionString,
            "mysql" => new MySqlConnectionStringBuilder
            {
                Server = connection.Host,
                Port = (uint)connection.Port,
                UserID = connection.User,
                Password = connection.Password,
                Database = connection.Database,
                SslMode = MySqlSslMode.Disabled,
                AllowPublicKeyRetrieval = true,
            }.ConnectionString,
            "sqlserver" => new SqlConnectionStringBuilder
            {
                DataSource = connection.Host + "," + connection.Port.ToString(System.Globalization.CultureInfo.InvariantCulture),
                UserID = connection.User,
                Password = connection.Password,
                InitialCatalog = connection.Database,
                Encrypt = SqlConnectionEncryptOption.Optional,
            }.ConnectionString,
            "sqlite" => new SqliteConnectionStringBuilder { DataSource = connection.Path }.ConnectionString,
            _ => throw new ArgumentException("unknown provider " + connection.Provider, nameof(connection)),
        };

    public static DbContextOptions<TContext> Options<TContext>(Connection connection)
        where TContext : DbContext
    {
        string text = ConnectionString(connection);
        var builder = new DbContextOptionsBuilder<TContext>();
        _ = connection.Provider switch
        {
            "postgres" => builder.UseNpgsql(text),
            "mysql" => builder.UseMySQL(text),
            "sqlserver" => builder.UseSqlServer(text),
            _ => builder.UseSqlite(text),
        };
        return builder.Options;
    }

    public static DbConnection CreateConnection(string provider, string connectionString) =>
        provider switch
        {
            "postgres" => new NpgsqlConnection(connectionString),
            "mysql" => new MySqlConnection(connectionString),
            "sqlserver" => new SqlConnection(connectionString),
            _ => new SqliteConnection(connectionString),
        };
}

internal static class Seeder
{
    private const int Chunk = 1_000;

    public static async Task<string> SeedAsync(Connection connection)
    {
        if (connection.Provider == "sqlite")
        {
            SqliteConnection.ClearAllPools();
            File.Delete(connection.Path!);
        }

        DbContextOptions<BenchContext> options = Providers.Options<BenchContext>(connection);
        var context = new BenchContext(options, connection.Provider);
        await using (context.ConfigureAwait(false))
        {
            await context.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS " + BenchContext.InsertTable).ConfigureAwait(false);
            await context.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS " + BenchContext.CustomerTable).ConfigureAwait(false);
            await context.GetService<IRelationalDatabaseCreator>().CreateTablesAsync().ConfigureAwait(false);
        }

        for (int start = 0; start < BenchDataset.RowCount; start += Chunk)
        {
            var chunk = new BenchContext(options, connection.Provider);
            await using (chunk.ConfigureAwait(false))
            {
                for (int i = start; i < start + Chunk; i++)
                    chunk.Customers.Add(BenchDataset.Row(i));
                await chunk.SaveChangesAsync().ConfigureAwait(false);
            }
        }

        var blobs = new BenchBlobContext(Providers.Options<BenchBlobContext>(connection), connection.Provider);
        await using (blobs.ConfigureAwait(false))
        {
            await blobs.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS " + BenchBlobContext.BlobTable).ConfigureAwait(false);
            await blobs.GetService<IRelationalDatabaseCreator>().CreateTablesAsync().ConfigureAwait(false);
            blobs.Blobs.AddRange(Enumerable.Range(0, BenchDataset.BlobCount).Select(BenchDataset.Blob));
            await blobs.SaveChangesAsync().ConfigureAwait(false);
        }

        return await ServerVersionAsync(connection).ConfigureAwait(false);
    }

    private static async Task<string> ServerVersionAsync(Connection connection)
    {
        string query = connection.Provider switch
        {
            "postgres" => "SELECT version()",
            "mysql" => "SELECT VERSION()",
            "sqlserver" => "SELECT @@VERSION",
            _ => "SELECT sqlite_version()",
        };
        DbConnection db = Providers.CreateConnection(connection.Provider, Providers.ConnectionString(connection));
        await using (db.ConfigureAwait(false))
        {
            await db.OpenAsync().ConfigureAwait(false);
            DbCommand command = db.CreateCommand();
            await using (command.ConfigureAwait(false))
            {
                command.CommandText = query;
                object? value = await command.ExecuteScalarAsync().ConfigureAwait(false);
                return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
            }
        }
    }
}

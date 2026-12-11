using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Drivers.MySql;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.MySql;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class CollationTests
{
    public sealed class Context;

    public sealed class Customer
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";

        public string Code { get; set; } = "";

        public int Rank { get; set; }
    }

    public sealed class Region
    {
        public string Code { get; set; } = "";

        public ICollection<Shop> Shops { get; set; } = [];
    }

    public sealed class Shop
    {
        public int Id { get; set; }

        public string RegionCode { get; set; } = "";

        public Region? Region { get; set; }
    }

    private static readonly (StoreTypeMapping Mapping, SqlDialect Dialect, string Product)[] Providers =
    [
        (PostgresStoreTypeMapping.Instance, PostgresSqlDialect.Instance, "PostgreSQL"),
        (MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36), MySqlSqlDialect.Instance, "MySQL"),
    ];

    private static ModelBuilder Customers(Action<ModelBuilder> configure)
    {
        var builder = new ModelBuilder();
        builder.Entity<Customer>();
        configure(builder);
        return builder;
    }

    private static ModelBuilder Shops(string? keyCollation, string? foreignKeyCollation)
    {
        var builder = new ModelBuilder();
        builder.Entity<Region>(region =>
        {
            region.HasKey(r => r.Code);
            if (keyCollation is not null)
                region.Property(r => r.Code).UseCollation(keyCollation);
        });
        builder.Entity<Shop>(shop =>
        {
            shop.HasOne(s => s.Region).WithMany(r => r.Shops).HasForeignKey(s => s.RegionCode);
            if (foreignKeyCollation is not null)
                shop.Property(s => s.RegionCode).UseCollation(foreignKeyCollation);
        });
        return builder;
    }

    private static string Table(ModelBuilder builder, StoreTypeMapping mapping, SqlDialect dialect, string product, string table)
    {
        RuntimeModel model = builder.Build(typeof(Context), mapping, NullabilityReaders.Create());
        return Assert.Single(
            SchemaOperations.Create(model, mapping).Select(dialect.Generate),
            text => text.StartsWith("CREATE TABLE " + dialect.Quote(table) + " ", StringComparison.Ordinal)
        );
    }

    private static string Failure(ModelBuilder builder, StoreTypeMapping mapping) =>
        Assert
            .Throws<InvalidOperationException>(() => builder.Build(typeof(Context), mapping, NullabilityReaders.Create()))
            .Message;

    [Fact]
    public void Property_and_model_collations()
    {
        string postgres = Table(
            Customers(b => b.Entity<Customer>().Property(c => c.Name).UseCollation("c1")),
            PostgresStoreTypeMapping.Instance,
            PostgresSqlDialect.Instance,
            "PostgreSQL",
            "Customer"
        );
        Assert.Contains("\"Name\" text COLLATE \"c1\" NOT NULL", postgres, StringComparison.Ordinal);
        Assert.Equal(2, postgres.Split("COLLATE").Length);

        string mysql = Table(
            Customers(b => b.Entity<Customer>().Property(c => c.Name).UseCollation("c1")),
            MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36),
            MySqlSqlDialect.Instance,
            "MySQL",
            "Customer"
        );
        Assert.Contains("`Name` longtext COLLATE c1 NOT NULL", mysql, StringComparison.Ordinal);
        Assert.Equal(2, mysql.Split("COLLATE").Length);

        foreach ((StoreTypeMapping mapping, SqlDialect dialect, string product) in Providers)
        {
            string both = Table(
                Customers(b =>
                {
                    b.UseCollation("c2");
                    b.Entity<Customer>().Property(c => c.Name).UseCollation("c1");
                }),
                mapping,
                dialect,
                product,
                "Customer"
            );
            Assert.Contains(
                dialect.Quote("Name")
                    + " "
                    + mapping.StoreType(ScalarKind.String, null, keyed: false)
                    + " "
                    + dialect.Collate("c1"),
                both,
                StringComparison.Ordinal
            );
            Assert.Contains(
                dialect.Quote("Code")
                    + " "
                    + mapping.StoreType(ScalarKind.String, null, keyed: false)
                    + " "
                    + dialect.Collate("c2"),
                both,
                StringComparison.Ordinal
            );
            Assert.Equal(3, both.Split("COLLATE").Length);

            RuntimeModel plain = Customers(_ => { }).Build(typeof(Context), mapping, NullabilityReaders.Create());
            Assert.All(
                SchemaOperations.Create(plain, mapping).Select(dialect.Generate),
                text => Assert.DoesNotContain("COLLATE", text, StringComparison.Ordinal)
            );
            Assert.All(
                SchemaOperations
                    .Create(Shops(null, null).Build(typeof(Context), mapping, NullabilityReaders.Create()), mapping)
                    .Select(dialect.Generate),
                text => Assert.DoesNotContain("COLLATE", text, StringComparison.Ordinal)
            );
        }
    }

    [Fact]
    public void Refusals_and_inheritance()
    {
        foreach ((StoreTypeMapping mapping, _, _) in Providers)
        {
            string onInt = Failure(Customers(b => b.Entity<Customer>().Property(c => c.Rank).UseCollation("c1")), mapping);
            Assert.Contains("Customer.Rank", onInt, StringComparison.Ordinal);
            Assert.Contains("collation", onInt, StringComparison.Ordinal);
        }

        string spaced = Failure(
            Customers(b => b.Entity<Customer>().Property(c => c.Name).UseCollation("utf8 bin")),
            MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36)
        );
        Assert.Contains("Customer.Name", spaced, StringComparison.Ordinal);
        Assert.Contains("'utf8 bin'", spaced, StringComparison.Ordinal);
        string modelSpaced = Failure(
            Customers(b => b.UseCollation("utf8 bin")),
            MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36)
        );
        Assert.Contains("'utf8 bin'", modelSpaced, StringComparison.Ordinal);
        Assert.Contains(
            "\"Name\" text COLLATE \"utf8 bin\"",
            Table(
                Customers(b => b.Entity<Customer>().Property(c => c.Name).UseCollation("utf8 bin")),
                PostgresStoreTypeMapping.Instance,
                PostgresSqlDialect.Instance,
                "PostgreSQL",
                "Customer"
            ),
            StringComparison.Ordinal
        );

        string inherited = Table(
            Shops("c1", null),
            MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36),
            MySqlSqlDialect.Instance,
            "MySQL",
            "Shop"
        );
        Assert.Contains("`RegionCode` varchar(255) COLLATE c1 NOT NULL", inherited, StringComparison.Ordinal);
        string modelWide = Table(
            Shops("c1", null).UseCollation("c2"),
            MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36),
            MySqlSqlDialect.Instance,
            "MySQL",
            "Shop"
        );
        Assert.Contains("`RegionCode` varchar(255) COLLATE c1 NOT NULL", modelWide, StringComparison.Ordinal);
        Assert.DoesNotContain(
            "COLLATE",
            Table(Shops("c1", null), PostgresStoreTypeMapping.Instance, PostgresSqlDialect.Instance, "PostgreSQL", "Shop"),
            StringComparison.Ordinal
        );
        Assert.Contains(
            "`RegionCode` varchar(255) COLLATE c1 NOT NULL",
            Table(
                Shops("c1", "c1"),
                MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36),
                MySqlSqlDialect.Instance,
                "MySQL",
                "Shop"
            ),
            StringComparison.Ordinal
        );

        string differing = Failure(Shops("c1", "c2"), MySqlStoreTypeMapping.For(MySqlGuidFormat.Char36));
        Assert.Contains("Shop.RegionCode", differing, StringComparison.Ordinal);
        Assert.Contains("Region.Code", differing, StringComparison.Ordinal);
        Assert.Contains("c1", differing, StringComparison.Ordinal);
        Assert.Contains("c2", differing, StringComparison.Ordinal);
        Table(Shops("c1", "c2"), PostgresStoreTypeMapping.Instance, PostgresSqlDialect.Instance, "PostgreSQL", "Shop");
    }
}

using System.Security.Cryptography;
using System.Text;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class IdentifierNameTests
{
    public sealed class ShopContext;

    public sealed class Ledger
    {
        public int Id { get; set; }

        public int A { get; set; }

        public int B { get; set; }
    }

    [Fact]
    public void Short_name_unchanged()
    {
        string name = new('n', 63);

        Assert.Same(name, IdentifierNames.Shorten(name, 63));
        Assert.Equal(63, IdentifierNames.ByteLength(name));
    }

    [Fact]
    public void Long_name_shortened()
    {
        string name = string.Concat(Enumerable.Range(0, 70).Select(i => (char)('a' + (i % 26))));

        string shortened = IdentifierNames.Shorten(name, 63);

        Assert.Equal(63, Encoding.UTF8.GetByteCount(shortened));
        Assert.Equal(name[..54] + "_" + Hash(name), shortened);
        Assert.Equal(shortened, IdentifierNames.Shorten(name, 63));

        // 30 three-byte characters are 90 bytes; 54 bytes leave room for 18 of them, never a split character.
        string wide = new('語', 30);
        string cut = IdentifierNames.Shorten(wide, 63);
        Assert.Equal(new string('語', 18) + "_" + Hash(wide), cut);
        Assert.Equal(63, IdentifierNames.ByteLength(cut));

        // One byte then 3-byte characters: 'x' and 17 of them are 52 bytes, and an 18th would need 55, over the 54 left.
        string mixed = "x" + new string('語', 30);
        string mixedCut = IdentifierNames.Shorten(mixed, 63);
        Assert.Equal("x" + new string('語', 17) + "_" + Hash(mixed), mixedCut);
        Assert.True(IdentifierNames.ByteLength(mixedCut) <= 63);
    }

    [Fact]
    public void Convention_names_shortened_at_build()
    {
        string table = new('t', 62);
        ModelBuilder model = new();
        model.Entity<Ledger>(ledger =>
        {
            ledger.ToTable(table);
            ledger.HasIndex(l => new { l.A, l.B });
        });

        RuntimeEntityType entity = Assert.Single(Build(model).EntityTypes);

        Assert.Equal(IdentifierNames.Shorten("PK_" + table, 63), entity.Key!.Name);
        Assert.Equal(63, IdentifierNames.ByteLength(entity.Key.Name));
        Assert.Equal(IdentifierNames.Shorten("IX_" + table + "_A_B", 63), Assert.Single(entity.Indexes).Name);
        Assert.Equal(63, IdentifierNames.ByteLength(entity.Indexes[0].Name));

        string keyName = new('k', 70);
        string indexName = new('i', 70);
        ModelBuilder named = new();
        named.Entity<Ledger>(ledger =>
        {
            ledger.ToTable(table);
            ledger.HasKey(l => l.Id).HasName(keyName);
            ledger.HasIndex(l => new { l.A, l.B }).HasDatabaseName(indexName);
        });

        RuntimeEntityType kept = Assert.Single(Build(named).EntityTypes);

        Assert.Equal(keyName, kept.Key!.Name);
        Assert.Equal(indexName, Assert.Single(kept.Indexes).Name);
    }

    private static string Hash(string name) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)))[..8];

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());
}

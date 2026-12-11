using System.ComponentModel.DataAnnotations;
using Darkraise.Data;
using Darkraise.Data.Metadata;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Testing.Query;
using Xunit;

namespace Darkraise.Tests.Data.Model;

public sealed class KeylessModelTests
{
    public sealed class ShopContext;

    public sealed class Reading
    {
        public int Id { get; set; }

        public string Label { get; set; } = "";
    }

    public sealed class Annotated
    {
        [Key]
        public int Code { get; set; }

        public string Label { get; set; } = "";
    }

    [Fact]
    public void Keyless_builds_without_key()
    {
        ModelBuilder model = new();
        model.Entity<Reading>().HasNoKey();

        RuntimeEntityType entity = Assert.Single(Build(model).EntityTypes);

        Assert.True(entity.IsKeyless);
        Assert.Null(entity.Key);
        Assert.True(entity.HasTable);
        Assert.False(entity.HasView);
        Assert.Equal("Reading", entity.Table);
        Assert.Equal(["Id", "Label"], entity.Properties.Select(property => property.Name));
        Assert.All(entity.Properties, property => Assert.Equal(ValueGeneration.Never, property.Generated));
    }

    [Fact]
    public void ToView_names_view_and_drops_table()
    {
        ModelBuilder model = new();
        model.Entity<Reading>().HasNoKey().ToView("v", "s").ToTable("x").HasIndex(r => r.Label);

        RuntimeEntityType entity = Assert.Single(Build(model).EntityTypes);

        Assert.True(entity.HasView);
        Assert.Equal("v", entity.View);
        Assert.Equal("s", entity.ViewSchema);
        Assert.False(entity.HasTable);

        ModelBuilder unnamed = new();
        unnamed.Entity<Reading>().HasNoKey().ToView(null);

        RuntimeEntityType none = Assert.Single(Build(unnamed).EntityTypes);

        Assert.True(none.HasView);
        Assert.Null(none.View);
        Assert.False(none.HasTable);
    }

    [Fact]
    public void Views_share_no_table()
    {
        ModelBuilder model = new();
        model.Entity<Reading>().HasNoKey().ToView("v").ToTable("same");
        model.Entity<Annotated>().ToTable("same");

        Assert.Equal(2, Build(model).EntityTypes.Count);
    }

    [Fact]
    public void Annotation_key_with_HasNoKey_is_keyless()
    {
        ModelBuilder model = new();
        model.Entity<Annotated>().HasNoKey();

        RuntimeEntityType entity = Assert.Single(Build(model).EntityTypes);

        Assert.True(entity.IsKeyless);
        Assert.Null(entity.Key);
    }

    [Theory]
    [InlineData("has-key", "Reading", null, "HasNoKey")]
    [InlineData("generated", "Reading", "Id", "HasNoKey")]
    [InlineData("view-with-key", "Reading", null, "HasNoKey()")]
    public void Build_failures(string name, string entity, string? property, string fix)
    {
        ModelBuilder model = new();
        switch (name)
        {
            case "has-key":
                model.Entity<Reading>().HasNoKey().HasKey(r => r.Id);
                break;
            case "generated":
                model.Entity<Reading>().HasNoKey().Property(r => r.Id).ValueGeneratedOnAdd();
                break;
            default:
                model.Entity<Reading>().ToView("v");
                break;
        }

        string[] lines = Assert
            .Throws<InvalidOperationException>(() => Build(model))
            .Message.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(2, lines.Length);
        string line = lines[1];
        Assert.StartsWith($"- ShopContext: {entity}{(property is null ? "" : "." + property)}: ", line, StringComparison.Ordinal);
        Assert.Contains(fix, line[line.IndexOf(" Fix: ", StringComparison.Ordinal)..], StringComparison.Ordinal);
    }

    [Fact]
    public void Raw_model_maps_views()
    {
        using RawBookContext context = RawBookContext.Offline();
        RuntimeModel model = context.GetModel();

        RuntimeEntityType stat = model.FindEntityType(typeof(BookStat))!;
        Assert.True(stat.IsKeyless);
        Assert.Equal("book_stats", stat.View);
        Assert.False(stat.HasTable);
        Assert.Equal("title_text", stat.Properties.Single(property => property.Name == "Title").Column);

        RuntimeEntityType unmapped = model.FindEntityType(typeof(Unmapped))!;
        Assert.True(unmapped.IsKeyless);
        Assert.True(unmapped.HasView);
        Assert.Null(unmapped.View);

        Assert.False(model.FindEntityType(typeof(Patron))!.IsKeyless);
        Assert.Null(model.FindEntityType(typeof(TitleYear)));
    }

    private static RuntimeModel Build(ModelBuilder model) =>
        model.Build(typeof(ShopContext), PostgresStoreTypeMapping.Instance, NullabilityReaders.Create());
}

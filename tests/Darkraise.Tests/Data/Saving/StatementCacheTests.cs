using Darkraise.Data;
using Darkraise.Data.Metadata;

namespace Darkraise.Tests.Data.Saving;

public sealed class StatementCacheTests
{
    private const string ConnectionString = "Host=localhost;Username=none;Database=none";

    public sealed class Note
    {
        public int Id { get; set; }

        public string Body { get; set; } = "";
    }

    public sealed class Tag
    {
        public int Id { get; set; }
    }

    public sealed class CacheContext(DbContextOptions options) : DbContext(options)
    {
        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Note>();
            modelBuilder.Entity<Tag>();
        }
    }

    [Fact]
    public void Same_key_builds_once()
    {
        var cache = new StatementCache();
        (RuntimeEntityType note, _) = EntityTypes();
        int builds = 0;
        string Build() => $"text {++builds}";

        string first = cache.GetOrAdd(note, StatementForm.Insert, [0b11], Build);
        string second = cache.GetOrAdd(note, StatementForm.Insert, [0b11], Build);
        cache.GetOrAdd(note, StatementForm.Insert, [0b01], Build);
        cache.GetOrAdd(note, StatementForm.Update, [0b11], Build);

        Assert.Same(first, second);
        Assert.Equal(3, builds);
    }

    [Fact]
    public void Caps_at_256_per_entity_type()
    {
        var cache = new StatementCache();
        (RuntimeEntityType note, RuntimeEntityType tag) = EntityTypes();
        int builds = 0;
        string Build() => $"text {++builds}";
        for (ulong bits = 0; bits < 256; bits++)
            cache.GetOrAdd(note, StatementForm.Update, [bits], Build);
        builds = 0;

        cache.GetOrAdd(note, StatementForm.Update, [256], Build);
        cache.GetOrAdd(note, StatementForm.Update, [256], Build);
        Assert.Equal(2, builds);

        cache.GetOrAdd(note, StatementForm.Update, [7], Build);
        Assert.Equal(2, builds);

        cache.GetOrAdd(tag, StatementForm.Update, [256], Build);
        cache.GetOrAdd(tag, StatementForm.Update, [256], Build);
        Assert.Equal(3, builds);
    }

    [Fact]
    public void Shared_by_contexts_of_one_model()
    {
        using var first = new CacheContext(Options());
        using var second = new CacheContext(Options());

        Assert.Same(first.GetStatements(), second.GetStatements());
    }

    private static (RuntimeEntityType Note, RuntimeEntityType Tag) EntityTypes()
    {
        using var context = new CacheContext(Options());
        RuntimeModel model = context.GetModel();
        return (model.FindEntityType(typeof(Note))!, model.FindEntityType(typeof(Tag))!);
    }

    private static DbContextOptions<CacheContext> Options() =>
        new DbContextOptionsBuilder<CacheContext>().UsePostgres(ConnectionString).Options;
}

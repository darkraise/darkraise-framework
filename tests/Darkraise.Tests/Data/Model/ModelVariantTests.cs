using System.Collections.Concurrent;
using Darkraise.Data;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Model;

public sealed class ModelVariantTests
{
    public sealed class Thing
    {
        public int Id { get; set; }
    }

    public sealed class VariantContext(DbContextOptions<VariantContext> options, string variant) : DbContext(options)
    {
        private static readonly ConcurrentDictionary<string, int> Builds = new();

        internal override object? ModelVariant => variant;

        public static int BuildsOf(string variant) => Builds.GetValueOrDefault(variant);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Builds.AddOrUpdate(variant, 1, (_, count) => count + 1);
            modelBuilder.Entity<Thing>().ToTable(variant + "_Things");
        }
    }

    public sealed class PlainContext(DbContextOptions<PlainContext> options) : DbContext(options)
    {
        private static int builds;

        public static int Builds => Volatile.Read(ref builds);

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            Interlocked.Increment(ref builds);
            modelBuilder.Entity<Thing>();
        }
    }

    private static DbContextOptions<TContext> Options<TContext>(ScriptedSource source)
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UseProvider(new ScriptedProvider(source)).Options;

    private static ScriptedSource OneRead() => new(ScriptStep.Rows(new StatementResult(0, [])));

    private static async Task<string> SelectTextAsync(DbContext context, ScriptedSource source)
    {
        Assert.Empty(await context.Set<Thing>().AsNoTracking().ToListAsync(TestContext.Current.CancellationToken));
        return Assert.Single(Assert.Single(source.Sent));
    }

    [Fact]
    public async Task Contexts_with_different_variants_build_their_own_models()
    {
        ScriptedSource first = OneRead();
        ScriptedSource second = OneRead();
        await using VariantContext a = new(Options<VariantContext>(first), "a");
        await using VariantContext b = new(Options<VariantContext>(second), "b");

        Assert.Contains(" FROM \"a_Things\" AS ", await SelectTextAsync(a, first), StringComparison.Ordinal);
        Assert.Contains(" FROM \"b_Things\" AS ", await SelectTextAsync(b, second), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Contexts_with_equal_variants_share_one_model()
    {
        ScriptedSource first = OneRead();
        ScriptedSource second = OneRead();
        await using VariantContext one = new(Options<VariantContext>(first), "a");
        await using VariantContext two = new(Options<VariantContext>(second), new string('a', 1));

        Assert.Contains(" FROM \"a_Things\" AS ", await SelectTextAsync(one, first), StringComparison.Ordinal);
        Assert.Contains(" FROM \"a_Things\" AS ", await SelectTextAsync(two, second), StringComparison.Ordinal);

        Assert.Equal(1, VariantContext.BuildsOf("a"));
    }

    [Fact]
    public async Task A_context_without_a_variant_keeps_its_model()
    {
        ScriptedSource first = OneRead();
        ScriptedSource second = OneRead();
        await using PlainContext one = new(Options<PlainContext>(first));
        await using PlainContext two = new(Options<PlainContext>(second));

        Assert.Contains(" FROM \"Thing\" AS ", await SelectTextAsync(one, first), StringComparison.Ordinal);
        Assert.Contains(" FROM \"Thing\" AS ", await SelectTextAsync(two, second), StringComparison.Ordinal);

        Assert.Equal(1, PlainContext.Builds);
    }
}

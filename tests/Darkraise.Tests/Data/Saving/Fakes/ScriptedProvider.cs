using Darkraise.Data;
using Darkraise.Data.Drivers;
using Darkraise.Data.Providers;
using Darkraise.Data.Providers.Postgres;
using Darkraise.Data.Sql;

namespace Darkraise.Tests.Data.Saving.Fakes;

/// <summary>The PostgreSQL dialect and mapping over a scripted source.</summary>
internal sealed class ScriptedProvider(ScriptedSource source) : DatabaseProvider
{
    public override DatabaseSource Source { get; } = source;

    public override StoreTypeMapping Mapping => PostgresStoreTypeMapping.Instance;

    public override SqlDialect Dialect => PostgresSqlDialect.Instance;

    public override object ModelKey => typeof(ScriptedProvider);
}

/// <summary>Context options over a scripted source.</summary>
internal static class Scripted
{
    public static DbContextOptions<TContext> Options<TContext>(ScriptedSource source)
        where TContext : DbContext => new DbContextOptionsBuilder<TContext>().UseProvider(new ScriptedProvider(source)).Options;
}

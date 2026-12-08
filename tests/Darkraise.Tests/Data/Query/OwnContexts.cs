using Darkraise.Data;
using Bank = Darkraise.Data.Testing.Model.Concurrency;
using Led = Darkraise.Data.Testing.Model.Grouping;

namespace Darkraise.Tests.Data.Query;

// A model's query cache is one per context type, and test classes run in parallel: a class that asserts the cache's
// counters takes a context type no other class uses.

/// <summary>The bank context as a type of <typeparamref name="TOwner"/>'s own, with its own model and query cache.</summary>
/// <typeparam name="TOwner">The test class that asserts the cache's counters.</typeparam>
internal sealed class BankOf<TOwner>(DbContextOptions options) : Bank.BankContext(options)
{
    public static new BankOf<TOwner> Offline() =>
        new(new DbContextOptionsBuilder<BankOf<TOwner>>().UsePostgres(OwnContexts.OfflineConnection).Options);
}

/// <summary>The ledger context as a type of <typeparamref name="TOwner"/>'s own, with its own model and query cache.</summary>
/// <typeparam name="TOwner">The test class that asserts the cache's counters.</typeparam>
internal sealed class LedgerOf<TOwner>(DbContextOptions options) : Led.LedgerContext(options)
{
    public static LedgerOf<TOwner> Offline() =>
        new(new DbContextOptionsBuilder<LedgerOf<TOwner>>().UsePostgres(OwnContexts.OfflineConnection).Options);
}

internal static class OwnContexts
{
    public const string OfflineConnection = "Host=localhost;Username=none;Database=none";
}

using System.Linq.Expressions;
using Darkraise.Data;
using Darkraise.Data.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Query;

public sealed class BulkRefusalTests
{
    private const string B1 = "a bulk statement changes entities of the model that are mapped to a table.";
    private const string B2 = "a keyless entity type takes a bulk statement only over a plain filter.";

    private const string B3 =
        "a set property is a mapped scalar property of the element, written e => e.Property or e => EF.Property<T>(e, name).";

    private const string B4 = "ExecuteUpdateAsync needs at least one SetProperty call.";
    private const string Sentinel = "SENTINEL-7f3a";

    [Theory]
    [InlineData("scalar", "Account.Select(a => a.Id)")]
    [InlineData("anonymous", "Account.Select(a => new { Id = a.Id, Owner = a.Owner })")]
    [InlineData("dto", "Account.Select(a => new Named() { Id = a.Id, Name = a.Owner })")]
    [InlineData("group", "Account.GroupBy(a => a.Status)")]
    [InlineData("row", "Named")]
    [InlineData("scalar-row", "Int32")]
    [InlineData("view", "AccountView")]
    public void Non_entity_elements(string row, string printed)
    {
        using Bank.BankContext bank = BankOf<BulkRefusalTests>.Offline();
        string message = printed + ": " + B1;

        switch (row)
        {
            case "scalar":
                Both<NotSupportedException, int>(bank, bank.Accounts.Select(a => a.Id), message);
                break;
            case "anonymous":
                Both<NotSupportedException, object>(bank, bank.Accounts.Select(a => (object)new { a.Id, a.Owner }), null);
                Refused<NotSupportedException>(bank, Deleting(bank.Accounts.Select(a => new { a.Id, a.Owner })), message);
                break;
            case "dto":
                Both<NotSupportedException, Named>(
                    bank,
                    bank.Accounts.Select(a => new Named { Id = a.Id, Name = a.Owner }),
                    message
                );
                break;
            case "group":
                Refused<NotSupportedException>(bank, Deleting(bank.Accounts.GroupBy(a => a.Status)), message);
                break;
            case "row":
                Both<NotSupportedException, Named>(
                    bank,
                    bank.Database.SqlQuery<Named>($"SELECT 1 AS \"Id\", {Sentinel} AS \"Name\""),
                    message
                );
                break;
            case "scalar-row":
                Both<NotSupportedException, int>(bank, bank.Database.SqlQuery<int>($"SELECT 1 AS \"Value\""), message);
                break;
            default:
                Both<NotSupportedException, Bank.AccountView>(bank, bank.AccountViews, message);
                decimal floor = 10m;
                Refused<NotSupportedException>(
                    bank,
                    Updating(bank.AccountViews.Where(v => v.Balance > floor), set => set.SetProperty(v => v.Balance, floor)),
                    "AccountView.Where(v => v.Balance > floor): " + B1
                );
                break;
        }
    }

    [Fact]
    public void Keyless_needs_a_plain_filter()
    {
        using Bank.BankContext bank = BankOf<BulkRefusalTests>.Offline();
        int n = 3;
        IQueryable<Bank.AuditLine> first = bank.AuditLines.OrderBy(l => l.Level).Take(n);
        string message = "AuditLine.OrderBy(l => l.Level).Take(<Int32>): " + B2;

        Refused<NotSupportedException>(bank, Deleting(first), message);
        Refused<NotSupportedException>(bank, Updating(first, set => set.SetProperty(l => l.Text, Sentinel)), message);
        Refused<NotSupportedException>(bank, Deleting(bank.AuditLines.Distinct()), "AuditLine.Distinct(): " + B2);

        // A plain filter is the direct form, which needs no key.
        Assert.StartsWith(
            "DELETE FROM \"AuditLines\" AS \"t0\" WHERE ",
            Assert.Single(Statements(bank, Deleting(bank.AuditLines.Where(l => l.Level > n)))).Sql,
            StringComparison.Ordinal
        );
    }

    [Theory]
    [InlineData("navigation", "a => a.Branch")]
    [InlineData("navigation-property", "a => a.Branch.Name")]
    [InlineData("call", "a => a.Owner.Trim()")]
    public void Property_lambdas(string row, string printed)
    {
        using Bank.BankContext bank = BankOf<BulkRefusalTests>.Offline();
        var branch = new Bank.Branch { Name = Sentinel };
        (Expression Tree, TerminalOperator Terminal) refused = row switch
        {
            "navigation" => Updating(bank.Accounts, set => set.SetProperty(a => a.Branch, branch)),
            "navigation-property" => Updating(bank.Accounts, set => set.SetProperty(a => a.Branch!.Name, Sentinel)),
            _ => Updating(bank.Accounts, set => set.SetProperty(a => a.Owner.Trim(), Sentinel)),
        };

        Refused<NotSupportedException>(bank, refused, printed + ": " + B3);
    }

    [Fact]
    public void Setter_rules()
    {
        using Bank.BankContext bank = BankOf<BulkRefusalTests>.Offline();
        Bank.AccountStatus s = Bank.AccountStatus.Open;
        string n = Sentinel;
        decimal rate = 1.5m;

        // Both forms meet the check before the statement is classified, so neither reaches the dialect's own message.
        Refused<InvalidOperationException>(bank, Updating(bank.Accounts.Where(a => a.Status == s), _ => { }), B4);
        Refused<InvalidOperationException>(bank, Updating(bank.Accounts.Where(a => a.Branch!.Name == n), _ => { }), B4);
        Refused<InvalidOperationException>(bank, Updating(bank.Accounts.OrderBy(a => a.Id).Take(3), _ => { }), B4);

        const string twice = "ExecuteUpdateAsync sets Account.Balance more than once.";
        Refused<InvalidOperationException>(
            bank,
            Updating(
                bank.Accounts,
                set => set.SetProperty(a => a.Balance, a => a.Balance * rate).SetProperty(a => a.Balance, rate)
            ),
            twice
        );
        Refused<InvalidOperationException>(
            bank,
            Updating(
                bank.Accounts.Where(a => a.Branch!.Name == n),
                set =>
                    set.SetProperty(a => a.Balance, rate)
                        .SetProperty(a => a.Note, Sentinel)
                        .SetProperty(a => EF.Property<decimal>(a, "Balance"), a => a.Branch!.Rate)
            ),
            twice
        );
        Refused<InvalidOperationException>(
            bank,
            Updating(
                bank.Accounts,
                set =>
                    set.SetProperty(a => EF.Property<string?>(a, "Region"), Sentinel)
                        .SetProperty(a => EF.Property<string?>(a, "Region"), n)
            ),
            "ExecuteUpdateAsync sets Account.Region more than once."
        );

        const string version = "Document.Version is the row version, which the database writes.";
        Refused<InvalidOperationException>(bank, Updating(bank.Documents, set => set.SetProperty(d => d.Version, 1u)), version);
        Refused<InvalidOperationException>(
            bank,
            Updating(
                bank.Documents.Where(d => d.Replaces!.Title == n),
                set => set.SetProperty(d => d.Title, Sentinel).SetProperty(d => d.Version, d => d.Version + 1u)
            ),
            version
        );
    }

    [Fact]
    public void No_message_holds_a_value()
    {
        using Bank.BankContext bank = BankOf<BulkRefusalTests>.Offline();
        string name = Sentinel;
        int level = 7_340_031;
        (Expression Tree, TerminalOperator Terminal)[] refused =
        [
            Deleting(bank.Accounts.Where(a => a.Owner == name).Select(a => a.Owner + name)),
            Deleting(bank.Database.SqlQuery<Named>($"SELECT 1 AS \"Id\", {name} AS \"Name\"")),
            Deleting(bank.AccountViews.Where(v => v.Id == level)),
            Deleting(bank.AuditLines.Where(l => l.Text == name && l.Level == level).Take(level)),
            Updating(bank.Accounts.Where(a => a.Owner == name), set => set.SetProperty(a => a.Branch!.Name, name)),
            Updating(bank.Accounts.Where(a => a.Owner == name), _ => { }),
            Updating(
                bank.Accounts.Where(a => a.Owner == name),
                set => set.SetProperty(a => a.Version, level).SetProperty(a => a.Version, a => a.Version + level)
            ),
            Updating(bank.Documents.Where(d => d.Title == name), set => set.SetProperty(d => d.Version, (uint)level)),
        ];

        foreach ((Expression tree, TerminalOperator terminal) in refused)
        {
            Exception thrown = Assert.ThrowsAny<Exception>(() => bank.QueryProvider.StatementsForTest(tree, terminal));
            Assert.True(thrown is NotSupportedException or InvalidOperationException, thrown.GetType().Name);
            Assert.DoesNotContain(Sentinel, thrown.Message, StringComparison.Ordinal);
            Assert.DoesNotContain("7340031", thrown.Message, StringComparison.Ordinal);
        }
    }

    // The statement as a delete and as an update that sets nothing the element could hold.
    private static void Both<TException, T>(Bank.BankContext bank, IQueryable<T> source, string? message)
        where TException : Exception
    {
        Refused<TException>(bank, Deleting(source), message);
        Refused<TException>(bank, Updating(source, _ => { }), message);
    }

    // The translation alone throws, and the cache gains no text and no shape.
    private static void Refused<TException>(
        Bank.BankContext bank,
        (Expression Tree, TerminalOperator Terminal) statement,
        string? message
    )
        where TException : Exception
    {
        QueryCache cache = bank.GetQueries();
        IReadOnlyList<int> before = cache.TextsPerShape();

        TException thrown = Assert.Throws<TException>(() => Statements(bank, statement));
        if (message is not null)
            Assert.Equal(message, thrown.Message);
        Assert.Equal(
            thrown.Message,
            Assert
                .Throws<TException>(() =>
                    bank.QueryProvider.Executor.Prepare<object, int>(statement.Tree, statement.Terminal, out _)
                )
                .Message
        );
        Assert.Equal(before, cache.TextsPerShape());
    }

    private static IReadOnlyList<(string Sql, IReadOnlyList<object?> Values)> Statements(
        Bank.BankContext bank,
        (Expression Tree, TerminalOperator Terminal) statement
    ) => bank.QueryProvider.StatementsForTest(statement.Tree, statement.Terminal);

    private static (Expression, TerminalOperator) Deleting<T>(IQueryable<T> source) =>
        (source.Expression, TerminalOperator.ExecuteDelete);

    private static (Expression, TerminalOperator) Updating<T>(IQueryable<T> source, Action<UpdateSettersBuilder<T>> set)
    {
        var builder = new UpdateSettersBuilder<T>();
        set(builder);
        return (builder.Apply(source.Expression), TerminalOperator.ExecuteUpdate);
    }

    private sealed class Named
    {
        public int Id { get; set; }

        public string Name { get; set; } = "";
    }
}

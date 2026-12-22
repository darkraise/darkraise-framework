using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Data.Metadata;
using Darkraise.Tests.Data.Saving.Fakes;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Saving;

public sealed class EntryValuesTests
{
    private const string AccountUpdate = "UPDATE \"Accounts\" SET \"Version\" = $1 WHERE \"Id\" = $2 AND \"Version\" = $3";

    [Fact]
    public void Views_are_live()
    {
        using Bank.BankContext context = Context(new ScriptedSource());
        var north = new Bank.Branch { Id = 1, Name = "North" };
        var south = new Bank.Branch { Id = 2, Name = "South" };
        Bank.Account account = Account();
        account.Branch = north;
        account.BranchId = 1;
        context.Attach(north);
        context.Attach(south);
        context.Attach(account);
        EntityEntry<Bank.Account> entry = context.Entry(account);
        PropertyValues current = entry.CurrentValues;
        PropertyValues original = entry.OriginalValues;
        PropertyValues before = current.Clone();

        account.Balance = 9m;
        Assert.Equal(9m, current["Balance"]);
        Assert.Equal(10m, original["Balance"]);
        Assert.Equal(10m, before["Balance"]);

        context.Entry(account).State = EntityState.Unchanged;
        current["Balance"] = 11m;
        Assert.Equal(11m, account.Balance);
        Assert.Equal(EntityState.Modified, entry.State);
        Assert.True(entry.Property("Balance").IsModified);

        current["BranchId"] = 2;
        Assert.Same(south, account.Branch);
        Assert.Contains(account, south.Accounts);

        string[] names = ["Id", "Balance", "BranchId", "Note", "Owner", "Region", "Status", "Version"];
        Assert.Equal(names, current.Properties);
        Assert.Equal(names, original.Properties);

        current.SetValues(
            new Bank.Account
            {
                Id = 7,
                Owner = "Bo",
                Balance = 12m,
                BranchId = 1,
                Version = 3,
            }
        );
        Assert.Equal(("Bo", 12m), (account.Owner, account.Balance));
        Assert.Same(north, account.Branch);
        using Bank.BankContext other = Context(new ScriptedSource());
        var tracked = new Bank.Account
        {
            Id = 7,
            Owner = "Cy",
            Balance = 1m,
            Version = 3,
        };
        other.Attach(tracked);
        current.SetValues(tracked);
        Assert.Equal(("Cy", 1m, (int?)null), (account.Owner, account.Balance, account.BranchId));
        string dto = Assert.Throws<ArgumentException>(() => current.SetValues(new AccountDto())).Message;
        Assert.StartsWith("The values are of AccountDto, not Account.", dto, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Original_writes_move_what_the_save_checks()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Rows(new StatementResult(1))
        );
        await using Bank.BankContext context = Context(source);
        Bank.Account account = Account();
        context.Attach(account);
        EntityEntry<Bank.Account> entry = context.Entry(account);

        entry.OriginalValues["Version"] = 2;
        Assert.Equal(EntityState.Modified, entry.State);
        await context.SaveChangesAsync();
        Assert.Equal(AccountUpdate, Assert.Single(source.Sent[0]));
        Assert.Equal([3, 7, 2], Values(source, 0));

        entry.Property("Version").OriginalValue = 1;
        Assert.Equal(1, entry.Property("Version").OriginalValue);
        Assert.Equal(EntityState.Modified, entry.State);
        await context.SaveChangesAsync();
        Assert.Equal([3, 7, 1], Values(source, 1));

        PropertyValues database = entry.CurrentValues.Clone();
        database["Balance"] = 50m;
        database["Owner"] = "Db";
        database["Version"] = 5;
        entry.OriginalValues.SetValues(database);
        Assert.Equal(
            [7, 50m, null, null, "Db", null, Bank.AccountStatus.Open, 5],
            entry.OriginalValues.Properties.Select(p => entry.OriginalValues[p])
        );
        await context.SaveChangesAsync();
        Assert.Equal(
            "UPDATE \"Accounts\" SET \"Balance\" = $1, \"Owner\" = $2, \"Version\" = $3 WHERE \"Id\" = $4 AND \"Version\" = $5",
            Assert.Single(source.Sent[2])
        );
        Assert.Equal([10m, "Ada", 3, 7, 5], Values(source, 2));
    }

    [Fact]
    public async Task Generated_properties()
    {
        var source = new ScriptedSource(ScriptStep.Rows(Read(706L)), ScriptStep.Rows(Read(707L)));
        await using Bank.BankContext context = Context(source);
        Bank.Document document = Document();
        context.Attach(document);
        EntityEntry<Bank.Document> entry = context.Entry(document);

        entry.OriginalValues["Version"] = 705u;
        Assert.Equal(705u, document.Version);
        entry.CurrentValues["Version"] = 9u;
        entry.CurrentValues.SetValues(
            new Bank.Document
            {
                Id = 1,
                Title = "b",
                Tag = "a",
                Version = 9,
            }
        );
        Assert.Equal(("b", 705u), (document.Title, document.Version));
        Assert.Throws<ArgumentException>(() => entry.CurrentValues["Version"] = "x");
        string refused = Assert.Throws<InvalidOperationException>(() => entry.Property("Version").CurrentValue = 9u).Message;
        Assert.Equal(
            "Document.Version: the property is generated by the database on add and update, so a save has nothing to set for "
                + "it, and its value changed. Restore its value; the database writes it.",
            refused
        );
        Assert.Equal(705u, document.Version);
        await context.SaveChangesAsync();
        Assert.Equal(705L, Values(source, 0)[2]);
        Assert.Equal(706u, document.Version);

        PropertyValues database = entry.CurrentValues.Clone();
        database["Title"] = "db";
        database["Version"] = 800u;
        PropertyValues proposed = entry.CurrentValues.Clone();
        proposed["Title"] = "mine";
        entry.OriginalValues.SetValues(database);
        foreach (string property in proposed.Properties)
            entry.CurrentValues[property] = proposed[property];
        Assert.Equal(("mine", 800u), (document.Title, document.Version));
        await context.SaveChangesAsync();
        Assert.Equal(["mine", 1, 800L, "a"], Values(source, 1));
    }

    [Fact]
    public void Refusals_change_nothing()
    {
        using Bank.BankContext context = Context(new ScriptedSource());
        Bank.Account account = Account();
        context.Attach(account);
        EntityEntry<Bank.Account> entry = context.Entry(account);

        string key = Assert.Throws<InvalidOperationException>(() => entry.Property("Id").CurrentValue = 8).Message;
        Assert.Equal(
            "Account.Id: a key property of a tracked entity changed, and a save cannot change a key. Restore its value, or "
                + "delete and add the entity to give it a new key.",
            key
        );
        Assert.Equal(key, Assert.Throws<InvalidOperationException>(() => entry.OriginalValues["Id"] = 8).Message);
        Assert.Equal(key, Assert.Throws<InvalidOperationException>(() => entry.CurrentValues["Id"] = 8).Message);
        Assert.Equal(key, Assert.Throws<InvalidOperationException>(() => entry.Property("Id").OriginalValue = 8).Message);
        entry.OriginalValues["Id"] = 7;
        entry.CurrentValues["Id"] = 7;
        entry.Property("Id").OriginalValue = 7;

        string typed = Assert.Throws<ArgumentException>(() => entry.Property("Balance").CurrentValue = "x").Message;
        Assert.Equal(typed, Assert.Throws<ArgumentException>(() => entry.CurrentValues["Balance"] = "x").Message);
        Assert.Equal(typed, Assert.Throws<ArgumentException>(() => entry.OriginalValues["Balance"] = "x").Message);
        Assert.Equal(typed, Assert.Throws<ArgumentException>(() => entry.Property("Balance").OriginalValue = "x").Message);

        Assert.Throws<ArgumentException>(() =>
            entry.CurrentValues.SetValues(new Dictionary<string, object?> { ["Owner"] = "Zed", ["Balance"] = "x" })
        );
        Assert.Throws<InvalidOperationException>(() =>
            entry.OriginalValues.SetValues(new Dictionary<string, object?> { ["Owner"] = "Zed", ["Id"] = 9 })
        );
        Assert.Equal(("Ada", 10m), (account.Owner, account.Balance));
        Assert.Equal("Ada", entry.OriginalValues["Owner"]);
        Assert.Equal(EntityState.Unchanged, entry.State);

        Bank.Account added = Account();
        added.Id = 20;
        context.Add(added);
        EntityEntry<Bank.Account> addedEntry = context.Entry(added);
        added.Balance = 30m;
        Assert.Equal(30m, addedEntry.OriginalValues["Balance"]);
        string noOriginal = Assert.Throws<InvalidOperationException>(() => addedEntry.OriginalValues["Balance"] = 1m).Message;
        Assert.Equal("Account is Added and has no original values to set.", noOriginal);
        Assert.Equal(
            noOriginal,
            Assert.Throws<InvalidOperationException>(() => addedEntry.Property("Note").OriginalValue = "n").Message
        );
        Assert.Equal((30m, (string?)null), (added.Balance, added.Note));

        context.Entry(account).State = EntityState.Detached;
        string untracked = Assert.Throws<InvalidOperationException>(() => entry.Property("Balance").CurrentValue).Message;
        Assert.Equal("Account.Balance has no tracked value: the context does not track the entity.", untracked);
        Assert.Equal(untracked, Assert.Throws<InvalidOperationException>(() => entry.CurrentValues["Balance"]).Message);
        Assert.Equal(untracked, Assert.Throws<InvalidOperationException>(() => entry.OriginalValues["Balance"]).Message);

        using (context.StateManager.Enter("Probe"))
        {
            PropertyValues current = addedEntry.CurrentValues;
            PropertyValues original = addedEntry.OriginalValues;
            Exception[] busy =
            [
                Assert.Throws<InvalidOperationException>(() => current["Balance"]),
                Assert.Throws<InvalidOperationException>(() => current["Balance"] = 1m),
                Assert.Throws<InvalidOperationException>(() => original["Balance"]),
                Assert.Throws<InvalidOperationException>(() =>
                    current.SetValues(new Dictionary<string, decimal> { ["Balance"] = 2m })
                ),
                Assert.Throws<InvalidOperationException>(() => addedEntry.Property("Balance").OriginalValue = 1m),
            ];
            Assert.All(busy, error => Assert.Contains("'Probe'", error.Message, StringComparison.Ordinal));
        }
        Assert.Equal(30m, added.Balance);
    }

    private static Bank.Account Account() =>
        new()
        {
            Id = 7,
            Owner = "Ada",
            Balance = 10m,
            Version = 3,
        };

    private static Bank.Document Document() =>
        new()
        {
            Id = 1,
            Title = "a",
            Tag = "a",
            Version = 700,
        };

    private static Bank.BankContext Context(ScriptedSource source) =>
        new(new DbContextOptionsBuilder<Bank.BankContext>().UseProvider(new ScriptedProvider(source)).Options);

    private static object?[] Values(ScriptedSource source, int batch) => [.. source.Parameters[batch].Select(p => p.Value)];

    private static StatementResult Read(params object?[] values) => new(1, [values]);

    private sealed class AccountDto
    {
        public int Id { get; set; } = 7;

        public decimal Balance { get; set; }
    }
}

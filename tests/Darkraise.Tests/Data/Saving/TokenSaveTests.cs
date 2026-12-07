using Darkraise.Data;
using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Saving;

public sealed class TokenSaveTests
{
    private const string DocumentChecks = "\"xmin\" = $3::text::xid AND \"Tag\" IS NOT DISTINCT FROM $4";

    [Fact]
    public async Task Update_sends_the_original_token()
    {
        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(1)), ScriptStep.Rows(new StatementResult(1)));
        await using var context = Context(source);
        var account = new Bank.Account
        {
            Id = 7,
            Owner = "Ada",
            Balance = 10m,
            Version = 3,
        };
        var other = new Bank.Account
        {
            Id = 8,
            Owner = "Bo",
            Balance = 20m,
            Version = 3,
        };
        context.Attach(account);
        context.Attach(other);

        account.Balance = 12m;
        account.Version = 4;
        await context.SaveChangesAsync();
        other.Balance = 21m;
        await context.SaveChangesAsync();

        Assert.Equal(
            "UPDATE \"Accounts\" SET \"Balance\" = $1, \"Version\" = $2 WHERE \"Id\" = $3 AND \"Version\" = $4",
            Assert.Single(source.Sent[0])
        );
        Assert.Equal([12m, 4, 7, 3], Values(source, 0));
        Assert.Equal(
            "UPDATE \"Accounts\" SET \"Balance\" = $1 WHERE \"Id\" = $2 AND \"Version\" = $3",
            Assert.Single(source.Sent[1])
        );
        Assert.Equal([21m, 8, 3], Values(source, 1));
        Assert.Equal(4, context.Entry(account).Property("Version").OriginalValue);
    }

    [Fact]
    public async Task Row_version_is_checked_and_read_back()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(Read(701L)),
            ScriptStep.Rows(Read(702L)),
            ScriptStep.Rows(new StatementResult(1)),
            ScriptStep.Rows(Read(31, 900L))
        );
        await using var context = Context(source);
        var document = new Bank.Document
        {
            Id = 1,
            Title = "a",
            Version = 700,
        };
        var removed = new Bank.Document
        {
            Id = 2,
            Title = "r",
            Version = 700,
        };
        context.Attach(document);
        context.Attach(removed);

        document.Title = "b";
        await context.SaveChangesAsync();
        Assert.Equal(701u, document.Version);
        Assert.Equal(701u, context.Entry(document).Property("Version").OriginalValue);
        document.Title = "c";
        await context.SaveChangesAsync();
        context.Remove(removed);
        await context.SaveChangesAsync();
        var added = new Bank.Document { Title = "n" };
        context.Add(added);
        await context.SaveChangesAsync();

        const string update = "UPDATE \"Documents\" SET \"Title\" = $1 WHERE \"Id\" = $2 AND " + DocumentChecks;
        Assert.Equal(update + " RETURNING \"xmin\"::text::bigint", Assert.Single(source.Sent[0]));
        Assert.Equal(["b", 1, 700L, null], Values(source, 0));
        Assert.Equal(update + " RETURNING \"xmin\"::text::bigint", Assert.Single(source.Sent[1]));
        Assert.Equal(["c", 1, 701L, null], Values(source, 1));
        Assert.Equal(702u, document.Version);
        Assert.Equal(
            "DELETE FROM \"Documents\" WHERE \"Id\" = $1 AND \"xmin\" = $2::text::xid AND \"Tag\" IS NOT DISTINCT FROM $3",
            Assert.Single(source.Sent[2])
        );
        Assert.Equal([2, 700L, null], Values(source, 2));
        Assert.Equal(ScalarKind.Int64, source.Parameters[2][1].Kind);
        string insert = Assert.Single(source.Sent[3]);
        Assert.StartsWith("INSERT INTO \"Documents\" (", insert, StringComparison.Ordinal);
        Assert.EndsWith(") RETURNING \"Id\", \"xmin\"::text::bigint", insert, StringComparison.Ordinal);
        Assert.DoesNotContain("xid", insert, StringComparison.Ordinal);
        Assert.Equal((31, 900u), (added.Id, added.Version));
        Assert.Equal(900u, context.Entry(added).Property("Version").OriginalValue);
    }

    [Fact]
    public async Task Chained_members_carry_the_conditions()
    {
        // A chain joins commands through read-back values: the accounts' updates follow the new branch's insert, the
        // document's update the new document's insert. Two chains are never merged, so each runs in a save of its own.
        var source = new ScriptedSource(
            ScriptStep.Rows(Read(1L, 9, 1L, 1L)),
            ScriptStep.Ok(),
            ScriptStep.Rows(Read(1L, 20, 900L, 1L, 701L)),
            ScriptStep.Ok()
        );
        await using var context = Context(source);
        var first = new Bank.Account
        {
            Id = 1,
            Owner = "Ada",
            Version = 3,
        };
        var second = new Bank.Account
        {
            Id = 2,
            Owner = "Bo",
            Version = 5,
        };
        var document = new Bank.Document
        {
            Id = 1,
            Title = "d",
            Version = 700,
        };
        context.Attach(first);
        context.Attach(second);
        context.Attach(document);

        var branch = new Bank.Branch { Name = "North", Rate = 0.5m };
        first.Branch = branch;
        second.Branch = branch;
        await context.SaveChangesAsync();
        var replacement = new Bank.Document { Title = "n" };
        document.Replaces = replacement;
        await context.SaveChangesAsync();

        Assert.Equal(["BEGIN", Chain(source.Sent[0][1])], source.Sent[0]);
        Assert.Contains(
            "UPDATE \"Accounts\" SET \"BranchId\" = (SELECT \"Id\" FROM \"c0\") WHERE \"Id\" = $3 AND \"Version\" = $4 RETURNING 1",
            source.Sent[0][1],
            StringComparison.Ordinal
        );
        Assert.Contains(
            "UPDATE \"Accounts\" SET \"BranchId\" = (SELECT \"Id\" FROM \"c0\") WHERE \"Id\" = $5 AND \"Version\" = $6 RETURNING 1",
            source.Sent[0][1],
            StringComparison.Ordinal
        );
        Assert.Equal(["North", 0.5m, 1, 3, 2, 5], Values(source, 0));
        Assert.Equal((9, 9), (first.BranchId, second.BranchId));

        string documents = Chain(source.Sent[2][1]);
        int replacesAt = documents.IndexOf(
            "UPDATE \"Documents\" SET \"ReplacesId\" = (SELECT \"Id\" FROM \"c0\")",
            StringComparison.Ordinal
        );
        Assert.True(replacesAt >= 0, documents);
        Assert.Matches(
            "^UPDATE \"Documents\" SET \"ReplacesId\" = \\(SELECT \"Id\" FROM \"c0\"\\) WHERE \"Id\" = \\$(\\d+) AND \"xmin\" = "
                + "\\$(\\d+)::text::xid AND \"Tag\" IS NOT DISTINCT FROM \\$(\\d+) RETURNING \"xmin\"::text::bigint\\)",
            documents[replacesAt..]
        );
        object?[] sent = Values(source, 1);
        Assert.Equal([1, 700L, null], sent[^3..]);
        Assert.Equal((20, 900u, 701u), (replacement.Id, replacement.Version, document.Version));
        Assert.Equal(20, document.ReplacesId);
    }

    [Fact]
    public async Task A_stale_token_is_a_conflict()
    {
        const string checkedAccount = " Concurrency tokens checked: Version.";

        var source = new ScriptedSource(ScriptStep.Rows(new StatementResult(0)));
        await using var context = Context(source);
        var account = new Bank.Account
        {
            Id = 4242,
            Owner = "Ada",
            Balance = 10m,
            Version = 8686,
        };
        context.Attach(account);
        account.Balance = 12m;

        DbUpdateConcurrencyException error = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            context.SaveChangesAsync()
        );

        Assert.Same(account, Assert.Single(error.Entries).Entity);
        Assert.Equal(EntityState.Modified, context.Entry(account).State);
        Assert.Equal((12m, 8686), (account.Balance, account.Version));
        Assert.StartsWith("The UPDATE of Account affected 0 rows", error.Message, StringComparison.Ordinal);
        Assert.EndsWith(checkedAccount, error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("4242", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("8686", error.Message, StringComparison.Ordinal);

        var documents = new ScriptedSource(ScriptStep.Rows(new StatementResult(0)));
        await using var other = Context(documents);
        var document = new Bank.Document
        {
            Id = 4243,
            Title = "d",
            Version = 8687,
            Tag = "t-secret",
        };
        other.Attach(document);
        other.Remove(document);
        DbUpdateConcurrencyException deleted = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            other.SaveChangesAsync()
        );
        Assert.StartsWith("The DELETE of Document affected 0 rows", deleted.Message, StringComparison.Ordinal);
        Assert.EndsWith(" Concurrency tokens checked: Version, Tag.", deleted.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("4243", deleted.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("8687", deleted.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("t-secret", deleted.Message, StringComparison.Ordinal);
        Assert.Equal(EntityState.Deleted, other.Entry(document).State);

        var sensitive = new ScriptedSource(ScriptStep.Rows(new StatementResult(0)));
        await using var logged = Context(sensitive, sensitiveDataLogging: true);
        var shown = new Bank.Account
        {
            Id = 4242,
            Owner = "Ada",
            Balance = 10m,
            Version = 8686,
        };
        logged.Attach(shown);
        shown.Balance = 12m;
        DbUpdateConcurrencyException revealed = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            logged.SaveChangesAsync()
        );
        Assert.Contains(" Keys: Account(4242)." + checkedAccount, revealed.Message, StringComparison.Ordinal);
        Assert.EndsWith(" Token values sent: Version(8686).", revealed.Message, StringComparison.Ordinal);

        var plain = new ScriptedSource(ScriptStep.Rows(new StatementResult(0)));
        await using var untokened = Context(plain);
        var branch = new Bank.Branch { Id = 5, Name = "North" };
        untokened.Attach(branch);
        branch.Name = "South";
        DbUpdateConcurrencyException today = await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() =>
            untokened.SaveChangesAsync()
        );
        Assert.Equal("UPDATE \"Branches\" SET \"Name\" = $1 WHERE \"Id\" = $2", Assert.Single(plain.Sent[0]));
        Assert.Equal(
            "The UPDATE of Branch affected 0 rows where 1 was expected: the row was changed or deleted since it was read, or "
                + "a trigger or rule stopped the write. Nothing of the save was written.",
            today.Message
        );
    }

    [Fact]
    public async Task A_token_is_no_ordering_edge()
    {
        // The holder's foreign key is a token; its unchanged value names an account the save inserts, so only a token
        // condition counted as a write would order the holder's update after that insert.
        await using (var context = Context(new ScriptedSource()))
        {
            var holder = new Bank.Holder
            {
                Id = 1,
                Name = "h",
                AccountId = 5,
            };
            context.Attach(holder);
            context.Add(new Bank.Account { Id = 5, Owner = "Ada" });
            holder.Name = "renamed";

            List<SaveCommand> commands = Commands(context);

            Assert.Equal([SaveKind.Update, SaveKind.Insert], commands.Select(command => command.Kind));
            Assert.Empty(commands[0].PrecedingCommands);
            Assert.Empty(commands[1].PrecedingCommands);
            Assert.Equal([ParameterSource.Current, ParameterSource.Current, ParameterSource.Original], commands[0].Sources);
        }

        foreach (bool chained in new[] { false, true })
        {
            var source = chained
                ? new ScriptedSource(ScriptStep.Rows(Read(1L, 50, 1L)), ScriptStep.Ok())
                : new ScriptedSource(ScriptStep.Rows(Read(50)), ScriptStep.Rows(new StatementResult(1)), ScriptStep.Ok());
            await using var context = Context(source, chainedSaves: chained);
            var holder = new Bank.Holder
            {
                Id = 1,
                Name = "h",
                AccountId = 5,
            };
            context.Attach(holder);
            var account = new Bank.Account { Owner = "New" };
            holder.Account = account;

            await context.SaveChangesAsync();

            string[] sent = [.. source.Sent.SelectMany(batch => batch)];
            string update = chained
                ? Chain(sent[1])
                : Assert.Single(sent, text => text.StartsWith("UPDATE", StringComparison.Ordinal));
            if (chained)
            {
                Assert.Matches(
                    "UPDATE \"Holders\" SET \"AccountId\" = \\(SELECT \"Id\" FROM \"c0\"\\) WHERE \"Id\" = \\$\\d+ "
                        + "AND \"AccountId\" IS NOT DISTINCT FROM \\$\\d+ RETURNING 1",
                    update
                );
            }
            else
            {
                Assert.Equal(
                    "UPDATE \"Holders\" SET \"AccountId\" = $1 WHERE \"Id\" = $2 AND \"AccountId\" IS NOT DISTINCT FROM $3",
                    update
                );
            }
            object?[] last = Values(source, source.Parameters.Count - 1);
            Assert.Equal(chained ? [1, 5] : [50, 1, 5], chained ? last[^2..] : last);
            Assert.Equal((50, 50), (account.Id, holder.AccountId));
        }
    }

    [Fact]
    public void An_added_rows_fix_up_checks_what_its_insert_wrote()
    {
        // Two new documents replacing each other: the cycle is broken by inserting one with a NULL key and updating it
        // after the other's insert. That update's row is Added and has no original values.
        using var context = Context(new ScriptedSource());
        var first = new Bank.Document { Title = "a" };
        var second = new Bank.Document { Title = "b", Replaces = first };
        first.Replaces = second;
        context.Add(first);
        context.Add(second);

        List<SaveCommand> commands = Commands(context);

        SaveCommand fix = Assert.Single(commands, command => command.Kind == SaveKind.Update);
        Assert.Equal(EntityState.Added, fix.Entry.State);
        Assert.Contains("\"xmin\" = $3::text::xid AND \"Tag\" IS NOT DISTINCT FROM $4", fix.Sql, StringComparison.Ordinal);
        Assert.All(fix.Sources, source => Assert.Equal(ParameterSource.Current, source));
        ReadBackReference version = Assert.Single(fix.References, reference => reference.Parameter == 2).Source;
        SaveCommand insert = commands[version.Command];
        Assert.Equal((SaveKind.Insert, fix.Entry), (insert.Kind, insert.Entry));
        Assert.Equal("Version", fix.Entry.EntityType.Properties[insert.Returning[version.Column]].Name);
    }

    private static Bank.BankContext Context(ScriptedSource source, bool sensitiveDataLogging = false, bool chainedSaves = true) =>
        new(
            new DbContextOptionsBuilder<Bank.BankContext>()
                .UseProvider(new ScriptedProvider(source) { Chained = chainedSaves })
                .EnableSensitiveDataLogging(sensitiveDataLogging)
                .Options
        );

    private static List<SaveCommand> Commands(DbContext context)
    {
        StateManager manager = context.StateManager;
        manager.DetectChanges();
        IReadOnlyList<InternalEntry> pending = manager.Pending();
        manager.PrepareAddedKeys();
        return SaveCommandBuilder.Build(context, pending);
    }

    private static string Chain(string text)
    {
        Assert.StartsWith("WITH \"c0\" AS (", text, StringComparison.Ordinal);
        return text;
    }

    private static object?[] Values(ScriptedSource source, int batch) => [.. source.Parameters[batch].Select(p => p.Value)];

    private static StatementResult Read(params object?[] values) => new(1, [values]);
}

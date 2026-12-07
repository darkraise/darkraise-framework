using Darkraise.Data.ChangeTracking;
using Darkraise.Data.Metadata;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Saving;

public sealed class PropertyValuesTests
{
    private static readonly RuntimeModel Model = BuildModel();

    [Fact]
    public void Properties_are_the_scalar_names()
    {
        PropertyValues account = Account();
        PropertyValues document = Document();

        Assert.Equal(["Id", "Balance", "BranchId", "Note", "Owner", "Region", "Status", "Version"], account.Properties);
        Assert.Equal(["Id", "ReplacesId", "SeeAlsoId", "Tag", "Title", "Version"], document.Properties);
        List<object?> read = [];
        foreach (string property in account.Properties)
            read.Add(account[property]);
        Assert.Equal([7, 10m, 2, null, "Ada", "north", Bank.AccountStatus.Frozen, 3], read);
    }

    [Fact]
    public void Reads()
    {
        PropertyValues values = Account();

        Assert.Equal(10m, values["Balance"]);
        Assert.Equal(10m, values.GetValue<decimal>("Balance"));
        Assert.Throws<InvalidCastException>(() => values.GetValue<int>("Balance"));
        Assert.False(values.TryGetValue<int>("Balance", out _));
        Assert.False(values.TryGetValue<decimal>("Nope", out _));
        Assert.True(values.TryGetValue("Balance", out decimal balance));
        Assert.Equal(10m, balance);
        string unknown = Assert.Throws<InvalidOperationException>(() => values["Nope"]).Message;
        Assert.Equal("The entity type Account has no property Nope.", unknown);
        Assert.Equal(unknown, Assert.Throws<InvalidOperationException>(() => values.GetValue<int>("Nope")).Message);
        Assert.Equal(Bank.AccountStatus.Frozen, values.GetValue<Bank.AccountStatus>("Status"));
        Assert.Equal(2, values.GetValue<int?>("BranchId"));
        values["BranchId"] = null;
        Assert.Null(values.GetValue<int?>("BranchId"));
        Assert.True(values.TryGetValue("BranchId", out int? branch));
        Assert.Null(branch);
        Assert.Throws<InvalidCastException>(() => values.GetValue<int>("BranchId"));
    }

    [Fact]
    public void Writes_to_a_detached_array()
    {
        object?[] array = AccountArray();
        PropertyValues values = new ArrayPropertyValues(Type<Bank.Account>(), array);

        values["Balance"] = 5m;
        Assert.Equal(5m, array[1]);
        string wrong = Assert.Throws<ArgumentException>(() => values["Balance"] = "zq9").Message;
        Assert.StartsWith("Account.Balance holds Decimal values, not String.", wrong, StringComparison.Ordinal);
        Assert.DoesNotContain("zq9", wrong, StringComparison.Ordinal);
        Assert.StartsWith(
            "Account.Balance cannot hold null.",
            Assert.Throws<ArgumentException>(() => values["Balance"] = null).Message,
            StringComparison.Ordinal
        );
        Assert.Equal(5m, array[1]);

        PropertyValues other = Account();
        other["Owner"] = "Bo";
        values.SetValues(other);
        object?[] copied = AccountArray();
        copied[4] = "Bo";
        Assert.Equal(copied, array);
        string otherType = Assert.Throws<ArgumentException>(() => values.SetValues(Document())).Message;
        Assert.StartsWith("The values are of Document, not Account.", otherType, StringComparison.Ordinal);

        values.SetValues(new Dictionary<string, object?> { ["Balance"] = 7m, ["Unknown"] = 1 });
        Assert.Equal(7m, array[1]);
        Assert.StartsWith(
            "Account.Balance holds Decimal values, not String.",
            Assert
                .Throws<ArgumentException>(() =>
                    values.SetValues(new Dictionary<string, object?> { ["Owner"] = "a", ["Balance"] = "x" })
                )
                .Message,
            StringComparison.Ordinal
        );
        Assert.Equal("Bo", array[4]);

        values.SetValues(
            new Bank.Account
            {
                Id = 9,
                Owner = "Cy",
                Balance = 1m,
                Status = Bank.AccountStatus.Closed,
                Note = "n",
                Version = 4,
            }
        );
        Assert.Equal([9, 1m, null, "n", "Cy", "north", Bank.AccountStatus.Closed, 4], array);
        Assert.StartsWith(
            "The values are of ",
            Assert.Throws<ArgumentException>(() => values.SetValues(new { Balance = 1m })).Message,
            StringComparison.Ordinal
        );
        Assert.StartsWith(
            "The values are of Document, not Account.",
            Assert.Throws<ArgumentException>(() => values.SetValues(new Bank.Document())).Message,
            StringComparison.Ordinal
        );
        Assert.Equal([9, 1m, null, "n", "Cy", "north", Bank.AccountStatus.Closed, 4], array);
    }

    [Fact]
    public void Clone_and_ToObject()
    {
        PropertyValues values = Account();
        PropertyValues clone = values.Clone();

        Assert.Equal(values.Properties.Select(p => values[p]), clone.Properties.Select(p => clone[p]));
        clone["Balance"] = 1m;
        values["Owner"] = "Bo";
        Assert.Equal(10m, values["Balance"]);
        Assert.Equal("Ada", clone["Owner"]);

        var account = Assert.IsType<Bank.Account>(values.ToObject());
        Assert.Equal(
            (7, "Bo", 10m, Bank.AccountStatus.Frozen, (string?)null, (int?)2, 3),
            (account.Id, account.Owner, account.Balance, account.Status, account.Note, account.BranchId, account.Version)
        );
        Assert.Null(account.Branch);
        Assert.Empty(account.Entries);
        Assert.NotSame(account, values.ToObject());

        var document = Assert.IsType<Bank.Document>(Document().ToObject());
        Assert.Equal(
            (4, "Deed", "a", (int?)1, (int?)null, 4_000_000_000u),
            (document.Id, document.Title, document.Tag, document.ReplacesId, document.SeeAlsoId, document.Version)
        );
        Assert.Null(document.Replaces);
    }

    private static object?[] AccountArray() => [7, 10m, 2, null, "Ada", "north", Bank.AccountStatus.Frozen, 3];

    private static ArrayPropertyValues Account() => new ArrayPropertyValues(Type<Bank.Account>(), AccountArray());

    private static ArrayPropertyValues Document() =>
        new ArrayPropertyValues(Type<Bank.Document>(), [4, 1, null, "a", "Deed", 4_000_000_000u]);

    private static RuntimeModel BuildModel()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        return bank.GetModel();
    }

    private static RuntimeEntityType Type<TEntity>() =>
        Model.FindEntityType(typeof(TEntity)) ?? throw new InvalidOperationException($"{typeof(TEntity).Name} is not mapped.");
}

using Darkraise.Data;
using Darkraise.Data.Metadata;
using Xunit;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Model;

public sealed class BankModelTests
{
    [Fact]
    public void Model_builds_with_its_tokens()
    {
        using Bank.BankContext context = Bank.BankContext.Offline();
        RuntimeModel model = context.GetModel();

        RuntimeEntityType account = model.FindEntityType(typeof(Bank.Account))!;
        RuntimeProperty accountVersion = Property(account, "Version");
        Assert.True(accountVersion.IsConcurrencyToken);
        Assert.False(accountVersion.IsRowVersion);
        Assert.Null(account.RowVersion);
        Assert.True(Property(account, "Region").IsShadow);
        Assert.Equal(["Version"], account.Tokens.Select(property => property.Name));

        RuntimeEntityType document = model.FindEntityType(typeof(Bank.Document))!;
        RuntimeProperty version = Property(document, "Version");
        Assert.True(version.IsRowVersion);
        Assert.Equal("xmin", version.Column);
        Assert.Same(version, document.RowVersion);
        RuntimeProperty tag = Property(document, "Tag");
        Assert.True(tag.IsConcurrencyToken);
        Assert.True(tag.IsNullable);
        Assert.Equal(["Tag", "Version"], document.Tokens.Select(property => property.Name).Order(StringComparer.Ordinal));
        Assert.Equal(document.Properties.Where(document.Tokens.Contains), document.Tokens);
        Assert.Equal(
            ["ReplacesId", "SeeAlsoId"],
            document
                .ForeignKeys.Select(foreignKey =>
                {
                    Assert.Same(document, foreignKey.Principal);
                    Assert.False(foreignKey.IsRequired);
                    Assert.Equal(DeleteBehavior.ClientSetNull, foreignKey.DeleteBehavior);
                    return Assert.Single(foreignKey.Properties).Name;
                })
                .Order(StringComparer.Ordinal)
        );

        RuntimeEntityType holder = model.FindEntityType(typeof(Bank.Holder))!;
        RuntimeProperty accountId = Property(holder, "AccountId");
        Assert.True(accountId.IsConcurrencyToken);
        Assert.Same(accountId, Assert.Single(Assert.Single(holder.ForeignKeys).Properties));
        Assert.Equal([accountId], holder.Tokens);

        RuntimeEntityType pair = model.FindEntityType(typeof(Bank.Pair))!;
        Assert.Equal(["Left", "Right"], pair.Key!.Properties.Select(property => property.Name));

        RuntimeEntityType audit = model.FindEntityType(typeof(Bank.AuditLine))!;
        Assert.True(audit.IsKeyless);
        Assert.True(audit.HasTable);
        Assert.Equal("AuditLines", audit.Table);
        RuntimeEntityType view = model.FindEntityType(typeof(Bank.AccountView))!;
        Assert.True(view.IsKeyless);
        Assert.Equal("AccountView", view.View);

        RuntimeEntityType entry = model.FindEntityType(typeof(Bank.Entry))!;
        Assert.Equal(DeleteBehavior.Cascade, Assert.Single(entry.ForeignKeys).DeleteBehavior);
        Assert.Equal("timestamp with time zone", Property(entry, "At").StoreType);
    }

    private static RuntimeProperty Property(RuntimeEntityType entityType, string name) =>
        entityType.Properties.Single(property => property.Name == name);
}

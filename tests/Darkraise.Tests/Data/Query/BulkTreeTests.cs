using System.Linq.Expressions;
using Darkraise.Data.Query;
using Bank = Darkraise.Data.Testing.Model.Concurrency;

namespace Darkraise.Tests.Data.Query;

public sealed class BulkTreeTests
{
    [Fact]
    public void One_marker_per_setter()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        Expression source = Source(bank);
        decimal rate = 1.5m;
        Expression<Func<Bank.Account, decimal>> balance = a => a.Balance;
        Expression<Func<Bank.Account, decimal>> raised = a => a.Balance * rate;
        Expression<Func<Bank.Account, string?>> note = a => a.Note;
        var builder = new UpdateSettersBuilder<Bank.Account>();

        Assert.Same(builder, builder.SetProperty(balance, raised));
        Assert.Same(builder, builder.SetProperty(note, "x"));
        Expression tree = builder.Apply(source);

        MethodCallExpression outer = Marker(tree, nameof(BulkMarkers.SetValue), typeof(string));
        Assert.Same(note, Quoted(outer.Arguments[1]));
        ConstantExpression constant = Assert.IsAssignableFrom<ConstantExpression>(outer.Arguments[2]);
        Assert.Equal(typeof(string), constant.Type);
        Assert.Equal("x", constant.Value);
        MethodCallExpression inner = Marker(outer.Arguments[0], nameof(BulkMarkers.Set), typeof(decimal));
        Assert.Same(balance, Quoted(inner.Arguments[1]));
        Assert.Same(raised, Quoted(inner.Arguments[2]));
        Assert.Same(source, inner.Arguments[0]);
        Assert.Equal(typeof(IQueryable<Bank.Account>), tree.Type);
    }

    [Fact]
    public void A_null_value_is_a_constant_of_the_property_type()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        var builder = new UpdateSettersBuilder<Bank.Account>();

        Expression tree = builder.SetProperty(a => a.Note, (string?)null).SetProperty(a => a.BranchId, 2).Apply(Source(bank));

        MethodCallExpression branch = Marker(tree, nameof(BulkMarkers.SetValue), typeof(int?));
        ConstantExpression two = Assert.IsAssignableFrom<ConstantExpression>(branch.Arguments[2]);
        Assert.Equal((typeof(int?), 2), (two.Type, two.Value));
        MethodCallExpression note = Marker(branch.Arguments[0], nameof(BulkMarkers.SetValue), typeof(string));
        ConstantExpression nothing = Assert.IsAssignableFrom<ConstantExpression>(note.Arguments[2]);
        Assert.Equal(typeof(string), nothing.Type);
        Assert.Null(nothing.Value);
    }

    [Fact]
    public void No_setter_leaves_the_source()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        Expression source = bank.Accounts.Where(a => a.Id > 1).Expression;

        Assert.Same(source, new UpdateSettersBuilder<Bank.Account>().Apply(source));
    }

    [Fact]
    public void Null_lambdas_are_refused()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        Expression source = Source(bank);
        var builder = new UpdateSettersBuilder<Bank.Account>();
        Expression<Func<Bank.Account, decimal>> balance = a => a.Balance;
        Expression<Func<Bank.Account, decimal>> missing = null!;

        Assert.Equal(
            "propertyExpression",
            Assert.Throws<ArgumentNullException>(() => builder.SetProperty(missing, balance)).ParamName
        );
        Assert.Equal(
            "valueExpression",
            Assert.Throws<ArgumentNullException>(() => builder.SetProperty(balance, missing)).ParamName
        );
        Assert.Equal(
            "propertyExpression",
            Assert.Throws<ArgumentNullException>(() => builder.SetProperty(missing, 1m)).ParamName
        );
        Assert.Same(source, builder.Apply(source));
    }

    [Fact]
    public void A_marker_is_never_called()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();

        Assert.Throws<InvalidOperationException>(() => BulkMarkers.Set(bank.Accounts, a => a.Balance, a => a.Balance));
        Assert.Throws<InvalidOperationException>(() => BulkMarkers.SetValue(bank.Accounts, a => a.Balance, 1m));
    }

    [Fact]
    public void Values_are_slots()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        Expression first = Raise(bank, 1.5m, "x");

        ShapeKey key = ShapeKey.Capture(first, TerminalOperator.ExecuteUpdate);

        Expression second = Raise(bank, 2m, "y");
        Assert.Equal(key.Hash, ShapeKey.HashOf(second, TerminalOperator.ExecuteUpdate));
        Assert.True(key.Matches(second, TerminalOperator.ExecuteUpdate));
        Assert.True(key.TryMatch(second, TerminalOperator.ExecuteUpdate, out object?[] values));
        Assert.Equal([2m, "y"], values);
    }

    [Fact]
    public void Properties_and_the_terminal_are_structure()
    {
        using Bank.BankContext bank = Bank.BankContext.Offline();
        Expression note = Raise(bank, 1.5m, "x");
        ShapeKey key = ShapeKey.Capture(note, TerminalOperator.ExecuteUpdate);
        decimal rate = 1.5m;
        Expression owner = new UpdateSettersBuilder<Bank.Account>()
            .SetProperty(a => a.Balance, a => a.Balance * rate)
            .SetProperty(a => a.Owner, "x")
            .Apply(Source(bank));
        Expression swapped = new UpdateSettersBuilder<Bank.Account>()
            .SetProperty(a => a.Note, "x")
            .SetProperty(a => a.Balance, a => a.Balance * rate)
            .Apply(Source(bank));

        Assert.False(key.Matches(owner, TerminalOperator.ExecuteUpdate));
        Assert.False(key.Matches(swapped, TerminalOperator.ExecuteUpdate));
        Assert.False(key.Matches(note, TerminalOperator.ToList));
        Assert.False(key.Matches(note, TerminalOperator.ExecuteDelete));
        Assert.NotEqual(key.Hash, ShapeKey.HashOf(note, TerminalOperator.ToList));
        Assert.NotEqual(key.Hash, ShapeKey.HashOf(owner, TerminalOperator.ExecuteUpdate));
    }

    private static Expression Source(Bank.BankContext bank) => ((IQueryable<Bank.Account>)bank.Accounts).Expression;

    private static Expression Raise(Bank.BankContext bank, decimal rate, string note) =>
        new UpdateSettersBuilder<Bank.Account>()
            .SetProperty(a => a.Balance, a => a.Balance * rate)
            .SetProperty(a => a.Note, note)
            .Apply(Source(bank));

    private static MethodCallExpression Marker(Expression node, string name, Type property)
    {
        MethodCallExpression call = Assert.IsAssignableFrom<MethodCallExpression>(node);
        Assert.Equal(typeof(BulkMarkers), call.Method.DeclaringType);
        Assert.Equal(name, call.Method.Name);
        Assert.Equal([typeof(Bank.Account), property], call.Method.GetGenericArguments());
        Assert.Null(call.Object);
        return call;
    }

    private static Expression Quoted(Expression argument)
    {
        UnaryExpression quote = Assert.IsAssignableFrom<UnaryExpression>(argument);
        Assert.Equal(ExpressionType.Quote, quote.NodeType);
        return quote.Operand;
    }
}

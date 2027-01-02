using System.Data;
using System.Globalization;
using System.Reflection;
using Darkraise.DataProvider.EFCore.Repository;
using Xunit;

namespace Darkraise.Tests.DataProvider;

public class DbExecutorTests
{
    [Theory]
    [InlineData(19.99, "19.99")]
    [InlineData(-1.23, "-1.23")]
    [InlineData(1e20, "100000000000000000000")]
    [InlineData(19.99f, "19.99")]
    public void A_binary_number_reaches_a_decimal_property_as_the_number_that_was_stored(object stored, string expected)
    {
        Price price = ReadOne<Price>(stored);

        Assert.Equal(expected, price.Total.ToString(CultureInfo.InvariantCulture));
    }

    [Fact]
    public void A_binary_number_reaches_a_nullable_decimal_property_as_the_number_that_was_stored() =>
        Assert.Equal(19.99m, ReadOne<OptionalPrice>(19.99).Total);

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(1e30)]
    public void A_number_no_decimal_holds_overflows(double stored) =>
        Assert.Throws<OverflowException>(() => ReadOne<Price>(stored));

    private static T ReadOne<T>(object value)
    {
        using var table = new DataTable();
        table.Columns.Add("Total", value.GetType());
        table.Rows.Add(value);
        var connection = DispatchProxy.Create<IDbConnection, OneTable>();
        ((OneTable)(object)connection).Table = table;
        using var executor = new DbExecutor(connection);
        return Assert.Single(executor.QueryList<T>("SELECT Total"));
    }

    private sealed class Price
    {
        public decimal Total { get; set; }
    }

    private sealed class OptionalPrice
    {
        public decimal? Total { get; set; }
    }

    // An open connection whose every command reads one table.
    public class OneTable : DispatchProxy
    {
        public DataTable? Table { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            switch (targetMethod!.Name)
            {
                case "get_State":
                    return ConnectionState.Open;
                case nameof(IDbConnection.CreateCommand):
                    var command = Create<IDbCommand, OneTable>();
                    ((OneTable)(object)command).Table = Table;
                    return command;
                case nameof(IDbCommand.ExecuteReader):
                    return Table!.CreateDataReader();
                default:
                    return null;
            }
        }
    }
}

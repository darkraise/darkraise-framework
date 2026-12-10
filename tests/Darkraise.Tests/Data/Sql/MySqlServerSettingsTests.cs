using Darkraise.Data.Drivers;
using Darkraise.Data.Providers.MySql;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Data.Sql;

public sealed class MySqlServerSettingsTests
{
    [Theory]
    [InlineData("STRICT_ALL_TABLES")]
    [InlineData("ONLY_FULL_GROUP_BY,STRICT_TRANS_TABLES")]
    [InlineData("STRICT_TRANS_TABLES,NO_ZERO_DATE")]
    public void Strict_flags(string sqlMode) => MySqlServerSettings.Check(sqlMode);

    [Theory]
    [InlineData("")]
    [InlineData("NO_ZERO_DATE")]
    [InlineData("NOT_STRICT_TRANS_TABLES_LIKE")]
    public void Non_strict_modes_are_refused(string sqlMode)
    {
        InvalidOperationException error = Assert.Throws<InvalidOperationException>(() => MySqlServerSettings.Check(sqlMode));
        Assert.Contains("sql_mode", error.Message, StringComparison.Ordinal);
        Assert.Contains("STRICT_TRANS_TABLES", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refused_source_is_read_again()
    {
        var source = new ScriptedSource(
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        ["", 0L],
                    ]
                )
            ),
            ScriptStep.Rows(
                new StatementResult(
                    1,
                    [
                        ["STRICT_TRANS_TABLES", 1L],
                    ]
                )
            )
        );
        var cache = new MySqlServerSettings.Cache();

        await using (DatabaseConnection first = await source.OpenConnectionAsync())
            await Assert.ThrowsAsync<InvalidOperationException>(() => cache.CheckAsync(first, default).AsTask());
        Assert.Null(cache.Settings);

        await using (DatabaseConnection second = await source.OpenConnectionAsync())
            await cache.CheckAsync(second, default);
        Assert.Equal(new MySqlServerSettings("STRICT_TRANS_TABLES", 1), cache.Settings);

        await using (DatabaseConnection third = await source.OpenConnectionAsync())
            await cache.CheckAsync(third, default);
        Assert.Equal(2, source.RoundTrips);
        Assert.Equal(["SELECT @@SESSION.sql_mode, @@lower_case_table_names"], source.Sent[0]);
    }
}

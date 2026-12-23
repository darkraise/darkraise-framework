using Darkraise.Benchmarks;
using Darkraise.Benchmarks.Data;
using Darkraise.Data.Drivers;
using Darkraise.Tests.Data.Saving.Fakes;

namespace Darkraise.Tests.Benchmarks;

// The data rows over a scripted source, which answers each pass with the dataset's rows.
public sealed class DataRowWarmupTests
{
    private const string OneLookup = "{\"lookups\":1}";
    private const string OneInsert = "{\"batch\":1,\"batches\":1}";
    private const string OneQuery = "{\"rows\":1,\"queries\":1}";

    [Theory]
    [InlineData("orm.bykey", 1, 3)]
    [InlineData("orm.bykey", 4, 4)]
    [InlineData("orm.insert", 1, 3)]
    [InlineData("orm.insert", 4, 4)]
    [InlineData("orm.update", 1, 3)]
    [InlineData("orm.projection-wide", 1, 3)]
    [InlineData("orm.blob", 1, 3)]
    [InlineData("driver.bykey", 1, 3)]
    [InlineData("driver.bykey", 4, 4)]
    [InlineData("driver.insert", 1, 3)]
    [InlineData("driver.insert", 4, 4)]
    public async Task A_data_row_warms_up_for_three_passes_or_for_more_when_asked(string operation, int asked, int expected)
    {
        const int Passes = 2;
        var source = new ScriptedSource();
        for (int pass = 0; pass < expected + Passes; pass++)
        {
            source.Enqueue(Script(operation));
        }

        RowResult result = await RunAsync(operation, source, asked, Passes);

        Assert.Equal(Passes, result.PassesMs.Length);
        Assert.Equal(expected, result.WarmupMs?.Length);
        Assert.Equal(0, source.Remaining);
    }

    private static Task<RowResult> RunAsync(string operation, ScriptedSource source, int warmup, int passes)
    {
        var provider = new OrmProvider(
            "postgres",
            _ => source,
            opened => Scripted.Options<BenchContext>((ScriptedSource)opened),
            opened => Scripted.Options<BenchInsertContext>((ScriptedSource)opened),
            opened => Scripted.Options<BenchBlobContext>((ScriptedSource)opened)
        );
        Func<byte[], DatabaseSource> create = _ => source;
        Func<int, string> placeholder = position => "$" + position;
        byte[][] inputs =
        [
            [],
        ];
        return operation switch
        {
            "orm.bykey" => OrmRows.ByKeyAsync(inputs, OneLookup, warmup, passes, TextWriter.Null, provider),
            "orm.insert" => OrmRows.InsertAsync(inputs, OneInsert, warmup, passes, TextWriter.Null, provider),
            "orm.update" => OrmRows.UpdateAsync(inputs, OneInsert, warmup, passes, TextWriter.Null, provider),
            "orm.projection-wide" => OrmRows.ProjectionWideAsync(inputs, OneQuery, warmup, passes, TextWriter.Null, provider),
            "orm.blob" => OrmRows.BlobAsync(inputs, OneQuery, warmup, passes, TextWriter.Null, provider),
            "driver.bykey" => DriverRows.ByKeyAsync(inputs, OneLookup, warmup, passes, create, placeholder),
            "driver.insert" => DriverRows.InsertAsync(inputs, OneInsert, warmup, passes, create, placeholder),
            _ => throw new ArgumentOutOfRangeException(nameof(operation), operation, null),
        };
    }

    // What one pass and the untimed statements around it ask the server for.
    private static ScriptStep[] Script(string operation)
    {
        ScriptStep saved = ScriptStep.Rows(new StatementResult(1));
        BenchCustomer first = BenchDataset.Row(0);
        return operation switch
        {
            "orm.insert" or "driver.insert" => [ScriptStep.Ok(), saved, Answer(operation, BenchDataset.InsertRow(0, 0))],
            "orm.update" =>
            [
                ScriptStep.Ok(),
                ScriptStep.Ok(),
                Answer(operation, first),
                saved,
                Answer(operation, BenchDataset.UpdatedRow(0)),
            ],
            "orm.projection-wide" =>
            [
                Row(
                    first.Id,
                    first.Name,
                    first.IsActive,
                    first.Visits,
                    first.Balance,
                    first.Score,
                    first.Created,
                    first.ExternalId
                ),
            ],
            "orm.blob" => [Row(1L, BenchDataset.Blob(0).Content)],
            _ => [Answer(operation, BenchDataset.Row((int)BenchDataset.Key(0) - 1))],
        };
    }

    private static ScriptStep Row(params object?[] values) => ScriptStep.Rows(new StatementResult(1, [values]));

    // A driver row reads the columns in the order its SQL names them; the ORM selects the key, then the rest by name.
    private static ScriptStep Answer(string operation, BenchCustomer row)
    {
        (string Name, object? Value)[] columns =
        [
            ("id", row.Id),
            ("name", row.Name),
            ("email", row.Email),
            ("country", row.Country),
            ("is_active", row.IsActive),
            ("visits", row.Visits),
            ("balance", row.Balance),
            ("score", row.Score),
            ("created", row.Created),
            ("external_id", row.ExternalId),
            ("notes", row.Notes),
        ];
        if (operation.StartsWith("orm.", StringComparison.Ordinal))
            columns = [columns[0], .. columns[1..].OrderBy(column => column.Name, StringComparer.Ordinal)];
        return Row([.. columns.Select(column => column.Value)]);
    }
}

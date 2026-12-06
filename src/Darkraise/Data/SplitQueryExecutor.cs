using System.Diagnostics.CodeAnalysis;
using Darkraise.Data.Drivers;
using Darkraise.Data.Query;
using Darkraise.Logging;

namespace Darkraise.Data;

/// <summary>
/// Runs a split query's statements on one rented connection (spec §3.8, decision 15): the first statement's rows, then
/// each collection statement's, every statement read to the end before the next is sent, since one connection reads
/// one result at a time. The graph is complete once every statement ran; the caller retries the whole run.
/// </summary>
[Experimental("DRDATA001")]
internal static class SplitQueryExecutor
{
    /// <summary>The entities of <paramref name="text"/>, with every include loaded.</summary>
    /// <param name="context">The context the query runs on.</param>
    /// <param name="connection">The connection rented for the run.</param>
    /// <param name="text">The first statement's text, whose <see cref="QueryText.Split"/> holds the others.</param>
    /// <param name="slots">The query's slot values.</param>
    /// <param name="shaping">The shaping context of this run.</param>
    /// <param name="cancellationToken">Cancels the run.</param>
    /// <returns>The first statement's entities, in row order.</returns>
    public static async Task<List<object>> ReadAsync(
        DbContext context,
        DatabaseConnection connection,
        QueryText text,
        object?[] slots,
        ShapingContext shaping,
        CancellationToken cancellationToken
    )
    {
        SplitText split = text.Split!;
        SplitAssembly assembly = split.Shaper.Begin(shaping);
        await ReadAsync(context, connection, text.Sql, text.Parameters, slots, assembly.Root, cancellationToken)
            .ConfigureAwait(false);
        for (int i = 0; i < split.Statements.Count; i++)
        {
            int statement = i;
            assembly.Begin(statement);
            (string sql, IReadOnlyList<ParameterPlan> parameters) = split.Statements[statement];
            await ReadAsync(
                    context,
                    connection,
                    sql,
                    parameters,
                    slots,
                    reader => assembly.Row(statement, reader),
                    cancellationToken
                )
                .ConfigureAwait(false);
        }
        if (assembly.Orphans > 0 && context.Options.Logger is { } logger)
        {
            logger.Debug(
                $"The split query of {split.Shaper.Root.Target.DisplayName} discarded {assembly.Orphans} collection rows"
                    + " whose owner was not among the rows it loaded."
            );
        }
        return assembly.Roots;
    }

    private static async Task ReadAsync(
        DbContext context,
        DatabaseConnection connection,
        string sql,
        IReadOnlyList<ParameterPlan> parameters,
        object?[] slots,
        Action<RowReader> row,
        CancellationToken cancellationToken
    )
    {
        DatabaseCommand command = connection.CreateCommand(sql);
        foreach (ParameterPlan plan in parameters)
            plan.Write(command.Parameters, slots, context.Options.SensitiveDataLogging);
        RowReader reader = await command.ExecuteReaderAsync(cancellationToken).ConfigureAwait(false);
        await using (reader.ConfigureAwait(false))
        {
            while (await reader.ReadAsync(cancellationToken).ConfigureAwait(false))
                row(reader);
        }
    }
}

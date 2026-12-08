using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Darkraise.Data.Query;

/// <summary>
/// The steps a numbered derived table applies to a sequence (spec §3.8 "One builder"): its <c>Where</c> filters, its
/// orderings, <c>Skip</c>, <c>Take</c> and one element <c>Select</c>, in that order.
/// </summary>
/// <param name="Filters">The <c>Where</c> predicates, innermost first.</param>
/// <param name="Orderings">The orderings, the last <c>OrderBy</c> first, each with its direction.</param>
/// <param name="Skip">The count <c>Skip</c> passes over, or null.</param>
/// <param name="Take">The count <c>Take</c> keeps, or null.</param>
/// <param name="Selector">The element <c>Select</c>, or null.</param>
[Experimental("DRDATA001")]
internal sealed record SequenceSteps(
    IReadOnlyList<LambdaExpression> Filters,
    IReadOnlyList<(LambdaExpression Key, bool Descending)> Orderings,
    Expression? Skip,
    Expression? Take,
    LambdaExpression? Selector
)
{
    /// <summary>The reason a sequence with another operator, or these in another order, is refused.</summary>
    internal const string Accepted =
        "a paged sequence composes only Where, then OrderBy or OrderByDescending with ThenBy or ThenByDescending, then"
        + " Skip, then Take, then one Select.";

    /// <summary>Whether the steps skip or take, so the rows are numbered.</summary>
    public bool Pages => Skip is not null || Take is not null;

    /// <summary>Reads the steps composed on a sequence, through <c>Queryable</c> or <c>Enumerable</c>.</summary>
    /// <param name="sequence">The sequence with its operators.</param>
    /// <param name="start">The sequence the first step applies to.</param>
    /// <param name="sensitive">Whether a printed expression may carry values.</param>
    /// <returns>The steps; <c>AsQueryable()</c> is passed over.</returns>
    /// <exception cref="NotSupportedException">An operator other than the steps, or the steps out of their order.</exception>
    public static SequenceSteps Read(Expression sequence, out Expression start, bool sensitive)
    {
        ArgumentNullException.ThrowIfNull(sequence);
        List<MethodCallExpression> calls = [];
        Expression node = sequence;
        while (
            node is MethodCallExpression { Arguments.Count: > 0 } call
            && (call.Method.DeclaringType == typeof(Queryable) || call.Method.DeclaringType == typeof(Enumerable))
        )
        {
            calls.Insert(0, call);
            node = call.Arguments[0];
        }
        start = node;

        List<LambdaExpression> filters = [];
        List<(LambdaExpression, bool)> orderings = [];
        Expression? skip = null;
        Expression? take = null;
        LambdaExpression? selector = null;
        int stage = 0;
        foreach (MethodCallExpression call in calls)
        {
            string name = call.Method.Name;
            if (name == nameof(Queryable.AsQueryable) && call.Arguments.Count == 1)
                continue;
            LambdaExpression? lambda =
                call.Arguments.Count == 2 && Lambda(call.Arguments[1]) is { Parameters.Count: 1 } single ? single : null;
            (int next, bool known) = name switch
            {
                nameof(Queryable.Where) when lambda is not null && stage <= 0 => (0, true),
                nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending) when lambda is not null && stage <= 1 => (
                    1,
                    true
                ),
                nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending) when lambda is not null && stage == 1 => (1, true),
                nameof(Queryable.Skip) when call.Arguments.Count == 2 && stage <= 1 => (2, true),
                nameof(Queryable.Take) when call.Arguments.Count == 2 && call.Arguments[1].Type == typeof(int) && stage <= 2 => (
                    3,
                    true
                ),
                nameof(Queryable.Select) when lambda is not null && stage <= 3 => (4, true),
                _ => (stage, false),
            };
            if (!known)
                throw QueryTranslator.Refused(sequence, Accepted, sensitive);
            stage = next;
            switch (name)
            {
                case nameof(Queryable.Where):
                    filters.Add(lambda!);
                    break;
                case nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending):
                    orderings.Clear();
                    orderings.Add((lambda!, name.EndsWith("Descending", StringComparison.Ordinal)));
                    break;
                case nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending):
                    orderings.Add((lambda!, name.EndsWith("Descending", StringComparison.Ordinal)));
                    break;
                case nameof(Queryable.Skip):
                    skip = call.Arguments[1];
                    break;
                case nameof(Queryable.Take):
                    take = call.Arguments[1];
                    break;
                default:
                    selector = lambda;
                    break;
            }
        }
        return new(filters, orderings, skip, take, selector);
    }

    /// <summary>The steps of a filtered Include, whose order <c>IncludeTree</c> has checked.</summary>
    /// <param name="filter">The filter's calls, innermost first.</param>
    /// <returns>The steps; a later <c>Skip</c> or <c>Take</c> replaces an earlier one.</returns>
    public static SequenceSteps OfFilter(IReadOnlyList<MethodCallExpression> filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        List<LambdaExpression> filters = [];
        List<(LambdaExpression, bool)> orderings = [];
        Expression? skip = null;
        Expression? take = null;
        foreach (MethodCallExpression step in filter)
        {
            string name = step.Method.Name;
            switch (name)
            {
                case nameof(Enumerable.Where):
                    filters.Add(Lambda(step.Arguments[1])!);
                    break;
                case nameof(Enumerable.OrderBy)
                or nameof(Enumerable.OrderByDescending)
                or nameof(Enumerable.ThenBy)
                or nameof(Enumerable.ThenByDescending):
                    if (name.StartsWith("OrderBy", StringComparison.Ordinal))
                        orderings.Clear();
                    orderings.Add((Lambda(step.Arguments[1])!, name.EndsWith("Descending", StringComparison.Ordinal)));
                    break;
                case nameof(Enumerable.Skip):
                    skip = step.Arguments[1];
                    break;
                default:
                    take = step.Arguments[1];
                    break;
            }
        }
        return new(filters, orderings, skip, take, null);
    }

    private static LambdaExpression? Lambda(Expression argument) =>
        (argument is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : argument) as LambdaExpression;
}

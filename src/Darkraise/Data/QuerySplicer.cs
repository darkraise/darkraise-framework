using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.Query;

namespace Darkraise.Data;

/// <summary>
/// Splices the captured queries of a tree before its text is found (spec §3.7, decision 13): a slot whose static type is
/// an <see cref="IQueryable"/> other than <c>DbSet&lt;T&gt;</c> is replaced by its value's expression, and the spliced
/// tree is looked up again until its shape holds no such slot. Every check runs before any I/O.
/// </summary>
[Experimental("DRDATA001")]
internal static class QuerySplicer
{
    // A query that captures itself splices without end: the bound counts passes, one level of captured queries each.
    private const int MostSplices = 32;

    private const string SelfCapture = "A query captures itself: captured queries nest more than 32 deep.";

    private const string NullQuery = "A captured query is null.";

    private const string NotAQuery = "a query captured in a lambda must be a query of a Darkraise.Data context.";

    private const string HiddenQuery = "a query used inside a query must be held in a variable typed IQueryable<T>.";

    /// <summary>The tree with every captured query spliced in; the same instance when it captures none.</summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <param name="cache">The model's cache, which holds the splice shapes.</param>
    /// <param name="provider">The provider of the context that runs the query: every captured query must be its.</param>
    /// <returns>The final tree.</returns>
    public static Expression Splice(
        Expression tree,
        TerminalOperator terminal,
        QueryCache cache,
        ContextQueryProvider provider
    ) => Splice(tree, terminal, cache, provider, out _);

    /// <summary>As the four-argument overload, with the final tree's match, so its text is found without a second match.</summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <param name="cache">The model's cache, which holds the splice shapes.</param>
    /// <param name="provider">The provider of the context that runs the query: every captured query must be its.</param>
    /// <param name="final">The final tree's shape and slot values.</param>
    /// <returns>The final tree.</returns>
    public static Expression Splice(
        Expression tree,
        TerminalOperator terminal,
        QueryCache cache,
        ContextQueryProvider provider,
        out QueryCache.ShapeMatch final
    )
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(cache);
        ArgumentNullException.ThrowIfNull(provider);
        DbContextOptions options = provider.Context.Options;
        int depth = 0;
        while (true)
        {
            QueryCache.ShapeMatch match = cache.Match(tree, terminal, options.Provider?.SplitQuery);
            if (match.Splice is not { } splice)
            {
                RefuseHiddenQueries(tree, match, options.SensitiveDataLogging);
                final = match;
                return tree;
            }

            // Each pass splices one level of captured queries; a query that captures itself never runs out of levels.
            if (++depth > MostSplices)
                throw new InvalidOperationException(SelfCapture);
            Dictionary<Expression, Expression> replacements = [];
            foreach ((int slot, Expression subtree) in splice.Slots)
            {
                Expression captured = Captured(subtree, match.SlotValues[slot], provider, options.SensitiveDataLogging);
                replacements.TryAdd(subtree, captured);
            }
            tree = new Replacer(replacements).Visit(tree)!;
        }
    }

    // The checks of §3.7, in its order, then the value's expression, cast back to the slot's type where it is narrower.
    private static Expression Captured(Expression slot, object? value, ContextQueryProvider provider, bool sensitive)
    {
        if (value is null)
            throw new InvalidOperationException(NullQuery);
        if (value is not IQueryable { Provider: ContextQueryProvider owner } query)
            throw QueryTranslator.Refused(slot, NotAQuery, sensitive);
        if (!ReferenceEquals(owner, provider))
            throw QueryExecutor.ForeignSet("captured query of another context instance");
        Expression expression = query.Expression;
        return slot.Type.IsAssignableFrom(expression.Type) ? expression : Expression.Convert(expression, slot.Type);
    }

    // A query held in a variable of another static type is not spliced; enumerating it for the null pattern would run it.
    private static void RefuseHiddenQueries(Expression tree, QueryCache.ShapeMatch match, bool sensitive)
    {
        foreach (int slot in match.CollectionSlots)
        {
            if (match.SlotValues[slot] is IQueryable { Provider: ContextQueryProvider })
                throw QueryTranslator.Refused(ValueSlots.Find(tree)[slot].Subtree, HiddenQuery, sensitive);
        }
    }

    // Replaces each captured query's subtree, found by reference, by its expression.
    private sealed class Replacer(Dictionary<Expression, Expression> replacements) : ExpressionVisitor
    {
        public override Expression? Visit(Expression? node) =>
            node is not null && replacements.TryGetValue(node, out Expression? spliced) ? spliced : base.Visit(node);
    }
}

using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Darkraise.Data.Metadata;

namespace Darkraise.Data.Query;

/// <summary>
/// A node of a query's include tree: the entity the query returns at the root, then one node per included navigation,
/// each path named by several <c>Include</c>/<c>ThenInclude</c> calls merged into one node (spec §3.7).
/// </summary>
[Experimental("DRDATA001")]
internal sealed class IncludeNode
{
    private readonly List<IncludeNode> children = [];

    private IncludeNode(
        RuntimeEntityType target,
        RuntimeNavigation? navigation,
        RuntimeSkipNavigation? skipNavigation,
        IReadOnlyList<MethodCallExpression> filter
    )
    {
        Target = target;
        Navigation = navigation;
        SkipNavigation = skipNavigation;
        Filter = filter;
    }

    /// <summary>The root of a tree over <paramref name="type"/>, the entity the query returns.</summary>
    /// <param name="type">The entity type.</param>
    /// <returns>A root with no children.</returns>
    public static IncludeNode Root(RuntimeEntityType type) => new(type, null, null, []);

    /// <summary>The entity type this node loads: the root's type, or the navigation's target.</summary>
    public RuntimeEntityType Target { get; }

    /// <summary>The reference or collection navigation this node includes; null at the root and for a skip navigation.</summary>
    public RuntimeNavigation? Navigation { get; }

    /// <summary>The many-to-many navigation this node includes; null otherwise.</summary>
    public RuntimeSkipNavigation? SkipNavigation { get; }

    /// <summary>The navigation's name; empty at the root.</summary>
    public string Name => Navigation?.Name ?? SkipNavigation?.Name ?? "";

    /// <summary>Whether the navigation is a collection (a skip navigation always is).</summary>
    public bool IsCollection => SkipNavigation is not null || Navigation is { IsCollection: true };

    /// <summary>
    /// The operators a filtered include composes on the collection, innermost first (<c>Where</c>, the orderings,
    /// <c>Skip</c>, <c>Take</c>); empty when the collection is included whole.
    /// </summary>
    public IReadOnlyList<MethodCallExpression> Filter { get; private set; }

    /// <summary>The included navigations of <see cref="Target"/>, in the order the query first names them.</summary>
    public IReadOnlyList<IncludeNode> Children => children;

    /// <summary>The first <c>Include</c> call that named a path of this tree; set on the root only.</summary>
    public MethodCallExpression? Call { get; private set; }

    /// <summary>The navigation as the messages name it: <c>Type.Navigation</c>.</summary>
    public string Path => (Navigation?.DeclaringType.DisplayName ?? SkipNavigation?.DeclaringType.DisplayName) + "." + Name;

    // A child for the navigation, merged with the one already there: an unfiltered include takes the other's filter, and
    // two filters must be the same operators over the same values.
    internal IncludeNode Child(
        RuntimeNavigation? navigation,
        RuntimeSkipNavigation? skip,
        IReadOnlyList<MethodCallExpression> filter
    )
    {
        foreach (IncludeNode child in children)
        {
            if (!ReferenceEquals(child.Navigation, navigation) || !ReferenceEquals(child.SkipNavigation, skip))
            {
                continue;
            }
            if (filter.Count == 0)
                return child;
            if (child.Filter.Count == 0)
                child.Filter = filter;
            else if (!SameFilter(child.Filter, filter))
                throw new NotSupportedException(child.Path + " is included twice with different filters.");
            return child;
        }
        RuntimeEntityType target = navigation?.TargetType ?? skip!.TargetType;
        var added = new IncludeNode(target, navigation, skip, filter);
        children.Add(added);
        return added;
    }

    internal void Named(MethodCallExpression call) => Call ??= call;

    // Every value of a filter is a slot of its own, so two filters are the same only when they hold no value and their
    // operators and lambdas match node by node.
    private static bool SameFilter(IReadOnlyList<MethodCallExpression> left, IReadOnlyList<MethodCallExpression> right)
    {
        if (left.Count != right.Count)
            return false;
        for (int i = 0; i < left.Count; i++)
        {
            if (left[i].Method != right[i].Method || left[i].Arguments.Count != right[i].Arguments.Count)
                return false;
            for (int argument = 1; argument < left[i].Arguments.Count; argument++)
            {
                if (!new FilterComparer().Equal(left[i].Arguments[argument], right[i].Arguments[argument]))
                    return false;
            }
        }
        return true;
    }

    private sealed class FilterComparer
    {
        private readonly List<LambdaExpression> leftScopes = [];
        private readonly List<LambdaExpression> rightScopes = [];

        public bool Equal(Expression? left, Expression? right)
        {
            if (left is null || right is null)
                return left is null && right is null;
            if (left.NodeType != right.NodeType || left.Type != right.Type)
                return false;
            return left switch
            {
                LambdaExpression l when right is LambdaExpression r => Lambda(l, r),
                ParameterExpression l when right is ParameterExpression r => Scope(leftScopes, l) is { } at
                    && at == Scope(rightScopes, r),
                UnaryExpression l when right is UnaryExpression r => l.Method == r.Method && Equal(l.Operand, r.Operand),
                BinaryExpression l when right is BinaryExpression r => l.Method == r.Method
                    && l.IsLiftedToNull == r.IsLiftedToNull
                    && Equal(l.Left, r.Left)
                    && Equal(l.Right, r.Right)
                    && Equal(l.Conversion, r.Conversion),
                MemberExpression l when right is MemberExpression r => l.Member == r.Member && Equal(l.Expression, r.Expression),
                MethodCallExpression l when right is MethodCallExpression r => l.Method == r.Method
                    && Equal(l.Object, r.Object)
                    && All(l.Arguments, r.Arguments),
                ConditionalExpression l when right is ConditionalExpression r => Equal(l.Test, r.Test)
                    && Equal(l.IfTrue, r.IfTrue)
                    && Equal(l.IfFalse, r.IfFalse),
                TypeBinaryExpression l when right is TypeBinaryExpression r => l.TypeOperand == r.TypeOperand
                    && Equal(l.Expression, r.Expression),
                // Only EF.Property's name stays a constant in a shape; a slot is a value, never the same as another.
                ConstantExpression l when right is ConstantExpression r => l.Value is string a
                    && r.Value is string b
                    && string.Equals(a, b, StringComparison.Ordinal),
                _ => false,
            };
        }

        private bool Lambda(LambdaExpression left, LambdaExpression right)
        {
            if (left.Parameters.Count != right.Parameters.Count)
                return false;
            leftScopes.Add(left);
            rightScopes.Add(right);
            bool equal = Equal(left.Body, right.Body);
            leftScopes.RemoveAt(leftScopes.Count - 1);
            rightScopes.RemoveAt(rightScopes.Count - 1);
            return equal;
        }

        private bool All(ReadOnlyCollection<Expression> left, ReadOnlyCollection<Expression> right)
        {
            if (left.Count != right.Count)
                return false;
            for (int i = 0; i < left.Count; i++)
            {
                if (!Equal(left[i], right[i]))
                    return false;
            }
            return true;
        }

        private static (int Lambda, int Position)? Scope(List<LambdaExpression> scopes, ParameterExpression parameter)
        {
            for (int i = scopes.Count - 1; i >= 0; i--)
            {
                int position = scopes[i].Parameters.IndexOf(parameter);
                if (position >= 0)
                    return (i, position);
            }
            return null;
        }
    }
}

/// <summary>Reads the <c>Include</c> and <c>ThenInclude</c> calls of a query into its include tree (spec §3.7).</summary>
[Experimental("DRDATA001")]
internal static class IncludeTree
{
    // DataQueryableExtensions lives in the root namespace, which the Query layer does not reference (G5).
    private const string ExtensionsType = "Darkraise.Data.DataQueryableExtensions";

    private const string NotAPath = "Include takes a navigation of the entity, or a chain of navigations from it.";

    private const string FilterOrder =
        "a filtered Include composes Where, then OrderBy or OrderByDescending with ThenBy or ThenByDescending, then Skip,"
        + " then Take.";

    private static readonly HashSet<string> FilterOperators =
    [
        nameof(Enumerable.Where),
        nameof(Enumerable.OrderBy),
        nameof(Enumerable.OrderByDescending),
        nameof(Enumerable.ThenBy),
        nameof(Enumerable.ThenByDescending),
        nameof(Enumerable.Skip),
        nameof(Enumerable.Take),
    ];

    /// <summary>Whether <paramref name="call"/> is <c>Include</c> or <c>ThenInclude</c>.</summary>
    /// <param name="call">An operator of the query.</param>
    /// <returns>True for either operator of <c>DataQueryableExtensions</c>.</returns>
    public static bool IsInclude(MethodCallExpression call) =>
        call.Method.Name is "Include" or "ThenInclude" && call.Method.DeclaringType?.FullName == ExtensionsType;

    /// <summary>Adds the path <paramref name="call"/> names to the tree.</summary>
    /// <param name="root">The tree of the entity the query returns.</param>
    /// <param name="previous">The node the previous <c>Include</c> or <c>ThenInclude</c> returned; a <c>ThenInclude</c> continues from it.</param>
    /// <param name="call">An <c>Include</c> or <c>ThenInclude</c> call.</param>
    /// <param name="sensitive">Whether a printed expression may carry values.</param>
    /// <returns>The node of the path's last navigation, from which a following <c>ThenInclude</c> continues.</returns>
    /// <exception cref="NotSupportedException">
    /// The lambda is not a chain of navigations, or names a collection already included with another filter.
    /// </exception>
    public static IncludeNode Apply(IncludeNode root, IncludeNode? previous, MethodCallExpression call, bool sensitive)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentNullException.ThrowIfNull(call);
        bool then = call.Method.Name == "ThenInclude";
        IncludeNode parent = then ? previous ?? throw new InvalidOperationException("ThenInclude follows an Include.") : root;
        var lambda = (LambdaExpression)StripQuotes(call.Arguments[1]);
        if (!then)
            root.Named(call);

        Expression body = lambda.Body;
        List<MethodCallExpression> filter = [];
        while (
            body is MethodCallExpression { Arguments.Count: > 0 } step
            && step.Method.DeclaringType == typeof(Enumerable)
            && FilterOperators.Contains(step.Method.Name)
        )
        {
            filter.Insert(0, step);
            body = step.Arguments[0];
        }
        if (!InOrder(filter))
            throw QueryTranslator.Refused(lambda, FilterOrder, sensitive);

        List<string> names = [];
        while (body is MemberExpression { Expression: { } owner } member)
        {
            names.Insert(0, member.Member.Name);
            body = owner;
        }
        if (body != lambda.Parameters[0] || names.Count == 0)
            throw QueryTranslator.Refused(lambda, NotAPath, sensitive);

        IncludeNode node = parent;
        for (int i = 0; i < names.Count; i++)
        {
            bool last = i == names.Count - 1;
            RuntimeNavigation? navigation = node.Target.FindNavigation(names[i]);
            RuntimeSkipNavigation? skip = navigation is null
                ? node.Target.SkipNavigations.FirstOrDefault(s => s.Name == names[i])
                : null;
            bool collection = skip is not null || navigation is { IsCollection: true };
            if ((navigation is null && skip is null) || (collection && !last) || (filter.Count > 0 && !collection))
                throw QueryTranslator.Refused(lambda, NotAPath, sensitive);
            node = node.Child(navigation, skip, last ? filter : []);
        }
        return node;
    }

    // Where (any number), one OrderBy and its ThenBys, one Skip, one Take: the order spec §3.7 translates, each with its
    // single-lambda or count overload.
    private static bool InOrder(List<MethodCallExpression> filter)
    {
        int previous = -1;
        foreach (MethodCallExpression step in filter)
        {
            int rank = step.Method.Name switch
            {
                nameof(Enumerable.Where) => 0,
                nameof(Enumerable.OrderBy) or nameof(Enumerable.OrderByDescending) => 1,
                nameof(Enumerable.ThenBy) or nameof(Enumerable.ThenByDescending) => 2,
                nameof(Enumerable.Skip) => 3,
                _ => 4,
            };
            bool overload =
                step.Arguments.Count == 2
                && (
                    rank >= 3
                        ? step.Arguments[1].Type == typeof(int)
                        : StripQuotes(step.Arguments[1]) is LambdaExpression { Parameters.Count: 1 }
                );
            bool follows = rank > previous || (rank == previous && rank is 0 or 2);
            if (!overload || !follows || (rank == 2 && previous is not (1 or 2)))
                return false;
            previous = rank;
        }
        return true;
    }

    private static Expression StripQuotes(Expression node) =>
        node is UnaryExpression { NodeType: ExpressionType.Quote } quote ? quote.Operand : node;
}

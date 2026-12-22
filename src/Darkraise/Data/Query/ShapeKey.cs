using System.Collections.ObjectModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;

namespace Darkraise.Data.Query;

/// <summary>The operator that executes a query; part of its shape.</summary>
[Experimental("DRDATA001")]
internal enum TerminalOperator
{
    ToList,
    ToArray,
    First,
    FirstOrDefault,
    Single,
    SingleOrDefault,
    Any,
    All,
    Count,
    LongCount,
    Sum,
    Average,
    Min,
    Max,
    Stream,
    ExecuteUpdate,
    ExecuteDelete,
}

/// <summary>
/// A value position of a cached shape: one slot, holding the slot's structure with every constant replaced by a
/// <see cref="ValuePosition"/>, so the shape keeps no value.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class SlotExpression(int index, Type type, Type valueType, Expression template, int constantCount) : Expression
{
    /// <summary>The slot's index, in walk order.</summary>
    public int Index { get; } = index;

    /// <summary>The type of the node the slot stands for.</summary>
    public override Type Type { get; } = type;

    /// <summary>The type of the slot's value: the array behind a span conversion, otherwise <see cref="Type"/>.</summary>
    public Type ValueType { get; } = valueType;

    /// <summary>The slot's subtree with every constant replaced by a <see cref="ValuePosition"/>.</summary>
    public Expression Template { get; } = template;

    /// <summary>The number of constants the template holds.</summary>
    public int ConstantCount { get; } = constantCount;

    /// <inheritdoc/>
    public override ExpressionType NodeType => ExpressionType.Extension;

    /// <inheritdoc/>
    public override bool CanReduce => false;

    /// <inheritdoc/>
    public override string ToString() => $"slot {Index}";

    /// <inheritdoc/>
    protected override Expression VisitChildren(ExpressionVisitor visitor) => this;
}

/// <summary>A constant's place in a slot's template, matched by type only.</summary>
[Experimental("DRDATA001")]
internal sealed class ValuePosition(int position, Type type) : Expression
{
    /// <summary>The constant's index among the slot's constants, in walk order.</summary>
    public int Position { get; } = position;

    /// <inheritdoc/>
    public override Type Type { get; } = type;

    /// <inheritdoc/>
    public override ExpressionType NodeType => ExpressionType.Extension;

    /// <inheritdoc/>
    public override bool CanReduce => false;

    /// <inheritdoc/>
    public override string ToString() => $"<{Type.Name}>";

    /// <inheritdoc/>
    protected override Expression VisitChildren(ExpressionVisitor visitor) => this;
}

/// <summary>
/// The shape of a query: a copy of its tree with every value slot replaced by a <see cref="SlotExpression"/>, the
/// terminal operator and a hash over both. It holds no value, so it never keeps a captured object or a context alive.
/// </summary>
[Experimental("DRDATA001")]
internal sealed class ShapeKey
{
    private readonly SlotExpression[] slots;
    private readonly Func<object?[], object?>[] evaluators;

    private ShapeKey(
        Expression tree,
        TerminalOperator terminal,
        SlotExpression[] slots,
        Func<object?[], object?>[] evaluators,
        int hash,
        bool tracking,
        bool? splitWritten,
        bool? splitDefault
    )
    {
        Tree = tree;
        Terminal = terminal;
        this.slots = slots;
        this.evaluators = evaluators;
        Hash = hash;
        Tracking = tracking;
        SplitWritten = splitWritten;
        SplitDefault = splitDefault;
        Slots = [.. slots.Select(slot => new ValueSlot(slot.Index, slot, slot.ValueType))];
    }

    /// <summary>The tree's copy, every slot a <see cref="SlotExpression"/>.</summary>
    public Expression Tree { get; }

    /// <summary>The operator that executes the query.</summary>
    public TerminalOperator Terminal { get; }

    /// <summary>The hash <see cref="HashOf"/> gives for every tree of this shape.</summary>
    public int Hash { get; }

    /// <summary>Whether the query tracks the entities it returns: false under <c>AsNoTracking</c>.</summary>
    public bool Tracking { get; }

    /// <summary>
    /// Whether the query loads its collection includes by one statement each: under <c>AsSplitQuery</c>, or under the
    /// context's default when the query writes neither operator (spec §3.8).
    /// </summary>
    public bool SplitQuery => SplitWritten ?? SplitDefault ?? false;

    /// <summary>The behaviour the last of <c>AsSplitQuery</c> and <c>AsSingleQuery</c> writes; null when neither is written.</summary>
    public bool? SplitWritten { get; }

    /// <summary>
    /// The context's default when the shape was captured; null when the application set none. Contexts of one model
    /// share the cache, so a shape that writes no behaviour matches only a context with the same default (R25).
    /// </summary>
    public bool? SplitDefault { get; }

    /// <summary>The slots, each <see cref="ValueSlot.Subtree"/> a <see cref="SlotExpression"/>.</summary>
    public IReadOnlyList<ValueSlot> Slots { get; }

    /// <summary>Captures the shape of <paramref name="tree"/>, compiling each slot's evaluator once.</summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <param name="splitDefault">The context's splitting default; null when the application set none.</param>
    /// <returns>The shape.</returns>
    public static ShapeKey Capture(Expression tree, TerminalOperator terminal, bool? splitDefault = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var walker = new SlotWalker(templates: true);
        Expression copy = walker.Visit(tree)!;
        return new ShapeKey(
            copy,
            terminal,
            [.. walker.Templates],
            [.. walker.Found.Select(ParameterEvaluator.Build)],
            HashOf(tree, terminal),
            !walker.Untracked,
            walker.Split,
            splitDefault
        );
    }

    /// <summary>The hash of a tree's shape: node kinds, types, methods, members and the terminal, never a value.</summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <returns>The hash.</returns>
    public static int HashOf(Expression tree, TerminalOperator terminal)
    {
        ArgumentNullException.ThrowIfNull(tree);
        var hasher = new ShapeHasher();
        hasher.Visit(tree);
        return hasher.Finish(terminal);
    }

    /// <summary>Whether <paramref name="tree"/> has this shape.</summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <param name="splitDefault">The running context's splitting default.</param>
    /// <returns>True when every node matches; false on any difference or any node kind the comparer does not handle.</returns>
    public bool Matches(Expression tree, TerminalOperator terminal, bool? splitDefault = null)
    {
        ArgumentNullException.ThrowIfNull(tree);
        return terminal == Terminal && Serves(splitDefault) && new ShapeComparer(slots, null).Equal(Tree, tree);
    }

    // A written behaviour is part of the tree; an unwritten one is the context's default, which must be the same.
    private bool Serves(bool? splitDefault) => SplitWritten is not null || SplitDefault == splitDefault;

    /// <summary>Matches <paramref name="tree"/> and evaluates its slots.</summary>
    /// <param name="tree">The query's tree.</param>
    /// <param name="terminal">The operator that executes it.</param>
    /// <param name="slotValues">The value of each slot, in slot order; empty when the tree does not match.</param>
    /// <param name="splitDefault">The running context's splitting default.</param>
    /// <param name="liveSlots">
    /// When given, one entry per slot that receives the live subtree the slot matched, for a caller that rewrites the tree.
    /// </param>
    /// <returns>Whether the tree has this shape.</returns>
    public bool TryMatch(
        Expression tree,
        TerminalOperator terminal,
        out object?[] slotValues,
        bool? splitDefault = null,
        Expression[]? liveSlots = null
    )
    {
        ArgumentNullException.ThrowIfNull(tree);
        slotValues = [];
        if (terminal != Terminal || !Serves(splitDefault))
            return false;
        var comparer = new ShapeComparer(slots, liveSlots);
        if (!comparer.Equal(Tree, tree))
            return false;
        object?[] values = new object?[slots.Length];
        for (int i = 0; i < values.Length; i++)
            values[i] = evaluators[i](comparer.Constants[i]);
        slotValues = values;
        return true;
    }

    private sealed class ShapeHasher : ExpressionVisitor
    {
        private HashCode hash;

        public int Finish(TerminalOperator terminal)
        {
            hash.Add(terminal);
            return hash.ToHashCode();
        }

        public override Expression? Visit(Expression? node)
        {
            if (node is null)
            {
                hash.Add(0);
                return null;
            }

            hash.Add(node.NodeType);
            hash.Add(node.Type);
            switch (node)
            {
                case ConstantExpression or ParameterExpression:
                    return node;
                case RawQueryRootExpression raw:
                    hash.Add(raw.EntityType);
                    hash.Add(raw.Text, StringComparer.Ordinal);
                    hash.Add(raw.Origin);
                    foreach (Expression hole in raw.Holes)
                        hash.Add(hole.Type);
                    return node;
                case QueryRootExpression root:
                    hash.Add(root.EntityType);
                    return node;
                case { NodeType: ExpressionType.Extension }:
                    return node;
                case BinaryExpression binary:
                    hash.Add(binary.Method);
                    hash.Add(binary.IsLifted);
                    break;
                case UnaryExpression unary:
                    hash.Add(unary.Method);
                    break;
                case MemberExpression member:
                    hash.Add(member.Member);
                    break;
                case MethodCallExpression call:
                    hash.Add(call.Method);
                    break;
                case NewExpression create:
                    hash.Add(create.Constructor);
                    break;
                case TypeBinaryExpression test:
                    hash.Add(test.TypeOperand);
                    break;
                case IndexExpression index:
                    hash.Add(index.Indexer);
                    break;
            }
            return base.Visit(node);
        }

        protected override MemberBinding VisitMemberBinding(MemberBinding node)
        {
            hash.Add(node.BindingType);
            hash.Add(node.Member);
            return base.VisitMemberBinding(node);
        }

        protected override ElementInit VisitElementInit(ElementInit node)
        {
            hash.Add(node.AddMethod);
            return base.VisitElementInit(node);
        }
    }

    // Compares the stored copy with a live tree node by node; a node kind it does not handle is never equal (R11).
    private sealed class ShapeComparer(SlotExpression[] slots, Expression[]? liveSlots)
    {
        private readonly List<LambdaExpression> keyScopes = [];
        private readonly List<LambdaExpression> liveScopes = [];
        private int slot = -1;

        public object?[][] Constants { get; } =
        [.. slots.Select(s => s.ConstantCount == 0 ? Array.Empty<object?>() : new object?[s.ConstantCount])];

        public bool Equal(Expression? key, Expression? live)
        {
            if (key is null || live is null)
                return key is null && live is null;
            switch (key)
            {
                case SlotExpression template:
                    if (liveSlots is not null)
                        liveSlots[template.Index] = live;
                    slot = template.Index;
                    bool equal = Equal(template.Template, live);
                    slot = -1;
                    return equal;
                case ValuePosition position:
                    if (live is not ConstantExpression constant || constant.Type != position.Type)
                        return false;
                    Constants[slot][position.Position] = constant.Value;
                    return true;
            }

            if (key.NodeType != live.NodeType || key.Type != live.Type)
                return false;
            return key switch
            {
                BinaryExpression k when live is BinaryExpression l => k.Method == l.Method
                    && k.IsLifted == l.IsLifted
                    && k.IsLiftedToNull == l.IsLiftedToNull
                    && Equal(k.Left, l.Left)
                    && Equal(k.Conversion, l.Conversion)
                    && Equal(k.Right, l.Right),
                UnaryExpression k when live is UnaryExpression l => k.Method == l.Method
                    && k.IsLifted == l.IsLifted
                    && k.IsLiftedToNull == l.IsLiftedToNull
                    && Equal(k.Operand, l.Operand),
                LambdaExpression k when live is LambdaExpression l => Lambda(k, l),
                ParameterExpression k when live is ParameterExpression l => Scope(keyScopes, k) is { } at
                    && at == Scope(liveScopes, l),
                MemberExpression k when live is MemberExpression l => k.Member == l.Member && Equal(k.Expression, l.Expression),
                MethodCallExpression k when live is MethodCallExpression l => k.Method == l.Method
                    && Equal(k.Object, l.Object)
                    && All(k.Arguments, l.Arguments),
                ConditionalExpression k when live is ConditionalExpression l => Equal(k.Test, l.Test)
                    && Equal(k.IfTrue, l.IfTrue)
                    && Equal(k.IfFalse, l.IfFalse),
                NewExpression k when live is NewExpression l => New(k, l),
                MemberInitExpression k when live is MemberInitExpression l => New(k.NewExpression, l.NewExpression)
                    && Bindings(k.Bindings, l.Bindings),
                ListInitExpression k when live is ListInitExpression l => New(k.NewExpression, l.NewExpression)
                    && Initializers(k.Initializers, l.Initializers),
                NewArrayExpression k when live is NewArrayExpression l => All(k.Expressions, l.Expressions),
                TypeBinaryExpression k when live is TypeBinaryExpression l => k.TypeOperand == l.TypeOperand
                    && Equal(k.Expression, l.Expression),
                InvocationExpression k when live is InvocationExpression l => Equal(k.Expression, l.Expression)
                    && All(k.Arguments, l.Arguments),
                IndexExpression k when live is IndexExpression l => k.Indexer == l.Indexer
                    && Equal(k.Object, l.Object)
                    && All(k.Arguments, l.Arguments),
                DefaultExpression => live is DefaultExpression,
                // Every other constant is a slot: only EF.Property's name stays in the shape, compared by its text.
                ConstantExpression k when live is ConstantExpression l => k.Value is string a
                    && l.Value is string b
                    && string.Equals(a, b, StringComparison.Ordinal),
                RawQueryRootExpression k when live is RawQueryRootExpression l => k.EntityType == l.EntityType
                    && k.Origin == l.Origin
                    && string.Equals(k.Text, l.Text, StringComparison.Ordinal)
                    && All(k.Holes, l.Holes),
                QueryRootExpression k when live is QueryRootExpression l => k is not RawQueryRootExpression
                    && l is not RawQueryRootExpression
                    && k.EntityType == l.EntityType,
                _ => false,
            };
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

        private bool Lambda(LambdaExpression key, LambdaExpression live)
        {
            if (key.Parameters.Count != live.Parameters.Count)
                return false;
            keyScopes.Add(key);
            liveScopes.Add(live);
            bool equal = Equal(key.Body, live.Body);
            keyScopes.RemoveAt(keyScopes.Count - 1);
            liveScopes.RemoveAt(liveScopes.Count - 1);
            return equal;
        }

        private bool All(IReadOnlyList<Expression> key, IReadOnlyList<Expression> live)
        {
            if (key.Count != live.Count)
                return false;
            for (int i = 0; i < key.Count; i++)
            {
                if (!Equal(key[i], live[i]))
                    return false;
            }
            return true;
        }

        private bool New(NewExpression key, NewExpression live)
        {
            if (key.Constructor != live.Constructor || key.Type != live.Type)
                return false;
            if (key.Members is null || live.Members is null)
            {
                if (key.Members is not null || live.Members is not null)
                    return false;
            }
            else if (!key.Members.SequenceEqual(live.Members))
            {
                return false;
            }
            return All(key.Arguments, live.Arguments);
        }

        private bool Bindings(ReadOnlyCollection<MemberBinding> key, ReadOnlyCollection<MemberBinding> live)
        {
            if (key.Count != live.Count)
                return false;
            for (int i = 0; i < key.Count; i++)
            {
                if (key[i].Member != live[i].Member || key[i].BindingType != live[i].BindingType)
                    return false;
                bool equal = (key[i], live[i]) switch
                {
                    (MemberAssignment k, MemberAssignment l) => Equal(k.Expression, l.Expression),
                    (MemberListBinding k, MemberListBinding l) => Initializers(k.Initializers, l.Initializers),
                    (MemberMemberBinding k, MemberMemberBinding l) => Bindings(k.Bindings, l.Bindings),
                    _ => false,
                };
                if (!equal)
                    return false;
            }
            return true;
        }

        private bool Initializers(ReadOnlyCollection<ElementInit> key, ReadOnlyCollection<ElementInit> live)
        {
            if (key.Count != live.Count)
                return false;
            for (int i = 0; i < key.Count; i++)
            {
                if (key[i].AddMethod != live[i].AddMethod || !All(key[i].Arguments, live[i].Arguments))
                    return false;
            }
            return true;
        }
    }
}

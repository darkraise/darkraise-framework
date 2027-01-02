namespace Darkraise.Inference.Compute;

/// <summary>
/// Records a graph and refuses, with an <see cref="ArgumentException"/> that names the node, what does not fit together. Every
/// node gets a name, such as that of its weight; no name has to be the only one of its kind.
/// </summary>
internal sealed class GraphBuilder
{
    private readonly List<GraphAxis> _axes = [];
    private readonly List<GraphValue> _values = [];
    private readonly List<GraphNode> _nodes = [];
    private readonly List<GraphValue> _outputs = [];

    /// <summary>Adds rows whose number each run sets.</summary>
    internal GraphAxis Axis(string name, int capacity)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (capacity <= 0)
            throw new ArgumentException($"The axis '{name}' has room for {capacity} rows.");
        var axis = new GraphAxis(name, capacity, _axes.Count);
        _axes.Add(axis);
        return axis;
    }

    /// <summary>Adds what the host writes before each run: F32 numbers, or I32 row numbers.</summary>
    internal GraphValue Input(string name, TensorType type, GraphAxis axis, int columns)
    {
        RequireShape("input", name, axis.Capacity, columns);
        if (type is not (TensorType.F32 or TensorType.I32))
            throw new ArgumentException($"The input '{name}' is {type}; an input is F32 or I32.");
        if (axis.Index >= _axes.Count || _axes[axis.Index] != axis)
            throw new ArgumentException($"The axis '{axis.Name}' of the input '{name}' is of another graph.");
        RequireOneSpan("input", name, axis.Capacity, columns);
        return AddValue(GraphValueKind.Input, name, type, axis, axis.Capacity, columns);
    }

    /// <summary>Adds a table that never changes, such as the positions of a model without weights for them.</summary>
    /// <param name="name">What it is.</param>
    /// <param name="columns">The columns of the table.</param>
    /// <param name="data">Its numbers, row after row. They are not copied.</param>
    internal GraphValue Constant(string name, int columns, ReadOnlyMemory<float> data)
    {
        if (columns <= 0 || data.Length % columns != 0)
            throw new ArgumentException($"The constant '{name}' has {data.Length} numbers, which are no rows of {columns}.");
        RequireShape("constant", name, data.Length / columns, columns);
        return AddValue(GraphValueKind.Constant, name, TensorType.F32, null, data.Length / columns, columns, data);
    }

    /// <summary>Names a tensor of the model. The same request again gives the same value.</summary>
    internal GraphValue Weight(WeightRequest request)
    {
        RequireShape("weight", request.Name, request.Rows, request.Columns);
        if (request.Type == TensorType.I32)
            throw new ArgumentException($"The weight '{request.Name}' is I32, which is for row numbers.");
        if (request.Columns % request.Type.BlockColumns() != 0)
            throw new ArgumentException(
                $"The weight '{request.Name}' has {request.Columns} columns, which are no whole blocks of {request.Type.BlockColumns()} of {request.Type}."
            );
        return Named(GraphValueKind.Weight, request.Name, request.Type, request.Rows, request.Columns);
    }

    /// <summary>Names rows that live between runs. The same request again gives the same value.</summary>
    internal GraphValue State(StateRequest request)
    {
        RequireShape("state", request.Name, request.Rows, request.Columns);
        if (request.Type is not (TensorType.F32 or TensorType.F16))
            throw new ArgumentException($"The state '{request.Name}' is {request.Type}; a state is F32 or F16.");
        return Named(GraphValueKind.State, request.Name, request.Type, request.Rows, request.Columns);
    }

    /// <inheritdoc cref="Compute.GetRows"/>
    internal GraphValue GetRows(string name, GraphValue weight, GraphValue ids, float scale = 1)
    {
        var node = new Building(this, "GetRows", name);
        node.RequireTable("weight", weight);
        node.RequireNumbers("ids", ids, 1);
        node.RequireFinite("scale", scale);
        return Append(new GetRows(weight, ids, scale) { Name = name, Result = MakeResult(name, ids, weight.Columns) });
    }

    /// <inheritdoc cref="Compute.Product"/>
    internal GraphValue Product(
        string name,
        GraphValue x,
        GraphValue weight,
        GraphValue? bias = null,
        Activation activation = Activation.None
    )
    {
        var node = new Building(this, "Product", name);
        node.RequireRows("x", x);
        node.RequireWeight("weight", weight);
        if (x.Columns != weight.Columns)
            throw node.Refuse($"x has {x.Columns} columns, but the weight {weight.Name} has {weight.Columns}");
        if (bias is not null)
            node.RequireVector("bias", bias, weight.Rows);
        if (!Enum.IsDefined(activation))
            throw node.Refuse($"the activation {activation} is unknown");
        return Append(new Product(x, weight, bias, activation) { Name = name, Result = MakeResult(name, x, weight.Rows) });
    }

    /// <inheritdoc cref="Compute.AddNormalize"/>
    internal GraphValue AddNormalize(string name, GraphValue x, GraphValue y, GraphValue gamma, GraphValue beta, float epsilon)
    {
        var node = new Building(this, "AddNormalize", name);
        node.RequireSame(x, y);
        node.RequireVector("gamma", gamma, x.Columns);
        node.RequireVector("beta", beta, x.Columns);
        node.RequirePositive("epsilon", epsilon);
        return Append(new AddNormalize(x, y, gamma, beta, epsilon) { Name = name, Result = MakeResult(name, x, x.Columns) });
    }

    /// <inheritdoc cref="Compute.Normalize"/>
    internal GraphValue Normalize(string name, GraphValue x, GraphValue weight, float epsilon, int width)
    {
        var node = new Building(this, "Normalize", name);
        node.RequireRows("x", x);
        if (width <= 0 || x.Columns % width != 0)
            throw node.Refuse($"x has {x.Columns} columns, which are no multiple of {width}");
        node.RequireVector("weight", weight, width);
        node.RequirePositive("epsilon", epsilon);
        return Append(new Normalize(x, weight, epsilon, width) { Name = name, Result = MakeResult(name, x, x.Columns) });
    }

    /// <inheritdoc cref="Compute.Add"/>
    internal GraphValue Add(string name, GraphValue a, GraphValue b)
    {
        new Building(this, "Add", name).RequireSame(a, b);
        return Append(new Add(a, b) { Name = name, Result = MakeResult(name, a, a.Columns) });
    }

    /// <inheritdoc cref="Compute.Multiply"/>
    internal GraphValue Multiply(string name, GraphValue a, GraphValue b)
    {
        new Building(this, "Multiply", name).RequireSame(a, b);
        return Append(new Multiply(a, b) { Name = name, Result = MakeResult(name, a, a.Columns) });
    }

    /// <inheritdoc cref="Compute.Unary"/>
    internal GraphValue Unary(string name, GraphValue x, UnaryKind kind)
    {
        var node = new Building(this, "Unary", name);
        node.RequireRows("x", x);
        if (!Enum.IsDefined(kind))
            throw node.Refuse($"the function {kind} is unknown");
        return Append(new Unary(x, kind) { Name = name, Result = MakeResult(name, x, x.Columns) });
    }

    /// <inheritdoc cref="Compute.Rotate"/>
    internal GraphValue Rotate(
        string name,
        GraphValue x,
        GraphValue positions,
        GraphValue frequencies,
        int headWidth,
        float magnitude = 1,
        int? turnedWidth = null
    )
    {
        var node = new Building(this, "Rotate", name);
        node.RequireRows("x", x);
        node.RequireNumbers("positions", positions, 1);
        node.RequireSameAxis("positions", positions, "x", x);
        if (headWidth <= 0 || headWidth % 2 != 0 || x.Columns % headWidth != 0)
            throw node.Refuse($"x has {x.Columns} columns, which are no heads of {headWidth} with pairs of columns");
        int turned = turnedWidth ?? headWidth;
        if (turned <= 0 || turned % 2 != 0 || turned > headWidth)
            throw node.Refuse($"{turned} columns of a head of {headWidth} are no pairs that can be turned");
        node.RequireVector("frequencies", frequencies, turned / 2);
        node.RequirePositive("magnitude", magnitude);
        return Append(
            new Rotate(x, positions, frequencies, headWidth, turned, magnitude)
            {
                Name = name,
                Result = MakeResult(name, x, x.Columns),
            }
        );
    }

    /// <inheritdoc cref="Compute.Slice"/>
    internal GraphValue Slice(string name, GraphValue x, int start, int columns)
    {
        var node = new Building(this, "Slice", name);
        node.RequireRows("x", x);
        if (start < 0 || columns <= 0 || start > x.Columns - columns)
            throw node.Refuse($"{columns} columns from {start} on are not in x, which has {x.Columns}");
        return Append(new Slice(x, start, columns) { Name = name, Result = MakeResult(name, x, columns) });
    }

    /// <inheritdoc cref="Compute.SelectRows"/>
    internal GraphValue SelectRows(string name, GraphValue x, GraphValue indexes)
    {
        var node = new Building(this, "SelectRows", name);
        node.RequireRows("x", x);
        node.RequireNumbers("indexes", indexes, 1);
        return Append(new SelectRows(x, indexes) { Name = name, Result = MakeResult(name, indexes, x.Columns) });
    }

    /// <inheritdoc cref="Compute.SelectLargest"/>
    internal GraphValue SelectLargest(string name, GraphValue x, int kept, int count)
    {
        var node = new Building(this, "SelectLargest", name);
        node.RequireRows("x", x);
        if (kept < 0 || count <= 0 || count > x.Columns - (long)kept)
            throw node.Refuse($"{count} numbers behind the first {kept} are not in x, which has {x.Columns} columns");
        return Append(new SelectLargest(x, kept, count) { Name = name, Result = MakeResult(name, x, kept + 2 * count + 1) });
    }

    /// <inheritdoc cref="Compute.StoreRows"/>
    internal void StoreRows(string name, GraphValue state, GraphValue x, GraphValue targets)
    {
        var node = new Building(this, "StoreRows", name);
        node.RequireOwn("state", state);
        if (state.Kind != GraphValueKind.State)
            throw node.Refuse($"only a state can be written, not {state}");
        node.RequireRows("x", x);
        node.RequireNumbers("targets", targets, 1);
        node.RequireSameAxis("targets", targets, "x", x);
        if (x.Columns != state.Columns)
            throw node.Refuse($"x has {x.Columns} columns, but the state {state.Name} has {state.Columns}");
        node.RequireUnwritten(state, _nodes.Where(other => other is not Compute.StoreRows));
        _nodes.Add(new StoreRows(state, x, targets) { Name = name });
    }

    /// <inheritdoc cref="Compute.Convolve"/>
    internal GraphValue Convolve(string name, GraphValue x, GraphValue weight, GraphValue state, GraphValue runs)
    {
        var node = new Building(this, "Convolve", name);
        node.RequireRows("x", x);
        node.RequireWeight("weight", weight);
        if (weight.Type != TensorType.F32 || weight.Rows != x.Columns || weight.Columns < 2)
            throw node.Refuse($"weight must be F32 with {x.Columns} rows of two columns or more, not {weight}");
        node.RequireCells(state, (weight.Columns - 1L) * x.Columns);
        node.RequireNumbers("runs", runs, 4);
        return Append(new Convolve(x, weight, state, runs) { Name = name, Result = MakeResult(name, x, x.Columns) });
    }

    /// <inheritdoc cref="Compute.DeltaRule"/>
    internal GraphValue DeltaRule(
        string name,
        GraphValue q,
        GraphValue k,
        GraphValue v,
        GraphValue write,
        GraphValue decay,
        GraphValue rates,
        GraphValue state,
        GraphValue runs,
        int keyHeads,
        int valueHeads,
        int width,
        HeadSharing sharing
    )
    {
        var node = new Building(this, "DeltaRule", name);
        if (keyHeads <= 0 || valueHeads <= 0 || width <= 0 || valueHeads % keyHeads != 0)
            throw node.Refuse($"{valueHeads} heads of values with {width} columns cannot share {keyHeads} heads of keys");
        if (!Enum.IsDefined(sharing))
            throw node.Refuse($"the sharing {sharing} is unknown");
        foreach (
            (string role, GraphValue value, long columns) in new[]
            {
                ("q", q, (long)keyHeads * width),
                ("k", k, (long)keyHeads * width),
                ("v", v, (long)valueHeads * width),
                ("write", write, valueHeads),
                ("decay", decay, valueHeads),
            }
        )
        {
            node.RequireRows(role, value);
            node.RequireSameAxis(role, value, "q", q);
            if (value.Columns != columns)
                throw node.Refuse($"{role} has {value.Columns} columns, not {columns}");
        }

        node.RequireVector("rates", rates, valueHeads);
        node.RequireCells(state, (long)v.Columns * width);
        node.RequireNumbers("runs", runs, 4);
        return Append(
            new DeltaRule(q, k, v, write, decay, rates, state, runs, keyHeads, valueHeads, width, sharing)
            {
                Name = name,
                Result = MakeResult(name, v, v.Columns),
            }
        );
    }

    /// <inheritdoc cref="Compute.Attention"/>
    internal GraphValue Attention(
        string name,
        GraphValue q,
        GraphValue keys,
        GraphValue values,
        GraphValue ranges,
        GraphValue? table,
        int heads,
        int keyValueHeads,
        int headWidth,
        float scale,
        GraphValue? origins = null
    )
    {
        var node = new Building(this, "Attention", name);
        node.RequireRows("q", q);
        node.RequireKeys("keys", keys);
        node.RequireKeys("values", values);
        node.RequireNumbers("ranges", ranges, 2);
        node.RequireSameAxis("ranges", ranges, "q", q);
        if (table is not null)
            node.RequireNumbers("table", table, 1);
        if (origins is not null)
        {
            node.RequireNumbers("origins", origins, 1);
            node.RequireSameAxis("origins", origins, "q", q);
            if (table is not null)
                throw node.Refuse("there are origins beside a table");
        }

        if (heads <= 0 || keyValueHeads <= 0 || headWidth <= 0 || heads % keyValueHeads != 0)
            throw node.Refuse($"{heads} heads of {headWidth} columns cannot share {keyValueHeads} heads of keys and values");
        if (q.Columns != (long)heads * headWidth)
            throw node.Refuse($"q has {q.Columns} columns, not {heads} heads of {headWidth}");
        if (keys.Columns != (long)keyValueHeads * headWidth)
            throw node.Refuse($"the keys have {keys.Columns} columns, not {keyValueHeads} heads of {headWidth}");
        if (values.Columns != keys.Columns || values.Rows != keys.Rows || values.Axis != keys.Axis)
            throw node.Refuse($"the values are {values}, but the keys are {keys}");
        node.RequirePositive("scale", scale);
        return Append(
            new Attention(q, keys, values, ranges, table, origins, heads, keyValueHeads, headWidth, scale)
            {
                Name = name,
                Result = MakeResult(name, q, q.Columns),
            }
        );
    }

    /// <summary>Lets the host read a result after each run.</summary>
    internal void Output(GraphValue value)
    {
        if (!IsOwn(value) || value.Kind != GraphValueKind.Result)
            throw new ArgumentException($"Only a result of this graph can be an output, not {value}.");
        RequireOneSpan("output", value.Name, value.Rows, value.Columns);
        if (!_outputs.Contains(value))
            _outputs.Add(value);
    }

    internal ComputeGraph Build() =>
        _nodes.Count == 0
            ? throw new ArgumentException("The graph has no node.")
            : new ComputeGraph([.. _axes], [.. _values], [.. _nodes], [.. _outputs]);

    private static void RequireShape(string kind, string name, int rows, int columns)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        if (rows <= 0 || columns <= 0)
            throw new ArgumentException($"The {kind} '{name}' has the size {rows} x {columns}.");
    }

    // The host sees an input and an output as one span.
    private static void RequireOneSpan(string kind, string name, int rows, int columns)
    {
        if ((long)rows * columns > Array.MaxLength)
            throw new ArgumentException($"The {kind} '{name}' of {rows} x {columns} is too large to be read at once.");
    }

    private bool IsOwn(GraphValue value) => value.Index < _values.Count && _values[value.Index] == value;

    private GraphValue Named(GraphValueKind kind, string name, TensorType type, int rows, int columns)
    {
        GraphValue? known = _values.Find(v => v.Kind == kind && v.Name == name);
        if (known is null)
            return AddValue(kind, name, type, null, rows, columns);
        return known.Type == type && known.Rows == rows && known.Columns == columns
            ? known
            : throw new ArgumentException($"{kind} '{name}' is {type}[{rows}, {columns}], but was {known} before.");
    }

    private GraphValue MakeResult(string name, GraphValue rowsOf, int columns) =>
        AddValue(GraphValueKind.Result, name, TensorType.F32, rowsOf.Axis, rowsOf.Rows, columns);

    private GraphValue AddValue(
        GraphValueKind kind,
        string name,
        TensorType type,
        GraphAxis? axis,
        int rows,
        int columns,
        ReadOnlyMemory<float> data = default
    )
    {
        var value = new GraphValue
        {
            Index = _values.Count,
            Kind = kind,
            Name = name,
            Type = type,
            Axis = axis,
            Rows = rows,
            Columns = columns,
            Data = data,
        };
        _values.Add(value);
        return value;
    }

    private GraphValue Append(GraphNode node)
    {
        _nodes.Add(node);
        return node.Result!;
    }

    // The checks of a node's operands, whose messages all begin with the node.
    private readonly struct Building
    {
        private readonly GraphBuilder _graph;
        private readonly string _kind;
        private readonly string _name;

        internal Building(GraphBuilder graph, string kind, string name)
        {
            ArgumentException.ThrowIfNullOrEmpty(name);
            _graph = graph;
            _kind = kind;
            _name = name;
        }

        internal ArgumentException Refuse(string reason) => new($"{_kind} '{_name}': {reason}.");

        internal void RequireOwn(string role, GraphValue value)
        {
            if (!_graph.IsOwn(value))
                throw Refuse($"{role} is of another graph: {value}");
        }

        // The numbers that flow through the graph.
        internal void RequireRows(string role, GraphValue value)
        {
            RequireOwn(role, value);
            if (value.Kind is not (GraphValueKind.Input or GraphValueKind.Result) || value.Type != TensorType.F32)
                throw Refuse($"{role} must be an F32 input or a result, not {value}");
        }

        internal void RequireSame(GraphValue first, GraphValue second)
        {
            RequireRows("the first operand", first);
            RequireRows("the second operand", second);
            RequireSameAxis("the first operand", first, "the second operand", second);
            if (first.Columns != second.Columns)
                throw Refuse($"the operands have {first.Columns} and {second.Columns} columns");
        }

        internal void RequireSameAxis(string role, GraphValue value, string otherRole, GraphValue other)
        {
            if (value.Axis != other.Axis)
                throw Refuse($"{role} has the rows {value.Axis}, but {otherRole} has {other.Axis}");
        }

        internal void RequireWeight(string role, GraphValue value)
        {
            RequireOwn(role, value);
            if (value.Kind != GraphValueKind.Weight)
                throw Refuse($"{role} must be a weight, not {value}");
        }

        internal void RequireTable(string role, GraphValue value)
        {
            RequireOwn(role, value);
            if (value.Kind is not (GraphValueKind.Weight or GraphValueKind.Constant))
                throw Refuse($"{role} must be a weight or a constant, not {value}");
        }

        internal void RequireVector(string role, GraphValue value, int columns)
        {
            RequireTable(role, value);
            if (value.Type != TensorType.F32 || value.Rows != 1 || value.Columns != columns)
                throw Refuse($"{role} must be one F32 row of {columns} columns, not {value}");
        }

        internal void RequireKeys(string role, GraphValue value)
        {
            RequireOwn(role, value);
            if (value.Kind is not (GraphValueKind.State or GraphValueKind.Result))
                throw Refuse($"{role} must be a state or a result, not {value}");
        }

        internal void RequireCells(GraphValue state, long columns)
        {
            RequireOwn("state", state);
            if (state.Kind != GraphValueKind.State || state.Type != TensorType.F32 || state.Columns != columns)
                throw Refuse($"state must be an F32 state of {columns} columns, not {state}");
            RequireUnwritten(state, _graph._nodes);
        }

        internal void RequireUnwritten(GraphValue state, IEnumerable<GraphNode> others)
        {
            if (others.FirstOrDefault(other => other.Written == state) is { } writer)
                throw Refuse($"the cells of {state.Name} are written by '{writer.Name}' already");
        }

        internal void RequireNumbers(string role, GraphValue value, int columns)
        {
            RequireOwn(role, value);
            if (value.Kind != GraphValueKind.Input || value.Type != TensorType.I32 || value.Columns != columns)
                throw Refuse($"{role} must be an I32 input with {columns} columns, not {value}");
        }

        internal void RequireFinite(string role, float value)
        {
            if (!float.IsFinite(value))
                throw Refuse($"{role} is {value}");
        }

        internal void RequirePositive(string role, float value)
        {
            if (!float.IsFinite(value) || value <= 0)
                throw Refuse($"{role} is {value}, but must be above zero");
        }
    }
}
